using System;
using System.Collections;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using System.Runtime.Serialization;
using HarmonyLib;
using Xunit;
using static Parsek.Tests.BackgroundRecorderCharacterizationSupport;

namespace Parsek.Tests
{
    /// <summary>
    /// What a couple event does to the flown recording, by which side of it is the recorded
    /// vessel (todo TWO-OTHER-SHIPS-DOCK-ENDS-RECORDING), and the claw's order, where the focus
    /// moves before the couple (todo CLAW-GRAB-OF-HEAVIER-SHIP-NOT-RECORDED). Drives the real
    /// OnPartCouple, OnVesselSwitchComplete and patch bodies with stub vessels and parts.
    /// </summary>
    [Collection("Sequential")]
    public class CoupleEventRecordedVesselTests : IDisposable
    {
        private const uint KerbalPid = 6001u;
        private const uint TugPid = 6002u;
        private const uint StationPid = 6003u;
        private readonly Planetarium savedPlanetarium;
        private readonly List<string> logLines = new List<string>();

        public CoupleEventRecordedVesselTests()
        {
            RecordingStore.SuppressLogging = true;
            GameStateStore.SuppressLogging = true;
            ParsekLog.ResetTestOverrides();
            ParsekLog.TestSinkForTesting = line => logLines.Add(line);
            RecordingStore.ResetForTesting();
            savedPlanetarium = InstallPlanetarium(500.0);
            ClawGrabScope.ResetForTesting();
            ClawGrabScope.FrameCountForTesting = 7;
        }

        public void Dispose()
        {
            Planetarium.fetch = savedPlanetarium;
            Parsek.Patches.PhysicsFramePatch.ActiveRecorder = null;
            ClawGrabScope.ResetForTesting();
            ParsekLog.ResetTestOverrides();
            ParsekLog.SuppressLogging = true;
            RecordingStore.ResetForTesting();
        }

        private static ParsekFlight Host()
        {
            var host = (ParsekFlight)FormatterServices.GetUninitializedObject(typeof(ParsekFlight));
            // The collection fields the constructor would have made.
            foreach (FieldInfo f in typeof(ParsekFlight).GetFields(
                BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic))
            {
                if (f.FieldType.IsGenericType && !f.FieldType.IsAbstract && f.GetValue(host) == null
                    && (f.FieldType.GetGenericTypeDefinition() == typeof(HashSet<>)
                        || f.FieldType.GetGenericTypeDefinition() == typeof(Dictionary<,>)
                        || f.FieldType.GetGenericTypeDefinition() == typeof(List<>)))
                    f.SetValue(host, Activator.CreateInstance(f.FieldType));
            }
            return host;
        }

        private static RecordingTree Tree()
        {
            var tree = new RecordingTree { Id = "couple-tree", ActiveRecordingId = "kerbal", RootRecordingId = "kerbal" };
            tree.AddOrReplaceRecording(new Recording
            { RecordingId = "kerbal", TreeId = tree.Id, VesselName = "Bob", VesselPersistentId = KerbalPid, ExplicitStartUT = 400.0 });
            tree.AddOrReplaceRecording(new Recording
            { RecordingId = "tug", TreeId = tree.Id, VesselName = "Tug", VesselPersistentId = TugPid, ExplicitStartUT = 400.0 });
            tree.AddOrReplaceRecording(new Recording
            { RecordingId = "station", TreeId = tree.Id, VesselName = "Station", VesselPersistentId = StationPid, ExplicitStartUT = 400.0 });
            tree.BackgroundMap[TugPid] = "tug";
            tree.BackgroundMap[StationPid] = "station";
            return tree;
        }

        private static Part Port(uint partPid, Vessel vessel)
        {
            Part p = Alive<Part>();
            p.persistentId = partPid;
            p.vessel = vessel;
            var modules = (PartModuleList)FormatterServices.GetUninitializedObject(typeof(PartModuleList));
            typeof(PartModuleList).GetField("modules", BindingFlags.Instance | BindingFlags.NonPublic)
                .SetValue(modules, new List<PartModule>());
            typeof(Part).GetField("modules", BindingFlags.Instance | BindingFlags.NonPublic).SetValue(p, modules);
            return p;
        }

        private static GameEvents.FromToAction<Part, Part> TugDocksIntoStation()
            => Couple(TugPid, StationPid);

        private static GameEvents.FromToAction<Part, Part> Couple(uint fromPid, uint toPid)
        {
            CelestialBody body = Body("Kerbin", true, 70000.0);
            return new GameEvents.FromToAction<Part, Part>(
                Port(1u, Vessel(fromPid, true, body)), Port(2u, Vessel(toPid, true, body)));
        }

        private static ParsekFlight StoppedKerbalHost()
        {
            ParsekFlight host = Host();
            host.activeTree = Tree();
            host.recorder = KerbalRecorder();
            typeof(FlightRecorder).GetProperty("CaptureAtStop")
                .SetValue(host.recorder, new Recording { VesselName = "Bob" });
            return host;
        }

        private static FlightRecorder KerbalRecorder()
        {
            var recorder = new FlightRecorder();
            typeof(FlightRecorder).GetProperty("RecordingVesselId").SetValue(recorder, KerbalPid);
            return recorder;
        }

        [UnityEntryFact]
        public void TwoOtherVesselsDock_RecorderAlreadyStopped_ArmsNoDockMerge()
        {
            ParsekFlight host = StoppedKerbalHost();

            host.SplitBrancher.OnPartCouple(TugDocksIntoStation());

            Assert.False(host.pendingTreeDockMerge,
                $"dock merge armed: merged={host.pendingDockMergedPid} absorbed={host.pendingDockAbsorbedPid}");
        }

        [UnityEntryFact]
        public void TwoOtherVesselsDock_DoesNotEndTheFlownRecordingAsDocked()
        {
            ParsekFlight host = StoppedKerbalHost();
            RecordingTree tree = host.activeTree;

            host.SplitBrancher.OnPartCouple(TugDocksIntoStation());
            // The next Update. The recorder restart at its tail needs a live game; what is
            // written into the tree before it is what matters.
            Exception tail = Record.Exception(() => host.SplitBrancher.HandleTreeDockMerge());

            Assert.True(tree.Recordings["kerbal"].TerminalStateValue != TerminalState.Docked
                    && tree.ActiveRecordingId == "kerbal",
                $"kerbal terminal={tree.Recordings["kerbal"].TerminalStateValue} "
                + $"station terminal={tree.Recordings["station"].TerminalStateValue} "
                + $"tug terminal={tree.Recordings["tug"].TerminalStateValue?.ToString() ?? "null"} "
                + $"activeRecordingPid={tree.Recordings[tree.ActiveRecordingId].VesselPersistentId} "
                + $"tugStillBackground={tree.BackgroundMap.ContainsKey(TugPid)} tail={tail?.GetType().Name}");
        }

        [UnityEntryFact]
        public void TwoOtherVesselsDock_WhileRecording_LeavesTheRecorderRunning()
        {
            ParsekFlight host = Host();
            host.activeTree = Tree();
            host.recorder = KerbalRecorder();
            host.recorder.IsRecording = true;

            host.SplitBrancher.OnPartCouple(TugDocksIntoStation());

            Assert.True(host.recorder.IsRecording);
            Assert.False(host.pendingTreeDockMerge);
            Assert.Empty(host.dockingInProgress);
            Assert.Contains(logLines, l => l.Contains("[Flight]") && l.Contains(
                "onPartCouple: neither ship is the recorded vessel (fromPid=6002, toPid=6003, recordedPid=6001)"));
        }

        // G3 Magnet Boots makes a flag planted on a hull a part of the ship.
        [UnityEntryFact]
        public void FlagSetOnAShip_IsNoDock()
        {
            ParsekFlight host = StoppedKerbalHost();
            GameEvents.FromToAction<Part, Part> flag = Couple(6020u, KerbalPid);
            flag.from.vessel.vesselType = VesselType.Flag;

            host.SplitBrancher.OnPartCouple(flag);

            Assert.False(host.pendingTreeDockMerge);
            Assert.Contains(logLines, l => l.Contains("[Flight]") && l.Contains("a flag became a part of")
                && l.Contains("flagPid=6020"));
            Assert.DoesNotContain(logLines, l => l.Contains("producer classified"));
        }

        // Such a ship may be typed Flag from then on; when it docks by a mod's own port, it docks.
        [UnityEntryFact]
        public void AShipWithAFlagOnItsHull_StillDocks()
        {
            ParsekFlight host = StoppedKerbalHost();
            GameEvents.FromToAction<Part, Part> ship = Couple(KerbalPid, StationPid);
            ship.from.vessel.vesselType = VesselType.Flag;
            ship.from.vessel.parts = new List<Part> { ship.from, Alive<Part>() };

            host.SplitBrancher.OnPartCouple(ship);

            Assert.True(host.pendingTreeDockMerge);
        }

        [UnityEntryFact]
        public void AFlagIsAPartOfAShipWhenItIsNotTheRoot()
        {
            Part flag = Alive<Part>();
            Part root = Alive<Part>();
            Assert.True(ConnectionProducerClassifier.FlagIsPartOfShip(flag, root));
            Assert.False(ConnectionProducerClassifier.FlagIsPartOfShip(flag, flag));
            Assert.False(ConnectionProducerClassifier.FlagIsPartOfShip(flag, null));
        }

        // A flag in the ground is at rest on it; one on a ship in orbit goes round with it.
        [Fact]
        public void AFlagThatMovesOverTheGround_HasNoPlaceToReplay()
        {
            Assert.False(ParsekFlightSurfaceCapture.HasNoFixedPlace(0.0));
            Assert.False(ParsekFlightSurfaceCapture.HasNoFixedPlace(0.3));
            Assert.True(ParsekFlightSurfaceCapture.HasNoFixedPlace(2100.0));
        }

        // The mirrors: the recorded vessel is one side of the couple, so the merge is armed.
        [UnityEntryFact]
        public void RecordedVesselIsAbsorbed_StillArmsTheMerge()
        {
            ParsekFlight host = StoppedKerbalHost();

            host.SplitBrancher.OnPartCouple(Couple(KerbalPid, StationPid));

            Assert.True(host.pendingTreeDockMerge);
            Assert.Equal(StationPid, host.pendingDockMergedPid);
            Assert.Equal(KerbalPid, host.pendingDockAbsorbedPid);
        }

        // A couples into B and B into C in one frame: the pending merge follows to C, though
        // the recorded vessel is no side of the second couple.
        [UnityEntryFact]
        public void SecondCoupleWhileAMergeIsPending_StillMovesTheMerge()
        {
            ParsekFlight host = StoppedKerbalHost();

            host.SplitBrancher.OnPartCouple(Couple(KerbalPid, TugPid));
            Assert.Equal(TugPid, host.pendingDockMergedPid);
            host.SplitBrancher.OnPartCouple(TugDocksIntoStation());

            Assert.True(host.pendingTreeDockMerge);
            Assert.Equal(StationPid, host.pendingDockMergedPid);
        }

        // ---------------------------------------------------------------
        // Another event inside the one frame a split waits (todo SHIPS-LOST-UNPROVEN-SHAPES):
        // the split is finished first, so the event finds the recorder the split had parked.
        // ---------------------------------------------------------------

        // Bob's ship just lost a piece: its recorder is parked until the next frame.
        private static ParsekFlight SplitWaitsHost(bool halfThrows = false)
        {
            ParsekFlight host = StoppedKerbalHost();
            host.pendingSplitRecorder = host.recorder;
            host.recorder = null;
            host.pendingSplitInProgress = true;
            IEnumerator half = SplitHalf(host, halfThrows);
            Assert.True(half.MoveNext()); // what StartCoroutine runs in the split's own frame
            host.SplitBrancher.deferredSplitStep = half;
            return host;
        }

        private static IEnumerator SplitHalf(ParsekFlight host, bool halfThrows)
        {
            yield return null;
            if (halfThrows) throw new InvalidOperationException("half");
            host.recorder = host.pendingSplitRecorder;
            host.pendingSplitRecorder = null;
            host.pendingSplitInProgress = false;
        }

        [UnityEntryFact]
        public void DockWhileASplitWaits_FinishesTheSplitAndArmsTheMerge()
        {
            ParsekFlight host = SplitWaitsHost();

            host.SplitBrancher.OnPartCouple(Couple(KerbalPid, StationPid));

            Assert.False(host.pendingSplitInProgress);
            Assert.True(host.pendingTreeDockMerge, "the dock was dropped");
            Assert.Equal(StationPid, host.pendingDockMergedPid);
            Assert.Equal(KerbalPid, host.pendingDockAbsorbedPid);
            Assert.Contains(logLines, l => l.Contains("[INFO][Flight]")
                && l.Contains("Another event inside a split's one-frame deferral (OnPartCouple)"));
        }

        // catches: a dock that cannot be recorded is dropped with no line saying so.
        [UnityEntryFact]
        public void DockWhileASplitCannotFinish_SaysTheDockIsLost()
        {
            ParsekFlight host = SplitWaitsHost(halfThrows: true);

            host.SplitBrancher.OnPartCouple(Couple(KerbalPid, StationPid));

            Assert.False(host.pendingTreeDockMerge);
            Assert.Contains(logLines, l => l.Contains("[WARN][Flight]")
                && l.Contains("OnPartCouple: the split before it could not be finished first"));
        }

        // The claw moves the focus before it couples, so the split is finished before the grab.
        [UnityEntryFact]
        public void ClawGrabWhileASplitWaits_FinishesTheSplitBeforeTheFocusMoves()
        {
            ParsekFlight host = SplitWaitsHost();
            PropertyInfo instance = typeof(ParsekFlight).GetProperty("Instance",
                BindingFlags.Static | BindingFlags.NonPublic);
            instance.SetValue(null, host);
            try
            {
                Part claw = Port(1u, Vessel(KerbalPid, true, null));
                Parsek.Patches.ClawGrabScopePatch.OpenFor(claw, Port(2u, Vessel(StationPid, true, null)), claw);
            }
            finally
            {
                instance.SetValue(null, null);
            }

            Assert.False(host.pendingSplitInProgress);
            Assert.NotNull(host.recorder);
            int split = logLines.FindIndex(l => l.Contains("one-frame deferral (claw grab)"));
            Assert.True(split >= 0 && split < logLines.FindIndex(l => l.Contains("Claw grab opened")));
        }

        [UnityEntryFact]
        public void EvaWhileASplitWaits_FinishesTheSplitAndBranchesTheKerbal()
        {
            const uint EvaPid = 6010u;
            ParsekFlight host = SplitWaitsHost();
            host.pendingSplitRecorder = null; // the ship the kerbal leaves is a background one
            host.preBreakVesselPids = new HashSet<uint> { KerbalPid };
            CelestialBody body = Body("Kerbin", true, 70000.0);
            Vessel kerbal = Vessel(EvaPid, true, body);
            kerbal.vesselName = "Jebediah Kerman";

            // Unity's StartCoroutine at the tail needs a live game.
            Record.Exception(() => host.SplitBrancher.OnCrewOnEva(new GameEvents.FromToAction<Part, Part>(
                Port(1u, Vessel(TugPid, true, body)), Port(2u, kerbal))));

            Assert.Contains(logLines, l => l.Contains("one-frame deferral (OnCrewOnEva)"));
            Assert.Contains(logLines, l => l.Contains("Background-parent EVA detected: 'Jebediah Kerman'"));
            // The waiting break check scans for new vessels: the kerbal is not a piece of it.
            Assert.Contains(EvaPid, host.preBreakVesselPids);
        }

        [UnityEntryFact]
        public void BoardingWhileASplitWaits_FinishesTheSplitAndNotesTheTarget()
        {
            ParsekFlight host = SplitWaitsHost();

            // The promotion at the tail reads the live flown vessel.
            Record.Exception(() => host.SplitBrancher.OnCrewBoardVessel(Couple(KerbalPid, StationPid)));

            Assert.False(host.pendingSplitInProgress);
            Assert.Equal(StationPid, host.pendingBoardingTargetPid);
        }

        // Todo SHIPS-LOST-UNPROVEN-SHAPES: two ships nobody recorded drift together while the
        // first-change watch is on one of them.
        [UnityEntryFact]
        public void DockOfAWatchedUnrecordedShip_IsOfferedToTheWatchBeforeAnythingElse()
        {
            ParsekFlight host = Host();
            host.postSwitchAutoRecord = new ParsekFlight.PostSwitchAutoRecordState { VesselPid = TugPid };

            // Whether the ship is the flown one is asked of the live game, so the start itself
            // throws here; the lane DKN-15 proves it.
            Exception tail = Record.Exception(() => host.SplitBrancher.OnPartCouple(TugDocksIntoStation()));
            Assert.NotNull(tail);
            Assert.Contains(tail.StackTrace.Split('\n'), l => l.Contains("TryStartAtDockOfWatchedVessel"));

            // A dock of two other ships is not the watch's.
            host.postSwitchAutoRecord.VesselPid = KerbalPid;
            host.SplitBrancher.OnPartCouple(TugDocksIntoStation());
            Assert.Contains(logLines, l => l.Contains("dock does not start a recording: decision=NotWatchedVessel"));
            Assert.Contains(logLines, l => l.Contains("onPartCouple: no dock merge armed"));
        }

        // A decoupler does not go through Part.Undock: stock reports it with onPartDeCouple alone.
        [UnityEntryFact]
        public void DecoupleBeforeTheDockIsWritten_WritesTheDockFirst()
        {
            ParsekFlight host = StoppedKerbalHost();
            RecordingTree tree = host.activeTree;
            host.SplitBrancher.OnPartCouple(Couple(KerbalPid, StationPid));
            CelestialBody body = Body("Kerbin", true, 70000.0);

            host.SplitBrancher.OnPartDeCouple(Port(3u, Vessel(TugPid, true, body)));
            Assert.Null(tree.Recordings["kerbal"].TerminalStateValue);

            // The recorder restart at the merge's tail needs a live game.
            Record.Exception(() => host.SplitBrancher.OnPartDeCouple(Port(3u, Vessel(StationPid, true, body))));
            Assert.Equal(TerminalState.Docked, tree.Recordings["kerbal"].TerminalStateValue);
        }

        // A part torn off by force breaks its joint first. Part.Couple's own breaks have no force.
        [UnityEntryFact]
        public void JointBreakBeforeTheDockIsWritten_OnlyAForcedOneWritesTheDockFirst()
        {
            ParsekFlight host = StoppedKerbalHost();
            RecordingTree tree = host.activeTree;
            host.SplitBrancher.OnPartCouple(Couple(KerbalPid, StationPid));
            Part torn = Port(3u, Vessel(StationPid, true, Body("Kerbin", true, 70000.0)));
            PartJoint joint = Alive<PartJoint>();
            typeof(PartJoint).GetField("child", BindingFlags.Instance | BindingFlags.NonPublic).SetValue(joint, torn);
            torn.attachJoint = joint;
            torn.parent = Port(4u, torn.vessel);

            host.SplitBrancher.OnPartJointBreak(joint, 0f);
            Assert.Null(tree.Recordings["kerbal"].TerminalStateValue);

            Record.Exception(() => host.SplitBrancher.OnPartJointBreak(joint, 50f));
            Assert.Equal(TerminalState.Docked, tree.Recordings["kerbal"].TerminalStateValue);
        }

        [Theory]
        [InlineData(true, 7u, 7u, true)]
        [InlineData(true, 7u, 8u, false)]
        [InlineData(false, 7u, 7u, false)]
        [InlineData(true, 0u, 0u, false)]
        public void LeavesShipOfUnwrittenDock_OnlyForTheMergedShip(bool pending, uint merged, uint part, bool expected)
            => Assert.Equal(expected, ParsekFlightSplitBrancher.LeavesShipOfUnwrittenDock(pending, merged, part));

        // The mirror: something leaves the merged ship before the Update that writes the dock down.
        [UnityEntryFact]
        public void UndockBeforeTheDockIsWritten_WritesTheDockFirst()
        {
            ParsekFlight host = StoppedKerbalHost();
            RecordingTree tree = host.activeTree;
            host.SplitBrancher.OnPartCouple(Couple(KerbalPid, StationPid));
            Assert.Null(tree.Recordings["kerbal"].TerminalStateValue);

            // The recorder restart at the merge's tail needs a live game.
            Record.Exception(() => host.SplitBrancher.OnPartUndock(
                Port(3u, Vessel(StationPid, true, Body("Kerbin", true, 70000.0)))));

            Assert.Equal(TerminalState.Docked, tree.Recordings["kerbal"].TerminalStateValue);
        }

        [Theory]
        [InlineData(2u, 3u, 1u, true)]
        [InlineData(1u, 3u, 1u, false)]   // the recorded vessel is absorbed
        [InlineData(2u, 1u, 1u, false)]   // the recorded vessel absorbs
        [InlineData(3u, 3u, 1u, false)]   // already on one vessel: the sides cannot be told apart
        [InlineData(0u, 3u, 1u, false)]
        [InlineData(2u, 0u, 1u, false)]
        [InlineData(2u, 3u, 0u, false)]
        public void IsCoupleBetweenOtherVessels_NeedsTwoKnownOtherShips(
            uint from, uint to, uint recorded, bool expected)
        {
            Assert.Equal(expected, ParsekFlight.IsCoupleBetweenOtherVessels(from, to, recorded));
        }

        // ---------------------------------------------------------------
        // The claw (KSP 1.12.5 ModuleGrappleNode.Grapple).
        // ---------------------------------------------------------------

        private static void SwitchDuringGrab(ParsekFlight host, uint newActivePid)
            => host.OnVesselSwitchComplete(Vessel(newActivePid, true, Body("Kerbin", true, 70000.0)));

        private static ParsekFlight RecordingTugHost()
        {
            ParsekFlight host = Host();
            host.watchMode = new WatchModeController(host);
            host.activeTree = Tree();
            host.activeTree.ActiveRecordingId = "tug";
            host.activeTree.BackgroundMap.Remove(TugPid);
            host.recorder = new FlightRecorder();
            typeof(FlightRecorder).GetProperty("RecordingVesselId").SetValue(host.recorder, TugPid);
            host.recorder.IsRecording = true;
            Parsek.Patches.PhysicsFramePatch.ActiveRecorder = host.recorder;
            return host;
        }

        [UnityEntryFact]
        public void ClawTugAbsorbed_TheFocusSwitchKeepsTheRecorderForTheCouple()
        {
            ParsekFlight host = RecordingTugHost();
            FlightRecorder recorder = host.recorder;
            Part claw = Port(1u, Vessel(TugPid, true, null));
            Part grabbed = Port(2u, Vessel(StationPid, true, null));

            Parsek.Patches.ClawGrabScopePatch.OpenFor(claw, grabbed, dockerSide: claw);
            SwitchDuringGrab(host, StationPid);

            Assert.Same(recorder, host.recorder);
            Assert.True(recorder.IsRecording);
            Assert.False(host.activeTree.BackgroundMap.ContainsKey(TugPid));
            Assert.Equal("tug", host.activeTree.ActiveRecordingId);
            Assert.Contains(logLines, l => l.Contains("[Flight]")
                && l.Contains("claw grab in progress (recordedPid=6002, newPid=6003)"));

            // The couple that follows in the same stock call is not driven here: with a running
            // recorder OnPartCouple samples the live vessel's position and velocity. Lane DKN-1
            // is what proves the switch and the couple together (`Tree merge created: type=Dock`).
        }

        // ---------------------------------------------------------------
        // A Konstruction shipyard's ship gets the focus before it is loaded: stock saves, then reloads
        // the flight scene (todo USI-KONSTRUCTION-AND-MKS, lane PP-149's first flight).
        // ---------------------------------------------------------------

        // catches: the save holds the base as the flown vessel, and the reload waits for it and hangs.
        [UnityEntryFact]
        public void ARecordedBaseThatBuiltAShip_GoesToTheBackgroundBeforeStockSaves()
        {
            ParsekFlight host = RecordingTugHost();
            RecordingTree tree = host.activeTree;

            host.LeaveRecordedShipyardBeforeStockSaves(Vessel(KerbalPid + 100u, true, null));

            Assert.Null(host.recorder);
            Assert.Null(tree.ActiveRecordingId);
            Assert.Equal("tug", tree.BackgroundMap[TugPid]);
            Assert.Null(tree.Recordings["tug"].TerminalStateValue);
            Assert.Contains(logLines, l => l.Contains("[INFO][Shipyard]")
                && l.Contains("The base's recording goes on in the background: rec=tug"));
            // What the save then holds is what the reload resumes around the new ship.
            Assert.Equal(ParsekScenario.LimboDispatchOutcome.VesselSwitchRestore,
                ParsekScenario.ClassifyLimboDispatch(false, PendingTreeState.LimboVesselSwitch));
        }

        [UnityEntryFact]
        public void ABaseWhoseDockIsStillBeingWritten_KeepsTheFlownRecording()
        {
            ParsekFlight host = RecordingTugHost();
            host.pendingTreeDockMerge = true;

            host.LeaveRecordedShipyardBeforeStockSaves(Vessel(KerbalPid + 100u, true, null));

            Assert.NotNull(host.recorder);
            Assert.Equal("tug", host.activeTree.ActiveRecordingId);
            Assert.Contains(logLines, l => l.Contains("[WARN][Shipyard]") && l.Contains("stays the flown one"));
        }

        [Fact]
        public void ClawPatch_NamesTheAbsorbedSideFromTheDockerSide()
        {
            Part claw = Port(1u, Vessel(TugPid, true, null));
            Part grabbed = Port(2u, Vessel(StationPid, true, null));

            // The claw's ship is absorbed: its own switch is covered, the other way is not.
            Parsek.Patches.ClawGrabScopePatch.OpenFor(claw, grabbed, dockerSide: claw);
            Assert.True(ClawGrabScope.CoversSwitch(TugPid, StationPid));
            Assert.False(ClawGrabScope.CoversSwitch(StationPid, TugPid));

            // The mirror: the player flies the ship a heavier claw tug grabs.
            Parsek.Patches.ClawGrabScopePatch.OpenFor(claw, grabbed, dockerSide: grabbed);
            Assert.True(ClawGrabScope.CoversSwitch(StationPid, TugPid));
            Assert.False(ClawGrabScope.CoversSwitch(TugPid, StationPid));

            // A switch to or from a third ship is an ordinary one.
            Assert.False(ClawGrabScope.CoversSwitch(KerbalPid, TugPid));
            Assert.False(ClawGrabScope.CoversSwitch(StationPid, KerbalPid));

            ClawGrabScope.Close();
            Assert.False(ClawGrabScope.CoversSwitch(StationPid, TugPid));
        }

        [Fact]
        public void ClawGrabsAKerbal_CoversTheSwitchBeforeTheClawIsKnown_ThisFrameOnly()
        {
            Parsek.Patches.ClawGrabKerbalScopePatch.OpenFor(Vessel(KerbalPid, true, null));
            Assert.True(ClawGrabScope.CoversSwitch(KerbalPid, TugPid));
            Assert.False(ClawGrabScope.CoversSwitch(TugPid, StationPid));

            // Left open by a throw: a later real switch is not hidden.
            ClawGrabScope.FrameCountForTesting = 8;
            Assert.False(ClawGrabScope.CoversSwitch(KerbalPid, TugPid));
        }

        // The stock method the patch class's own HarmonyPatch attribute names.
        private static MethodInfo PatchTarget(Type patchClass)
        {
            HarmonyMethod target = patchClass.GetCustomAttributes(typeof(HarmonyPatch), false)
                .Cast<HarmonyPatch>().Single().info;
            MethodInfo method = target.declaringType.GetMethod(target.methodName,
                BindingFlags.Instance | BindingFlags.DeclaredOnly | BindingFlags.Public
                    | BindingFlags.NonPublic,
                null, target.argumentTypes, null);
            Assert.NotNull(method);
            return method;
        }

        [Fact]
        public void ClawPatches_TargetTheStockMethods_AndTheFinalizerClosesTheScope()
        {
            const BindingFlags any = BindingFlags.Instance | BindingFlags.Static
                | BindingFlags.Public | BindingFlags.NonPublic;
            MethodInfo grapple = PatchTarget(typeof(Parsek.Patches.ClawGrabScopePatch));
            Assert.Equal(typeof(ModuleGrappleNode), grapple.DeclaringType);
            Assert.Equal("Grapple", grapple.Name);
            // The prefix binds by these names.
            Assert.Equal(new[] { "other", "dockerSide" },
                Array.ConvertAll(grapple.GetParameters(), p => p.Name));
            MethodInfo onGrapple = PatchTarget(typeof(Parsek.Patches.ClawGrabKerbalScopePatch));
            Assert.Equal(typeof(KerbalEVA), onGrapple.DeclaringType);
            Assert.Equal("OnGrapple", onGrapple.Name);
            Assert.Empty(onGrapple.GetParameters());

            var thrown = new InvalidOperationException("stock threw");
            ClawGrabScope.Open(TugPid, StationPid, 7);
            Assert.True(ClawGrabScope.CoversSwitch(TugPid, StationPid));
            object result = typeof(Parsek.Patches.ClawGrabScopePatch).GetMethod("Finalizer", any)
                .Invoke(null, new object[] { thrown });
            Assert.Same(thrown, result);
            Assert.False(ClawGrabScope.CoversSwitch(TugPid, StationPid));
        }
    }
}
