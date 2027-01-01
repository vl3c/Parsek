using System;
using System.Collections;
using System.Collections.Generic;
using System.Globalization;
using UnityEngine;

namespace Parsek.InGameTests
{
    /// <summary>
    /// Ships that dock, split or let go in one and the same frame (todo
    /// SHIPS-LOST-UNPROVEN-SHAPES): every event of the frame must reach the flight's recordings.
    ///
    /// <para>The cells spawn single-part vessels beside the active one, join them to it, record, and
    /// call stock's own <c>Part.Couple</c> and <c>Part.Undock</c>, the calls docking ports and the
    /// claw end in (docs/dev/research/claw-grapple-coupling-internals.md 1.2 / 2.1), a decoupler's
    /// <c>Part.decouple</c> and a command seat's <c>KerbalEVA.OnDeboardSeat</c>, so KSP raises
    /// its real events in its real order. What a player's keys do is timed over several frames, so
    /// only this makes the same-frame case certain.</para>
    ///
    /// <para>Not covered: the claw's own capture, which moves the focus before it couples
    /// (<c>ClawGrabScopePatch.SettleWaitingSplit</c>, unit tested).</para>
    ///
    /// <para>Isolated tier only: the cells change the active vessel; the baseline quickload after
    /// each restores it.</para>
    /// </summary>
    public sealed class SplitMomentsInGameTest
    {
        private static readonly CultureInfo IC = CultureInfo.InvariantCulture;

        private const string ProbePartName = "probeCoreOcto2.v2";
        // No command part and no resource: a half made of it has nothing to command it.
        private const string DeadPartName = "strutOcto";
        private const string ClawPartName = "GrapplingDevice";
        private const string RockPartName = "PotatoRoid";
        private const string SeatPartName = "seatExternalCmd";
        private const string KerbalPartName = "kerbalEVA";

        private const float RecordingStartTimeoutSeconds = 5f;
        private const float EventTimeoutSeconds = 15f;
        private const int SettleFrames = 5;

        private const string IsolatedOnlyBatchSkipReason =
            "Isolated-run only - spawns vessels, couples them into the ACTIVE vessel and drives a live " +
            "recording. Use Run All + Isolated or the row play button in a disposable FLIGHT session; " +
            "the baseline quickload restores the active vessel afterwards.";

        [InGameTest(Category = "SplitMoments", Scene = GameScenes.FLIGHT,
            AllowBatchExecution = false,
            RestoreBatchFlightBaselineAfterExecution = true,
            BatchSkipReason = IsolatedOnlyBatchSkipReason,
            Description = "A ship undocks from the recorded ship and another docks with it in the same frame: " +
                "the undock branch is written first, the dock branch second, and the ship that left, the " +
                "ship that came and the joined ship are all in the tree")]
        public IEnumerator DockInTheFrameOfAnUndock_RecordsBoth()
        {
            var cell = new Cell("dock-after-undock");
            try
            {
                IEnumerator step = cell.Begin();
                while (step.MoveNext()) yield return step.Current;

                step = cell.Spawn(ProbePartName, VesselType.Probe, 30.0);
                while (step.MoveNext()) yield return step.Current;
                Part leaving = cell.LastPart;
                step = cell.Spawn(ProbePartName, VesselType.Probe, 45.0);
                while (step.MoveNext()) yield return step.Current;
                Part coming = cell.LastPart;
                uint comingPid = coming.vessel.persistentId;

                leaving.Couple(cell.Active.rootPart);
                step = cell.StartRecording();
                while (step.MoveNext()) yield return step.Current;

                Undock(leaving, VesselType.Probe);
                coming.Couple(cell.Active.rootPart);
                uint leftPid = leaving.vessel.persistentId;

                yield return cell.WaitFor(
                    () => cell.CountBranches(BranchPointType.Dock) > 0 && cell.Flight.IsRecording);
                for (int i = 0; i < SettleFrames; i++) yield return null;

                BranchPoint undock = cell.OnlyBranch(BranchPointType.Undock);
                BranchPoint dock = cell.OnlyBranch(BranchPointType.Dock);
                InGameAssert.IsTrue(
                    dock.ParentRecordingIds.Exists(id => undock.ChildRecordingIds.Contains(id)),
                    "the dock must join a recording the undock started");
                cell.AssertRecorded(leftPid, "the ship that undocked");
                InGameAssert.AreEqual(comingPid, dock.TargetVesselPersistentId,
                    "the dock must name the ship that came");
                InGameAssert.IsTrue(cell.Flight.IsRecording, "the joined ship must still be recorded");
                cell.Pass($"leftPid={leftPid.ToString(IC)} dockedPid={comingPid.ToString(IC)}");
            }
            finally
            {
                cell.Teardown();
            }
        }

        [InGameTest(Category = "SplitMoments", Scene = GameScenes.FLIGHT,
            AllowBatchExecution = false,
            RestoreBatchFlightBaselineAfterExecution = true,
            BatchSkipReason = IsolatedOnlyBatchSkipReason,
            Description = "A ship docks with the recorded ship and another undocks from it in the same frame: " +
                "the dock branch is written first and the ship that left gets its own recording")]
        public IEnumerator UndockInTheFrameOfADock_RecordsBoth()
        {
            var cell = new Cell("undock-after-dock");
            try
            {
                IEnumerator step = cell.Begin();
                while (step.MoveNext()) yield return step.Current;

                step = cell.Spawn(ProbePartName, VesselType.Probe, 30.0);
                while (step.MoveNext()) yield return step.Current;
                Part leaving = cell.LastPart;
                step = cell.Spawn(ProbePartName, VesselType.Probe, 45.0);
                while (step.MoveNext()) yield return step.Current;
                Part coming = cell.LastPart;
                uint comingPid = coming.vessel.persistentId;

                leaving.Couple(cell.Active.rootPart);
                step = cell.StartRecording();
                while (step.MoveNext()) yield return step.Current;

                coming.Couple(cell.Active.rootPart);
                Undock(leaving, VesselType.Probe);
                uint leftPid = leaving.vessel.persistentId;

                yield return cell.WaitFor(
                    () => cell.CountBranches(BranchPointType.Undock) > 0 && cell.Flight.IsRecording);
                for (int i = 0; i < SettleFrames; i++) yield return null;

                BranchPoint dock = cell.OnlyBranch(BranchPointType.Dock);
                BranchPoint undock = cell.OnlyBranch(BranchPointType.Undock);
                InGameAssert.IsTrue(
                    undock.ParentRecordingIds.Exists(id => dock.ChildRecordingIds.Contains(id)),
                    "the undock must split the recording the dock started");
                cell.AssertRecorded(leftPid, "the ship that undocked");
                InGameAssert.AreEqual(comingPid, dock.TargetVesselPersistentId,
                    "the dock must name the ship that came");
                cell.Pass($"leftPid={leftPid.ToString(IC)} dockedPid={comingPid.ToString(IC)}");
            }
            finally
            {
                cell.Teardown();
            }
        }

        [InGameTest(Category = "SplitMoments", Scene = GameScenes.FLIGHT,
            AllowBatchExecution = false,
            RestoreBatchFlightBaselineAfterExecution = true,
            BatchSkipReason = IsolatedOnlyBatchSkipReason,
            Description = "The recorded ship lets go of two halves with no command part in the same frame: " +
                "each gets one debris recording marked as an undocked half, and the ship's own goes on")]
        public IEnumerator TwoDeadHalvesLetGoInOneFrame_AreBothRecordedAndMarked()
        {
            var cell = new Cell("two-dead-halves");
            try
            {
                IEnumerator step = cell.Begin();
                while (step.MoveNext()) yield return step.Current;

                step = cell.Spawn(DeadPartName, VesselType.Debris, 30.0);
                while (step.MoveNext()) yield return step.Current;
                Part first = cell.LastPart;
                step = cell.Spawn(DeadPartName, VesselType.Debris, 45.0);
                while (step.MoveNext()) yield return step.Current;
                Part second = cell.LastPart;

                first.Couple(cell.Active.rootPart);
                second.Couple(cell.Active.rootPart);
                step = cell.StartRecording();
                while (step.MoveNext()) yield return step.Current;

                Undock(first, VesselType.Debris);
                Undock(second, VesselType.Debris);
                uint firstPid = first.vessel.persistentId;
                uint secondPid = second.vessel.persistentId;

                yield return cell.WaitFor(
                    () => cell.FindRecording(firstPid) != null && cell.FindRecording(secondPid) != null);
                for (int i = 0; i < SettleFrames; i++) yield return null;

                foreach (uint pid in new[] { firstPid, secondPid })
                {
                    Recording half = cell.AssertRecorded(pid, "a half with no command part");
                    InGameAssert.IsTrue(half.IsDebris, $"half pid={pid.ToString(IC)} must be a debris recording");
                    InGameAssert.IsTrue(half.UndockedHalf, $"half pid={pid.ToString(IC)} must be marked");
                }
                InGameAssert.IsTrue(cell.Flight.IsRecording, "the ship's own recording must go on");
                cell.Pass($"firstPid={firstPid.ToString(IC)} secondPid={secondPid.ToString(IC)}");
            }
            finally
            {
                cell.Teardown();
            }
        }

        [InGameTest(Category = "SplitMoments", Scene = GameScenes.FLIGHT,
            AllowBatchExecution = false,
            RestoreBatchFlightBaselineAfterExecution = true,
            BatchSkipReason = IsolatedOnlyBatchSkipReason,
            Description = "A ship with a claw that holds an asteroid is recorded in the background and lets it " +
                "go: the rock gets one recording of its own that is not debris")]
        public IEnumerator RockLetGoByABackgroundShip_GetsItsOwnRecording()
        {
            var cell = new Cell("background-rock");
            try
            {
                IEnumerator step = cell.Begin();
                while (step.MoveNext()) yield return step.Current;

                step = cell.Spawn(ProbePartName, VesselType.Probe, 30.0);
                while (step.MoveNext()) yield return step.Current;
                Part probe = cell.LastPart;
                step = cell.Spawn(ClawPartName, VesselType.Probe, 45.0);
                while (step.MoveNext()) yield return step.Current;
                Part claw = cell.LastPart;
                step = cell.Spawn(RockPartName, VesselType.SpaceObject, 60.0);
                while (step.MoveNext()) yield return step.Current;
                Part rock = cell.LastPart;

                // Part.Couple hangs the calling part under the other: probe, claw and rock end up one
                // branch below the active vessel's root and leave together.
                probe.Couple(cell.Active.rootPart);
                claw.Couple(probe);
                rock.Couple(claw);
                step = cell.StartRecording();
                while (step.MoveNext()) yield return step.Current;

                Undock(probe, VesselType.Probe);
                uint shipPid = probe.vessel.persistentId;
                yield return cell.WaitFor(() => cell.InBackground(shipPid) && cell.Flight.IsRecording);
                InGameAssert.IsTrue(cell.InBackground(shipPid),
                    "the ship with the claw must be recorded in the background before it lets go");
                InGameAssert.AreEqual(shipPid, rock.vessel.persistentId, "the rock must still hang on the claw");
                for (int i = 0; i < SettleFrames; i++) yield return null;

                Undock(rock, VesselType.SpaceObject);
                uint rockPid = rock.vessel.persistentId;
                InGameAssert.AreNotEqual(shipPid, rockPid, "the rock must be a vessel of its own");
                yield return cell.WaitFor(() => cell.FindRecording(rockPid) != null);

                Recording rec = cell.AssertRecorded(rockPid, "the released rock");
                InGameAssert.IsFalse(rec.IsDebris, "a released rock is a branch of its own, never debris");
                cell.Pass($"shipPid={shipPid.ToString(IC)} rockPid={rockPid.ToString(IC)}");
            }
            finally
            {
                cell.Teardown();
            }
        }

        [InGameTest(Category = "SplitMoments", Scene = GameScenes.FLIGHT,
            AllowBatchExecution = false,
            RestoreBatchFlightBaselineAfterExecution = true,
            BatchSkipReason = IsolatedOnlyBatchSkipReason,
            Description = "Nothing records and the first-change watch follows the active ship when another ship " +
                "docks with it: the recording starts with the two still apart and the dock branch names both")]
        public IEnumerator DockOfAWatchedUnrecordedShip_StartsItsRecordingBeforeTheDock()
        {
            var cell = new Cell("watched-dock");
            try
            {
                IEnumerator step = cell.Begin();
                while (step.MoveNext()) yield return step.Current;

                step = cell.Spawn(ProbePartName, VesselType.Probe, 30.0);
                while (step.MoveNext()) yield return step.Current;
                Part coming = cell.LastPart;
                uint comingPid = coming.vessel.persistentId;
                uint activePid = cell.Active.persistentId;

                cell.SetFirstChangeWatch(true);
                cell.Flight.PostSwitchAutoRecorder.ArmPostSwitchAutoRecord(
                    cell.Active, "SplitMoments", trackedInActiveTree: false, freshStartParentRecordingId: null);
                // No frame passes between the arming and the dock: nothing else can be the first change.
                coming.Couple(cell.Active.rootPart);

                yield return cell.WaitFor(
                    () => cell.CountBranches(BranchPointType.Dock) > 0 && cell.Flight.IsRecording);
                for (int i = 0; i < SettleFrames; i++) yield return null;

                BranchPoint dock = cell.OnlyBranch(BranchPointType.Dock);
                InGameAssert.AreEqual(comingPid, dock.TargetVesselPersistentId,
                    "the dock must name the ship that came");
                InGameAssert.AreEqual(1, dock.ParentRecordingIds.Count, "the dock ends the watched ship's own leg");
                Recording before = cell.RecordingById(dock.ParentRecordingIds[0]);
                InGameAssert.IsNotNull(before, "the watched ship's leg before the dock must be kept");
                InGameAssert.AreEqual(activePid, before.VesselPersistentId, "the leg before the dock is the watched ship's");
                InGameAssert.IsTrue(cell.Flight.IsRecording, "the joined ship must be recorded");
                cell.Pass($"watchedPid={activePid.ToString(IC)} dockedPid={comingPid.ToString(IC)}");
            }
            finally
            {
                cell.Teardown();
            }
        }

        [InGameTest(Category = "SplitMoments", Scene = GameScenes.FLIGHT,
            AllowBatchExecution = false,
            RestoreBatchFlightBaselineAfterExecution = true,
            BatchSkipReason = IsolatedOnlyBatchSkipReason,
            Description = "Nothing records and the first-change watch follows the active ship when one ship " +
                "undocks from it and another docks with it in the same frame: the ship that left is recorded too")]
        public IEnumerator UndockAndDockOfAWatchedUnrecordedShip_RecordsAllThree()
        {
            var cell = new Cell("watched-undock-dock");
            try
            {
                IEnumerator step = cell.Begin();
                while (step.MoveNext()) yield return step.Current;

                step = cell.Spawn(ProbePartName, VesselType.Probe, 30.0);
                while (step.MoveNext()) yield return step.Current;
                Part leaving = cell.LastPart;
                step = cell.Spawn(ProbePartName, VesselType.Probe, 45.0);
                while (step.MoveNext()) yield return step.Current;
                Part coming = cell.LastPart;
                uint comingPid = coming.vessel.persistentId;
                leaving.Couple(cell.Active.rootPart);
                for (int i = 0; i < SettleFrames; i++) yield return null;

                cell.SetFirstChangeWatch(true);
                cell.Flight.PostSwitchAutoRecorder.ArmPostSwitchAutoRecord(
                    cell.Active, "SplitMoments", trackedInActiveTree: false, freshStartParentRecordingId: null);
                Undock(leaving, VesselType.Probe);
                coming.Couple(cell.Active.rootPart);
                uint leftPid = leaving.vessel.persistentId;

                yield return cell.WaitFor(
                    () => cell.CountBranches(BranchPointType.Dock) > 0 && cell.Flight.IsRecording);
                for (int i = 0; i < SettleFrames; i++) yield return null;

                cell.AssertRecorded(leftPid, "the ship that undocked");
                InGameAssert.AreEqual(comingPid, cell.OnlyBranch(BranchPointType.Dock).TargetVesselPersistentId,
                    "the dock must name the ship that came");
                InGameAssert.IsTrue(cell.Flight.IsRecording, "the joined ship must be recorded");
                cell.Pass($"leftPid={leftPid.ToString(IC)} dockedPid={comingPid.ToString(IC)}");
            }
            finally
            {
                cell.Teardown();
            }
        }

        [InGameTest(Category = "SplitMoments", Scene = GameScenes.FLIGHT,
            AllowBatchExecution = false,
            RestoreBatchFlightBaselineAfterExecution = true,
            BatchSkipReason = IsolatedOnlyBatchSkipReason,
            Description = "Nothing records and the first-change watch follows the active ship when another ship " +
                "undocks from it and it docks back into that ship at once: the joined ship is recorded once")]
        public IEnumerator WatchedShipDocksBackIntoTheShipThatLeft_IsRecordedOnce()
        {
            var cell = new Cell("watched-dock-back");
            try
            {
                IEnumerator step = cell.Begin();
                while (step.MoveNext()) yield return step.Current;

                step = cell.Spawn(ProbePartName, VesselType.Probe, 30.0);
                while (step.MoveNext()) yield return step.Current;
                Part leaving = cell.LastPart;
                leaving.Couple(cell.Active.rootPart);
                for (int i = 0; i < SettleFrames; i++) yield return null;

                cell.SetFirstChangeWatch(true);
                cell.Flight.PostSwitchAutoRecorder.ArmPostSwitchAutoRecord(
                    cell.Active, "SplitMoments", trackedInActiveTree: false, freshStartParentRecordingId: null);
                Undock(leaving, VesselType.Probe);
                uint joinedPid = leaving.vessel.persistentId;
                uint absorbedPid = cell.Active.persistentId;
                cell.Active.rootPart.Couple(leaving);
                // As ModuleDockingNode.DockToVessel does when the active ship is the one absorbed.
                FlightGlobals.ForceSetActiveVessel(leaving.vessel);

                yield return cell.WaitFor(
                    () => cell.CountBranches(BranchPointType.Dock) > 0 && cell.Flight.IsRecording);
                for (int i = 0; i < SettleFrames; i++) yield return null;

                cell.OnlyBranch(BranchPointType.Dock);
                cell.AssertRecorded(joinedPid, "the joined ship");
                cell.AssertRecorded(absorbedPid, "the ship that docked back");
                InGameAssert.IsFalse(cell.InBackground(joinedPid),
                    "the joined ship is recorded by the live recorder and may not be a background ship too");
                InGameAssert.IsTrue(cell.Flight.IsRecording, "the joined ship must be recorded");
                cell.Pass($"joinedPid={joinedPid.ToString(IC)} absorbedPid={absorbedPid.ToString(IC)}");
            }
            finally
            {
                cell.Teardown();
            }
        }

        [InGameTest(Category = "SplitMoments", Scene = GameScenes.FLIGHT,
            AllowBatchExecution = false,
            RestoreBatchFlightBaselineAfterExecution = true,
            BatchSkipReason = IsolatedOnlyBatchSkipReason,
            Description = "A ship docks with the recorded ship and a part with a probe core is decoupled from it in the " +
                "same frame: the dock branch is written first and the piece gets its own recording")]
        public IEnumerator DecoupleInTheFrameOfADock_RecordsBoth()
        {
            var cell = new Cell("decouple-after-dock");
            try
            {
                IEnumerator step = cell.Begin();
                while (step.MoveNext()) yield return step.Current;

                step = cell.Spawn(ProbePartName, VesselType.Probe, 30.0);
                while (step.MoveNext()) yield return step.Current;
                Part leaving = cell.LastPart;
                step = cell.Spawn(ProbePartName, VesselType.Probe, 45.0);
                while (step.MoveNext()) yield return step.Current;
                Part coming = cell.LastPart;
                uint comingPid = coming.vessel.persistentId;

                leaving.Couple(cell.Active.rootPart);
                step = cell.StartRecording();
                while (step.MoveNext()) yield return step.Current;

                coming.Couple(cell.Active.rootPart);
                // What a decoupler's Decouple() ends in.
                leaving.decouple();
                uint leftPid = leaving.vessel.persistentId;
                InGameAssert.IsTrue(leftPid != cell.Active.persistentId, "setup: the part did not come off");

                yield return cell.WaitFor(
                    () => cell.CountBranches(BranchPointType.Dock) > 0 && cell.FindRecording(leftPid) != null
                        && cell.Flight.IsRecording);
                for (int i = 0; i < SettleFrames; i++) yield return null;

                BranchPoint dock = cell.OnlyBranch(BranchPointType.Dock);
                cell.AssertRecorded(leftPid, "the piece that was decoupled");
                InGameAssert.AreEqual(comingPid, dock.TargetVesselPersistentId,
                    "the dock must name the ship that came");
                InGameAssert.IsTrue(cell.Flight.IsRecording, "the joined ship must still be recorded");
                cell.Pass($"leftPid={leftPid.ToString(IC)} dockedPid={comingPid.ToString(IC)}");
            }
            finally
            {
                cell.Teardown();
            }
        }

        [InGameTest(Category = "SplitMoments", Scene = GameScenes.FLIGHT,
            AllowBatchExecution = false,
            RestoreBatchFlightBaselineAfterExecution = true,
            BatchSkipReason = IsolatedOnlyBatchSkipReason,
            Description = "Two kerbals leave the command seats of the recorded ship in the same frame, as one action " +
                "group key does it: each gets an EVA branch of his own, and the second one's is the live recording")]
        public IEnumerator TwoKerbalsLeaveTheirSeatsInOneFrame_RecordsBoth()
        {
            var cell = new Cell("two-seats");
            try
            {
                IEnumerator step = cell.Begin();
                while (step.MoveNext()) yield return step.Current;

                var kerbals = new KerbalEVA[2];
                for (int k = 0; k < kerbals.Length; k++)
                {
                    step = cell.Spawn(SeatPartName, VesselType.Debris, 30.0 + 30.0 * k);
                    while (step.MoveNext()) yield return step.Current;
                    Part seat = cell.LastPart;
                    step = cell.SpawnKerbal(45.0 + 30.0 * k);
                    while (step.MoveNext()) yield return step.Current;
                    kerbals[k] = cell.LastPart.FindModuleImplementing<KerbalEVA>();
                    seat.Couple(cell.Active.rootPart);
                    step = cell.BoardSeat(kerbals[k], seat.FindModuleImplementing<KerbalSeat>());
                    while (step.MoveNext()) yield return step.Current;
                }
                step = cell.StartRecording();
                while (step.MoveNext()) yield return step.Current;

                // KerbalSeat.LeaveSeat, the seat's action, calls exactly this.
                kerbals[0].OnDeboardSeat();
                kerbals[1].OnDeboardSeat();
                uint firstPid = kerbals[0].vessel.persistentId;
                uint secondPid = kerbals[1].vessel.persistentId;
                InGameAssert.IsTrue(firstPid != cell.Active.persistentId && secondPid != cell.Active.persistentId
                    && firstPid != secondPid, "setup: the kerbals did not leave their seats");

                yield return cell.WaitFor(
                    () => cell.CountBranches(BranchPointType.EVA) > 1 && cell.Flight.IsRecording);
                for (int i = 0; i < SettleFrames; i++) yield return null;

                InGameAssert.AreEqual(2, cell.CountBranches(BranchPointType.EVA), "each kerbal needs his own EVA branch");
                InGameAssert.AreEqual(0, cell.CountBranches(BranchPointType.Undock), "a seat left is never an undock");
                Recording first = cell.AssertRecorded(firstPid, "the first kerbal");
                Recording second = cell.AssertRecorded(secondPid, "the second kerbal");
                InGameAssert.IsTrue(!string.IsNullOrEmpty(first.EvaCrewName) && !string.IsNullOrEmpty(second.EvaCrewName),
                    "both recordings must name their kerbal");
                InGameAssert.IsTrue(cell.InBackground(firstPid) && cell.InBackground(cell.Active.persistentId),
                    "the first kerbal and the ship must go on in the background");
                InGameAssert.IsTrue(cell.Flight.IsRecording && !cell.InBackground(secondPid),
                    "the second kerbal has the focus and must be the live recording");
                cell.Pass($"firstPid={firstPid.ToString(IC)} secondPid={secondPid.ToString(IC)}");
            }
            finally
            {
                cell.Teardown();
            }
        }

        [InGameTest(Category = "SplitMoments", Scene = GameScenes.FLIGHT,
            AllowBatchExecution = false,
            RestoreBatchFlightBaselineAfterExecution = true,
            BatchSkipReason = IsolatedOnlyBatchSkipReason,
            Description = "A kerbal leaves the command seat of the ship in front while nothing records it and the " +
                "flight follows it in the background: one EVA branch, one recording of him, no undock branch")]
        public IEnumerator KerbalLeavesTheSeatOfAnUnrecordedShip_RecordedOnce()
            => SeatOfTheUnrecordedShip("unrecorded-seat", probeLeavesToo: false);

        [InGameTest(Category = "SplitMoments", Scene = GameScenes.FLIGHT,
            AllowBatchExecution = false,
            RestoreBatchFlightBaselineAfterExecution = true,
            BatchSkipReason = IsolatedOnlyBatchSkipReason,
            Description = "The same, and a probe undocks from that ship in the same frame, after him: the probe's " +
                "undock branch and his EVA branch are both written")]
        public IEnumerator KerbalAndAProbeLeaveAnUnrecordedShipInOneFrame_RecordsBoth()
            => SeatOfTheUnrecordedShip("unrecorded-seat-and-undock", probeLeavesToo: true);

        private static IEnumerator SeatOfTheUnrecordedShip(string name, bool probeLeavesToo)
        {
            var cell = new Cell(name);
            try
            {
                IEnumerator step = cell.Begin();
                while (step.MoveNext()) yield return step.Current;

                Part second = null;
                if (probeLeavesToo)
                {
                    step = cell.Spawn(ProbePartName, VesselType.Probe, 75.0);
                    while (step.MoveNext()) yield return step.Current;
                    second = cell.LastPart;
                    second.Couple(cell.Active.rootPart);
                }
                step = cell.SeatKerbalOn(cell.Active.rootPart, 30.0);
                while (step.MoveNext()) yield return step.Current;
                KerbalEVA kerbal = cell.SeatedKerbal;
                step = cell.FollowTheShipInFrontUnrecorded();
                while (step.MoveNext()) yield return step.Current;

                kerbal.OnDeboardSeat();
                if (probeLeavesToo)
                    Undock(second, VesselType.Probe);
                uint kerbalPid = kerbal.vessel.persistentId;
                InGameAssert.AreNotEqual(cell.Active.persistentId, kerbalPid, "setup: the kerbal did not leave his seat");

                yield return cell.WaitFor(() => cell.CountBranches(BranchPointType.EVA) > 0 && cell.Flight.IsRecording);
                for (int i = 0; i < SettleFrames; i++) yield return null;

                InGameAssert.AreEqual(probeLeavesToo ? 2 : 1, cell.CountBranches(BranchPointType.Undock),
                    "only the probes undocked: a seat left is never an undock");
                if (probeLeavesToo)
                    cell.AssertRecorded(second.vessel.persistentId, "the probe that left with him");
                cell.AssertEva(kerbalPid);
                InGameAssert.AreEqual(1, cell.CountBranches(BranchPointType.EVA), "the flight must have exactly one EVA branch");
                InGameAssert.IsTrue(cell.Flight.IsRecording && !cell.InBackground(kerbalPid)
                    && cell.InBackground(cell.Active.persistentId),
                    "the kerbal has the focus and must be the live recording, his ship goes on in the background");
                cell.Pass($"kerbalPid={kerbalPid.ToString(IC)}");
            }
            finally
            {
                cell.Teardown();
            }
        }

        [InGameTest(Category = "SplitMoments", Scene = GameScenes.FLIGHT,
            AllowBatchExecution = false,
            RestoreBatchFlightBaselineAfterExecution = true,
            BatchSkipReason = IsolatedOnlyBatchSkipReason,
            Description = "Two kerbals come off the command seats of the ship in front in one frame, without the " +
                "focus, while nothing records it: an EVA branch and one recording each, and the ship recorded live")]
        public IEnumerator TwoKerbalsThrownOffAnUnrecordedShip_RecordsEachOnce()
        {
            var cell = new Cell("two-thrown-off-front");
            try
            {
                IEnumerator step = cell.Begin();
                while (step.MoveNext()) yield return step.Current;

                var kerbals = new KerbalEVA[2];
                for (int k = 0; k < kerbals.Length; k++)
                {
                    step = cell.SeatKerbalOn(cell.Active.rootPart, 30.0 + 30.0 * k);
                    while (step.MoveNext()) yield return step.Current;
                    kerbals[k] = cell.SeatedKerbal;
                }
                step = cell.FollowTheShipInFrontUnrecorded();
                while (step.MoveNext()) yield return step.Current;

                Undock(kerbals[0].part, VesselType.EVA);
                Undock(kerbals[1].part, VesselType.EVA);
                uint firstPid = kerbals[0].vessel.persistentId;
                uint secondPid = kerbals[1].vessel.persistentId;

                yield return cell.WaitFor(() => cell.CountBranches(BranchPointType.EVA) > 1 && cell.Flight.IsRecording);
                for (int i = 0; i < SettleFrames; i++) yield return null;

                InGameAssert.AreEqual(1, cell.CountBranches(BranchPointType.Undock),
                    "only the probe undocked: a seat left is never an undock");
                InGameAssert.AreEqual(2, cell.CountBranches(BranchPointType.EVA), "each kerbal needs his own EVA branch");
                cell.AssertEva(firstPid);
                cell.AssertEva(secondPid);
                InGameAssert.IsTrue(cell.Flight.IsRecording && !cell.InBackground(cell.Active.persistentId)
                    && cell.InBackground(firstPid) && cell.InBackground(secondPid),
                    "the ship keeps the focus and must be the live recording alone, the kerbals go on in the background");
                cell.Pass($"firstPid={firstPid.ToString(IC)} secondPid={secondPid.ToString(IC)}");
            }
            finally
            {
                cell.Teardown();
            }
        }

        [InGameTest(Category = "SplitMoments", Scene = GameScenes.FLIGHT,
            AllowBatchExecution = false,
            RestoreBatchFlightBaselineAfterExecution = true,
            BatchSkipReason = IsolatedOnlyBatchSkipReason,
            Description = "A kerbal comes off the command seat of a ship nobody flies, without the focus, as a bump " +
                "throws him out: one EVA branch off that ship, one recording that names him, no rewind point")]
        public IEnumerator KerbalThrownOffABackgroundShip_IsAnEva()
            => ThrownOffABackgroundShip("thrown-off-seat", probeLeavesToo: false);

        [InGameTest(Category = "SplitMoments", Scene = GameScenes.FLIGHT,
            AllowBatchExecution = false,
            RestoreBatchFlightBaselineAfterExecution = true,
            BatchSkipReason = IsolatedOnlyBatchSkipReason,
            Description = "The same, and a probe undocks from that ship in the same frame, after him: an undock " +
                "branch for the probe, an EVA branch for the kerbal, one recording each")]
        public IEnumerator KerbalAndAProbeLeaveABackgroundShipInOneFrame_RecordsBoth()
            => ThrownOffABackgroundShip("thrown-off-seat-and-undock", probeLeavesToo: true);

        private static IEnumerator ThrownOffABackgroundShip(string name, bool probeLeavesToo)
        {
            var cell = new Cell(name);
            try
            {
                IEnumerator step = cell.Begin();
                while (step.MoveNext()) yield return step.Current;

                step = cell.Spawn(ProbePartName, VesselType.Probe, 60.0);
                while (step.MoveNext()) yield return step.Current;
                Part ship = cell.LastPart;
                ship.Couple(cell.Active.rootPart);
                Part second = null;
                if (probeLeavesToo)
                {
                    step = cell.Spawn(ProbePartName, VesselType.Probe, 75.0);
                    while (step.MoveNext()) yield return step.Current;
                    second = cell.LastPart;
                    second.Couple(ship);
                }
                step = cell.SeatKerbalOn(ship, 30.0);
                while (step.MoveNext()) yield return step.Current;
                KerbalEVA kerbal = cell.SeatedKerbal;
                step = cell.StartRecording();
                while (step.MoveNext()) yield return step.Current;

                Undock(ship, VesselType.Probe);
                uint shipPid = ship.vessel.persistentId;
                yield return cell.WaitFor(() => cell.InBackground(shipPid) && cell.Flight.IsRecording);
                InGameAssert.IsTrue(cell.InBackground(shipPid) && kerbal.vessel == ship.vessel,
                    "setup: the ship with the seated kerbal must be recorded in the background");
                for (int i = 0; i < SettleFrames; i++) yield return null;

                // KerbalEVA.On_stumble ends in this same undock and, unlike the key, moves no focus.
                Undock(kerbal.part, VesselType.EVA);
                if (probeLeavesToo)
                    Undock(second, VesselType.Probe);
                uint kerbalPid = kerbal.vessel.persistentId;
                InGameAssert.AreNotEqual(shipPid, kerbalPid, "setup: the kerbal did not leave his seat");

                yield return cell.WaitFor(() => cell.FindRecording(kerbalPid) != null);
                for (int i = 0; i < SettleFrames; i++) yield return null;

                InGameAssert.AreEqual(probeLeavesToo ? 2 : 1, cell.CountBranches(BranchPointType.Undock),
                    "only the ship and the probe undocked: a seat left is never an undock");
                if (probeLeavesToo)
                    cell.AssertRecorded(second.vessel.persistentId, "the probe that left with him");
                cell.AssertEva(kerbalPid);
                InGameAssert.IsTrue(cell.InBackground(kerbalPid) && cell.InBackground(shipPid) && cell.Flight.IsRecording,
                    "the kerbal and his ship must go on in the background beside the live recording");
                cell.Pass($"shipPid={shipPid.ToString(IC)} kerbalPid={kerbalPid.ToString(IC)}");
            }
            finally
            {
                cell.Teardown();
            }
        }

        private static void Undock(Part part, VesselType type)
        {
            part.Undock(new DockedVesselInfo
            {
                name = "SplitMoments " + part.partInfo.name,
                vesselType = type,
                rootPartUId = part.flightID
            });
        }

        /// <summary>One cell's flight, its spawned parts and its reads of the tree.</summary>
        private sealed class Cell
        {
            private readonly string name;
            private readonly List<Part> spawned = new List<Part>();

            private bool? firstChangeWatchBefore;

            internal ParsekFlight Flight;
            internal Vessel Active;
            internal Part LastPart;

            internal Cell(string name)
            {
                this.name = name;
            }

            private RecordingTree Tree => Flight.ActiveTreeForSerialization;

            internal IEnumerator Begin()
            {
                IEnumerator unpack = LogisticsOriginDebitRuntimeTests.WaitForActiveVesselUnpack();
                while (unpack.MoveNext()) yield return unpack.Current;

                Flight = ParsekFlight.Instance;
                if (Flight == null)
                    InGameAssert.Skip("ParsekFlight.Instance is null; FLIGHT scene controller required");
                Active = FlightGlobals.ActiveVessel;
                if (Active == null || !Active.loaded || Active.packed || Active.isEVA)
                    InGameAssert.Skip("needs a loaded, unpacked active vessel that is not a kerbal");
                if (Active.LandedOrSplashed)
                    InGameAssert.Skip("needs an active vessel in space: a part let go over ground falls");
                // The watch would start a recording at the couples that build the cell's ship.
                SetFirstChangeWatch(false);
                StopAndDiscard("setup");
                InGameAssert.IsTrue(!Flight.IsRecording && Tree == null,
                    "setup: no recording may run before the cell starts its own");
            }

            internal void SetFirstChangeWatch(bool on)
            {
                ParsekSettings settings = ParsekSettings.Current;
                if (settings == null)
                    InGameAssert.Skip("ParsekSettings.Current is null");
                if (!firstChangeWatchBefore.HasValue)
                    firstChangeWatchBefore = settings.autoRecordOnFirstModificationAfterSwitch;
                settings.autoRecordOnFirstModificationAfterSwitch = on;
            }

            internal Recording RecordingById(string id)
            {
                Recording rec = null;
                return Tree != null && Tree.Recordings.TryGetValue(id, out rec) ? rec : null;
            }

            internal IEnumerator SpawnKerbal(double offsetMeters)
            {
                ProtoCrewMember crew = HighLogic.CurrentGame.CrewRoster.GetNewKerbal(ProtoCrewMember.KerbalType.Crew);
                crew.rosterStatus = ProtoCrewMember.RosterStatus.Assigned;
                return Spawn(KerbalPartName, VesselType.EVA, offsetMeters, part => part.AddValue("crew", crew.name));
            }

            internal KerbalEVA SeatedKerbal;

            internal IEnumerator SeatKerbalOn(Part parent, double offsetMeters)
            {
                IEnumerator step = Spawn(SeatPartName, VesselType.Debris, offsetMeters);
                while (step.MoveNext()) yield return step.Current;
                Part seat = LastPart;
                step = SpawnKerbal(offsetMeters + 15.0);
                while (step.MoveNext()) yield return step.Current;
                SeatedKerbal = LastPart.FindModuleImplementing<KerbalEVA>();
                seat.Couple(parent);
                step = BoardSeat(SeatedKerbal, seat.FindModuleImplementing<KerbalSeat>());
                while (step.MoveNext()) yield return step.Current;
            }

            /// <summary>
            /// Records, lets a probe go and takes the focus to it and back: with the first-change watch
            /// off the ship in front is then followed in the background and nothing records.
            /// </summary>
            internal IEnumerator FollowTheShipInFrontUnrecorded()
            {
                IEnumerator step = Spawn(ProbePartName, VesselType.Probe, 100.0);
                while (step.MoveNext()) yield return step.Current;
                Part probe = LastPart;
                probe.Couple(Active.rootPart);
                step = StartRecording();
                while (step.MoveNext()) yield return step.Current;
                Undock(probe, VesselType.Probe);
                uint probePid = probe.vessel.persistentId;
                yield return WaitFor(() => InBackground(probePid) && Flight.IsRecording);
                FlightGlobals.ForceSetActiveVessel(probe.vessel);
                for (int i = 0; i < SettleFrames; i++) yield return null;
                FlightGlobals.ForceSetActiveVessel(Active);
                for (int i = 0; i < SettleFrames; i++) yield return null;
                InGameAssert.IsTrue(!Flight.IsRecording && InBackground(Active.persistentId)
                    && FlightGlobals.ActiveVessel == Active,
                    "setup: the ship in front must be followed in the background with nothing recording");
            }

            /// <summary>One recording, named after him, that begins at an EVA branch with no rewind point.</summary>
            internal void AssertEva(uint kerbalPid)
            {
                Recording rec = AssertRecorded(kerbalPid, "the kerbal");
                BranchPoint born = Tree.BranchPoints.Find(bp => bp.ChildRecordingIds.Contains(rec.RecordingId));
                InGameAssert.IsTrue(born != null && born.Type == BranchPointType.EVA
                    && string.IsNullOrEmpty(born.RewindPointId) && !string.IsNullOrEmpty(rec.EvaCrewName),
                    $"the kerbal (pid={kerbalPid.ToString(IC)}) must begin at an EVA branch that names him and has no " +
                    $"rewind point (type={born?.Type.ToString() ?? "none"} rp={born?.RewindPointId ?? "none"})");
            }

            /// <summary>Stock's own boarding, which works from the idle states only.</summary>
            internal IEnumerator BoardSeat(KerbalEVA kerbal, KerbalSeat seat)
            {
                InGameAssert.IsTrue(kerbal != null && seat != null, "setup: no kerbal or no seat was spawned");
                yield return WaitUntil(
                    () => kerbal.fsm != null && kerbal.fsm.Started && kerbal.fsm.CurrentState == kerbal.st_idle_fl,
                    EventTimeoutSeconds, name + " kerbal idle");
                InGameAssert.IsTrue(kerbal.BoardSeat(seat),
                    $"setup: the kerbal could not take the seat (state={kerbal.fsm?.currentStateName ?? "none"})");
                for (int i = 0; i < SettleFrames; i++) yield return null;
                InGameAssert.IsTrue(kerbal.vessel == Active && kerbal.part.parent == seat.part,
                    "setup: the kerbal is not seated on the cell's ship");
            }

            internal IEnumerator Spawn(
                string partName, VesselType type, double offsetMeters, Action<ConfigNode> editPart = null)
            {
                LastPart = null;
                uint pid = GrappleCaptureInGameTest.SpawnSinglePartVessel(
                    partName, $"SplitMoments {name} {partName} {offsetMeters.ToString("F0", IC)}",
                    type, Active, offsetMeters, editPart);
                if (pid == 0u)
                    InGameAssert.Fail($"spawn of '{partName}' failed; see the Spawner lines");
                Vessel live = null;
                IEnumerator wait = GrappleCaptureInGameTest.WaitForSpawnedVesselLive(pid, partName, v => live = v);
                while (wait.MoveNext()) yield return wait.Current;
                if (live == null)
                    InGameAssert.Fail($"spawned '{partName}' pid={pid.ToString(IC)} never became loaded and unpacked");
                LastPart = live.rootPart;
                spawned.Add(LastPart);
            }

            internal IEnumerator StartRecording()
            {
                for (int i = 0; i < SettleFrames; i++) yield return null;
                Flight.StartRecording(suppressStartScreenMessage: true);
                yield return WaitUntil(() => Flight.IsRecording, RecordingStartTimeoutSeconds, name + " recording start");
                InGameAssert.IsTrue(Flight.IsRecording, "the cell's recording did not start");
                for (int i = 0; i < SettleFrames; i++) yield return null;
            }

            internal IEnumerator WaitFor(Func<bool> condition)
            {
                return WaitUntil(condition, EventTimeoutSeconds, name + " recordings");
            }

            internal int CountBranches(BranchPointType type)
            {
                int n = 0;
                if (Tree != null)
                    foreach (BranchPoint bp in Tree.BranchPoints)
                        if (bp.Type == type) n++;
                return n;
            }

            internal BranchPoint OnlyBranch(BranchPointType type)
            {
                InGameAssert.AreEqual(1, CountBranches(type), $"the flight must have exactly one {type} branch");
                return Tree.BranchPoints.Find(bp => bp.Type == type);
            }

            internal bool InBackground(uint pid)
            {
                return Tree != null && Tree.BackgroundMap.ContainsKey(pid);
            }

            internal Recording FindRecording(uint pid)
            {
                if (Tree != null)
                    foreach (Recording rec in Tree.Recordings.Values)
                        if (rec.VesselPersistentId == pid) return rec;
                return null;
            }

            internal Recording AssertRecorded(uint pid, string what)
            {
                int n = 0;
                if (Tree != null)
                    foreach (Recording rec in Tree.Recordings.Values)
                        if (rec.VesselPersistentId == pid) n++;
                InGameAssert.AreEqual(1, n, $"{what} (pid={pid.ToString(IC)}) must have exactly one recording");
                return FindRecording(pid);
            }

            internal void Pass(string detail)
            {
                ParsekLog.Info("TestRunner",
                    $"SplitMoments PASS: cell={name} recordings={Tree.Recordings.Count.ToString(IC)} " +
                    $"branches={Tree.BranchPoints.Count.ToString(IC)} {detail}");
            }

            internal void Teardown()
            {
                if (firstChangeWatchBefore.HasValue && ParsekSettings.Current != null)
                    ParsekSettings.Current.autoRecordOnFirstModificationAfterSwitch = firstChangeWatchBefore.Value;
                try
                {
                    StopAndDiscard("cleanup");
                }
                catch (Exception ex)
                {
                    ParsekLog.Warn("TestRunner",
                        $"SplitMoments cleanup: recording teardown failed ({ex.GetType().Name}: {ex.Message})");
                }
                int destroyed = 0;
                foreach (Part part in spawned)
                {
                    try
                    {
                        // A part still joined to the active vessel goes with the baseline quickload.
                        if (part == null || part.vessel == null || part.vessel == Active
                            || part.vessel == FlightGlobals.ActiveVessel) continue;
                        part.vessel.Die();
                        destroyed++;
                    }
                    catch (Exception ex)
                    {
                        ParsekLog.Warn("TestRunner",
                            $"SplitMoments cleanup: destroying a spawned vessel failed ({ex.GetType().Name}: {ex.Message})");
                    }
                }
                ParsekLog.Verbose("TestRunner",
                    $"SplitMoments cleanup: cell={name} destroyed={destroyed.ToString(IC)} of {spawned.Count.ToString(IC)}");
            }

            private void StopAndDiscard(string when)
            {
                if (Flight == null) return;
                if (Flight.IsRecording)
                    Flight.StopRecording();
                if (Tree != null)
                    Flight.AutoDiscardIdleActiveTree("SplitMoments test " + when);
            }

            private static IEnumerator WaitUntil(Func<bool> condition, float timeoutSeconds, string what)
            {
                float deadline = Time.realtimeSinceStartup + timeoutSeconds;
                while (Time.realtimeSinceStartup < deadline)
                {
                    if (condition())
                        yield break;
                    yield return null;
                }
                ParsekLog.Verbose("TestRunner",
                    $"SplitMoments wait timed out after {timeoutSeconds.ToString("R", IC)}s: {what}");
            }
        }
    }
}
