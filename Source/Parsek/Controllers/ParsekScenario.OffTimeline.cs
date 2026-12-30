using System;
using System.Globalization;
using System.IO;
using System.Runtime.CompilerServices;

namespace Parsek
{
    // The off-timeline load step of the teleport test mode and of a KRASH practice flight
    // (design-teleport-test-mode.md 5 and 14).
    public partial class ParsekScenario
    {
        // The timeline in memory when the teleport entry reload or a practice flight's first load
        // went off it (the return save was written from it a moment before), and whether the Cold return load compares its
        // own load against it. Process lifetime: the stores survive the off-timeline period
        // untouched, so the return load's counts must equal these.
        private static int offTimelineEntryRecordings = -1;
        private static int offTimelineEntryTrees = -1;
        private static int offTimelineEntryLedgerActions = -1;
        private static bool offTimelineReturnCheckPending;
        // KRASH takes the practice ship's price back while Parsek still runs, after it wrote its
        // save, so memory's ledger holds rows of the start that the save rightly lacks.
        private static bool offTimelineReturnCheckSkipsLedger;

        /// <summary>
        /// Pure: the line the Cold return load logs, comparing the timeline it loaded from the
        /// return save with the one in memory when the teleport left it. A count of -1 was not
        /// read; with no entry counts (a marked save loaded later) <c>equal=unknown</c>.
        /// <paramref name="compareLedger"/> false names the ledger counts without judging them.
        /// </summary>
        internal static string FormatOffTimelineReturnCheck(int recordingsBefore, int treesBefore,
            int ledgerBefore, int recordingsAfter, int treesAfter, int ledgerAfter, out bool? equal,
            bool compareLedger = true)
        {
            var ic = CultureInfo.InvariantCulture;
            if (recordingsBefore < 0 || treesBefore < 0 || ledgerBefore < 0)
                equal = null;
            else
                equal = recordingsBefore == recordingsAfter && treesBefore == treesAfter
                    && (!compareLedger || ledgerBefore == ledgerAfter);
            return "Off-timeline return timeline check: committedRecordings before="
                + recordingsBefore.ToString(ic) + " after=" + recordingsAfter.ToString(ic)
                + " committedTrees before=" + treesBefore.ToString(ic) + " after=" + treesAfter.ToString(ic)
                + " ledgerActions before=" + ledgerBefore.ToString(ic) + " after=" + ledgerAfter.ToString(ic)
                + (compareLedger ? "" : " (not compared: the practice's start booked rows the save lacks)")
                + " equal=" + (equal == null ? "unknown" : (equal.Value ? "true" : "false"));
        }

        private static void ResetOffTimelineReturnCheck()
        {
            offTimelineEntryRecordings = -1;
            offTimelineEntryTrees = -1;
            offTimelineEntryLedgerActions = -1;
            offTimelineReturnCheckPending = false;
            offTimelineReturnCheckSkipsLedger = false;
        }

        internal static void ResetOffTimelineReturnCheckForTesting() => ResetOffTimelineReturnCheck();

        // Run from OnLoad's finally: once, by the Cold load an off-timeline return armed.
        private static void LogOffTimelineReturnCheckIfPending(string loadStatus)
        {
            if (!offTimelineReturnCheckPending)
                return;
            offTimelineReturnCheckPending = false;
            string line = FormatOffTimelineReturnCheck(offTimelineEntryRecordings, offTimelineEntryTrees,
                offTimelineEntryLedgerActions, SafeCommittedRecordingCount(), SafeCommittedTreeCount(),
                SafeLedgerActionCount(), out bool? equal, !offTimelineReturnCheckSkipsLedger) + " loadStatus=" + (loadStatus ?? "?");
            ResetOffTimelineReturnCheck();
            if (equal == false)
                ParsekLog.Warn(OffTimelineMode.Tag, line);
            else
                ParsekLog.Info(OffTimelineMode.Tag, line);
        }

        /// <summary>
        /// Run by every OnLoad ahead of the game-mode gate (not under the backup hold). Consumes
        /// the teleport entry intent, reads KRASH's practice flag and applies <see cref="OffTimelineMode.DecideLoad"/>: true
        /// when this load is off the timeline, with <paramref name="stashNode"/> the node the
        /// inert pass-through keeps (the marked node); false for an ordinary load, after the
        /// return to the timeline has armed its Cold load.
        /// </summary>
        private bool ApplyOffTimelineStateOnLoad(ConfigNode node, out ConfigNode stashNode)
        {
            stashNode = null;
            string folder = HighLogic.SaveFolder;
            GameScenes scene = HighLogic.LoadedScene;
            bool entry = CheatTeleportTestMode.TryConsumeEntryIntent(
                folder, scene, out CapturedTeleport teleport, out double sinceUT, out string entryFailureNotice);
            // A dropped intent: the teleport never runs now, so the player hears it once the
            // scene settles (an OnLoad message can land under the loading screen).
            if (entryFailureNotice != null)
                ParsekHarmony.QueueNoticeForSettledScene(entryFailureNotice);
            // Only an active game (career, sandbox, science) has a timeline to leave; a mission
            // or scenario game is inert on its own and keeps its node verbatim.
            if (!ParsekGameModeGate.IsCurrentGameActiveMode)
            {
                if (entry)
                    ParsekLog.Warn(OffTimelineMode.Tag,
                        "Teleport entry reload landed in a game Parsek does not run in; nothing marked");
                return false;
            }
            bool marked = OffTimelineMode.IsMarked(node);
            bool practiceRunning = KrashPractice.IsRunningInLoadedGame();
            OffTimelineLoadDecision decision = OffTimelineMode.DecideLoad(
                marked, entry, OffTimelineMode.ActiveSaveFolder, folder, practiceRunning);
            RevertKind revert = RevertKind.None;
            if (decision == OffTimelineLoadDecision.StayOffQuiet || decision == OffTimelineLoadDecision.ReturnToTimeline)
            {
                // Taken here by the revert's own load: an off-timeline load never reaches the
                // revert branch that takes it on the timeline, and the return is a Cold load.
                revert = RevertDetector.Consume("ParsekScenario.OnLoad(off-timeline)");
                RevertDetector.ConsumeRevertTargetVesselPids();
            }
            switch (decision)
            {
                case OffTimelineLoadDecision.EnterFromTeleport:
                {
                    string returnSave = OffTimelineMode.ReturnSaveName;
                    stashNode = marked ? node : OffTimelineMode.BuildMarkedNode(node, returnSave, sinceUT);
                    if (RaceGate.HasRaceMark)
                        CheatSwitchMemory.Remember();
                    OffTimelineMode.Enter(folder, returnSave, sinceUT, "teleport entry reload");
                    NoteTimelineLeft("the teleport", "the return save holds the same");
                    CheatTeleportTestMode.SetPendingReplay(teleport);
                    RegisterOffTimelineHooks();
                    return true;
                }
                case OffTimelineLoadDecision.EnterPractice:
                {
                    double startUT = ReadLoadedFlightStateUTRaw();
                    stashNode = OffTimelineMode.BuildMarkedNode(
                        node, OffTimelineMode.PracticeReturnSaveName, startUT, OffTimelineCause.Practice);
                    // The player pressed KRASH's own button a moment ago, so only a game opened on a
                    // practice left running says anything. Its stores are not the timeline's yet.
                    bool opensGame = !initialLoadDone;
                    if (RaceGate.HasRaceMark)
                        CheatSwitchMemory.Remember();
                    OffTimelineMode.Enter(folder, OffTimelineMode.PracticeReturnSaveName, startUT,
                        opensGame ? "game opened in a KRASH practice flight" : "KRASH practice flight started",
                        OffTimelineCause.Practice);
                    ResetOffTimelineReturnCheck();
                    if (opensGame)
                        QueuePracticeNotice();
                    else
                        NoteTimelineLeft("the practice flight", "KRASH wrote its save before the start booked its last rows");
                    RegisterMainMenuHook();
                    return true;
                }
                case OffTimelineLoadDecision.StayOffAnnounce:
                {
                    OffTimelineMode.TryReadMarker(node, out string returnSave, out double markedSince);
                    OffTimelineCause cause = OffTimelineMode.ReadCause(node);
                    if (RaceGate.HasRaceMark)
                        CheatSwitchMemory.Remember();
                    OffTimelineMode.Enter(folder, returnSave, markedSince, "marked save loaded", cause);
                    stashNode = node;
                    if (cause == OffTimelineCause.Practice)
                    {
                        OffTimelineMode.ShouldAnnouncePracticeOver(practiceRunning);
                        QueuePracticeNotice();
                        RegisterMainMenuHook();
                        return true;
                    }
                    // Posted once the scene settles (an OnLoad message can land under the loading screen).
                    ParsekHarmony.QueueNoticeForSettledScene(CurrentOffSaveNotice());
                    RegisterOffTimelineHooks();
                    return true;
                }
                case OffTimelineLoadDecision.StayOffQuiet:
                    stashNode = node;
                    if (OffTimelineMode.ShouldAnnouncePracticeOver(practiceRunning))
                        QueuePracticeNotice();
                    RegisterOffTimelineHooks();
                    ParsekLog.Verbose(OffTimelineMode.Tag,
                        "Marked save loaded in the save already off the timeline: save='" + folder + "' scene=" + scene);
                    // A Revert to Launch looks like a fresh start, but the flight it starts is not
                    // recorded either: say so once on that revert (owner, 2026-12-29). A KRASH
                    // practice was started as one, so its revert says nothing.
                    if (revert == RevertKind.Launch && OffTimelineMode.ActiveCause != OffTimelineCause.Practice)
                    {
                        ParsekLog.Info(OffTimelineMode.Tag,
                            "Revert to Launch stays off the timeline: save='" + folder + "', notice queued");
                        ParsekHarmony.QueueNoticeForSettledScene(CurrentOffSaveNotice());
                    }
                    return true;
                case OffTimelineLoadDecision.ReturnToTimeline:
                    offTimelineReturnCheckSkipsLedger = OffTimelineMode.ActiveCause == OffTimelineCause.Practice;
                    OffTimelineMode.Clear("an unmarked save of '" + folder + "' was loaded: back on the timeline");
                    CheatTeleportTestMode.ClearPending("off-timeline-return");
                    ArmColdReturnForOffTimelineExit();
                    offTimelineReturnCheckPending = true;
                    // Before anything of this load dates a row or reads the clock.
                    if (scene == GameScenes.EDITOR)
                        KrashPractice.RestoreEditorClock(scene, ReadLoadedFlightStateUTRaw());
                    // OnAwake skipped its gravity restore while the save was still off.
                    GravityHackDetector.RestoreActiveHack("ParsekScenario.OnLoad(off-timeline-return)");
                    CheatSwitchMemory.PutBack("off-timeline-return");
                    return false;
                case OffTimelineLoadDecision.ClearOtherFolder:
                    OffTimelineMode.Clear("a load in save '" + (folder ?? "") + "'");
                    CheatSwitchMemory.PutBack("other-save-folder");
                    ResetOffTimelineReturnCheck();
                    CheatTeleportTestMode.ClearPending("other-save-folder");
                    return false;
                default:
                    return false;
            }
        }

        /// <summary>Keeps memory's counts for the return load's check, and logs them.</summary>
        private static void NoteTimelineLeft(string by, string returnSave)
        {
            offTimelineEntryRecordings = SafeCommittedRecordingCount();
            offTimelineEntryTrees = SafeCommittedTreeCount();
            offTimelineEntryLedgerActions = SafeLedgerActionCount();
            ParsekLog.Info(OffTimelineMode.Tag, "Timeline left by " + by + ": committedRecordings="
                + offTimelineEntryRecordings.ToString(CultureInfo.InvariantCulture)
                + " committedTrees=" + offTimelineEntryTrees.ToString(CultureInfo.InvariantCulture)
                + " ledgerActions=" + offTimelineEntryLedgerActions.ToString(CultureInfo.InvariantCulture)
                + " (" + returnSave + ")");
        }

        // Queued, and dropped if the save is back on its timeline before the scene settles: KRASH
        // ends a practice left by quitting the game in the first moments of the next start.
        // Out of line: the headless load tests swap the call it makes.
        [MethodImpl(MethodImplOptions.NoInlining)]
        private static void QueuePracticeNotice()
        {
            int serial = OffTimelineMode.TakeNoticeSerial();
            ParsekHarmony.QueueNoticeWhileWanted(
                OffTimelineMode.FormatPracticeNotice(OffTimelineMode.ActiveReturnSave,
                    ReturnSaveFileExists(OffTimelineMode.ActiveReturnSave)),
                _ => OffTimelineMode.IsNoticeCurrent(serial));
        }

        private static string CurrentOffSaveNotice()
            => OffTimelineMode.FormatOffSaveNotice(
                OffTimelineMode.ActiveReturnSave, ReturnSaveFileExists(OffTimelineMode.ActiveReturnSave));

        // What an off-timeline game still listens to: the main menu, and stock's revert events
        // (OnDestroy removes both; the on-timeline subscriptions never run in this game).
        private void RegisterOffTimelineHooks()
        {
            RegisterMainMenuHook();
            RevertDetector.Subscribe();
        }

        /// <summary>
        /// Whether the return save a marked node names is still a file in this save folder (the
        /// player may have deleted, renamed or never kept it). A path that cannot be resolved
        /// reads as present, so the notice keeps the name the marker carries.
        /// </summary>
        private static bool ReturnSaveFileExists(string returnSave)
        {
            string name = string.IsNullOrEmpty(returnSave) ? OffTimelineMode.ReturnSaveName : returnSave;
            try
            {
                string path = RecordingPaths.ResolveSaveScopedPath(name + ".sfs");
                if (string.IsNullOrEmpty(path))
                    return true;
                bool exists = File.Exists(path);
                if (!exists)
                    ParsekLog.Info(OffTimelineMode.Tag, "Marked save names a return save that is not in the save folder: '"
                        + name + ".sfs'; the notice points at any older save");
                return exists;
            }
            catch (Exception ex)
            {
                ParsekLog.Warn(OffTimelineMode.Tag, "Return save lookup threw " + ex.GetType().Name + ": " + ex.Message
                    + "; the notice keeps the name '" + name + "'");
                return true;
            }
        }

        /// <summary>
        /// The live facts the teleport entry refusal reads (design-teleport-test-mode.md 7): read
        /// by the intercept patches when a player teleport arrives and by <see cref="Update"/>
        /// when a confirmed teleport runs its entry.
        /// </summary>
        [MethodImpl(MethodImplOptions.NoInlining)]
        internal static TeleportEntryFacts ReadTeleportEntryFacts()
        {
            var f = new TeleportEntryFacts();
            Vessel active = FlightGlobals.ActiveVessel;
            f.InFlightWithVessel = HighLogic.LoadedSceneIsFlight && active != null;
            ParsekScenario scenario = Instance;
            f.ReFlyActive = scenario != null && scenario.ActiveReFlySessionMarker != null;
            f.MergeJournalUnfinished = scenario != null
                && RewindLauncher.IsMergeJournalUnfinished(scenario.ActiveMergeJournal);
            f.RewatchActive = RewatchSession.IsActive;
            ParsekFlight flight = ParsekFlight.Instance;
            f.FarWatchOrDrone = (flight != null && flight.IsFarWatchRunningForWatch)
                || (active != null && CameraDrone.Is(active));
            f.TimeJumpPlacementPending = TimeJumpManager.HasPendingPlacement;
            f.MergeDialogPending = MergeDialogPending;
            f.PendingTree = PendingTreeSlot.HasPendingTree;
            f.RestoringActiveTree = ParsekFlight.restoringActiveTree;
            var runner = InGameTests.TestRunnerShortcut.ActiveRunnerForGating;
            f.TestBatchRunning = runner != null && runner.IsRunning;
            f.OffInARace = RaceGate.HasRaceMark;
            f.ClearToSave = !f.InFlightWithVessel || CheatTeleportTestMode.IsClearToSave();
            return f;
        }
    }
}
