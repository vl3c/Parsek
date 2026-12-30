using System;
using System.Collections.Generic;
using System.Linq;
using Parsek.Reaim;
using Xunit;
using G = Parsek.GhostPlaybackLogic;

namespace Parsek.Tests
{
    /// <summary>
    /// What the map vessel of a ghost is made from and counts from: a tour launch whose climb has no orbit
    /// (<see cref="GhostMapPresence.TrajectoryWithAMapSource"/>) and the mission time stock shows for it
    /// (<see cref="GhostMapPresence.ResolveGhostLaunchUT"/>).
    /// </summary>
    [Collection("Sequential")]
    public class GhostMapMissionTimeTests : IDisposable
    {
        public GhostMapMissionTimeTests()
        {
            ParsekLog.ResetTestOverrides();
            ParsekLog.SuppressLogging = true;
        }

        public void Dispose() => ParsekLog.ResetTestOverrides();

        private static ConfigNode Saved(string launchTime)
        {
            var node = new ConfigNode("VESSEL");
            if (launchTime != null)
                node.AddValue("lct", launchTime);
            return node;
        }

        private static Recording Row(double startUT, double endUT, string endLaunch = null, string startLaunch = null)
        {
            var rec = new Recording
            {
                RecordingId = "row", VesselName = "Ship", ExplicitStartUT = startUT, ExplicitEndUT = endUT,
                VesselSnapshot = endLaunch == null ? null : Saved(endLaunch),
                GhostVisualSnapshot = startLaunch == null ? null : Saved(startLaunch),
            };
            rec.Points.Add(new TrajectoryPoint { ut = startUT, bodyName = "Kerbin" });
            rec.Points.Add(new TrajectoryPoint { ut = endUT, bodyName = "Kerbin" });
            return rec;
        }

        private static G.LoopUnitSet Set(G.LoopUnit unit) => new G.LoopUnitSet(
            new Dictionary<int, G.LoopUnit> { { unit.OwnerIndex, unit } },
            unit.MemberIndices.ToDictionary(i => i, i => unit.OwnerIndex));

        // ---- when the ship left, as recorded -------------------------------------

        [Theory]
        [InlineData("120", "118", 120.0)]    // off the pad after the recording began; the start's was taken on the pad
        [InlineData(null, "118", 118.0)]     // the ship was lost: no end snapshot
        [InlineData("20.5", null, 20.5)]     // a later piece of the flight
        [InlineData("0", null, 100.0)]       // none known
        [InlineData("900", "x", 100.0)]      // after its own end: not this ship's
        [InlineData(null, null, 100.0)]
        public void TheRecordedLaunch_IsTheOneSavedWithTheShip(string end, string start, double expected)
            => Assert.Equal(expected, GhostMapPresence.RecordedLaunchUT(Row(100.0, 400.0, end, start)));

        [Fact]
        public void NoRecording_HasNoLaunch() => Assert.True(double.IsNaN(GhostMapPresence.RecordedLaunchUT(null)));

        // ---- when the ship drawn left, on the live clock -------------------------

        // catches: a flight replayed once counting from the moment its icon was built.
        [Fact]
        public void AFlightReplayedOnce_CountsFromItsRecordedLaunch()
            => Assert.Equal(20.5, GhostMapPresence.ResolveGhostLaunchUT(
                0, Row(100.0, 400.0, "20.5"), null, 250.0, G.LoopUnitSet.Empty));

        // catches: a looped ship counting from the recorded flight, or its count standing at the first run's.
        [Fact]
        public void ALoopedShip_CountsFromTheLaunchOfTheRunItFlies()
        {
            G.LoopUnitSet loops = Set(new G.LoopUnit(0, new[] { 0, 1 }, 100.0, 400.0, 300.0, 1000.0));
            Recording climb = Row(100.0, 250.0, "102"), later = Row(250.0, 400.0, "102"), stage = Row(180.0, 400.0, "180");
            Assert.True(double.IsNaN(GhostMapPresence.ResolveGhostLaunchUT(0, climb, null, 900.0, loops)));
            Assert.Equal(1002.0, GhostMapPresence.ResolveGhostLaunchUT(0, climb, null, 1100.0, loops), 6);
            Assert.Equal(1002.0, GhostMapPresence.ResolveGhostLaunchUT(1, later, null, 1290.0, loops), 6);
            Assert.Equal(1302.0, GhostMapPresence.ResolveGhostLaunchUT(1, later, null, 1500.0, loops), 6);
            Assert.Equal(1380.0, GhostMapPresence.ResolveGhostLaunchUT(1, stage, null, 1500.0, loops), 6);
        }

        // catches: every ship of a mission that overlaps itself counting from the newest launch.
        [Fact]
        public void ACopy_CountsFromItsOwnLaunch()
        {
            G.LoopUnitSet loops = Set(new G.LoopUnit(0, new[] { 0 }, 100.0, 400.0, 300.0, 1000.0, 50.0));
            Recording row = Row(100.0, 400.0, "100");
            for (long cycle = 0; cycle < 5; cycle++)
                Assert.Equal(1000.0 + 50.0 * cycle, GhostMapPresence.ResolveGhostLaunchUT(0, row, cycle, 1210.0, loops), 6);
        }

        // catches: laps that the loop leaves out counted as flown before a stage came off.
        [Fact]
        public void CutLaps_AreNotCounted()
        {
            var unit = new G.LoopUnit(0, new[] { 0 }, 100.0, 400.0, 300.0, 1000.0, 300.0, null, null, null, null,
                loiterCuts: new[] { new G.LoopCut { StartUT = 150.0, LengthSeconds = 50.0 } });
            Assert.Equal(1000.0, G.LiveUTOfARecordedLaunch(unit, null, 1200.0, 100.0), 6);
            Assert.Equal(1130.0, G.LiveUTOfARecordedLaunch(unit, null, 1200.0, 280.0), 6);
        }

        // ---- what the flight map makes the vessel from ---------------------------

        private static ReaimedTrajectory Launch(Recording rec, params OrbitSegment[] orbits) => new ReaimedTrajectory(
            rec, new List<OrbitSegment>(orbits), null, 0.0, null, null, double.NaN, 450.0, 0.0);

        // catches: a tour's climb with no map vessel in flight, so no line where it waits at its end (todo
        // LOOP-WAIT-ON-A-ROW-WITHOUT-ORBIT-NO-LINE).
        [Fact]
        public void AClimbWithoutAnOrbit_IsReadFromItsRecording()
        {
            Recording rec = Row(100.0, 400.0);
            ReaimedTrajectory drawn = Launch(rec);
            Assert.Empty(drawn.Points);
            Assert.Same(rec, GhostMapPresence.TrajectoryWithAMapSource(drawn));
        }

        [Fact]
        public void APieceWithAnOrbit_OrWithNothingAtAll_StaysAsDrawn()
        {
            Recording rec = Row(100.0, 400.0);
            ReaimedTrajectory coast = Launch(rec, new OrbitSegment { startUT = 100, endUT = 400, bodyName = "Kerbin", semiMajorAxis = 7e5 });
            Assert.Same(coast, GhostMapPresence.TrajectoryWithAMapSource(coast));
            Assert.Same(rec, GhostMapPresence.TrajectoryWithAMapSource(rec));
            Assert.Null(GhostMapPresence.TrajectoryWithAMapSource(null));

            ReaimedTrajectory empty = Launch(new Recording { RecordingId = "empty", ExplicitStartUT = 100.0, ExplicitEndUT = 400.0 });
            Assert.Same(empty, GhostMapPresence.TrajectoryWithAMapSource(empty));

            rec.TerminalOrbitBody = "Kerbin";
            rec.TerminalOrbitSemiMajorAxis = 7e5;
            ReaimedTrajectory ended = Launch(rec);
            Assert.Same(ended, GhostMapPresence.TrajectoryWithAMapSource(ended));
        }
    }
}
