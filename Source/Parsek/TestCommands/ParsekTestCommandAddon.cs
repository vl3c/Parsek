using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Reflection;
using System.Text;
using System.Threading;
using Parsek.InGameTests;
using Parsek.InGameTests.Helpers;
using UnityEngine;

namespace Parsek.TestCommands
{
    /// <summary>
    /// The thin Unity host for the ParsekTestCommands seam (M-A2). A DDOL
    /// <see cref="MonoBehaviour"/> that, ONLY when armed by the
    /// <c>PARSEK_TEST_COMMANDS=1</c> environment variable, polls the KSP-root command
    /// file, executes commands on the Unity main thread, and appends responses. The
    /// parse / validate / dispatch / journal / lock logic all lives in the pure
    /// <c>Parsek.TestCommands</c> core (xUnit-tested without Unity); this addon only
    /// samples live state, performs file I/O, and calls those decisions. It mirrors
    /// <see cref="Parsek.InGameTests.TestRunnerShortcut"/>'s lifecycle pattern
    /// (Instantly + DontDestroyOnLoad + singleton guard + scene-scoped safe-point
    /// gating).
    ///
    /// <para>Fail-closed and provably inert: the env var is read ONCE in
    /// <see cref="Awake"/> (changing it requires a process restart), and when it is not
    /// the literal <c>1</c> the addon takes NO file handles and does NO polling work -
    /// <see cref="Update"/> returns immediately on the cached <see cref="armed"/> bool.
    /// It is never shipped enabled and adds no Settings-UI toggle.</para>
    /// </summary>
    [KSPAddon(KSPAddon.Startup.Instantly, true)]
    public partial class ParsekTestCommandAddon : MonoBehaviour, ITestCommandExecutor
    {
        private const string Tag = "TestCommands";

        /// <summary>The environment variable that arms the addon.</summary>
        internal const string EnvVarName = "PARSEK_TEST_COMMANDS";

        /// <summary>The ONLY value that arms it (exact match, fail-closed).</summary>
        internal const string ArmValue = "1";

        /// <summary>Frames to wait after a new scene loads before it is "settled" and the
        /// pump may execute. Matches the scene-scoped-state pattern TestRunnerShortcut
        /// uses for its input lock.</summary>
        private const int SettleFrames = 2;

        private static ParsekTestCommandAddon instance;

        /// <summary>Singleton accessor - non-null after Awake while DDOL keeps the
        /// instance alive. Used by in-game tests to assert inert-when-unarmed.</summary>
        internal static ParsekTestCommandAddon Instance => instance;

        // Cached ONCE in Awake from the env var; changing PARSEK_TEST_COMMANDS after
        // process start has NO effect (documented: env change requires a KSP restart).
        private bool armed;

        // Scene-scoped safe-point gating. onGameSceneLoadRequested sets transitioning;
        // onLevelWasLoaded seeds the settle counter for the new scene; Update drains it
        // and clears transitioning at the settle boundary.
        private bool sceneTransitioning;
        private int settleCounter;

        // Channel state (P4.3). Paths resolve on the first armed frame; the lock decides
        // whether this instance owns the channel (disabled == stood down behind a live
        // foreign lock). commandByteOffset is the persistent read cursor over whole lines.
        private static readonly Encoding Utf8NoBom = new UTF8Encoding(false);
        private static readonly DateTime UnixEpoch = new DateTime(1970, 1, 1, 0, 0, 0, DateTimeKind.Utc);
        private readonly IPidLivenessProbe livenessProbe = new ProcessLivenessProbe();

        private bool startupDone;
        private bool disabled;
        private string commandFilePath;
        private string responseFilePath;
        private string journalFilePath;
        private string lockFilePath;
        private long commandByteOffset;

        // Pump state (P4.4). pending is the strict-FIFO command queue; queuedIds /
        // processedIds dedup ids (in-flight vs already-terminal). journalPhases is the
        // startup-replayed phase map (feeds DispatchState.JournalPhase). lineCounter is
        // the absolute file line position for the line#<n> fallback id. responseSeq is
        // the per-process monotonic response/journal counter.
        private readonly Queue<ParsedCommand> pending = new Queue<ParsedCommand>();
        private readonly HashSet<string> queuedIds = new HashSet<string>();
        private readonly HashSet<string> processedIds = new HashSet<string>();
        private Dictionary<string, JournalPhase> journalPhases = new Dictionary<string, JournalPhase>();
        private int lineCounter;
        private long responseSeq;
        // Set true while a LoadGame is in flight (P5.7); read now by the LoadGame guard.
        private bool loadInFlight = false;
        // The scene the in-flight LoadGame's route must settle in (R12; was a two-valued
        // `loadExpectSpaceCenter` bool until the TRACKSTATION route made it three-valued).
        // Sourced from TestCommandLoadGame.ExpectedSceneFor(route). Reset with the other
        // two-phase state.
        private TestCommandScene loadExpectedScene = TestCommandScene.Flight;
        // KSP left the old scene since the current LoadGame or NewGame start (OnSceneChangeRequested or
        // OnLevelWasLoaded). A mod may hold the request back and leave the old scene open meanwhile
        // (Seamless), and that scene says nothing about the load.
        private bool loadSceneChangeSeen;
        // The FLIGHT route's flight-ready wait (LOADGAME-COMPLETES-BEFORE-ONFLIGHTREADY): the
        // ParsekFlight instance live when the load started (0 = none; a FLIGHT -> FLIGHT
        // reload must not count the old scene's onFlightReady), the wall time the FLIGHT
        // scene first settled with a game (< 0 = not yet), and the frames waited since.
        private int loadPrevFlightInstanceId;
        // onFlightReady as the seam itself saw it since the current LoadGame began. The only
        // flight-ready signal for a game Parsek is inert in (a mission game, a save under the
        // pre-Parsek backup hold), where ParsekFlight destroys itself before it subscribes.
        private bool loadSeamFlightReadyObserved;
        private double loadFlightArrivedAt = -1.0;
        private int loadFlightReadyWaitFrames;

        // Two-phase verbs (RunTests P5.6 / LoadGame P5.7). The executor INITIATES the
        // long-running side effect and returns PendingVerdict; the pump journals CLAIMED
        // at initiation but defers EXECUTED + the terminal response until TryCompleteTwoPhase
        // sees the operation settle (RunTests batch done / new game loaded). A crash between
        // CLAIMED and completion leaves the id at CLAIMED -> INTERRUPTED on restart.
        private const string PendingVerdict = TestCommandExecution.PendingVerdict;
        private bool awaitingCompletion;

        // The ONE opt-in that relaxes the batch gate, written ONLY by
        // `UiAction op=run await=false` when the batch it dispatched is still running.
        // While it is set, ResolveBatchGateForHead admits the non-mutating verbs and holds
        // the rest; while it is unset the gate is byte-identically what it was.
        //
        // IT CARRIES THE RUNNER IT WAS ARMED FOR, not just a bool, so the relaxation cannot
        // survive onto a DIFFERENT batch. `IsBatchRunning()` answers true for any of three
        // runners, so a bare flag plus "some batch is running" would keep the gate relaxed
        // if the seam's own batch ended in the same frame an interactive Ctrl+Shift+T batch
        // started - a batch this seam did not start and has no business relaxing around.
        // The flag is the arm; the reference is what the clear checks.
        private bool detachedBatchArmed;
        private InGameTests.InGameTestRunner detachedBatchRunner;

        private string completionId;
        private string completionVerb;
        private long completionSeq;
        private double completionStartedAt;
        private string loadGameSave;

        // InvokeRewind two-phase state (M-C1): the args to echo back in the terminal payload.
        private string rewindRpArg;
        private string rewindSlotArg;

        // AnswerMergeDialog two-phase state (M-C1): the chosen role, whether the button
        // callback has already been invoked, and the result token. When the driven exit takes
        // the post-transition path the button is invoked LATER by the completion re-scan, so
        // mergeAnswerApplied starts false and flips when the callback runs.
        // mergeAnswerDrivePending (S4.1-PREFIX-RACE) means the Execute found a live re-fly
        // marker but the in-place-continuation resume had not yet made the restored tree
        // active, so the conclusion scene-exit is deferred to TryCompleteAnswerMergeDialog
        // (bounded by TestCommandMergeAnswer.ReFlyResumeSettleBudgetSeconds).
        private MergeAnswerChoice mergeAnswerChoice;
        private bool mergeAnswerApplied;
        private string mergeAnswerResult;
        private bool mergeAnswerDrivePending;
        // AnswerMergeDialog exit=: which stock exit a driven Re-Fly conclusion takes.
        private ReFlyConclusionExit mergeAnswerExit = ReFlyConclusionExit.SpaceCenter;

        // FlushAndQuit (P5.8): the response + journal DONE are written and flushed BEFORE
        // Application.Quit, which is deferred one frame via a coroutine scheduled only
        // after the DONE for the quit id lands.
        private bool pendingQuit;
        private string quitId;

        // The in-game test runner the addon owns for RunTests (P5.6). Null until then;
        // the batch-running safe-point gate reads it now so the pump never runs a command
        // mid-batch once RunTests is wired.
        private InGameTestRunner ownedRunner = null;

        // Multi-category RunTests state (2026-09-07). A comma-list `category=` selector
        // is driven the way TestRunnerShortcut.AutorunMultiCategoryDriver drives the
        // autorun comma list: one RunCategory batch per token, SEQUENTIALLY, each
        // emitting its own BATCH_COMPLETE line, then one category=multi:N aggregate.
        // The sequencing lives in the two-phase completion pump rather than a
        // coroutine: the pump already polls the owned runner every frame while the
        // RunTests id holds the FIFO head, and it runs BEFORE the batch-running gate,
        // so the next token starts in the same Update in which the previous batch is
        // seen to have settled and no queued command can slip in between tokens.
        // multiCategoryCurrent is null for a single-category or RunAll batch, which
        // keeps every pre-existing RunTests path byte-identical.
        private string multiCategoryCurrent;
        private readonly List<string> multiCategoryPending = new List<string>();
        private bool multiCategoryIsolated;
        private int multiCategoryCount;
        private AutorunHooks.MultiCategoryBatchTally multiCategoryTally;

        // Head deferral tracking: the id currently deferring at the FIFO head and when it
        // began, so a never-satisfiable head converts to TIMEOUT once its budget expires.
        private string deferHeadId;
        private double deferStartedAtSeconds;
        private string lastDeferReason;

        // A terminal response whose append exhausted its retries on a prior frame. The
        // side effect already ran (or was a no-side-effect REJECTED/TIMEOUT/INTERRUPTED
        // ack), so this is re-appended WITHOUT re-executing until it lands, then journaled
        // DONE. headPendingResponseDequeues records whether landing advances the FIFO head
        // (true for a queued head, false for a startup recovery ack with no queue entry).
        private bool headPendingResponse;
        private string headPendingResponseLine;
        private string headPendingResponseId;
        private long headPendingResponseSeq;
        private string headPendingResponseVerdict;
        private bool headPendingResponseDequeues;

        // Executor result carrier: the ITestCommandExecutor methods are void, so a verb
        // handler stashes its verdict/payload/msg here and the pump reads them back.
        private string execVerdict;
        private List<KeyValuePair<string, string>> execPayload;
        private string execMsg;

        internal bool IsArmedForTesting => armed;
        internal bool SceneTransitioningForTesting => sceneTransitioning;
        internal int SettleCounterForTesting => settleCounter;
        internal bool DisabledForTesting => disabled;

        /// <summary>True once the first armed frame resolved channel paths + touched the
        /// lock/journal files. Stays false forever when unarmed (TryStartup is the only
        /// file-touching startup and runs only behind the armed gate), so it is the
        /// in-game inert-when-unarmed proof: no file access ever happened.</summary>
        internal bool StartupDoneForTesting => startupDone;

        /// <summary>
        /// Pure fail-closed env-gate predicate: ONLY the literal <c>"1"</c> arms the
        /// addon. <c>null</c> (unset), <c>"0"</c>, <c>"true"</c>, and <c>""</c> all stay
        /// inert. This is the security boundary that prevents the seam from ever shipping
        /// enabled by accident.
        /// </summary>
        internal static bool IsArmed(string envValue) => envValue == ArmValue;

        /// <summary>
        /// [M-A3 correction G1] Mirror of
        /// <see cref="Parsek.InGameTests.TestRunnerShortcut.ActiveRunnerForGating"/> for
        /// the OTHER direction: the H1 autorun fire gate ORs this in so a settle-fire
        /// never launches a second batch concurrent with an in-flight M-A2 command-seam
        /// RunTests batch. The two runners share the campaign-isolation baseline
        /// machinery, so overlapping an autorun batch with a seam batch could corrupt the
        /// save under test. True while ANY batch THIS SEAM started is running: the owned
        /// RunTests runner, or - since `UiAction op=run` (GUI-12) - the SETTINGS-launched
        /// runner WINDOW's own runner, which that op dispatches on. The global shortcut's
        /// runner is deliberately not read here: the fire gate ORs its own
        /// `runner.IsRunning` in already, and it is the same object.
        /// Null-safe and false when the seam never ran a batch (or is unarmed).
        /// </summary>
        internal static bool CommandRunnerIsRunningForGating
        {
            get
            {
                if (instance != null && instance.ownedRunner != null
                    && instance.ownedRunner.IsRunning)
                    return true;
                InGameTestRunner windowRunner = SettingsTestRunnerWindowRunner();
                return windowRunner != null && windowRunner.IsRunning;
            }
        }

        void Awake()
        {
            if (instance != null)
            {
                Destroy(gameObject);
                return;
            }
            instance = this;
            DontDestroyOnLoad(gameObject);

            // Read ONCE. The env var is the entire arm gate; it is never re-read.
            string envValue = Environment.GetEnvironmentVariable(EnvVarName);
            armed = IsArmed(envValue);

            if (armed)
            {
                ParsekLog.Info(Tag, "armed (PARSEK_TEST_COMMANDS=1)");
                // Before any save is loaded: a race save is marked when it arms the capture.
                FactCapture.NoteCommandSeamArmed();
                ParsekRaceContentGate.ArmForSeam();
                RaceModProbe.ArmForSeam();
                // Scene-scoped state only (no gameplay subscriptions), matching
                // TestRunnerShortcut: the addon tracks scene transitions purely for its
                // own safe-point gating.
                GameEvents.onGameSceneLoadRequested.Add(OnSceneChangeRequested);
                GameEvents.onLevelWasLoaded.Add(OnLevelWasLoaded);
                GameEvents.onFlightReady.Add(OnSeamFlightReady);
                // A step awaiting its completion expects the scene to stay: the claimed
                // player vessel's leave to the Space Center waits for it.
                ClaimedPlayerVesselLeave.SeamStepPendingProvider =
                    () => instance != null && instance.awaitingCompletion;
                // Parallel harness runs: move this window to the harness's virtual desktop
                // and hand the foreground back (PARSEK_AUTOMATION_DESKTOP_ID /
                // PARSEK_AUTOMATION_RETURN_FOREGROUND); one Info line, report-only.
                StartCoroutine(RunWindowPlacement());
            }
            else
            {
                ParsekLog.Verbose(Tag, $"inert: PARSEK_TEST_COMMANDS={FormatEnvForLog(envValue)}");
            }
        }

        void Update()
        {
            // Provably inert when unarmed: no polling, no file access - return on the
            // cached bool before any work.
            if (!armed) return;

            // First armed frame: resolve channel paths and acquire the lock. If we stood
            // down behind a live foreign lock, disabled is set and we do no channel work.
            if (!startupDone)
                TryStartup();
            if (disabled) return;

            if (settleCounter > 0)
            {
                settleCounter--;
                if (settleCounter == 0)
                    sceneTransitioning = false;
            }

            // Safe-point gate: never pump during LOADING, a scene transition / settle, or
            // an in-game test batch. (DecideDispatch re-checks these from DispatchState;
            // gating here avoids even reading the channel at an unsafe moment.)
            if (HighLogic.LoadedScene == GameScenes.LOADING) return;
            if (sceneTransitioning || settleCounter > 0) return;

            // A `WarpToUT detach=true` already answered OK; its warp keeps stepping the ladder
            // here, every safe-point frame, whatever the FIFO head is doing (a part-menu press,
            // a tank read, a held two-phase verb). Before the two-phase and batch gates below,
            // which would otherwise starve it.
            TickDetachedWarp();

            // Two-phase completion (RunTests / LoadGame) is checked BEFORE the batch gate:
            // RunTests must complete precisely when its owned batch stops running, which
            // the IsBatchRunning early return below would otherwise mask. While a two-phase
            // command awaits completion it holds the FIFO head, so no other command runs.
            if (awaitingCompletion)
            {
                TryCompleteTwoPhase();
                return;
            }

            // The batch gate, with the ONE opt-in relaxation `UiAction op=run await=false`
            // arms (see ParsekTestCommandAddon.UiRun.cs). Unarmed, this is the original
            // unconditional early return; armed, the pump runs and BuildDispatchState
            // decides PER HEAD VERB whether the gate still holds.
            //
            // A HELD VERB IS DEFERRED, NOT THE SAME AS BEFORE, and the difference is the
            // one this relaxation had to pay for: unarmed, the pump never ran at all, so no
            // deferral clock started; armed, a held head reaches the dispatcher, defers on
            // `batch-running` and would run out its budget. HandleDefer pins the clock for
            // exactly that pair, so a held verb waits as long as the batch takes instead of
            // ending TIMEOUT - see its comment.
            // Self-clearing, and keyed on the ARMED RUNNER rather than on "is any batch
            // running": the relaxation must not survive onto a batch this seam did not
            // start. ClearDetachedBatchRelaxation is the single clear site; the scene-change
            // handler and FlushAndQuit call it too, because a scene load destroys the
            // runner without its IsRunning ever reading false here.
            if (detachedBatchArmed && !DetachedBatchStillRunning())
                ClearDetachedBatchRelaxation("batch-stopped");

            if (IsBatchRunning() && !detachedBatchArmed) return;

            Pump();
        }

        /// <summary>Whether the batch the relaxation was armed for is still the one
        /// running. False once that runner stops or is gone, which is what makes the clear
        /// specific to THIS batch rather than to "any batch".</summary>
        private bool DetachedBatchStillRunning()
            => detachedBatchRunner != null && detachedBatchRunner.IsRunning;

        /// <summary>
        /// The SINGLE clear site for the relaxation, so every teardown path - the batch
        /// stopping, a scene load, a throw inside the pump, FlushAndQuit - lowers it the
        /// same way and logs why.
        /// </summary>
        internal void ClearDetachedBatchRelaxation(string reason)
        {
            if (!detachedBatchArmed && detachedBatchRunner == null) return;
            detachedBatchArmed = false;
            detachedBatchRunner = null;
            ParsekLog.Info(Tag, "batch gate relaxation cleared reason=" + (reason ?? "?")
                + " (the detached batch started by uiaction op=run await=false is over)");
        }

        /// <summary>
        /// Resolves the <c>DispatchState.BatchRunning</c> bit for ONE head verb, and logs
        /// the decision so a collected KSP.log says why a command waited.
        ///
        /// <para>Identical to <see cref="IsBatchRunning"/> unless
        /// <see cref="detachedBatchArmed"/> is set, which only
        /// <c>UiAction op=run await=false</c> does and only while that batch runs.</para>
        /// </summary>
        private bool ResolveBatchGateForHead(string verb)
        {
            if (!IsBatchRunning()) return false;
            if (!detachedBatchArmed) return true;

            if (TestCommandUiState.IsBatchGateRelaxableVerb(verb))
            {
                ParsekLog.InfoRateLimited(Tag, "batchgate-release|" + (verb ?? "?"),
                    $"batch gate released verb={verb ?? "?"} "
                    + "reason=nonmutating-verb-during-detached-batch (the batch was started "
                    + "by uiaction op=run await=false and this verb cannot perturb it)",
                    5.0);
                return false;
            }

            ParsekLog.InfoRateLimited(Tag, "batchgate-hold|" + (verb ?? "?"),
                $"batch gate held verb={verb ?? "?"} "
                + "reason=state-mutating-verb-during-detached-batch (it waits for the batch "
                + "started by uiaction op=run await=false to stop)",
                5.0);
            return true;
        }

        // ----- Startup: channel paths + lock + journal reconcile (P4.3 / P4.4) -----

        // Runs ONCE on the first armed frame. Resolves the four KSP-root channel paths,
        // decides lock ownership, then (if we own the channel) replays the journal and
        // reconciles crash-recovery leftovers and seeds the processed-id set.
        private void TryStartup()
        {
            startupDone = true;
            string root = KspRootPath();
            commandFilePath = Path.Combine(root, TestCommandChannelIo.CommandFileName);
            responseFilePath = Path.Combine(root, TestCommandChannelIo.ResponseFileName);
            journalFilePath = Path.Combine(root, TestCommandChannelIo.JournalFileName);
            lockFilePath = Path.Combine(root, TestCommandChannelIo.LockFileName);

            AcquireLock(root);
            if (disabled) return;

            ReplayAndReconcile();
        }

        // Replays the journal into a per-id phase map and applies each crash-recovery
        // action (DecideRecovery): DONE ids skip, EXECUTED ids re-ack, CLAIMED ids get an
        // INTERRUPTED terminal. Every journalled id is seeded into the processed set so a
        // re-read of its command line is a no-op. The command-file byte offset stays 0:
        // ids are deduped by the processed set, so a full rescan on the first poll is
        // correct and only happens once (steady state uses the offset + processed set).
        private void ReplayAndReconcile()
        {
            string content = null;
            try
            {
                if (File.Exists(journalFilePath))
                    content = File.ReadAllText(journalFilePath, Utf8NoBom);
            }
            catch (IOException ex)
            {
                ParsekLog.Warn(Tag, $"journal read failed: {ex.Message}");
            }
            catch (UnauthorizedAccessException ex)
            {
                ParsekLog.Warn(Tag, $"journal read failed (access denied): {ex.Message}");
            }

            List<string> lines = TestCommandJournal.SplitCompleteLines(content ?? string.Empty);
            journalPhases = TestCommandJournal.ReplayIntoPhaseMap(lines);

            // Capture the verb per id from CLAIMED lines for nicer recovery responses/logs.
            var verbs = new Dictionary<string, string>();
            foreach (string l in lines)
                if (TestCommandJournal.TryParseLine(l, out JournalLine jl) && !string.IsNullOrEmpty(jl.Verb))
                    verbs[jl.Id] = jl.Verb;

            int done = 0, executed = 0, claimed = 0;
            foreach (KeyValuePair<string, JournalPhase> kv in journalPhases)
            {
                string id = kv.Key;
                verbs.TryGetValue(id, out string verb);
                switch (TestCommandJournal.DecideRecovery(id, kv.Value))
                {
                    case RecoveryAction.Skip:
                        done++;
                        break;
                    case RecoveryAction.RewriteResponse:
                        executed++;
                        // Side effect ran; re-emit the ORIGINAL terminal response stored on the
                        // EXECUTED line (true RewriteResponse) so the orchestrator sees the real
                        // verdict/payload/msg, not a synthetic INTERRUPTED. A pre-enrichment /
                        // torn EXECUTED line with no stored fields falls back to the old ack.
                        if (TestCommandJournal.TryGetExecutedResponse(
                                lines, id, out string exVerdict, out var exPayload, out string exMsg))
                            WriteRecoveryTerminal(id, verb, exVerdict, exPayload, exMsg);
                        else
                            WriteRecoveryTerminal(id, verb, "INTERRUPTED", null, "recovered-executed");
                        break;
                    case RecoveryAction.Interrupted:
                        claimed++;
                        WriteRecoveryTerminal(id, verb, "INTERRUPTED", null, "interrupted-claimed");
                        break;
                }
                processedIds.Add(id);
            }

            ParsekLog.Info(Tag,
                $"journal replay: {done} done, {executed} executed-not-done (rewriting response), {claimed} claimed-not-executed (INTERRUPTED)");
        }

        // ----- Lock acquire / inspect (P4.3) -----

        // Reads any existing lock, decides ownership via the pure DecideLockOwnership with
        // a real Process.GetProcessById liveness probe, and either stands down (live
        // foreign owner) or writes our own lock line (acquire / reclaim / reclaim-crashed).
        private void AcquireLock(string root)
        {
            LockInfo existing = default;
            bool present = false;
            try
            {
                if (File.Exists(lockFilePath))
                {
                    string content = File.ReadAllText(lockFilePath, Utf8NoBom);
                    List<string> lines = TestCommandJournal.SplitCompleteLines(content);
                    // The lock is a single line; tolerate a missing trailing newline by
                    // falling back to the raw trimmed content.
                    string lockLine = lines.Count > 0 ? lines[0] : content.Trim();
                    present = LockFile.TryParseLockLine(lockLine, out existing);
                }
            }
            catch (IOException ex)
            {
                ParsekLog.Warn(Tag, $"lock read failed: {ex.Message}");
            }
            catch (UnauthorizedAccessException ex)
            {
                ParsekLog.Warn(Tag, $"lock read failed (access denied): {ex.Message}");
            }

            string ownSession = ParsekProcess.ProcessSessionId.ToString("N");
            double ownT = WallClockSeconds();
            LockOwnership decision = LockFile.DecideLockOwnership(
                existing, present, ownSession, ownT, livenessProbe);

            if (decision == LockOwnership.StandDown)
            {
                disabled = true;
                ParsekLog.Warn(Tag,
                    $"standing down: foreign live lock session={existing.Session} pid={existing.Pid} (alive) t={existing.T.ToString("R", CultureInfo.InvariantCulture)}");
                return;
            }
            if (decision == LockOwnership.ReclaimWithWarn)
            {
                ParsekLog.Warn(Tag,
                    $"reclaimed crashed lock session={existing.Session} pid={existing.Pid} (dead) t={existing.T.ToString("R", CultureInfo.InvariantCulture)}");
            }

            int pid = CurrentProcessId();
            string line = LockFile.FormatLockLine(ownSession, pid, ownT, root);
            try
            {
                File.WriteAllText(lockFilePath, line + "\n", Utf8NoBom);
                ParsekLog.Info(Tag, $"lock acquired session={ownSession} pid={pid}");
            }
            catch (IOException ex)
            {
                ParsekLog.Warn(Tag, $"lock write failed: {ex.Message}");
            }
            catch (UnauthorizedAccessException ex)
            {
                ParsekLog.Warn(Tag, $"lock write failed (access denied): {ex.Message}");
            }
        }

        // ----- Command-file reads (P4.3) -----

        // Reads whole new command lines appended since the persistent byte offset. Opens
        // the file share-all (FileShare.ReadWrite) so the orchestrator can keep appending;
        // advances the offset only over newline-terminated content (the pure
        // WholeLineByteCount rule), leaving a torn trailing fragment for the next poll.
        private List<string> ReadNewCommandLines()
        {
            var lines = new List<string>();
            if (string.IsNullOrEmpty(commandFilePath) || !File.Exists(commandFilePath))
                return lines;
            try
            {
                using (var fs = new FileStream(
                    commandFilePath, FileMode.Open, FileAccess.Read, FileShare.ReadWrite))
                {
                    long length = fs.Length;
                    TakeRestartedChannel(length); // shared boot only; see .SharedBoot.cs
                    if (length <= commandByteOffset)
                        return lines; // nothing new since the last poll
                    fs.Seek(commandByteOffset, SeekOrigin.Begin);
                    int toRead = checked((int)(length - commandByteOffset));
                    byte[] buffer = new byte[toRead];
                    int read = ReadFully(fs, buffer, toRead);
                    int whole = TestCommandChannelIo.WholeLineByteCount(buffer, read);
                    if (whole <= 0)
                        return lines; // only a torn trailing fragment so far
                    string chunk = Utf8NoBom.GetString(buffer, 0, whole);
                    lines = TestCommandJournal.SplitCompleteLines(chunk);
                    commandByteOffset += whole;
                }
            }
            catch (IOException ex)
            {
                ParsekLog.Warn(Tag, $"command read failed offset={commandByteOffset}: {ex.Message}");
            }
            return lines;
        }

        // ----- Response / journal appends (P4.3) -----

        private bool AppendResponse(string line, string id)
            => TryAppendLine(responseFilePath, line, "response", id);

        private bool AppendJournal(string line, string id)
            => TryAppendLine(journalFilePath, line, "journal", id);

        // Append one newline-terminated line with append+flush and bounded backoff retry.
        // On exhaustion returns false WITHOUT throwing; the caller leaves the id at
        // EXECUTED so the response is (re)written next frame / next restart, never
        // re-executed.
        private bool TryAppendLine(string path, string line, string kind, string id)
        {
            if (string.IsNullOrEmpty(path)) return false;
            for (int attempt = 1; attempt <= TestCommandChannelIo.MaxAppendAttempts; attempt++)
            {
                try
                {
                    using (var fs = new FileStream(
                        path, FileMode.Append, FileAccess.Write, FileShare.ReadWrite))
                    using (var writer = new StreamWriter(fs, Utf8NoBom))
                    {
                        writer.Write(line);
                        writer.Write('\n');
                        writer.Flush();
                    }
                    return true;
                }
                catch (IOException ex)
                {
                    ParsekLog.Warn(Tag, $"{kind} append failed id={id} attempt={attempt}: {ex.Message}");
                    if (!TestCommandChannelIo.ShouldRetryAppend(attempt, TestCommandChannelIo.MaxAppendAttempts))
                    {
                        ParsekLog.Error(Tag,
                            $"{kind} append giving up this frame id={id}; will retry (journal=EXECUTED)");
                        return false;
                    }
                    Thread.Sleep(TestCommandChannelIo.BackoffMillis(attempt));
                }
            }
            return false;
        }

        // ----- The pump (P4.4) -----

        // One poll: retry a stuck response, then read+enqueue new command lines, then make
        // and act on a single strict-FIFO head decision. Runs only at a safe point.
        private void Pump()
        {
            // Retry a terminal response append that exhausted its retries on a prior frame.
            // Covers EXECUTED single-phase acks AND the no-side-effect REJECTED/TIMEOUT/
            // INTERRUPTED acks (F6): the side effect (if any) already ran, so this never
            // re-executes. DONE is journaled only after the append finally lands.
            if (headPendingResponse)
            {
                if (!AppendResponse(headPendingResponseLine, headPendingResponseId))
                    return; // still failing; try again next frame
                headPendingResponse = false;
                WriteDoneAndAdvance(headPendingResponseId, headPendingResponseSeq,
                    headPendingResponseVerdict, headPendingResponseDequeues);
                return;
            }

            ReadAndEnqueue();

            if (pending.Count == 0) return;

            ParsedCommand head = pending.Peek();
            DispatchState state = BuildDispatchState(head);
            DispatchResult result = TestCommandDispatcher.DecideDispatch(head, state);

            switch (result.Decision)
            {
                case DispatchDecision.Execute:
                    ResetDeferTracking();
                    TestCommandDiagnostics.DispatchExecute(head.Id);
                    ExecuteHead(head); // owns its dequeue (terminal / pending-response)
                    break;
                case DispatchDecision.Reject:
                    ResetDeferTracking();
                    TestCommandDiagnostics.DispatchReject(head.Id, head.Verb, result.Reason);
                    // Dequeue is owned by the terminal completion (immediate, or deferred
                    // via the headPendingResponse retry if the ack append fails) so a
                    // REJECTED ack survives an append failure.
                    WriteTerminalNoSideEffect(head, "REJECTED", result.Reason);
                    break;
                case DispatchDecision.Interrupted:
                    ResetDeferTracking();
                    InterruptHead(head); // owns its dequeue via the terminal completion
                    break;
                case DispatchDecision.Defer:
                    if (string.Equals(result.Reason,
                            TestCommandDispatcher.AdministrationNotReadyDeferReason,
                            StringComparison.Ordinal))
                        EnsureHiddenAdministrationScreen(head.Id);
                    HandleDefer(head, result.Reason); // dequeues only on TIMEOUT
                    break;
            }
        }

        // Read new whole lines and enqueue parseable, not-yet-terminal commands (skipping
        // blank/comment lines and duplicate ids). Batch-counting per the house convention:
        // one rate-limited poll summary rather than a line per read.
        private void ReadAndEnqueue()
        {
            List<string> newLines = ReadNewCommandLines();
            int readCount = newLines.Count;
            int parsedCount = 0;

            foreach (string raw in newLines)
            {
                lineCounter++;
                ParsedCommand parsed = TestCommandParser.ParseLine(raw, lineCounter);
                if (parsed.Ignored) continue; // blank / comment: no response

                // Normalize the correlation id (real id, or line#<n> for a missing/garbage id).
                string id = parsed.Id ?? TestCommandParser.FallbackId(lineCounter);
                parsed.Id = id;

                if (processedIds.Contains(id) || queuedIds.Contains(id))
                {
                    TestCommandDiagnostics.Duplicate(id);
                    continue;
                }

                int argCount = parsed.Args != null ? parsed.Args.Count : 0;
                TestCommandDiagnostics.Receipt(id, parsed.Verb, argCount);
                queuedIds.Add(id);
                pending.Enqueue(parsed);
                parsedCount++;
            }

            if (readCount > 0 || pending.Count > 0)
            {
                string headVerb = pending.Count > 0 ? (pending.Peek().Verb ?? "?") : "none";
                ParsekLog.VerboseRateLimited(Tag, "poll",
                    $"poll: read={readCount} lines, parsed={parsedCount}, deferred-head={headVerb}", 5.0);
            }
        }

        // Execute the head verb: journal CLAIMED -> run the (stub) handler -> journal
        // EXECUTED -> append the terminal response -> journal DONE -> advance. At-most-once:
        // the side effect runs ONLY after CLAIMED durably lands, and a failed response
        // append is cached for retry WITHOUT re-executing.
        private void ExecuteHead(ParsedCommand head)
        {
            string id = head.Id;
            long seq = NextSeq();

            if (!WriteJournal(
                TestCommandJournal.FormatClaimed(id, seq, head.Verb ?? string.Empty, SessionId(), WallClockSeconds()),
                id, "CLAIMED"))
            {
                // Could not durably claim; do NOT run the side effect. Leave the head and
                // retry next frame (no side effect has run, so at-most-once holds).
                return;
            }

            TestCommandDiagnostics.ExecStart(id, head.Verb);
            ClearExecResult();
            // A clock-moving verb ends a running detached warp at 1x first, so the warp's
            // ladder cannot re-raise the rate after that verb's own jump.
            YieldDetachedWarpTo(head);
            try
            {
                InvokeExecutor(head);
            }
            catch (Exception ex)
            {
                // An executor threw: contain it as a terminal ERROR so the id completes and
                // the pump advances instead of the whole seam wedging on an unhandled throw.
                // The side effect already ran to the point of the throw and is journalled
                // CLAIMED; converting to a terminal (EXECUTED + response + DONE) preserves
                // at-most-once (a restart replay sees EXECUTED and never re-runs it).
                TestCommandExecution.ExceptionTerminal(ex.GetType().Name, out string exVerdict, out string exMsg);
                ParsekLog.Error(Tag, $"exec threw id={id} cmd={head.Verb}: {ex.GetType().Name}: {ex.Message}");
                // A throw out of the op=run arm can leave the flag set with no runner to
                // watch, so the relaxation is lowered on the containment path too: a gate
                // that stays relaxed after an unexplained throw is the one state nothing
                // else would clear.
                if (detachedBatchArmed && !DetachedBatchStillRunning())
                    ClearDetachedBatchRelaxation("executor-threw");
                EmitExecutedTerminal(id, seq, head.Verb, exVerdict, null, exMsg, dequeueHead: true);
                return;
            }
            string verdict = execVerdict ?? "ERROR";

            if (verdict == PendingVerdict)
            {
                // Two-phase (RunTests / LoadGame / InvokeRewind / AnswerMergeDialog /
                // TimeJump): the side effect was initiated; the terminal response + EXECUTED
                // journal are deferred until the operation settles (TryCompleteTwoPhase).
                // Journal stays at CLAIMED meanwhile, so a crash between here and completion
                // reports INTERRUPTED on restart. Head stays in the queue (strict FIFO) so
                // nothing else runs during the wait.
                awaitingCompletion = true;
                completionId = id;
                completionSeq = seq;
                completionVerb = head.Verb;
                completionStartedAt = WallClockSeconds();
                ArmActiveVesselWatch(id, head.Verb);
                TestCommandDiagnostics.ExecPending(id);
                return;
            }

            EmitExecutedTerminal(id, seq, head.Verb, verdict, execPayload, execMsg, dequeueHead: true);
        }

        // Shared single-phase terminal tail: journal EXECUTED, then append the response and
        // journal DONE + advance (or cache for retry WITHOUT re-executing). Used by
        // ExecuteHead, the exception-containment path, WriteTerminalNoSideEffect, and the
        // two-phase completion. dequeueHead is true when the id holds the FIFO head.
        private void EmitExecutedTerminal(
            string id, long seq, string verb, string verdict,
            List<KeyValuePair<string, string>> payload, string msg, bool dequeueHead)
        {
            WriteJournal(
                TestCommandJournal.FormatExecuted(id, seq, WallClockSeconds(), verdict, payload, msg),
                id, "EXECUTED");

            string line = TestCommandResponse.FormatResponseLine(
                id, verb, verdict, seq, CurrentUt(), payload, msg);
            TestCommandDiagnostics.ExecVerdict(id, verdict);
            FinishTerminalResponse(id, seq, verdict, line, dequeueHead);
        }

        // Append a terminal response line; on success journal DONE + advance, else cache it in
        // the headPendingResponse slot so the Pump-top retry re-appends it (WITHOUT
        // re-executing) and journals DONE only once it lands. dequeueHead controls whether a
        // successful landing advances the FIFO head (false for a startup recovery ack that was
        // never queued). This is the single ack-durability path for EVERY terminal outcome -
        // executed, no-side-effect REJECTED/TIMEOUT, INTERRUPTED, and startup recovery (F6).
        private void FinishTerminalResponse(
            string id, long seq, string verdict, string responseLine, bool dequeueHead)
        {
            if (AppendResponse(responseLine, id))
            {
                TestCommandDiagnostics.ResponseAppended(id, verdict);
                WriteDoneAndAdvance(id, seq, verdict, dequeueHead);
            }
            else
            {
                headPendingResponse = true;
                headPendingResponseLine = responseLine;
                headPendingResponseId = id;
                headPendingResponseSeq = seq;
                headPendingResponseVerdict = verdict;
                headPendingResponseDequeues = dequeueHead;
            }
        }

        // Journal DONE, mark the id processed, advance the FIFO head (when it owns it), and
        // (for FlushAndQuit) schedule the deferred quit now that the response + DONE are durable.
        private void WriteDoneAndAdvance(string id, long seq, string verdict, bool dequeueHead)
        {
            WriteJournal(TestCommandJournal.FormatDone(id, seq, verdict, WallClockSeconds()), id, "DONE");
            MarkProcessed(id);
            if (dequeueHead && pending.Count > 0) pending.Dequeue();
            MaybeScheduleQuit(id);
        }

        // ----- Two-phase completion (RunTests / LoadGame + M-C1 InvokeRewind /
        //        AnswerMergeDialog / TimeJump) -----

        // Called each safe-point frame while a two-phase command awaits completion. Contains
        // a throwing completion probe (e.g. a reflection invoke against a mid-teardown merge
        // dialog) as a terminal ERROR so the throw converts to a pump advance instead of
        // escaping Update, mirroring the exception containment in ExecuteHead.
        private void TryCompleteTwoPhase()
        {
            try
            {
                TryCompleteTwoPhaseCore();
            }
            catch (Exception ex)
            {
                string id = completionId; long seq = completionSeq; string verb = completionVerb;
                TestCommandExecution.ExceptionTerminal(ex.GetType().Name, out string exVerdict, out string exMsg);
                ParsekLog.Error(Tag, $"two-phase completion threw id={id} cmd={verb}: {ex.GetType().Name}: {ex.Message}");
                ClearTwoPhase();
                EmitExecutedTerminal(id, seq, verb, exVerdict, null, exMsg, dequeueHead: true);
            }
        }

        // The completion body: when the operation has settled it builds the terminal payload,
        // journals EXECUTED + response + DONE (advancing the head); otherwise it converts to
        // TIMEOUT once the verb's budget expires so a never-settling operation cannot wedge
        // the run.
        private void TryCompleteTwoPhaseCore()
        {
            double now = WallClockSeconds();

            // The shared active-vessel-loss guard runs BEFORE every per-verb completion: a
            // watched verb (TestCommandActiveVesselLoss) whose kerbal died mid-step ends
            // ERROR active-vessel-lost on this poll instead of waiting out its budget.
            if (TryFailPendingOnActiveVesselLoss(now))
                return;

            // LoadGame has its own bounded, observable completion (F2): a settled FLIGHT
            // scene -> OK, a settle-back to MAINMENU -> ERROR load-failed-returned-to-menu,
            // and the LoadGame budget -> ERROR load-timeout. It never falls through to the
            // generic awaiting-completion TIMEOUT below.
            if (completionVerb == "LoadGame")
            {
                TryCompleteLoadGame(now);
                return;
            }

            // M-C1 two-phase verbs each own a bounded, observable completion (like LoadGame)
            // and never fall through to the generic awaiting-completion TIMEOUT below.
            if (completionVerb == "InvokeRewind")
            {
                TryCompleteInvokeRewind(now);
                return;
            }
            if (completionVerb == "AnswerMergeDialog")
            {
                TryCompleteAnswerMergeDialog(now);
                return;
            }
            // Rewind-to-Launch (the OTHER rewind mechanism), in the sibling
            // ParsekTestCommandAddon.InvokeRewindToLaunch.cs partial. Same bounded-completion
            // contract, keyed on the rewind flags clearing in a settled SPACECENTER.
            if (completionVerb == "InvokeRewindToLaunch")
            {
                TryCompleteInvokeRewindToLaunch(now);
                return;
            }
            if (completionVerb == "TimeJump")
            {
                // Sibling Lane B provides TryCompleteTimeJump (routes through
                // TestCommandTimeJump.DecideJumpCompletion).
                TryCompleteTimeJump(now);
                return;
            }
            // GUI census: the capture poll. Its own bounded completion (the LoadGame
            // contract) - the file has to exist at a stable size before the terminal, so
            // a following step is ordered after the write.
            if (completionVerb == "CaptureScreenshot")
            {
                TryCompleteCaptureScreenshot(now);
                return;
            }
            // GUI census: the GUI-tree dump poll. Same bounded-completion contract, on the
            // recorder's own state rather than on a file stat: arming only asks for the
            // NEXT Repaint pass, which is recorded and then assembled + written from the
            // following LateUpdate, so the head is held until the recorder reports THIS
            // arm's dump written. Without that hold the next step would race the write -
            // and worse, would change the very UI the pending capture is about to record.
            if (completionVerb == "DumpGuiTree")
            {
                TryCompleteDumpGuiTree(now);
                return;
            }
            // The map-geometry pair, in the .DumpMapGeometry.cs / .MapCamera.cs partials:
            // the dump waits for its end-of-frame capture to write the file; the camera
            // waits until it sits at its distance from the new focus.
            if (completionVerb == "DumpMapGeometry")
            {
                TryCompleteDumpMapGeometry(now);
                return;
            }
            // MemoryProbe, in the .MemoryProbe.cs partial: the asset unload settles, then
            // the reading is taken and logged.
            if (completionVerb == TestCommandMemoryProbe.Verb)
            {
                TryCompleteMemoryProbe(now);
                return;
            }
            // FrameProbe, in the .FrameProbe.cs partial: one sample per polled frame until the
            // window is full, then the summary line.
            if (completionVerb == TestCommandFrameProbe.Verb)
            {
                TryCompleteFrameProbe(now);
                return;
            }
            if (completionVerb == TestCommandMapCamera.Verb)
            {
                TryCompleteMapCamera(now);
                return;
            }
            // RaceCommand action=sync, in the .RaceCommand.cs partial: the race's exchange has
            // nothing left to do; or action=press: the button is there.
            if (completionVerb == TestCommandRaceCommand.Verb)
            {
                TryCompleteRaceCommand(now);
                return;
            }
            // PartParitySweep, in the .PartParitySweep.cs partial: the step's coroutine
            // reports through its callback; the poll answers OK with its payload or ERROR.
            if (completionVerb == TestCommandPartParitySweep.VerbName)
            {
                TryCompletePartParitySweep(now);
                return;
            }
            // GUI census: the settle poll for the two-phase UiAction ops (the set is
        // TestCommandUiAction.OpIsTwoPhase, named there rather than counted here - an
        // earlier version of this comment carried a count that went stale twice)
            // (TestCommandUiAction.OpIsTwoPhase is the authority: open, rect, pointer,
            // find, expand, target). Same bounded-completion contract, but the
            // SIGNAL is not the same for all of them, which is why TryCompleteUiAction
            // routes two of them to their own polls:
            //   open / rect / expand / target  ONE DRAWN FRAME. Before a draw the
            //     read-back would compare the field with the value just written to it -
            //     and a window that force-closes itself on its first draw (SpawnControlUI
            //     with nothing in range) would report OK and then not be there.
            //   find     a CAPTURE arriving (the recorder flushes from LateUpdate, so the
            //     tree is not assembled until the frame AFTER the one that drew it).
            //   pointer  Unity's input state AGREEING with the OS cursor move, POLLED - a
            //     drawn frame says nothing about when the mouse was next sampled.
            if (completionVerb == "UiAction")
            {
                TryCompleteUiAction(now);
                return;
            }
            // StockScreen: the stock screen's own readiness signal plus a frame floor, so a
            // following CaptureScreenshot sees the rows the screen builds after its spawn.
            if (completionVerb == TestCommandStockScreen.Verb)
            {
                TryCompleteStockScreen(now);
                return;
            }
            // The editor scene route, in the ParsekTestCommandAddon.EditorRoute.cs partial:
            // a settled editor (plus the requested craft on the stage), and a settled
            // FLIGHT with the launched vessel active.
            if (completionVerb == TestCommandEditorRoute.GoToEditorVerb)
            {
                TryCompleteGoToEditor(now);
                return;
            }
            if (completionVerb == TestCommandEditorRoute.LaunchFromEditorVerb)
            {
                TryCompleteLaunchFromEditor(now);
                return;
            }
            if (completionVerb == "WarpToUT")
            {
                // The REAL warp's sibling partial. Its completion polls the advancing
                // clock, steps the rails ladder down on approach, and requires warp back
                // at rate index 0 before OK - so an OK terminal is proof the game is no
                // longer warped, and the timeout path forces rate 0 before its ERROR.
                TryCompleteWarpToUT(now);
                return;
            }

            // Player-workflow lane, same bounded-completion contract. StartLoopPlayback
            // REUSES TestCommandTimeJump.DecideJumpCompletion (its forward jump is the
            // same instantaneous clock set, watched at the LEAD-adjusted landed target);
            // EnterWatchMode waits on the watch read-back instead of the clock.
            if (completionVerb == "StartLoopPlayback")
            {
                TryCompleteStartLoopPlayback(now);
                return;
            }
            if (completionVerb == "EnterWatchMode")
            {
                TryCompleteEnterWatchMode(now);
                return;
            }

            // M-C2 EVA verbs: each owns a bounded, observable completion in the sibling
            // ParsekTestCommandAddon.Eva.cs partial and never falls through to the generic
            // awaiting-completion TIMEOUT below.
            if (completionVerb == "EvaExit")
            {
                TryCompleteEvaExit(now);
                return;
            }
            if (completionVerb == "PlantFlag")
            {
                TryCompletePlantFlag(now);
                return;
            }
            if (completionVerb == "EvaBoard")
            {
                TryCompleteEvaBoard(now);
                return;
            }
            // EVA-4: same contract, in the ParsekTestCommandAddon.EvaChute.cs partial.
            if (completionVerb == "EvaChuteDeploy")
            {
                TryCompleteEvaChuteDeploy(now);
                return;
            }
            // Coverage wave 10: the EVA ground-science place / pick-up, in the
            // ParsekTestCommandAddon.EvaGroundScience.cs partial.
            if (completionVerb == "EvaGroundScience")
            {
                TryCompleteEvaGroundScience(now);
                return;
            }
            // R12: the driven FLIGHT -> SPACECENTER exit, in the
            // ParsekTestCommandAddon.ExitToSpaceCenter.cs partial. Same bounded-completion
            // contract as LoadGame (it is the same scene-settle question).
            if (completionVerb == "ExitToSpaceCenter")
            {
                TryCompleteExitToSpaceCenter(now);
                return;
            }
            // The flight Esc-menu Quit to Main Menu, in the
            // ParsekTestCommandAddon.ExitToMainMenu.cs partial: completes on a settled main menu.
            if (completionVerb == TestCommandExitToMainMenu.Verb)
            {
                TryCompleteExitToMainMenu(now);
                return;
            }
            // FlushAndQuit stay=menu, in the .SharedBoot.cs partial: a settled main menu. The
            // quit and stay=flush forms are single-phase and never get here.
            if (completionVerb == TestCommandFlushAndQuit.Verb)
            {
                TryCompleteSharedBootMenuReturn(now);
                return;
            }
            // The D18 player-action pair, in the ParsekTestCommandAddon.RealSpawn.cs /
            // .Recover.cs partials: a spawn read-back and a stock recovery observed at the
            // Space Center, each with its own bounded completion.
            if (completionVerb == TestCommandRealSpawn.Verb)
            {
                TryCompleteRealSpawn(now);
                return;
            }
            if (completionVerb == TestCommandRecover.Verb)
            {
                TryCompleteRecover(now);
                return;
            }
            // TrackingStationRecover, in the .TrackingStationRecover.cs partial: a phased
            // walk through the Tracking Station and back, each step a stock control.
            if (completionVerb == TestCommandTrackingStationRecover.Verb)
            {
                TryCompleteTrackingStationRecover(now);
                return;
            }
            // TrackingStationTerminate, in the .TrackingStationTerminate.cs partial: select,
            // Delete, confirm, each a stock control.
            if (completionVerb == TestCommandTrackingStationTerminate.Verb)
            {
                TryCompleteTrackingStationTerminate(now);
                return;
            }
            // TrackingStationWarpToSpawn, in the .TrackingStationWarpToSpawn.cs partial: the
            // popup, its button, then the ship and stock's selection.
            if (completionVerb == TestCommandTrackingStationWarpToSpawn.Verb)
            {
                TryCompleteTrackingStationWarpToSpawn(now);
                return;
            }
            // DifficultySettings, in the .DifficultySettings.cs partial: the change's dialog.
            if (completionVerb == TestCommandDifficultySettings.Verb)
            {
                TryCompleteDifficultySettings(now);
                return;
            }
            // The Tracking Station route, in the .TrackingStationRoute.cs partial: the stock
            // control pressed once usable, answered once the destination scene settled.
            if (completionVerb == TestCommandTrackingStationRoute.GoVerb
                || completionVerb == TestCommandTrackingStationRoute.LeaveVerb)
            {
                TryCompleteTrackingStationRoute(now);
                return;
            }
            // SimulateStockSwitchClick site=ts / site=ksc, in the .SimulateSwitchClickFly.cs
            // partial: a stock Fly pressed in its own scene, answered once the FLIGHT load
            // settled and the armed intent was spent. site=map never reaches here (single-phase).
            if (completionVerb == "SimulateStockSwitchClick")
            {
                TryCompleteSwitchClickFly(now);
                return;
            }
            // KscMarkerRecover, in the .KscMarkerRecover.cs partial: the vessel's Space
            // Center marker, opened and its Recover pressed, with no scene change.
            if (completionVerb == TestCommandKscMarkerRecover.Verb)
            {
                TryCompleteKscMarkerRecover(now);
                return;
            }
            // CleanVessel, in the .CleanVessel.cs partial: stock's auto-clean of a named
            // unloaded vessel, answered once its recovery was observed and it is gone.
            if (completionVerb == TestCommandCleanVessel.Verb)
            {
                TryCompleteCleanVessel(now);
                return;
            }
            // CheatTeleport, in the .CheatTeleport.cs partial: confirm=1 answers once the
            // teleport test mode recorded the replay (or why it did not run).
            if (completionVerb == TestCommandCheatTeleport.Verb)
            {
                TryCompleteCheatTeleport(now);
                return;
            }
            // KrashPractice, in the .KrashPractice.cs partial: answers once the scene the op ends
            // in stood still, with the practice running or over.
            if (completionVerb == TestCommandKrashPractice.Verb)
            {
                TryCompleteKrashPractice(now);
                return;
            }
            // MenusKey, in the .MenusKey.cs partial: op=press answers once Unity read the
            // posted key down and up again.
            if (completionVerb == TestCommandMenusKey.Verb)
            {
                TryCompleteMenusKey(now);
                return;
            }
            // ReFlyRevert, in the .ReFlyRevert.cs partial: the Esc menu's Revert during a
            // live Re-Fly, answered on the chosen button's outcome.
            if (completionVerb == TestCommandReFlyRevert.Verb)
            {
                TryCompleteReFlyRevert(now);
                return;
            }
            // RevertToLaunch, in the .RevertToLaunch.cs partial: stock's plain Revert to
            // Launch, answered once the NEW flight scene settled.
            if (completionVerb == TestCommandRevertToLaunch.Verb)
            {
                TryCompleteRevertToLaunch(now);
                return;
            }
            // DriveVessel, in the .DriveVessel.cs partial: the drive ends once the game clock
            // covered the requested span, OK only when the vessel really moved.
            if (completionVerb == TestCommandDriveVessel.Verb)
            {
                TryCompleteDriveVessel(now);
                return;
            }
            // CrewTransfer, in the .CrewTransfer.cs partial: OK once stock dismissed its
            // transfer with the kerbal moved.
            if (completionVerb == TestCommandCrewTransfer.Verb)
            {
                TryCompleteCrewTransfer(now);
                return;
            }
            // The external command seat pair, in the .EvaSeat.cs partial: OK once the seat
            // move landed and held past Parsek's dock-merge confirmation window.
            if (completionVerb == TestCommandEvaSeat.BoardVerb)
            {
                TryCompleteEvaSeatBoard(now);
                return;
            }
            if (completionVerb == TestCommandEvaSeat.LeaveVerb)
            {
                TryCompleteEvaSeatLeave(now);
                return;
            }
            // NewGame, in the .NewGame.cs partial: the main menu settles (create the game),
            // then the Space Center settles on it. RaceSetup creates a race's game there instead.
            if (completionVerb == TestCommandNewGame.Verb || completionVerb == TestCommandRaceSetup.Verb)
            {
                TryCompleteNewGame(now);
                return;
            }

            // LaunchSiteProbe, in the .LaunchSiteProbe.cs partial: OK once a dialog button was
            // pressed and the result settled.
            if (completionVerb == TestCommandLaunchSiteProbe.Verb)
            {
                TryCompleteLaunchSiteProbe(now);
                return;
            }

            // PickUpFlag, in the .PickUpFlag.cs partial: presses stock's FlagSite.PickUp and
            // answers once the flag vessel is gone.
            if (completionVerb == TestCommandPickUpFlag.Verb)
            {
                TryCompletePickUpFlag(now);
                return;
            }

            // RenameVessel rec=, in the .RenameGhost.cs partial: presses the ghost's stock rename
            // dialog once it built its controls and answers with what the accept did.
            if (completionVerb == TestCommandRenameVessel.Verb)
            {
                TryCompleteRenameGhost(now);
                return;
            }

            // EvaMove, in the .EvaMove.cs partial: holds the input until the step's end UT,
            // releases it, presses a requested stow and answers once the scene settles.
            if (completionVerb == TestCommandEvaMove.Verb)
            {
                TryCompleteEvaMove(now);
                return;
            }

            // FarWatch, in the .FarWatch.cs partial: start answers at Following, stop at Idle.
            if (completionVerb == TestCommandFarWatch.Verb)
            {
                TryCompleteFarWatch(now);
                return;
            }

            // Rewatch, in the .Rewatch.cs partial: start answers at Watching, stop once the
            // cold return's Space Center settled.
            if (completionVerb == TestCommandRewatch.Verb)
            {
                TryCompleteRewatch(now);
                return;
            }

            bool done = false;
            string verdict = null;
            List<KeyValuePair<string, string>> payload = null;
            string msg = null;

            if (completionVerb == "RunTests")
            {
                if (ownedRunner != null && !ownedRunner.IsRunning && multiCategoryCurrent != null)
                {
                    // Multi-category: the token that just settled is folded first, then
                    // either the next token is dispatched (still pending, same
                    // completion budget) or the aggregate line closes the sequence.
                    FoldSettledMultiCategoryBatch();
                    if (multiCategoryPending.Count > 0)
                    {
                        string next = multiCategoryPending[0];
                        multiCategoryPending.RemoveAt(0);
                        multiCategoryCurrent = next;
                        ownedRunner.ResetResults();
                        WarnIfCategoryMatchesNoTests(next);
                        ParsekLog.Info(Tag,
                            $"runtests multi-category next category={next} "
                            + $"remaining={multiCategoryPending.Count.ToString(CultureInfo.InvariantCulture)} "
                            + $"isolated={Bool(multiCategoryIsolated)}");
                        ownedRunner.RunBatchSelector(next, multiCategoryIsolated);
                        return;
                    }
                    AutorunHooks.MultiCategoryBatchTally tally = multiCategoryTally;
                    ParsekLog.Info(InGameTestRunner.BatchCompleteLogTag, InGameTestRunner.FormatBatchCompleteLine(
                        tally.Total, tally.Passed, tally.Failed, tally.Skipped,
                        $"multi:{tally.Batches.ToString(CultureInfo.InvariantCulture)}",
                        HighLogic.LoadedScene.ToString()));
                    payload = TestCommandRunTests.BuildResultPayload(tally.Passed, tally.Failed, tally.Skipped);
                    verdict = "OK";
                    done = true;
                    ParsekLog.Info(Tag,
                        $"runtests complete passed={tally.Passed} failed={tally.Failed} skipped={tally.Skipped} "
                        + $"multi={tally.Batches} results={TestCommandRunTests.ResultsFileName}");
                    ClearMultiCategoryState();
                }
                else if (ownedRunner == null || !ownedRunner.IsRunning)
                {
                    int passed = ownedRunner != null ? ownedRunner.Passed : 0;
                    int failed = ownedRunner != null ? ownedRunner.Failed : 0;
                    int skipped = ownedRunner != null ? ownedRunner.Skipped : 0;
                    payload = TestCommandRunTests.BuildResultPayload(passed, failed, skipped);
                    verdict = "OK";
                    done = true;
                    ParsekLog.Info(Tag,
                        $"runtests complete passed={passed} failed={failed} skipped={skipped} results={TestCommandRunTests.ResultsFileName}");
                }
            }

            if (!done)
            {
                double budget = DeferralBudget.BudgetSeconds(completionVerb);
                if (DeferralBudget.ShouldTimeout(completionStartedAt, now, budget))
                {
                    TestCommandDiagnostics.Timeout(completionId, completionVerb, now - completionStartedAt, "awaiting-completion");
                    string tid = completionId; long tseq = completionSeq; string tverb = completionVerb;
                    ClearTwoPhase();
                    EmitExecutedTerminal(tid, tseq, tverb, "TIMEOUT", null, "awaiting-completion", dequeueHead: true);
                }
                return;
            }

            string cid = completionId; long cseq = completionSeq; string cverb = completionVerb;
            ClearTwoPhase();
            EmitExecutedTerminal(cid, cseq, cverb, verdict, payload, msg, dequeueHead: true);
        }

        // Bounded two-phase LoadGame completion (F2). Routes the settled scene / game-loaded
        // / elapsed truth through the pure TestCommandLoadGame.DecideLoadCompletion so a
        // failed load (NRE in FlightDriver.Start on an incompatible save that dumps back to
        // MAINMENU) or a never-settling load produces a terminal ERROR the harness can
        // classify as a driver-INVALID, instead of the completion hanging PENDING to the
        // harness run budget. StillWaiting keeps holding the FIFO head.
        private void TryCompleteLoadGame(double now)
        {
            double elapsed = now - completionStartedAt;
            double budget = DeferralBudget.BudgetSeconds("LoadGame");
            TestCommandScene scene = MapScene(HighLogic.LoadedScene);
            bool gameLoaded = HighLogic.CurrentGame != null;

            // FLIGHT route: the scene settling is not the end of the load. Read whether the
            // NEW ParsekFlight saw onFlightReady and whether the active vessel unpacked, and
            // how long it has been since the scene arrived (LOADGAME-COMPLETES-BEFORE-ONFLIGHTREADY).
            bool flightReady = false;
            bool unpacked = false;
            double flightWait = 0.0;
            Vessel activeForLoad = null;
            if (loadExpectedScene == TestCommandScene.Flight
                && scene == TestCommandScene.Flight && gameLoaded && loadSceneChangeSeen)
            {
                ParsekFlight flight = ParsekFlight.Instance;
                int currentFlightId = flight != null ? flight.GetInstanceID() : 0;
                bool inertGame = ParsekGameModeGate.IsInertForCurrentGame;
                flightReady = TestCommandLoadGame.ResolveFlightReady(
                    inertGame,
                    TestCommandLoadGame.IsFlightReadyForThisLoad(
                        currentFlightId, loadPrevFlightInstanceId, flight != null && flight.FlightReadyObserved),
                    loadSeamFlightReadyObserved);
                activeForLoad = FlightGlobals.ActiveVessel;
                unpacked = activeForLoad != null && activeForLoad.loaded && !activeForLoad.packed;
                if (loadFlightArrivedAt < 0.0)
                {
                    loadFlightArrivedAt = now;
                    ParsekLog.Verbose(Tag,
                        $"loadgame flight scene settled save={loadGameSave ?? string.Empty} inertGame={(inertGame ? "true" : "false")} flightReady={(flightReady ? "true" : "false")} unpacked={(unpacked ? "true" : "false")} elapsed={elapsed.ToString("F2", CultureInfo.InvariantCulture)}s");
                }
                flightWait = now - loadFlightArrivedAt;
            }

            LoadCompletionDecision decision =
                TestCommandLoadGame.DecideLoadCompletion(
                    elapsed, scene, gameLoaded, budget, loadExpectedScene,
                    flightReady, unpacked, flightWait, loadSceneChangeSeen);

            if (decision == LoadCompletionDecision.StillWaiting)
                return;
            if (decision == LoadCompletionDecision.AwaitingFlightReady)
            {
                loadFlightReadyWaitFrames++;
                return;
            }

            TestCommandScene expected = loadExpectedScene;
            int waitedFrames = loadFlightReadyWaitFrames;
            loadInFlight = false;
            loadExpectedScene = TestCommandScene.Flight;
            loadPrevFlightInstanceId = 0;
            loadFlightArrivedAt = -1.0;
            loadFlightReadyWaitFrames = 0;
            string id = completionId; long seq = completionSeq; string verb = completionVerb;
            ClearTwoPhase();

            switch (decision)
            {
                case LoadCompletionDecision.CompleteOk:
                {
                    string sceneName = HighLogic.LoadedScene.ToString();
                    List<KeyValuePair<string, string>> payload =
                        TestCommandLoadGame.BuildCompletePayload(sceneName, loadGameSave);
                    if (waitedFrames > 0)
                        ParsekLog.Info(Tag, TestCommandLoadGame.FormatFlightReadyWaitLine(
                            waitedFrames, flightWait, loadGameSave,
                            activeForLoad != null ? activeForLoad.vesselName : null));
                    ParsekLog.Info(Tag,
                        $"loadgame complete scene={sceneName} save={loadGameSave ?? string.Empty} game-loaded=true expected={expected}");
                    EmitExecutedTerminal(id, seq, verb, "OK", payload, null, dequeueHead: true);
                    break;
                }
                case LoadCompletionDecision.LoadFailedMenu:
                {
                    ParsekLog.Error(Tag,
                        $"loadgame failed-returned-to-menu save={loadGameSave ?? string.Empty} scene={scene} expected={expected} elapsed={elapsed.ToString("F1", CultureInfo.InvariantCulture)}s");
                    EmitExecutedTerminal(id, seq, verb, "ERROR", null, "load-failed-returned-to-menu", dequeueHead: true);
                    break;
                }
                case LoadCompletionDecision.LoadTimeout:
                {
                    TestCommandDiagnostics.Timeout(id, verb, elapsed, "load-timeout");
                    ParsekLog.Error(Tag,
                        $"loadgame timeout save={loadGameSave ?? string.Empty} scene={scene} expected={expected} sceneChangeSeen={(loadSceneChangeSeen ? "true" : "false")} elapsed={elapsed.ToString("F1", CultureInfo.InvariantCulture)}s");
                    EmitExecutedTerminal(id, seq, verb, "ERROR", null, "load-timeout", dequeueHead: true);
                    break;
                }
                case LoadCompletionDecision.FlightReadyTimeout:
                {
                    TestCommandDiagnostics.Timeout(id, verb, elapsed, TestCommandLoadGame.FlightReadyTimeoutReason);
                    ParsekLog.Error(Tag,
                        $"loadgame flight-ready timeout save={loadGameSave ?? string.Empty} flightReady={(flightReady ? "true" : "false")} unpacked={(unpacked ? "true" : "false")} activeVessel={(activeForLoad != null ? activeForLoad.vesselName : "(none)")} waitedFrames={waitedFrames} waited={flightWait.ToString("F1", CultureInfo.InvariantCulture)}s elapsed={elapsed.ToString("F1", CultureInfo.InvariantCulture)}s");
                    EmitExecutedTerminal(id, seq, verb, "ERROR", null, TestCommandLoadGame.FlightReadyTimeoutReason, dequeueHead: true);
                    break;
                }
            }
        }

        private void ClearTwoPhase()
        {
            awaitingCompletion = false;
            // A FrameProbe window never outlives its command (a completion throw clears the
            // two-phase state through here).
            ResetFrameProbeState();
            ClearActiveVesselWatch();
            completionId = null;
            completionVerb = null;
            rewindRpArg = null;
            rewindSlotArg = null;
            mergeAnswerApplied = false;
            mergeAnswerResult = null;
            mergeAnswerDrivePending = false;
            mergeAnswerExit = ReFlyConclusionExit.SpaceCenter;
            // A LaunchFromEditor lock wait must never outlive its command (a gate throw
            // clears the two-phase state through here).
            launchFromEditorLockWait = false;
            launchFromEditorSiteArg = null;
            launchFromEditorPrevFlightInstanceId = 0;
            launchFromEditorVesselReadyAt = -1.0;
            launchFromEditorFlightReadyWaitFrames = 0;
            // The EvaGroundScience key press must never outlive its command.
            EvaJumpKeyPressInjection.Remove();
            // So must the EvaGroundScience construction press and pose.
            EvaConstructionInputInjection.Remove();
            // A MenusKey key posted down must never outlive its command either.
            ResetMenusKeyState();
            // Recover's two stock-event listeners and its unlock wait must never outlive its
            // command either.
            RemoveRecoverListeners();
            recoverUnlockWait = false;
            recoverAcceptReFlyDialog = false;
            recoverIntoReFlyDialog = false;
            RemoveTsRecoverListeners();
            RemoveKscRecoverListeners();
            RemoveTsTerminateListener();
            RemoveCleanVesselListeners();
            // A difficulty dialog left open holds every control lock.
            ResetDifficultySettingsState();
            // A fly-site click's scene-load listener must never outlive its command either.
            RemoveFlyClickListener();
            // A DriveVessel callback must never outlive its command either: a stale one
            // would keep a vessel's wheels driven.
            RemoveDriveVesselCallback();
            // A CrewTransfer prompt must never outlive its command either: it holds a control
            // lock until dismissed.
            RemoveCrewTransferState();
            // A seat move's references must never outlive its command either.
            ResetEvaSeatState();
            // So must a new game's phase state.
            ResetNewGameState();
            // A launch-site probe's references must never outlive its command either.
            ResetLaunchSiteProbeState();
            // So must a flag pick-up's.
            ResetPickUpFlagState();
            // And a ghost rename's: a dialog it left open holds every control lock.
            ResetRenameGhostState();
            // And an EVA move's input drive: an armed drive would keep feeding the kerbal.
            ResetEvaMoveState();
            // A multi-category RunTests that ends by TIMEOUT or by a completion
            // exception must not leave its token queue armed for the next RunTests to
            // inherit; the sequence is over the moment the two-phase state is.
            ClearMultiCategoryState();
            // The TimeJump completion fields (jumpTargetUt / jumpStartUt /
            // jumpSettleFramesRemaining) are not cleared here: they are re-armed wholesale at
            // the start of every TimeJumpImpl Execute (sibling partial), so a stale value can
            // never be read across commands. The player-workflow lane's fields
            // (loopPlayback* / watch*) follow the same contract, re-armed wholesale in
            // StartLoopPlaybackImpl / EnterWatchModeImpl.
        }

        // Deferred one-frame quit for FlushAndQuit: scheduled only after the response +
        // journal DONE are durable, so a killed process never loses the quit's ack.
        private void MaybeScheduleQuit(string id)
        {
            if (!pendingQuit || id != quitId) return;
            pendingQuit = false;
            // The process is going away: nothing can clear the relaxation afterwards, and a
            // stale flag in a crash-recovered state file would be read as "a batch this
            // seam started is live" by the next process.
            ClearDetachedBatchRelaxation("flush-and-quit");
            ParsekLog.Info(Tag, $"flushandquit: scheduling Application.Quit (deferred one frame) id={id}");
            StartCoroutine(DeferredQuit());
        }

        private System.Collections.IEnumerator DeferredQuit()
        {
            yield return null;
            ParsekLog.Info(Tag, "flushandquit: Application.Quit");
            Application.Quit();
        }

        // A terminal outcome with NO side effect (REJECTED / TIMEOUT): journal CLAIMED, then
        // route through EmitExecutedTerminal (EXECUTED + response + DONE) so the ack survives an
        // append failure via the headPendingResponse retry (F6) and DONE lands only after the
        // response does. dequeueHead=true: the id owns the FIFO head.
        private void WriteTerminalNoSideEffect(ParsedCommand head, string verdict, string msg)
        {
            string id = head.Id;
            string verb = head.Verb ?? string.Empty;
            long seq = NextSeq();
            WriteJournal(TestCommandJournal.FormatClaimed(id, seq, verb, SessionId(), WallClockSeconds()), id, "CLAIMED");
            // The head never executed, so the screen its administration-not-ready defer hosted
            // has no other release (no-op for every other verb).
            ReleaseHiddenAdministrationScreen(verdict);
            EmitExecutedTerminal(id, seq, verb, verdict, null, msg, dequeueHead: true);
        }

        // Crash-recovery INTERRUPTED at the live head (journal already CLAIMED for this id, so
        // no EXECUTED is written). Routes the ack through FinishTerminalResponse so an append
        // failure is retried and DONE lands only after the response (F6). Mostly defensive:
        // such ids are usually seeded into the processed set at startup and filtered first.
        private void InterruptHead(ParsedCommand head)
        {
            string id = head.Id;
            TestCommandDiagnostics.DispatchInterrupted(id, JournalPhase.Claimed);
            ReleaseHiddenAdministrationScreen("INTERRUPTED");
            long seq = NextSeq();
            string line = TestCommandResponse.FormatResponseLine(
                id, head.Verb ?? string.Empty, "INTERRUPTED", seq, CurrentUt(), null, "interrupted-claimed");
            FinishTerminalResponse(id, seq, "INTERRUPTED", line, dequeueHead: true);
        }

        // Startup crash-recovery terminal (from ReplayAndReconcile). The id was never queued so
        // dequeueHead=false, but the ack still routes through FinishTerminalResponse so an append
        // failure is retried on the first Pump and DONE lands only after the response (F6). For
        // the RewriteResponse (EXECUTED) case the ORIGINAL verdict/payload/msg are supplied so the
        // rewritten line is byte-equivalent to the pre-crash response; the CLAIMED case keeps the
        // synthetic interrupted-claimed ack.
        private void WriteRecoveryTerminal(
            string id, string verb, string verdict,
            List<KeyValuePair<string, string>> payload, string msg)
        {
            long seq = NextSeq();
            string line = TestCommandResponse.FormatResponseLine(
                id, verb ?? string.Empty, verdict, seq, CurrentUt(), payload, msg);
            FinishTerminalResponse(id, seq, verdict, line, dequeueHead: false);
        }

        // Head deferral + per-command TIMEOUT conversion. The head tracks when it first
        // began deferring; once (now - start) exceeds the verb's budget it converts to a
        // TIMEOUT terminal (carrying the last defer reason) and the pump advances so a
        // never-satisfiable command never wedges the run.
        private void HandleDefer(ParsedCommand head, string reason)
        {
            double now = WallClockSeconds();
            if (deferHeadId != head.Id)
            {
                deferHeadId = head.Id;
                deferStartedAtSeconds = now;
                TestCommandDiagnostics.DispatchDefer(head.Id, reason);
            }
            else
            {
                TestCommandDiagnostics.DispatchDeferRepeat(head.Id, reason);
            }
            lastDeferReason = reason;

            // D1: a head the DETACHED-BATCH relaxation is holding is not running out of
            // time, it is waiting for a batch whose length the lane chose. Before the
            // relaxation existed this pair could not occur - Update returned before the
            // pump while any batch ran, so no clock ever started for `batch-running` - and
            // leaving the clock running would have ended the closing FlushAndQuit as a
            // TIMEOUT on any category longer than the 60 s default, i.e. the process would
            // never quit. Pinned rather than exempted from the timeout check, so the moment
            // the relaxation clears the ordinary budget resumes from now rather than from a
            // start that is already minutes old.
            if (detachedBatchArmed && string.Equals(
                    reason, TestCommandDispatcher.BatchRunningDeferReason,
                    StringComparison.Ordinal))
            {
                deferStartedAtSeconds = now;
                return;
            }

            double budget = DeferralBudget.BudgetSeconds(head.Verb);
            if (DeferralBudget.ShouldTimeout(deferStartedAtSeconds, now, budget))
            {
                TestCommandDiagnostics.Timeout(head.Id, head.Verb, now - deferStartedAtSeconds, lastDeferReason);
                // Dequeue is owned by the terminal completion (immediate or via the
                // headPendingResponse retry), so the TIMEOUT ack survives an append failure.
                WriteTerminalNoSideEffect(head, "TIMEOUT", lastDeferReason);
                ResetDeferTracking();
            }
        }

        private void ResetDeferTracking() => deferHeadId = null;

        private DispatchState BuildDispatchState(ParsedCommand head)
        {
            JournalPhase phase = JournalPhase.None;
            if (journalPhases != null && head.Id != null)
                journalPhases.TryGetValue(head.Id, out phase);

            ParsekFlight flight = ParsekFlight.Instance;
            ParsekScenario scenario = ParsekScenario.Instance;
            bool markerLive = scenario != null && scenario.ActiveReFlySessionMarker != null;
            SampleWarpPhysicsHold(head, out bool warpHoldOnly, out double warpHoldSeconds);
            SampleFarWatchPhysicsHold(head, out bool farWatchShipHold, out double farWatchHoldSeconds);
            return new DispatchState
            {
                Scene = MapScene(HighLogic.LoadedScene),
                GameLoaded = HighLogic.CurrentGame != null,
                SettingsPresent = ParsekSettings.Current != null,
                Recording = ParsekFlight.HasLiveRecorderForTagging(),
                HasTree = flight != null && flight.HasActiveTree,
                Transitioning = sceneTransitioning,
                SettleCounter = settleCounter,
                BatchRunning = ResolveBatchGateForHead(head.Verb),
                LoadInFlight = loadInFlight,
                // M-C1 seam-verb bits.
                ReFlyMergeDialogPresent = markerLive && FindReFlyMergePopup() != null,
                ActiveReFlyMarker = markerLive,
                MergeJournalInFlight = scenario != null && scenario.ActiveMergeJournal != null,
                CareerPresent = IsCareerReady(head),
                RnDPresent = IsResearchReady(),
                AtSpaceCenter = HighLogic.LoadedScene == GameScenes.SPACECENTER,
                KscStructuresSettling = head.Verb == "KscAction"
                    && (HighLogic.LoadedScene == GameScenes.SPACECENTER
                        || HighLogic.LoadedScene == GameScenes.FLIGHT)
                    && TestCommandKscAction.LiveStructuresSettling(),
                StrategyAdministrationReady = KSP.UI.Screens.Administration.Instance != null,
                // M-C2 EVA seam-verb bits.
                ActiveVesselIsEva = FlightGlobals.ActiveVessel != null && FlightGlobals.ActiveVessel.isEVA,
                StructuralSplitPending = flight != null && flight.StructuralSplitPending,
                FlightEvaPresent = IsFlightEvaPresent(),
                GhostChainsPending = HighLogic.LoadedScene == GameScenes.FLIGHT
                    && (flight == null || !flight.FlightReadyObserved),
                WarpPhysicsHoldOnly = warpHoldOnly,
                WarpPhysicsHoldSeconds = warpHoldSeconds,
                FarWatchShipPhysicsHold = farWatchShipHold,
                FarWatchShipPhysicsHoldSeconds = farWatchHoldSeconds,
                JournalPhase = phase,
                // Far watch: the H7 refusal while a drone exists or the controller runs.
                FarWatchActive = CameraDroneIdentity.Exists
                    || (flight != null && flight.farWatch != null && flight.farWatch.IsRunning),
                RewatchRunning = RewatchHooks.CallIsRunning(),
            };
        }

        // A command must never execute while ANY in-game test batch runs: the addon's own
        // RunTests runner, the interactive Ctrl+Shift+T shortcut runner (F5), OR the
        // SETTINGS-launched runner window's. All three share the campaign-isolation baseline
        // machinery, so overlapping a command with any of their batches could corrupt the
        // save under test.
        //
        // The third was added with `UiAction op=run` (GUI-12), which dispatches a batch on
        // whichever runner window it names: before that, the Settings-launched window's
        // runner was reachable only by a human clicking Run in a window an unattended run
        // never opened, so its absence here was unreachable rather than wrong. It is
        // reachable now, and a gate that knew only two of the three runners would let the
        // next command execute in the middle of the batch this seam itself started.
        private bool IsBatchRunning()
        {
            if (ownedRunner != null && ownedRunner.IsRunning) return true;
            InGameTestRunner shortcutRunner = TestRunnerShortcut.ActiveRunnerForGating;
            if (shortcutRunner != null && shortcutRunner.IsRunning) return true;
            InGameTestRunner windowRunner = SettingsTestRunnerWindowRunner();
            return windowRunner != null && windowRunner.IsRunning;
        }

        /// <summary>The SETTINGS-launched test-runner window's own runner, or null when
        /// ParsekUI has no host in this scene or the window has never drawn. Reached through
        /// ParsekUI.ActiveInstance exactly as every UiAction row does.</summary>
        private static InGameTestRunner SettingsTestRunnerWindowRunner()
        {
            ParsekUI ui = ParsekUI.ActiveInstance;
            TestRunnerUI window = ui != null ? ParsekWindowSet.Of(ui).GetTestRunnerUI() : null;
            return window != null ? window.RunnerForTesting : null;
        }

        private static TestCommandScene MapScene(GameScenes scene)
        {
            switch (scene)
            {
                case GameScenes.LOADING: return TestCommandScene.Loading;
                case GameScenes.MAINMENU: return TestCommandScene.MainMenu;
                case GameScenes.SPACECENTER: return TestCommandScene.SpaceCenter;
                case GameScenes.EDITOR: return TestCommandScene.Editor;
                case GameScenes.FLIGHT: return TestCommandScene.Flight;
                case GameScenes.TRACKSTATION: return TestCommandScene.TrackingStation;
                default: return TestCommandScene.Other;
            }
        }

        // ----- Executor: all ten v1 verbs (P5.1 - P5.8) -----
        // The addon implements ITestCommandExecutor; each method delegates to its verb
        // body (below). The bodies stash their verdict/payload/msg via SetExecResult (or
        // the PENDING sentinel for the two-phase RunTests / LoadGame) and the pump reads
        // them back to journal + append the terminal response.

        // Explicit interface implementation: ParsedCommand is internal, so these cannot be
        // public members of the public MonoBehaviour. The pump dispatches via the interface
        // (InvokeExecutor casts this to ITestCommandExecutor).
        void ITestCommandExecutor.SetSetting(ParsedCommand cmd) => SetSettingImpl(cmd);
        void ITestCommandExecutor.StartRecording(ParsedCommand cmd) => StartRecordingImpl(cmd);
        void ITestCommandExecutor.StopRecording(ParsedCommand cmd) => StopRecordingImpl(cmd);
        void ITestCommandExecutor.CommitTree(ParsedCommand cmd) => CommitTreeImpl(cmd);
        void ITestCommandExecutor.DiscardTree(ParsedCommand cmd) => DiscardTreeImpl(cmd);
        void ITestCommandExecutor.RecordingState(ParsedCommand cmd) => RecordingStateImpl(cmd);
        void ITestCommandExecutor.RunTests(ParsedCommand cmd) => RunTestsImpl(cmd);
        void ITestCommandExecutor.LoadGame(ParsedCommand cmd) => LoadGameImpl(cmd);
        void ITestCommandExecutor.MissionMark(ParsedCommand cmd) => MissionMarkImpl(cmd);
        void ITestCommandExecutor.FlushAndQuit(ParsedCommand cmd) => FlushAndQuitImpl(cmd);

        // M-C1 seam verbs (batch 1). InvokeRewind / AnswerMergeDialog bodies live in this
        // file (Lane A); TimeJumpImpl / KscActionImpl are provided by the sibling Lane B
        // partial (design's names) - see the InvokeExecutor cases.
        void ITestCommandExecutor.InvokeRewind(ParsedCommand cmd) => InvokeRewindImpl(cmd);
        void ITestCommandExecutor.AnswerMergeDialog(ParsedCommand cmd) => AnswerMergeDialogImpl(cmd);
        void ITestCommandExecutor.TimeJump(ParsedCommand cmd) => TimeJumpImpl(cmd);
        void ITestCommandExecutor.KscAction(ParsedCommand cmd) => KscActionImpl(cmd);

        // M-C1.1 follow-up: the SaveGame body lives in this file next to FlushAndQuitImpl
        // (it reuses the same GamePersistence.SaveGame call shape minus the quit).
        void ITestCommandExecutor.SaveGame(ParsedCommand cmd) => SaveGameImpl(cmd);

        // M-C2 EVA seam verbs. All three bodies + their two-phase completions live in the
        // sibling ParsekTestCommandAddon.Eva.cs partial (design's Lane A thin Unity applier).
        void ITestCommandExecutor.EvaExit(ParsedCommand cmd) => EvaExitImpl(cmd);
        void ITestCommandExecutor.EvaBoard(ParsedCommand cmd) => EvaBoardImpl(cmd);
        void ITestCommandExecutor.PlantFlag(ParsedCommand cmd) => PlantFlagImpl(cmd);
        void ITestCommandExecutor.EvaChuteDeploy(ParsedCommand cmd) => EvaChuteDeployImpl(cmd);
        void ITestCommandExecutor.EvaGroundScience(ParsedCommand cmd) => EvaGroundScienceImpl(cmd);

        // R12 scene routing: the ExitToSpaceCenter body + its two-phase completion live in
        // the sibling ParsekTestCommandAddon.ExitToSpaceCenter.cs partial.
        void ITestCommandExecutor.ExitToSpaceCenter(ParsedCommand cmd) => ExitToSpaceCenterImpl(cmd);
        // The flight Quit to Main Menu: body + two-phase completion in the sibling
        // ParsekTestCommandAddon.ExitToMainMenu.cs partial.
        void ITestCommandExecutor.ExitToMainMenu(ParsedCommand cmd) => ExitToMainMenuImpl(cmd);

        // R12 stock switch click: the body lives in the sibling
        // ParsekTestCommandAddon.SimulateSwitchClick.cs partial. Single-phase - the switch
        // and Parsek's consume both complete synchronously inside SetActiveVessel - so it
        // has no TryComplete* counterpart in TryCompleteTwoPhaseCore.
        void ITestCommandExecutor.SimulateStockSwitchClick(ParsedCommand cmd) => SimulateStockSwitchClickImpl(cmd);

        // ParsekTestCommandAddon.MissionConfig.cs partial. Single-phase: SetLoopEnabled
        // is synchronous state mutation, so there is no TryComplete* counterpart.
        void ITestCommandExecutor.MissionConfig(ParsedCommand cmd) => MissionConfigImpl(cmd);

        // Player-workflow lane. Both bodies + their two-phase completions live in the
        // sibling ParsekTestCommandAddon.StartLoopPlayback.cs /
        // ParsekTestCommandAddon.EnterWatchMode.cs partials.
        void ITestCommandExecutor.StartLoopPlayback(ParsedCommand cmd) => StartLoopPlaybackImpl(cmd);
        void ITestCommandExecutor.EnterWatchMode(ParsedCommand cmd) => EnterWatchModeImpl(cmd);

        // M-A7: the body lives in the sibling ParsekTestCommandAddon.ExportRenderManifest.cs
        // partial. Single-phase - the flush + safe-write complete inside the call - so it has
        // no TryComplete* counterpart in TryCompleteTwoPhaseCore.
        void ITestCommandExecutor.ExportRenderManifest(ParsedCommand cmd) => ExportRenderManifestImpl(cmd);

        // The map-view pair: bodies in the sibling ParsekTestCommandAddon.MapView.cs partial.
        // Single-phase - stock assigns MapView.MapIsEnabled INSIDE the call (see that file's
        // decompile note), so the read-back is a final answer and neither has a TryComplete*
        // counterpart in TryCompleteTwoPhaseCore.
        void ITestCommandExecutor.EnterMapView(ParsedCommand cmd) => EnterMapViewImpl(cmd);
        void ITestCommandExecutor.ExitMapView(ParsedCommand cmd) => ExitMapViewImpl(cmd);

        // Rewind-to-Launch: the body + its two-phase completion live in the sibling
        // ParsekTestCommandAddon.InvokeRewindToLaunch.cs partial. Two-phase like
        // InvokeRewind (it straddles a scene reload), but keyed on the rewind flags +
        // settled SPACECENTER rather than on a re-fly marker.
        void ITestCommandExecutor.InvokeRewindToLaunch(ParsedCommand cmd) => InvokeRewindToLaunchImpl(cmd);

        // Logistics lane: the bodies live in the sibling
        // ParsekTestCommandAddon.SealSlot.cs / ParsekTestCommandAddon.RouteCommand.cs
        // partials. Both single-phase - the seal (plus its persist) and the
        // build/store/orchestrator-arm are synchronous, so each read-back is a final
        // answer - so neither has a TryComplete* counterpart in TryCompleteTwoPhaseCore.
        void ITestCommandExecutor.SealSlot(ParsedCommand cmd) => SealSlotImpl(cmd);
        void ITestCommandExecutor.RouteCommand(ParsedCommand cmd) => RouteCommandImpl(cmd);

        // ListHandles (R10): the body lives in the sibling
        // ParsekTestCommandAddon.ListHandles.cs partial. Single-phase - a synchronous walk
        // of in-memory state is a final answer the instant it is taken - so there is no
        // TryComplete* counterpart in TryCompleteTwoPhaseCore, and read-only, so no
        // terminal it can produce is an ERROR.
        void ITestCommandExecutor.ListHandles(ParsedCommand cmd) => ListHandlesImpl(cmd);

        // WarpToUT: the body lives in the sibling ParsekTestCommandAddon.WarpToUT.cs
        // partial. TWO-PHASE, and unlike TimeJump its completion is a genuine poll rather
        // than a settle - the clock advances over many frames while the vessel travels -
        // so it owns a bounded TryCompleteWarpToUT in TryCompleteTwoPhaseCore.
        void ITestCommandExecutor.WarpToUT(ParsedCommand cmd) => WarpToUTImpl(cmd);

        // GUI census. CaptureScreenshot is TWO-PHASE (Unity writes the PNG at the end of
        // a later frame, so it owns a bounded TryCompleteCaptureScreenshot). UiAction is
        // two-phase in exactly TWO of its six ops - `open` and `rect`, whose read-back is
        // only a statement about the game after a frame has been DRAWN - and it owns a
        // bounded TryCompleteUiAction for those; `close` / `tab` / `complexity` /
        // `describe` terminate inside Execute. Bodies live in the sibling
        // ParsekTestCommandAddon.CaptureScreenshot.cs / .UiAction.cs partials.
        void ITestCommandExecutor.CaptureScreenshot(ParsedCommand cmd) => CaptureScreenshotImpl(cmd);
        void ITestCommandExecutor.UiAction(ParsedCommand cmd) => UiActionImpl(cmd);

        // DumpGuiTree: the body lives in the sibling ParsekTestCommandAddon.DumpGuiTree.cs
        // partial. TWO-PHASE, and unlike its census partners the wait is not a file poll
        // or a settle count but the RECORDER's own lifecycle: the arm asks for the next
        // Repaint pass, the pump records it, and the LateUpdate after that assembles and
        // writes the dump - so it owns a bounded TryCompleteDumpGuiTree in
        // TryCompleteTwoPhaseCore.
        void ITestCommandExecutor.DumpGuiTree(ParsedCommand cmd) => DumpGuiTreeImpl(cmd);

        // The map-geometry pair: bodies and polls in the sibling .DumpMapGeometry.cs and
        // .MapCamera.cs partials. Both TWO-PHASE, polled in TryCompleteTwoPhaseCore.
        void ITestCommandExecutor.DumpMapGeometry(ParsedCommand cmd) => DumpMapGeometryImpl(cmd);
        void ITestCommandExecutor.MapCamera(ParsedCommand cmd) => MapCameraImpl(cmd);

        // PartParitySweep: body, step coroutine and poll in the sibling
        // .PartParitySweep.cs partial. TWO-PHASE, polled in TryCompleteTwoPhaseCore.
        void ITestCommandExecutor.PartParitySweep(ParsedCommand cmd) => PartParitySweepImpl(cmd);

        // StockScreen: body and its settle poll in the sibling ParsekTestCommandAddon.StockScreen.cs.
        void ITestCommandExecutor.StockScreen(ParsedCommand cmd) => StockScreenImpl(cmd);

        // The editor scene route: bodies and settle polls in ParsekTestCommandAddon.EditorRoute.cs.
        void ITestCommandExecutor.GoToEditor(ParsedCommand cmd) => GoToEditorImpl(cmd);
        void ITestCommandExecutor.LaunchFromEditor(ParsedCommand cmd) => LaunchFromEditorImpl(cmd);
        // SafeWriteCrash: body in the sibling ParsekTestCommandAddon.SafeWriteCrash.cs.
        void ITestCommandExecutor.SafeWriteCrash(ParsedCommand cmd) => SafeWriteCrashImpl(cmd);
        // SpinVessel: body in the sibling ParsekTestCommandAddon.SpinVessel.cs.
        void ITestCommandExecutor.SpinVessel(ParsedCommand cmd) => SpinVesselImpl(cmd);
        // StashSlot: body in the sibling ParsekTestCommandAddon.StashSlot.cs. Single-phase
        // (TryStash is synchronous), so no TryComplete* counterpart.
        void ITestCommandExecutor.StashSlot(ParsedCommand cmd) => StashSlotImpl(cmd);
        // RealSpawn / Recover (D18 player-action pair): bodies + two-phase completions in the
        // sibling ParsekTestCommandAddon.RealSpawn.cs / .Recover.cs partials.
        void ITestCommandExecutor.RealSpawn(ParsedCommand cmd) => RealSpawnImpl(cmd);
        void ITestCommandExecutor.Recover(ParsedCommand cmd) => RecoverImpl(cmd);
        // TrackingStationRecover: body + two-phase completion in the sibling
        // ParsekTestCommandAddon.TrackingStationRecover.cs partial.
        void ITestCommandExecutor.TrackingStationRecover(ParsedCommand cmd) => TrackingStationRecoverImpl(cmd);
        // KscMarkerRecover: body + two-phase completion in the sibling
        // ParsekTestCommandAddon.KscMarkerRecover.cs partial.
        void ITestCommandExecutor.KscMarkerRecover(ParsedCommand cmd) => KscMarkerRecoverImpl(cmd);
        // ReFlyRevert: body + two-phase completion in the sibling
        // ParsekTestCommandAddon.ReFlyRevert.cs partial.
        void ITestCommandExecutor.ReFlyRevert(ParsedCommand cmd) => ReFlyRevertImpl(cmd);
        // RenameVessel: body in the sibling ParsekTestCommandAddon.RenameVessel.cs. Single-phase
        // (the stock accept and Parsek's capture run synchronously), so no TryComplete*.
        void ITestCommandExecutor.RenameVessel(ParsedCommand cmd) => RenameVesselImpl(cmd);
        // PartAction: body in the sibling ParsekTestCommandAddon.PartAction.cs. Single-phase
        // (the pressed part-menu event runs synchronously), so no TryComplete*.
        void ITestCommandExecutor.PartAction(ParsedCommand cmd) => PartActionImpl(cmd);
        // RevertToLaunch: body + two-phase completion in ParsekTestCommandAddon.RevertToLaunch.cs.
        void ITestCommandExecutor.RevertToLaunch(ParsedCommand cmd) => RevertToLaunchImpl(cmd);
        // DriveVessel: body + two-phase completion in ParsekTestCommandAddon.DriveVessel.cs.
        void ITestCommandExecutor.DriveVessel(ParsedCommand cmd) => DriveVesselImpl(cmd);
        // ReadVesselResources: body in ParsekTestCommandAddon.ReadVesselResources.cs. Single-phase
        // and read-only, so no TryComplete*.
        void ITestCommandExecutor.ReadVesselResources(ParsedCommand cmd) => ReadVesselResourcesImpl(cmd);

        // CrewTransfer: body + two-phase completion in ParsekTestCommandAddon.CrewTransfer.cs.
        void ITestCommandExecutor.CrewTransfer(ParsedCommand cmd) => CrewTransferImpl(cmd);

        // CycleVessel: body in ParsekTestCommandAddon.CycleVessel.cs. Single-phase (the press and
        // the switch run synchronously), so no TryComplete*.
        void ITestCommandExecutor.CycleVessel(ParsedCommand cmd) => CycleVesselImpl(cmd);

        // EvaSeatBoard / EvaSeatLeave: bodies + two-phase completions in
        // ParsekTestCommandAddon.EvaSeat.cs.
        void ITestCommandExecutor.EvaSeatBoard(ParsedCommand cmd) => EvaSeatBoardImpl(cmd);
        void ITestCommandExecutor.EvaSeatLeave(ParsedCommand cmd) => EvaSeatLeaveImpl(cmd);

        // NewGame: body + two-phase completion in ParsekTestCommandAddon.NewGame.cs.
        void ITestCommandExecutor.NewGame(ParsedCommand cmd) => NewGameImpl(cmd);
        // AlarmJump: body in ParsekTestCommandAddon.AlarmJump.cs. Single-phase (the alarm is
        // added, fired, its Jump pressed and its dialog closed inside the call).
        void ITestCommandExecutor.AlarmJump(ParsedCommand cmd) => AlarmJumpImpl(cmd);
        // Alarms: body in ParsekTestCommandAddon.Alarms.cs. Single-phase.
        void ITestCommandExecutor.Alarms(ParsedCommand cmd) => AlarmsImpl(cmd);
        // LaunchSiteProbe: body + two-phase completion in ParsekTestCommandAddon.LaunchSiteProbe.cs.
        void ITestCommandExecutor.LaunchSiteProbe(ParsedCommand cmd) => LaunchSiteProbeImpl(cmd);
        // PickUpFlag: body + two-phase completion in ParsekTestCommandAddon.PickUpFlag.cs.
        void ITestCommandExecutor.PickUpFlag(ParsedCommand cmd) => PickUpFlagImpl(cmd);
        // EvaMove: body + two-phase completion in ParsekTestCommandAddon.EvaMove.cs.
        void ITestCommandExecutor.EvaMove(ParsedCommand cmd) => EvaMoveImpl(cmd);
        // FarWatch: body + two-phase completion in ParsekTestCommandAddon.FarWatch.cs.
        void ITestCommandExecutor.FarWatch(ParsedCommand cmd) => FarWatchImpl(cmd);
        // Rewatch: body + two-phase completion in ParsekTestCommandAddon.Rewatch.cs.
        void ITestCommandExecutor.Rewatch(ParsedCommand cmd) => RewatchImpl(cmd);
        // The Tracking Station route: bodies + two-phase completion in
        // ParsekTestCommandAddon.TrackingStationRoute.cs.
        void ITestCommandExecutor.GoToTrackingStation(ParsedCommand cmd) => GoToTrackingStationImpl(cmd);
        void ITestCommandExecutor.LeaveTrackingStation(ParsedCommand cmd) => LeaveTrackingStationImpl(cmd);
        // MemoryProbe: body + two-phase completion in ParsekTestCommandAddon.MemoryProbe.cs.
        void ITestCommandExecutor.MemoryProbe(ParsedCommand cmd) => MemoryProbeImpl(cmd);
        // FrameProbe: body + two-phase completion in ParsekTestCommandAddon.FrameProbe.cs.
        void ITestCommandExecutor.FrameProbe(ParsedCommand cmd) => FrameProbeImpl(cmd);
        // PlaceBeside: body in the sibling ParsekTestCommandAddon.PlaceBeside.cs (single-phase).
        void ITestCommandExecutor.PlaceBeside(ParsedCommand cmd) => PlaceBesideImpl(cmd);
        // CleanVessel: body + two-phase completion in ParsekTestCommandAddon.CleanVessel.cs.
        void ITestCommandExecutor.CleanVessel(ParsedCommand cmd) => CleanVesselImpl(cmd);
        // CheatTeleport: body + two-phase completion in ParsekTestCommandAddon.CheatTeleport.cs.
        void ITestCommandExecutor.CheatTeleport(ParsedCommand cmd) => CheatTeleportImpl(cmd);
        // KrashPractice: body + two-phase completion in ParsekTestCommandAddon.KrashPractice.cs.
        void ITestCommandExecutor.KrashPractice(ParsedCommand cmd) => KrashPracticeImpl(cmd);
        // MenusKey: body + two-phase press completion in ParsekTestCommandAddon.MenusKey.cs.
        void ITestCommandExecutor.MenusKey(ParsedCommand cmd) => MenusKeyImpl(cmd);
        // SetVesselOrbit: body in ParsekTestCommandAddon.SetVesselOrbit.cs.
        void ITestCommandExecutor.SetVesselOrbit(ParsedCommand cmd) => SetVesselOrbitImpl(cmd);
        // RaceCommand: body in ParsekTestCommandAddon.RaceCommand.cs (action=sync two-phase).
        void ITestCommandExecutor.RaceCommand(ParsedCommand cmd) => RaceCommandImpl(cmd);
        // RaceSetup: body in ParsekTestCommandAddon.RaceSetup.cs, two-phase completion NewGame's.
        void ITestCommandExecutor.RaceSetup(ParsedCommand cmd) => RaceSetupImpl(cmd);
        // TrackingStationTerminate: body + two-phase completion in
        // ParsekTestCommandAddon.TrackingStationTerminate.cs.
        void ITestCommandExecutor.TrackingStationTerminate(ParsedCommand cmd) => TrackingStationTerminateImpl(cmd);
        // DifficultySettings: body + two-phase change completion in
        // ParsekTestCommandAddon.DifficultySettings.cs.
        void ITestCommandExecutor.DifficultySettings(ParsedCommand cmd) => DifficultySettingsImpl(cmd);
        // TrackingStationWarpToSpawn: body + two-phase completion in
        // ParsekTestCommandAddon.TrackingStationWarpToSpawn.cs.
        void ITestCommandExecutor.TrackingStationWarpToSpawn(ParsedCommand cmd) => TrackingStationWarpToSpawnImpl(cmd);

        private void InvokeExecutor(ParsedCommand cmd)
        {
            // Batch-baseline latch clear (finding 1). Any verb that can change state a
            // save would capture ends the window in which the batch's restore is still the
            // intended final content of persistent.sfs, so FlushAndQuit must save again.
            // Hooked at DISPATCH (before the body) on purpose: RunTests is itself mutating,
            // and its own teardown re-arms the latch as the batch ends - so the
            // H38-H41 "RunTests -> FlushAndQuit" flow still suppresses, while S4.2's
            // "RunTests -> AnswerMergeDialog{merge} -> FlushAndQuit" clears on the merge and
            // writes the merge tail. One HashSet lookup per command; no per-frame cost.
            if (TestCommandVerbs.IsStateMutatingVerb(cmd.Verb))
            {
                InGameTests.InGameTestRunner.NotifyStateMutatedAfterBatchBaselineRestore(
                    "seam verb " + (cmd.Verb ?? "<none>"));
            }

            ITestCommandExecutor exec = this;
            switch (cmd.Verb)
            {
                case "SetSetting": exec.SetSetting(cmd); break;
                case "StartRecording": exec.StartRecording(cmd); break;
                case "StopRecording": exec.StopRecording(cmd); break;
                case "CommitTree": exec.CommitTree(cmd); break;
                case "DiscardTree": exec.DiscardTree(cmd); break;
                case "RecordingState": exec.RecordingState(cmd); break;
                case "RunTests": exec.RunTests(cmd); break;
                case "LoadGame": exec.LoadGame(cmd); break;
                case "MissionMark": exec.MissionMark(cmd); break;
                case "FlushAndQuit": exec.FlushAndQuit(cmd); break;
                case "InvokeRewind": exec.InvokeRewind(cmd); break;
                case "AnswerMergeDialog": exec.AnswerMergeDialog(cmd); break;
                case "TimeJump": exec.TimeJump(cmd); break;
                case "KscAction": exec.KscAction(cmd); break;
                case "SaveGame": exec.SaveGame(cmd); break;
                case "EvaExit": exec.EvaExit(cmd); break;
                case "EvaBoard": exec.EvaBoard(cmd); break;
                case "PlantFlag": exec.PlantFlag(cmd); break;
                case "EvaChuteDeploy": exec.EvaChuteDeploy(cmd); break;
                case "EvaGroundScience": exec.EvaGroundScience(cmd); break;
                case "ExitToSpaceCenter": exec.ExitToSpaceCenter(cmd); break;
                case "ExitToMainMenu": exec.ExitToMainMenu(cmd); break;
                case "SimulateStockSwitchClick": exec.SimulateStockSwitchClick(cmd); break;
                case "MissionConfig": exec.MissionConfig(cmd); break;
                case "StartLoopPlayback": exec.StartLoopPlayback(cmd); break;
                case "EnterWatchMode": exec.EnterWatchMode(cmd); break;
                case "ExportRenderManifest": exec.ExportRenderManifest(cmd); break;
                case "EnterMapView": exec.EnterMapView(cmd); break;
                case "ExitMapView": exec.ExitMapView(cmd); break;
                case "InvokeRewindToLaunch": exec.InvokeRewindToLaunch(cmd); break;
                case "SealSlot": exec.SealSlot(cmd); break;
                case "RouteCommand": exec.RouteCommand(cmd); break;
                case "ListHandles": exec.ListHandles(cmd); break;
                case "WarpToUT": exec.WarpToUT(cmd); break;
                case "CaptureScreenshot": exec.CaptureScreenshot(cmd); break;
                case "UiAction": exec.UiAction(cmd); break;
                case "DumpGuiTree": exec.DumpGuiTree(cmd); break;
                case "StockScreen": exec.StockScreen(cmd); break;
                case "GoToEditor": exec.GoToEditor(cmd); break;
                case "LaunchFromEditor": exec.LaunchFromEditor(cmd); break;
                case "SafeWriteCrash": exec.SafeWriteCrash(cmd); break;
                case "SpinVessel": exec.SpinVessel(cmd); break;
                case "StashSlot": exec.StashSlot(cmd); break;
                case "RealSpawn": exec.RealSpawn(cmd); break;
                case "Recover": exec.Recover(cmd); break;
                case "TrackingStationRecover": exec.TrackingStationRecover(cmd); break;
                case "KscMarkerRecover": exec.KscMarkerRecover(cmd); break;
                case "ReFlyRevert": exec.ReFlyRevert(cmd); break;
                case "RenameVessel": exec.RenameVessel(cmd); break;
                case "PartAction": exec.PartAction(cmd); break;
                case "RevertToLaunch": exec.RevertToLaunch(cmd); break;
                case "DriveVessel": exec.DriveVessel(cmd); break;
                case "ReadVesselResources": exec.ReadVesselResources(cmd); break;
                case "CrewTransfer": exec.CrewTransfer(cmd); break;
                case "CycleVessel": exec.CycleVessel(cmd); break;
                case "EvaSeatBoard": exec.EvaSeatBoard(cmd); break;
                case "EvaSeatLeave": exec.EvaSeatLeave(cmd); break;
                case "NewGame": exec.NewGame(cmd); break;
                case "AlarmJump": exec.AlarmJump(cmd); break;
                case "Alarms": exec.Alarms(cmd); break;
                case "LaunchSiteProbe": exec.LaunchSiteProbe(cmd); break;
                case "PickUpFlag": exec.PickUpFlag(cmd); break;
                case "EvaMove": exec.EvaMove(cmd); break;
                case "FarWatch": exec.FarWatch(cmd); break;
                case "Rewatch": exec.Rewatch(cmd); break;
                case "GoToTrackingStation": exec.GoToTrackingStation(cmd); break;
                case "LeaveTrackingStation": exec.LeaveTrackingStation(cmd); break;
                case "MemoryProbe": exec.MemoryProbe(cmd); break;
                case "FrameProbe": exec.FrameProbe(cmd); break;
                case "PlaceBeside": exec.PlaceBeside(cmd); break;
                case "CleanVessel": exec.CleanVessel(cmd); break;
                case "CheatTeleport": exec.CheatTeleport(cmd); break;
                case "KrashPractice": exec.KrashPractice(cmd); break;
                case "MenusKey": exec.MenusKey(cmd); break;
                case "SetVesselOrbit": exec.SetVesselOrbit(cmd); break;
                case "RaceCommand": exec.RaceCommand(cmd); break;
                case "RaceSetup": exec.RaceSetup(cmd); break;
                case "TrackingStationTerminate": exec.TrackingStationTerminate(cmd); break;
                case "DifficultySettings": exec.DifficultySettings(cmd); break;
                case "TrackingStationWarpToSpawn": exec.TrackingStationWarpToSpawn(cmd); break;
                case "DumpMapGeometry": exec.DumpMapGeometry(cmd); break;
                case "MapCamera": exec.MapCamera(cmd); break;
                case "PartParitySweep": exec.PartParitySweep(cmd); break;
                default:
                    // Unreachable: DecideDispatch rejects unknown/reserved verbs before Execute.
                    SetExecResult("ERROR", null, "unknown-command");
                    break;
            }
        }

        // ----- Shared verb-body helpers (P5.x) -----

        private static string ArgOrNull(ParsedCommand cmd, string key)
            => cmd.Args != null && cmd.Args.TryGetValue(key, out string v) ? v : null;

        private static KeyValuePair<string, string> Kv(string key, string value)
            => new KeyValuePair<string, string>(key, value);

        private static List<KeyValuePair<string, string>> Payload(params KeyValuePair<string, string>[] items)
            => new List<KeyValuePair<string, string>>(items);

        private static string Bool(bool b) => b ? "true" : "false";

        private static string Int(int n) => n.ToString(CultureInfo.InvariantCulture);

        // ----- SetSetting (P5.1) -----
        // Applies a whitelisted setting through the pure whitelist decision + the pure
        // route dispatcher. An unknown name or out-of-range value is REJECTED here (the
        // side effect is journalled so a restart replay skips the id); the field is never
        // touched on a reject. The security boundary is SettingWhitelist: there is no
        // reflective set, only a switch over the exact known names.
        private void SetSettingImpl(ParsedCommand cmd)
        {
            string name = ArgOrNull(cmd, "name");
            string value = ArgOrNull(cmd, "value");

            SettingApplyResult result = SettingWhitelist.TryApply(name, value);
            if (!result.Accepted)
            {
                ParsekLog.Warn(Tag,
                    $"setting rejected name={name ?? "(none)"} reason={(result.RejectReason == "setting-not-whitelisted" ? "not-whitelisted" : "value-invalid")} raw={value ?? "(none)"}");
                SetExecResult("REJECTED", null, $"{result.RejectReason} name={name ?? string.Empty}");
                return;
            }

            string oldValue = ReadLiveSettingForLog(result.Name);
            TestCommandSettingApplier.ApplySetting(result, SetLiveSettingField, InvokeRecordMethod);
            string newValue = ReadLiveSettingForLog(result.Name);

            ParsekLog.Info(Tag, $"setting name={result.Name} old={oldValue} new={newValue}");
            SetExecResult("OK", Payload(Kv("name", result.Name), Kv("value", value ?? string.Empty)), null);
        }

        // Sets the live ParsekSettings.Current field for the accepted whitelist name.
        // Guarded by the RequiresGameLoaded precondition (SettingsPresent), but null-safe.
        private void SetLiveSettingField(SettingApplyResult r)
        {
            ParsekSettings s = ParsekSettings.Current;
            if (s == null) return;
            switch (r.Name)
            {
                case "autoRecordOnLaunch": s.autoRecordOnLaunch = r.BoolValue; break;
                case "autoRecordOnEva": s.autoRecordOnEva = r.BoolValue; break;
                case "autoRecordOnFirstModificationAfterSwitch": s.autoRecordOnFirstModificationAfterSwitch = r.BoolValue; break;
                case "autoMerge": s.autoMerge = r.BoolValue; break;
                case "verboseLogging": s.verboseLogging = r.BoolValue; break;
                case "samplingDensity": s.samplingDensity = r.IntValue; break;
                case "ghostAudioVolume": s.ghostAudioVolume = r.FloatValue; break;
                case "forceFaithfulLoopPlayback": s.forceFaithfulLoopPlayback = r.BoolValue; break;
                case "ghostRenderTracing": s.ghostRenderTracing = r.BoolValue; break;
                case "mapRenderTracing": s.mapRenderTracing = r.BoolValue; break;
                case "ledgerTracing": s.ledgerTracing = r.BoolValue; break;
                case "writeReadableSidecarMirrors": s.writeReadableSidecarMirrors = r.BoolValue; break;
            }
        }

        // Invokes the exact ParsekSettingsPersistence.Record* member for a
        // sidecar-tracked setting (mirrors UI/SettingsWindowUI). Each Record* takes the
        // typed value its whitelist entry parsed (bool, int or float).
        private void InvokeRecordMethod(SettingApplyResult r)
        {
            switch (r.RecordMethod)
            {
                case "RecordGhostRenderTracing": ParsekSettingsPersistence.RecordGhostRenderTracing(r.BoolValue); break;
                case "RecordMapRenderTracing": ParsekSettingsPersistence.RecordMapRenderTracing(r.BoolValue); break;
                case "RecordLedgerTracing": ParsekSettingsPersistence.RecordLedgerTracing(r.BoolValue); break;
                case "RecordReadableSidecarMirrors": ParsekSettingsPersistence.RecordReadableSidecarMirrors(r.BoolValue); break;
                case "RecordVerboseLogging": ParsekSettingsPersistence.RecordVerboseLogging(r.BoolValue); break;
                case "RecordSamplingDensity": ParsekSettingsPersistence.RecordSamplingDensity(r.IntValue); break;
                case "RecordGhostAudioVolume": ParsekSettingsPersistence.RecordGhostAudioVolume(r.FloatValue); break;
            }
        }

        // ----- RecordingState (P5.2) -----
        // Read-only recorder/tree snapshot, valid in ANY scene. With no live
        // ParsekFlight (any non-flight scene, or flight not yet ready) the recorder is
        // definitionally not recording, so recording=false with empty tree / zero points.
        private void RecordingStateImpl(ParsedCommand cmd)
        {
            string sceneName = HighLogic.LoadedScene.ToString();
            ParsekFlight flight = ParsekFlight.Instance;
            bool hasFlight = flight != null;
            bool isRecording = false;
            string treeId = null;
            int points = 0;
            if (hasFlight)
            {
                RecorderStateSnapshot snap = flight.CaptureRecorderState();
                isRecording = snap.isRecording;
                treeId = snap.treeId;
                points = snap.bufferedPoints;
            }

            List<KeyValuePair<string, string>> payload =
                TestCommandRecordingState.BuildPayload(hasFlight, isRecording, treeId, points, sceneName);
            // While a camera drone exists the read also names it and the player's ship (H7);
            // absent a drone the payload is unchanged.
            TestCommandFarWatch.AppendDroneFields(payload, CameraDroneIdentity.Exists,
                CameraDroneIdentity.DronePid, CameraDroneIdentity.ShipPid);
            // The awaited form names its condition on the line, so a read the dispatcher
            // held until the re-fly recorder went live is distinguishable in KSP.log from
            // a plain read. Absent the arg the line is byte-identical to before.
            string awaitArg = ArgOrNull(cmd, TestCommandRecordingState.AwaitRecorderLiveKey);
            string awaitSuffix = awaitArg != null
                ? " awaitRecorderLive=" + awaitArg + " reFlyMarker="
                    + Bool(ParsekScenario.Instance != null
                        && ParsekScenario.Instance.ActiveReFlySessionMarker != null)
                : string.Empty;
            ParsekLog.Info(Tag,
                $"recordingstate recording={Bool(hasFlight && isRecording)} tree={(hasFlight ? (treeId ?? string.Empty) : string.Empty)} points={Int(hasFlight ? points : 0)} scene={sceneName}{(hasFlight ? string.Empty : " (no-flight-instance)")}{awaitSuffix}");
            SetExecResult("OK", payload, null);
        }

        // ----- StartRecording / StopRecording (P5.4, C1) -----
        // Both underlying ParsekFlight methods return void, so the payload is derived
        // from recorder-live state sampled around the call (C1). Dispatch guarantees
        // FLIGHT, but the handlers are defensive against a null Instance.
        private void StartRecordingImpl(ParsedCommand cmd)
        {
            bool alreadyLive = ParsekFlight.HasLiveRecorderForTagging();
            ParsekFlight flight = ParsekFlight.Instance;
            if (flight == null)
            {
                ParsekLog.Warn(Tag, "startrecording no-flight-instance");
                SetExecResult("ERROR", null, "no-flight-instance");
                return;
            }

            if (!alreadyLive)
                flight.StartRecording();

            // F4: ParsekFlight.StartRecording is void and can REFUSE (vessel not ready /
            // packed / a guard blocked it) without going live. Re-sample the recorder truth so
            // a refusal reports ERROR msg=start-refused instead of a false OK. (A vessel-ready
            // Defer is the cleaner long-term fix; tracked in the design doc's deferred list.)
            if (!ParsekFlight.HasLiveRecorderForTagging())
            {
                ParsekLog.Warn(Tag, $"startrecording start-refused (recorder not live after StartRecording) already={Bool(alreadyLive)}");
                SetExecResult("ERROR", null, "start-refused");
                return;
            }

            string recordingId = ParsekFlight.GetActiveRecordingIdForTagging();
            ParsekLog.Info(Tag, $"startrecording recordingId={recordingId} already={Bool(alreadyLive)}");
            SetExecResult("OK", TestCommandRecordingVerbs.BuildStartPayload(alreadyLive, recordingId), null);
        }

        private void StopRecordingImpl(ParsedCommand cmd)
        {
            bool wasLive = ParsekFlight.HasLiveRecorderForTagging();
            ParsekFlight flight = ParsekFlight.Instance;
            if (wasLive && flight != null)
                flight.StopRecording();

            ParsekLog.Info(Tag, $"stoprecording stopped={Bool(wasLive)} idle={Bool(!wasLive)}");
            SetExecResult("OK", TestCommandRecordingVerbs.BuildStopPayload(wasLive), null);
        }

        // ----- FlushAndQuit (P5.8) -----
        // If a game is loaded, force a "persistent"-slot save so committed data is durable,
        // THEN schedule Application.Quit deferred one frame. The quit is scheduled by
        // MaybeScheduleQuit only AFTER the response + journal DONE are written and flushed
        // (WriteDoneAndAdvance), so a killed process never loses this command's ack.
        // Deliberately NEVER auto-commits an in-flight recorder (a bare quit never did).
        // The optional stay argument (shared boot) saves the same way and keeps the process.
        private void FlushAndQuitImpl(ParsedCommand cmd)
        {
            string rawStay = ArgOrNull(cmd, TestCommandFlushAndQuit.StayArgKey);
            if (!TestCommandFlushAndQuit.TryParseStay(rawStay, out FlushStayMode stay))
            {
                ParsekLog.Warn(Tag, $"flushandquit refused reason={TestCommandFlushAndQuit.StayInvalidReason} stay={rawStay}");
                SetExecResult("REJECTED", null, $"{TestCommandFlushAndQuit.StayInvalidReason} stay={rawStay}");
                return;
            }
            if (stay == FlushStayMode.Menu)
            {
                StartSharedBootMenuReturn();
                return;
            }

            // GUI state gallery: clear any live mock scope BEFORE the save below. Nothing
            // injected is reachable from a save path, so this cannot change what gets
            // written (design-gui-state-gallery.md 7.5 layer 1) - it is the unconditional
            // every-exit-clears discipline, so the quit log says the scope ended.
            ClearGuiMockSessionOnExit("flush-and-quit");

            bool gameLoaded = HighLogic.CurrentGame != null;
            bool saveFolderPresent = !string.IsNullOrEmpty(HighLogic.SaveFolder);
            // The batch teardown's persistent.sfs revert must be the LAST write to that
            // file - but only while it is still the intended final state of the file THIS
            // flush would write. The latch is scoped to the restored save folder and is
            // cleared by any mutating verb / load / menu transition in between, so a spec
            // that mutates after the batch (S4.2's AnswerMergeDialog merge tail) still
            // writes its own save. Non-batch FlushAndQuit is unaffected (never latched).
            bool batchBaselineRestored =
                TestCommandFlushAndQuit.ShouldSuppressSaveAfterBatchRestore(
                    InGameTests.InGameTestRunner.BatchBaselinePersistentSaveRestored,
                    InGameTests.InGameTestRunner.BatchBaselineRestoredSaveFolder,
                    HighLogic.SaveFolder);
            bool saved = false;

            if (batchBaselineRestored)
            {
                ParsekLog.Info(Tag,
                    "flushandquit: save suppressed (batch baseline already restored) - the in-game "
                    + "test batch teardown reverted persistent.sfs to its batch-start bytes and that "
                    + "revert is the intended final state; quitting without re-saving");
            }

            if (TestCommandFlushAndQuit.ShouldSave(gameLoaded, saveFolderPresent, batchBaselineRestored))
            {
                try
                {
                    string result = GamePersistence.SaveGame("persistent", HighLogic.SaveFolder, SaveMode.OVERWRITE);
                    saved = !string.IsNullOrEmpty(result);
                }
                catch (Exception ex)
                {
                    ParsekLog.Warn(Tag, $"flushandquit save failed: {ex.Message}");
                }
            }

            if (stay == FlushStayMode.Flush)
            {
                ParsekLog.Info(Tag, $"flushandquit: saved={Bool(saved)} game-loaded={Bool(gameLoaded)}; staying (shared boot)");
            }
            else
            {
                ParsekLog.Info(Tag, $"flushandquit: saved={Bool(saved)} game-loaded={Bool(gameLoaded)}; quitting");
                pendingQuit = true;
                quitId = cmd.Id;
            }
            SetExecResult("OK", TestCommandFlushAndQuit.BuildPayload(saved), null);
        }

        // ----- SaveGame (M-C1.1 follow-up, sync in-process persist) -----
        // An in-process GamePersistence.SaveGame of the CURRENT live game state to the run
        // save (name arg, default "persistent"), reusing FlushAndQuitImpl's save call shape
        // (OVERWRITE the named slot in HighLogic.SaveFolder) MINUS the quit. This enables the
        // M-B3 R6 facility-refund window within ONE launch: upgrade-facility -> SaveGame ->
        // LoadGame -> assert (the reload where a phantom refund would surface). No game loaded
        // (e.g. MAINMENU) -> ERROR no-game; a save-write failure (throw or empty result) ->
        // ERROR save-failed. Journal: sync CLAIMED -> EXECUTED -> DONE. A replayed DONE id is
        // skipped upstream (the processed-set filter), so the save is never re-written on
        // recovery; and re-writing a save is harmless anyway (it re-serializes identical live
        // state), so the DONE=skip is a cleanliness property, not a correctness dependency.
        private void SaveGameImpl(ParsedCommand cmd)
        {
            string name = TestCommandSaveGame.ResolveName(ArgOrNull(cmd, "name"));

            // GUI state gallery, LANE HYGIENE and nothing more. A save taken during a
            // live mock writes the real game by construction (every injected member is a
            // UI-layer field no save path reads), so this refusal is not the data guard -
            // it is the guard against a lane believing it persisted a state it was only
            // photographing. A lane that wants a save ends its mock scope first.
            if (Parsek.UI.Gallery.GuiMockSession.IsLive)
            {
                ParsekLog.Warn(Tag,
                    "savegame refused reason=" + TestCommandSaveGame.RefusedGuiMockReason
                    + " name=" + name + " mockState=" + Parsek.UI.Gallery.GuiMockSession.StateId
                    + " mockWindow=" + Parsek.UI.Gallery.GuiMockSession.Window);
                SetExecResult("REJECTED", null,
                    TestCommandSaveGame.RefusedGuiMockReason
                    + " mockState=" + Parsek.UI.Gallery.GuiMockSession.StateId);
                return;
            }

            bool gameLoaded = HighLogic.CurrentGame != null;
            bool saveFolderPresent = !string.IsNullOrEmpty(HighLogic.SaveFolder);

            if (!TestCommandSaveGame.CanSave(gameLoaded, saveFolderPresent))
            {
                ParsekLog.Warn(Tag,
                    $"savegame refused reason=no-game name={name} game-loaded={Bool(gameLoaded)} save-folder={Bool(saveFolderPresent)}");
                SetExecResult("ERROR", null, "no-game");
                return;
            }

            string result;
            try
            {
                result = GamePersistence.SaveGame(name, HighLogic.SaveFolder, SaveMode.OVERWRITE);
            }
            catch (Exception ex)
            {
                ParsekLog.Error(Tag, $"savegame failed name={name}: {ex.Message}");
                SetExecResult("ERROR", null, "save-failed");
                return;
            }

            if (string.IsNullOrEmpty(result))
            {
                ParsekLog.Error(Tag, $"savegame failed name={name}: empty result from GamePersistence.SaveGame");
                SetExecResult("ERROR", null, "save-failed");
                return;
            }

            ParsekLog.Info(Tag, $"savegame name={name} folder={HighLogic.SaveFolder} saved=true");
            SetExecResult("OK", TestCommandSaveGame.BuildPayload(name), null);
        }

        // ----- LoadGame (P5.7, two-phase boot channel, C2) -----
        // The boot channel: realises the .sfs into a KSP Game and focuses its active
        // vessel via the same Assembly-CSharp-only sequence QuickloadResumeHelpers uses,
        // INCLUDING FlightCameraReloadPin.Arm BEFORE StartAndFocusVessel (stock bug #4803
        // guard). Dispatch already rejected load-in-flight, and recording-active UNLESS the
        // caller passed RF-3/A1's `allowLiveRecorder=` in the state it names (`refly` with a live
        // re-fly session marker, `quickload` with playerLoad=true and none) -
        // so this body CAN be reached with a recorder running, and the start line below says so
        // explicitly. A null /
        // incompatible game or an out-of-range active-vessel index is a single-phase
        // ERROR load-failed; a focusable game enters two-phase (PENDING), completing when
        // the new scene settles with HighLogic.CurrentGame != null. save=<folder> maps to
        // HighLogic.SaveFolder + the saveName param; name=<slot/file> maps to slotName.
        //
        // [R12] The optional `scene` arg overrides the derived route: `trackstation` is the
        // ONLY way into the TRACKSTATION scene (nothing in Parsek ever entered it
        // programmatically before), and `spacecenter` forces the KSC resume on a save that
        // would otherwise fly. It is parsed and validated BEFORE the save is touched so a
        // mis-spelled scene is a REJECTED arg error, never a load-failed save error.
        private void LoadGameImpl(ParsedCommand cmd)
        {
            // GUI state gallery, LANE HYGIENE and nothing more - the same rule SaveGame
            // answers. A mock scope cannot survive what this verb does (a load destroys
            // the window instances it injected into; a test batch quicksaves and reverts
            // persistent.sfs), and while no injected member reaches a save, a lane that
            // runs either with a scope live is asking for a picture it will not get. The
            // rule is uniform across every verb that saves or loads, so it reads as a
            // rule rather than as three special cases.
            if (Parsek.UI.Gallery.GuiMockSession.IsLive)
            {
                ParsekLog.Warn(Tag,
                    "loadgame refused reason=" + TestCommandSaveGame.RefusedGuiMockReason
                    + " mockState=" + Parsek.UI.Gallery.GuiMockSession.StateId
                    + " mockWindow=" + Parsek.UI.Gallery.GuiMockSession.Window);
                SetExecResult("REJECTED", null,
                    TestCommandSaveGame.RefusedGuiMockReason
                    + " mockState=" + Parsek.UI.Gallery.GuiMockSession.StateId
                    + " (clear it with UiAction op=mock mockState=none first)");
                return;
            }

            string save = ArgOrNull(cmd, "save");
            string name = ArgOrNull(cmd, "name");
            string sceneArg = ArgOrNull(cmd, "scene");

            if (!TestCommandLoadGame.TryParseRequestedScene(sceneArg, out RequestedBootScene requestedScene))
            {
                ParsekLog.Warn(Tag,
                    $"loadgame rejected reason={TestCommandLoadGame.SceneArgInvalidReason} scene={sceneArg ?? string.Empty} (accepted: spacecenter, trackstation)");
                SetExecResult("REJECTED", null, $"{TestCommandLoadGame.SceneArgInvalidReason} scene={sceneArg ?? string.Empty}");
                return;
            }

            // focusPid= (vessel names): fly the save's vessel with this pid, the Tracking
            // Station Fly button's StartAndFocusVessel(save, index). Parsed before the save is
            // read; resolved against its protos below.
            string focusArg = ArgOrNull(cmd, TestCommandLoadGame.FocusPidKey);
            if (!TestCommandLoadGame.TryParseFocusPid(focusArg, out uint focusPid, out bool hasFocus))
            {
                ParsekLog.Warn(Tag,
                    $"loadgame rejected reason={TestCommandLoadGame.FocusPidArgInvalidReason} focusPid={focusArg ?? string.Empty}");
                SetExecResult("REJECTED", null, $"{TestCommandLoadGame.FocusPidArgInvalidReason} focusPid={focusArg ?? string.Empty}");
                return;
            }
            if (hasFocus && requestedScene != RequestedBootScene.Unspecified)
            {
                ParsekLog.Warn(Tag,
                    $"loadgame rejected reason={TestCommandLoadGame.FocusPidSceneConflictReason} focusPid={focusArg} scene={sceneArg}");
                SetExecResult("REJECTED", null, TestCommandLoadGame.FocusPidSceneConflictReason);
                return;
            }

            // playerLoad= (design-load-restores-the-save.md 4.1). The dispatcher already
            // refused a bad spelling; re-parsed here for the bool, fail-closed all the same.
            string playerLoadArg = ArgOrNull(cmd, TestCommandLoadGame.PlayerLoadKey);
            if (!TestCommandLoadGame.TryParsePlayerLoad(playerLoadArg, out bool playerLoad))
            {
                ParsekLog.Warn(Tag,
                    $"loadgame rejected reason={TestCommandLoadGame.PlayerLoadArgInvalidReason} playerLoad={playerLoadArg}");
                SetExecResult("REJECTED", null, TestCommandLoadGame.PlayerLoadArgInvalidReason);
                return;
            }

            // backupFault= (pre-Parsek backup hold). Re-parsed for the bool like playerLoad=;
            // armed below, after the last refusal, so a refused load arms nothing.
            string backupFaultArg = ArgOrNull(cmd, TestCommandLoadGame.BackupFaultKey);
            if (!TestCommandLoadGame.TryParseBackupFault(backupFaultArg, out bool armBackupFault))
            {
                ParsekLog.Warn(Tag,
                    $"loadgame rejected reason={TestCommandLoadGame.BackupFaultArgInvalidReason} backupFault={backupFaultArg}");
                SetExecResult("REJECTED", null, TestCommandLoadGame.BackupFaultArgInvalidReason);
                return;
            }
            // loadFault= (the load-fault hold). The dispatcher already refused a bad spelling and
            // a load that does not start at the main menu; re-parsed for the phase, fail-closed
            // all the same, and armed below after the last refusal like backupFault=.
            string loadFaultArg = ArgOrNull(cmd, TestCommandLoadGame.LoadFaultKey);
            if (!TestCommandLoadGame.TryParseLoadFault(loadFaultArg, out string loadFaultPhase))
            {
                ParsekLog.Warn(Tag,
                    $"loadgame rejected reason={TestCommandLoadGame.LoadFaultArgInvalidReason} loadFault={loadFaultArg}");
                SetExecResult("REJECTED", null, TestCommandLoadGame.LoadFaultArgInvalidReason);
                return;
            }
            string loadFaultSceneRefusal =
                TestCommandLoadGame.DecideLoadFaultScene(loadFaultPhase, MapScene(HighLogic.LoadedScene));
            if (loadFaultSceneRefusal != null)
            {
                ParsekLog.Warn(Tag,
                    $"loadgame rejected reason={loadFaultSceneRefusal} loadFault={loadFaultArg} scene={HighLogic.LoadedScene}");
                SetExecResult("REJECTED", null, loadFaultSceneRefusal);
                return;
            }
            // unscoredConfirm=: re-parsed like the others.
            string unscoredArg = ArgOrNull(cmd, TestCommandRaceSetup.UnscoredConfirmKey);
            if (!TestCommandRaceSetup.TryParseUnscoredConfirm(unscoredArg, out bool playUnscored))
            {
                ParsekLog.Warn(Tag,
                    $"loadgame rejected reason={TestCommandLoadGame.UnscoredConfirmArgInvalidReason} {TestCommandRaceSetup.UnscoredConfirmKey}={unscoredArg}");
                SetExecResult("REJECTED", null, TestCommandLoadGame.UnscoredConfirmArgInvalidReason);
                return;
            }
            // THE ADMIT SIDE OF RF-3/A1 IS LOGGED HERE, and it has to be: the refusal Warns
            // with its reason, but a load that was ADMITTED past the recording-active guard
            // used to be indistinguishable in KSP.log from a load taken with no recorder at
            // all. That is the guard-condition-skip the logging rule exists for, and it is
            // also what lets a spec pin the F9-mid-re-fly half on a token rather than on a
            // step verdict. Both fields are printed unconditionally so their ABSENCE is
            // never the signal.
            ParsekLog.Info(Tag,
                $"loadgame start save={save ?? string.Empty} name={name ?? string.Empty} scene={HighLogic.LoadedScene} requestedScene={requestedScene} allowLiveRecorder={ArgOrNull(cmd, "allowLiveRecorder") ?? "(none)"} recorderLive={(ParsekFlight.HasLiveRecorderForTagging() ? "true" : "false")} playerLoad={(playerLoad ? "true" : "false")}");

            // Every route below requests its scene from here on, stock synchronously inside the call.
            loadSceneChangeSeen = false;
            if (TryPressStockLoadOfAWaitingSave(save, name))
                return;

            // A fixture load (no playerLoad=true) reads a save in-session on purpose; announce it
            // so the saveStamp canary does not report it as an unannounced load.
            if (!playerLoad)
                ParsekScenario.AnnounceInSessionSaveLoad("harness-loadgame");

            Game game;
            try
            {
                game = NewSaveStarter.LoadSave(save, name);
            }
            catch (Exception ex)
            {
                ParsekLog.Error(Tag, $"loadgame failed save={save ?? string.Empty}: {ex.Message}");
                SetExecResult("ERROR", null, "load-failed");
                return;
            }

            if (hasFocus && game != null && game.flightState != null)
            {
                var protoPids = new List<uint>();
                if (game.flightState.protoVessels != null)
                    for (int i = 0; i < game.flightState.protoVessels.Count; i++)
                        protoPids.Add(game.flightState.protoVessels[i] != null
                            ? game.flightState.protoVessels[i].persistentId : 0u);
                int focusIdx = TestCommandLoadGame.ResolveFocusIndex(protoPids, focusPid, out int matches);
                string focusReason = TestCommandLoadGame.DecideFocus(true, requestedScene, matches);
                if (focusReason != null)
                {
                    ParsekLog.Warn(Tag,
                        $"loadgame rejected reason={focusReason} focusPid={focusPid} matches={matches} protoVessels={protoPids.Count}");
                    SetExecResult("REJECTED", null, focusReason);
                    return;
                }
                ParsekLog.Info(Tag,
                    $"loadgame focus pid={focusPid} idx={focusIdx} name='{game.flightState.protoVessels[focusIdx].vesselName}' " +
                    $"saveActiveVesselIdx={game.flightState.activeVesselIdx}");
                game.flightState.activeVesselIdx = focusIdx;
            }

            LoadRoute route = TestCommandLoadGame.DecideLoadRoute(
                game != null,
                game != null && game.compatible,
                game != null && game.flightState != null,
                game != null && game.flightState != null && game.flightState.protoVessels != null,
                game != null && game.flightState != null ? game.flightState.activeVesselIdx : -1,
                game != null && game.flightState != null && game.flightState.protoVessels != null
                    ? game.flightState.protoVessels.Count : 0,
                requestedScene);

            if (route == LoadRoute.Failed)
            {
                ParsekLog.Error(Tag, $"loadgame failed save={save ?? string.Empty}: game null/incompatible");
                SetExecResult("ERROR", null, "load-failed");
                return;
            }

            // Every refusal has passed and the scene request follows, so the very next
            // ParsekScenario.OnLoad is this load's: it consumes the fault or drops it.
            if (armBackupFault)
                PreParsekBackup.ArmAutomationFaultForNextAttempt("LoadGame backupFault=fail");
            if (loadFaultPhase != null)
                PreParsekBackup.ArmAutomationLoadFault(
                    loadFaultPhase, armed, "LoadGame " + TestCommandLoadGame.LoadFaultKey + "=" + loadFaultPhase);

            // playerLoad=true: the player's load of a save file. Stock's player load paths
            // (QuickSaveLoad's F9, the pause-menu and main-menu Load) fire onGameStatePostLoad
            // with the loaded game's node once LoadGame returned a compatible game and before
            // they request the scene; GamePersistence.LoadGame fires nothing. Fired here, after
            // the focus rewrite and before every route's scene request, so Parsek's
            // SaveFileLoadIntent arms exactly as it does for the player and the next OnLoad
            // classifies the load as a save-file load. Without the arg nothing fires.
            if (playerLoad)
            {
                ParsekLog.Info(Tag,
                    $"loadgame player-load: firing onGameStatePostLoad save={save ?? string.Empty} name={name ?? string.Empty} route={route}");
                NewSaveStarter.FirePlayerLoad(game);
            }

            if (route == LoadRoute.TrackingStation)
            {
                // [R12] TRACKSTATION route. Byte-for-byte the SPACECENTER route's bootstrap
                // with a different startScene, and that is VERIFIED against the KSP 1.12.5
                // decompile rather than assumed (known-gate 6 says each route owns its own
                // boot contract and must be re-derived, not inherited):
                //
                //   Game.Start()            -> startScene is neither EDITOR nor FLIGHT, so
                //                              it falls through to HighLogic.LoadScene(startScene)
                //                              - the SAME branch SPACECENTER takes. (Only
                //                              FLIGHT gets FlightDriver.StartAndFocusVessel;
                //                              only EDITOR gets EditorDriver.StartEditor.)
                //   SpaceTracking.Start()   -> GamePersistence.LoadGame("persistent",
                //                              HighLogic.SaveFolder, ...) then st.Load()
                //                              - identical in shape to SpaceCenterMain.Start().
                //   Game.Load()             -> HighLogic.CurrentGame = this;
                //                              ScenarioRunner.SetProtoModules(scenarios)
                //                              on THAT disk game.
                //
                // So the tracking station, exactly like the KSC, throws our in-memory
                // HighLogic.CurrentGame away and re-reads persistent.sfs. The
                // UpdateScenarioModules -> SaveGame(persistent, OVERWRITE) -> Start()
                // ordering is therefore just as LOAD-BEARING here: without the disk write,
                // SetProtoModules would instantiate a scenario set with no ParsekScenario,
                // OnLoad would never run, and a TRACKSTATION batch would run against a
                // Parsek that never woke up. ZERO deltas from the SPACECENTER route were
                // found; if a future KSP version changes SpaceTracking's bootstrap, this
                // comment is the thing to re-verify.
                int tsPvCount = game.flightState != null && game.flightState.protoVessels != null
                    ? game.flightState.protoVessels.Count : 0;
                ParsekLog.Info(Tag,
                    $"loadgame trackstation route: booting to TRACKSTATION save={save ?? string.Empty} protoVessels={tsPvCount} activeVesselIdx={game.flightState?.activeVesselIdx ?? -1}");
                HighLogic.CurrentGame = game;
                game.startScene = GameScenes.TRACKSTATION;
                GamePersistence.UpdateScenarioModules(game);
                string tsPersistResult = GamePersistence.SaveGame(game, "persistent", save, SaveMode.OVERWRITE);
                if (string.IsNullOrEmpty(tsPersistResult))
                    ParsekLog.Warn(Tag,
                        $"loadgame trackstation route: SaveGame(persistent, OVERWRITE) returned empty for save={save ?? string.Empty} (autosave disabled?); ParsekScenario may not re-add on the TS disk re-read");
                else
                    ParsekLog.Info(Tag,
                        $"loadgame trackstation route: persisted augmented game (with ParsekScenario) to persistent.sfs save={save ?? string.Empty} path={tsPersistResult}");
                if (!StartLoadedGame(game, playUnscored))
                    return;
                loadInFlight = true;
                loadGameSave = save;
                loadExpectedScene = TestCommandLoadGame.ExpectedSceneFor(route);
                SetExecResult(PendingVerdict, null, null);
                return;
            }

            if (route == LoadRoute.NoVesselSpaceCenter)
            {
                // SPACECENTER route. Selected two ways: DERIVED (the ledger-lane
                // extension, first live L-track run 2026-07-23) when a valid game
                // has no focusable vessel - the vessel-less clean-slate career
                // fixtures, also activeVessel=-1 with only parked vessels - or
                // REQUESTED (R12) via scene=spacecenter, which forces the KSC
                // resume even on a save that would otherwise fly. Either way it
                // resumes exactly like the stock Load menu: adopt the game, point
                // startScene at the KSC, and let Game.Start() route the boot.
                // Completion waits for a settled SPACECENTER (TryCompleteLoadGame,
                // loadExpectedScene). The log names WHICH selector fired so a spec
                // that asked for spacecenter and a fixture that merely has no
                // vessel are never confused in the log.
                int pvCount = game.flightState != null && game.flightState.protoVessels != null
                    ? game.flightState.protoVessels.Count : 0;
                string kscSelector = requestedScene == RequestedBootScene.SpaceCenter ? "requested" : "no-vessel";
                ParsekLog.Info(Tag,
                    $"loadgame spacecenter route ({kscSelector}): resuming to SPACECENTER save={save ?? string.Empty} protoVessels={pvCount} activeVesselIdx={game.flightState?.activeVesselIdx ?? -1}");
                // NewSaveStarter.PrepareSpaceCenterStart is the stock Load-menu resume
                // (decompiled MainMenu.OnLoadDialogPipelineFinished, KSP 1.12.5:
                // UpdateScenarioModules -> SaveGame(persistent, OVERWRITE) -> Start()); its
                // remarks say why the persistent.sfs write is load-bearing on this route
                // (SpaceCenterMain.Start re-reads that file, never the in-memory game). The
                // first live L-track run proved it: the fresh-* career fixtures (the first
                // saves with no ParsekScenario node, stripped for the pre-Parsek/fresh-contact
                // contract) booted to KSC with NO ParsekScenario, OnLoad never ran and the
                // recorded-action log line never fired though the career math was correct.
                // With the write ParsekScenario is present when SetProtoModules instantiates
                // the scenarios, so OnLoad runs and the GameStateRecorder subscribes to
                // OnTechnologyResearched before the seam issues its KscAction. Writing the RUN
                // save's persistent.sfs here is fine: it is staged/disposable and the seed
                // baseline was already captured pre-launch from the TEMPLATE.
                string persistResult = NewSaveStarter.PrepareSpaceCenterStart(game, save);
                if (string.IsNullOrEmpty(persistResult))
                    ParsekLog.Warn(Tag,
                        $"loadgame spacecenter route: SaveGame(persistent, OVERWRITE) returned empty for save={save ?? string.Empty} (autosave disabled?); ParsekScenario may not re-add on the KSC disk re-read");
                else
                    ParsekLog.Info(Tag,
                        $"loadgame spacecenter route: persisted augmented game (with ParsekScenario) to persistent.sfs save={save ?? string.Empty} path={persistResult}");
                if (!StartLoadedGame(game, playUnscored))
                    return;
                loadInFlight = true;
                loadGameSave = save;
                loadExpectedScene = TestCommandLoadGame.ExpectedSceneFor(route);
                SetExecResult(PendingVerdict, null, null);
                return;
            }

            int idx = game.flightState.activeVesselIdx;
            // Adopt the freshly-loaded game as HighLogic.CurrentGame BEFORE the flight
            // scene change. This is the cold-MAINMENU boot channel: unlike the in-flight
            // quickload path (QuickloadResumeHelpers.CommitValidatedGameLoad), there is
            // no already-running game here, so HighLogic.CurrentGame is null. Stock
            // Game.Load() (invoked by FlightDriver.Start on the RESUME_SAVED_CACHE path)
            // dereferences HighLogic.CurrentGame.Mode on its FIRST statement and only
            // assigns HighLogic.CurrentGame = this LATER (decompiled Game.Load, KSP
            // 1.12.5). With CurrentGame null, that first deref throws the
            // NullReferenceException logged as `Game.Load () / FlightDriver.Start ()`,
            // the active vessel never spawns, and the scene wedges (FlightAutoSave.Start
            // /FlightGlobals.GetFoR NRE flood) until the load-timeout fires. The stock
            // Load-menu / Resume flow sets CurrentGame before the flight scene loads;
            // the in-flight quickload works because the OLD game keeps CurrentGame
            // non-null. Setting it to the loaded game makes the first deref read the
            // correct Mode and the later self-assignment a no-op. Scoped to the null
            // case only (the NRE happens iff CurrentGame is null): a seam LoadGame
            // issued mid-run from a live scene must not swap the running game out
            // from under teardown-window readers (exit autosave, scenario OnSave,
            // GameEvents handlers) before the old scene unloads.
            if (HighLogic.CurrentGame == null)
            {
                ParsekLog.Info(Tag,
                    $"loadgame cold-boot: adopting loaded game as HighLogic.CurrentGame save={save}");
                HighLogic.CurrentGame = game;
            }
            FlightCameraReloadPin.Arm($"TestCommandLoadGame:{save}/{name}");
            // The completion waits for THIS load's onFlightReady, so remember the instance
            // a FLIGHT -> FLIGHT reload is leaving behind (its event already fired).
            ParsekFlight previousFlight = ParsekFlight.Instance;
            loadPrevFlightInstanceId = previousFlight != null ? previousFlight.GetInstanceID() : 0;
            loadSeamFlightReadyObserved = false;
            loadFlightArrivedAt = -1.0;
            loadFlightReadyWaitFrames = 0;
            FlightDriver.StartAndFocusVessel(game, idx);
            loadInFlight = true;
            loadExpectedScene = TestCommandLoadGame.ExpectedSceneFor(route);
            loadGameSave = save;
            SetExecResult(PendingVerdict, null, null);
        }

        // False when the load was turned back (a race save this install cannot play), with the answer given.
        private bool StartLoadedGame(Game game, bool playUnscored)
        {
            ParsekRaceContentGate.StartForSeam(playUnscored, game.Start);
            if (HighLogic.CurrentGame != null)
                return true;
            SetExecResult("ERROR", null, "load-refused");
            return false;
        }

        // ----- RunTests (P5.6, two-phase; R5 isolated) -----
        // Owns an InGameTestRunner (the pump's IsBatchRunning gate reads it). Initiates
        // RunAll() / RunCategory(category) and returns PendingVerdict; completion is
        // deferred (TryCompleteTwoPhase) until the batch stops running, then reports
        // passed/failed/skipped + the exported results filename.
        //
        // [R5] The optional `isolated` arg selects the ISOLATED batch entry points
        // (RunAllIncludingFlightRestore / RunCategoryIncludingFlightRestore) instead of
        // the ordinary ones. They differ in exactly two ways, both in
        // InGameTestRunner: PrepareBatchExecutionIncludingFlightRestore admits a test
        // carrying RestoreBatchFlightBaselineAfterExecution = true even when it sets
        // AllowBatchExecution = false (the ordinary filter drops it, marking it Skipped),
        // and PrepareBatchFlightRestoreExecution runs, which SKIPS the restore-backed
        // tests outright when no flight baseline is available rather than running them
        // against a restore that would silently no-op.
        //
        // Before R5 those two entry points existed, were fully implemented, and were
        // reachable ONLY from the two interactive surfaces (Ctrl+Shift+T and the
        // Settings test-runner window), which left 68 already-written tests
        // unreachable by any unattended path. This arg is the unattended route to them.
        private void RunTestsImpl(ParsedCommand cmd)
        {
            // GUI state gallery, LANE HYGIENE and nothing more - the same rule SaveGame
            // answers. A mock scope cannot survive what this verb does (a load destroys
            // the window instances it injected into; a test batch quicksaves and reverts
            // persistent.sfs), and while no injected member reaches a save, a lane that
            // runs either with a scope live is asking for a picture it will not get. The
            // rule is uniform across every verb that saves or loads, so it reads as a
            // rule rather than as three special cases.
            if (Parsek.UI.Gallery.GuiMockSession.IsLive)
            {
                ParsekLog.Warn(Tag,
                    "runtests refused reason=" + TestCommandSaveGame.RefusedGuiMockReason
                    + " mockState=" + Parsek.UI.Gallery.GuiMockSession.StateId
                    + " mockWindow=" + Parsek.UI.Gallery.GuiMockSession.Window);
                SetExecResult("REJECTED", null,
                    TestCommandSaveGame.RefusedGuiMockReason
                    + " mockState=" + Parsek.UI.Gallery.GuiMockSession.StateId
                    + " (clear it with UiAction op=mock mockState=none first)");
                return;
            }

            string category = ArgOrNull(cmd, "category");
            string isolatedRaw = ArgOrNull(cmd, "isolated");
            string strictRaw = ArgOrNull(cmd, "strict");

            // A WRITTEN-but-empty `category=` is a typo, not an omission. Absent stays
            // RunAll; empty is rejected, matching this verb's `isolated` convention and
            // closing a footgun R5 made destructive (see IsEmptyCategoryArg).
            if (TestCommandRunTests.IsEmptyCategoryArg(category))
            {
                ParsekLog.Warn(Tag,
                    $"runtests rejected reason={TestCommandRunTests.CategoryArgEmptyReason} "
                    + "(category= was written but empty; omit the arg entirely to run ALL categories)");
                SetExecResult("REJECTED", null, TestCommandRunTests.CategoryArgEmptyReason);
                return;
            }

            bool isolated;
            if (!TestCommandRunTests.TryParseIsolatedArg(isolatedRaw, out isolated))
            {
                ParsekLog.Warn(Tag,
                    $"runtests rejected category={category ?? "all"} "
                    + $"reason={TestCommandRunTests.IsolatedArgInvalidReason} raw={isolatedRaw}");
                SetExecResult("REJECTED", null,
                    $"{TestCommandRunTests.IsolatedArgInvalidReason} raw={isolatedRaw ?? string.Empty}");
                return;
            }

            bool strict;
            if (!TestCommandRunTests.TryParseStrictArg(strictRaw, out strict))
            {
                ParsekLog.Warn(Tag,
                    $"runtests rejected category={category ?? "all"} "
                    + $"reason={TestCommandRunTests.StrictArgInvalidReason} raw={strictRaw}");
                SetExecResult("REJECTED", null,
                    $"{TestCommandRunTests.StrictArgInvalidReason} raw={strictRaw ?? string.Empty}");
                return;
            }

            // Multi-category selector (2026-09-07): `category=A,B,C` runs the tokens
            // sequentially. Parsed fail-closed BEFORE anything is dispatched, so a
            // malformed list (an empty token would be the RunAll arm in disguise) is a
            // terminal REJECTED rather than a partial run.
            List<string> selectorCategories;
            string selectorProblem;
            if (!TestCommandRunTests.TryParseCategorySelector(category, out selectorCategories, out selectorProblem))
            {
                ParsekLog.Warn(Tag,
                    $"runtests rejected category={category} "
                    + $"reason={TestCommandRunTests.CategorySelectorMalformedReason} problem={selectorProblem}");
                SetExecResult("REJECTED", null,
                    $"{TestCommandRunTests.CategorySelectorMalformedReason} {selectorProblem}");
                return;
            }
            string selector = category;
            ClearMultiCategoryState();
            if (selectorCategories.Count > 1)
            {
                multiCategoryCurrent = selectorCategories[0];
                multiCategoryPending.AddRange(selectorCategories.GetRange(1, selectorCategories.Count - 1));
                multiCategoryIsolated = isolated;
                multiCategoryCount = selectorCategories.Count;
                // The first token is dispatched through the very same line as a
                // single-category batch below; the pump dispatches the rest.
                category = multiCategoryCurrent;
            }

            // Career-ledger B.4. UNCONDITIONAL assignment, including the absent-arg
            // `false`: that is what makes the flag per-scenario instead of sticky for the
            // rest of the process. This is the ONLY writer of `true` in the product; the
            // three AUTORUN dispatches in TestRunnerShortcut reset the static to `false`
            // immediately before their own RunBatchSelector call, so a strict batch here
            // cannot latch it for a later autorun batch. The batch reads
            // it inside LedgerGroundTruthHarness / Inv8Ledger via
            // LedgerDivergenceReport.HardFailures(strict). Set BEFORE RunBatchSelector so
            // the very first cell of the batch already sees it.
            LedgerGroundTruthDiff.StrictPerIdentityForTesting = strict;

            if (ownedRunner == null)
                ownedRunner = new InGameTestRunner(this);

            if (multiCategoryCurrent != null)
            {
                // The reference driver resets before EVERY token, including the first:
                // the H3 line's `total` counts every test whose Status is not NotRun on
                // the whole runner, so a prior batch on this same owned runner would
                // leak into token 1's per-category line (the fold is category-filtered
                // and would not, leaving the aggregate and the line disagreeing).
                ownedRunner.ResetResults();
                WarnIfCategoryMatchesNoTests(multiCategoryCurrent);
            }
            ownedRunner.RunBatchSelector(category, isolated);

            ParsekLog.Info(Tag,
                $"runtests start category={selector ?? "all"} isolated={Bool(isolated)} "
                + $"strict={Bool(strict)}"
                + (multiCategoryCurrent != null
                    ? $" multi={multiCategoryCount.ToString(CultureInfo.InvariantCulture)}"
                    : string.Empty));
            SetExecResult(PendingVerdict, null, null);
        }

        private void ClearMultiCategoryState()
        {
            multiCategoryCurrent = null;
            multiCategoryPending.Clear();
            multiCategoryIsolated = false;
            multiCategoryCount = 0;
            multiCategoryTally = new AutorunHooks.MultiCategoryBatchTally();
        }

        // Mirrors the autorun driver's per-token warning: a token matching zero
        // discovered tests still runs (an empty RunCategory batch prints
        // `total=0`), and the spec's per-category pin is what reds it; the warning
        // names the token so the log reads as a selector typo rather than a mystery.
        private void WarnIfCategoryMatchesNoTests(string cat)
        {
            int discovered = 0;
            IReadOnlyList<InGameTestInfo> tests = ownedRunner.Tests;
            for (int i = 0; i < tests.Count; i++)
                if (string.Equals(tests[i].Category, cat, StringComparison.Ordinal))
                    discovered++;
            if (discovered == 0)
                ParsekLog.Warn(Tag, $"runtests multi-category token '{cat}' matched 0 discovered tests");
        }

        // Reads the just-settled token's union counts off the runner's tests NOW,
        // before the next token's ResetResults wipes them (the autorun driver's
        // [M-A3 FIX 1] ordering), and folds them into the running aggregate.
        private void FoldSettledMultiCategoryBatch()
        {
            int considered = 0, passed = 0, failed = 0, skipped = 0;
            IReadOnlyList<InGameTestInfo> tests = ownedRunner.Tests;
            for (int i = 0; i < tests.Count; i++)
            {
                InGameTestInfo t = tests[i];
                if (!string.Equals(t.Category, multiCategoryCurrent, StringComparison.Ordinal))
                    continue;
                if (t.Status != TestStatus.NotRun) considered++;
                if (t.Status == TestStatus.Passed) passed++;
                else if (t.Status == TestStatus.Failed) failed++;
                else if (t.Status == TestStatus.Skipped) skipped++;
            }
            multiCategoryTally = AutorunHooks.AccumulateCategoryBatch(
                multiCategoryTally, considered, passed, failed, skipped);
            ParsekLog.Info(Tag,
                $"runtests multi-category token settled category={multiCategoryCurrent} "
                + $"considered={considered} passed={passed} failed={failed} skipped={skipped} "
                + $"batches={multiCategoryTally.Batches}/{multiCategoryCount}");
        }

        // ----- CommitTree / DiscardTree (P5.5, C1) -----
        // CommitTree pre-checks HasActiveTree: with no tree it is ERROR msg=no-active-tree
        // (the production CommitTreeFlight guard is only a screen toast, so we mirror it
        // here as a real terminal verdict). DiscardTree with no tree is an idempotent
        // OK nothing=true; otherwise stop a live recorder then discard via the
        // wrong-context entry point with test-command-specific strings.
        private void CommitTreeImpl(ParsedCommand cmd)
        {
            ParsekFlight flight = ParsekFlight.Instance;
            if (flight == null || !flight.HasActiveTree)
            {
                ParsekLog.Warn(Tag, "committree no-active-tree");
                SetExecResult("ERROR", null, "no-active-tree");
                return;
            }

            flight.CommitTreeFlight();
            flight.FlightEndedByCommand = true;
            ParsekLog.Info(Tag, "committree committed=true");
            SetExecResult("OK", TestCommandRecordingVerbs.BuildCommitPayload(), null);
        }

        private void DiscardTreeImpl(ParsedCommand cmd)
        {
            ParsekFlight flight = ParsekFlight.Instance;
            if (flight == null || !flight.HasActiveTree)
            {
                // Still ask the committed-spawned restore to leave the active vessel idle:
                // a boot restore that has not landed yet would otherwise adopt the tree
                // after this verb reported the host idle.
                flight?.SuppressCommittedSpawnedRestoreForActiveVessel("test-command-discard-nothing");
                ParsekLog.Info(Tag, "discardtree nothing=true");
                SetExecResult("OK", TestCommandRecordingVerbs.BuildDiscardPayload(hadTree: false), null);
                return;
            }

            // Capture the tree's recordings and the reap-gate signals BEFORE teardown:
            // StartRecording's quickload-resume OnSave already wrote their sidecars to
            // disk, and the shared discard core is in-memory-only, so we reap
            // uncommitted sidecars ourselves afterwards (see SelectDiscardReapRecordings
            // and DiscardReapSkipReason for the two guards).
            var discardedRecordings = flight.ActiveTreeForDisplay?.Recordings != null
                ? new List<Recording>(flight.ActiveTreeForDisplay.Recordings.Values)
                : new List<Recording>();
            string discardedTreeId = flight.ActiveTreeForDisplay?.Id;
            string discardedTreeName = flight.ActiveTreeForDisplay?.TreeName;
            var scenario = ParsekScenario.Instance;
            string reapSkipReason = TestCommandRecordingVerbs.DiscardReapSkipReason(
                reFlyMarkerActive: scenario?.ActiveReFlySessionMarker != null,
                mergeJournalActive: scenario?.ActiveMergeJournal != null,
                restoringActiveTree: ParsekFlight.restoringActiveTree);

            if (ParsekFlight.HasLiveRecorderForTagging())
                flight.StopRecording();
            // No shared-core reap here — this verb owns its own reap below, and its
            // `discardtree sidecar-reap: ...` summary line is pinned verbatim by the
            // S0.5 harness spec. Letting the shared core reap first would leave that
            // line reporting reaped=0.
            flight.AutoDiscardActiveTreeWithMessage(
                reason: "test-command-discard",
                screenMessage: "Recording discarded (test command)",
                ledgerRecalcReason: "test-command-discard",
                reapSidecars: false);

            // The discarded tree is usually a committed-restore clone of the active
            // vessel's committed tree, and the committed original stays in committed
            // storage, so the 1 Hz committed-spawned restore retry would re-clone and
            // re-adopt it within a second (todo
            // HARNESS-BOOT-DISCARD-RACES-COMMITTED-SPAWNED-RESTORE). Keep the vessel idle
            // until a live tree or recorder exists, the active vessel changes, or the
            // scene ends.
            flight.SuppressCommittedSpawnedRestoreForActiveVessel("test-command-discard");
            flight.FlightEndedByCommand = true;

            if (reapSkipReason != null)
            {
                ParsekLog.Info(Tag, $"discardtree sidecar-reap: skipped reason={reapSkipReason}");
            }
            else
            {
                var knownIdsAfterDiscard = RecordingStore.BuildKnownRecordingIds();
                var reapList = TestCommandRecordingVerbs.SelectDiscardReapRecordings(
                    discardedRecordings, knownIdsAfterDiscard);
                int reaped = 0;
                int reapFailed = 0;
                int fullyRemoved = 0;
                foreach (var rec in reapList)
                {
                    try
                    {
                        if (RecordingFileJanitor.DeleteRecordingFiles(rec))
                            fullyRemoved++;
                        reaped++;
                    }
                    catch (Exception ex)
                    {
                        reapFailed++;
                        ParsekLog.Warn(Tag,
                            $"discardtree sidecar-reap failed for id={rec.RecordingId}: {ex.Message}");
                    }
                }
                ParsekLog.Info(Tag,
                    $"discardtree sidecar-reap: treeRecordings={discardedRecordings.Count} knownAfterDiscard={knownIdsAfterDiscard.Count} reaped={reaped} failed={reapFailed}");
                // Same note as the gameplay discard paths: an F9 into a quicksave that
                // still holds this tree must start a fresh recording, not resume into
                // the deleted ids.
                if (fullyRemoved > 0)
                    TreeDiscardService.NoteTreeDiscardedThisSession(discardedTreeId, discardedTreeName, fullyRemoved);
            }

            ParsekLog.Info(Tag, "discardtree discarded=true");
            SetExecResult("OK", TestCommandRecordingVerbs.BuildDiscardPayload(hadTree: true), null);
        }

        // ----- MissionMark (P5.3) -----
        // Emits the stable MISSIONMARK correlation line (any scene) and echoes the label. A
        // label starting fxc1- also starts a leg of the FXC flight rig (part parity P9 X8,
        // lane FXC-1), which runs on its own after this step answers; every other label only
        // stamps the line.
        private void MissionMarkImpl(ParsedCommand cmd)
        {
            string label = ArgOrNull(cmd, "label") ?? string.Empty;
            TestCommandMissionMark.EmitMark(label, CurrentUt());
            Parsek.InGameTests.FxFlightCompareRig.OnMark(label);
            SetExecResult("OK", Payload(Kv("label", label)), null);
        }

        // ===== M-C1 seam verbs (batch 1): InvokeRewind + AnswerMergeDialog (Lane A) =====
        // The two-phase InvokeRewind / AnswerMergeDialog Unity appliers. Every decision they
        // make is factored into the pure TestCommandInvokeRewind / TestCommandMergeAnswer
        // deciders (xUnit-covered); these bodies only sample live KSP state, call the real
        // RewindInvoker / MergeDialog surfaces, and stash the verdict via SetExecResult /
        // the PENDING sentinel. TimeJumpImpl / KscActionImpl / TryCompleteTimeJump are
        // provided by the sibling Lane B partial (design's names).

        // Reflection handles for locating the live re-fly merge popup by name and invoking
        // the chosen DialogGUIButton's OWN callback (the same surfaces the in-game
        // UnfinishedFlightSealDialogTest binds). Null-safe: a failed bind degrades to a
        // no-live-dialog terminal rather than throwing.
        private static readonly FieldInfo PopupDialogToDisplayField =
            typeof(PopupDialog).GetField("dialogToDisplay",
                BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic);
        private static readonly FieldInfo MultiOptionDialogNameField =
            typeof(MultiOptionDialog).GetField("name",
                BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic);
        private static readonly FieldInfo MultiOptionDialogOptionsField =
            typeof(MultiOptionDialog).GetField("Options",
                BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic);
        private static readonly MethodInfo DialogGuiButtonOptionSelectedMethod =
            typeof(DialogGUIButton).GetMethod("OptionSelected",
                BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic);

        // ----- InvokeRewind (two-phase, irreversible, gate-routed) -----
        // Resolves the RewindPoint + slot from ParsekScenario, routes through the real
        // five-precondition RewindInvoker.CanInvoke gate (decline -> REJECTED refly-gate
        // <reason> verbatim), then StartInvoke and hold the FIFO head until a fresh re-fly
        // marker lands across the scene reload. Dispatch already refused merge-journal /
        // load-in-flight / recording-active.
        private void InvokeRewindImpl(ParsedCommand cmd)
        {
            string rpArg = ArgOrNull(cmd, "rp");
            string slotArg = ArgOrNull(cmd, "slot");
            ParsekLog.Info(Tag, $"invokerewind start rp={rpArg ?? string.Empty} slot={slotArg ?? string.Empty}");

            // An absent rp / slot arg is just a target that cannot resolve, so it rides the
            // design's unknown-rp / unknown-slot vocabulary (edge case 1), not a separate
            // missing-arg reason.
            if (string.IsNullOrEmpty(rpArg)) { ParsekLog.Warn(Tag, "invokerewind refused: unknown-rp (arg absent)"); SetExecResult("REJECTED", null, "unknown-rp"); return; }
            if (string.IsNullOrEmpty(slotArg)) { ParsekLog.Warn(Tag, "invokerewind refused: unknown-slot (arg absent)"); SetExecResult("REJECTED", null, "unknown-slot"); return; }
            if (!int.TryParse(slotArg, NumberStyles.Integer, CultureInfo.InvariantCulture, out int slotIndex))
            {
                ParsekLog.Warn(Tag, $"invokerewind refused: unknown-slot (unparseable) slot={slotArg}");
                SetExecResult("REJECTED", null, "unknown-slot");
                return;
            }

            ParsekScenario scenario = ParsekScenario.Instance;
            if (scenario == null)
            {
                ParsekLog.Warn(Tag, "invokerewind no-scenario");
                SetExecResult("ERROR", null, "no-scenario");
                return;
            }

            RewindPoint rp = null;
            if (scenario.RewindPoints != null)
            {
                foreach (RewindPoint candidate in scenario.RewindPoints)
                    if (candidate != null && candidate.RewindPointId == rpArg) { rp = candidate; break; }
            }
            if (rp == null)
            {
                ParsekLog.Warn(Tag, $"invokerewind refused: unknown-rp rp={rpArg}");
                SetExecResult("REJECTED", null, "unknown-rp");
                return;
            }

            ChildSlot selected = null;
            if (rp.ChildSlots != null)
            {
                foreach (ChildSlot s in rp.ChildSlots)
                    if (s != null && s.SlotIndex == slotIndex) { selected = s; break; }
            }
            if (selected == null)
            {
                ParsekLog.Warn(Tag, $"invokerewind refused: unknown-slot rp={rpArg} slot={slotIndex}");
                SetExecResult("REJECTED", null, "unknown-slot");
                return;
            }

            if (!RewindInvoker.CanInvoke(rp, selected, out string reason))
            {
                string msg = TestCommandInvokeRewind.GateRefusalMsg(reason);
                ParsekLog.Warn(Tag, $"invokerewind refused: {msg}");
                SetExecResult("REJECTED", null, msg);
                return;
            }

            if (!TestCommandInvokeRewind.TryParseFault(
                    ArgOrNull(cmd, TestCommandInvokeRewind.FaultKey), out bool shipMissing)
                || (shipMissing && !RewindInvoker.ArmAutomationShipMissingFault(armed)))
            {
                ParsekLog.Warn(Tag, $"invokerewind refused: {TestCommandInvokeRewind.FaultArgInvalidReason}");
                SetExecResult("REJECTED", null, TestCommandInvokeRewind.FaultArgInvalidReason);
                return;
            }

            rewindRpArg = rpArg;
            rewindSlotArg = slotArg;
            // StartInvoke runs the synchronous PRE-LOAD phase and triggers the scene reload;
            // completion is deferred until the fresh marker lands (TryCompleteInvokeRewind).
            RewindInvoker.StartInvoke(rp, selected);
            SetExecResult(PendingVerdict, null, null);
        }

        private void TryCompleteInvokeRewind(double now)
        {
            double elapsed = now - completionStartedAt;
            double budget = DeferralBudget.BudgetSeconds("InvokeRewind");
            ParsekScenario scenario = ParsekScenario.Instance;
            ReFlySessionMarker marker = scenario != null ? scenario.ActiveReFlySessionMarker : null;
            RewindCompletionDecision decision = TestCommandInvokeRewind.DecideRewindCompletion(
                elapsed, RewindInvokeContext.Pending, marker != null, budget);
            if (decision == RewindCompletionDecision.StillWaiting)
                return;

            string id = completionId; long seq = completionSeq; string verb = completionVerb;
            string rpArg = rewindRpArg; string slotArg = rewindSlotArg;
            ClearTwoPhase();

            switch (decision)
            {
                case RewindCompletionDecision.CompleteOk:
                {
                    string session = marker != null ? marker.SessionId : string.Empty;
                    uint activePid = marker != null ? marker.SelectedRootPartPersistentId : 0u;
                    List<KeyValuePair<string, string>> payload =
                        TestCommandInvokeRewind.BuildCompletePayload(session, rpArg, slotArg, activePid);
                    ParsekLog.Info(Tag,
                        $"invokerewind complete session={session ?? string.Empty} activePid={activePid.ToString(CultureInfo.InvariantCulture)}");
                    EmitExecutedTerminal(id, seq, verb, "OK", payload, null, dequeueHead: true);
                    break;
                }
                case RewindCompletionDecision.RewindFailed:
                    ParsekLog.Error(Tag,
                        $"invokerewind failed reason=rewind-failed elapsed={elapsed.ToString("F1", CultureInfo.InvariantCulture)}s");
                    EmitExecutedTerminal(id, seq, verb, "ERROR", null, "rewind-failed", dequeueHead: true);
                    break;
                case RewindCompletionDecision.RewindTimeout:
                    TestCommandDiagnostics.Timeout(id, verb, elapsed, "rewind-timeout");
                    ParsekLog.Error(Tag,
                        $"invokerewind failed reason=rewind-timeout elapsed={elapsed.ToString("F1", CultureInfo.InvariantCulture)}s");
                    EmitExecutedTerminal(id, seq, verb, "ERROR", null, "rewind-timeout", dequeueHead: true);
                    break;
            }
        }

        // ----- AnswerMergeDialog (AnyScene, find-popup-by-name, conclude-and-answer) -----
        // The single command that both SURFACES and ANSWERS the re-fly merge dialog (the
        // folded conclude-and-answer design that avoids the FIFO-starvation deadlock). If no
        // dialog is up yet but a re-fly marker is live, it DRIVES the conclusion scene-exit
        // (a LoadScene to SPACECENTER), then locates the live popup by name and invokes the
        // chosen DialogGUIButton's OWN callback.
        private void AnswerMergeDialogImpl(ParsedCommand cmd)
        {
            string choiceArg = ArgOrNull(cmd, "choice");
            MergeAnswerChoice choice = TestCommandMergeAnswer.MapChoice(choiceArg);
            if (choice == MergeAnswerChoice.Unknown)
            {
                ParsekLog.Warn(Tag, $"answermergedialog refused reason=unknown-choice choice={choiceArg ?? string.Empty}");
                SetExecResult("REJECTED", null, "unknown-choice");
                return;
            }

            // WHICH dialog. Defaults to the tree merge dialog, which is what every spec
            // written before this arg existed meant, and is a closed set rather than a bare
            // default so a value outside it fails loudly instead of silently answering the
            // merge dialog. The pre-switch decision dialog is deliberately NOT in the set:
            // this verb completes on the post-answer scene settling out of FLIGHT, and that
            // dialog's buttons end in SetActiveVessel, which for a loaded target changes no
            // scene at all - so answering it here would time out over an answer that
            // landed. It is reachable for inspection through UiAction op=dialog.
            if (!TestCommandUiDialog.TryParseAnswerDialog(
                    ArgOrNull(cmd, TestCommandUiDialog.DialogArg), out string dialogToken,
                    out string dialogReject))
            {
                string raw = ArgOrNull(cmd, TestCommandUiDialog.DialogArg) ?? string.Empty;
                ParsekLog.Warn(Tag, $"answermergedialog refused reason={dialogReject} "
                    + $"dialog={raw}");
                SetExecResult("REJECTED", null,
                    $"{dialogReject} dialog={raw} "
                    + $"valid={TestCommandUiDialog.ValidAnswerDialogNames}");
                return;
            }
            string dialogName = MergeDialog.DialogName;
            ParsekLog.Verbose(Tag, $"answermergedialog target dialog={dialogToken} "
                + $"name={dialogName}");

            string exitRaw = ArgOrNull(cmd, TestCommandMergeAnswer.ExitArg);
            string exitReject = TestCommandMergeAnswer.ParseExit(exitRaw, out ReFlyConclusionExit exit);
            if (exitReject != null)
            {
                ParsekLog.Warn(Tag, $"answermergedialog refused reason={exitReject} exit={exitRaw}");
                SetExecResult("REJECTED", null, exitReject);
                return;
            }
            mergeAnswerExit = exit;

            ParsekScenario scenario = ParsekScenario.Instance;
            bool markerLive = scenario != null && scenario.ActiveReFlySessionMarker != null;

            PopupDialog popup = markerLive ? FindPopupByName(dialogName) : null;
            if (popup == null)
            {
                if (!markerLive)
                {
                    // The popup was dismissed between the dispatch sample and execute, and
                    // there is no re-fly marker to re-surface one (edge case 10).
                    ParsekLog.Warn(Tag, "answermergedialog failed reason=no-live-dialog");
                    SetExecResult("ERROR", null, "no-live-dialog");
                    return;
                }
                // Marker live, no dialog yet: drive the re-fly conclusion scene-exit. The
                // SceneExitInterceptor prefix fires synchronously and (on the in-place path)
                // spawns the pre-transition dialog now. The deferred POST-transition dialog
                // is retired (todo GUI-D5): a missed pre-transition catch now auto-commits
                // the pending tree, so the completion re-scan finds no dialog and the verb
                // times out instead of answering.
                //
                // S4.1-PREFIX-RACE: the in-place path needs the restored tree to be ACTIVE
                // (ShouldShowDialogBeforeSceneChange requires hasActiveTree; the re-fly
                // marker alone is insufficient), and the resume that makes it active
                // (RewindInvoker.RestoreActiveTreeFromPending) is an asynchronous coroutine
                // that runs AFTER InvokeRewind's marker-keyed completion. Driving in that
                // window models a scene exit faster than any human route and slips past the
                // prefix un-intercepted (tree still pending-Limbo -> DialogVariant.None).
                // So when the tree is not yet active in FLIGHT, defer the drive to
                // TryCompleteAnswerMergeDialog, bounded by ReFlyResumeSettleBudgetSeconds;
                // a never-settling resume (restore give-up / placeholder mode) falls back
                // to driving anyway; with the POST-transition dialog retired that exit
                // auto-commits and the verb times out (no lane takes this path).
                ParsekFlight settleFlight = ParsekFlight.Instance;
                ConclusionDriveDecision driveDecision = TestCommandMergeAnswer.DecideConclusionDrive(
                    sceneIsFlight: HighLogic.LoadedScene == GameScenes.FLIGHT,
                    hasActiveTree: settleFlight != null && settleFlight.HasActiveTree,
                    elapsedSeconds: 0.0,
                    settleBudgetSeconds: TestCommandMergeAnswer.ReFlyResumeSettleBudgetSeconds);
                if (driveDecision == ConclusionDriveDecision.WaitForResume)
                {
                    ParsekLog.Info(Tag,
                        $"answermergedialog waiting for re-fly resume to settle before " +
                        $"driving the conclusion sess={scenario.ActiveReFlySessionMarker?.SessionId ?? "<no-id>"} " +
                        "(restored tree not yet active in FLIGHT - driving now would slip " +
                        "past the scene-exit prefix un-intercepted)");
                    mergeAnswerDrivePending = true;
                }
                else
                {
                    popup = DriveReFlyConclusion(scenario);
                }
            }

            if (popup != null)
            {
                if (!TryInvokeMergeButton(popup, choice, out string invokeError))
                {
                    if (TestCommandMergeAnswer.IsMergeRefusalReason(invokeError))
                    {
                        ParsekLog.Warn(Tag, $"answermergedialog refused reason={invokeError} choice={ChoiceWire(choice)}");
                        SetExecResult("REJECTED", null, invokeError);
                        return;
                    }
                    ParsekLog.Warn(Tag, $"answermergedialog failed reason={invokeError}");
                    SetExecResult("ERROR", null, invokeError);
                    return;
                }
                mergeAnswerApplied = true;
                mergeAnswerResult = TestCommandMergeAnswer.ResultLabel(choice);
                ParsekLog.Info(Tag, $"answermergedialog choice={ChoiceWire(choice)} result={mergeAnswerResult}");
            }
            else
            {
                mergeAnswerApplied = false;
            }

            mergeAnswerChoice = choice;
            SetExecResult(PendingVerdict, null, null);
        }

        // Drive the re-fly conclusion scene-exit and return the pre-transition popup if
        // the prefix intercepted (null on the placeholder-mode / deferred-dialog path).
        //
        // S4.1-DEFERRED-DIALOG: persist BEFORE the LoadScene, or this driven exit
        // models a scene exit that no stock UI route performs. AtomicMarkerWrite
        // assigns the re-fly marker IN MEMORY ONLY (RewindInvoker.cs); its
        // durability comes from a later ParsekScenario.OnSave, and in production one
        // always runs first - stock saveAndExit saves BEFORE the LoadScene prefix
        // fires (see the comment in SceneExitInterceptor.TryAutoDiscardIdleActiveTree),
        // and SafeWritePersistent exists precisely to cover the stock routes that
        // do not. Driving a raw LoadScene skipped both, so SPACECENTER's OnLoad read
        // `Marker loaded: none`, LoadTimeSweep discarded the provisional as a zombie
        // (correctly - to the product an unpersisted marker plus a NotCommitted
        // provisional is indistinguishable from a crash mid-re-fly), the session
        // ended `<cleared>`, and the dialog that surfaced was a PLAIN whole-tree
        // merge dialog that FindReFlyMergePopup cannot match because it is gated on
        // markerLive. The verb then timed out at its budget with
        // reason=answer-timeout and S4.1 was deterministically INVALID.
        //
        // That fix belongs HERE, in the seam, NOT in the product: making the marker
        // durable at invoke time would change crash-recovery semantics for the worse
        // (a crash mid-re-fly would resurrect a dead session instead of cleanly
        // restoring the pre-rewind state), and MergeJournalOrchestrator /
        // LoadTimeSweep marker semantics stay untouched this way. Same error class
        // as the R1 fixture that omitted `RECORDING_TREE isActive=True`: a DRIVEN
        // flow diverging from production shape and presenting as a product defect.
        private PopupDialog DriveReFlyConclusion(ParsekScenario scenario)
        {
            ReFlyConclusionExit exit = mergeAnswerExit;
            GameScenes destination = TestCommandMergeAnswer.ExitDestination(exit);
            string sess = scenario?.ActiveReFlySessionMarker?.SessionId ?? "<no-id>";
            if (!TestCommandMergeAnswer.ExitSavesFirst(exit))
            {
                // Stock's Quit without saving (PauseMenu.drawExitWithoutSaveOptions, decompiled
                // KSP 1.12.5): the confirm-exit, then LoadScene, no save. A live Re-Fly keeps
                // its dialog on that exit (NoSaveSceneExit.ShouldFollowTheSave), and the
                // dialog's own postChoice persists after the answer, so the marker this branch
                // leaves unsaved is concluded before any save the destination reads.
                if (HighLogic.CurrentGame != null)
                    GameEvents.onSceneConfirmExit.Fire(HighLogic.CurrentGame.startScene);
                ParsekLog.Info(Tag,
                    $"answermergedialog driving re-fly conclusion quit-without-saving dest={destination} " +
                    $"(sess={sess}) - stock no-save exit: confirm-exit, no save");
                HighLogic.LoadScene(destination);
                return FindReFlyMergePopup();
            }

            bool persisted = SceneExitInterceptor.SafeWritePersistent(destination);
            ParsekLog.Info(Tag,
                $"answermergedialog driving re-fly conclusion scene-exit " +
                $"(persisted={persisted} sess={sess} exit={TestCommandMergeAnswer.ExitToken(exit)} dest={destination}) " +
                "- the marker must survive into the destination scene or the load-time " +
                "sweep discards this session's provisional as a zombie");
            HighLogic.LoadScene(destination);
            return FindReFlyMergePopup();
        }

        private void TryCompleteAnswerMergeDialog(double now)
        {
            double elapsed = now - completionStartedAt;
            double budget = DeferralBudget.BudgetSeconds("AnswerMergeDialog");

            // Deferred conclusion drive (S4.1-PREFIX-RACE): the Execute found a live
            // marker but the in-place-continuation resume had not yet made the restored
            // tree active. Re-evaluate each safe-point frame; once the tree is active
            // (normal case, well under a second) drive the exit so it hits the
            // scene-exit prefix and spawns the pre-transition dialog. On settle-budget
            // expiry drive anyway - the deferred POST-transition dialog path below
            // concludes the session exactly as it did before the wait existed.
            if (!mergeAnswerApplied && mergeAnswerDrivePending)
            {
                ParsekScenario driveScenario = ParsekScenario.Instance;
                bool driveMarkerLive = driveScenario != null
                    && driveScenario.ActiveReFlySessionMarker != null;
                if (!driveMarkerLive)
                {
                    // Marker vanished while waiting (something else concluded the
                    // session). Fall through to the normal completion decider, which
                    // bounds the wait at the verb budget.
                    mergeAnswerDrivePending = false;
                    ParsekLog.Warn(Tag,
                        "answermergedialog re-fly marker vanished while waiting for the " +
                        "resume to settle - falling through to the completion scan");
                }
                else
                {
                    ParsekFlight settleFlight = ParsekFlight.Instance;
                    ConclusionDriveDecision driveDecision = TestCommandMergeAnswer.DecideConclusionDrive(
                        sceneIsFlight: HighLogic.LoadedScene == GameScenes.FLIGHT,
                        hasActiveTree: settleFlight != null && settleFlight.HasActiveTree,
                        elapsedSeconds: elapsed,
                        settleBudgetSeconds: TestCommandMergeAnswer.ReFlyResumeSettleBudgetSeconds);
                    if (driveDecision == ConclusionDriveDecision.WaitForResume)
                        return;
                    if (driveDecision == ConclusionDriveDecision.DriveUnsettled)
                        ParsekLog.Warn(Tag,
                            $"answermergedialog re-fly resume did not settle within " +
                            $"{TestCommandMergeAnswer.ReFlyResumeSettleBudgetSeconds.ToString("F0", CultureInfo.InvariantCulture)}s " +
                            "- driving the conclusion anyway (deferred-dialog fallback path)");
                    mergeAnswerDrivePending = false;
                    // Parity with the Execute branch (PR #1394 review): a dialog may
                    // already be live if something else exited FLIGHT during the wait
                    // (marker survives, deferred dialog spawned) - answer it instead of
                    // firing a second driven exit on top of it.
                    PopupDialog drivenPopup = FindReFlyMergePopup();
                    if (drivenPopup == null)
                        drivenPopup = DriveReFlyConclusion(driveScenario);
                    if (drivenPopup != null)
                    {
                        if (TryInvokeMergeButton(drivenPopup, mergeAnswerChoice, out string driveInvokeError))
                        {
                            mergeAnswerApplied = true;
                            mergeAnswerResult = TestCommandMergeAnswer.ResultLabel(mergeAnswerChoice);
                            ParsekLog.Info(Tag,
                                $"answermergedialog choice={ChoiceWire(mergeAnswerChoice)} result={mergeAnswerResult}");
                        }
                        else
                        {
                            string did = completionId; long dseq = completionSeq; string dverb = completionVerb;
                            ClearTwoPhase();
                            if (TestCommandMergeAnswer.IsMergeRefusalReason(driveInvokeError))
                            {
                                ParsekLog.Warn(Tag, $"answermergedialog refused reason={driveInvokeError} choice={ChoiceWire(mergeAnswerChoice)}");
                                EmitExecutedTerminal(did, dseq, dverb, "REJECTED", null, driveInvokeError, dequeueHead: true);
                                return;
                            }
                            ParsekLog.Warn(Tag, $"answermergedialog failed reason={driveInvokeError}");
                            EmitExecutedTerminal(did, dseq, dverb, "ERROR", null, driveInvokeError, dequeueHead: true);
                            return;
                        }
                    }
                    // drivenPopup null: placeholder-mode path - the deferred
                    // POST-transition dialog spawns after the exit settles and the
                    // re-scan below invokes the button then.
                }
            }

            // Post-settle re-scan (placeholder-mode path): the deferred POST-transition dialog
            // spawns after the driven exit settles; invoke the chosen button THEN.
            if (!mergeAnswerApplied)
            {
                ParsekScenario scenario = ParsekScenario.Instance;
                bool markerLive = scenario != null && scenario.ActiveReFlySessionMarker != null;
                PopupDialog popup = markerLive ? FindReFlyMergePopup() : null;
                if (popup != null)
                {
                    if (TryInvokeMergeButton(popup, mergeAnswerChoice, out string invokeError))
                    {
                        mergeAnswerApplied = true;
                        mergeAnswerResult = TestCommandMergeAnswer.ResultLabel(mergeAnswerChoice);
                        ParsekLog.Info(Tag, $"answermergedialog deferred-dialog answered result={mergeAnswerResult}");
                    }
                    else if (TestCommandMergeAnswer.IsMergeRefusalReason(invokeError))
                    {
                        string rid = completionId; long rseq = completionSeq; string rverb = completionVerb;
                        MergeAnswerChoice rch = mergeAnswerChoice;
                        ClearTwoPhase();
                        ParsekLog.Warn(Tag, $"answermergedialog refused reason={invokeError} choice={ChoiceWire(rch)}");
                        EmitExecutedTerminal(rid, rseq, rverb, "REJECTED", null, invokeError, dequeueHead: true);
                        return;
                    }
                    else if (invokeError == "choice-unavailable")
                    {
                        string tid = completionId; long tseq = completionSeq; string tverb = completionVerb;
                        ClearTwoPhase();
                        ParsekLog.Warn(Tag, "answermergedialog failed reason=choice-unavailable");
                        EmitExecutedTerminal(tid, tseq, tverb, "ERROR", null, "choice-unavailable", dequeueHead: true);
                        return;
                    }
                }
            }

            // Scene-settle ALONE is never OK: the pure decider requires answer-applied AND a
            // settled, cleared (non-FLIGHT, non-LOADING) scene. The scene classification lives
            // inside DecideAnswerCompletion (mirroring DecideLoadCompletion), so the addon just
            // hands it the mapped scene.
            TestCommandScene scene = MapScene(HighLogic.LoadedScene);
            AnswerCompletionDecision decision =
                TestCommandMergeAnswer.DecideAnswerCompletion(elapsed, mergeAnswerApplied, scene, budget);
            if (decision == AnswerCompletionDecision.StillWaiting)
                return;

            string id = completionId; long seq = completionSeq; string verb = completionVerb;
            MergeAnswerChoice ch = mergeAnswerChoice; string result = mergeAnswerResult;
            ClearTwoPhase();

            if (decision == AnswerCompletionDecision.CompleteOk)
            {
                List<KeyValuePair<string, string>> payload =
                    TestCommandMergeAnswer.BuildCompletePayload(ChoiceWire(ch), result);
                ParsekLog.Info(Tag, $"answermergedialog complete choice={ChoiceWire(ch)} result={result ?? string.Empty}");
                EmitExecutedTerminal(id, seq, verb, "OK", payload, null, dequeueHead: true);
            }
            else if (decision == AnswerCompletionDecision.AnswerAppliedSceneStall)
            {
                // The answer landed (an irreversible merge / discard / seal committed) but the
                // post-answer scene stalled past the budget. Carry the applied fact so the
                // orchestrator never reads a committed merge as a clean failure.
                List<KeyValuePair<string, string>> payload =
                    TestCommandMergeAnswer.BuildAppliedStallPayload(ChoiceWire(ch), result);
                TestCommandDiagnostics.Timeout(id, verb, elapsed, "answer-applied-scene-stall");
                ParsekLog.Error(Tag,
                    $"answermergedialog applied-scene-stall choice={ChoiceWire(ch)} result={result ?? string.Empty} elapsed={elapsed.ToString("F1", CultureInfo.InvariantCulture)}s");
                EmitExecutedTerminal(id, seq, verb, "ERROR", payload, "answer-applied-scene-stall", dequeueHead: true);
            }
            else // AnswerTimeout
            {
                TestCommandDiagnostics.Timeout(id, verb, elapsed, "answer-timeout");
                ParsekLog.Error(Tag,
                    $"answermergedialog timeout elapsed={elapsed.ToString("F1", CultureInfo.InvariantCulture)}s");
                EmitExecutedTerminal(id, seq, verb, "ERROR", null, "answer-timeout", dequeueHead: true);
            }
        }

        // The completion payload echoes the CANONICAL wire token for the resolved role, not
        // the arg the caller sent: a "commit" alias round-trips as choice=merge.
        private static string ChoiceWire(MergeAnswerChoice c)
        {
            switch (c)
            {
                case MergeAnswerChoice.Merge: return "merge";
                case MergeAnswerChoice.Discard: return "discard";
                case MergeAnswerChoice.Seal: return "seal";
                default: return "unknown";
            }
        }

        // Locate the live re-fly merge popup. Returns null when no popup with that name is
        // live or the reflection bind failed.
        private static PopupDialog FindReFlyMergePopup()
        {
            // The dispatch readiness bit and the completion re-scan both mean "the tree
            // merge dialog": the only answerable dialog token today resolves to this name
            // (TestCommandUiDialog.ValidAnswerDialogNames), so there is one name to look up
            // and no per-call state to thread through the pump.
            return FindPopupByName(MergeDialog.DialogName);
        }

        /// <summary>
        /// The live <c>PopupDialog</c> whose <c>MultiOptionDialog</c> name is
        /// <paramref name="dialogName"/>, or null.
        ///
        /// <para>SCOPED BY NAME, and that is the fix rather than a refactor.
        /// <c>TryInvokeMergeButton</c> selects a button BY ORDER, and until the pre-switch
        /// decision dialog got its own name (<c>MergeDialog.PreSwitchDialogName</c>) three
        /// spawn sites shared one - so a pre-switch popup live at the moment
        /// <c>AnswerMergeDialog</c> ran would have had its merge action invoked by a step
        /// that believed it was concluding a re-fly. The dispatch bit narrowed the window
        /// by also requiring a live re-fly marker, which is a correlation and not an
        /// identity: both dialogs are reachable inside one re-fly attempt. Now the verb
        /// looks up exactly the dialog its <c>dialog=</c> arg names.</para>
        /// </summary>
        private static PopupDialog FindPopupByName(string dialogName)
        {
            if (string.IsNullOrEmpty(dialogName)) return null;
            if (PopupDialogToDisplayField == null || MultiOptionDialogNameField == null)
                return null;
            PopupDialog[] popups = UnityEngine.Object.FindObjectsOfType<PopupDialog>();
            if (popups == null) return null;
            for (int i = 0; i < popups.Length; i++)
            {
                MultiOptionDialog dialog = PopupDialogToDisplayField.GetValue(popups[i]) as MultiOptionDialog;
                if (dialog == null) continue;
                string name = MultiOptionDialogNameField.GetValue(dialog) as string;
                if (name == dialogName) return popups[i];
            }
            return null;
        }

        // Select the DialogGUIButton for the chosen role by ORDER (stable across all
        // ShowTreeDialog overloads: [Merge, (Seal), Discard]) and invoke its OWN callback.
        // seal against a 2-button dialog -> choice-unavailable.
        private bool TryInvokeMergeButton(PopupDialog popup, MergeAnswerChoice choice, out string error)
        {
            error = null;
            List<DialogGUIButton> buttons = GetDialogButtons(popup);
            if (buttons.Count == 0 || DialogGuiButtonOptionSelectedMethod == null)
            {
                error = "no-live-dialog";
                return false;
            }

            DialogGUIButton target;
            switch (choice)
            {
                case MergeAnswerChoice.Merge:
                    var labels = new List<string>(buttons.Count);
                    for (int i = 0; i < buttons.Count; i++)
                        labels.Add(buttons[i]?.OptionText);
                    if (TestCommandMergeAnswer.IsMergeNotOffered(choice, labels))
                    {
                        // The refused-merge dialog (Discard only): button 0 is Discard, so a
                        // by-order press would discard while the seam reported a commit.
                        error = TestCommandMergeAnswer.MergeNotOfferedReason;
                        return false;
                    }
                    target = buttons[0];
                    break;
                case MergeAnswerChoice.Discard:
                    target = buttons[buttons.Count - 1];
                    break;
                case MergeAnswerChoice.Seal:
                    if (buttons.Count < 3) { error = "choice-unavailable"; return false; }
                    target = buttons[1];
                    break;
                default:
                    error = "choice-unavailable";
                    return false;
            }

            // The button lambda runs its action INSIDE the callback (MergeCommit / MergeDiscard
            // / RunPreTransitionAction), synchronously in this frame - honoring the
            // deferred-field PopupDialog callback trap.
            int refusalsBefore = MergeDialog.MergeDominanceRefusalCount;
            DialogGuiButtonOptionSelectedMethod.Invoke(target, null);
            if (TestCommandMergeAnswer.WasMergeRefusedAtClick(
                    choice, refusalsBefore, MergeDialog.MergeDominanceRefusalCount))
            {
                error = TestCommandMergeAnswer.MergeRefusedAtClickReason;
                return false;
            }
            return true;
        }

        private static List<DialogGUIButton> GetDialogButtons(PopupDialog popup)
        {
            var result = new List<DialogGUIButton>();
            if (popup == null || PopupDialogToDisplayField == null || MultiOptionDialogOptionsField == null)
                return result;
            MultiOptionDialog dialog = PopupDialogToDisplayField.GetValue(popup) as MultiOptionDialog;
            if (dialog == null) return result;
            DialogGUIBase[] options = MultiOptionDialogOptionsField.GetValue(dialog) as DialogGUIBase[];
            if (options == null) return result;
            // Walks NESTED layouts, not just the top level of `options`: a dialog that puts
            // its buttons inside a DialogGUIHorizontalLayout / DialogGUIVerticalLayout - the
            // ordinary way to place two buttons on one row - used to report zero buttons
            // here, which reached `UiAction op=dialog` as `nbuttons=0` over a popup that
            // plainly has some. Depth-first left-to-right, so the by-position selection in
            // TryPressMergeDialogButton still means what it says.
            return TestCommandUiDialog.CollectButtons(options);
        }

        // The KscAction dispatch readiness bit (CareerPresent). CAREER mode + the singleton
        // relevant to the head's sub-action. Read only by the KscAction defer; harmless for
        // any other head.
        private static bool IsCareerReady(ParsedCommand head)
        {
            Game game = HighLogic.CurrentGame;
            if (game == null || game.Mode != Game.Modes.CAREER) return false;
            string action = head.Args != null && head.Args.TryGetValue("action", out string a) ? a : null;
            switch (action)
            {
                case "research-node":
                    return ResearchAndDevelopment.Instance != null;
                case "hire-kerbal":
                case "dismiss-kerbal":
                case "sack-kerbal":
                case "assign-crew":
                    return game.CrewRoster != null;
                case "upgrade-facility":
                case "repair-facility":
                    return Funding.Instance != null;
                case "demolish-building":
                    return true;
                case "accept-contract":
                case "decline-contract":
                case "cancel-contract":
                    // Accept pays the contract's advance into Funding; Decline and Cancel
                    // move reputation and Cancel charges the penalty.
                    return Funding.Instance != null && Contracts.ContractSystem.Instance != null;
                case "activate-strategy":
                case "deactivate-strategy":
                case "press-strategy":
                    // Activate debits whichever of the three pools the strategy's setup
                    // costs name, so all three must be live, plus the strategy system.
                    return Funding.Instance != null && Reputation.Instance != null
                        && ResearchAndDevelopment.Instance != null
                        && Strategies.StrategySystem.Instance != null;
                default:
                    return ResearchAndDevelopment.Instance != null && Funding.Instance != null;
            }
        }

        // The research-node dispatch readiness bit (RnDPresent), M-B3 OQ1. R&D and node
        // research are live in CAREER or SCIENCE_SANDBOX even though Funding.Instance is null
        // in Science, so research-node admits on CareerPresent || RnDPresent while the other
        // three sub-actions stay CAREER-only (IsCareerReady). This is a per-sub-action widen
        // for research-node ALONE; the shared CAREER Mode gate is unchanged. Read only by the
        // KscAction research-node defer; harmless for any other head.
        private static bool IsResearchReady()
        {
            Game game = HighLogic.CurrentGame;
            if (game == null) return false;
            if (game.Mode != Game.Modes.CAREER && game.Mode != Game.Modes.SCIENCE_SANDBOX) return false;
            return ResearchAndDevelopment.Instance != null;
        }

        private static string ReadLiveSettingForLog(string name)
        {
            ParsekSettings s = ParsekSettings.Current;
            if (s == null) return "?";
            switch (name)
            {
                case "autoRecordOnLaunch": return Bool(s.autoRecordOnLaunch);
                case "autoRecordOnEva": return Bool(s.autoRecordOnEva);
                case "autoRecordOnFirstModificationAfterSwitch": return Bool(s.autoRecordOnFirstModificationAfterSwitch);
                case "autoMerge": return Bool(s.autoMerge);
                case "verboseLogging": return Bool(s.verboseLogging);
                case "samplingDensity": return Int(s.samplingDensity);
                case "ghostAudioVolume": return s.ghostAudioVolume.ToString("R", CultureInfo.InvariantCulture);
                case "forceFaithfulLoopPlayback": return Bool(s.forceFaithfulLoopPlayback);
                case "ghostRenderTracing": return Bool(s.ghostRenderTracing);
                case "mapRenderTracing": return Bool(s.mapRenderTracing);
                case "ledgerTracing": return Bool(s.ledgerTracing);
                case "writeReadableSidecarMirrors": return Bool(s.writeReadableSidecarMirrors);
                default: return "?";
            }
        }

        private void SetExecResult(string verdict, List<KeyValuePair<string, string>> payload, string msg)
        {
            execVerdict = verdict;
            execPayload = payload;
            execMsg = msg;
        }

        private void ClearExecResult()
        {
            execVerdict = "ERROR";
            execPayload = null;
            execMsg = null;
        }

        private void MarkProcessed(string id)
        {
            processedIds.Add(id);
            queuedIds.Remove(id);
        }

        private long NextSeq() => ++responseSeq;

        private static string SessionId() => ParsekProcess.ProcessSessionId.ToString("N");

        private static double? CurrentUt()
        {
            if (HighLogic.CurrentGame == null) return null;
            try { return Planetarium.GetUniversalTime(); }
            catch (Exception) { return null; }
        }

        private bool WriteJournal(string line, string id, string phase)
        {
            bool ok = AppendJournal(line, id);
            if (ok)
            {
                ParsekLog.Verbose(Tag, $"journal id={id} phase={phase}");
                // Defense-in-depth: mirror the durable write into the in-memory phase map so a
                // same-process re-dispatch of this id never reads JournalPhase.None for an
                // already-claimed command (the durable at-most-once record and the live map
                // stay in lock-step without waiting for a restart replay).
                TestCommandJournal.MirrorPhaseIntoMap(journalPhases, id, phase);
            }
            return ok;
        }

        // ----- Small impl helpers -----

        private static string KspRootPath() => KSPUtil.ApplicationRootPath;

        private static int CurrentProcessId()
        {
            try { return Process.GetCurrentProcess().Id; }
            catch (Exception) { return 0; }
        }

        // Wall-clock seconds (Unix epoch, InvariantCulture on the wire) for lock/journal
        // t. NOT a game clock: the lock outlives any single scene and must not depend on
        // Planetarium being present.
        private static double WallClockSeconds() => (DateTime.UtcNow - UnixEpoch).TotalSeconds;

        private static int ReadFully(Stream s, byte[] buffer, int count)
        {
            int total = 0;
            while (total < count)
            {
                int n = s.Read(buffer, total, count - total);
                if (n <= 0) break;
                total += n;
            }
            return total;
        }

        // Real pid-liveness probe over System.Diagnostics.Process (the seam the pure
        // DecideLockOwnership consumes; tests inject a fake instead).
        private sealed class ProcessLivenessProbe : IPidLivenessProbe
        {
            public PidLiveness Probe(int pid)
            {
                if (pid <= 0) return PidLiveness.Dead;
                try
                {
                    using (Process proc = Process.GetProcessById(pid))
                    {
                        return proc.HasExited ? PidLiveness.Dead : PidLiveness.Alive;
                    }
                }
                catch (ArgumentException)
                {
                    return PidLiveness.Dead; // no live process carries that id
                }
                catch (InvalidOperationException)
                {
                    return PidLiveness.Dead; // the process has already exited
                }
                catch (Exception)
                {
                    return PidLiveness.Unknown; // could not probe (e.g. access denied)
                }
            }
        }

        void OnDestroy()
        {
            if (instance == this)
            {
                instance = null;
                if (armed)
                {
                    GameEvents.onGameSceneLoadRequested.Remove(OnSceneChangeRequested);
                    GameEvents.onLevelWasLoaded.Remove(OnLevelWasLoaded);
                    GameEvents.onFlightReady.Remove(OnSeamFlightReady);
                }
            }
        }

        private void OnSeamFlightReady()
        {
            loadSeamFlightReadyObserved = true;
        }

        // A scene load has been requested: we are leaving the current scene. Gate the
        // pump off until the new scene loads and settles.
        private void OnSceneChangeRequested(GameScenes scene)
        {
            sceneTransitioning = true;
            loadSceneChangeSeen = true;
            settleCounter = 0;
            // GUI state gallery: a scope cannot span a scene load - the window instances
            // it injected into are about to be destroyed, so its restore closure would
            // write into a dead object. Cleared UNCONDITIONALLY here and again on
            // onLevelWasLoaded, the ReleaseRaisedDialogInputLock discipline.
            ClearGuiMockSessionOnExit("scene-change");
            ReleaseHiddenAdministrationScreen("scene-change");
            // A scene load destroys the runner window and its runner, so the batch the
            // relaxation was armed for cannot report itself finished from here on: without
            // this clear the flag would survive the transition and relax the gate around
            // whatever ran next.
            ClearDetachedBatchRelaxation("scene-change");
            // A detached warp cannot span a scene load (LoadGame, a scene exit): lowered and
            // ended here, and again on onLevelWasLoaded for a load that never requested.
            EndDetachedWarp(TestCommandWarpToUT.DetachedEndSceneChange, lower: true, null);
        }

        // The new scene is active: start the settle countdown. Transitioning clears when
        // the counter drains (in Update), a couple of frames into the new scene.
        private void OnLevelWasLoaded(GameScenes scene)
        {
            settleCounter = SettleFrames;
            loadSceneChangeSeen = true;
            // The second of the two scene clears. Both, not one: a scene load that never
            // fires the request event (a direct level load) would otherwise leave a scope
            // pointing at destroyed window instances.
            ClearGuiMockSessionOnExit("level-loaded");
            EndDetachedWarp(TestCommandWarpToUT.DetachedEndSceneChange, lower: true, null);
        }

        /// <summary>Human-readable rendering of the env value for the inert log line:
        /// <c>unset</c> for null, <c>empty</c> for the empty string, else the raw value.</summary>
        internal static string FormatEnvForLog(string envValue)
            => envValue == null ? "unset" : (envValue.Length == 0 ? "empty" : envValue);
    }
}
