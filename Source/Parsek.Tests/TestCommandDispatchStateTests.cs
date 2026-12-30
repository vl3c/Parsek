using System.Collections.Generic;
using Parsek.TestCommands;
using Xunit;

namespace Parsek.Tests
{
    /// <summary>
    /// Pure coverage for the dispatcher's static surface (P3.1): the per-verb
    /// precondition table and the ITestCommandExecutor contract. Guards that every
    /// implemented v1 verb has a precondition entry with the right scene requirement
    /// (a missing/wrong entry would let a recorder verb execute outside FLIGHT) and
    /// that the executor interface exposes exactly one method per v1 verb.
    /// </summary>
    public class TestCommandDispatchStateTests
    {
        /// <summary>Minimal fake executor used to prove the interface shape and that a
        /// dispatched verb routes to exactly one method. Records the last call.</summary>
        private sealed class FakeExecutor : ITestCommandExecutor
        {
            public readonly List<string> Calls = new List<string>();
            public void SetSetting(ParsedCommand cmd) => Calls.Add("SetSetting");
            public void StartRecording(ParsedCommand cmd) => Calls.Add("StartRecording");
            public void StopRecording(ParsedCommand cmd) => Calls.Add("StopRecording");
            public void CommitTree(ParsedCommand cmd) => Calls.Add("CommitTree");
            public void DiscardTree(ParsedCommand cmd) => Calls.Add("DiscardTree");
            public void RecordingState(ParsedCommand cmd) => Calls.Add("RecordingState");
            public void RunTests(ParsedCommand cmd) => Calls.Add("RunTests");
            public void LoadGame(ParsedCommand cmd) => Calls.Add("LoadGame");
            public void MissionMark(ParsedCommand cmd) => Calls.Add("MissionMark");
            public void FlushAndQuit(ParsedCommand cmd) => Calls.Add("FlushAndQuit");
            public void InvokeRewind(ParsedCommand cmd) => Calls.Add("InvokeRewind");
            public void AnswerMergeDialog(ParsedCommand cmd) => Calls.Add("AnswerMergeDialog");
            public void TimeJump(ParsedCommand cmd) => Calls.Add("TimeJump");
            public void KscAction(ParsedCommand cmd) => Calls.Add("KscAction");
            public void SaveGame(ParsedCommand cmd) => Calls.Add("SaveGame");
            public void EvaExit(ParsedCommand cmd) => Calls.Add("EvaExit");
            public void EvaBoard(ParsedCommand cmd) => Calls.Add("EvaBoard");
            public void PlantFlag(ParsedCommand cmd) => Calls.Add("PlantFlag");
            public void EvaChuteDeploy(ParsedCommand cmd) => Calls.Add("EvaChuteDeploy");
            public void ExitToSpaceCenter(ParsedCommand cmd) => Calls.Add("ExitToSpaceCenter");
            public void ExitToMainMenu(ParsedCommand cmd) => Calls.Add("ExitToMainMenu");
            public void SimulateStockSwitchClick(ParsedCommand cmd) => Calls.Add("SimulateStockSwitchClick");
            public void MissionConfig(ParsedCommand cmd) => Calls.Add("MissionConfig");
            public void StartLoopPlayback(ParsedCommand cmd) => Calls.Add("StartLoopPlayback");
            public void EnterWatchMode(ParsedCommand cmd) => Calls.Add("EnterWatchMode");
            public void ExportRenderManifest(ParsedCommand cmd) => Calls.Add("ExportRenderManifest");
            public void EnterMapView(ParsedCommand cmd) => Calls.Add("EnterMapView");
            public void ExitMapView(ParsedCommand cmd) => Calls.Add("ExitMapView");
            public void InvokeRewindToLaunch(ParsedCommand cmd) => Calls.Add("InvokeRewindToLaunch");
            public void SealSlot(ParsedCommand cmd) => Calls.Add("SealSlot");
            public void RouteCommand(ParsedCommand cmd) => Calls.Add("RouteCommand");
            public void ListHandles(ParsedCommand cmd) => Calls.Add("ListHandles");
            public void WarpToUT(ParsedCommand cmd) => Calls.Add("WarpToUT");
            public void CaptureScreenshot(ParsedCommand cmd) => Calls.Add("CaptureScreenshot");
            public void UiAction(ParsedCommand cmd) => Calls.Add("UiAction");
            public void DumpGuiTree(ParsedCommand cmd) => Calls.Add("DumpGuiTree");
            public void StockScreen(ParsedCommand cmd) => Calls.Add("StockScreen");
            public void GoToEditor(ParsedCommand cmd) => Calls.Add("GoToEditor");
            public void LaunchFromEditor(ParsedCommand cmd) => Calls.Add("LaunchFromEditor");
            public void EvaGroundScience(ParsedCommand cmd) => Calls.Add("EvaGroundScience");
            public void SafeWriteCrash(ParsedCommand cmd) => Calls.Add("SafeWriteCrash");
            public void SpinVessel(ParsedCommand cmd) => Calls.Add("SpinVessel");
            public void StashSlot(ParsedCommand cmd) => Calls.Add("StashSlot");
            public void RealSpawn(ParsedCommand cmd) => Calls.Add("RealSpawn");
            public void Recover(ParsedCommand cmd) => Calls.Add("Recover");
            public void TrackingStationRecover(ParsedCommand cmd) => Calls.Add("TrackingStationRecover");
            public void KscMarkerRecover(ParsedCommand cmd) => Calls.Add("KscMarkerRecover");
            public void ReFlyRevert(ParsedCommand cmd) => Calls.Add("ReFlyRevert");
            public void RenameVessel(ParsedCommand cmd) => Calls.Add("RenameVessel");
            public void PartAction(ParsedCommand cmd) => Calls.Add("PartAction");
            public void RevertToLaunch(ParsedCommand cmd) => Calls.Add("RevertToLaunch");
            public void DriveVessel(ParsedCommand cmd) => Calls.Add("DriveVessel");
            public void ReadVesselResources(ParsedCommand cmd) => Calls.Add("ReadVesselResources");
            public void CrewTransfer(ParsedCommand cmd) => Calls.Add("CrewTransfer");
            public void CycleVessel(ParsedCommand cmd) => Calls.Add("CycleVessel");
            public void EvaSeatBoard(ParsedCommand cmd) => Calls.Add("EvaSeatBoard");
            public void EvaSeatLeave(ParsedCommand cmd) => Calls.Add("EvaSeatLeave");
            public void NewGame(ParsedCommand cmd) => Calls.Add("NewGame");
            public void AlarmJump(ParsedCommand cmd) => Calls.Add("AlarmJump");
            public void LaunchSiteProbe(ParsedCommand cmd) => Calls.Add("LaunchSiteProbe");
            public void PickUpFlag(ParsedCommand cmd) => Calls.Add("PickUpFlag");
            public void EvaMove(ParsedCommand cmd) => Calls.Add("EvaMove");
            public void FarWatch(ParsedCommand cmd) => Calls.Add("FarWatch");
            public void Rewatch(ParsedCommand cmd) => Calls.Add("Rewatch");
            public void GoToTrackingStation(ParsedCommand cmd) => Calls.Add("GoToTrackingStation");
            public void LeaveTrackingStation(ParsedCommand cmd) => Calls.Add("LeaveTrackingStation");
            public void MemoryProbe(ParsedCommand cmd) => Calls.Add("MemoryProbe");
            public void FrameProbe(ParsedCommand cmd) => Calls.Add("FrameProbe");
            public void PlaceBeside(ParsedCommand cmd) => Calls.Add("PlaceBeside");
            public void CleanVessel(ParsedCommand cmd) => Calls.Add("CleanVessel");
            public void CheatTeleport(ParsedCommand cmd) => Calls.Add("CheatTeleport");
            public void KrashPractice(ParsedCommand cmd) => Calls.Add("KrashPractice");
            public void Alarms(ParsedCommand cmd) => Calls.Add("Alarms");
            public void MenusKey(ParsedCommand cmd) => Calls.Add("MenusKey");
            public void SetVesselOrbit(ParsedCommand cmd) => Calls.Add("SetVesselOrbit");
            public void RaceCommand(ParsedCommand cmd) => Calls.Add("RaceCommand");
            public void RaceSetup(ParsedCommand cmd) => Calls.Add("RaceSetup");
            public void TrackingStationTerminate(ParsedCommand cmd) => Calls.Add("TrackingStationTerminate");
            public void DifficultySettings(ParsedCommand cmd) => Calls.Add("DifficultySettings");
            public void TrackingStationWarpToSpawn(ParsedCommand cmd) => Calls.Add("TrackingStationWarpToSpawn");
            public void DumpMapGeometry(ParsedCommand cmd) => Calls.Add("DumpMapGeometry");
            public void MapCamera(ParsedCommand cmd) => Calls.Add("MapCamera");
            public void PartParitySweep(ParsedCommand cmd) => Calls.Add("PartParitySweep");
        }

        [Fact]
        public void PreconditionTable_CoversAllImplementedVerbs()
        {
            foreach (string verb in TestCommandVerbs.ImplementedVerbNames)
            {
                Assert.True(TestCommandDispatcher.PreconditionTable.ContainsKey(verb),
                    $"no precondition entry for implemented verb {verb}");
            }
            Assert.Equal(TestCommandVerbs.ImplementedVerbNames.Count,
                TestCommandDispatcher.PreconditionTable.Count);
        }

        // Expected requirement passed as a name string because the internal enum
        // cannot appear in a public xUnit theory signature.
        [Theory]
        [InlineData("StartRecording", "RequiresFlight")]
        [InlineData("StopRecording", "RequiresFlight")]
        [InlineData("CommitTree", "RequiresFlight")]
        [InlineData("DiscardTree", "RequiresFlight")]
        [InlineData("SetSetting", "RequiresGameLoaded")]
        [InlineData("RecordingState", "AnyScene")]
        [InlineData("RunTests", "AnyScene")]
        [InlineData("LoadGame", "AnyScene")]
        [InlineData("MissionMark", "AnyScene")]
        [InlineData("FlushAndQuit", "AnyScene")]
        [InlineData("InvokeRewind", "RequiresFlight")]
        [InlineData("AnswerMergeDialog", "AnyScene")]
        [InlineData("TimeJump", "RequiresFlight")]
        [InlineData("KscAction", "AnyScene")]
        [InlineData("SaveGame", "AnyScene")]
        [InlineData("EvaExit", "RequiresFlight")]
        [InlineData("EvaBoard", "RequiresFlight")]
        [InlineData("PlantFlag", "RequiresFlight")]
        [InlineData("EvaChuteDeploy", "RequiresFlight")]
        [InlineData("EvaGroundScience", "RequiresFlight")]
        [InlineData("ExitToSpaceCenter", "RequiresFlight")]
        // The pause menus of FLIGHT and the Space Center both have Quit to Main Menu.
        [InlineData("ExitToMainMenu", "RequiresRewindScene")]
        // SimulateStockSwitchClick: AnyScene plus the per-site scene sub-gate (map FLIGHT,
        // ts TRACKSTATION, ksc SPACECENTER), pinned in TestCommandDispatchTests.
        [InlineData("SimulateStockSwitchClick", "AnyScene")]
        // The arrival-validation lane's promotion arms mission loop state on a
        // committed tree from FLIGHT (this row was missing when MissionConfig landed).
        [InlineData("MissionConfig", "RequiresFlight")]
        // Player-workflow lane: both reproduce a FLIGHT-scene player action (the
        // in-flight "Warp to..." fast-forward and the flight camera's watch entry).
        [InlineData("StartLoopPlayback", "RequiresFlight")]
        [InlineData("EnterWatchMode", "RequiresFlight")]
        // M-A7: the recorder accumulates across every scene as a DontDestroyOnLoad addon,
        // so the export is honest from any settled scene (the RecordingState / RunTests
        // shape). Its only refusal - the recorder was never armed - is executor-side.
        [InlineData("ExportRenderManifest", "AnyScene")]
        // The map-view pair. RequiresFlight and NOT AnyScene: the map view is a FLIGHT
        // overlay (the SimulateStockSwitchClick row above says the same about the click
        // that lives on it), and TRACKSTATION's planetarium is a different scene with its
        // own always-on map that MapView.EnterMapView does not drive. This is the row that
        // catches a future "just widen it so the lane can call it from KSC".
        [InlineData("EnterMapView", "RequiresFlight")]
        [InlineData("ExitMapView", "RequiresFlight")]
        // Rewind-to-Launch: RequiresRewindScene - the Recordings-table "R" button it
        // reproduces is drawn in FLIGHT and at the Space Center (UIMode.KSC) alike.
        [InlineData("InvokeRewindToLaunch", "RequiresRewindScene")]
        // Logistics lane: RequiresGameLoaded and deliberately NOT RequiresFlight. Both
        // verbs read and mutate SAVE-scoped stores only (committed trees, rewind points,
        // the route store) and touch no vessel, camera or scene, and the create lane
        // naturally runs after an ExitToSpaceCenter - where a RequiresFlight row would
        // defer to its budget and TIMEOUT. This is the row that catches a future
        // "make it FLIGHT-only like the rest".
        [InlineData("SealSlot", "RequiresGameLoaded")]
        [InlineData("RouteCommand", "RequiresGameLoaded")]
        // ListHandles: RequiresGameLoaded, deliberately NOT AnyScene like its read-only
        // siblings RecordingState / ExportRenderManifest. Two of its three families walk
        // save-scoped state, so at the main menu an AnyScene row would answer an
        // honest-looking empty list and a spec would read that as "there are none". Not
        // RequiresFlight either: the active family answers with an empty tree outside a
        // live FLIGHT rather than deferring.
        [InlineData("ListHandles", "RequiresGameLoaded")]
        // WarpToUT: the three scenes with a stock TimeWarp controller (FLIGHT, the Space
        // Center, the Tracking Station), so a maxRate=1 warp is the seam's 1x wait in
        // any of them (TC-1). Not RequiresGameLoaded: the editor and the main menu have
        // no warp to drive.
        [InlineData("WarpToUT", "RequiresWarpScene")]
        // GUI census. CaptureScreenshot is AnyScene, the ExportRenderManifest row: a
        // screenshot is meaningful in every settled scene, and the safe-point gate already
        // refuses to run during LOADING / a transition / the settle window, which is exactly
        // when a capture would photograph a black frame. UiAction is RequiresGameLoaded, the
        // ListHandles row: the Parsek UI is hosted in SPACECENTER as well as FLIGHT, so a
        // RequiresFlight row would make every KSC census step defer to its budget and
        // TIMEOUT - while a scene that hosts no Parsek UI at all is the verb's own REJECTED
        // (ui-host-unavailable) rather than a defer.
        [InlineData("CaptureScreenshot", "AnyScene")]
        [InlineData("UiAction", "RequiresGameLoaded")]
        // DumpGuiTree is AnyScene, CaptureScreenshot's row: the recorder intercepts the
        // PROCESS's IMGUI funnels rather than Parsek's, so a dump is meaningful wherever
        // anything draws, and the safe-point gate already excludes the scenes where
        // nothing does. NOT RequiresGameLoaded like its census partner UiAction, which
        // drives PARSEK's own windows and needs a save behind them.
        [InlineData("DumpGuiTree", "AnyScene")]
        // StockScreen drives stock screens at the Space Center and in the VAB, so it waits
        // for a loaded game only; the per-(screen, act) scene is its own typed REJECTED.
        [InlineData("StockScreen", "RequiresGameLoaded")]
        // The editor scene route: each verb is valid in one scene, refused typed in any
        // other, so the dispatch row only waits for a loaded game.
        [InlineData("GoToEditor", "RequiresGameLoaded")]
        [InlineData("LaunchFromEditor", "RequiresGameLoaded")]
        [InlineData("SafeWriteCrash", "RequiresGameLoaded")]
        [InlineData("SpinVessel", "RequiresFlight")]
        // StashSlot: SealSlot's row - save-scoped stores only, table open at the KSC too.
        [InlineData("StashSlot", "RequiresGameLoaded")]
        // The D18 player-action pair: the Real Spawn Control table and the stock Recover
        // button both live in the flight scene.
        [InlineData("RealSpawn", "RequiresFlight")]
        [InlineData("Recover", "RequiresFlight")]
        // TrackingStationRecover: issued at the Space Center only, refused typed elsewhere
        // (the GoToEditor shape), so the dispatch row only waits for a loaded game.
        [InlineData("TrackingStationRecover", "RequiresGameLoaded")]
        // KscMarkerRecover: the same Space-Center-only shape.
        [InlineData("KscMarkerRecover", "RequiresGameLoaded")]
        // ReFlyRevert: FLIGHT only, but the wrong scene is its own typed REJECTED
        // (reflyrevert-wrong-scene) rather than a 300 s not-in-flight defer.
        [InlineData("ReFlyRevert", "RequiresGameLoaded")]
        // RenameVessel: a live vessel's stock rename dialog, FLIGHT or the Tracking Station
        // (the bounded defer elsewhere).
        [InlineData("RenameVessel", "RequiresVesselScene")]
        // PartAction: a loaded vessel's part menu; RevertToLaunch: the flight Esc menu.
        [InlineData("PartAction", "RequiresFlight")]
        [InlineData("RevertToLaunch", "RequiresFlight")]
        // DriveVessel: the active vessel's wheel motors, a flight-scene object.
        [InlineData("DriveVessel", "RequiresFlight")]
        // ReadVesselResources: a read of the live vessel list (FLIGHT, KSC, TS).
        [InlineData("ReadVesselResources", "RequiresVesselListScene")]
        // CrewTransfer: a live active vessel's parts, a flight-scene object.
        [InlineData("CrewTransfer", "RequiresFlight")]
        // CycleVessel: stock's vessel cycle runs only in the flight scene.
        [InlineData("CycleVessel", "RequiresFlight")]
        // The external command seat pair: a live kerbal and a live seat part.
        [InlineData("EvaSeatBoard", "RequiresFlight")]
        [InlineData("EvaSeatLeave", "RequiresFlight")]
        // NewGame: Space Center only, the wrong scene its own typed REJECTED.
        [InlineData("NewGame", "RequiresGameLoaded")]
        // AlarmJump: the stock alarm dialog's Jump exists in FLIGHT, at the Space Center and
        // in the Tracking Station (the non-FLIGHT branch saves and requests a FLIGHT load).
        [InlineData("AlarmJump", "RequiresVesselListScene")]
        [InlineData("Alarms", "RequiresVesselListScene")]
        // LaunchSiteProbe: the editor-route row (EDITOR or SPACECENTER, checked by the executor).
        [InlineData("LaunchSiteProbe", "RequiresGameLoaded")]
        // PickUpFlag: a live kerbal and a live flag vessel (the EVA family row).
        [InlineData("PickUpFlag", "RequiresFlight")]
        [InlineData("EvaMove", "RequiresFlight")]
        // FarWatch: FLIGHT only (the drone lives in the flight scene).
        [InlineData("FarWatch", "RequiresFlight")]
        // Rewatch: start at the Space Center, stop in the visit's flight (the executor's typed REJECTED).
        [InlineData("Rewatch", "RequiresGameLoaded")]
        // The Tracking Station route: each verb valid in one scene, the executor's typed REJECTED.
        [InlineData("GoToTrackingStation", "RequiresGameLoaded")]
        [InlineData("LeaveTrackingStation", "RequiresGameLoaded")]
        // MemoryProbe: any scene with a loaded game.
        [InlineData("MemoryProbe", "RequiresGameLoaded")]
        // FrameProbe: any scene with a loaded game (it times whatever scene it lands in).
        [InlineData("FrameProbe", "RequiresGameLoaded")]
        // PlaceBeside moves the active vessel.
        [InlineData("PlaceBeside", "RequiresFlight")]
        // CleanVessel cleans a FLIGHT vessel through stock's auto-clean.
        [InlineData("CleanVessel", "RequiresFlight")]
        // CheatTeleport teleports the active vessel in FLIGHT.
        [InlineData("CheatTeleport", "RequiresFlight")]
        // KrashPractice: the editor or the flight by op, the executor's typed REJECTED.
        [InlineData("KrashPractice", "RequiresGameLoaded")]
        // MenusKey: any loaded game; press / status refuse outside FLIGHT and the Space
        // Center in the executor (menuskey-wrong-scene).
        [InlineData("MenusKey", "RequiresGameLoaded")]
        // SetVesselOrbit moves a non-active vessel's orbit in FLIGHT.
        [InlineData("SetVesselOrbit", "RequiresFlight")]
        // RaceCommand action=status: any loaded game.
        [InlineData("RaceCommand", "RequiresGameLoaded")]
        // RaceSetup: NewGame's row.
        [InlineData("RaceSetup", "RequiresGameLoaded")]
        // TrackingStationTerminate: the Tracking Station only, the executor's typed REJECTED.
        [InlineData("TrackingStationTerminate", "RequiresGameLoaded")]
        // DifficultySettings: FLIGHT or the Space Center, the executor's typed REJECTED.
        [InlineData("DifficultySettings", "RequiresGameLoaded")]
        // TrackingStationWarpToSpawn: the Tracking Station only, the executor's typed REJECTED.
        [InlineData("TrackingStationWarpToSpawn", "RequiresGameLoaded")]
        // The map-geometry pair: a map scene (FLIGHT or the Tracking Station); FLIGHT with
        // the map closed is the executor's typed REJECTED (map-view-closed).
        [InlineData("DumpMapGeometry", "RequiresMapScene")]
        [InlineData("MapCamera", "RequiresMapScene")]
        // PartParitySweep: FLIGHT; the orbiting host is the executor's typed REJECTED.
        [InlineData("PartParitySweep", "RequiresFlight")]
        public void RequirementFor_MatchesTable(string verb, string expected)
        {
            Assert.Equal(expected, TestCommandDispatcher.RequirementFor(verb).ToString());
        }

        [Fact]
        public void Executor_HasOneMethodPerImplementedVerb()
        {
            var fake = new FakeExecutor();
            var cmd = new ParsedCommand();
            fake.SetSetting(cmd);
            fake.StartRecording(cmd);
            fake.StopRecording(cmd);
            fake.CommitTree(cmd);
            fake.DiscardTree(cmd);
            fake.RecordingState(cmd);
            fake.RunTests(cmd);
            fake.LoadGame(cmd);
            fake.MissionMark(cmd);
            fake.FlushAndQuit(cmd);
            fake.InvokeRewind(cmd);
            fake.AnswerMergeDialog(cmd);
            fake.TimeJump(cmd);
            fake.KscAction(cmd);
            fake.SaveGame(cmd);
            fake.EvaExit(cmd);
            fake.EvaBoard(cmd);
            fake.PlantFlag(cmd);
            fake.EvaChuteDeploy(cmd);
            fake.ExitToSpaceCenter(cmd);
            fake.ExitToMainMenu(cmd);
            fake.SimulateStockSwitchClick(cmd);
            fake.MissionConfig(cmd);
            fake.StartLoopPlayback(cmd);
            fake.EnterWatchMode(cmd);
            fake.ExportRenderManifest(cmd);
            fake.EnterMapView(cmd);
            fake.ExitMapView(cmd);
            fake.InvokeRewindToLaunch(cmd);
            fake.SealSlot(cmd);
            fake.RouteCommand(cmd);
            fake.ListHandles(cmd);
            fake.WarpToUT(cmd);
            fake.CaptureScreenshot(cmd);
            fake.UiAction(cmd);
            fake.DumpGuiTree(cmd);
            fake.StockScreen(cmd);
            fake.GoToEditor(cmd);
            fake.LaunchFromEditor(cmd);
            fake.EvaGroundScience(cmd);
            fake.SafeWriteCrash(cmd);
            fake.SpinVessel(cmd);
            fake.StashSlot(cmd);
            fake.RealSpawn(cmd);
            fake.Recover(cmd);
            fake.TrackingStationRecover(cmd);
            fake.KscMarkerRecover(cmd);
            fake.ReFlyRevert(cmd);
            fake.RenameVessel(cmd);
            fake.PartAction(cmd);
            fake.RevertToLaunch(cmd);
            fake.DriveVessel(cmd);
            fake.ReadVesselResources(cmd);
            fake.CrewTransfer(cmd);
            fake.CycleVessel(cmd);
            fake.EvaSeatBoard(cmd);
            fake.EvaSeatLeave(cmd);
            fake.NewGame(cmd);
            fake.AlarmJump(cmd);
            fake.LaunchSiteProbe(cmd);
            fake.PickUpFlag(cmd);
            fake.DumpMapGeometry(cmd);
            fake.MapCamera(cmd);
            fake.PartParitySweep(cmd);
            fake.EvaMove(cmd);
            fake.FarWatch(cmd);
            fake.Rewatch(cmd);
            fake.GoToTrackingStation(cmd);
            fake.LeaveTrackingStation(cmd);
            fake.MemoryProbe(cmd);
            fake.FrameProbe(cmd);
            fake.PlaceBeside(cmd);
            fake.CleanVessel(cmd);
            fake.CheatTeleport(cmd);
            fake.KrashPractice(cmd);
            fake.Alarms(cmd);
            fake.MenusKey(cmd);
            fake.SetVesselOrbit(cmd);
            fake.RaceCommand(cmd);
            fake.RaceSetup(cmd);
            fake.TrackingStationTerminate(cmd);
            fake.DifficultySettings(cmd);
            fake.TrackingStationWarpToSpawn(cmd);

            // One interface method per implemented v1 verb, no more, no less.
            var interfaceMethods = typeof(ITestCommandExecutor).GetMethods();
            Assert.Equal(TestCommandVerbs.ImplementedVerbNames.Count, interfaceMethods.Length);
            foreach (string verb in TestCommandVerbs.ImplementedVerbNames)
                Assert.Contains(fake.Calls, c => c == verb);
        }
    }
}
