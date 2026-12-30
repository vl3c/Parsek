using System.Collections.Generic;

namespace Parsek.TestCommands
{
    /// <summary>
    /// Classification of a command verb against the known-verb table.
    /// </summary>
    internal enum TestCommandVerbClass
    {
        /// <summary>A v1 verb this addon implements.</summary>
        Implemented,

        /// <summary>A recognized phase-3+ verb, not implemented in v1
        /// (REJECTED with <c>not-implemented-v1</c> so the orchestrator can probe
        /// capability rather than confuse it with a typo).</summary>
        Reserved,

        /// <summary>Not a known verb (REJECTED with <c>unknown-command</c>).</summary>
        Unknown,
    }

    /// <summary>
    /// Pure known-verb table for the ParsekTestCommands seam (M-A2). Verb match is
    /// case-sensitive and exact. Reserving the phase-3 names now keeps the wire
    /// envelope (id/cmd/args, percent-encoding, journal, verdicts) designed once so
    /// later commands slot in without a format break.
    /// </summary>
    internal static class TestCommandVerbs
    {
        // Implemented (v1 + M-C1 batch 1 + M-C1.1 follow-up + M-C2 EVA batch + EVA-4 + R12 + the arrival-validation lane + the player-workflow lane + M-A7 + the map-view pair + InvokeRewindToLaunch + the logistics pair + ListHandles + WarpToUT + the GUI-census pair + DumpGuiTree + StockScreen + the editor scene route + EvaGroundScience + SafeWriteCrash + SpinVessel + StashSlot + the D18 RealSpawn / Recover pair + TrackingStationRecover + KscMarkerRecover + ReFlyRevert + RenameVessel + PartAction / RevertToLaunch + DriveVessel + ReadVesselResources + CrewTransfer + CycleVessel + the EvaSeatBoard / EvaSeatLeave pair + AlarmJump + LaunchSiteProbe + NewGame + PickUpFlag + the map-geometry pair DumpMapGeometry / MapCamera + PartParitySweep + ExitToMainMenu + EvaMove + FarWatch + the Tracking Station route GoToTrackingStation / LeaveTrackingStation + MemoryProbe + PlaceBeside + Rewatch + CleanVessel + FrameProbe + CheatTeleport + MenusKey + SetVesselOrbit + TrackingStationTerminate + DifficultySettings + TrackingStationWarpToSpawn + KrashPractice + Alarms + RaceCommand + RaceSetup): 83 verbs (DeleteRecording removed 2026-09-26; the Gloops pair 2026-10-05). The NUMBER is prose and
        // the SET below is the authority - test_hlib's
        // test_the_implemented_verb_tuple_mirrors_the_c_sharp_initializer reads that
        // initializer out of this file and pins it against hlib.IMPLEMENTED_SEAM_VERBS as
        // an ordered list, and a sibling cell pins the length.
        // M-C1 promoted InvokeRewind, AnswerMergeDialog, TimeJump, and KscAction from
        // Reserved to Implemented (design-autotest-seam-verbs-c1.md). The M-C1.1 follow-up
        // added SaveGame (the M-B3 L2/R6 persist-before-reload dependency). M-C2 added the
        // EVA family EvaExit / EvaBoard / PlantFlag (design-autotest-eva-missions.md); like
        // SaveGame, none was ever in the reserved envelope, so they are NEW implemented verb
        // names (additive, not a promotion). The wire tokens for the promoted verbs are
        // byte-identical before and after; only the response changes (not-implemented-v1 ->
        // real). EVA-4 added EvaChuteDeploy (the kerbal personal parachute), additive in the
        // same way - never in the reserved envelope. R12 added ExitToSpaceCenter (the driven
        // FLIGHT -> SPACECENTER exit that reaches the pending-tree auto-commit), additive
        // too: the reserved envelope never carried a scene-transition verb, and a generic
        // LoadScene verb was rejected in favour of this narrow one (see
        // TestCommandExitToSpaceCenter). R12's OTHER half is an additive `scene=` ARG on the
        // existing LoadGame verb, which needs no table entry at all - that is exactly the
        // envelope-stability property the design's "readers ignore unknown keys" clause buys.
        // R12 ALSO PROMOTED SimulateStockSwitchClick out of the reserved list below (20 -> 21
        // implemented, 11 -> 10 reserved). That one IS a promotion in the strict sense the
        // comment above describes: the wire token is byte-identical before and after, and
        // only the response changes (REJECTED not-implemented-v1 -> a real terminal), so no
        // existing spec's bytes move. It is the first reserved name to be promoted since
        // M-C1.
        private static readonly HashSet<string> ImplementedVerbs = new HashSet<string>
        {
            "SetSetting",
            "StartRecording",
            "StopRecording",
            "CommitTree",
            "DiscardTree",
            "RecordingState",
            "RunTests",
            "LoadGame",
            "MissionMark",
            "FlushAndQuit",
            "InvokeRewind",
            "AnswerMergeDialog",
            "TimeJump",
            "KscAction",
            "SaveGame",
            "EvaExit",
            "EvaBoard",
            "PlantFlag",
            "EvaChuteDeploy",
            "ExitToSpaceCenter",
            "SimulateStockSwitchClick",
            "MissionConfig",
            // The player-workflow lane promoted the THIRD and FOURTH reserved names,
            // same strict shape as the two before them (wire token byte-identical,
            // only the response changes). Together they close the flight-scene half
            // of the player loop that MissionConfig only armed: StartLoopPlayback is
            // the Missions window's "Warp to..." button (fast-forward to the looped
            // mission's next faithful departure through
            // MissionLoopUnitBuilder -> ComputeNextRelaunchUT -> FastForwardToEventUT),
            // and EnterWatchMode is the "Watch" button (point the flight camera at a
            // replaying ghost, with the entry VERIFIED by read-back because the
            // underlying call is a silent-failing toggle).
            "StartLoopPlayback",
            "EnterWatchMode",
            // M-A7 (render composition manifest). ADDITIVE, like SaveGame and the EVA
            // family: the reserved envelope never carried an export verb. It flushes the
            // armed RenderCompositionRecorder's accumulation to the KSP root and reports
            // the record counts, so a lane can take a manifest at a chosen instant instead
            // of waiting for the scene-exit / teardown auto-flush. Read-only with respect
            // to the game world - the only side effect is the manifest file.
            "ExportRenderManifest",
            // The map-view pair. ADDITIVE (the reserved envelope never carried a
            // camera / scene-presentation verb), and the reason they exist is a
            // MEASURED instrument gap rather than a wish: everything Parsek draws on
            // the map surface is gated on the map being OPEN, and no seam verb ever
            // opened it. GhostTrajectoryPolylineRenderer.Driver.LateUpdate's second
            // statement is `if (!MapView.MapIsEnabled) return;`, so on every render-
            // composition lane flown to date the ownership-PUBLISH half of the pipeline
            // never ran once while the INTENT half ran every frame - see
            // RC-OWN-DRAW-HALF-IS-MAP-GATED in todo-and-known-bugs.md. ExitMapView is
            // the mirror, so a lane that opens the map can close it again before
            // flight-scene steps that behave differently under the overlay.
            "EnterMapView",
            "ExitMapView",
            // Rewind-to-Launch. ADDITIVE (27 -> 28 implemented, reserved unchanged at 7),
            // like SaveGame, the EVA family, ExitToSpaceCenter, ExportRenderManifest and
            // the map-view pair: the reserved envelope never carried a rewind-to-launch
            // verb. It is emphatically NOT a second spelling of InvokeRewind - that verb
            // drives the Re-Fly / Rewind-to-Separation system (RewindPoint + ChildSlot ->
            // RewindInvoker.StartInvoke -> a ReFlySessionMarker and a merge journal), while
            // this one drives the Recordings-table "R" button
            // (RewindLauncher.InitiateRewind: reload the parsek_rw_* launch quicksave, no
            // RewindPoint, no marker, no journal, no supersede write). Two mechanisms, two
            // verbs; folding them into one would make the wire token ambiguous about which
            // half of the timeline machinery a spec exercised.
            "InvokeRewindToLaunch",
            // The logistics pair: the FIFTH and SIXTH strict promotions out of the
            // reserved list below (28 -> 30 implemented, 7 -> 5 reserved), same shape as
            // the four before them - the wire token is byte-identical, only the response
            // changes. Together they close THE wall in front of every route lane: no
            // driven run could create or operate a supply route, so every committed
            // route fixture in the suite is a HARVEST of a hand-flown session.
            // SealSlot is the Unfinished Flights per-row Seal button
            // (UnfinishedFlightSealHandler.TrySeal); RouteCommand is the
            // Logistics window's Create Route button (through the shared
            // RouteCreationService funnel) plus the three row operations
            // (RouteOrchestrator.TrySendOneCycleNow / TryPause / TryActivate).
            "SealSlot",
            "RouteCommand",
            // (DeleteRecording, the Recordings-table per-row delete, was here from
            // 2026-09-02 to 2026-09-26. It was removed with the table's delete button by
            // the ruling that recordings are never player-deletable; the KSC reindex it
            // drove stays pinned headlessly by CommittedListNotificationTests.)
            // ListHandles. ADDITIVE (31 -> 32 implemented, reserved unchanged at 5), the
            // ExportRenderManifest shape: an OBSERVATION verb that was never in the
            // reserved envelope and is read-only with respect to the game world. It
            // enumerates ONE handle family per call (kind=rewindpoints|committed|active)
            // so a spec can name a live object it could not have known in advance - every
            // id a run would act on is a fresh Guid (rewind points, recordings, trees) or
            // a launch-assigned persistentId (vessels). Deliberately a NEW verb rather
            // than a wider RecordingState: that payload is a four-field snapshot eleven
            // committed lanes and the R1 mission machine read by exact key, so widening it
            // would put an unbounded list on every one of those lines and every one of
            // those readers. A REQUIRED kind= keeps each family on its own bounded line
            // and leaves the four-field payload byte-identical.
            "ListHandles",
            // WarpToUT. ADDITIVE (32 -> 33 implemented, reserved unchanged at 5), the
            // ExportRenderManifest / ListHandles shape: the reserved envelope never
            // carried a warp verb. It is emphatically NOT a second spelling of TimeJump,
            // and the difference is the whole reason it exists. TimeJump is an EPOCH
            // SHIFT (TimeJumpManager.ExecuteJump stops warp and moves the clock instantly
            // with frozen relative positions), so the clock advances and the vessel does
            // not travel. WarpToUT drives the stock rails rate ladder (TimeWarp.SetRate),
            // so the world SIMULATES forward: a descending vessel really re-enters and
            // really impacts. RF-12's reading run measured that gap and filed it as
            // RF12-NO-SEAM-PATH-CONCLUDES-A-REFLY-IN-FLIGHT - no seam path could conclude
            // a re-fly in flight, because the only clock verb did not move the vessel.
            // Folding the two into one verb would make the wire token ambiguous about
            // which of the two clock mechanisms a spec exercised, exactly the argument
            // that kept InvokeRewindToLaunch separate from InvokeRewind.
            // Args: ut= [maxRate=] [ladder=phys] [detach=true]. detach=true answers OK once
            // the first ladder step is applied and keeps warping from the addon's Update, so
            // later steps (a PartAction press, a tank read) run DURING the warp; it drops to
            // 1x at its target, a later WarpToUT takes it over, and a clock-moving verb or a
            // scene change ends it at 1x.
            "WarpToUT",
            // The GUI-census pair. ADDITIVE (33 -> 35 implemented, reserved unchanged
            // at 5): the reserved envelope never carried a screenshot or a UI-driving
            // verb, so neither is a promotion. They exist because a GUI review has no
            // evidence surface at all: the harness already harvests the instance's
            // Screenshots/ dir into results/<runId>_shots/ and the V3 contact sheet
            // already renders whatever it finds, but nothing ever WROTE a file there
            // (the only screenshot path in the game is the player's F1 key), and every
            // Parsek window's open flag is only ever written by a player click - so an
            // unattended run draws no window and photographs nothing.
            //   CaptureScreenshot label=<name> [superSize=1-4] takes one PNG into the
            //     harvested directory. TWO-PHASE, because ScreenCapture.CaptureScreenshot
            //     returns before Unity has written the file: the head is held until the
            //     file exists at a stable size, which is what makes the NEXT step
            //     ordered after the capture. Rides the 60 s default budget (the
            //     EnterWatchMode shape) - a capture that has not landed in a minute is
            //     broken, not slow.
            //   UiAction op=<open|close|tab|complexity|rect|describe> drives the
            //     EXISTING internal state (IsOpen, the tab fields,
            //     the production Basic/Advanced interface-mode setter) and adds no
            //     player-facing surface.
            //     TWO OF ITS SIX OPS ARE TWO-PHASE - `open` and `rect` - and neither is
            //     optionally so: a window can force-close itself on its FIRST draw (Real
            //     Spawn Control does, with nothing in range), and a GUILayout window's
            //     rect is only resolved during the draw. Both hold the head for one drawn
            //     frame and then read back; before that frame a read-back compares the
            //     field with the value just written to it and proves nothing.
            //     `close` / `tab` / `describe` stay single-phase, and so does
            //     `complexity`, which only LOOKS deferred: the production setter queues
            //     the draw-visible value and the applier then calls the production
            //     Update-latch, which is legitimate because the pump itself runs in
            //     Update.
            "CaptureScreenshot",
            "UiAction",
            // DumpGuiTree. ADDITIVE (35 -> 36 implemented, reserved unchanged at 5): the
            // reserved envelope never carried a UI-introspection verb. It is the THIRD
            // member of the census family and it closes the half a picture cannot carry:
            // an IMGUI window has no retained widget tree, no GameObject hierarchy and no
            // accessibility surface, so a screenshot cannot say which rows a filter left
            // visible, which control was disabled, what nests inside what or which tooltip
            // a control published. GuiTreeRecorder records exactly that for ONE Repaint
            // pass and writes it as `Screenshots/<label>.gui.json`, which
            // hlib.ARTIFACT_SHOTS_SUFFIXES harvests alongside the PNGs.
            //   TWO-PHASE, and not optionally: arming only asks for the NEXT Repaint pass,
            //   which the recorder then assembles and writes from the following
            //   LateUpdate. A single-phase OK would claim a file that does not exist yet,
            //   and the next step would race the write while CHANGING the very UI the
            //   pending capture is about to record.
            //   Rides the 60 s default budget (the CaptureScreenshot shape) behind the
            //   recorder's own shorter 900-frame give-up.
            //   It is NOT a second spelling of CaptureScreenshot: one produces pixels and
            //   the other structure, they are driven as a PAIR under one label, and a
            //   census reader needs to know which artefact a step produced.
            "DumpGuiTree",
            // StockScreen. ADDITIVE (38 -> 39 implemented, reserved unchanged at 5): the GUI
            // census's route onto the STOCK screens Parsek annotates, which no Parsek window
            // op can reach. Mutating for the latch (it opens screens, loads the VAB and
            // saves before the editor load the way the VAB building itself does).
            "StockScreen",
            // The editor scene route. ADDITIVE (39 -> 41 implemented, reserved unchanged at
            // 5): the reserved envelope never carried a scene-route verb, and neither is a
            // promotion. They exist because DecideLoadRoute reaches only FLIGHT,
            // SPACECENTER and TRACKSTATION, so no run could stand in the VAB / SPH or
            // launch from there - the Space Center -> editor -> launch transition a
            // player makes most often (D14 scene-editor). NOT a generic LoadScene (the
            // ExitToSpaceCenter argument): each drives ONE stock click - the building's
            // OnLeftClick (plus the craft browser's load), and the editor's Launch button -
            // and refuses up front the modals those clicks can raise.
            // StockScreen's `screen=editor act=open` also reaches the VAB, but it is a
            // CAREER-only census verb that skips the building click; these two are the
            // mode-agnostic player route.
            // BOTH TWO-PHASE: a scene change is only a claim once it has settled.
            "GoToEditor",
            "LaunchFromEditor",
            // EvaGroundScience. ADDITIVE (41 -> 42 implemented, reserved unchanged at 5),
            // the EVA-family shape: the reserved envelope never carried an inventory verb.
            // action=place drives the inventory slot click (DeployInventoryItem) plus one
            // frame of the EVA jump key stock confirms a placement with; action=pickup
            // invokes the ground part's own Pick Up KSPEvent. Stock fires the
            // onGroundSciencePartDeployed / Removed events the recorder hooks; the seam
            // fires none. Two-phase (the preview, the new vessel's load, the retract).
            "EvaGroundScience",
            // SafeWriteCrash. ADDITIVE (42 -> 43 implemented, reserved unchanged at 5): the
            // D16 `safe-write` fault injection, a crash after FileIOUtils wrote <path>.tmp and
            // before the swap, inside one boot (phase=arm / coldreload / probe; contract on
            // TestCommandSafeWriteCrash). NOT a promotion of CrashAfterJournalPhase, which
            // names a merge-journal phase, not a file write, and stays reserved.
            "SafeWriteCrash",
            // SpinVessel. ADDITIVE (43 -> 44 implemented, reserved unchanged at 5): the D17
            // `persistent-rotation` host. Sets the active unpacked vessel spinning about its
            // roll axis (SAS off first) so a lane can put a rotating vessel on rails; contract
            // on TestCommandSpinVessel. Single-phase on the default budget.
            "SpinVessel",
            // StashSlot. The SEVENTH strict promotion out of the reserved list below (43 ->
            // 44 implemented, 5 -> 4 reserved): the wire token is byte-identical, only the
            // response changes. It opens a stable separation leaf the default
            // Unfinished Flights predicate excluded (UnfinishedFlightStashHandler.TryStash), so
            // its rewind point stays; the player's Stash button is gone. Its first consumer is the live re-fly of a focus slot whose original flight went EVA
            // and re-boarded (RF-20): that slot ends Orbiting, so it is never an Unfinished
            // Flight until it is stashed. Single-phase on the default budget.
            "StashSlot",
            // The D18 player-action pair. ADDITIVE (44 -> 46 implemented, reserved unchanged
            // at 4): the reserved envelope never carried a spawn or a recovery verb, so
            // neither is a promotion. They exist because every D18 cell where the PLAYER acts
            // on a ghost chain had no driven subject (todo
            // D18-REALSPAWN-RECOVER-SEAM-VERB-PAIR). Contracts on TestCommandRealSpawn /
            // TestCommandRecover; both TWO-PHASE, RequiresFlight, 120 s.
            //   RealSpawn rec=<id> presses the Real Spawn Control row's "Warp" (Ready) for
            //     one recording through the button's own click body (ExecuteRowWarp ->
            //     WarpToRecordingEnd) and answers the spawned vessel's pid once the
            //     playback loop has spawned it. It is NOT a second spelling of
            //     UiAction op=warp: that op presses whichever row sorts first and answers at
            //     the press, this one addresses a recording and answers the spawn.
            //   Recover pid=<pid> invokes the flight scene's stock Recover button for the
            //     active vessel (AltimeterSliderButtons.vesselRecoveryButton.onClick), so
            //     stock fires OnVesselRecoveryRequested, saves, loads the Space Center and
            //     fires onVesselRecovered, exactly as for a player.
            "RealSpawn",
            "Recover",
            // ADDITIVE (46 -> 47 implemented, reserved unchanged at 4): the Tracking
            // Station half of the recovery a player can make. Recover presses the flight
            // scene's button, which only ever recovers the ACTIVE vessel; this verb, issued
            // at the Space Center, clicks the Tracking Station building, selects the vessel
            // (SpaceTracking.SetVessel), presses RecoverButton, answers stock's "Recover
            // Vessel" confirm through its own button, closes the recovery summary and
            // presses Leave. Contract on TestCommandTrackingStationRecover; TWO-PHASE,
            // RequiresGameLoaded, 120 s.
            "TrackingStationRecover",
            // ADDITIVE (47 -> 48 implemented, reserved unchanged at 4): the third
            // recovery a player can make, without leaving the Space Center: the vessel's
            // KSCVesselMarker, opened and its Recover pressed (stock recovers one frame
            // later, no confirm, no scene change). Contract on TestCommandKscMarkerRecover;
            // TWO-PHASE, RequiresGameLoaded, 60 s.
            "KscMarkerRecover",
            // ADDITIVE (46 -> 47 implemented, reserved unchanged at 4): the Esc menu's
            // Revert during a live Re-Fly session. Opens the stock pause menu, presses Revert
            // Flight and the stock Revert to Launch / Revert to VAB / SPH option (whose
            // FlightDriver call RevertInterceptor's prefix blocks), then presses the chosen
            // button of Parsek's Re-Fly revert dialog. Contract on TestCommandReFlyRevert;
            // TWO-PHASE, RequiresGameLoaded, 300 s.
            "ReFlyRevert",
            // ADDITIVE (47 -> 48 implemented, reserved unchanged at 4): a player's accept in
            // the stock rename dialog for one live vessel (vessel names, design
            // design-vessel-and-mission-names.md 15.3). It invokes the private
            // Vessel.onVesselRenameAccept(string, VesselType) by reflection with the vessel's
            // own type, so Parsek's Harmony capture pair records the decision exactly as for
            // a player. Contract on TestCommandRenameVessel; SINGLE-PHASE, RequiresFlight,
            // default budget. State-mutating (it renames a live vessel and records a decision).
            // Since 2026-10-12 it also runs in the Tracking Station (RequiresVesselScene), on an
            // unloaded vessel, the TS vessel-info header's rename. With rec= it renames a
            // ghost through stock's own UI (focus, the Vessel Info header's double-click, the
            // dialog's type button, name field and Accept): TWO-PHASE, same default budget, no
            // verb-count change.
            "RenameVessel",
            // ADDITIVE (48 -> 50 implemented, reserved unchanged at 4): the two stock controls
            // the remaining vessel-name claims need (design-vessel-and-mission-names.md 15.3).
            //   PartAction button=undock|decouple|controlfrom|deploy|retract|startconverter|
            //     stopconverter|experiment|labprocess|labtransmit|inspect|radiatoron|radiatoroff
            //     (later also activate|explode|chute|runtest|transfer|servomax|servomin|rotoron|rotoroff|rotorbrake|
            //     breakpanel|breakwheel|takedata|collectall|takeall|wildbluetransmit|menu event=<event name>)
            //     [part=] [converter=] [all=true] [pid=] presses one button of one part's stock
            //     right-click menu (all=true: every candidate)
            //     (ModuleDockingNode.Undock, ModuleDecouplerBase.Decouple,
            //     ModuleCommand.MakeReference, the ISRU / lab module events, ModuleActiveRadiator
            //     Activate / Shutdown) through its BaseEvent, on a packed (on-rails) vessel as on
            //     an unpacked one; labprocess is the results dialog's lab button, inspect presses
            //     nothing. Contract on TestCommandPartAction; SINGLE-PHASE, RequiresFlight,
            //     default budget.
            //   RevertToLaunch is stock's Revert to Launch OUTSIDE a Re-Fly (ReFlyRevert owns
            //     the in-session one): FlightDriver.RevertToLaunch(), answered once the new
            //     flight settles. Contract on TestCommandRevertToLaunch; TWO-PHASE,
            //     RequiresFlight, 180 s.
            "PartAction",
            "RevertToLaunch",
            // DriveVessel. ADDITIVE (50 -> 51 implemented, reserved unchanged at 4): the D4
            // `hysteresis` host. Drives the active LANDED / SPLASHED vessel on its own wheel
            // motors (a Vessel.OnFlyByWire wheelThrottle) for a span of game time, so a lane
            // has a vessel that really moves on the surface past the 3.0 s
            // SurfaceStationary <-> SurfaceMobile debounce while a recording is live.
            // Contract on TestCommandDriveVessel; TWO-PHASE, RequiresFlight, default budget.
            // State-mutating (it moves a live vessel).
            "DriveVessel",
            // ReadVesselResources. ADDITIVE (51 -> 52 implemented, reserved unchanged at 4): what is
            // actually in the tanks of one or more live vessels (todo
            // HARNESS-VERBS-FOR-TIMELINE-OPS, roadmap TC-1), with an optional summed expectation
            // (the conservation check) and an optional comparison with each recording's end
            // snapshot. Contract on TestCommandReadVesselResources; SINGLE-PHASE,
            // RequiresVesselListScene, default budget. Read-only (NonMutatingVerbs).
            "ReadVesselResources",
            // CrewTransfer. ADDITIVE (52 -> 53 implemented, reserved unchanged at 4): a
            // player's stock crew transfer between two crewed parts of the active vessel (two
            // pods of a docked pair), the move the crew-across-vessels lanes record before an
            // undock. Contract on TestCommandCrewTransfer; TWO-PHASE, RequiresFlight, default
            // budget. State-mutating (it moves a kerbal between parts).
            "CrewTransfer",
            // CycleVessel. ADDITIVE (53 -> 54 implemented, reserved unchanged at 4): one press of
            // stock's [ / ] vessel cycle keys, the GC-4 hole (a ghost map marker inside physics
            // range is a loaded vessel, and stock's cycle switched to it). No seam can press a
            // key, so it runs the cycle Prefix's own body after its key read
            // (VesselCycleReFlySwitchPatch.RunCycle). Contract on TestCommandCycleVessel;
            // SINGLE-PHASE, RequiresFlight, default budget. State-mutating (it switches the
            // active vessel).
            "CycleVessel",
            // EvaSeatBoard / EvaSeatLeave. ADDITIVE (54 -> 56 implemented, reserved unchanged at
            // 4): the active EVA kerbal takes the nearest free external command seat, and the
            // seated kerbal leaves it, through stock's own KerbalEVA.BoardSeat / OnDeboardSeat
            // (owner ruling 2026-10-24: a kerbal leaving a seat is an EVA, never an Undock).
            // Contract on TestCommandEvaSeat; TWO-PHASE, RequiresFlight, default budget.
            // State-mutating (they couple and undock a kerbal's part).
            "EvaSeatBoard",
            "EvaSeatLeave",
            // AlarmJump. ADDITIVE (56 -> 57 implemented, reserved unchanged at 4): a stock
            // Alarm Clock alarm bound to a named vessel fires its stock message dialog and the
            // dialog's Jump is pressed through stock's own OnJump (GC-13: the Jump bypassed
            // every Parsek switch rule). Contract on TestCommandAlarmJump; SINGLE-PHASE,
            // RequiresFlight, default budget. State-mutating (a Jump may switch the active
            // vessel).
            "AlarmJump",
            // LaunchSiteProbe. ADDITIVE (57 -> 58 implemented, reserved unchanged at 4): presses
            // Launch on an OBSTRUCTED launch site (the editor's Launch button, or the Space
            // Center picker's), reads stock's launch-site-clear dialog, presses its abort or
            // proceed button through the button's own callback and reports the result (lane
            // LS-1, GC-9). Contract on TestCommandLaunchSiteProbe; TWO-PHASE,
            // RequiresGameLoaded (EDITOR or SPACECENTER, refused elsewhere), default budget.
            // State-mutating (its proceed press is stock's Recover-and-launch).
            "LaunchSiteProbe",
            // NewGame. ADDITIVE (58 -> 59 implemented, reserved unchanged at 4): the scripted
            // campaign program's CS-0 host, a GENUINE stock new game (mode, difficulty preset)
            // under the loaded save's name, made through the player's path: the Space Center's
            // quit to the main menu, then stock's own new-game calls
            // (GamePersistence.CreateNewGame, onGameNewStart, Game.Start). NOT a LoadGame
            // spelling: LoadGame realises an existing .sfs, this creates one. Contract on
            // TestCommandNewGame; TWO-PHASE, RequiresGameLoaded (Space Center only, the wrong
            // scene its own typed REJECTED), 300 s. State-mutating (it replaces the save).
            "NewGame",
            // PickUpFlag. ADDITIVE (59 -> 60 implemented, reserved unchanged at 4): the active
            // EVA kerbal takes down the nearest real flag through stock's own FlagSite.PickUp,
            // so Parsek's flag pick-up capture (SegmentEventType.FlagPickedUp) runs as for a
            // player. Contract on TestCommandPickUpFlag; TWO-PHASE, RequiresFlight (the
            // not-eva defer PlantFlag / EvaBoard use), default budget. State-mutating (it
            // removes a flag vessel and gives the kerbal the flag back).
            "PickUpFlag",
            // The map-geometry pair. ADDITIVE (60 -> 62 implemented, reserved unchanged at 4).
            // DumpMapGeometry writes the geometry the map drew in one frame (bodies, ghost
            // icons and lines) as <label>.map.json beside the screenshots;
            // MapCamera frames the map camera by value (focus body, pitch, heading,
            // distance) so a picture and its dump are reproducible. Contracts on
            // TestCommandDumpMapGeometry / TestCommandMapCamera and
            // docs/dev/design-map-geometry-dump.md; both TWO-PHASE, RequiresMapScene
            // (FLIGHT with the map open, or the Tracking Station), default budget.
            // DumpMapGeometry is non-mutating (NonMutatingVerbs); MapCamera moves the live
            // map camera, so it is not.
            "DumpMapGeometry",
            "MapCamera",
            // PartParitySweep. ADDITIVE (62 -> 63 implemented, reserved unchanged at 4): the
            // part ghost parity tool's capture step (docs/dev/design-part-ghost-parity.md
            // section 7). Spawns real one-part vessels co-orbital with the active vessel,
            // builds each one's ghost, photographs both side by side and removes them, then
            // writes the case files under <KSP root>/parsek-partparity/<label>/. Contract on
            // TestCommandPartParitySweep / PartParitySweepCompletion; TWO-PHASE,
            // RequiresFlight (an orbiting active vessel, the executor's typed REJECTED),
            // 540 s (a step time-boxes itself to maxSeconds <= 480). State-mutating (it spawns
            // and removes vessels), so absent from NonMutatingVerbs.
            "PartParitySweep",
            // ExitToMainMenu. ADDITIVE (63 -> 64 implemented, reserved unchanged at 4): the
            // flight Esc-menu Quit to Main Menu (stock saveAndExit(MAINMENU): confirm-exit,
            // save, load), the subject of the prefix's main-menu branch, which commits a live
            // or pending tree without the dialog under auto-merge. NOT a destination arg on
            // ExitToSpaceCenter: the game unloads here, so the completion and what a lane can
            // read afterwards (only a LoadGame back) differ. Contract on
            // TestCommandExitToMainMenu; TWO-PHASE, RequiresFlight, 120 s. State-mutating.
            "ExitToMainMenu",
            // EvaMove. ADDITIVE (64 -> 65 implemented, reserved unchanged at 4): the active
            // EVA kerbal driven by jetpack or on foot with the player's own movement input
            // (EvaMoveInputPatch feeds the fields the stock EVA keys write) for a set number of
            // game seconds, so the recorder captures a live jetpack flight or walk. Contract on
            // TestCommandEvaMove; TWO-PHASE, RequiresFlight (the not-eva defer PlantFlag /
            // EvaBoard use), 90 s. State-mutating (it moves the kerbal and burns propellant).
            "EvaMove",
            // FarWatch. ADDITIVE (65 -> 66 implemented, reserved unchanged at 4): the far
            // watch (camera drone) start / stop / status. Contract on TestCommandFarWatch;
            // TWO-PHASE for start and stop, RequiresFlight, 120 s. State-mutating (it builds
            // and removes a vessel and switches the active vessel).
            "FarWatch",
            // The Tracking Station route. ADDITIVE (66 -> 68 implemented, reserved unchanged
            // at 4): the in-session Space Center <-> Tracking Station scene change a player
            // makes, which LoadGame scene=trackstation (a cold save load) cannot reach.
            // GoToTrackingStation clicks the building at the Space Center
            // (SpaceCenterBuilding.OnLeftClick -> TrackingStationBuilding.OnClicked: save
            // persistent, load TRACKSTATION); LeaveTrackingStation presses the Tracking
            // Station's Leave button (SpaceTracking.BtnOnClick_LeaveTrackingStation: save
            // persistent, load SPACECENTER). NOT a scene arg on ExitToSpaceCenter: that verb is
            // RequiresFlight with a flight wedge gate this route has no use for. Contract on
            // TestCommandTrackingStationRoute; both TWO-PHASE, RequiresGameLoaded, 120 s.
            // State-mutating (each writes persistent.sfs and changes scene).
            "GoToTrackingStation",
            "LeaveTrackingStation",
            // MemoryProbe. ADDITIVE (68 -> 69 implemented, reserved unchanged at 4): one
            // measurement of process memory, live Unity object counts, Parsek's store sizes
            // and the save folder's footprint, logged as one `memprobe` line a leak soak
            // reads (RFF-8). Contract on TestCommandMemoryProbe; TWO-PHASE with
            // collect=true (the default: GC, then Resources.UnloadUnusedAssets and a few
            // settle frames), single-phase with collect=false; RequiresGameLoaded, 60 s.
            // NON-mutating (listed in NonMutatingVerbs below).
            "MemoryProbe",
            // PlaceBeside. ADDITIVE (69 -> 70 implemented, reserved unchanged at 4): the
            // active vessel put in orbit a few metres from another vessel (named by pid, or
            // by a kerbal aboard it) through stock's own Rendezvous cheat, so a lane can
            // rescue a stranded kerbal without a rendezvous flight. Contract on
            // TestCommandPlaceBeside; single-phase, RequiresFlight, world-mutating.
            "PlaceBeside",
            // Rewatch. ADDITIVE (70 -> 71 implemented, reserved unchanged at 4): Mission
            // Rewatch step 1 (docs/dev/design-mission-rewatch.md 8): start from the Space
            // Center, stop in the visit's flight, status, and the test-only abandon. Contract
            // on TestCommandRewatch; TWO-PHASE for start and stop, RequiresGameLoaded, 240 s.
            // State-mutating (it saves, copies and restores the save folder and loads scenes).
            "Rewatch",
            // CleanVessel. ADDITIVE (71 -> 72 implemented, reserved unchanged at 4): stock's
            // own auto-clean (Vessel.Clean) of a named non-active, unloaded vessel on the home
            // world, a quick recovery in FLIGHT, the one recovery that can run while a Re-Fly
            // session is live (todo ABANDONED-STAGE-REFLY-RECOVERY-LANE). Contract on
            // TestCommandCleanVessel; TWO-PHASE, RequiresFlight, 60 s, world-mutating.
            "CleanVessel",
            // FrameProbe. ADDITIVE (72 -> 73 implemented, reserved unchanged at 4): N frames
            // of frame time, ghost map vessel count, engine ghost states and the per-frame
            // cost of the map presence, map-render Director and icon placement passes,
            // logged as one `frameprobe` line (map icons plan step 12, lane GUI-9).
            // Contract on TestCommandFrameProbe; TWO-PHASE, RequiresGameLoaded, 300 s.
            // NON-mutating (listed in NonMutatingVerbs below).
            "FrameProbe",
            // CheatTeleport. ADDITIVE (73 -> 74 implemented, reserved unchanged at 4): a
            // player's Set Orbit teleport through the teleport test mode's own player scope
            // and intercept, so the confirm dialog opens as for the Alt+F12 button; confirm=1
            // presses Teleport and answers once the replay ran off the timeline
            // (docs/dev/design-teleport-test-mode.md). Contract on TestCommandCheatTeleport;
            // TWO-PHASE with confirm=1, RequiresFlight, 240 s, world-mutating.
            "CheatTeleport",
            // MenusKey. ADDITIVE (74 -> 75 implemented, reserved unchanged at 4): the Parsek
            // menus key (todo PARSEK-MENUS-KEY, lanes KEY-1 / KEY-2) pressed as a real key
            // (op=press posts WM_KEYDOWN / WM_KEYUP to KSP's own window, Windows only),
            // rebound as stock's Settings Apply rebinds it (op=bind) and read (op=status).
            // Contract on TestCommandMenusKey; TWO-PHASE for op=press, RequiresGameLoaded
            // (press / status refuse outside FLIGHT and the Space Center), 60 s,
            // world-mutating (bind stores a setting; a press reaches stock's readers).
            "MenusKey",
            // SetVesselOrbit. ADDITIVE (75 -> 76 implemented, reserved unchanged at 4): a
            // NON-active orbiting vessel moved off its orbit on rails (op=shift dSma= dInc=) and
            // put back (op=restore), so a lane moves a station off the orbit a route recorded
            // (todo LSD5-SEPRATRON-NO-PUSH, lane LSD-5). Contract on TestCommandSetVesselOrbit;
            // single-phase, RequiresFlight, world-mutating.
            "SetVesselOrbit",
            // RaceCommand. ADDITIVE (76 -> 77 implemented, reserved unchanged at 4): the
            // multiplayer race of the loaded save (plan R1-08, R1-09). action=status reads the
            // race gate, the race session and the shared folder's seats; action=set-folder (T-12)
            // names the shared folder again; action=sync (T-19) waits for the exchange; action=press
            // (R7-16) presses a button of the open multiplayer dialog. Contract on
            // TestCommandRaceCommand; single-phase but for sync and press (two-phase), RequiresGameLoaded, 60 s,
            // world-mutating (set-folder writes the save's local.cfg).
            "RaceCommand",
            // RaceSetup. ADDITIVE (77 -> 78 implemented, reserved unchanged at 4): action=create
            // makes a multiplayer race and the save it is played in (plan R1-10). Contract on
            // TestCommandRaceSetup; TWO-PHASE on NewGame's machinery, RequiresGameLoaded (Space
            // Center only, NewGame's typed REJECTED), 300 s, world-mutating.
            "RaceSetup",
            // TrackingStationTerminate. ADDITIVE (76 -> 77 implemented, reserved unchanged at
            // 4): a player terminates a ship from the Tracking Station (select, Delete,
            // confirm: SpaceTracking.OnVesselDeleteConfirm), issued IN the Tracking Station
            // between GoToTrackingStation and LeaveTrackingStation; a Delete that is greyed
            // refuses (tsterminate-button-locked). Contract on
            // TestCommandTrackingStationTerminate; TWO-PHASE, RequiresGameLoaded, 60 s,
            // world-mutating.
            "TrackingStationTerminate",
            // DifficultySettings. ADDITIVE (77 -> 78 implemented, reserved unchanged at 4):
            // the career's difficulty sliders changed through stock's own mid-career dialog
            // (DifficultyOptionsMenu, Accept), or read with no args. Contract on
            // TestCommandDifficultySettings; a change is TWO-PHASE, a read single-phase;
            // RequiresGameLoaded (the executor refuses outside FLIGHT and the Space Center),
            // 60 s, world-mutating.
            "DifficultySettings",
            // TrackingStationWarpToSpawn. ADDITIVE (78 -> 79 implemented, reserved unchanged at
            // 4): the player clicks a ghost's icon in the Tracking Station and presses the
            // popup's Warp to Spawn (lane TSW-1), issued IN the Tracking Station; a greyed
            // button refuses (tswarp-button-greyed). Contract on
            // TestCommandTrackingStationWarpToSpawn; TWO-PHASE, RequiresGameLoaded, 60 s,
            // world-mutating.
            "TrackingStationWarpToSpawn",
            // KrashPractice. ADDITIVE (79 -> 80 implemented, reserved unchanged at 4): a KRASH
            // practice flight started, restarted and ended through KRASH's own calls, or the wait
            // for one KRASH ends by itself (docs/dev/design-teleport-test-mode.md section 14,
            // lane KRASH-1). Contract on TestCommandKrashPractice; TWO-PHASE, RequiresGameLoaded
            // (the executor refuses the wrong scene), 240 s, world-mutating.
            "KrashPractice",
            // Alarms. ADDITIVE (80 -> 81 implemented, reserved unchanged at 4): alarms of the
            // stock Alarm Clock added, deleted and read (lanes RF-34 to RF-36). Contract on
            // TestCommandAlarms; SINGLE-PHASE, RequiresVesselListScene, world-mutating.
            "Alarms",
        };

        // Reserved (recognized, not implemented in v1): 4 verbs.
        // SimulateStockSwitchClick left this set in R12; MissionConfig left it for the
        // arrival-validation lane; StartLoopPlayback and EnterWatchMode left it for the
        // player-workflow lane; SealSlot and RouteCommand left it for the logistics lane
        // (every one of the six a strict promotion: wire token byte-identical, only the
        // response changes -- REJECTED not-implemented-v1 -> a real terminal).
        // StashSlot left it for the live EVA re-fly lane (RF-20), the seventh promotion.
        // StopPlayback deliberately STAYS reserved: teardown is FlushAndQuit's job, so a
        // stop verb would be a second, weaker owner of it. FlySlot stays reserved beside
        // its promoted siblings SealSlot and StashSlot on purpose: its mechanism is
        // already driveable under a DIFFERENT name (InvokeRewind, the re-fly), so a
        // second spelling would make the wire token ambiguous about which half of the
        // timeline machinery a spec exercised.
        private static readonly HashSet<string> ReservedVerbs = new HashSet<string>
        {
            "StopPlayback",
            "FlySlot",
            "CrashAfterJournalPhase",
            "RunInvariantReport",
        };

        /// <summary>
        /// Verbs that CANNOT change anything a save would capture. Everything else is
        /// treated as state-mutating by <see cref="IsStateMutatingVerb"/>.
        ///
        /// <para>Deliberately an allow-list of the harmless ones rather than a deny-list
        /// of the dangerous ones: the consumer is the FlushAndQuit save suppression, and
        /// the fail-safe direction is "assume it mutated" -> clear the latch -> save
        /// normally (the pre-suppression behaviour). A new verb that is forgotten here is
        /// therefore safe by default; only a wrongly-added entry could suppress a save
        /// that should have happened.</para>
        ///
        /// <para><c>FlushAndQuit</c> itself is listed because it is the reader - treating
        /// it as mutating would clear the latch on the very dispatch that consults it.</para>
        ///
        /// <para><b>Kept in step with the harness.</b> <c>hlib.SEAM_VERB_TAIL_ROLE</c>
        /// classifies the same verbs for a DIFFERENT question (may an unmet-mission tail
        /// still drive this?), but its <c>TAIL_ROLE_INERT</c> members are picked on the same
        /// underlying fact - "reads state or stamps the log, never changes the game". The two
        /// must not drift, and a harness cell reads THIS list out of the source to enforce
        /// it. The single deliberate difference is <c>FlushAndQuit</c>, which hlib calls
        /// <c>TAIL_ROLE_CLEANUP</c>; that cell excludes it by name, for the reason above.</para>
        /// </summary>
        private static readonly HashSet<string> NonMutatingVerbs = new HashSet<string>
        {
            "RecordingState",        // read-only report
            "MissionMark",           // stamps one log line, nothing else (hlib: TAIL_ROLE_INERT)
            "ExportRenderManifest",  // read-only w.r.t. the game world; writes only the manifest file
            "ListHandles",           // enumerates live handles, writes nothing (hlib: TAIL_ROLE_INERT)
            // CaptureScreenshot writes ONE png in the KSP tree and touches no vessel,
            // save, career or Parsek persisted state: the ExportRenderManifest row
            // exactly (hlib: TAIL_ROLE_INERT). Its sibling UiAction is deliberately
            // ABSENT from this list - `op=complexity` persists the interface-mode setting
            // ParsekSettingsPersistence, which is SetSetting's own row, so it is
            // state-mutating and FlushAndQuit must still save after it.
            "CaptureScreenshot",     // writes one png, nothing else (hlib: TAIL_ROLE_INERT)
            // DumpGuiTree writes ONE json in the KSP tree and touches no vessel, save,
            // career or Parsek persisted state - CaptureScreenshot's row exactly (hlib:
            // TAIL_ROLE_INERT). The Harmony interceptions it installs are the one thing
            // that could argue otherwise, and they do not: they are applied at arm and
            // removed when the capture flushes, they only OBSERVE, and none of them is on
            // a Parsek method at all.
            "DumpGuiTree",           // writes one json, nothing else (hlib: TAIL_ROLE_INERT)
            "ReadVesselResources",   // reads tanks, writes nothing (hlib: TAIL_ROLE_INERT)
            // DumpMapGeometry writes ONE json in the KSP tree and touches no vessel, save,
            // career or Parsek persisted state - DumpGuiTree's row exactly (hlib:
            // TAIL_ROLE_INERT). The marker tap it arms only records positions the marker
            // funnels already compute, and is disarmed after the capture.
            "DumpMapGeometry",       // writes one json, nothing else (hlib: TAIL_ROLE_INERT)
            // MemoryProbe reads memory, object counts, store sizes and file sizes and logs
            // one line; the garbage collection and the asset unload it runs free only what
            // nothing references (hlib: TAIL_ROLE_INERT).
            "MemoryProbe",           // reads and logs, nothing else (hlib: TAIL_ROLE_INERT)
            // FrameProbe times frames and three Parsek passes it does not drive and logs one
            // line (hlib: TAIL_ROLE_INERT).
            "FrameProbe",            // reads and logs, nothing else (hlib: TAIL_ROLE_INERT)
            "FlushAndQuit",          // the reader of the latch, not a mutator of the world
        };

        /// <summary>
        /// True when dispatching <paramref name="verb"/> may change state a subsequent
        /// save would capture. Pure; see <see cref="NonMutatingVerbs"/> for the
        /// fail-safe direction. An unknown / null verb counts as mutating.
        /// </summary>
        internal static bool IsStateMutatingVerb(string verb)
        {
            return string.IsNullOrEmpty(verb) || !NonMutatingVerbs.Contains(verb);
        }

        /// <summary>Read-only view of the non-mutating verbs (for coverage tests).</summary>
        internal static IReadOnlyCollection<string> NonMutatingVerbNames => NonMutatingVerbs;

        internal static TestCommandVerbClass Classify(string verb)
        {
            if (verb != null && ImplementedVerbs.Contains(verb))
                return TestCommandVerbClass.Implemented;
            if (verb != null && ReservedVerbs.Contains(verb))
                return TestCommandVerbClass.Reserved;
            return TestCommandVerbClass.Unknown;
        }

        /// <summary>Read-only view of the implemented v1 verbs (for coverage tests).</summary>
        internal static IReadOnlyCollection<string> ImplementedVerbNames => ImplementedVerbs;

        /// <summary>Read-only view of the reserved phase-3 verbs (for coverage tests).</summary>
        internal static IReadOnlyCollection<string> ReservedVerbNames => ReservedVerbs;
    }
}
