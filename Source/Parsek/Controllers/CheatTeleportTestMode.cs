using System;
using System.Globalization;
using System.Runtime.CompilerServices;
using Parsek.Patches;
using UnityEngine;

namespace Parsek
{
    /// <summary>The stock teleport a player asked for.</summary>
    internal enum CheatTeleportKind
    {
        SetOrbit = 0,
        Rendezvous,
        SetPosition,
    }

    /// <summary>
    /// The arguments of one stock teleport call, captured as stock validated them, replayed
    /// once after the entry reload. A Rendezvous target is kept by <c>Vessel.id</c> and found
    /// again after the reload.
    /// </summary>
    internal sealed class CapturedTeleport
    {
        internal CheatTeleportKind Kind;
        internal string Source;
        internal int BodyIndex;
        // Set Orbit
        internal double Ecc, Sma, Inc, Lan, Mna, ArgPe, ObT;
        // Rendezvous
        internal Guid TargetVesselId;
        internal string TargetName;
        internal Vector3d RelPosition, RelVelocity;
        // Set Position
        internal double Latitude, Longitude, Altitude, EaseInMultiplier;
        internal Vector3 Rotation;
        internal bool Asl, EaseToSurface;

        internal static CapturedTeleport ForSetOrbit(string source, int bodyIndex, double ecc, double sma,
            double inc, double lan, double mna, double argPe, double obT)
        {
            return new CapturedTeleport
            {
                Kind = CheatTeleportKind.SetOrbit, Source = source, BodyIndex = bodyIndex,
                Ecc = ecc, Sma = sma, Inc = inc, Lan = lan, Mna = mna, ArgPe = argPe, ObT = obT,
            };
        }

        internal static CapturedTeleport ForRendezvous(string source, Guid targetVesselId, string targetName,
            Vector3d relPosition, Vector3d relVelocity)
        {
            return new CapturedTeleport
            {
                Kind = CheatTeleportKind.Rendezvous, Source = source, BodyIndex = -1,
                TargetVesselId = targetVesselId, TargetName = targetName,
                RelPosition = relPosition, RelVelocity = relVelocity,
            };
        }

        internal static CapturedTeleport ForSetPosition(string source, int bodyIndex, double latitude,
            double longitude, double altitude, Vector3 rotation, bool asl, bool easeToSurface,
            double easeInMultiplier)
        {
            return new CapturedTeleport
            {
                Kind = CheatTeleportKind.SetPosition, Source = source, BodyIndex = bodyIndex,
                Latitude = latitude, Longitude = longitude, Altitude = altitude, Rotation = rotation,
                Asl = asl, EaseToSurface = easeToSurface, EaseInMultiplier = easeInMultiplier,
            };
        }

        /// <summary>One log fragment naming the call and its values (invariant culture).</summary>
        internal string Describe()
        {
            var ic = CultureInfo.InvariantCulture;
            string head = "kind=" + Kind + " source='" + (Source ?? "?") + "'";
            switch (Kind)
            {
                case CheatTeleportKind.SetOrbit:
                    return head + " body=" + BodyIndex.ToString(ic)
                        + " ecc=" + Ecc.ToString("R", ic) + " sma=" + Sma.ToString("R", ic)
                        + " inc=" + Inc.ToString("R", ic) + " lan=" + Lan.ToString("R", ic)
                        + " mna=" + Mna.ToString("R", ic) + " argPe=" + ArgPe.ToString("R", ic)
                        + " obT=" + ObT.ToString("R", ic);
                case CheatTeleportKind.Rendezvous:
                    return head + " target='" + (TargetName ?? "?") + "' targetId=" + TargetVesselId.ToString("N")
                        + " relPos=" + RelPosition.magnitude.ToString("F1", ic) + "m";
                default:
                    return head + " body=" + BodyIndex.ToString(ic)
                        + " lat=" + Latitude.ToString("R", ic) + " lon=" + Longitude.ToString("R", ic)
                        + " alt=" + Altitude.ToString("R", ic) + " asl=" + Asl + " ease=" + EaseToSurface;
            }
        }
    }

    /// <summary>Why a player teleport is refused (design-teleport-test-mode.md rule 7).</summary>
    internal enum TeleportEntryRefusal
    {
        None = 0,
        NotInFlight,
        ReFly,
        Rewatch,
        FarWatch,
        TimeJumpPlacing,
        MergeQuestion,
        MergeJournal,
        TreeRestore,
        TestBatch,
        NotClearToSave,
        /// <summary>A multiplayer game has no teleports (owner, 2026-12-29).</summary>
        OffInARace,
    }

    /// <summary>The live facts the entry refusal reads.</summary>
    internal struct TeleportEntryFacts
    {
        internal bool InFlightWithVessel;
        internal bool ReFlyActive;
        internal bool RewatchActive;
        internal bool FarWatchOrDrone;
        internal bool TimeJumpPlacementPending;
        internal bool MergeDialogPending;
        internal bool PendingTree;
        internal bool MergeJournalUnfinished;
        internal bool RestoringActiveTree;
        internal bool TestBatchRunning;
        internal bool ClearToSave;
        internal bool OffInARace;
    }

    /// <summary>What the replay does on one frame after the entry reload.</summary>
    internal enum TeleportReplayStep
    {
        Wait = 0,
        Run,
        GiveUp,
    }

    /// <summary>
    /// What an OnLoad does with an armed entry intent (<see cref="CheatTeleportTestMode.EvaluateEntryIntent"/>).
    /// Every value but <see cref="Consume"/> drops the intent with a logged reason.
    /// </summary>
    internal enum TeleportEntryIntentVerdict
    {
        /// <summary>This load is the entry reload: consume the intent and go off the timeline.</summary>
        Consume = 0,
        /// <summary>Armed in another process (cannot happen for a static, checked anyway).</summary>
        StaleCrossRun,
        /// <summary>The load is in another save folder.</summary>
        OtherSaveFolder,
        /// <summary>The load does not land in FLIGHT.</summary>
        NotFlight,
        /// <summary>The loaded game is not the one the entry read from the return save.</summary>
        NotTheReturnSaveLoad,
    }

    /// <summary>
    /// The teleport test mode (design-teleport-test-mode.md, owner request 2026-12-08): a player
    /// teleport from the stock cheat menu in a Parsek game opens a confirm dialog; Teleport
    /// writes the return save, reloads it into flight with Parsek off (<see cref="OffTimelineMode"/>,
    /// the scenario module's load) and replays the captured teleport once. Hooks:
    /// <see cref="CheatTeleportPlayerScope"/>.
    /// </summary>
    internal static class CheatTeleportTestMode
    {
        internal const string Tag = "CheatTeleport";
        internal const string ConfirmDialogName = "ParsekCheatTeleportConfirm";
        internal const string ConfirmDialogTitle = "Teleport and leave the Parsek timeline?";
        internal const string ConfirmButton = "Teleport";
        internal const string CancelButton = "Cancel";
        /// <summary>Seconds the replay waits for the reloaded vessel to unpack before it runs anyway.</summary>
        internal const double ReplayUnpackWaitSeconds = 10.0;
        /// <summary>Seconds the replay waits for a flight with an active vessel before giving up.</summary>
        internal const double ReplayGiveUpSeconds = 60.0;

        /// <summary>Outcome tokens (<see cref="LastOutcome"/>): the replay ran off the timeline.</summary>
        internal const string OutcomeReplayed = "replayed";
        internal const string OutcomeRefusedPrefix = "refused:";
        internal const string OutcomeEntryFailedPrefix = "entry-failed:";
        internal const string OutcomeIntentDroppedPrefix = "intent-dropped:";
        internal const string OutcomeReplayFailedPrefix = "replay-failed:";
        internal const string OutcomeReplayGaveUp = "replay-gave-up";

        private sealed class EntryIntent
        {
            public string SaveFolder;
            public string ReturnSave;
            public CapturedTeleport Teleport;
            public double SinceUT;
            public Guid ProcessSessionId;
            public float ArmedRealtime;
            public int ArmedFrame;
            // The Game the entry's LoadGame read from the return save. Stock's
            // FlightDriver.StartAndFocusVessel(Game) runs Game.Load on that very object, which
            // sets HighLogic.CurrentGame before the scenario modules load, so the entry reload's
            // OnLoad sees it as the current game and no other load does.
            public object LoadedGame;
        }

        private static CapturedTeleport pendingConfirm;
        private static EntryIntent entryIntent;
        private static CapturedTeleport pendingReplay;
        private static double pendingReplayWaitedSeconds;
        // FlightDriver.PostInitState when the entry reload's OnLoad handed over the replay: the
        // previous flight's revert snapshot. The replay waits until stock replaces it.
        private static object postInitStateAtEntry;
        private static bool postInitCaptureLogged;
        private static int dialogsShown;
        // The last outcome of a confirmed or refused teleport, and a count that moves with each
        // one: the automation seam's CheatTeleport step polls them (process lifetime).
        private static int outcomeSeq;
        private static string lastOutcome;

        /// <summary>Test seam for the real-time clock (null in game).</summary>
        internal static Func<float> RealtimeForTesting;
        /// <summary>Test seam for <c>FlightDriver.PostInitState</c> (null in game).</summary>
        internal static Func<object> PostInitStateForTesting;

        /// <summary>Confirm dialogs opened this process (the in-game test reads it).</summary>
        internal static int DialogsShown => dialogsShown;
        internal static bool HasPendingReplay => pendingReplay != null;
        internal static bool HasEntryIntent => entryIntent != null;
        /// <summary>Moves by one with every recorded outcome.</summary>
        internal static int OutcomeSeq => outcomeSeq;
        /// <summary>The last outcome token, or null before the first.</summary>
        internal static string LastOutcome => lastOutcome;

        internal static void RecordOutcome(string outcome)
        {
            outcomeSeq++;
            lastOutcome = outcome;
            ParsekLog.Verbose(Tag, "Teleport outcome recorded: seq="
                + outcomeSeq.ToString(CultureInfo.InvariantCulture) + " outcome=" + (outcome ?? "null"));
        }

        // ------------------------------------------------------------ pure

        /// <summary>Pure: the first rule-7 refusal that applies, or None.</summary>
        internal static TeleportEntryRefusal DecideEntryRefusal(TeleportEntryFacts f)
        {
            if (f.OffInARace) return TeleportEntryRefusal.OffInARace;
            if (!f.InFlightWithVessel) return TeleportEntryRefusal.NotInFlight;
            if (f.ReFlyActive) return TeleportEntryRefusal.ReFly;
            if (f.RewatchActive) return TeleportEntryRefusal.Rewatch;
            if (f.FarWatchOrDrone) return TeleportEntryRefusal.FarWatch;
            if (f.TimeJumpPlacementPending) return TeleportEntryRefusal.TimeJumpPlacing;
            if (f.MergeDialogPending || f.PendingTree) return TeleportEntryRefusal.MergeQuestion;
            if (f.MergeJournalUnfinished) return TeleportEntryRefusal.MergeJournal;
            if (f.RestoringActiveTree) return TeleportEntryRefusal.TreeRestore;
            if (f.TestBatchRunning) return TeleportEntryRefusal.TestBatch;
            if (!f.ClearToSave) return TeleportEntryRefusal.NotClearToSave;
            return TeleportEntryRefusal.None;
        }

        /// <summary>Pure: the one-line message of a refusal (null for None).</summary>
        internal static string RefusalMessage(TeleportEntryRefusal refusal)
        {
            switch (refusal)
            {
                case TeleportEntryRefusal.None: return null;
                case TeleportEntryRefusal.NotInFlight: return "Teleport needs a vessel in flight.";
                case TeleportEntryRefusal.ReFly: return "Teleport is not available during a Re-Fly: finish or discard it first.";
                case TeleportEntryRefusal.Rewatch: return "Teleport is not available during a Mission Rewatch: leave the rewatch first.";
                case TeleportEntryRefusal.FarWatch: return "Teleport is not available while watching a ghost from afar: stop watching first.";
                case TeleportEntryRefusal.TimeJumpPlacing: return "Teleport is not available while a time jump places vessels: wait for it to finish.";
                case TeleportEntryRefusal.MergeQuestion: return "Teleport is not available while a Merge / Discard question is open: answer it first.";
                case TeleportEntryRefusal.MergeJournal: return "Teleport is not available while Parsek finishes a merge: try again in a moment.";
                case TeleportEntryRefusal.TreeRestore: return "Teleport is not available while Parsek restores this flight's recording: try again in a moment.";
                case TeleportEntryRefusal.TestBatch: return "Teleport is not available while an in-game test batch runs.";
                case TeleportEntryRefusal.NotClearToSave: return "Teleport is not available right now: the game cannot be saved here (moving over the ground, on a ladder or about to crash).";
                case TeleportEntryRefusal.OffInARace: return "Teleporting is off in multiplayer games. Try it in a single-player sandbox game.";
                default: return "Teleport is not available right now.";
            }
        }

        /// <summary>
        /// Pure: the confirm dialog's body (design rule 1). With <paramref name="quickloadAllowed"/>
        /// false (the Hard preset) stock refuses to load any save of a running game
        /// (<c>QuickSaveLoad.LoadGame</c>), so it says to allow that first (owner, 2026-12-29).
        /// </summary>
        internal static string BuildConfirmMessage(bool quickloadAllowed)
        {
            return "Nothing after this moment is recorded by Parsek: no flight data, no milestones,"
                + " no funds, science or reputation, no contracts and no kerbal changes."
                + "\n\nParsek first saves the game as '" + OffTimelineMode.ReturnSaveName + "'."
                + " Loading that save, or any save from before now, takes you back to your timeline."
                + (quickloadAllowed ? "" : "\n\nThis game does not allow quickloading: turn it on in the"
                    + " difficulty options first, or the game will not load that save.");
        }

        /// <summary>The game's quickload permission (true when it cannot be read).</summary>
        [MethodImpl(MethodImplOptions.NoInlining)]
        private static bool ReadQuickloadAllowed()
            => HighLogic.CurrentGame?.Parameters?.Flight?.CanQuickLoad ?? true;

        /// <summary>
        /// Pure: what the replay does this frame. It runs only once stock's flight start captured
        /// its revert snapshot (<c>FlightDriver.PostInit</c> sets <c>PostInitState</c> right
        /// before <c>onFlightReady</c>), so Revert to Launch of a pad vessel returns to the pad,
        /// never to the teleported spot; then it waits for the vessel to unpack (at most
        /// <see cref="ReplayUnpackWaitSeconds"/> in all).
        /// </summary>
        internal static TeleportReplayStep DecideReplayStep(
            bool sceneIsFlight, bool flightReady, bool hasActiveVessel, bool postInitCaptured,
            bool vesselPacked, double waitedSeconds)
        {
            if (sceneIsFlight && flightReady && hasActiveVessel && postInitCaptured
                && (!vesselPacked || waitedSeconds >= ReplayUnpackWaitSeconds))
                return TeleportReplayStep.Run;
            if (waitedSeconds >= ReplayGiveUpSeconds)
                return TeleportReplayStep.GiveUp;
            return TeleportReplayStep.Wait;
        }

        /// <summary>Pure: the one notice after the replay (done or failed).</summary>
        internal static string FormatReplayOutcome(bool ran, string failure)
        {
            string back = " Load '" + OffTimelineMode.ReturnSaveName + "' to return to your timeline.";
            if (ran)
                return "Teleported. Parsek is off: nothing from now on is recorded." + back;
            return "The teleport did not run (" + (failure ?? "unknown") + "). Parsek is off anyway;"
                + " use the cheat menu again." + back;
        }

        // ------------------------------------------------------------ entry intent

        /// <summary>
        /// Pure: whether this load is the entry reload the intent was armed for: the same
        /// process, the same save folder, a FLIGHT load of the game the entry read from the
        /// return save. No time limit: the loaded-game identity names the one load, however long
        /// a large or modded save takes to reach it, and every other load drops the intent.
        /// </summary>
        internal static TeleportEntryIntentVerdict EvaluateEntryIntent(
            Guid armedProcess, string armedFolder,
            Guid currentProcess, string currentFolder, GameScenes scene, bool loadIsTheReturnSave)
        {
            if (armedProcess != currentProcess)
                return TeleportEntryIntentVerdict.StaleCrossRun;
            if (string.IsNullOrEmpty(currentFolder)
                || !string.Equals(armedFolder, currentFolder, StringComparison.Ordinal))
                return TeleportEntryIntentVerdict.OtherSaveFolder;
            if (scene != GameScenes.FLIGHT)
                return TeleportEntryIntentVerdict.NotFlight;
            if (!loadIsTheReturnSave)
                return TeleportEntryIntentVerdict.NotTheReturnSaveLoad;
            return TeleportEntryIntentVerdict.Consume;
        }

        /// <summary>
        /// Arms the entry intent the next OnLoad consumes (before the reload starts), stamped
        /// with the process, the save folder, the return save, the game the entry read from it
        /// and the real time and frame of the arm.
        /// </summary>
        internal static void ArmEntryIntent(string saveFolder, string returnSave, object loadedGame,
            CapturedTeleport teleport, double sinceUT)
        {
            entryIntent = new EntryIntent
            {
                SaveFolder = saveFolder,
                ReturnSave = string.IsNullOrEmpty(returnSave) ? OffTimelineMode.ReturnSaveName : returnSave,
                LoadedGame = loadedGame,
                Teleport = teleport,
                SinceUT = sinceUT,
                ProcessSessionId = ParsekProcess.ProcessSessionId,
                ArmedRealtime = RealNow(),
                ArmedFrame = FrameNow(),
            };
            var ic = CultureInfo.InvariantCulture;
            ParsekLog.Info(Tag, "Teleport entry intent armed: save='" + (saveFolder ?? "") + "' returnSave='"
                + entryIntent.ReturnSave + "' game=" + (loadedGame != null) + " sinceUT="
                + OffTimelineMode.FormatUt(sinceUT) + " realtime=" + entryIntent.ArmedRealtime.ToString("F2", ic)
                + " frame=" + entryIntent.ArmedFrame.ToString(ic) + " "
                + (teleport != null ? teleport.Describe() : "teleport=null"));
        }

        /// <summary>
        /// Consumed by every OnLoad: true only when the armed intent passes
        /// <see cref="EvaluateEntryIntent"/> for this load; any other verdict drops it with a
        /// line naming why. <paramref name="failureNotice"/> is the entry-failure message for the player
        /// when an armed intent was dropped (the teleport never runs now), else null. The caller
        /// posts it: this runs inside a scenario OnLoad, under the loading screen.
        /// </summary>
        internal static bool TryConsumeEntryIntent(string saveFolder, GameScenes scene,
            out CapturedTeleport teleport, out double sinceUT, out string failureNotice)
        {
            failureNotice = null;
            teleport = null;
            sinceUT = double.NaN;
            EntryIntent intent = entryIntent;
            entryIntent = null;
            if (intent == null)
                return false;
            object currentGame = ReadCurrentGameCore();
            bool returnSaveLoad = intent.LoadedGame != null && ReferenceEquals(currentGame, intent.LoadedGame);
            float now = RealNow();
            TeleportEntryIntentVerdict verdict = EvaluateEntryIntent(
                intent.ProcessSessionId, intent.SaveFolder,
                ParsekProcess.ProcessSessionId, saveFolder, scene, returnSaveLoad);
            var ic = CultureInfo.InvariantCulture;
            string detail = "save='" + (saveFolder ?? "") + "' scene=" + scene
                + " intentSave='" + (intent.SaveFolder ?? "") + "' returnSave='" + (intent.ReturnSave ?? "")
                + "' returnSaveLoad=" + returnSaveLoad
                + " elapsed=" + ((double)now - intent.ArmedRealtime).ToString("F2", ic) + "s"
                + " frames=" + (FrameNow() - intent.ArmedFrame).ToString(ic);
            if (verdict != TeleportEntryIntentVerdict.Consume)
            {
                ParsekLog.Warn(Tag, "Teleport entry intent dropped: reason=" + verdict
                    + " (this load is not the entry reload) " + detail);
                RecordOutcome(OutcomeIntentDroppedPrefix + verdict);
                failureNotice = ReturnSaveNotLoadedMessage;
                return false;
            }
            teleport = intent.Teleport;
            sinceUT = intent.SinceUT;
            ParsekLog.Info(Tag, "Teleport entry intent consumed by the entry reload: " + detail);
            return true;
        }

        private static float RealNow()
        {
            return RealtimeForTesting != null ? RealtimeForTesting() : ReadRealtimeCore();
        }

        [MethodImpl(MethodImplOptions.NoInlining)]
        private static float ReadRealtimeCore()
        {
            return Time.realtimeSinceStartup;
        }

        // Logged only: a headless host has no frame counter. The Unity read sits in its own
        // NoInlining core: the Windows .NET test host throws on JIT of any method that names it.
        private static int FrameNow()
        {
            if (RealtimeForTesting != null)
                return 0;
            return ReadFrameCountCore();
        }

        [MethodImpl(MethodImplOptions.NoInlining)]
        private static int ReadFrameCountCore()
        {
            return Time.frameCount;
        }

        [MethodImpl(MethodImplOptions.NoInlining)]
        private static object ReadCurrentGameCore()
        {
            return HighLogic.CurrentGame;
        }

        private static object ReadPostInitState()
        {
            return PostInitStateForTesting != null ? PostInitStateForTesting() : ReadPostInitStateCore();
        }

        [MethodImpl(MethodImplOptions.NoInlining)]
        private static object ReadPostInitStateCore()
        {
            return FlightDriver.PostInitState;
        }

        /// <summary>The entry load hands the captured teleport to the flight's replay.</summary>
        internal static void SetPendingReplay(CapturedTeleport teleport)
        {
            pendingReplay = teleport;
            pendingReplayWaitedSeconds = 0.0;
            // The entry reload's OnLoad runs inside FlightDriver.Start, before its PostInit
            // coroutine captures this flight's revert snapshot: the one held now is the last
            // flight's.
            postInitStateAtEntry = ReadPostInitState();
            postInitCaptureLogged = false;
            ParsekLog.Info(Tag, "Teleport replay pending after the entry reload (waits for stock's revert"
                + " snapshot, then the unpack): previousPostInit=" + (postInitStateAtEntry != null) + " "
                + (teleport != null ? teleport.Describe() : "teleport=null"));
        }

        /// <summary>Pure: stock captured this flight's revert snapshot since the entry load.</summary>
        internal static bool IsPostInitCaptured(object postInitNow, object postInitAtEntry)
        {
            return postInitNow != null && !ReferenceEquals(postInitNow, postInitAtEntry);
        }

        /// <summary>Clears every pending piece (main menu, tests).</summary>
        internal static void ClearPending(string reason)
        {
            bool any = pendingConfirm != null || entryIntent != null || pendingReplay != null;
            pendingConfirm = null;
            entryIntent = null;
            pendingReplay = null;
            pendingReplayWaitedSeconds = 0.0;
            postInitStateAtEntry = null;
            postInitCaptureLogged = false;
            if (any)
                ParsekLog.Info(Tag, "Teleport test mode pending state cleared: reason=" + (reason ?? "?"));
        }

        internal static void ResetForTesting()
        {
            pendingConfirm = null;
            entryIntent = null;
            pendingReplay = null;
            pendingReplayWaitedSeconds = 0.0;
            postInitStateAtEntry = null;
            postInitCaptureLogged = false;
            dialogsShown = 0;
            outcomeSeq = 0;
            lastOutcome = null;
            RealtimeForTesting = null;
            PostInitStateForTesting = null;
        }

        // ------------------------------------------------------------ live

        /// <summary>
        /// Called by the intercept prefixes for a player teleport in a Parsek game: refuse with a
        /// reason, or open the confirm dialog. Never throws (the call is already skipped).
        /// </summary>
        internal static void OnPlayerTeleportIntercepted(CapturedTeleport teleport, TeleportEntryFacts facts)
        {
            try
            {
                ParsekLog.Info(Tag, "Player teleport intercepted: " + teleport.Describe());
                TeleportEntryRefusal refusal = DecideEntryRefusal(facts);
                if (refusal != TeleportEntryRefusal.None)
                {
                    Refuse(refusal, "intercept");
                    return;
                }
                ShowConfirmDialog(teleport);
            }
            catch (Exception ex)
            {
                ParsekLog.Warn(Tag, "Player teleport handling failed: " + ex.GetType().Name + ": " + ex.Message
                    + " (the teleport did not run)");
            }
        }

        private static void Refuse(TeleportEntryRefusal refusal, string stage)
        {
            ParsekLog.Info(Tag, "Teleport refused at " + stage + ": reason=" + refusal);
            RecordOutcome(OutcomeRefusedPrefix + refusal);
            PostRefusalMessage(RefusalMessage(refusal));
        }

        // The one producer of the entry refusals and the entry failures.
        private static void PostRefusalMessage(string message)
        {
            ParsekLog.ScreenMessage(message, 5f);
        }

        /// <summary>The entry-failure message when the return save never became the flight the teleport replays in.</summary>
        internal static readonly string ReturnSaveNotLoadedMessage =
            "Teleport cancelled: Parsek could not load the return save '" + OffTimelineMode.ReturnSaveName + "'.";


        [MethodImpl(MethodImplOptions.NoInlining)]
        private static void ShowConfirmDialog(CapturedTeleport teleport)
        {
            dialogsShown++;
            bool quickloadAllowed = ReadQuickloadAllowed();
            ParsekLog.Info(Tag, "Confirm dialog shown: " + teleport.Describe()
                + " quickloadAllowed=" + (quickloadAllowed ? "true" : "false"));
            var captured = teleport;
            PopupDialog.SpawnPopupDialog(
                new Vector2(0.5f, 0.5f), new Vector2(0.5f, 0.5f),
                new MultiOptionDialog(
                    ConfirmDialogName,
                    BuildConfirmMessage(quickloadAllowed),
                    ConfirmDialogTitle,
                    HighLogic.UISkin,
                    new DialogGUIButton(ConfirmButton, () => ConfirmTeleport(captured)),
                    new DialogGUIButton(CancelButton, () =>
                        ParsekLog.Info(Tag, "Confirm dialog cancelled: nothing changed")))
                ,
                false, HighLogic.UISkin);
        }

        /// <summary>The Teleport button: queues the entry for the next scenario Update.</summary>
        internal static void ConfirmTeleport(CapturedTeleport teleport)
        {
            ParsekLog.Info(Tag, "Confirm dialog confirmed: the entry runs on the next frame");
            pendingConfirm = teleport;
        }

        /// <summary>True while a confirmed teleport waits for the next frame's entry.</summary>
        internal static bool HasPendingConfirm => pendingConfirm != null;

        /// <summary>
        /// Called every frame by the scenario module's Update, Parsek inert or not.
        /// <paramref name="factsIfConfirmPending"/> is read only when
        /// <see cref="HasPendingConfirm"/> was true (the caller reads the live facts only then).
        /// </summary>
        internal static void Tick(TeleportEntryFacts factsIfConfirmPending)
        {
            if (pendingConfirm != null)
            {
                CapturedTeleport teleport = pendingConfirm;
                pendingConfirm = null;
                ExecuteEntry(teleport, factsIfConfirmPending);
            }
            if (pendingReplay != null)
                TickReplay();
        }

        [MethodImpl(MethodImplOptions.NoInlining)]
        private static void ExecuteEntry(CapturedTeleport teleport, TeleportEntryFacts facts)
        {
            TeleportEntryRefusal refusal = DecideEntryRefusal(facts);
            if (refusal != TeleportEntryRefusal.None)
            {
                Refuse(refusal, "confirm");
                return;
            }
            string folder = HighLogic.SaveFolder;
            if (string.IsNullOrEmpty(folder))
            {
                ParsekLog.Warn(Tag, "Teleport entry stopped: no save folder");
                RecordOutcome(OutcomeEntryFailedPrefix + "no-save-folder");
                PostRefusalMessage("Teleport cancelled: the game has no save folder.");
                return;
            }
            double ut = Planetarium.GetUniversalTime();

            string saved = null;
            try
            {
                Game game = HighLogic.CurrentGame.Updated();
                game.startScene = GameScenes.FLIGHT;
                saved = GamePersistence.SaveGame(game, OffTimelineMode.ReturnSaveName, folder, SaveMode.OVERWRITE);
                game.startScene = GameScenes.SPACECENTER;
            }
            catch (Exception ex)
            {
                ParsekLog.Warn(Tag, "Return save write threw " + ex.GetType().Name + ": " + ex.Message);
                saved = null;
            }
            if (string.IsNullOrEmpty(saved))
            {
                ParsekLog.Warn(Tag, "Teleport entry stopped: the return save '" + OffTimelineMode.ReturnSaveName
                    + "' was not written; the game stays on the timeline");
                RecordOutcome(OutcomeEntryFailedPrefix + "return-save-not-written");
                PostRefusalMessage("Teleport cancelled: Parsek could not write the return save '"
                    + OffTimelineMode.ReturnSaveName + "'.");
                return;
            }
            ParsekLog.Info(Tag, "Return save written: save='" + folder + "' file='" + OffTimelineMode.ReturnSaveName
                + ".sfs' ut=" + OffTimelineMode.FormatUt(ut));

            Game reload;
            try
            {
                reload = GamePersistence.LoadGame(OffTimelineMode.ReturnSaveName, folder, true, false);
            }
            catch (Exception ex)
            {
                ParsekLog.Warn(Tag, "Return save reload threw " + ex.GetType().Name + ": " + ex.Message);
                reload = null;
            }
            int activeIdx = reload != null && reload.flightState != null ? reload.flightState.activeVesselIdx : -1;
            int vesselCount = reload != null && reload.flightState != null && reload.flightState.protoVessels != null
                ? reload.flightState.protoVessels.Count : 0;
            if (reload == null || activeIdx < 0 || activeIdx >= vesselCount)
            {
                ParsekLog.Warn(Tag, "Teleport entry stopped: the return save did not load into a flight"
                    + " (game=" + (reload != null) + " activeIdx=" + activeIdx + " vessels=" + vesselCount
                    + "); the game stays on the timeline");
                RecordOutcome(OutcomeEntryFailedPrefix + "return-save-not-loaded");
                PostRefusalMessage(ReturnSaveNotLoadedMessage);
                return;
            }

            ArmEntryIntent(folder, OffTimelineMode.ReturnSaveName, reload, teleport, ut);
            ParsekLog.Info(Tag, "Entry reload started: StartAndFocusVessel activeIdx=" + activeIdx
                + " vessels=" + vesselCount);
            try
            {
                FlightDriver.StartAndFocusVessel(reload, activeIdx);
            }
            catch (Exception ex)
            {
                entryIntent = null;
                ParsekLog.Warn(Tag, "Entry reload threw " + ex.GetType().Name + ": " + ex.Message
                    + "; intent dropped");
                RecordOutcome(OutcomeEntryFailedPrefix + "reload-threw");
                PostRefusalMessage(ReturnSaveNotLoadedMessage);
            }
        }

        // Stock F5's own rule (decompiled QuickSaveLoad.QuickSaveClearToSave, KSP 1.12.5): moving
        // over the ground, on a ladder or about to crash refuse the save unless the player set
        // CAN_ALWAYS_QUICKSAVE; any other status saves.
        [MethodImpl(MethodImplOptions.NoInlining)]
        internal static bool IsClearToSave()
        {
            ClearToSaveStatus status = FlightGlobals.ClearToSave(false);
            if (status == ClearToSaveStatus.CLEAR || GameSettings.CAN_ALWAYS_QUICKSAVE)
                return true;
            bool blocked = status == ClearToSaveStatus.NOT_WHILE_ON_A_LADDER
                || status == ClearToSaveStatus.NOT_WHILE_MOVING_OVER_SURFACE
                || status == ClearToSaveStatus.NOT_WHILE_ABOUT_TO_CRASH;
            if (blocked)
                ParsekLog.Info(Tag, "Teleport entry: stock says the game cannot be saved now (" + status + ")");
            return !blocked;
        }

        [MethodImpl(MethodImplOptions.NoInlining)]
        private static void TickReplay()
        {
            bool sceneIsFlight = HighLogic.LoadedSceneIsFlight;
            bool ready = sceneIsFlight && FlightGlobals.ready;
            Vessel active = sceneIsFlight ? FlightGlobals.ActiveVessel : null;
            bool postInit = sceneIsFlight && IsPostInitCaptured(ReadPostInitState(), postInitStateAtEntry);
            if (postInit && !postInitCaptureLogged)
            {
                postInitCaptureLogged = true;
                ParsekLog.Info(Tag, "Teleport replay: stock captured the flight's revert snapshot"
                    + " (FlightDriver.PostInitState) after "
                    + pendingReplayWaitedSeconds.ToString("F1", CultureInfo.InvariantCulture) + " s; Revert to"
                    + " Launch returns to the reloaded spot");
            }
            bool packed = active != null && active.packed;
            TeleportReplayStep step = DecideReplayStep(sceneIsFlight, ready, active != null, postInit,
                packed, pendingReplayWaitedSeconds);
            if (step == TeleportReplayStep.Wait)
            {
                ParsekLog.VerboseRateLimited(Tag, "replay-wait", "Teleport replay waiting: flight=" + sceneIsFlight
                    + " ready=" + ready + " vessel=" + (active != null) + " postInit=" + postInit
                    + " packed=" + packed + " waited="
                    + pendingReplayWaitedSeconds.ToString("F1", CultureInfo.InvariantCulture) + "s", 2.0);
                pendingReplayWaitedSeconds += Time.unscaledDeltaTime;
                return;
            }
            CapturedTeleport teleport = pendingReplay;
            pendingReplay = null;
            if (step == TeleportReplayStep.GiveUp)
            {
                ParsekLog.Warn(Tag, "Teleport replay given up after "
                    + pendingReplayWaitedSeconds.ToString("F1", CultureInfo.InvariantCulture)
                    + " s: no started flight with an active vessel (scene=" + HighLogic.LoadedScene
                    + " ready=" + ready + " vessel=" + (active != null) + " postInit=" + postInit + ")");
                RecordOutcome(OutcomeReplayGaveUp);
                PostReplayOutcome(FormatReplayOutcome(false, "the flight did not start"));
                return;
            }
            string failure = RunReplay(teleport, active);
            if (failure == null)
            {
                ParsekLog.Info(Tag, "Teleport replayed off the timeline: " + teleport.Describe()
                    + " vessel='" + active.vesselName + "' body=" + (active.mainBody != null ? active.mainBody.name : "?")
                    + " postInit=captured packed=" + packed + " waited="
                    + pendingReplayWaitedSeconds.ToString("F1", CultureInfo.InvariantCulture) + "s");
                RecordOutcome(OutcomeReplayed);
                PostReplayOutcome(FormatReplayOutcome(true, null));
            }
            else
            {
                ParsekLog.Warn(Tag, "Teleport replay failed: " + failure + " " + teleport.Describe());
                RecordOutcome(OutcomeReplayFailedPrefix + failure);
                PostReplayOutcome(FormatReplayOutcome(false, failure));
            }
        }

        // The one producer of the replay outcome notice.
        private static void PostReplayOutcome(string message)
        {
            ParsekLog.ScreenMessage(message, 8f);
        }

        [MethodImpl(MethodImplOptions.NoInlining)]
        private static string RunReplay(CapturedTeleport teleport, Vessel active)
        {
            if (teleport == null)
                return "nothing was captured";
            FlightGlobals globals = FlightGlobals.fetch;
            if (globals == null)
                return "no flight";
            int bodies = FlightGlobals.Bodies != null ? FlightGlobals.Bodies.Count : 0;
            CheatTeleportPlayerScope.BeginReplay();
            try
            {
                switch (teleport.Kind)
                {
                    case CheatTeleportKind.SetOrbit:
                        if (teleport.BodyIndex < 0 || teleport.BodyIndex >= bodies)
                            return "body index " + teleport.BodyIndex + " is not a body";
                        globals.SetShipOrbit(teleport.BodyIndex, teleport.Ecc, teleport.Sma, teleport.Inc,
                            teleport.Lan, teleport.Mna, teleport.ArgPe, teleport.ObT);
                        FloatingOrigin.ResetTerrainShaderOffset();
                        return null;
                    case CheatTeleportKind.Rendezvous:
                        Vessel target = FindVesselById(teleport.TargetVesselId);
                        if (target == null)
                            return "the target '" + (teleport.TargetName ?? "?") + "' is not in this save";
                        if (target == active)
                            return "the target is the active vessel";
                        globals.SetShipOrbitRendezvous(target, teleport.RelPosition, teleport.RelVelocity);
                        return null;
                    default:
                        if (teleport.BodyIndex < 0 || teleport.BodyIndex >= bodies)
                            return "body index " + teleport.BodyIndex + " is not a body";
                        globals.SetVesselPosition(teleport.BodyIndex, teleport.Latitude, teleport.Longitude,
                            teleport.Altitude, teleport.Rotation, teleport.Asl, teleport.EaseToSurface,
                            teleport.EaseInMultiplier);
                        FloatingOrigin.ResetTerrainShaderOffset();
                        return null;
                }
            }
            catch (Exception ex)
            {
                return ex.GetType().Name + ": " + ex.Message;
            }
            finally
            {
                CheatTeleportPlayerScope.EndReplay();
            }
        }

        private static Vessel FindVesselById(Guid id)
        {
            if (id == Guid.Empty || FlightGlobals.Vessels == null)
                return null;
            for (int i = 0; i < FlightGlobals.Vessels.Count; i++)
            {
                Vessel v = FlightGlobals.Vessels[i];
                if (v != null && v.id == id)
                    return v;
            }
            return null;
        }
    }
}
