using System;
using System.Globalization;
using System.IO;
using System.Runtime.CompilerServices;

namespace Parsek
{
    // The teleport test mode's off-timeline load step (design-teleport-test-mode.md 5).
    public partial class ParsekScenario
    {
        // The timeline in memory when the teleport entry reload went off it (the return save
        // was written from it a moment before), and whether the Cold return load compares its
        // own load against it. Process lifetime: the stores survive the off-timeline period
        // untouched, so the return load's counts must equal these.
        private static int offTimelineEntryRecordings = -1;
        private static int offTimelineEntryTrees = -1;
        private static int offTimelineEntryLedgerActions = -1;
        private static bool offTimelineReturnCheckPending;

        /// <summary>
        /// Pure: the line the Cold return load logs, comparing the timeline it loaded from the
        /// return save with the one in memory when the teleport left it. A count of -1 was not
        /// read; with no entry counts (a marked save loaded later) <c>equal=unknown</c>.
        /// </summary>
        internal static string FormatOffTimelineReturnCheck(int recordingsBefore, int treesBefore,
            int ledgerBefore, int recordingsAfter, int treesAfter, int ledgerAfter, out bool? equal)
        {
            var ic = CultureInfo.InvariantCulture;
            if (recordingsBefore < 0 || treesBefore < 0 || ledgerBefore < 0)
                equal = null;
            else
                equal = recordingsBefore == recordingsAfter && treesBefore == treesAfter && ledgerBefore == ledgerAfter;
            return "Off-timeline return timeline check: committedRecordings before="
                + recordingsBefore.ToString(ic) + " after=" + recordingsAfter.ToString(ic)
                + " committedTrees before=" + treesBefore.ToString(ic) + " after=" + treesAfter.ToString(ic)
                + " ledgerActions before=" + ledgerBefore.ToString(ic) + " after=" + ledgerAfter.ToString(ic)
                + " equal=" + (equal == null ? "unknown" : (equal.Value ? "true" : "false"));
        }

        private static void ResetOffTimelineReturnCheck()
        {
            offTimelineEntryRecordings = -1;
            offTimelineEntryTrees = -1;
            offTimelineEntryLedgerActions = -1;
            offTimelineReturnCheckPending = false;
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
                SafeLedgerActionCount(), out bool? equal) + " loadStatus=" + (loadStatus ?? "?");
            ResetOffTimelineReturnCheck();
            if (equal == false)
                ParsekLog.Warn(OffTimelineMode.Tag, line);
            else
                ParsekLog.Info(OffTimelineMode.Tag, line);
        }

        /// <summary>
        /// Run by every OnLoad ahead of the game-mode gate (not under the backup hold). Consumes
        /// the teleport entry intent and applies <see cref="OffTimelineMode.DecideLoad"/>: true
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
            OffTimelineLoadDecision decision = OffTimelineMode.DecideLoad(
                marked, entry, OffTimelineMode.ActiveSaveFolder, folder);
            switch (decision)
            {
                case OffTimelineLoadDecision.EnterFromTeleport:
                {
                    string returnSave = OffTimelineMode.ReturnSaveName;
                    stashNode = marked ? node : OffTimelineMode.BuildMarkedNode(node, returnSave, sinceUT);
                    if (RaceGate.HasRaceMark)
                        CheatSwitchMemory.Remember();
                    OffTimelineMode.Enter(folder, returnSave, sinceUT, "teleport entry reload");
                    offTimelineEntryRecordings = SafeCommittedRecordingCount();
                    offTimelineEntryTrees = SafeCommittedTreeCount();
                    offTimelineEntryLedgerActions = SafeLedgerActionCount();
                    ParsekLog.Info(OffTimelineMode.Tag, "Timeline left by the teleport: committedRecordings="
                        + offTimelineEntryRecordings.ToString(CultureInfo.InvariantCulture)
                        + " committedTrees=" + offTimelineEntryTrees.ToString(CultureInfo.InvariantCulture)
                        + " ledgerActions=" + offTimelineEntryLedgerActions.ToString(CultureInfo.InvariantCulture)
                        + " (the return save holds the same)");
                    CheatTeleportTestMode.SetPendingReplay(teleport);
                    RegisterMainMenuHook();
                    return true;
                }
                case OffTimelineLoadDecision.StayOffAnnounce:
                {
                    OffTimelineMode.TryReadMarker(node, out string returnSave, out double markedSince);
                    if (RaceGate.HasRaceMark)
                        CheatSwitchMemory.Remember();
                    OffTimelineMode.Enter(folder, returnSave, markedSince, "marked save loaded");
                    stashNode = node;
                    // Posted once the scene settles (an OnLoad message can land under the loading screen).
                    ParsekHarmony.QueueNoticeForSettledScene(OffTimelineMode.FormatOffSaveNotice(
                        OffTimelineMode.ActiveReturnSave, ReturnSaveFileExists(OffTimelineMode.ActiveReturnSave)));
                    RegisterMainMenuHook();
                    return true;
                }
                case OffTimelineLoadDecision.StayOffQuiet:
                    stashNode = node;
                    RegisterMainMenuHook();
                    ParsekLog.Verbose(OffTimelineMode.Tag,
                        "Marked save loaded in the save already off the timeline: save='" + folder + "' scene=" + scene);
                    return true;
                case OffTimelineLoadDecision.ReturnToTimeline:
                    OffTimelineMode.Clear("an unmarked save of '" + folder + "' was loaded: back on the timeline");
                    CheatTeleportTestMode.ClearPending("off-timeline-return");
                    ArmColdReturnForOffTimelineExit();
                    offTimelineReturnCheckPending = true;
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
                        + name + ".sfs'; the notice points at any save from before the teleport");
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
            f.OffInThisRace = ParsekRaceCheatHold.TeleportIsOff;
            f.RaceWithoutParsek = ParsekRaceCheatHold.RaceWithoutParsek;
            f.ClearToSave = !f.InFlightWithVessel || CheatTeleportTestMode.IsClearToSave();
            return f;
        }
    }
}
