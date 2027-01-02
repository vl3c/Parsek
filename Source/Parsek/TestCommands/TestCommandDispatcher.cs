using System;
using System.Collections.Generic;

namespace Parsek.TestCommands
{
    /// <summary>
    /// Pure mirror of the KSP <c>GameScenes</c> the dispatcher cares about. The
    /// future addon maps <c>HighLogic.LoadedScene</c> to this so the dispatch core
    /// stays Unity-free (no Assembly-CSharp coupling). Only the scenes the
    /// precondition table distinguishes are enumerated; everything else is
    /// <see cref="Other"/>.
    /// </summary>
    internal enum TestCommandScene
    {
        Loading,
        MainMenu,
        SpaceCenter,
        Editor,
        Flight,
        TrackingStation,
        Other,
    }

    /// <summary>The pump's dispatch outcome for the head command.</summary>
    internal enum DispatchDecision
    {
        /// <summary>Run the verb handler now.</summary>
        Execute,

        /// <summary>Not ready: leave at head and retry next frame (until its budget expires).</summary>
        Defer,

        /// <summary>Terminal REJECTED (no side effect): write the verdict and advance.</summary>
        Reject,

        /// <summary>Crash recovery: journal at CLAIMED for this id; write INTERRUPTED and advance.</summary>
        Interrupted,
    }

    /// <summary>Pure result of <see cref="TestCommandDispatcher.DecideDispatch"/>.</summary>
    internal struct DispatchResult
    {
        public DispatchDecision Decision;

        /// <summary>Defer or reject reason (null for Execute / Interrupted).</summary>
        public string Reason;

        internal static DispatchResult Execute() =>
            new DispatchResult { Decision = DispatchDecision.Execute };

        internal static DispatchResult Defer(string reason) =>
            new DispatchResult { Decision = DispatchDecision.Defer, Reason = reason };

        internal static DispatchResult Reject(string reason) =>
            new DispatchResult { Decision = DispatchDecision.Reject, Reason = reason };

        internal static DispatchResult Interrupted() =>
            new DispatchResult { Decision = DispatchDecision.Interrupted };
    }

    /// <summary>
    /// Immutable snapshot of the Unity/KSP state the dispatcher reads, sampled once
    /// per poll by the addon and passed to the pure
    /// <see cref="TestCommandDispatcher.DecideDispatch"/>. Populating this is the
    /// addon's job (P4.4); the struct itself carries no Unity types.
    /// </summary>
    internal struct DispatchState
    {
        public TestCommandScene Scene;
        public bool GameLoaded;
        public bool SettingsPresent;
        public bool Recording;
        public bool HasTree;
        public bool Transitioning;
        public int SettleCounter;
        public bool BatchRunning;
        public bool LoadInFlight;

        // ----- M-C1 seam-verb bits (design-autotest-seam-verbs-c1.md, Data Model) -----

        /// <summary>A live "ParsekMerge" popup exists AND it is the re-fly merge dialog
        /// (kind-scoped: a live popup AND <c>ActiveReFlySessionMarker != null</c>). The
        /// bounded-wait signal for <c>AnswerMergeDialog</c>. NOT the raw MergeDialogPending
        /// flag, which three non-re-fly spawn sites also set.</summary>
        public bool ReFlyMergeDialogPresent;

        /// <summary>Mirrors <c>ParsekScenario.Instance.ActiveReFlySessionMarker != null</c>.
        /// <c>AnswerMergeDialog</c> uses it to decide whether it may DRIVE the re-fly
        /// conclusion scene-exit when no dialog is up yet.</summary>
        public bool ActiveReFlyMarker;

        /// <summary>Mirrors <c>ParsekScenario.Instance.ActiveMergeJournal != null</c>: a
        /// re-fly merge is mid-finalize. <c>InvokeRewind</c> must refuse rather than race
        /// the MergeJournalOrchestrator finisher.</summary>
        public bool MergeJournalInFlight;

        /// <summary>Career singletons live (CAREER mode + the relevant Funding / RnD /
        /// roster singleton present). The <c>KscAction</c> readiness bit for the three
        /// CAREER-only sub-actions (hire-kerbal / dismiss-kerbal / upgrade-facility): their
        /// funds legs need <c>Funding.Instance</c>, which is null outside CAREER.</summary>
        public bool CareerPresent;

        /// <summary>R&amp;D is live for a research spend: <c>(Mode == CAREER ||
        /// Mode == SCIENCE_SANDBOX) &amp;&amp; ResearchAndDevelopment.Instance != null</c>.
        /// The sub-action-scoped readiness bit for <c>research-node</c> ONLY (M-B3 OQ1): node
        /// research is live in Science mode even though <c>Funding.Instance</c> is null there,
        /// so research-node admits on <c>CareerPresent || RnDPresent</c> while the other three
        /// sub-actions stay CAREER-only. Do NOT widen the shared <see cref="CareerPresent"/>
        /// top-level bit; this is a per-sub-action widen for research-node alone.</summary>
        public bool RnDPresent;

        /// <summary>The run is in the SPACECENTER scene, where the
        /// <c>SpaceCenterBuilding</c> instances exist. Gates <c>upgrade-facility</c> only.</summary>
        public bool AtSpaceCenter;

        /// <summary>A live KSC building is mid-collapse or mid-repair (not intact and not
        /// destroyed; <c>TestCommandKscAction.AnyStructureSettling</c>). The demolish-building
        /// and repair-facility sub-actions defer <c>structures-settling</c> on it, so a repair
        /// never runs before the collapse it repairs has landed.</summary>
        public bool KscStructuresSettling;

        /// <summary>Stock's Administration screen singleton
        /// (<c>KSP.UI.Screens.Administration.Instance</c>) is live. <c>activate-strategy</c>
        /// defers <c>administration-not-ready</c> without it, because
        /// <c>Strategy.CanBeActivated</c> reads the slot count and commitment ceiling off it.</summary>
        public bool StrategyAdministrationReady;

        // ----- M-C2 EVA seam-verb bits (design-autotest-eva-missions.md, Data Model) -----

        /// <summary><c>FlightGlobals.ActiveVessel?.isEVA == true</c>. The readiness bit for
        /// <c>PlantFlag</c> / <c>EvaBoard</c>: both defer <c>not-eva</c> while the preceding
        /// EvaExit's auto-switch is still settling.</summary>
        public bool ActiveVesselIsEva;

        /// <summary><c>ParsekFlight.Instance.StructuralSplitPending</c> (a deferred split /
        /// branch in progress). <c>EvaExit</c> defers <c>split-pending</c> on it so the
        /// <c>OnCrewOnEva</c> skip path cannot silently swallow the branch.</summary>
        public bool StructuralSplitPending;

        /// <summary><c>FlightEVA.fetch != null</c> (the FLIGHT-scene singleton). <c>EvaExit</c>
        /// defers <c>flighteva-not-ready</c> while it is absent (scene still settling).</summary>
        public bool FlightEvaPresent;

        /// <summary>The run is in FLIGHT but the flight scene has not reached
        /// <c>OnFlightReady</c> yet (no <c>ParsekFlight</c> instance, or one whose
        /// <c>FlightReadyObserved</c> is still false). <c>ListHandles kind=chains</c>
        /// defers <c>ghost-chains-pending</c> on it: <c>LoadGame</c> completes on the
        /// scene switch, a second or more BEFORE <c>OnFlightReady</c> evaluates the ghost
        /// chains, so an undeferred read right after a load would observe the previous
        /// instant, not the loaded scene.</summary>
        public bool GhostChainsPending;

        /// <summary>The head is a <c>WarpToUT</c>, TIMEWARP is input-locked, and the only
        /// holder is stock's transient post-load <c>physicsHold</c>
        /// (<c>TestCommandWarpToUT.IsTransientPhysicsHoldOnly</c>). Sampled for the
        /// WarpToUT head only.</summary>
        public bool WarpPhysicsHoldOnly;

        /// <summary>Wall seconds this head has seen <see cref="WarpPhysicsHoldOnly"/>, from
        /// the first frame it did; bounds the defer at
        /// <c>TestCommandWarpToUT.PhysicsHoldDeferMaxSeconds</c>.</summary>
        public double WarpPhysicsHoldSeconds;

        /// <summary>The head is a <c>FarWatch op=start</c> and the ship (the active vessel)
        /// still holds stock's post-load physics hold (<c>Vessel.HoldPhysics</c>). Sampled for
        /// that head only.</summary>
        public bool FarWatchShipPhysicsHold;

        /// <summary>Wall seconds this head has seen <see cref="FarWatchShipPhysicsHold"/>;
        /// bounds the defer at <c>TestCommandWarpToUT.PhysicsHoldDeferMaxSeconds</c>.</summary>
        public double FarWatchShipPhysicsHoldSeconds;

        /// <summary>The replayed journal phase for THIS command id (None if fresh).</summary>
        public JournalPhase JournalPhase;

        /// <summary>A far watch runs or a camera drone exists (design-far-watch.md H7): every
        /// verb that could change a vessel, the scene or a save but a residual one refuses.</summary>
        public bool FarWatchActive;

        /// <summary>A Mission Rewatch runs, or a start or a return of one is under way
        /// (<see cref="RewatchHooks.CallIsRunning"/>): its far watch lets RunTests through.</summary>
        public bool RewatchRunning;
    }

    /// <summary>
    /// The Unity-side contract the pump invokes when a verb is dispatched to Execute.
    /// One method per v1 verb. Implemented by the addon (P4.4+); a fake stands in for
    /// pure tests. The dispatcher itself never calls this - it only decides.
    /// </summary>
    internal interface ITestCommandExecutor
    {
        void SetSetting(ParsedCommand cmd);
        void StartRecording(ParsedCommand cmd);
        void StopRecording(ParsedCommand cmd);
        void CommitTree(ParsedCommand cmd);
        void DiscardTree(ParsedCommand cmd);
        void RecordingState(ParsedCommand cmd);
        void RunTests(ParsedCommand cmd);
        void LoadGame(ParsedCommand cmd);
        void MissionMark(ParsedCommand cmd);
        void FlushAndQuit(ParsedCommand cmd);

        // ----- M-C1 seam verbs (batch 1) -----
        void InvokeRewind(ParsedCommand cmd);
        void AnswerMergeDialog(ParsedCommand cmd);
        void TimeJump(ParsedCommand cmd);
        void KscAction(ParsedCommand cmd);

        // ----- M-C1.1 follow-up -----
        void SaveGame(ParsedCommand cmd);

        // ----- M-C2 EVA seam verbs -----
        void EvaExit(ParsedCommand cmd);
        void EvaBoard(ParsedCommand cmd);
        void PlantFlag(ParsedCommand cmd);

        // ----- EVA-4 (atmospheric chute) -----
        void EvaChuteDeploy(ParsedCommand cmd);

        // ----- Coverage wave 10 (EVA ground-science place / pick-up) -----
        void EvaGroundScience(ParsedCommand cmd);

        // ----- R12 (scene routing) -----
        void ExitToSpaceCenter(ParsedCommand cmd);
        void ExitToMainMenu(ParsedCommand cmd);

        // ----- R12 (stock switch click; the promoted reserved verb) -----
        void SimulateStockSwitchClick(ParsedCommand cmd);
        void MissionConfig(ParsedCommand cmd);

        // ----- Player-workflow lane (the third + fourth promoted reserved verbs) -----
        void StartLoopPlayback(ParsedCommand cmd);
        void EnterWatchMode(ParsedCommand cmd);

        // ----- M-A7 (render composition manifest export; additive) -----
        void ExportRenderManifest(ParsedCommand cmd);

        // ----- Map-view pair (the render-composition draw-half gate; additive) -----
        void EnterMapView(ParsedCommand cmd);
        void ExitMapView(ParsedCommand cmd);

        // ----- Rewind-to-Launch (the Recordings-table "R" button; additive) -----
        // Distinct from InvokeRewind above: that one is the Re-Fly / Rewind-to-Separation
        // system, this one is the plain launch rewind (RewindLauncher.InitiateRewind).
        void InvokeRewindToLaunch(ParsedCommand cmd);

        // ----- Logistics lane (the fifth + sixth promoted reserved verbs) -----
        // SealSlot closes the route-candidacy gate (the Unfinished Flights Seal
        // action); RouteCommand creates and operates the route itself.
        void SealSlot(ParsedCommand cmd);
        void RouteCommand(ParsedCommand cmd);

        // ----- ListHandles (R10 runtime-handle plumbing; additive, read-only) -----
        // Enumerates one live handle family so a later step can name a member the spec
        // author could not have known in advance.
        void ListHandles(ParsedCommand cmd);

        // ----- WarpToUT (the REAL rails warp; additive) -----
        // Distinct from TimeJump above: that one epoch-shifts the clock with the vessel
        // frozen in place, this one simulates forward so the vessel travels.
        void WarpToUT(ParsedCommand cmd);

        // ----- GUI census (additive) -----
        // CaptureScreenshot takes one PNG into the directory run.py harvests; UiAction
        // opens / tabs / sizes the Parsek windows so there is something in the frame;
        // DumpGuiTree records that frame's IMGUI control tree as JSON beside the PNG,
        // which is the half a picture cannot carry (nesting, tooltips, enabled state).
        void CaptureScreenshot(ParsedCommand cmd);
        void UiAction(ParsedCommand cmd);
        void DumpGuiTree(ParsedCommand cmd);

        // ----- StockScreen (the GUI census of Parsek's annotations on STOCK screens) -----
        // Opens, selects on and hovers the stock KSP screens (R&D, Astronaut Complex,
        // Mission Control, Administration, a facility menu, the launch-site picker, the
        // VAB and its crew panel) through their own entry points; changes no career state.
        void StockScreen(ParsedCommand cmd);

        // ----- The editor scene route (coverage wave 12, D14 scene-editor) -----
        // GoToEditor clicks the VAB / SPH building at the Space Center (and loads a craft
        // through the craft browser's own load); LaunchFromEditor presses the editor's
        // Launch button. Together they are the Space Center -> editor -> launch route no
        // earlier verb could reach.
        void GoToEditor(ParsedCommand cmd);
        void LaunchFromEditor(ParsedCommand cmd);
        // ----- SafeWriteCrash (D16 safe-write: crash after the temp write, one boot) -----
        void SafeWriteCrash(ParsedCommand cmd);
        // ----- SpinVessel (D17 persistent-rotation: a spinning vessel to put on rails) -----
        void SpinVessel(ParsedCommand cmd);
        // ----- StashSlot (the seventh promoted reserved verb: opens a stable
        // separation leaf, which keeps its rewind point for a re-fly) -----
        void StashSlot(ParsedCommand cmd);
        // ----- RealSpawn / Recover (the D18 player-action pair: the Real Spawn Control row
        // warp for one recording, and the flight scene's stock Recover button) -----
        void RealSpawn(ParsedCommand cmd);
        void Recover(ParsedCommand cmd);
        // ----- TrackingStationRecover (the Tracking Station half of a player's recovery:
        // building click, select, Recover, confirm, Leave) -----
        void TrackingStationRecover(ParsedCommand cmd);
        // ----- KscMarkerRecover (the Space Center marker recovery: open the vessel's
        // marker, press its Recover) -----
        void KscMarkerRecover(ParsedCommand cmd);
        // ----- ReFlyRevert (the Esc menu's Revert during a live Re-Fly: the stock pause
        // menu, the stock revert option, then a button of Parsek's Re-Fly revert dialog) -----
        void ReFlyRevert(ParsedCommand cmd);
        // ----- RenameVessel (a player's accept in the stock rename dialog, for one live
        // vessel: Vessel.onVesselRenameAccept by reflection, so Parsek's capture runs) -----
        void RenameVessel(ParsedCommand cmd);
        // ----- PartAction (one button of one part's stock right-click menu: Undock,
        // Decouple, Control From Here, the drill / converter / experiment / lab buttons) -----
        void PartAction(ParsedCommand cmd);
        // ----- RevertToLaunch (stock's Revert to Launch outside a Re-Fly session) -----
        void RevertToLaunch(ParsedCommand cmd);
        // ----- DriveVessel (D4 hysteresis: drive the active landed vessel on its own wheel
        // motors for a span of game time) -----
        void DriveVessel(ParsedCommand cmd);
        // ----- ReadVesselResources (read what is in the tanks of live vessels; read-only) -----
        void ReadVesselResources(ParsedCommand cmd);
        // ----- CrewTransfer (a player's stock crew transfer between two crewed parts of the
        // active vessel) -----
        void CrewTransfer(ParsedCommand cmd);
        // ----- CycleVessel (one press of stock's [ / ] vessel cycle, through the cycle
        // Prefix's own body) -----
        void CycleVessel(ParsedCommand cmd);
        // ----- EvaSeatBoard / EvaSeatLeave (an EVA kerbal takes an external command seat,
        // and a seated kerbal leaves it: stock's own KerbalEVA.BoardSeat / OnDeboardSeat) -----
        void EvaSeatBoard(ParsedCommand cmd);
        void EvaSeatLeave(ParsedCommand cmd);
        // ----- NewGame (a stock new game under the loaded save's name, through the Space
        // Center's quit to the main menu and stock's own new-game calls) -----
        void NewGame(ParsedCommand cmd);
        // ----- AlarmJump (a stock alarm on a named vessel fires its message dialog, whose
        // Jump is pressed through stock's own OnJump) -----
        void AlarmJump(ParsedCommand cmd);
        // ----- LaunchSiteProbe (Launch pressed on an obstructed site; stock's launch-site-clear
        // dialog read and answered through its own buttons) -----
        void LaunchSiteProbe(ParsedCommand cmd);
        // ----- PickUpFlag (the active EVA kerbal takes down the nearest real flag through
        // stock's own FlagSite.PickUp) -----
        void PickUpFlag(ParsedCommand cmd);
        // ----- EvaMove (the active EVA kerbal driven by jetpack or on foot with the player's
        // own movement input for a set number of game seconds) -----
        void EvaMove(ParsedCommand cmd);
        // ----- FarWatch (the camera drone: start / stop / status) -----
        void FarWatch(ParsedCommand cmd);
        // ----- Rewatch (Mission Rewatch: start / stop / status / abandon) -----
        void Rewatch(ParsedCommand cmd);
        // ----- The Tracking Station route (the building click at the Space Center, and the
        // Tracking Station's Leave button): the in-session scene change a player makes -----
        void GoToTrackingStation(ParsedCommand cmd);
        void LeaveTrackingStation(ParsedCommand cmd);
        // ----- MemoryProbe (one memory / object / store / save-footprint reading; read-only) -----
        void MemoryProbe(ParsedCommand cmd);
        // ----- FrameProbe (N frames of frame time and three timed Parsek passes; read-only) -----
        void FrameProbe(ParsedCommand cmd);
        // ----- PlaceBeside (the active vessel put in orbit beside another, stock's Rendezvous cheat) -----
        void PlaceBeside(ParsedCommand cmd);
        // ----- CleanVessel (stock's auto-clean of a named unloaded vessel in FLIGHT: a recovery) -----
        void CleanVessel(ParsedCommand cmd);
        // ----- CheatTeleport (a player Set Orbit teleport through the teleport test mode's dialog) -----
        void CheatTeleport(ParsedCommand cmd);
        // ----- KrashPractice (a KRASH practice flight: start, restart, end, or the wait until none runs) -----
        void KrashPractice(ParsedCommand cmd);
        // ----- Alarms (alarms of the stock Alarm Clock added, deleted, read) -----
        void Alarms(ParsedCommand cmd);
        // ----- MenusKey (the Parsek menus key pressed as a real key, rebound, read) -----
        void MenusKey(ParsedCommand cmd);
        // ----- SetVesselOrbit (a non-active orbiting vessel moved off its orbit on rails, and back) -----
        void SetVesselOrbit(ParsedCommand cmd);
        // ----- RaceCommand (the multiplayer race of the loaded save: status, set-folder) -----
        void RaceCommand(ParsedCommand cmd);
        // ----- RaceSetup (create a multiplayer race and the save it is played in, through the
        // Space Center's quit to the main menu and stock's own new-game calls) -----
        void RaceSetup(ParsedCommand cmd);
        // ----- TrackingStationTerminate (a player's Delete in the Tracking Station: select,
        // Delete, confirm) -----
        void TrackingStationTerminate(ParsedCommand cmd);
        // ----- DifficultySettings (the career's sliders through stock's own dialog, or read) -----
        void DifficultySettings(ParsedCommand cmd);
        // ----- TrackingStationWarpToSpawn (a ghost's icon click in the Tracking Station and
        // the popup's Warp to Spawn button) -----
        void TrackingStationWarpToSpawn(ParsedCommand cmd);
        // ----- The map-geometry pair: DumpMapGeometry (the geometry the map drew in one
        // frame, written as <label>.map.json) and MapCamera (the map camera framed by
        // value) -----
        void DumpMapGeometry(ParsedCommand cmd);
        void MapCamera(ParsedCommand cmd);
        // ----- PartParitySweep (one time-boxed step of the part ghost parity capture: real
        // one-part vessels and their ghosts photographed side by side) -----
        void PartParitySweep(ParsedCommand cmd);
    }

    /// <summary>The scene/state a verb requires before it may execute.</summary>
    internal enum VerbSceneRequirement
    {
        /// <summary>Executable in any settled, non-LOADING scene (read-only or menu-safe verbs).</summary>
        AnyScene,

        /// <summary>Requires FLIGHT (recorder/tree verbs); else Defer(not-in-flight).</summary>
        RequiresFlight,

        /// <summary>Requires a loaded game (ParsekSettings.Current != null); else Defer(game-not-loaded).</summary>
        RequiresGameLoaded,

        /// <summary>Requires a scene with a stock <c>TimeWarp</c> controller: FLIGHT, the
        /// Space Center or the Tracking Station; else Defer(not-in-warp-scene). WarpToUT
        /// only.</summary>
        RequiresWarpScene,

        /// <summary>Requires a scene that holds live <c>Vessel</c> objects a player can rename:
        /// FLIGHT or the Tracking Station; else Defer(not-in-vessel-scene). RenameVessel
        /// only.</summary>
        RequiresVesselScene,

        /// <summary>Requires a scene that holds the live <c>FlightGlobals.Vessels</c> list:
        /// FLIGHT, the Space Center or the Tracking Station; else
        /// Defer(not-in-vessel-list-scene). ReadVesselResources, AlarmJump and Alarms.</summary>
        RequiresVesselListScene,

        /// <summary>Requires a scene whose Parsek window offers the Recordings table's "R"
        /// (Rewind-to-Launch) button: FLIGHT or the Space Center; else
        /// Defer(not-in-rewind-scene). InvokeRewindToLaunch, and ExitToMainMenu: the same two scenes
        /// have a pause menu with stock's Quit to Main Menu.</summary>
        RequiresRewindScene,

        /// <summary>Requires a scene with a map: FLIGHT or the Tracking Station; else
        /// Defer(not-in-map-scene). FLIGHT with the map view CLOSED passes this gate and is
        /// refused by the executor (<c>map-view-closed</c>), because the dispatch state does
        /// not carry the map flag. DumpMapGeometry and MapCamera only.</summary>
        RequiresMapScene,
    }

    /// <summary>
    /// Pure per-frame dispatch decision for the ParsekTestCommands seam (M-A2). Owns
    /// the per-verb precondition table and <c>DecideDispatch</c>; the pump (addon)
    /// samples <see cref="DispatchState"/> from Unity and acts on the returned
    /// <see cref="DispatchResult"/>.
    /// </summary>
    internal static class TestCommandDispatcher
    {
        /// <summary>
        /// The defer reason a head gets while an in-game test batch runs. Named rather than
        /// repeated as a literal because the ADDON reads it too: while the
        /// `op=run await=false` relaxation is armed, a head the gate still holds must not
        /// run out its deferral budget, and the addon recognises exactly this pair.
        /// </summary>
        internal const string BatchRunningDeferReason = "batch-running";

        /// <summary>
        /// The defer reason a <c>KscAction action=activate-strategy</c> head gets while stock's
        /// Administration screen singleton is absent (<c>Strategy.CanBeActivated</c>
        /// dereferences it). Named because the ADDON reads it too: on this defer it hosts a
        /// hidden copy of that screen, and the next dispatch finds the singleton live.
        /// </summary>
        internal const string AdministrationNotReadyDeferReason = "administration-not-ready";

        /// <summary>
        /// Pure: whether a Space-Center-only <c>KscAction</c> sub-action may also run in
        /// <paramref name="scene"/>. Only <c>demolish-building</c> in FLIGHT: the KSC
        /// <c>DestructibleBuilding</c>s are live there, and <c>Demolish()</c> fires the same
        /// <c>OnKSCStructureCollapsing</c> a crash into the building fires
        /// (<c>DestructibleBuilding.AddDamage</c>), so a collapse during a live recording is
        /// tagged to it exactly as a flight-caused destruction is. The repair stays at the
        /// Space Center: its debit lives on a SPACECENTER <c>SpaceCenterBuilding</c>.
        /// </summary>
        internal static bool IsKscActionAllowedInFlight(string action, TestCommandScene scene)
        {
            return scene == TestCommandScene.Flight && action == "demolish-building";
        }

        /// <summary>
        /// The wrong-scene token for a FLIGHT verb: the DEFER reason for most of them and
        /// the REJECTED msg for the <see cref="RejectOutsideFlightVerbs"/> set.
        /// </summary>
        internal const string NotInFlightReason = "not-in-flight";

        /// <summary>
        /// The wrong-scene DEFER token for a <see cref="VerbSceneRequirement.RequiresWarpScene"/>
        /// verb (WarpToUT): the run is in a scene with no stock warp controller (the main
        /// menu, the editor). A defer for the reason every FLIGHT verb defers: the wrong
        /// scene is overwhelmingly one still settling in, and the budget bounds the rest.
        /// </summary>
        internal const string NotInWarpSceneReason = "not-in-warp-scene";

        /// <summary>
        /// The scenes that carry a stock <c>TimeWarp</c> controller a seam warp can drive:
        /// FLIGHT, the Space Center and the Tracking Station (decompiled KSP 1.12.5: the
        /// KSC / TS warp widgets and <c>UIWarpToNextMorning</c> call
        /// <c>TimeWarp.fetch</c> in both non-flight scenes).
        /// </summary>
        internal static bool IsWarpScene(TestCommandScene scene)
            => scene == TestCommandScene.Flight
               || scene == TestCommandScene.SpaceCenter
               || scene == TestCommandScene.TrackingStation;

        /// <summary>
        /// The wrong-scene DEFER token for a <see cref="VerbSceneRequirement.RequiresVesselScene"/>
        /// verb (RenameVessel): the run is in a scene with no renamable live vessel (the main
        /// menu, the Space Center, the editor). A bounded defer, the FLIGHT verbs' shape.
        /// </summary>
        internal const string NotInVesselSceneReason = "not-in-vessel-scene";

        /// <summary>
        /// The scenes where stock lets a player rename a vessel from its live <c>Vessel</c>:
        /// FLIGHT (PAW, map header) and the Tracking Station (the vessel info header). KSP
        /// 1.12.5 has no Space Center rename path (design 5.1).
        /// </summary>
        internal static bool IsVesselScene(TestCommandScene scene)
            => scene == TestCommandScene.Flight || scene == TestCommandScene.TrackingStation;

        /// <summary>
        /// The wrong-scene DEFER token for a <see cref="VerbSceneRequirement.RequiresVesselListScene"/>
        /// verb (ReadVesselResources): the run is in a scene with no live vessel list (the main
        /// menu, the editor). A bounded defer, the FLIGHT verbs' shape.
        /// </summary>
        internal const string NotInVesselListSceneReason = "not-in-vessel-list-scene";

        /// <summary>
        /// The scenes whose <c>FlightGlobals.Vessels</c> holds every vessel of the game: FLIGHT
        /// (loaded and unloaded), the Space Center (the KSC vessel markers read it) and the
        /// Tracking Station. The same three scenes as <see cref="IsWarpScene"/>, named for what
        /// a vessel read needs rather than for the warp controller.
        /// </summary>
        internal static bool IsVesselListScene(TestCommandScene scene)
            => scene == TestCommandScene.Flight
               || scene == TestCommandScene.SpaceCenter
               || scene == TestCommandScene.TrackingStation;

        /// <summary>
        /// The wrong-scene DEFER token for a <see cref="VerbSceneRequirement.RequiresRewindScene"/>
        /// verb (InvokeRewindToLaunch, ExitToMainMenu): the run is in a scene with no Recordings table (the
        /// main menu, the editor, the Tracking Station). A bounded defer, the FLIGHT verbs' shape.
        /// </summary>
        internal const string NotInRewindSceneReason = "not-in-rewind-scene";

        /// <summary>
        /// The scenes whose Parsek window draws the Recordings table with its "R" button:
        /// FLIGHT (<c>UIMode.Flight</c>) and the Space Center (<c>UIMode.KSC</c>). The button
        /// draws in both modes with the same <c>RewindLauncher.CanRewind</c> gate.
        /// </summary>
        internal static bool IsRewindScene(TestCommandScene scene)
            => scene == TestCommandScene.Flight
               || scene == TestCommandScene.SpaceCenter;

        /// <summary>
        /// The wrong-scene DEFER token for a <see cref="VerbSceneRequirement.RequiresMapScene"/>
        /// verb (DumpMapGeometry, MapCamera): the run is in a scene with no map (the main menu,
        /// the Space Center, the editor). A bounded defer, the FLIGHT verbs' shape.
        /// </summary>
        internal const string NotInMapSceneReason = "not-in-map-scene";

        /// <summary>
        /// The scenes that draw the planetarium map: FLIGHT (whose map view the executor
        /// additionally requires open) and the Tracking Station (always a map). The same two
        /// scenes as <see cref="IsVesselScene"/>, named for what a map read needs.
        /// </summary>
        internal static bool IsMapScene(TestCommandScene scene)
            => scene == TestCommandScene.Flight || scene == TestCommandScene.TrackingStation;

        /// <summary>
        /// FLIGHT verbs that answer <c>REJECTED not-in-flight</c> at once in a settled
        /// non-FLIGHT scene instead of deferring to their budget.
        ///
        /// <para>CommitTree only. Its post-mission use after a stock recovery (L3 / L5 /
        /// L6) reaches the head in a settled SPACECENTER with no tree left to commit, and
        /// the defer could only end TIMEOUT after 60 s with the KSC "Mission Summary"
        /// dialog up. Nothing can bridge that wait into FLIGHT: the head blocks every other
        /// seam verb (strict FIFO), and a scene load requested by anything else (a kRPC
        /// launch, a revert) raises the safe-point gate's transition flag synchronously, so
        /// a pending transition still defers <c>not-safe-point</c> above this check. The
        /// collected record agrees: in 217 runs that sent CommitTree, 213 dispatched
        /// straight to OK with no defer and all 10 that deferred <c>not-in-flight</c> ended
        /// TIMEOUT; none ever executed after one.</para>
        ///
        /// <para>The other FLIGHT verbs keep the defer, because their wrong-scene case is
        /// the bounded scene-arrival wait their budgets are sized for (StartRecording 180 s).</para>
        /// </summary>
        private static readonly HashSet<string> RejectOutsideFlightVerbs =
            new HashSet<string>(StringComparer.Ordinal) { "CommitTree" };

        /// <summary>True when <paramref name="verb"/> refuses at once outside FLIGHT.</summary>
        internal static bool RejectsOutsideFlight(string verb)
            => verb != null && RejectOutsideFlightVerbs.Contains(verb);

        // Per-verb scene/state precondition. LoadGame's recording-active /
        // load-in-flight guards and the global batch-running / safe-point gates are
        // applied in DecideDispatch on top of this table.
        private static readonly Dictionary<string, VerbSceneRequirement> Preconditions =
            new Dictionary<string, VerbSceneRequirement>
            {
                ["SetSetting"] = VerbSceneRequirement.RequiresGameLoaded,
                ["StartRecording"] = VerbSceneRequirement.RequiresFlight,
                ["StopRecording"] = VerbSceneRequirement.RequiresFlight,
                ["CommitTree"] = VerbSceneRequirement.RequiresFlight,
                ["DiscardTree"] = VerbSceneRequirement.RequiresFlight,
                ["RecordingState"] = VerbSceneRequirement.AnyScene,
                ["RunTests"] = VerbSceneRequirement.AnyScene,
                ["LoadGame"] = VerbSceneRequirement.AnyScene,
                ["MissionMark"] = VerbSceneRequirement.AnyScene,
                ["FlushAndQuit"] = VerbSceneRequirement.AnyScene,
                // M-C1 seam verbs (batch 1). InvokeRewind / TimeJump run from FLIGHT;
                // AnswerMergeDialog straddles FLIGHT (pre-transition dialog) and non-FLIGHT
                // (post-transition dialog), so AnyScene; KscAction is AnyScene with a
                // per-sub-action career / SPACECENTER sub-gate applied in DecideDispatch.
                ["InvokeRewind"] = VerbSceneRequirement.RequiresFlight,
                ["AnswerMergeDialog"] = VerbSceneRequirement.AnyScene,
                ["TimeJump"] = VerbSceneRequirement.RequiresFlight,
                ["KscAction"] = VerbSceneRequirement.AnyScene,
                // M-C1.1 follow-up. SaveGame is an in-process persist of the current game
                // state; AnyScene with an in-executor no-game refusal (the design's
                // AnyScene-with-a-game precondition: refuse at MAINMENU / no CurrentGame).
                ["SaveGame"] = VerbSceneRequirement.AnyScene,
                // M-C2 EVA seam verbs. All three run from FLIGHT (spawn / plant / board on the
                // active vessel). The finer preconditions (kerbal aboard, proximity, the stable
                // flag lock) are executor-side refusals; the EVA-specific dispatch guards
                // (split-pending / flighteva-not-ready / not-eva) are applied in DecideDispatch.
                ["EvaExit"] = VerbSceneRequirement.RequiresFlight,
                ["EvaBoard"] = VerbSceneRequirement.RequiresFlight,
                ["PlantFlag"] = VerbSceneRequirement.RequiresFlight,
                // EVA-4. Same family: acts on the EVA kerbal's own ModuleEvaChute from
                // FLIGHT, and shares PlantFlag / EvaBoard's not-eva dispatch defer so the
                // preceding EvaExit's auto-switch is allowed to settle first.
                ["EvaChuteDeploy"] = VerbSceneRequirement.RequiresFlight,
                // Coverage wave 10. Same family: acts on the EVA kerbal's own inventory
                // (place) or on a ground part within its reach (pick up), from FLIGHT.
                ["EvaGroundScience"] = VerbSceneRequirement.RequiresFlight,
                // R12. ExitToSpaceCenter drives the FLIGHT -> SPACECENTER transition, so
                // FLIGHT is a hard precondition. RequiresFlight (a DEFER on not-in-flight)
                // rather than a hand-written REJECT sub-gate: the wrong-scene case here is
                // overwhelmingly a scene still settling in from the previous step, which is
                // exactly what a defer is for, and the budget still bounds a genuinely
                // wrong-scene spec. That also matches every other FLIGHT-only verb
                // (StartRecording / InvokeRewind / TimeJump / the EVA family). The verb's
                // REAL refusals - the wedge guard - are executor-side and typed REJECTED.
                ["ExitToSpaceCenter"] = VerbSceneRequirement.RequiresFlight,
                // Quit to Main Menu, which the pause menus of FLIGHT and the Space Center have:
                // the rewind row's two scenes, and a defer on one still settling in for
                // ExitToSpaceCenter's reasons.
                ["ExitToMainMenu"] = VerbSceneRequirement.RequiresRewindScene,
                // R12. SimulateStockSwitchClick's scene depends on its site=: the map-view
                // "Switch To" click exists only in FLIGHT (the map is a FLIGHT overlay), the
                // Tracking Station Fly only in TRACKSTATION, the KSC marker Fly only at the
                // Space Center. AnyScene here, and the per-site sub-gate in DecideDispatch
                // (TestCommandSimulateSwitchClick.DecideDispatchScene) DEFERS the wrong scene
                // with the site's own token (not-in-flight / not-in-trackstation /
                // not-at-space-center): the wrong-scene case is overwhelmingly a scene still
                // settling from the previous step, and the budget bounds the rest.
                ["SimulateStockSwitchClick"] = VerbSceneRequirement.AnyScene,
                // MissionConfig mutates a committed tree's mission loop state; the
                // dwell lane arms it in FLIGHT before entering map view.
                ["MissionConfig"] = VerbSceneRequirement.RequiresFlight,
                // Player-workflow lane. Both reproduce a FLIGHT-scene player action:
                // StartLoopPlayback drives ParsekFlight.FastForwardToEventUT (the
                // in-flight branch of the Missions window's "Warp to..."; the Space
                // Center branch is a DIFFERENT call and is not what this verb wraps),
                // and EnterWatchMode drives the flight camera. RequiresFlight for the
                // same reason as every other FLIGHT-only verb: the wrong-scene case is
                // overwhelmingly a scene still settling in from the previous step,
                // which is what a defer is for, and the budget still bounds a spec
                // that never gets there.
                ["StartLoopPlayback"] = VerbSceneRequirement.RequiresFlight,
                ["EnterWatchMode"] = VerbSceneRequirement.RequiresFlight,
                // M-A7. ExportRenderManifest flushes the render-composition accumulation to
                // a file in the KSP root. The recorder is a DontDestroyOnLoad addon that
                // accumulates across FLIGHT / KSC / TRACKSTATION alike, so there is no scene
                // it cannot honestly export from - AnyScene, like RecordingState and
                // RunTests. It reads no game state beyond the header's scene / save name,
                // and its ONE refusal (the recorder was never armed) is executor-side and
                // typed REJECTED: a defer would burn the budget waiting for an arm that only
                // an Awake-time env var (or an in-game cell's force flag) can ever set.
                ["ExportRenderManifest"] = VerbSceneRequirement.AnyScene,
                // The map-view pair. FLIGHT is a HARD precondition and not a convenience:
                // the map view is a FLIGHT overlay (the SimulateStockSwitchClick row above
                // says the same thing about the "Switch To" click that lives on it), and
                // TRACKSTATION's planetarium is a DIFFERENT scene with its own always-on map
                // that MapView.EnterMapView does not drive. RequiresFlight - a DEFER on
                // not-in-flight - for the same reason as every other FLIGHT-only verb: the
                // wrong-scene case is overwhelmingly a scene still settling in from the
                // previous step, which is exactly what a defer is for, and the budget still
                // bounds a genuinely wrong-scene spec. The verb's REAL refusals (no MapView
                // instance, stock declined the switch) are executor-side and typed REJECTED.
                ["EnterMapView"] = VerbSceneRequirement.RequiresFlight,
                ["ExitMapView"] = VerbSceneRequirement.RequiresFlight,
                // Rewind-to-Launch. RequiresRewindScene: the "R" button this verb reproduces
                // is drawn by the Recordings table in FLIGHT and at the Space Center alike
                // (same CanRewind gate), and the rewind always lands in the Space Center. The
                // rewind-specific guards below mirror InvokeRewind's triple verbatim.
                ["InvokeRewindToLaunch"] = VerbSceneRequirement.RequiresRewindScene,
                // Logistics lane. RequiresGameLoaded, NOT RequiresFlight, and the choice
                // is load-bearing rather than permissive. Both verbs read and mutate
                // SAVE-scoped stores (RecordingStore.CommittedTrees,
                // ParsekScenario.RewindPoints, RouteStore.CommittedRoutes) and touch no
                // vessel, no camera and no scene: the Unfinished Flights and Logistics
                // windows they reproduce are open in FLIGHT and at the KSC alike, and
                // the create-a-route lane naturally runs AFTER an ExitToSpaceCenter,
                // where a RequiresFlight row would defer to its budget and TIMEOUT.
                // SetSetting's row for the same reason: what these need is a loaded
                // game, which is exactly what RequiresGameLoaded waits for.
                ["SealSlot"] = VerbSceneRequirement.RequiresGameLoaded,
                ["RouteCommand"] = VerbSceneRequirement.RequiresGameLoaded,
                // ListHandles. NOT AnyScene, unlike its read-only siblings RecordingState
                // and ExportRenderManifest: two of the three families are walks of
                // SAVE-scoped state (ParsekScenario.Instance and the committed store),
                // which exist only once a game is loaded, so an AnyScene row would answer
                // an honest-looking empty list at the main menu and a spec would read that
                // as "there are no rewind points". RequiresGameLoaded is exactly the wait
                // that makes the empty answer meaningful. It is NOT RequiresFlight either:
                // the active family answers with an empty tree outside a live FLIGHT
                // rather than deferring, since "no live tree" is a true observation and
                // deferring would hold the FIFO head to the budget in every KSC scene.
                ["ListHandles"] = VerbSceneRequirement.RequiresGameLoaded,
                // WarpToUT. RequiresWarpScene: FLIGHT, the Space Center or the Tracking
                // Station, the three scenes with a stock TimeWarp controller (the KSC and
                // TS warp widgets drive the same TimeWarp.SetRate). In FLIGHT the active
                // vessel travels its trajectory while the clock advances; outside it the
                // clock advances with no vessel clamp, and with maxRate=1 the verb is the
                // seam's deterministic 1x wait in any of the three (TC-1, todo
                // HARNESS-FAST-POLLS-SHRINK-INERT-STEP-WAITS). A DEFER on
                // not-in-warp-scene elsewhere, for every FLIGHT-only verb's reason. The
                // verb's REAL refusals (no TimeWarp controller, a stock TIMEWARP input
                // lock, ladder=phys outside FLIGHT, a backward or malformed target) are
                // executor-side and typed REJECTED; stock's transient post-load
                // physicsHold is a DEFER below, not a refusal.
                ["WarpToUT"] = VerbSceneRequirement.RequiresWarpScene,
                // GUI census. CaptureScreenshot is AnyScene, the ExportRenderManifest
                // row: a screenshot is meaningful in every settled scene (that is the
                // point of a census that walks KSC and FLIGHT), and the safe-point gate
                // above already refuses to run during LOADING, a transition or the
                // settle window - which is exactly when a capture would photograph a
                // black frame. UiAction is RequiresGameLoaded, NOT RequiresFlight, for
                // the ListHandles reason: the Parsek UI is hosted in SPACECENTER as well
                // as FLIGHT, and a KSC census under a RequiresFlight row would defer to
                // its budget and TIMEOUT. A scene that hosts no Parsek UI at all is the
                // verb's own REJECTED (ui-host-unavailable), not a defer.
                ["CaptureScreenshot"] = VerbSceneRequirement.AnyScene,
                ["UiAction"] = VerbSceneRequirement.RequiresGameLoaded,
                // DumpGuiTree is AnyScene, CaptureScreenshot's row and for the same
                // reason: the recorder intercepts the PROCESS's IMGUI funnels, not
                // Parsek's, so a dump is meaningful in every settled scene - the main
                // menu's own windows included - and the safe-point gate already refuses
                // to dispatch during LOADING, a transition or the settle window, which is
                // when nothing worth recording is on screen. It is deliberately NOT
                // RequiresGameLoaded like its census partner UiAction: that verb drives
                // PARSEK's windows and needs a save behind them, while this one records
                // whatever drew.
                ["DumpGuiTree"] = VerbSceneRequirement.AnyScene,
                // StockScreen. RequiresGameLoaded, the UiAction row: the stock screens it
                // drives live at the Space Center AND in the VAB, so RequiresFlight would
                // defer every call to its budget. Which scene each (screen, act) needs is
                // the verb's own typed REJECTED (stockscreen-wrong-scene), not a defer.
                ["StockScreen"] = VerbSceneRequirement.RequiresGameLoaded,
                // The editor scene route. RequiresGameLoaded, NOT a scene row: each verb
                // is valid in exactly ONE scene (GoToEditor at the Space Center,
                // LaunchFromEditor in the editor) and there is no scene requirement kind
                // for either, so the wrong-scene case is a typed executor-side REJECTED
                // (goeditor-wrong-scene / launchfromeditor-wrong-scene), the StockScreen
                // shape. The dispatch row only waits out a scene still loading its game.
                ["GoToEditor"] = VerbSceneRequirement.RequiresGameLoaded,
                ["LaunchFromEditor"] = VerbSceneRequirement.RequiresGameLoaded,
                // SafeWriteCrash. RequiresGameLoaded: it reads committed trees and a
                // save-scoped sidecar path, in any scene.
                ["SafeWriteCrash"] = VerbSceneRequirement.RequiresGameLoaded,
                // SpinVessel. RequiresFlight: it acts on the active vessel's rigidbodies.
                ["SpinVessel"] = VerbSceneRequirement.RequiresFlight,
                // StashSlot. RequiresGameLoaded for SealSlot's reason verbatim: it reads
                // and mutates save-scoped stores only (ParsekScenario.RewindPoints and a
                // committed recording's MergeState), and the Recordings table it
                // reproduces is open in FLIGHT and at the KSC alike.
                ["StashSlot"] = VerbSceneRequirement.RequiresGameLoaded,
                // RealSpawn. RequiresFlight: the Real Spawn Control table and the proximity
                // scan that fills it exist only in the flight scene.
                ["RealSpawn"] = VerbSceneRequirement.RequiresFlight,
                // Recover. RequiresFlight: the stock Recover button is the flight scene's
                // altimeter button and acts on the active vessel.
                ["Recover"] = VerbSceneRequirement.RequiresFlight,
                // TrackingStationRecover. RequiresGameLoaded, the GoToEditor row: it is
                // issued at the Space Center only and there is no SpaceCenter requirement
                // kind, so the wrong scene is its own typed REJECTED
                // (tsrecover-wrong-scene). The dispatch row only waits out a scene still
                // loading its game.
                ["TrackingStationRecover"] = VerbSceneRequirement.RequiresGameLoaded,
                // KscMarkerRecover. RequiresGameLoaded for TrackingStationRecover's reason:
                // Space Center only, the wrong scene its own typed REJECTED
                // (kscrecover-wrong-scene).
                ["KscMarkerRecover"] = VerbSceneRequirement.RequiresGameLoaded,
                // ReFlyRevert. RequiresGameLoaded, not RequiresFlight: a FLIGHT verb would
                // DEFER not-in-flight up to its 300 s budget, and the verb's wrong scene is
                // a typed REJECTED instead (reflyrevert-wrong-scene), next to its other
                // pre-press refusal, reflyrevert-no-session.
                ["ReFlyRevert"] = VerbSceneRequirement.RequiresGameLoaded,
                // RenameVessel. RequiresVesselScene (RequiresFlight before 2026-10-12): the
                // stock rename dialog it stands in for is reached from a live vessel's PAW /
                // map header in FLIGHT and from the vessel info header in the Tracking
                // Station, and the verb resolves its target among FlightGlobals.Vessels, which
                // both scenes fill. Rides the default budget (the scene-arrival defer, and
                // for a ghost's rename, rec=, the wait for stock's dialog to build its
                // controls; a live vessel's accept is synchronous).
                ["RenameVessel"] = VerbSceneRequirement.RequiresVesselScene,
                // ReadVesselResources. RequiresVesselListScene: a read of the live vessel list,
                // which FLIGHT, the Space Center and the Tracking Station all hold.
                ["ReadVesselResources"] = VerbSceneRequirement.RequiresVesselListScene,
                // PartAction. RequiresFlight: a part's right-click menu exists only on a loaded
                // vessel in FLIGHT. Default budget (the event runs synchronously).
                ["PartAction"] = VerbSceneRequirement.RequiresFlight,
                // RevertToLaunch. RequiresFlight: stock offers Revert to Launch only from the
                // flight Esc menu. RevertToLaunchSeconds (180 s, a FLIGHT bootstrap).
                ["RevertToLaunch"] = VerbSceneRequirement.RequiresFlight,
                // DriveVessel. RequiresFlight: it drives the active vessel's wheel motors.
                // Default budget (the drive span is capped well under it).
                ["DriveVessel"] = VerbSceneRequirement.RequiresFlight,
                // CrewTransfer. RequiresFlight: stock's crew transfer moves a kerbal between
                // parts of the live active vessel. Default budget (stock completes in a frame).
                ["CrewTransfer"] = VerbSceneRequirement.RequiresFlight,
                // CycleVessel. RequiresFlight: stock's vessel cycle exists only in the flight
                // scene (VesselSwitching.Update returns outside it). Default budget (the switch
                // between loaded vessels is synchronous).
                ["CycleVessel"] = VerbSceneRequirement.RequiresFlight,
                // The external command seat pair. RequiresFlight: both act on a live kerbal
                // and a live seat part. Default budget (stock's board and leave land in a
                // frame; the completion then holds a few frames past Parsek's dock merge).
                ["EvaSeatBoard"] = VerbSceneRequirement.RequiresFlight,
                ["EvaSeatLeave"] = VerbSceneRequirement.RequiresFlight,
                // NewGame. RequiresGameLoaded, the GoToEditor row: it is issued at the Space
                // Center only and there is no SpaceCenter requirement kind, so the wrong scene
                // is its own typed REJECTED (newgame-wrong-scene). The dispatch row only waits
                // out a scene still loading its game.
                ["NewGame"] = VerbSceneRequirement.RequiresGameLoaded,
                // AlarmJump. The alarm dialog and its Jump exist in FLIGHT, the Space Center and
                // the Tracking Station (GC-13). In FLIGHT stock switches with SetActiveVessel; in
                // the other two it saves persistent and requests a FLIGHT load, which the
                // single-phase answer reports as sceneLoadRequested=true (the next step waits
                // for FLIGHT on its own scene gate). Default budget.
                ["AlarmJump"] = VerbSceneRequirement.RequiresVesselListScene,
                // Alarms: an alarm names its ship by number, read against the vessel list.
                ["Alarms"] = VerbSceneRequirement.RequiresVesselListScene,
                // LaunchSiteProbe: the GoToEditor / LaunchFromEditor row. Valid in the editor
                // and at the Space Center, which no requirement kind names, so the executor
                // refuses every other scene (launchsiteprobe-wrong-scene). Default budget (no
                // scene load; both dialogs spawn inside the press's own call stack).
                ["LaunchSiteProbe"] = VerbSceneRequirement.RequiresGameLoaded,
                // PickUpFlag: the EVA family row. RequiresFlight, and the not-eva defer below
                // lets the preceding EvaExit's auto-switch settle. Default budget (stock's
                // pick-up kills the flag vessel inside the call).
                ["PickUpFlag"] = VerbSceneRequirement.RequiresFlight,
                // EvaMove: the EVA family row. RequiresFlight with the not-eva defer below;
                // its own budget (the held input plus the stow presses and the settle).
                ["EvaMove"] = VerbSceneRequirement.RequiresFlight,
                // FarWatch: FLIGHT only (the drone lives in the flight scene); its own budget.
                ["FarWatch"] = VerbSceneRequirement.RequiresFlight,
                // Rewatch: start at the Space Center, stop / abandon in the visit's flight,
                // status anywhere; the executor refuses a wrong scene (rewatch-wrong-scene,
                // rewatch-not-watching). Its own budget (start crosses two loads).
                ["Rewatch"] = VerbSceneRequirement.RequiresGameLoaded,
                // The Tracking Station route: the GoToEditor row. Each verb is valid in ONE
                // scene (GoToTrackingStation at the Space Center, LeaveTrackingStation in the
                // Tracking Station) and no scene requirement kind names either, so the wrong
                // scene is the verb's typed REJECTED; the row only waits out a game still loading.
                ["GoToTrackingStation"] = VerbSceneRequirement.RequiresGameLoaded,
                ["LeaveTrackingStation"] = VerbSceneRequirement.RequiresGameLoaded,
                // MemoryProbe: RequiresGameLoaded, so a probe waits out a scene still loading
                // its game (the stores it counts belong to the loaded save); any settled
                // scene with a game measures. Default 60 s budget (the asset unload).
                ["MemoryProbe"] = VerbSceneRequirement.RequiresGameLoaded,
                // FrameProbe: RequiresGameLoaded for MemoryProbe's reason; it times whatever
                // settled scene it lands in (FLIGHT map view in GUI-9). Its own budget (300 s:
                // up to 3000 frames on a slow, dense scene).
                ["FrameProbe"] = VerbSceneRequirement.RequiresGameLoaded,
                // PlaceBeside: RequiresFlight, it moves the active vessel.
                ["PlaceBeside"] = VerbSceneRequirement.RequiresFlight,
                // CleanVessel: RequiresFlight, stock's auto-clean runs on a FLIGHT vessel; the
                // default 60 s budget (the clean is synchronous, the completion a few frames).
                ["CleanVessel"] = VerbSceneRequirement.RequiresFlight,
                // CheatTeleport: RequiresFlight, the Set Orbit page teleports the active vessel.
                ["CheatTeleport"] = VerbSceneRequirement.RequiresFlight,
                // KrashPractice: start is an editor's, restart / end a flight's, over any scene's;
                // the executor refuses the wrong one (krashpractice-wrong-scene).
                ["KrashPractice"] = VerbSceneRequirement.RequiresGameLoaded,
                // MenusKey: RequiresGameLoaded (no kind names FLIGHT or the Space Center
                // alone); the executor refuses press / status outside those two scenes
                // (menuskey-wrong-scene). Default 60 s budget: a press answers within a few
                // frames, at most twice TestCommandMenusKey's 120-frame poll limit.
                ["MenusKey"] = VerbSceneRequirement.RequiresGameLoaded,
                // SetVesselOrbit: RequiresFlight, it reads FlightGlobals' vessels and sets a
                // non-active vessel's orbit on rails. Default 60 s budget (single-phase).
                ["SetVesselOrbit"] = VerbSceneRequirement.RequiresFlight,
                // RaceCommand: RequiresGameLoaded, so a status waits out a scene still loading
                // the save whose race it reports. Default 60 s budget (single-phase).
                ["RaceCommand"] = VerbSceneRequirement.RequiresGameLoaded,
                // RaceSetup: the NewGame row, wrong scene included; its own budget (two scene loads).
                ["RaceSetup"] = VerbSceneRequirement.RequiresGameLoaded,
                // TrackingStationTerminate: valid in the Tracking Station only, which no kind
                // names, so the wrong scene is its typed REJECTED (tsterminate-wrong-scene).
                // Default 60 s budget: no scene change, at most about 120 polled frames.
                ["TrackingStationTerminate"] = VerbSceneRequirement.RequiresGameLoaded,
                // DifficultySettings: FLIGHT or the Space Center, refused typed elsewhere
                // (difficultysettings-wrong-scene). Default 60 s budget (a few frames of dialog).
                ["DifficultySettings"] = VerbSceneRequirement.RequiresGameLoaded,
                // TrackingStationWarpToSpawn: valid in the Tracking Station only, refused typed
                // elsewhere (tswarp-wrong-scene). Default 60 s budget: the button jumps the
                // clock in one step and changes no scene.
                ["TrackingStationWarpToSpawn"] = VerbSceneRequirement.RequiresGameLoaded,
                // The map-geometry pair: a map scene (FLIGHT or the Tracking Station); the
                // executor refuses FLIGHT with the map closed (map-view-closed). Default
                // budget: the dump waits one frame for its end-of-frame capture, and the
                // camera settles within a second or two of its stock lerp.
                ["DumpMapGeometry"] = VerbSceneRequirement.RequiresMapScene,
                ["MapCamera"] = VerbSceneRequirement.RequiresMapScene,
                // PartParitySweep: FLIGHT; the orbiting-host check is the executor's typed
                // REJECTED (no-active-vessel / host-not-orbiting), because the dispatch state
                // carries no vessel situation.
                ["PartParitySweep"] = VerbSceneRequirement.RequiresFlight,
            };

        /// <summary>
        /// Pure per-frame dispatch decision for the head command. Evaluation order
        /// (per the design's dispatch matrix): (1) journal-phase crash recovery for
        /// this id, (2) parse / verb-class rejects (no side effect), (3) the
        /// scene/state gate (safe point, batch running, per-verb scene precondition),
        /// (4) the LoadGame recording-active / load-in-flight guards. The pump only
        /// ever calls this on the strict-FIFO head command.
        /// </summary>
        internal static DispatchResult DecideDispatch(ParsedCommand parsed, DispatchState state)
        {
            // 1. Journal-phase crash recovery for this id. A leftover CLAIMED means we
            // claimed it then crashed mid-execution: do NOT re-execute. (EXECUTED /
            // DONE ids are filtered by the processed-set upstream and never reach live
            // dispatch; a fresh None id proceeds.)
            if (state.JournalPhase == JournalPhase.Claimed)
                return DispatchResult.Interrupted();

            // 2. Parse / verb-class rejects (terminal REJECTED, no side effect).
            if (!parsed.ParseOk)
                return DispatchResult.Reject(parsed.ParseError); // malformed / missing-id / missing-cmd

            TestCommandVerbClass verbClass = TestCommandVerbs.Classify(parsed.Verb);
            if (verbClass == TestCommandVerbClass.Reserved)
                return DispatchResult.Reject("not-implemented-v1");
            if (verbClass == TestCommandVerbClass.Unknown)
                return DispatchResult.Reject("unknown-command");

            // 3. Scene / state gate.
            // Safe point: never dispatch during LOADING, a scene transition, or the settle window.
            if (state.Scene == TestCommandScene.Loading || state.Transitioning || state.SettleCounter > 0)
                return DispatchResult.Defer("not-safe-point");
            // No command executes while an in-game test batch runs.
            if (state.BatchRunning)
                return DispatchResult.Defer(BatchRunningDeferReason);
            // While a far watch runs only FarWatch, the non-mutating verbs and a residual-name
            // SaveGame pass (H7), with EnterWatchMode's framing of the watched ghost: a refusal, not a
            // defer, so a wrong lane fails fast. A Mission Rewatch's far watch also lets RunTests and
            // MenusKey through.
            if (state.FarWatchActive
                && !TestCommandFarWatch.IsAllowedDuringFarWatch(parsed.Verb, Arg(parsed, "name"))
                && !(state.RewatchRunning && TestCommandFarWatch.IsAllowedDuringRewatch(parsed.Verb)))
                return DispatchResult.Reject(TestCommandFarWatch.FarWatchActiveReason);

            VerbSceneRequirement req = RequirementFor(parsed.Verb);
            if (req == VerbSceneRequirement.RequiresFlight && state.Scene != TestCommandScene.Flight)
            {
                // A verb in RejectOutsideFlightVerbs refuses at once; every other FLIGHT
                // verb keeps the bounded DEFER.
                return RejectsOutsideFlight(parsed.Verb)
                    ? DispatchResult.Reject(NotInFlightReason)
                    : DispatchResult.Defer(NotInFlightReason);
            }
            if (req == VerbSceneRequirement.RequiresGameLoaded && !state.SettingsPresent
                && !TestCommandUiSetup.NeedsNoGame(parsed.Verb, Arg(parsed, "op"), state.Scene))
                return DispatchResult.Defer("game-not-loaded");
            if (req == VerbSceneRequirement.RequiresWarpScene && !IsWarpScene(state.Scene))
                return DispatchResult.Defer(NotInWarpSceneReason);
            if (req == VerbSceneRequirement.RequiresVesselScene && !IsVesselScene(state.Scene))
                return DispatchResult.Defer(NotInVesselSceneReason);
            if (req == VerbSceneRequirement.RequiresVesselListScene && !IsVesselListScene(state.Scene))
                return DispatchResult.Defer(NotInVesselListSceneReason);
            if (req == VerbSceneRequirement.RequiresRewindScene && !IsRewindScene(state.Scene))
                return DispatchResult.Defer(NotInRewindSceneReason);
            if (req == VerbSceneRequirement.RequiresMapScene && !IsMapScene(state.Scene))
                return DispatchResult.Defer(NotInMapSceneReason);

            // 4. Per-verb extra guards (mirroring how the LoadGame guards live here).
            switch (parsed.Verb)
            {
                case "LoadGame":
                {
                    // Never silently discard an in-flight recording, and never overlap loads.
                    //
                    // RF-3/A1, THE ONE OPT-IN. `allowLiveRecorder=quickload` is the player's F9
                    // during an ordinary recording (only with playerLoad=true, only while no
                    // re-fly marker is live). `allowLiveRecorder=refly` lets the load
                    // past the recording-active guard, and ONLY when a re-fly session
                    // marker is live. That state - a reload on top of a running re-fly
                    // recorder - is a state ORDINARY PLAY reaches (F5/F9 mid re-fly; see
                    // ReFlyProvisionalBinding's "reachable from ordinary play (rewind,
                    // F5/F9, conclude without flying)"), and the seam could not reproduce
                    // it at all: stopping the recorder first changes what the experiment
                    // observes, because a load WITH a live recorder is the event the guard
                    // exists to describe.
                    //
                    // THE GUARD IS UNCHANGED FOR EVERY OTHER CALLER, in both directions.
                    // Without the arg, a live recorder still refuses. WITH the arg in a state
                    // it does not name, a live recorder still refuses with the SAME token -
                    // so it cannot become a habit that quietly erases the guard. And a
                    // mis-spelled value is REJECTED rather than ignored, so an opt-in that
                    // did not parse can never read as a load that was simply refused.
                    if (!TestCommandLoadGame.TryParseAllowLiveRecorder(
                            Arg(parsed, "allowLiveRecorder"), out LiveRecorderOptIn liveRecorderOptIn))
                        return DispatchResult.Reject(
                            TestCommandLoadGame.AllowLiveRecorderArgInvalidReason);
                    // playerLoad= (design-load-restores-the-save.md 4.1): parsed before the
                    // state terms, so a typo is an arg refusal on the first step and is never
                    // masked by recording-active / load-in-flight. It relaxes no guard.
                    if (!TestCommandLoadGame.TryParsePlayerLoad(
                            Arg(parsed, TestCommandLoadGame.PlayerLoadKey), out bool playerLoad))
                        return DispatchResult.Reject(
                            TestCommandLoadGame.PlayerLoadArgInvalidReason);
                    if (TestCommandLoadGame.DecideLiveRecorderOptIn(liveRecorderOptIn, playerLoad) != null)
                        return DispatchResult.Reject(
                            TestCommandLoadGame.AllowLiveRecorderNeedsPlayerLoadReason);
                    // backupFault= (pre-Parsek backup hold): the same fail-closed spelling
                    // check, before the state terms. It relaxes no guard.
                    if (!TestCommandLoadGame.TryParseBackupFault(
                            Arg(parsed, TestCommandLoadGame.BackupFaultKey), out _))
                        return DispatchResult.Reject(
                            TestCommandLoadGame.BackupFaultArgInvalidReason);
                    // loadFault= (the load-fault hold): the same fail-closed spelling check,
                    // then the main-menu term (only a load from the main menu is Cold, and only
                    // a Cold load reaches the phases). It relaxes no guard.
                    if (!TestCommandLoadGame.TryParseLoadFault(
                            Arg(parsed, TestCommandLoadGame.LoadFaultKey), out string loadFaultPhase))
                        return DispatchResult.Reject(
                            TestCommandLoadGame.LoadFaultArgInvalidReason);
                    string loadFaultSceneRefusal =
                        TestCommandLoadGame.DecideLoadFaultScene(loadFaultPhase, state.Scene);
                    if (loadFaultSceneRefusal != null)
                        return DispatchResult.Reject(loadFaultSceneRefusal);
                    // unscoredConfirm= (multiplayer R1-20): the same fail-closed spelling check.
                    if (!TestCommandRaceSetup.TryParseUnscoredConfirm(
                            Arg(parsed, TestCommandRaceSetup.UnscoredConfirmKey), out _))
                        return DispatchResult.Reject(
                            TestCommandLoadGame.UnscoredConfirmArgInvalidReason);
                    if (state.Recording
                        && !TestCommandLoadGame.AdmitsLiveRecorder(
                            liveRecorderOptIn, state.ActiveReFlyMarker))
                        return DispatchResult.Reject("recording-active");
                    if (state.LoadInFlight)
                        return DispatchResult.Reject("load-in-flight");
                    break;
                }

                case "InvokeRewind":
                    // reflyFault=: a bad spelling is an arg refusal, before the state terms.
                    if (!TestCommandInvokeRewind.TryParseFault(
                            Arg(parsed, TestCommandInvokeRewind.FaultKey), out _))
                        return DispatchResult.Reject(TestCommandInvokeRewind.FaultArgInvalidReason);
                    goto case "InvokeRewindToLaunch";
                // Rewind-to-Launch shares the guard triple EXACTLY, for the same three
                // reasons, even though it drives a different mechanism: the plain rewind
                // also reloads the scene and mutates the save (its supersede DROP walks the
                // same RecordingSupersedes list a merge journal would be mid-writing - see
                // InitiateRewind's own refusal), it must not overlap a LoadGame, and its
                // reload would silently discard a live recorder.
                case "InvokeRewindToLaunch":
                    // liveFlight=save: the player's click in mid-flight, which saves the flight first.
                    // It lifts recording-active and nothing else.
                    if (!TestCommandInvokeRewind.TryParseLiveFlight(
                            Arg(parsed, TestCommandInvokeRewind.LiveFlightKey), out bool saveLiveFlight))
                        return DispatchResult.Reject(TestCommandInvokeRewind.LiveFlightArgInvalidReason);
                    // A re-fly reloads the scene and mutates the save. Refuse when a re-fly
                    // merge journal is mid-finalize (racing the crash-recovery finisher), when
                    // a LoadGame is already mid-flight, or when a recorder is live (the reload
                    // would silently discard it; commit / discard first).
                    if (state.MergeJournalInFlight)
                        return DispatchResult.Reject("merge-journal-in-flight");
                    if (state.LoadInFlight)
                        return DispatchResult.Reject("load-in-flight");
                    if (state.Recording && !saveLiveFlight)
                        return DispatchResult.Reject("recording-active");
                    break;

                case "AnswerMergeDialog":
                    // Bounded wait: defer while there is nothing to answer AND no re-fly
                    // attempt to conclude. As soon as a live re-fly merge popup exists OR a
                    // re-fly session marker is present, execute (the verb drives the
                    // conclusion scene-exit itself when only the marker is present).
                    if (!state.ReFlyMergeDialogPresent && !state.ActiveReFlyMarker)
                        return DispatchResult.Defer("no-refly-dialog");
                    break;

                case "RecordingState":
                {
                    // A read, so no guard - EXCEPT the optional named-condition wait
                    // `awaitRecorderLive=refly` (S4.4): defer until a recorder is live AND
                    // a re-fly session marker is live, then read. The re-fly recorder
                    // starts asynchronously after InvokeRewind answers
                    // (RestoreActiveTreeFromPending from the re-fly scene's OnFlightReady),
                    // so a lane that needs it live cannot pad inert steps: too few race it,
                    // too many let it sample. The defer returns on the first frame the
                    // condition holds, and the budget bounds a recorder that never starts.
                    // A bad value refuses before any state is read, so a typo cannot read
                    // as a wait that happened to be satisfied.
                    bool awaitReFlyRecorder;
                    if (!TestCommandRecordingState.TryParseAwaitRecorderLive(
                            Arg(parsed, TestCommandRecordingState.AwaitRecorderLiveKey),
                            out awaitReFlyRecorder))
                        return DispatchResult.Reject(
                            TestCommandRecordingState.AwaitRecorderLiveArgInvalidReason);
                    if (TestCommandRecordingState.ShouldDeferForReFlyRecorder(
                            awaitReFlyRecorder, state.Recording, state.ActiveReFlyMarker))
                        return DispatchResult.Defer(
                            TestCommandRecordingState.ReFlyRecorderNotLiveDeferReason);
                    break;
                }

                case "KscAction":
                {
                    // AnyScene, but with a per-sub-action readiness sub-gate. The readiness bit
                    // splits by sub-action (M-B3 OQ1): research-node admits in CAREER OR
                    // SCIENCE_SANDBOX (R&D and node research are live in Science mode even
                    // though Funding is null), so it reads CareerPresent || RnDPresent; the
                    // other three (hire-kerbal / dismiss-kerbal / upgrade-facility) stay
                    // CAREER-only because their funds legs need Funding.Instance, which Science
                    // mode lacks. This widens the per-sub-action gate for research-node ALONE;
                    // the shared CareerPresent top-level bit is unchanged. upgrade-facility
                    // additionally needs the SPACECENTER scene (the funds debit lives on a
                    // SPACECENTER-scene SpaceCenterBuilding instance, not a headless singleton).
                    string action = Arg(parsed, "action");
                    bool ready = action == "research-node"
                        ? (state.CareerPresent || state.RnDPresent)
                        : state.CareerPresent;
                    if (!ready)
                        return DispatchResult.Defer("career-not-ready");
                    bool needsSpaceCenter = action == "upgrade-facility"
                        || action == "demolish-building" || action == "repair-facility"
                        || action == "activate-strategy" || action == "deactivate-strategy"
                        || action == "accept-contract"
                        || action == "decline-contract" || action == "cancel-contract"
                        || action == "sack-kerbal" || action == "press-strategy"
                        || action == "purchase-part" || action == "purchase-all"
                        || action == "purchase-upgrade";
                    // demolish-building also runs in FLIGHT, where the KSC buildings are live
                    // too: a collapse there fires the same OnKSCStructureCollapsing a crash
                    // into the building does (DestructibleBuilding.AddDamage -> Demolish), so
                    // a lane can make a recorded flight destroy a building (PADX-1 / PADX-2).
                    if (needsSpaceCenter && !state.AtSpaceCenter
                        && !IsKscActionAllowedInFlight(action, state.Scene))
                        return DispatchResult.Defer("not-at-space-center");
                    // The Administration building's screen owns the slot count stock checks.
                    if (action == "activate-strategy" && !state.StrategyAdministrationReady)
                        return DispatchResult.Defer(AdministrationNotReadyDeferReason);
                    // The building sub-actions act on DestructibleBuilding instances, whose
                    // collapse / repair completes on an animation after the stock call.
                    if ((action == "demolish-building" || action == "repair-facility")
                        && state.KscStructuresSettling)
                        return DispatchResult.Defer("structures-settling");
                    break;
                }

                case "EvaExit":
                    // A LoadGame scene reload mid-EVA would silently discard the spawn, so
                    // refuse (fail-fast, like InvokeRewind). Then defer while a Parsek split /
                    // branch is pending (the OnCrewOnEva skip path would silently swallow the
                    // branch) or while the FlightEVA singleton has not settled in yet.
                    if (state.LoadInFlight)
                        return DispatchResult.Reject("load-in-flight");
                    if (state.StructuralSplitPending)
                        return DispatchResult.Defer("split-pending");
                    if (!state.FlightEvaPresent)
                        return DispatchResult.Defer("flighteva-not-ready");
                    break;

                case "ExitToSpaceCenter":
                case "ExitToMainMenu":
                    // A scene exit mid-load would race the boot channel's own scene change,
                    // and a re-fly merge journal mid-finalize must not be raced by a driven
                    // transition (both mirror InvokeRewind's guards verbatim). NOTE the
                    // deliberate ABSENCE of a recording-active guard: exiting WITH a live
                    // recorder is the whole point - the exit is what finalizes the tree and
                    // reaches the auto-commit. Rejecting on Recording here would refuse the
                    // only case the verb exists for.
                    if (state.LoadInFlight)
                        return DispatchResult.Reject("load-in-flight");
                    if (state.MergeJournalInFlight)
                        return DispatchResult.Reject("merge-journal-in-flight");
                    break;

                case "SimulateStockSwitchClick":
                {
                    // The per-site scene sub-gate first, where step 3's scene gate would sit.
                    string sceneDefer = TestCommandSimulateSwitchClick.DecideDispatchScene(
                        Arg(parsed, "site"), state.Scene);
                    if (sceneDefer != null)
                        return DispatchResult.Defer(sceneDefer);
                    // Same pair as ExitToSpaceCenter, for the same two reasons: a vessel
                    // switch mid-load would race the boot channel's own scene change, and a
                    // re-fly merge journal mid-finalize must not be raced by a driven switch
                    // (an unloaded target's switch is itself a scene reload). NO
                    // recording-active guard, and deliberately so: a live recorder is the
                    // PRECONDITION for the switch-segment cases this verb exists to exercise,
                    // not a hazard. The dialog / scope refusals are executor-side and typed.
                    if (state.LoadInFlight)
                        return DispatchResult.Reject("load-in-flight");
                    if (state.MergeJournalInFlight)
                        return DispatchResult.Reject("merge-journal-in-flight");
                    break;
                }

                case "RealSpawn":
                case "Recover":
                case "TrackingStationRecover":
                case "KscMarkerRecover":
                // TrackingStationTerminate removes a vessel and saves persistent: the same pair.
                case "TrackingStationTerminate":
                // TrackingStationWarpToSpawn moves the clock and spawns a vessel: the same pair.
                case "TrackingStationWarpToSpawn":
                // CleanVessel recovers a vessel: never over a LoadGame's scene change or a
                // re-fly merge journal mid-finalize (a live Re-Fly session itself is fine).
                case "CleanVessel":
                // CheatTeleport writes a save and reloads the flight: never over a LoadGame's
                // scene change or a re-fly merge journal mid-finalize.
                case "CheatTeleport":
                // KrashPractice changes the scene through KRASH's own save and load.
                case "KrashPractice":
                // The Tracking Station route changes scene through stock's own save + load:
                // never over a LoadGame's scene change or a re-fly merge journal mid-finalize.
                case "GoToTrackingStation":
                case "LeaveTrackingStation":
                // ReFlyRevert's Discard and Retry each load a save and change scene, so it
                // takes the same pair: never over a LoadGame's own scene change, never over a
                // re-fly merge journal mid-finalize (the dialog also hides Discard then).
                case "ReFlyRevert":
                // RevertToLaunch reloads the flight from stock's post-init state: the same
                // pair, for the same two reasons.
                case "RevertToLaunch":
                    // The ExitToSpaceCenter pair, for its two reasons: Recover drives a
                    // scene exit (TrackingStationRecover two: into the Tracking Station and
                    // back; KscMarkerRecover a recovery plus stock's persistent save) and
                    // RealSpawn a time jump plus a vessel spawn, neither of
                    // which may race a LoadGame's scene change or a re-fly merge journal
                    // mid-finalize. No recording-active guard: a live recorder is the
                    // ordinary case (the product's own jump and recovery paths handle it).
                    if (state.LoadInFlight)
                        return DispatchResult.Reject("load-in-flight");
                    if (state.MergeJournalInFlight)
                        return DispatchResult.Reject("merge-journal-in-flight");
                    break;

                case "SealSlot":
                case "RouteCommand":
                case "StashSlot":
                    // The same pair ExitToSpaceCenter and SimulateStockSwitchClick carry,
                    // for reasons specific to these verbs (StashSlot takes SealSlot's
                    // reasons: it walks the same supersede list to the same tip, and the
                    // merge journal's Finalize flips that tip's MergeState). A re-fly merge journal
                    // mid-finalize is REWRITING the very RecordingSupersedes list a seal
                    // walks to find a slot's effective tip and a candidacy sweep walks to
                    // resolve a tree's recordings, and its RpReap phase races SealSlot's
                    // own RewindPointReaper call - so a driven seal must not overlap it.
                    // A LoadGame mid-flight would swap the stores out from under either
                    // verb between the gate read and the mutation.
                    //
                    // NO recording-active guard, deliberately: both verbs act on
                    // COMMITTED state, and the lane that needs them most runs with a
                    // recorder live (fly -> commit -> seal -> create). Rejecting on
                    // Recording would refuse the ordinary case.
                    //
                    // Evaluated load-first, matching the two rows above verbatim. Only
                    // the token a both-flags-true state reports depends on the order,
                    // and a family of guards that answers differently depending on
                    // which member you asked is a family nobody can reason about.
                    if (state.LoadInFlight)
                        return DispatchResult.Reject("load-in-flight");
                    if (state.MergeJournalInFlight)
                        return DispatchResult.Reject("merge-journal-in-flight");
                    break;

                case "ListHandles":
                    // ONE readiness defer, scoped to kind=chains alone: the chain set is
                    // derived in OnFlightReady, which runs after LoadGame has already
                    // answered, so a read before it would observe the previous instant.
                    // A defer, not a guard: it waits for the scene's own answer and the
                    // budget bounds a scene that never gets there. Every other family is
                    // untouched.
                    if (state.GhostChainsPending
                        && Arg(parsed, "kind") == TestCommandListHandles.ChainsKindToken)
                        return DispatchResult.Defer("ghost-chains-pending");
                    // Otherwise deliberately NO extra guards - the one read-only member of this
                    // block. It carries neither load-in-flight nor merge-journal-in-flight
                    // (the reason those exist is a mutation racing a store swap or a
                    // journal rewrite, and this verb performs none) and no
                    // recording-active guard (RecordingState and ExportRenderManifest
                    // carry none either). The worst a mid-load or mid-journal call can
                    // produce is a list that is true of the instant it was taken, which is
                    // all any observation ever promises. The case is spelled out rather
                    // than left to fall through so the absence reads as a decision.
                    break;

                case "WarpToUT":
                    // Stock's post-load physicsHold (Vessel.Load adds it, the unpack removes
                    // it about a second after OnFlightReady) locks TIMEWARP. A warp sent in
                    // that window used to be refused `warp-locked`, so every spec padded
                    // inert steps before it; waiting it out here is the bounded wait the
                    // hold actually is. A genuine lock (a modal dialog, any second holder)
                    // never matches and still refuses, and so does a hold that outlives
                    // PhysicsHoldDeferMaxSeconds. A 1x wait (maxRate=1) requests rung 0
                    // only, so no TIMEWARP lock - the hold included - can affect it: it
                    // executes at once.
                    if (TestCommandWarpToUT.IsOneXWaitArg(Arg(parsed, "maxRate")))
                        break;
                    if (TestCommandWarpToUT.ShouldDeferForPhysicsHold(
                            state.WarpPhysicsHoldOnly, state.WarpPhysicsHoldSeconds))
                        return DispatchResult.Defer(TestCommandWarpToUT.PhysicsHoldDeferReason);
                    break;

                case "FarWatch":
                    // A start inside the ship's post-load physics hold is refused by the
                    // controller (pending-physics-hold: the watch would keep the ship packed
                    // and stock's lock, warp included, set for the whole watch); the hold lifts
                    // at the unpack, so the head waits for it, bounded as WarpToUT's is.
                    if (TestCommandFarWatch.ShouldDeferStartForPhysicsHold(Arg(parsed, TestCommandFarWatch.OpKey),
                            state.FarWatchShipPhysicsHold, state.FarWatchShipPhysicsHoldSeconds))
                        return DispatchResult.Defer(TestCommandFarWatch.PhysicsHoldDeferReason);
                    break;

                case "EvaSeatBoard":
                    // The kerbal must be out on EVA (the preceding EvaExit's auto-switch
                    // settled) and that EVA's deferred branch must have landed, or the seat
                    // couple would race it.
                    if (state.StructuralSplitPending)
                        return DispatchResult.Defer("split-pending");
                    if (!state.ActiveVesselIsEva)
                        return DispatchResult.Defer("not-eva");
                    break;

                case "NewGame":
                case "RaceSetup":
                    // The new game replaces the loaded one, so it must not overlap a load
                    // still settling (the LoadGame guard, same token).
                    if (state.LoadInFlight)
                        return DispatchResult.Reject("load-in-flight");
                    break;

                case "EvaSeatLeave":
                    // A pending split would make the dismount's undock skip its own branch
                    // (OnVesselsUndocking logs a split skip on pendingSplitInProgress).
                    if (state.StructuralSplitPending)
                        return DispatchResult.Defer("split-pending");
                    break;

                // Alarms: a load replaces the list it writes, a merge journal saves it.
                case "Alarms":
                case "AlarmJump":
                    // SimulateStockSwitchClick's pair, for its reasons: a Jump is a vessel
                    // switch (an unloaded target's is a scene reload), so it must not race a
                    // LoadGame's scene change or a re-fly merge journal mid-finalize.
                    if (state.LoadInFlight)
                        return DispatchResult.Reject("load-in-flight");
                    if (state.MergeJournalInFlight)
                        return DispatchResult.Reject("merge-journal-in-flight");
                    break;

                case "PlantFlag":
                case "EvaBoard":
                case "EvaChuteDeploy":
                case "EvaGroundScience":
                case "PickUpFlag":
                case "EvaMove":
                    // All six act on the EVA kerbal, so defer while the preceding EvaExit's
                    // auto-switch is still settling (the active vessel is not yet the EVA one).
                    if (!state.ActiveVesselIsEva)
                        return DispatchResult.Defer("not-eva");
                    break;
            }

            // 5. Ready to execute.
            return DispatchResult.Execute();
        }

        /// <summary>Pure read of a percent-decoded command arg (null when absent), used
        /// by the KscAction sub-action sub-gate.</summary>
        private static string Arg(ParsedCommand parsed, string key)
            => parsed.Args != null && parsed.Args.TryGetValue(key, out string v) ? v : null;

        /// <summary>The scene/state requirement for an implemented verb.</summary>
        internal static VerbSceneRequirement RequirementFor(string verb)
        {
            return Preconditions.TryGetValue(verb, out VerbSceneRequirement req)
                ? req
                : VerbSceneRequirement.AnyScene;
        }

        /// <summary>Read-only view of the precondition table (for coverage tests).</summary>
        internal static IReadOnlyDictionary<string, VerbSceneRequirement> PreconditionTable => Preconditions;
    }

    /// <summary>
    /// Pure per-command deferral-budget model. A command that sits at the head of the
    /// queue in Defer longer than its budget is converted to a TIMEOUT terminal (with
    /// the last defer reason as msg) and the pump advances, so a never-satisfiable
    /// command never wedges the run. Budgets are wall-clock seconds measured from when
    /// the command first reached the head and began deferring.
    /// </summary>
    internal static class DeferralBudget
    {
        /// <summary>Ordinary scene-settle / game-loaded waits.</summary>
        internal const double DefaultSeconds = 60.0;

        /// <summary>A cold LoadGame + scene settle can take minutes on a large save.</summary>
        internal const double LoadGameSeconds = 300.0;

        /// <summary>StartRecording may wait for FLIGHT with an unpacked active vessel;
        /// sized to the scene-arrival wait rather than the fixed default. Chosen value
        /// (the design specifies "scene-wait budget" without a number); revisit when the
        /// scenario spec pins it.</summary>
        internal const double StartRecordingSceneWaitSeconds = 180.0;

        /// <summary>Fallback RunTests budget when the scenario spec supplies none. A full
        /// in-game batch can run minutes; chosen value pending the scenario's declared
        /// runtime budget (the authoritative source when provided).</summary>
        internal const double RunTestsFallbackSeconds = 600.0;

        /// <summary>InvokeRewind copies a quicksave, reloads the scene, and runs
        /// ConsumePostLoad; sized like LoadGame (M-C1, ~300 s).</summary>
        internal const double InvokeRewindSeconds = 300.0;

        /// <summary>InvokeRewindToLaunch copies the launch quicksave, pre-processes it
        /// (strip + lead-time windback), parses it through GamePersistence.LoadGame and
        /// reloads into SPACECENTER, where OnLoad runs the route reconcile + ledger recalc
        /// before the scene settles. Same shape and same size as
        /// <see cref="InvokeRewindSeconds"/> (~300 s): it is the same cold-save parse plus
        /// scene settle, just via a different entry point.</summary>
        internal const double InvokeRewindToLaunchSeconds = 300.0;

        /// <summary>AnswerMergeDialog may DRIVE the conclusion scene-exit that surfaces the
        /// pre-transition dialog, then hold the head through the post-answer scene settle.
        ///
        /// <para>60 s, MEASURED: over 859 collected harness runs (2026-09-10 to
        /// 2026-10-05) the OK steps were n=65, p50 3.3 s, p99 6.6 s, max 7.2 s, so the
        /// 4x-OK-max rule gives 29 s. The floor is the re-fly resume-settle fallback
        /// instead: <see cref="TestCommandMergeAnswer.ReFlyResumeSettleBudgetSeconds"/>
        /// (30 s) consumes the front of this budget before the driven exit and its scene
        /// settle, and must stay at most half of it (unit-guarded). Every non-OK outcome
        /// in the corpus (4 TIMEOUT no-refly-dialog, 2 ERROR answer-timeout) waited the
        /// full old 120 s budget and none was a slow success.</para></summary>
        internal const double AnswerMergeDialogSeconds = 60.0;

        /// <summary>TimeJump is synchronous but the spawn-queue settle + ledger recalc want a
        /// bound well under an infinite hang (M-C1, ~120 s).</summary>
        internal const double TimeJumpSeconds = 120.0;

        /// <summary>EvaExit (M-C2): dispatch defer (split-pending / scene settle) + spawn +
        /// auto-switch + optional ladder release + optional settleSeconds dwell.</summary>
        internal const double EvaExitSeconds = 120.0;

        /// <summary>PlantFlag (M-C2): not-eva defer + the F1 bounded-wait plant gate (landing
        /// settle) + heading acquire + animation + dialog answer.</summary>
        internal const double PlantFlagSeconds = 180.0;

        /// <summary>EvaBoard (M-C2): not-eva defer + board + vessel teardown + focus switch +
        /// board-merge quiescence + settle.</summary>
        internal const double EvaBoardSeconds = 120.0;

        /// <summary>EvaChuteDeploy (EVA-4): not-eva defer + the arm + the module's own
        /// canopy-open gate (never before 1.0 s post-unpack) + the OPTIONAL awaitDown
        /// descent to touchdown. The descent dominates: a kerbal under a full stock EVA
        /// canopy sinks at roughly 5-6 m/s, so a ~2 km opening altitude is ~350 s of real
        /// time at 1x. 420 s covers that with margin and still sits under the harness's
        /// 540 s deferred-step cap (hlib MAX_DEFERRED_STEP_BUDGET_SECONDS), which is why
        /// the scenario's EVA window is specified LOW rather than at apoapsis.</summary>
        internal const double EvaChuteDeploySeconds = 420.0;

        /// <summary>EvaMove: not-eva defer + the held input (at most 30 game seconds, at 1x)
        /// + up to three stow presses 30 polls apart + the settle. 90 s
        /// (<see cref="TestCommandEvaMove.BudgetSeconds"/>), unmeasured: the verb has not
        /// flown yet.</summary>
        internal const double EvaMoveSeconds = TestCommandEvaMove.BudgetSeconds;

        /// <summary>FarWatch: the drone build, the two hand-overs and the teardown's terrain
        /// wait (<see cref="TestCommandFarWatch.BudgetSeconds"/>), unmeasured: the verb has
        /// not flown yet.</summary>
        internal const double FarWatchSeconds = TestCommandFarWatch.BudgetSeconds;

        /// <summary>Rewatch: the return point, the rewind's load and the flight start (start),
        /// or the restore and the cold return (stop) (<see cref="TestCommandRewatch.BudgetSeconds"/>),
        /// unmeasured: the verb has not flown yet.</summary>
        internal const double RewatchSeconds = TestCommandRewatch.BudgetSeconds;

        /// <summary>CheatTeleport (confirm=1): the return save's write, the entry reload's flight
        /// start, stock's PostInit and the unpack wait (<see cref="TestCommandCheatTeleport.BudgetSeconds"/>),
        /// unmeasured: the verb has not flown yet.</summary>
        internal const double CheatTeleportSeconds = TestCommandCheatTeleport.BudgetSeconds;

        /// <summary>KrashPractice: KRASH's save and one or two scene loads
        /// (<see cref="TestCommandKrashPractice.BudgetSeconds"/>), unmeasured.</summary>
        internal const double KrashPracticeSeconds = TestCommandKrashPractice.BudgetSeconds;

        /// <summary>EvaGroundScience (coverage wave 10): not-eva defer + the place gate
        /// (kerbal landed and standing) + the preview build + the confirm presses and
        /// face-away re-turns + the ground vessel load, or the pick-up's retract animation +
        /// vessel kill, or one step move. Each action (step / take / place / pickup) is its
        /// OWN command, so this budget bounds one action, not a whole sequence.
        ///
        /// <para>60 s, MEASURED: over 859 collected harness runs (2026-09-10 to
        /// 2026-10-05) the OK steps were n=412, p50 0.9 s, p99 5.5 s, max 5.5 s (per
        /// action max: step 3.3, take 0.5, place 3.6, pickup 5.5). 4x the OK max is only
        /// 22 s, but the place ladder counts FRAMES, not seconds: eight re-turns of
        /// ReTurnFrames plus confirm re-arms plus SettleFrames is about 1,000 frames
        /// worst case, which fits 30 s only at 33 fps or better. 60 s keeps that worst
        /// case inside the budget down to about 17 fps (a dense scene on a slow
        /// machine). All 37
        /// timeouts in the corpus (27 step, 5 placement, 3 place-gate, 2 pickup) waited
        /// the full old 120 s budget, 4,440 s of wall time, and none was a slow
        /// success.</para></summary>
        internal const double EvaGroundScienceSeconds = 60.0;

        /// <summary>ExitToSpaceCenter (R12): the pre-exit persist + the FLIGHT teardown
        /// (tree finalize, dirty-sidecar force-write, background-recorder shutdown) + the
        /// KSC scene bootstrap, which RE-READS persistent.sfs from disk and runs
        /// ScenarioRunner.SetProtoModules -> ParsekScenario.OnLoad -> the pending-tree
        /// auto-commit, all before the scene settles. Sized for a driven scene exit and its
        /// settle (120 s) rather than like LoadGame (300 s), which additionally parses a
        /// cold save off disk.</summary>
        internal const double ExitToSpaceCenterSeconds = 120.0;

        /// <summary>ExitToMainMenu: the pre-exit save, the main-menu branch's commit and
        /// second save, the FLIGHT teardown and the main-menu bootstrap. A scene exit that
        /// re-reads no save: the ExitToSpaceCenter size (120 s).</summary>
        internal const double ExitToMainMenuSeconds = 120.0;

        /// <summary>StartLoopPlayback (player-workflow lane): the forward jump itself
        /// is an instantaneous <c>Planetarium.SetUniversalTime</c> set, exactly like
        /// TimeJump's, so it is sized identically (120 s) and for the same reason -
        /// the bound covers the spawn-queue settle + ledger recalc after the clock
        /// moves, well under an infinite hang. It is NOT sized like LoadGame: no save
        /// is parsed and no scene reloads.</summary>
        internal const double StartLoopPlaybackSeconds = 120.0;

        /// <summary>WarpToUT advances the clock by SIMULATING, so its wall-clock cost is
        /// whatever stock's clamps allow: above a body's rails altitude limit the ladder
        /// covers hours in seconds, but a vessel under drag inside the atmosphere is
        /// pinned to 1x and the span costs REAL time one-for-one.
        ///
        /// <para>540 s, which is the harness's own deferred-step ceiling
        /// (hlib MAX_DEFERRED_STEP_BUDGET_SECONDS), and the number is MEASURED rather
        /// than guessed. RF-12W's first reading run warped a re-flown Kerbal X half from
        /// the RewindPoint at UT 131.5: the ladder covered 270 game-seconds in 73 real
        /// seconds while the craft was above ~30 km, and then stock's own altitude ceiling
        /// dropped to rate index 0 with the craft still descending, so the remainder ran
        /// at 1x. An initial 300 s (InvokeRewind's size) could not cover that and the step
        /// would have ERRORed warp-timeout on a warp that was working exactly as
        /// designed.</para>
        ///
        /// <para>It is deliberately NOT sized like TimeJump (120 s): an epoch shift is
        /// instantaneous and only its spawn-queue settle is watched, while this verb waits
        /// on a clock that advances in real time whenever a clamp bites. The nearest
        /// sibling is EvaChuteDeploy (420 s), the other verb that holds the FIFO head
        /// through a real descent.</para></summary>
        internal const double WarpToUTSeconds = 540.0;

        /// <summary>GoToEditor: the building click's persist + the EDITOR scene load, then
        /// (with <c>craft=</c>) the craft browser's in-scene editor restart. Sized like
        /// ExitToSpaceCenter (120 s): a scene change that re-reads no save off disk.</summary>
        internal const double GoToEditorSeconds = 120.0;

        /// <summary>LaunchFromEditor: stock's pre-flight checks, the craft save and the
        /// FLIGHT bootstrap of a NEW vessel (part spawn, physics easing, every flight
        /// addon's Start). Longer than a KSC settle and shorter than LoadGame's cold save
        /// parse, so it takes StartRecording's scene-wait size (180 s).</summary>
        internal const double LaunchFromEditorSeconds = 180.0;

        /// <summary>RealSpawn: the row press runs <c>WarpToRecordingEnd</c>'s epoch-shift
        /// jump synchronously; the wait is the playback loop's spawn at the new UT (and its
        /// ledger recalc). Sized like TimeJump (120 s), the same jump plus spawn settle.</summary>
        internal const double RealSpawnSeconds = 120.0;

        /// <summary>Recover: stock's save + the Space Center load + the 8-frame delay before
        /// <c>VesselRetrieval.recoverVessels</c>. Sized like ExitToSpaceCenter (120 s), the
        /// same scene exit plus a few frames.</summary>
        internal const double RecoverSeconds = 120.0;

        /// <summary>TrackingStationRecover: two scene loads that re-read no save (Space
        /// Center -> Tracking Station and back) plus a few frames of selection, confirm and
        /// summary dismissal. Sized like Recover (120 s).</summary>
        internal const double TrackingStationRecoverSeconds = 120.0;

        /// <summary>GoToTrackingStation / LeaveTrackingStation: stock's persistent save and
        /// one scene load that re-reads no save off disk, plus a short control wait and the
        /// Tracking Station settle. Sized like ExitToSpaceCenter (120 s).</summary>
        internal const double TrackingStationRouteSeconds = 120.0;

        /// <summary>KscMarkerRecover: no scene load; the marker wait (180 frames) plus
        /// stock's one-frame recovery and a summary dismissal. The default size (60 s),
        /// named so the table states it.</summary>
        internal const double KscMarkerRecoverSeconds = 60.0;

        /// <summary>ReFlyRevert: the resume settle (up to 30 s), the stock menus, then the
        /// chosen button's outcome - Discard copies the rewind point's quicksave, parses it
        /// through GamePersistence.LoadGame and loads the Space Center or the editor (the
        /// InvokeRewindToLaunch shape), Retry reloads the flight (the InvokeRewind shape).
        /// Their size, 300 s.</summary>
        internal const double ReFlyRevertSeconds = 300.0;

        /// <summary>RevertToLaunch: stock's flight reload from the post-init state, a FLIGHT
        /// bootstrap that re-reads no save off disk (the LaunchFromEditor size).</summary>
        internal const double RevertToLaunchSeconds = 180.0;

        /// <summary>NewGame: the quit-to-main-menu save and the MAINMENU load, the old save's
        /// delete, stock's CreateNewGame (which writes persistent.sfs) and the Space Center
        /// bootstrap, which re-reads that file and runs every scenario module's OnLoad. Two
        /// scene loads and a save written then parsed: the LoadGame size (300 s).</summary>
        internal const double NewGameSeconds = 300.0;

        /// <summary>RaceSetup: <see cref="NewGameSeconds"/>' path, with the race's few small files
        /// and a second save write.</summary>
        internal const double RaceSetupSeconds = 300.0;

        /// <summary>PartParitySweep: one sweep step. The runner time-boxes itself to the
        /// step's <c>maxSeconds</c> (at most 480 s) and only starts a wave it expects to
        /// finish inside the box, so the step ends before this; the 60 s over the largest
        /// box covers the last wave's teardown (every ghost destroyed, every spawned vessel
        /// gone) and the case files' write. 540 s is the harness's deferred-step cap
        /// (hlib MAX_DEFERRED_STEP_BUDGET_SECONDS), the WarpToUT size.</summary>
        internal const double PartParitySweepSeconds = 540.0;

        /// <summary>SimulateStockSwitchClick: one budget per verb, so it is sized for the
        /// cross-scene sites. <c>site=ts</c> / <c>site=ksc</c> press a stock Fly that saves
        /// persistent and loads FLIGHT from it (a cold save parse plus the flight bootstrap:
        /// the LoadGame size, 300 s), then wait for Parsek's consume. The map site is
        /// single-phase, so for it the budget only bounds the not-in-flight DEFER.</summary>
        internal const double SimulateStockSwitchClickSeconds = 300.0;

        /// <summary>FrameProbe: arm, then sample one entry per frame for up to 3000 frames
        /// (<see cref="TestCommandFrameProbe.MaxFrames"/>). 300 s covers the largest window at
        /// 10 fps, the floor of a dense 243-ghost map scene on a slow machine
        /// (<see cref="TestCommandFrameProbe.BudgetSeconds"/>), unmeasured: the verb has not
        /// flown yet.</summary>
        internal const double FrameProbeSeconds = TestCommandFrameProbe.BudgetSeconds;

        /// <summary>
        /// The deferral budget (seconds) for <paramref name="verb"/>. For RunTests the
        /// scenario's declared runtime budget is authoritative when supplied via
        /// <paramref name="scenarioBudgetSeconds"/>; otherwise the fallback applies.
        /// </summary>
        internal static double BudgetSeconds(string verb, double? scenarioBudgetSeconds = null)
        {
            switch (verb)
            {
                case "LoadGame":
                    return LoadGameSeconds;
                case "StartRecording":
                    return StartRecordingSceneWaitSeconds;
                case "RunTests":
                    return scenarioBudgetSeconds ?? RunTestsFallbackSeconds;
                case "InvokeRewind":
                    return InvokeRewindSeconds;
                case "InvokeRewindToLaunch":
                    return InvokeRewindToLaunchSeconds;
                case "AnswerMergeDialog":
                    return AnswerMergeDialogSeconds;
                case "TimeJump":
                    return TimeJumpSeconds;
                case "EvaExit":
                    return EvaExitSeconds;
                case "PlantFlag":
                    return PlantFlagSeconds;
                case "EvaBoard":
                    return EvaBoardSeconds;
                case "EvaChuteDeploy":
                    return EvaChuteDeploySeconds;
                case "EvaMove":
                    return EvaMoveSeconds;
                case "FarWatch":
                    return FarWatchSeconds;
                case "Rewatch":
                    return RewatchSeconds;
                case "CheatTeleport":
                    return CheatTeleportSeconds;
                case "KrashPractice":
                    return KrashPracticeSeconds;
                case "EvaGroundScience":
                    return EvaGroundScienceSeconds;
                case "ExitToSpaceCenter":
                    return ExitToSpaceCenterSeconds;
                case "ExitToMainMenu":
                    return ExitToMainMenuSeconds;
                case "StartLoopPlayback":
                    return StartLoopPlaybackSeconds;
                case "WarpToUT":
                    return WarpToUTSeconds;
                case "GoToEditor":
                    return GoToEditorSeconds;
                case "LaunchFromEditor":
                    return LaunchFromEditorSeconds;
                case "RealSpawn":
                    return RealSpawnSeconds;
                case "Recover":
                    return RecoverSeconds;
                case "TrackingStationRecover":
                    return TrackingStationRecoverSeconds;
                case "GoToTrackingStation":
                case "LeaveTrackingStation":
                    return TrackingStationRouteSeconds;
                case "KscMarkerRecover":
                    return KscMarkerRecoverSeconds;
                case "ReFlyRevert":
                    return ReFlyRevertSeconds;
                case "RevertToLaunch":
                    return RevertToLaunchSeconds;
                case "NewGame":
                    return NewGameSeconds;
                case "RaceSetup":
                    return RaceSetupSeconds;
                case "PartParitySweep":
                    return PartParitySweepSeconds;
                case "SimulateStockSwitchClick":
                    return SimulateStockSwitchClickSeconds;
                case "FrameProbe":
                    return FrameProbeSeconds;
                // KscAction rides the default 60 s (career-ready / SPACECENTER wait; the
                // action itself is immediate). EnterWatchMode rides
                // it as well, deliberately: it IS two-phase, but its completion is a
                // camera-session read-back that lands within a frame or two of the call, so
                // the 60 s default bounds the not-in-flight defer AND a silently-refused
                // entry with room to spare. The GUI-census pair rides it for the same
                // reason: UiAction is two-phase in `open` / `rect`, whose whole wait is ONE
                // drawn frame, and CaptureScreenshot polls a PNG's size to a stable value -
                // either of which failing to land inside a minute means the game stopped
                // drawing, not that it is slow. DumpGuiTree rides it for the third form of
                // the same reason: its wait is one Repaint pass plus the LateUpdate that
                // flushes it, and the RECORDER gives the arm up on its own after 900
                // frames (GuiTreeRecorder.ArmTimeoutFrames, ~15 s at 60 fps), so the 60 s
                // budget is a backstop behind a shorter bound rather than the primary one.
                // A verb only needs a row here when its own wait can legitimately exceed
                // the default.
                default:
                    return DefaultSeconds;
            }
        }

        /// <summary>
        /// True when a command that first began deferring at
        /// <paramref name="firstDeferredAtSeconds"/> has, by
        /// <paramref name="nowSeconds"/>, exceeded <paramref name="budgetSeconds"/> and
        /// must be converted to a TIMEOUT terminal.
        /// </summary>
        internal static bool ShouldTimeout(double firstDeferredAtSeconds, double nowSeconds, double budgetSeconds)
        {
            return (nowSeconds - firstDeferredAtSeconds) >= budgetSeconds;
        }
    }
}
