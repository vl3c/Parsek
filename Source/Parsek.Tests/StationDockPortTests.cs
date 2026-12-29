using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using Parsek.Tests.LoopRules;
using UnityEngine;
using Xunit;
using Xunit.Abstractions;

namespace Parsek.Tests
{
    /// <summary>
    /// The station's port a looped or supply ship docks at (todo TURNED-PORT-VISITS): found in the docked pair's
    /// snapshot, its recorded place on the station's root, and the station's pose moved with the port as it stands now.
    /// </summary>
    [Collection("Sequential")]
    public class StationDockPortTests : IDisposable
    {
        private readonly ITestOutputHelper output;

        public StationDockPortTests(ITestOutputHelper output)
        {
            this.output = output;
            LoopFlight.ResetProduct();
        }

        public void Dispose() => LoopFlight.ResetProduct();

        private static ConfigNode Vessel(params (uint pid, int parent, Vector3 pos, Quaternion rot)[] parts)
        {
            var vessel = new ConfigNode("VESSEL");
            foreach (var p in parts)
            {
                ConfigNode part = vessel.AddNode("PART");
                part.AddValue("persistentId", p.pid.ToString(CultureInfo.InvariantCulture));
                part.AddValue("parent", p.parent.ToString(CultureInfo.InvariantCulture));
                part.AddValue("position", string.Format(CultureInfo.InvariantCulture, "{0:R},{1:R},{2:R}", p.pos.x, p.pos.y, p.pos.z));
                part.AddValue("rotation", string.Format(CultureInfo.InvariantCulture, "{0:R},{1:R},{2:R},{3:R}", p.rot.x, p.rot.y, p.rot.z, p.rot.w));
            }
            return vessel;
        }

        private static readonly Quaternion Q = Quaternion.identity;

        [Fact]
        public void ThePortIsTheStationsPartOnTheJoint_WhicheverSideHoldsTheRoot()
        {
            var ship = new HashSet<uint> { 10u, 11u };
            Assert.Equal(2u, StationDockPort.FindStationSide(Vessel(
                (1u, 0, Vector3.zero, Q), (2u, 0, Vector3.up, Q), (11u, 1, Vector3.up, Q), (10u, 2, Vector3.up, Q)), ship));
            Assert.Equal(2u, StationDockPort.FindStationSide(Vessel(
                (10u, 0, Vector3.zero, Q), (11u, 0, Vector3.up, Q), (2u, 1, Vector3.up, Q), (1u, 2, Vector3.up, Q)), ship));
        }

        // The ship's parts are not known well enough: no port, and the ship is drawn as before.
        [Fact]
        public void WithNoJointOrTwo_ThereIsNoPort()
        {
            ConfigNode pair = Vessel((1u, 0, Vector3.zero, Q), (2u, 0, Vector3.up, Q), (3u, 0, Vector3.up, Q));
            Assert.Equal(0u, StationDockPort.FindStationSide(pair, new HashSet<uint> { 9u }));
            Assert.Equal(0u, StationDockPort.FindStationSide(pair, new HashSet<uint> { 2u, 3u }));
            Assert.Equal(0u, StationDockPort.FindStationSide(pair, new HashSet<uint>()));
            Assert.Equal(0u, StationDockPort.FindStationSide(null, new HashSet<uint> { 2u }));
        }

        [Fact]
        public void TheRecordedPlaceIsReadFromTheRootTheLiveStationHas()
        {
            Quaternion quarter = TrajectoryMath.PureAngleAxis(90f, Vector3.forward);
            // The ship is the pair's root; the station's root part 1 is turned a quarter in it.
            ConfigNode pair = Vessel(
                (10u, 0, Vector3.zero, Q), (2u, 0, new Vector3(0f, 1f, 0f), quarter), (1u, 1, new Vector3(-3f, 1f, 0f), quarter));
            var port = new StationDockPort(pair, new HashSet<uint> { 10u }, pair, Vector3d.zero);
            Assert.Equal(2u, port.PartPid);
            Assert.True(port.TryRecordedPose(1u, out Vector3 pos, out Quaternion rot));
            Assert.InRange((pos - new Vector3(0f, -3f, 0f)).magnitude, 0f, 1e-4f);
            Assert.InRange(TrajectoryMath.ComputeQuaternionAngleDegrees(Q, rot), 0f, 0.05f);
            Assert.False(port.TryRecordedPose(77u, out _, out _));
            Assert.True(port.TryRecordedPose(1u, out _, out _));
        }

        // catches: a station Parsek put back after a rewind, whose parts have new numbers, read as one without that port.
        [Fact]
        public void ARespawnedStationIsKnownByItsNewNumbers()
        {
            ConfigNode pair = Vessel((1u, 0, Vector3.zero, Q), (2u, 0, Vector3.up, Q), (10u, 1, Vector3.up, Q));
            var port = new StationDockPort(pair, new HashSet<uint> { 10u }, pair, Vector3d.zero);
            Assert.False(port.IsPort(502u));
            SpawnIdentityMap.Add(Guid.NewGuid().ToString("N"), null, 0u, null, new Dictionary<uint, uint> { { 1u, 501u }, { 2u, 502u } });
            Assert.True(port.IsPort(502u));
            Assert.True(port.IsPort(2u));
            Assert.False(port.IsPort(501u));
            Assert.True(port.TryRecordedPose(501u, out Vector3 pos, out _));
            Assert.InRange((pos - Vector3.up).magnitude, 0f, 1e-5f);
        }

        // What stood on the recorded port stands on the live one, wherever the station is and however it is turned.
        [Theory]
        [InlineData(1.0)]
        [InlineData(0.5)]
        [InlineData(0.0)]
        public void TheShipFollowsThePort(double weight)
        {
            var stationPos = new Vector3d(1000.0, -500.0, 250.0);
            Quaternion stationRot = TrajectoryMath.PureAngleAxis(40f, new Vector3(1f, 2f, 3f).normalized);
            var recPos = new Vector3(4f, 1f, 0f);
            Quaternion recRot = TrajectoryMath.PureAngleAxis(20f, Vector3.up);
            var livePos = new Vector3(0f, 1f, -4f);
            Quaternion liveRot = TrajectoryMath.PureMultiply(TrajectoryMath.PureAngleAxis(90f, Vector3.up), recRot);
            // The ship on the recorded port, 2 m out along its axis.
            var onPort = new Vector3(0f, 0f, 2f);
            Vector3d offset = recPos + TrajectoryMath.PureRotateVector(recRot, onPort);

            Vector3d pos = stationPos;
            Quaternion rot = stationRot;
            StationPortTurn.Apply(recPos, livePos, StationPortTurn.WayRound(recRot, liveRot, default(Quaternion)), weight, ref pos, ref rot);
            LoopStationAnchor.ResolveLiveAnchoredPose(pos, rot, offset, recRot, out Vector3d ship, out Quaternion shipRot);

            float w = (float)weight;
            Quaternion half = TrajectoryMath.PureMultiply(TrajectoryMath.PureAngleAxis(90f * w, Vector3.up), recRot);
            Vector3 local = Vector3.Lerp(recPos, livePos, w) + TrajectoryMath.PureRotateVector(half, onPort);
            Vector3d expected = stationPos + (Vector3d)TrajectoryMath.PureRotateVector(stationRot, local);
            Assert.InRange((ship - expected).magnitude, 0.0, 1e-3);
            Assert.InRange(TrajectoryMath.ComputeQuaternionAngleDegrees(
                TrajectoryMath.PureMultiply(stationRot, half), shipRot), 0f, 0.1f);
        }

        // catches: a port turned by half a circle on a loaded station, whose joints tremble: half way out the ship stands to
        // one side of the station or the other, a hundred metres apart, and must not change sides from frame to frame.
        [Theory]
        [InlineData(0f, 0f, 1f)]
        [InlineData(0f, 0f, -1f)]
        [InlineData(0.6f, -0.8f, 0f)]
        public void AHalfTurnKeepsToOneSide(float x, float y, float z)
        {
            var axis = new Vector3(x, y, z);
            Quaternion last = default(Quaternion);
            Vector3d? before = null;
            foreach (float degrees in new[] { 160f, 175f, 179.99f, 180.01f, 179.9f, 180.4f, 180f, 185f, 176f, 160f })
            {
                last = StationPortTurn.WayRound(Q, TrajectoryMath.PureAngleAxis(degrees, axis), last);
                Vector3d ship = HalfWayOut(last);
                if (before.HasValue)
                    Assert.InRange((ship - before.Value).magnitude, 0.0, 8.5);
                before = ship;
            }
            // Met there first, with the noise either way: the same side.
            Assert.InRange((HalfWayOut(StationPortTurn.WayRound(Q, TrajectoryMath.PureAngleAxis(179.99f, axis), default(Quaternion)))
                - HalfWayOut(StationPortTurn.WayRound(Q, TrajectoryMath.PureAngleAxis(180.01f, axis), default(Quaternion)))).magnitude, 0.0, 0.1);
            // Well past half a circle it is the shorter way.
            Quaternion other = StationPortTurn.WayRound(Q, TrajectoryMath.PureAngleAxis(210f, axis), last);
            Assert.InRange((HalfWayOut(other) - HalfWayOut(StationPortTurn.WayRound(Q,
                TrajectoryMath.PureAngleAxis(-150f, axis), default(Quaternion)))).magnitude, 0.0, 0.1);
        }

        private static Vector3d HalfWayOut(Quaternion turn)
        {
            Vector3d pos = Vector3d.zero;
            Quaternion rot = Q;
            StationPortTurn.Apply(Vector3.zero, Vector3.zero, turn, 0.5, ref pos, ref rot);
            return pos + (Vector3d)TrajectoryMath.PureRotateVector(rot, new Vector3(35f, 29f, 33f));
        }

        [Fact]
        public void FarAwayTheShipFliesAsRecorded_AndTheTurnComesInWithoutAStep()
        {
            Assert.Equal(1.0, StationPortTurn.Weight(-1.0));
            Assert.Equal(1.0, StationPortTurn.Weight(StationPortTurn.NearMeters));
            Assert.Equal(0.0, StationPortTurn.Weight(StationPortTurn.FarMeters));
            Assert.Equal(0.0, StationPortTurn.Weight(double.NaN));
            double last = 1.0;
            for (double out_ = 0.0; out_ <= 110.0; out_ += 0.5)
            {
                double w = StationPortTurn.Weight(out_);
                Assert.InRange(last - w, 0.0, 0.01);
                last = w;
            }
        }

        [Fact]
        public void AStationThatOnlyFlexesIsNotTurned()
        {
            Assert.False(StationPortTurn.IsTurned(Vector3.up, Q, Vector3.up * 1.02f, TrajectoryMath.PureAngleAxis(0.5f, Vector3.up)));
            Assert.True(StationPortTurn.IsTurned(Vector3.up, Q, Vector3.up * 1.1f, Q));
            Assert.True(StationPortTurn.IsTurned(Vector3.up, Q, Vector3.up, TrajectoryMath.PureAngleAxis(3f, Vector3.up)));
        }

        // On real recordings: the port is found at the dock and at the undock, and the ship's recorded place beside the
        // station is the one the docked pair's snapshot has it at. So the two frames are the same.
        [Theory]
        [InlineData("minmus-station-recorded", false)]
        [InlineData("bdock-relative-recorded", false)]
        [InlineData("station-stay-recorded", true)]
        [InlineData("station-trio-recorded", true)]
        public void OnRecordedFlights_ThePortAndTheShipsPlaceAgree(string name, bool route)
        {
            using (LoopWorld world = LoopWorld.Stock())
            {
                LoopFlight f = LoopFlight.Fixture(world, name);
                f = route ? f.AsRoute() : f.Loop();
                LoopStationApproachPlan plan = f.Unit.StationApproach;
                Recording carrier = f.Committed[plan.CarrierIndex];
                Recording pair = f.Committed[plan.HiddenAfterDockMembers[0]];
                Assert.NotNull(plan.Port);
                Assert.True(GhostPlaybackLogic.TryGetDockOffset(plan, carrier, out Vector3d dock, out _));
                Check("dock", plan.Port, StationLeavePort.SnapshotAtStart(pair), carrier, dock);

                Recording next = plan.DockedHoldNextIndex < 0 ? null : f.Committed[plan.DockedHoldNextIndex];
                BranchPoint undock = next == null ? null : f.Tree.BranchPoints.First(b => b.Id == next.ParentBranchPointId);
                Recording station = undock?.ChildRecordingIds.Select(id => f.Tree.Recordings[id])
                    .FirstOrDefault(r => r.RecordingId != next.RecordingId);
                if (station == null)
                    return;
                StationDockPort left = StationLeavePort.Find(f.Tree, next.RecordingId, station);
                output.WriteLine(name + " leave: " + (left == null ? "none" : left.PartPid.ToString(CultureInfo.InvariantCulture)));
                Assert.NotNull(left);
                Assert.Equal(plan.Port.PartPid, left.PartPid);
            }
        }

        private void Check(string what, StationDockPort port, ConfigNode pair, Recording ship, Vector3d recorded)
        {
            ConfigNode[] parts = pair.GetNodes("PART");
            uint shipRoot = uint.Parse(ship.VesselSnapshot != null
                ? ship.VesselSnapshot.GetNodes("PART")[int.Parse(ship.VesselSnapshot.GetValue("root") ?? "0", CultureInfo.InvariantCulture)].GetValue("persistentId")
                : ship.GhostVisualSnapshot.GetNodes("PART")[0].GetValue("persistentId"), CultureInfo.InvariantCulture);
            // The station's root is the part from which the ship stands as recorded.
            HashSet<uint> shipParts = UndockStationHalf.PartsOf(ship);
            double best = double.MaxValue;
            foreach (ConfigNode part in parts)
            {
                uint pid = uint.Parse(part.GetValue("persistentId"), CultureInfo.InvariantCulture);
                if (shipParts.Contains(pid) || !port.TryRecordedPose(pid, out Vector3 portPos, out _))
                    continue;
                Vector3 onRoot = PoseOn(parts, pid, shipRoot);
                best = Math.Min(best, (onRoot - recorded).magnitude);
            }
            output.WriteLine(what + ": port=" + port.PartPid + " recorded=" + recorded.magnitude.ToString("F2", CultureInfo.InvariantCulture)
                + " m, off by " + best.ToString("F3", CultureInfo.InvariantCulture) + " m");
            Assert.NotEqual(0u, port.PartPid);
            Assert.DoesNotContain(port.PartPid, shipParts);
            Assert.InRange(best, 0.0, 0.1);
        }

        private static Vector3 PoseOn(ConfigNode[] parts, uint rootPid, uint partPid)
        {
            ConfigNode Of(uint pid) => parts.First(p => p.GetValue("persistentId") == pid.ToString(CultureInfo.InvariantCulture));
            GhostVisualBuilder.TryParseVector3(GhostVisualBuilder.GetPartPositionRaw(Of(rootPid)), out Vector3 rootPos);
            GhostVisualBuilder.TryParseQuaternion(GhostVisualBuilder.GetPartRotationRaw(Of(rootPid)), out Quaternion rootRot);
            GhostVisualBuilder.TryParseVector3(GhostVisualBuilder.GetPartPositionRaw(Of(partPid)), out Vector3 pos);
            return TrajectoryMath.PureRotateVector(TrajectoryMath.PureInverse(rootRot), pos - rootPos);
        }
    }
}
