using Parsek.TestCommands;
using Xunit;

namespace Parsek.Tests
{
    /// <summary>
    /// Pure coverage for the known-verb table (<see cref="TestCommandVerbs"/>).
    /// Guards that v1 verbs classify Implemented, phase-3 names classify Reserved
    /// (distinct so the orchestrator can probe capability), and anything else is
    /// Unknown. A regression would let v1 silently execute or mis-bucket a future
    /// command as a typo.
    /// </summary>
    public class TestCommandVerbTableTests
    {
        [Theory]
        [InlineData("SetSetting")]
        [InlineData("StartRecording")]
        [InlineData("StopRecording")]
        [InlineData("CommitTree")]
        [InlineData("DiscardTree")]
        [InlineData("RecordingState")]
        [InlineData("RunTests")]
        [InlineData("LoadGame")]
        [InlineData("MissionMark")]
        [InlineData("FlushAndQuit")]
        [InlineData("InvokeRewind")]
        [InlineData("AnswerMergeDialog")]
        [InlineData("TimeJump")]
        [InlineData("KscAction")]
        [InlineData("SaveGame")]
        [InlineData("EvaExit")]
        [InlineData("EvaBoard")]
        [InlineData("PlantFlag")]
        [InlineData("EvaChuteDeploy")]
        [InlineData("ExitToSpaceCenter")]
        [InlineData("SimulateStockSwitchClick")]
        [InlineData("MissionConfig")]
        [InlineData("StartLoopPlayback")]
        [InlineData("EnterWatchMode")]
        [InlineData("EnterMapView")]
        [InlineData("ExitMapView")]
        [InlineData("InvokeRewindToLaunch")]
        [InlineData("SealSlot")]
        [InlineData("RouteCommand")]
        [InlineData("ExportRenderManifest")]
        [InlineData("ListHandles")]
        [InlineData("WarpToUT")]
        [InlineData("CaptureScreenshot")]
        [InlineData("UiAction")]
        [InlineData("DumpGuiTree")]
        [InlineData("StockScreen")]
        [InlineData("GoToEditor")]
        [InlineData("LaunchFromEditor")]
        [InlineData("EvaGroundScience")]
        [InlineData("SafeWriteCrash")]
        [InlineData("SpinVessel")]
        [InlineData("StashSlot")]
        [InlineData("RealSpawn")]
        [InlineData("Recover")]
        [InlineData("TrackingStationRecover")]
        [InlineData("KscMarkerRecover")]
        [InlineData("GoToTrackingStation")]
        [InlineData("LeaveTrackingStation")]
        [InlineData("MemoryProbe")]
        [InlineData("FrameProbe")]
        [InlineData("PlaceBeside")]
        [InlineData("CleanVessel")]
        [InlineData("CheatTeleport")]
        [InlineData("KrashPractice")]
        [InlineData("Alarms")]
        [InlineData("MenusKey")]
        [InlineData("SetVesselOrbit")]
        [InlineData("RaceCommand")]
        [InlineData("RaceSetup")]
        [InlineData("TrackingStationTerminate")]
        [InlineData("DifficultySettings")]
        [InlineData("TrackingStationWarpToSpawn")]
        [InlineData("ReFlyRevert")]
        [InlineData("RenameVessel")]
        [InlineData("PartAction")]
        [InlineData("RevertToLaunch")]
        [InlineData("DriveVessel")]
        [InlineData("ReadVesselResources")]
        [InlineData("CrewTransfer")]
        [InlineData("CycleVessel")]
        [InlineData("EvaSeatBoard")]
        [InlineData("EvaSeatLeave")]
        [InlineData("NewGame")]
        [InlineData("AlarmJump")]
        [InlineData("LaunchSiteProbe")]
        [InlineData("PickUpFlag")]
        [InlineData("DumpMapGeometry")]
        [InlineData("MapCamera")]
        [InlineData("PartParitySweep")]
        [InlineData("ExitToMainMenu")]
        [InlineData("EvaMove")]
        public void ImplementedVerbs_ClassifyImplemented(string verb)
        {
            Assert.Equal(TestCommandVerbClass.Implemented, TestCommandVerbs.Classify(verb));
        }

        [Theory]
        [InlineData("StopPlayback")]
        [InlineData("FlySlot")]
        [InlineData("CrashAfterJournalPhase")]
        [InlineData("RunInvariantReport")]
        public void ReservedVerbs_ClassifyReserved(string verb)
        {
            Assert.Equal(TestCommandVerbClass.Reserved, TestCommandVerbs.Classify(verb));
        }

        [Theory]
        [InlineData("Frobnicate")]
        [InlineData("setsetting")]  // case-sensitive: lowercase is not a match
        [InlineData("SETSETTING")]
        [InlineData("")]
        [InlineData(null)]
        public void UnknownVerbs_ClassifyUnknown(string verb)
        {
            Assert.Equal(TestCommandVerbClass.Unknown, TestCommandVerbs.Classify(verb));
        }

        [Fact]
        public void Table_HasExpectedCounts()
        {
            // 25 = v1 (10) + M-C1 batch 1 (4) + M-C1.1 SaveGame (1) + M-C2 EVA (3)
            // + EVA-4 EvaChuteDeploy (1) + R12 ExitToSpaceCenter (1)
            // + R12 SimulateStockSwitchClick (1) + the arrival-validation lane's
            // MissionConfig promotion (1) + the player-workflow lane's
            // StartLoopPlayback + EnterWatchMode promotions (2)
            // + M-A7 ExportRenderManifest (1) + the map-view pair EnterMapView +
            // ExitMapView (2) + InvokeRewindToLaunch (1), which takes the total to 28.
            // Mirrored by hlib.IMPLEMENTED_SEAM_VERBS.
            //
            // InvokeRewindToLaunch is ADDITIVE (27 -> 28 implemented, reserved unchanged at
            // 7): the reserved envelope never carried a rewind-to-launch verb. It is NOT a
            // second spelling of InvokeRewind - that verb drives the Re-Fly /
            // Rewind-to-Separation system (RewindPoint + slot -> RewindInvoker.StartInvoke
            // -> a ReFlySessionMarker), this one drives the Recordings-table "R" button
            // (RewindLauncher.InitiateRewind: no RewindPoint, no marker, no merge journal).
            //
            // The map-view pair is ADDITIVE too (27 implemented, reserved unchanged at 7):
            // the reserved envelope never carried a camera / scene-presentation verb.
            //
            // ExportRenderManifest is ADDITIVE (24 -> 25 implemented, reserved unchanged
            // at 7): the reserved envelope never carried an export verb, so it is the
            // SaveGame / EVA shape rather than a promotion.
            //
            // The two R12 verbs move the counts DIFFERENTLY, and the difference is the
            // point: ExitToSpaceCenter is ADDITIVE (the reserved envelope never carried a
            // scene-transition verb) so it moved implemented 19 -> 20 and left reserved at
            // 11, while SimulateStockSwitchClick is a PROMOTION out of the reserved list
            // (20 -> 21 implemented, 11 -> 10 reserved) - its wire token is byte-identical
            // before and after and only the response changed. A future name that appears in
            // BOTH sets, or in neither, is what these two numbers catch.
            //
            // The logistics pair (SealSlot + RouteCommand) is a PROMOTION, so it moves
            // BOTH numbers in opposite directions: 28 -> 30 implemented, 7 -> 5 reserved.
            // That is the arithmetic signature this cell exists to hold - an additive
            // verb moves one number, a promotion moves two, and a half-done promotion
            // (added to Implemented, left in Reserved) moves the first without the
            // second and is caught here as well as by the disjointness cell below.
            // FlySlot deliberately stays behind: its mechanism is already driveable as
            // InvokeRewind. (StashSlot stayed behind too until RF-20 gave it a consumer;
            // see the last paragraph.)
            // DeleteRecording was ADDITIVE (30 -> 31; reserved unchanged at 5): the
            // reserved envelope never carried a recording-deletion verb. It was REMOVED
            // 2026-09-26 (44 -> 43) with the Recordings table's delete button, by the
            // ruling that recordings are never player-deletable.
            // ListHandles is ADDITIVE for the same reason (31 -> 32; reserved unchanged
            // at 5): the reserved envelope never carried a handle-enumeration verb.
            // WarpToUT is ADDITIVE for the same reason again (32 -> 33; reserved
            // unchanged at 5): the reserved envelope never carried a warp verb, and it is
            // NOT a promotion of any reserved name - TimeJump, the only other clock verb,
            // was already implemented and does a DIFFERENT thing (an epoch shift with the
            // vessel frozen, where WarpToUT simulates forward).
            // The GUI-census pair (CaptureScreenshot + UiAction) is ADDITIVE for the same
            // reason again (33 -> 35; reserved unchanged at 5): the reserved envelope never
            // carried a screenshot verb or a UI-driving verb, and neither is a promotion of
            // any reserved name. Two verbs rather than one because they answer different
            // questions and a spec pins them separately - one takes a picture, the other
            // arranges what is in it - and folding the arrangement into a capture arg would
            // put an unbounded op vocabulary on a verb whose payload a reader parses for a
            // path and a byte count.
            // DumpGuiTree is ADDITIVE for the same reason once more (35 -> 36; reserved
            // unchanged at 5): the reserved envelope never carried a UI-introspection
            // verb, and it is not a promotion of any reserved name. It is deliberately
            // NOT folded into CaptureScreenshot as an arg: the two produce different
            // artefacts (pixels vs an IMGUI control tree), a census drives them as a PAIR
            // under one label, and a reader of the response line has to be able to say
            // which artefact a step produced.
            // The Gloops pair is ADDITIVE once more (36 -> 38; reserved unchanged at 5),
            // so the first number moves alone and by TWO - the arithmetic signature of an
            // addition of two rather than a promotion, which would have moved both numbers
            // in opposite directions. The reserved envelope never carried a
            // ghost-only-recorder verb, and neither name is a second spelling of
            // StartRecording / StopRecording: those own the auto-record tree that commits
            // into the career, these own the parallel ghost-only recorder behind the Gloops
            // window's primary button.
            // StockScreen is ADDITIVE once more (38 -> 39; reserved unchanged at 5): the
            // reserved envelope never carried a stock-screen verb.
            // The editor scene route is ADDITIVE too (39 -> 41; reserved unchanged at 5):
            // GoToEditor and LaunchFromEditor were never in the reserved envelope.
            // EvaGroundScience is ADDITIVE (41 -> 42; reserved unchanged at 5): the reserved
            // envelope never carried an inventory verb.
            // SafeWriteCrash is ADDITIVE (42 -> 43; reserved unchanged at 5): the D16
            // crash-after-temp injection, not a promotion of CrashAfterJournalPhase.
            // SpinVessel is ADDITIVE (43 -> 44; reserved unchanged at 5): the D17
            // persistent-rotation host; the reserved envelope never carried a physics verb.
            // DeleteRecording's removal (see above) takes it back to 43.
            // StashSlot is the SEVENTH PROMOTION (43 -> 44 implemented, 5 -> 4 reserved),
            // so both numbers move in opposite directions again: the Recordings table's
            // Stash button, whose consumer is the live re-fly of a stable focus slot that
            // went EVA and re-boarded (RF-20).
            // RealSpawn and Recover are ADDITIVE (44 -> 46; reserved unchanged at 4): the
            // D18 player-action pair; the reserved envelope never carried a spawn or a
            // recovery verb.
            // TrackingStationRecover is ADDITIVE (46 -> 47; reserved unchanged at 4): the
            // Tracking Station half of a player's recovery, for a non-active vessel.
            // KscMarkerRecover is ADDITIVE (47 -> 48; reserved unchanged at 4): the Space
            // Center marker's Recover, the recovery a player makes without leaving the KSC.
            // The Gloops pair's REMOVAL (48 -> 46; reserved unchanged at 4) went with the
            // in-Parsek Gloops recorder itself: the ghost-only recorder they drove is gone,
            // so the first number moves alone and by TWO, the mirror of their addition.
            // ReFlyRevert is ADDITIVE (46 -> 47; reserved unchanged at 4): the Esc menu's
            // Revert during a live Re-Fly, answered on Parsek's Re-Fly revert dialog.
            // RenameVessel is ADDITIVE (47 -> 48; reserved unchanged at 4): a player's accept
            // in the stock rename dialog, so Parsek's rename capture runs as in play.
            // PartAction and RevertToLaunch are ADDITIVE (48 -> 50; reserved unchanged at 4):
            // a part's stock right-click menu button, and stock's plain Revert to Launch.
            // DriveVessel is ADDITIVE (50 -> 51; reserved unchanged at 4): the D4 hysteresis
            // host, a landed vessel driven on its own wheel motors.
            // ReadVesselResources is ADDITIVE (51 -> 52; reserved unchanged at 4): what is
            // actually in the tanks of live vessels, the resource-conservation read.
            // CrewTransfer is ADDITIVE (52 -> 53; reserved unchanged at 4): a player's stock
            // crew transfer between two crewed parts of the active vessel.
            // CycleVessel is ADDITIVE (53 -> 54; reserved unchanged at 4): one press of stock's
            // [ / ] vessel cycle through the cycle Prefix's own body (GC-4).
            // EvaSeatBoard / EvaSeatLeave are ADDITIVE (54 -> 56; reserved unchanged at 4): an
            // EVA kerbal takes an external command seat and leaves it (the seat-dismount EVA).
            // AlarmJump is ADDITIVE (56 -> 57; reserved unchanged at 4): a stock alarm's Jump
            // pressed through stock's own OnJump (GC-13).
            // LaunchSiteProbe is ADDITIVE (57 -> 58; reserved unchanged at 4): Launch pressed on
            // an obstructed site and stock's launch-site-clear dialog answered (LS-1, GC-9).
            // NewGame is ADDITIVE (58 -> 59; reserved unchanged at 4): a genuine stock new game
            // under the loaded save's name (the scripted campaign program's CS-0 host).
            // PickUpFlag is ADDITIVE (59 -> 60; reserved unchanged at 4): the active EVA kerbal
            // takes down the nearest real flag through stock's own FlagSite.PickUp.
            // The map-geometry pair DumpMapGeometry / MapCamera is ADDITIVE (60 -> 62; reserved
            // unchanged at 4): the map's drawn geometry as JSON, and the map camera framed by value.
            // PartParitySweep is ADDITIVE (62 -> 63; reserved unchanged at 4): one time-boxed step
            // of the part ghost parity capture (real one-part vessels beside their ghosts).
            // ExitToMainMenu is ADDITIVE (63 -> 64; reserved unchanged at 4): the flight Esc-menu
            // Quit to Main Menu (stock saveAndExit(MAINMENU)).
            // EvaMove is ADDITIVE (64 -> 65; reserved unchanged at 4): the active EVA kerbal
            // driven by jetpack or on foot with the player's own movement input.
            // FarWatch is ADDITIVE (65 -> 66; reserved unchanged at 4): the far watch's camera
            // drone start / stop / status (design-far-watch.md 17.4).
            // The Tracking Station route is ADDITIVE (66 -> 68; reserved unchanged at 4): the
            // in-session building click and the Leave button.
            // MemoryProbe is ADDITIVE (68 -> 69; reserved unchanged at 4): the leak soak's reading.
            // PlaceBeside is ADDITIVE (69 -> 70; reserved unchanged at 4): stock's Rendezvous
            // cheat, so a lane can put a rescue craft beside a stranded pod (RSQ-5).
            // Rewatch is ADDITIVE (70 -> 71; reserved unchanged at 4): Mission Rewatch step 1.
            // CleanVessel is ADDITIVE (71 -> 72; reserved unchanged at 4): stock's auto-clean
            // of a named unloaded vessel, the recovery that can run during a live Re-Fly.
            // FrameProbe is ADDITIVE (72 -> 73; reserved unchanged at 4): the map icons step 12
            // cost check (frame time and three timed Parsek passes).
            // CheatTeleport is ADDITIVE (73 -> 74; reserved unchanged at 4): a player Set Orbit
            // teleport through the teleport test mode's dialog (design-teleport-test-mode.md).
            // MenusKey is ADDITIVE (74 -> 75; reserved unchanged at 4): the Parsek menus key
            // pressed as a real key, rebound and read (todo PARSEK-MENUS-KEY).
            // SetVesselOrbit is ADDITIVE (75 -> 76; reserved unchanged at 4): a non-active
            // orbiting vessel moved off its orbit on rails and back (todo LSD5-SEPRATRON-NO-PUSH).
            // RaceCommand is ADDITIVE (76 -> 77; reserved unchanged at 4): the multiplayer race of
            // the loaded save, action=status (plan R1-08, R1-09).
            // RaceSetup is ADDITIVE (77 -> 78; reserved unchanged at 4): action=create makes a
            // multiplayer race and its save (plan R1-10).
            // TrackingStationTerminate is ADDITIVE (76 -> 77; reserved unchanged at 4): a
            // player's Delete in the Tracking Station (lanes TSD-1 / TSD-2).
            // DifficultySettings is ADDITIVE (77 -> 78; reserved unchanged at 4): the career's
            // difficulty sliders through stock's own dialog (lanes DIF-1 to DIF-3).
            // TrackingStationWarpToSpawn is ADDITIVE (78 -> 79; reserved unchanged at 4): a
            // ghost's popup in the Tracking Station and its Warp to Spawn button (lane TSW-1).
            // KrashPractice is ADDITIVE (79 -> 80; reserved unchanged at 4): a KRASH practice
            // flight started, restarted and ended (lane KRASH-1).
            // Alarms is ADDITIVE (80 -> 81; reserved unchanged at 4): stock alarms added, deleted
            // and read (lanes RF-34 to RF-36).
            // 83 with the multiplayer pair and these five.
            Assert.Equal(83, TestCommandVerbs.ImplementedVerbNames.Count);
            Assert.Equal(4, TestCommandVerbs.ReservedVerbNames.Count);
        }

        [Fact]
        public void Table_ImplementedAndReservedAreDisjoint()
        {
            // The failure mode a PROMOTION invites: adding the name to ImplementedVerbs and
            // forgetting to delete it from ReservedVerbs. Classify checks Implemented first,
            // so the verb would work and the leftover row would be invisible - until the
            // counts above were "fixed" by loosening them. R12 promoted the first name since
            // M-C1, so this is now a permanent guard rather than a one-off review note.
            foreach (string verb in TestCommandVerbs.ImplementedVerbNames)
                Assert.DoesNotContain(verb, TestCommandVerbs.ReservedVerbNames);
        }
    }
}
