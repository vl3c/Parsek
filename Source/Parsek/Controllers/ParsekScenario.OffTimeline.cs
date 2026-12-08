using System;
using System.Runtime.CompilerServices;

namespace Parsek
{
    // The teleport test mode's off-timeline load step (design-teleport-test-mode.md 5).
    public partial class ParsekScenario
    {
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
                folder, scene, out CapturedTeleport teleport, out double sinceUT);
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
                    OffTimelineMode.Enter(folder, returnSave, sinceUT, "teleport entry reload");
                    CheatTeleportTestMode.SetPendingReplay(teleport);
                    RegisterMainMenuHook();
                    return true;
                }
                case OffTimelineLoadDecision.StayOffAnnounce:
                {
                    OffTimelineMode.TryReadMarker(node, out string returnSave, out double markedSince);
                    OffTimelineMode.Enter(folder, returnSave, markedSince, "marked save loaded");
                    stashNode = node;
                    // Posted once the scene settles (an OnLoad message can land under the loading screen).
                    ParsekHarmony.QueueNoticeForSettledScene(OffTimelineMode.FormatOffSaveNotice(
                        OffTimelineMode.ActiveReturnSave));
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
                    // OnAwake skipped its gravity restore while the save was still off.
                    GravityHackDetector.RestoreActiveHack("ParsekScenario.OnLoad(off-timeline-return)");
                    return false;
                case OffTimelineLoadDecision.ClearOtherFolder:
                    OffTimelineMode.Clear("a load in save '" + (folder ?? "") + "'");
                    CheatTeleportTestMode.ClearPending("other-save-folder");
                    return false;
                default:
                    return false;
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
            f.ClearToSave = !f.InFlightWithVessel || CheatTeleportTestMode.IsClearToSave();
            return f;
        }
    }
}
