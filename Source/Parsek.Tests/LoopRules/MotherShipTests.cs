using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using Parsek.Reaim;
using Xunit;
using Xunit.Abstractions;

namespace Parsek.Tests.LoopRules
{
    /// <summary>
    /// Two ships of one mission that part and meet again (docs/dev/route-and-loop-rules.md, example 37): in every launch both
    /// are drawn from the moment they part until they dock, as far from each other as they were recorded, and nothing the
    /// lander flew is left out, wherever laps are.
    /// </summary>
    [Collection("Sequential")]
    public class MotherShipTests : IDisposable
    {
        private const int Launches = 4;
        private static readonly CultureInfo IC = CultureInfo.InvariantCulture;
        private readonly ITestOutputHelper output;
        private readonly LoopWorld world;

        public MotherShipTests(ITestOutputHelper output)
        {
            this.output = output;
            LoopFlight.ResetProduct();
            world = LoopWorld.Stock();
        }

        public void Dispose()
        {
            world.Dispose();
            ParsekFlight.LookRotationOverrideForTesting = null;
            ParsekFlight.AngleAxisOverrideForTesting = null;
            LoopFlight.ResetProduct();
            ParsekLog.ResetTestOverrides();
        }

        private static Stop[] S(params Stop[] stops) => stops;
        private static Stop Pad() => Stop.Ground("Kerbin", -0.0972, -74.5577);
        private static Stop Down(string body, double stay = 60.0) => Stop.Ground(body, waitSeconds: stay);
        private static Stop Low(string body, double altitude, double laps, double tilt = double.NaN) => Stop.Orbit(body, altitude, laps, tilt);

        // An orbit of that many seconds, 90 km above the ship's.
        private static Stop Up(double seconds) => Low("Mun", 150e3, seconds / 5098.0);

        private const double Hour = 3600.0, Weeks = 1.0e6;

        // What the ship flies, with the stay on the ground, and the stop the lander goes to.
        internal static readonly Dictionary<string, (Func<double, Stop[]> Stops, int Lander)> Trips = new Dictionary<string, (Func<double, Stop[]>, int)>
        {
            ["Mun"] = (stay => S(Pad(), Low("Kerbin", 90e3, 3), Low("Mun", 30e3, 3), Down("Mun", stay), Low("Mun", 30e3, 3)), 3),
            ["Mun, no orbit round Kerbin"] = (stay => S(Pad(), Low("Mun", 30e3, 3), Down("Mun", stay), Low("Mun", 30e3, 3)), 2),
            ["Mun, high"] = (stay => S(Pad(), Low("Kerbin", 90e3, 3), Low("Mun", 300e3, 2), Down("Mun", stay), Low("Mun", 300e3, 3)), 3),
            ["Mun, level but backwards"] = (stay => S(Pad(), Low("Kerbin", 90e3, 3), Low("Mun", 30e3, 5, 180), Down("Mun", stay), Low("Mun", 30e3, 5, 180)), 3),
            ["Mun, tilted"] = (stay => S(Pad(), Low("Kerbin", 90e3, 3), Low("Mun", 30e3, 5, 60), Down("Mun", stay), Low("Mun", 30e3, 5, 60)), 3),
            ["Mun, many laps"] = (stay => S(Pad(), Low("Kerbin", 90e3, 30), Low("Mun", 30e3, 40), Down("Mun", stay), Low("Mun", 30e3, 30), Low("Kerbin", 100e3, 20), Down("Kerbin")), 3),
            ["Mun and home"] = (stay => S(Pad(), Low("Kerbin", 90e3, 3), Low("Mun", 30e3, 3), Down("Mun", stay), Low("Mun", 30e3, 3), Down("Kerbin")), 3),
            ["Mun, from its orbit"] = (stay => S(Low("Mun", 30e3, 3), Down("Mun", stay), Low("Mun", 30e3, 3)), 1),
            ["Minmus"] = (stay => S(Pad(), Low("Kerbin", 90e3, 3), Low("Minmus", 20e3, 3), Down("Minmus", stay), Low("Minmus", 20e3, 3)), 3),
            ["Minmus and home"] = (stay => S(Pad(), Low("Kerbin", 90e3, 3), Low("Minmus", 20e3, 3), Down("Minmus", stay), Low("Minmus", 20e3, 3), Down("Kerbin")), 3),
            ["Kerbin"] = (stay => S(Pad(), Low("Kerbin", 100e3, 3), Down("Kerbin", stay), Low("Kerbin", 100e3, 3)), 2),
            ["Ike from Duna"] = (stay => S(Low("Duna", 80e3, 2), Low("Ike", 30e3, 3), Down("Ike", stay), Low("Ike", 30e3, 3)), 2),
            ["Gilly from Eve"] = (stay => S(Low("Eve", 150e3, 2), Low("Gilly", 10e3, 3), Down("Gilly", stay), Low("Gilly", 10e3, 3)), 2),
            ["Duna"] = (stay => S(Pad(), Low("Kerbin", 90e3, 3), Low("Duna", 80e3, 3), Down("Duna", stay), Low("Duna", 80e3, 3)), 3),
            ["Duna and home"] = (stay => S(Pad(), Low("Kerbin", 90e3, 3), Low("Duna", 80e3, 3), Down("Duna", stay), Low("Duna", 80e3, 3), Down("Kerbin")), 3),
            ["Duna past Eve"] = (stay => S(Pad(), Low("Kerbin", 90e3, 3), Stop.FlyBy("Eve", 120e3), Low("Duna", 80e3, 3), Down("Duna", stay), Low("Duna", 80e3, 3)), 4),
            ["Duna, then Eve"] = (stay => S(Pad(), Low("Kerbin", 90e3, 3), Low("Duna", 80e3, 3), Down("Duna", stay), Low("Duna", 80e3, 3), Low("Eve", 150e3, 3)), 3),
            ["Duna, many laps"] = (stay => S(Pad(), Low("Kerbin", 90e3, 30), Low("Duna", 80e3, 40), Down("Duna", stay), Low("Duna", 80e3, 3)), 3),
            ["Duna, a long wait"] = (stay => S(Pad(), Low("Kerbin", 90e3, 3), Low("Duna", 80e3, 400), Down("Duna", stay), Low("Duna", 80e3, 3)), 3),
            ["Duna, two orbits"] = (stay => S(Pad(), Low("Kerbin", 90e3, 3), Low("Duna", 2000e3, 2), Low("Duna", 80e3, 400), Down("Duna", stay), Low("Duna", 80e3, 3)), 4),
            ["Duna, tilted"] = (stay => S(Pad(), Low("Kerbin", 90e3, 3), Low("Duna", 80e3, 5, 40), Down("Duna", stay), Low("Duna", 80e3, 5, 40)), 3),
            ["Ike from Kerbin"] = (stay => S(Pad(), Low("Ike", 30e3, 3), Down("Ike", stay), Low("Ike", 30e3, 3)), 2),
            ["Laythe"] = (stay => S(Pad(), Low("Laythe", 60e3, 3), Down("Laythe", stay), Low("Laythe", 60e3, 3)), 2),
            // From one station to another; the lander goes down on the way, or to a higher orbit.
            ["A Mun B"] = (stay => S(Stop.Station("A", "Mun", 20e3), Low("Mun", 60e3, 10), Down("Mun", stay), Low("Mun", 60e3, 6), Stop.Station("B", "Mun", 200e3)), 2),
            ["A up B"] = (stay => S(Stop.Station("A", "Mun", 20e3), Low("Mun", 60e3, 10), Up(stay), Low("Mun", 60e3, 6), Stop.Station("B", "Mun", 200e3)), 2),
            ["A up B, late laps"] = (stay => S(Stop.Station("A", "Mun", 20e3), Low("Mun", 60e3, 4), Up(stay), Low("Mun", 60e3, 20), Stop.Station("B", "Mun", 200e3)), 2),
            ["A up B, one lap"] = (stay => S(Stop.Station("A", "Mun", 20e3), Low("Mun", 60e3, 1), Up(stay), Low("Mun", 60e3, 1), Stop.Station("B", "Mun", 200e3)), 2),
            ["A B up A"] = (stay => S(Stop.Station("A", "Mun", 20e3), Stop.Station("B", "Mun", 200e3), Low("Mun", 60e3, 10), Up(stay), Low("Mun", 60e3, 6), Stop.Again("A")), 3),
            ["A B up C"] = (stay => S(Stop.Station("A", "Mun", 20e3), Stop.Station("B", "Mun", 200e3), Low("Mun", 60e3, 10), Up(stay), Low("Mun", 60e3, 6), Stop.Station("C", "Mun", 100e3)), 3),
            // A tug: its ship waits round the planet, the moon stands for the ground.
            ["Tug to the Mun"] = (stay => S(Pad(), Low("Kerbin", 100e3, 3), Low("Mun", 30e3, 3), Low("Kerbin", 100e3, 3), Down("Kerbin")), 2),
            ["Tug to the Mun, many laps"] = (stay => S(Pad(), Low("Kerbin", 100e3, 30), Low("Mun", 30e3, 10), Low("Kerbin", 100e3, 20)), 2),
            ["Tug to Minmus"] = (stay => S(Pad(), Low("Kerbin", 100e3, 3), Low("Minmus", 30e3, 3), Low("Kerbin", 100e3, 3)), 2),
            ["Tug from Duna to Ike"] = (stay => S(Pad(), Low("Kerbin", 90e3, 3), Low("Duna", 80e3, 10), Low("Ike", 30e3, 5), Low("Duna", 80e3, 3)), 3),
        };

        [Theory]
        [InlineData("Mun", Hour, 0.02)]
        [InlineData("Mun", Hour, 0.9)]
        [InlineData("Mun", 120 * Hour, 0.9)]
        [InlineData("Mun, no orbit round Kerbin", Hour, 0.9)]
        [InlineData("Mun, high", Hour, 0.02)]
        [InlineData("Mun, level but backwards", Hour, 0.5)]
        [InlineData("Mun, tilted", Hour, 0.5)]
        [InlineData("Mun, many laps", Hour, 0.5)]
        [InlineData("Mun and home", Hour, 0.9)]
        [InlineData("Mun and home", 120 * Hour, 0.02)]
        [InlineData("Mun, from its orbit", Hour, 0.02)]
        [InlineData("Minmus", Hour, 0.02)]
        [InlineData("Minmus", 120 * Hour, 0.9)]
        [InlineData("Minmus and home", Hour, 0.9)]
        [InlineData("Kerbin", Hour, 0.02)]
        [InlineData("Kerbin", 28 * Hour, 0.9)]
        [InlineData("Ike from Duna", Hour, 0.02)]
        [InlineData("Gilly from Eve", Hour, 0.02)]
        [InlineData("Duna", Hour, 0.02)]
        [InlineData("Duna", Weeks, 0.02)]
        [InlineData("Duna", Weeks, 0.9)]
        [InlineData("Duna, many laps", Hour, 0.5)]
        [InlineData("Duna, many laps", Weeks, 0.02)]
        [InlineData("Duna, many laps", Weeks, 0.98)]
        [InlineData("Duna, a long wait", Hour, 0.9)]
        [InlineData("Duna, a long wait", Hour, 0.9965)]
        [InlineData("Duna, two orbits", Hour, 0.9925)]
        [InlineData("Duna, two orbits", Hour, 0.5)]
        [InlineData("Duna, tilted", Hour, 0.5)]
        [InlineData("Duna and home", Hour, 0.02)]
        [InlineData("Duna and home", Weeks, 0.9)]
        [InlineData("Duna past Eve", Hour, 0.9)]
        [InlineData("Duna, then Eve", Hour, 0.5)]
        [InlineData("Ike from Kerbin", 28 * Hour, 0.02)]
        [InlineData("Laythe", 28 * Hour, 0.02)]
        public void ALanderAndItsMotherShip_MeetAsRecorded(string trip, double stay, double releaseShare)
        {
            var (stops, lander) = Trips[trip];
            stay = MotherShip.StayToMeet(stops, lander, stay, s => FlightForge.Forge(world, ForgedFlights.FromUT, s));
            Check(trip, stops(stay), lander, releaseShare, true, true);
        }

        // The last minutes before the dock are recorded against the ship, which every launch flies on another orbit.
        // catches: the lander drawn beside the orbit the ship was recorded on, on a flight past other planets.
        [Theory]
        [InlineData("Duna", false)]
        [InlineData("Duna and home", false)]
        [InlineData("Duna past Eve", false)]
        [InlineData("Duna", true)]
        // catches: the lander of a flight turned to its moon beside the orbit the mother ship was recorded on.
        [InlineData("Mun", true)]
        [InlineData("Mun", false)]
        [InlineData("Minmus and home", true)]
        public void ALanderRecordedAgainstItsShip_ClosesInOnIt(string trip, bool realOneStillUp)
        {
            ParsekFlight.LookRotationOverrideForTesting = TrajectoryMath.PureLookRotation;
            var (stops, lander) = Trips[trip];
            // A flight to a moon is checked to meet its ship again, so it is one that did.
            double stay = trip.StartsWith("Duna", System.StringComparison.Ordinal) ? Hour
                : MotherShip.StayToMeet(stops, lander, Hour, s => FlightForge.Forge(world, ForgedFlights.FromUT, s));
            ForgedFlight f = FlightForge.Forge(world, ForgedFlights.FromUT, stops(stay));
            f.Name = trip;
            MotherShip.Meeting m = MotherShip.Part(f, stops(stay), lander, 0.9);
            Recording mother = f.Committed.Single(r => r.RecordingId == f.WaitingRowId);
            LandingCompanionTests.CloseIn(world, f.Committed.Single(r => IsLander(r) && r.TerminalStateValue == TerminalState.Docked),
                mother, m.DockUT - 300.0, m.DockUT);
            f.PutInStore();
            if (realOneStillUp)
            {
                OrbitSegment now = mother.OrbitSegments.Last();
                now.meanAnomalyAtEpoch += 2.0;
                world.AddStation(mother.VesselPersistentId, mother.RecordedVesselGuid, mother.VesselName, now);
            }
            LoopFlight l = LoopFlight.FromStore(world, trip).Loop();
            Assert.True(l.Refusal == null, l.Refusal);
            Assert.Equal(trip == "Duna and home" || trip == "Duna past Eve", l.Unit.DrawsEachLaunch);
            Assert.Contains(mother.VesselPersistentId, l.Unit.StationsAsRecorded);
            Assert.True(l.Unit.OwnShips.Has(mother.RecordingId, 0u, null));
            var probe = new ReplayProbe(l);
            foreach (LaunchTable.Launch la in LaunchTable.First(l.Unit, Launches))
                foreach (double before in new[] { 299.0, 150.0, 1.0 })
                {
                    string where = string.Format(IC, "{0}, launch {1}, {2:F0} s before the dock", trip, la.Cycle, before);
                    double live = LiveAt(l, probe, la, m.DockUT - before);
                    double apart = (Drawn(l, probe, live, la.Cycle, false, where).Pos - Drawn(l, probe, live, la.Cycle, true, where).Pos).magnitude;
                    output.WriteLine(where + ": " + apart.ToString("F1", IC) + " m");
                    Assert.InRange(apart, LandingCompanionTests.Ahead(m.DockUT - before, m.DockUT) - 1.0, LandingCompanionTests.Ahead(m.DockUT - before, m.DockUT) + 1.0);
                }
        }

        // The section beside the ship ends a while after its last sample: up to 3 s on, the lander goes on along its own path, and
        // after that its ship's orbit takes the turn of the launch.
        // catches: the lander of a flight turned to its moon at the place its ship was recorded at, or turned too little.
        [Theory]
        [InlineData("Mun", 1.26)]
        [InlineData("Mun", 8.0)]
        [InlineData("Minmus and home", 1.26)]
        [InlineData("Minmus and home", 8.0)]
        public void ALanderOfAFlightTurnedToItsMoon_StaysWithItsShip_PastItsLastSample(string trip, double unsampled)
        {
            ParsekFlight.LookRotationOverrideForTesting = TrajectoryMath.PureLookRotation;
            ParsekFlight.AngleAxisOverrideForTesting = TrajectoryMath.PureAngleAxis;
            var (stops, lander) = Trips[trip];
            double stay = MotherShip.StayToMeet(stops, lander, Hour, s => FlightForge.Forge(world, ForgedFlights.FromUT, s));
            ForgedFlight f = FlightForge.Forge(world, ForgedFlights.FromUT, stops(stay));
            f.Name = trip;
            MotherShip.Meeting m = MotherShip.Part(f, stops(stay), lander, 0.9);
            Recording row = f.Committed.Single(r => IsLander(r) && r.TerminalStateValue == TerminalState.Docked);
            LandingCompanionTests.CloseIn(world, row, f.Committed.Single(r => r.RecordingId == f.WaitingRowId), m.DockUT - 300.0, m.DockUT);
            TrackSection beside = row.TrackSections.Last();
            foreach (List<TrajectoryPoint> samples in new[] { beside.frames, beside.bodyFixedFrames, row.Points })
                samples.RemoveAll(p => p.ut > m.DockUT - unsampled);
            f.PutInStore();
            LoopFlight l = LoopFlight.FromStore(world, trip).Loop();
            Assert.True(l.Refusal == null, l.Refusal);
            Assert.False(l.Unit.DrawsEachLaunch);
            double last = beside.frames.Last().ut, most = 0.0;
            // catches: the predicted orbit after such a last section fading from a sample that lost the turn of the launch.
            Assert.All(new[] { last - 1.0, m.DockUT + 3.0 }, ut => Assert.True(GhostPlaybackLogic.DrawsFromOwnSamples(l.Unit, row, ut, ut)));
            var probe = new ReplayProbe(l);
            foreach (LaunchTable.Launch la in LaunchTable.First(l.Unit, 2))
            {
                double start = LiveAt(l, probe, la, last - 2.0);
                for (double at = 0.0; at < 2.0 + m.DockUT - last - 0.05; at += 0.05)
                {
                    string where = string.Format(IC, "{0}, launch {1}, {2:F2} s after the last sample", trip, la.Cycle, at - 2.0);
                    double apart = (Drawn(l, probe, start + at, la.Cycle, false, where).Pos - Drawn(l, probe, start + at, la.Cycle, true, where).Pos).magnitude;
                    double off = Math.Abs(apart - LandingCompanionTests.Ahead(last - 2.0 + at, m.DockUT));
                    most = Math.Max(most, off);
                    Assert.True(off < 20.0, where + ": " + off.ToString("F0", IC) + " m off");
                }
            }
            output.WriteLine(trip + ": at most " + most.ToString("F2", IC) + " m off");
        }

        // One left far away takes no part already (StationLeaveBlend.IsOutOfDockingRange), so this one is near the looped ship.
        // catches: the lander drawn beside the real mother ship, which the player left in orbit after the flight.
        [Fact]
        public void ALanderWithTheRealMotherShipNearby_ClosesInOnTheDrawnOne()
        {
            ParsekFlight.LookRotationOverrideForTesting = TrajectoryMath.PureLookRotation;
            var (stops, lander) = Trips["Kerbin"];
            ForgedFlight f = FlightForge.Forge(world, ForgedFlights.FromUT, stops(Hour));
            MotherShip.Meeting m = MotherShip.Part(f, stops(Hour), lander, 0.9);
            Recording mother = f.Committed.Single(r => r.RecordingId == f.WaitingRowId);
            LandingCompanionTests.CloseIn(world, f.Committed.Single(r => IsLander(r) && r.TerminalStateValue == TerminalState.Docked),
                mother, m.DockUT - 300.0, m.DockUT);
            f.PutInStore();
            LoopFlight l = LoopFlight.FromStore(world, "Kerbin").Loop();
            Assert.True(l.Refusal == null, l.Refusal);
            var probe = new ReplayProbe(l);
            LaunchTable.Launch la = LaunchTable.First(l.Unit, 1).Single();
            double ut = m.DockUT - 1.0, live = LiveAt(l, probe, la, ut);
            Vector3d ship = Drawn(l, probe, live, la.Cycle, false, "mother ship").Pos;
            // The recorded orbit at that launch, 80 m ahead of the looped ship.
            OrbitSegment now = mother.OrbitSegments.Last();
            now.epoch += live - ut;
            now.longitudeOfAscendingNode += 360.0 * ((live - ut) / world.Row("Kerbin").RotationPeriod % 1.0);
            now.meanAnomalyAtEpoch += 80.0 / now.semiMajorAxis;
            world.AddStation(mother.VesselPersistentId, mother.RecordedVesselGuid, mother.VesselName, now);
            Assert.InRange((world.StationPos(mother.VesselPersistentId, live) - ship).magnitude, 40.0, 120.0);
            double apart = (Drawn(l, probe, live, la.Cycle, true, "lander").Pos - ship).magnitude;
            Assert.InRange(apart, LandingCompanionTests.Ahead(ut, m.DockUT) - 1.0, LandingCompanionTests.Ahead(ut, m.DockUT) + 1.0);
        }

        // catches: the flight's own lander, recorded beside its ship, taken for a station that comes round again: the loop then
        // had no launch rule and left with its moon somewhere else. One that ran so before the rules of 1.0.7 lands its
        // ships first.
        [Theory]
        [InlineData("Mun", false)]
        [InlineData("Mun", true)]
        [InlineData("Minmus and home", false)]
        public void ALanderRecordedAgainstItsShip_IsNoStationTheLoopWaitsFor(string trip, bool ranBefore)
        {
            ParsekFlight.LookRotationOverrideForTesting = TrajectoryMath.PureLookRotation;
            var (stops, lander) = Trips[trip];
            double stay = MotherShip.StayToMeet(stops, lander, Hour, s => FlightForge.Forge(world, ForgedFlights.FromUT, s));
            ForgedFlight f = FlightForge.Forge(world, ForgedFlights.FromUT, stops(stay));
            f.Name = trip;
            MotherShip.Meeting m = MotherShip.Part(f, stops(stay), lander, 0.9);
            LandingCompanionTests.CloseIn(world, f.Committed.Single(r => IsLander(r) && r.TerminalStateValue == TerminalState.Docked),
                f.Committed.Single(r => r.RecordingId == f.WaitingRowId), m.DockUT - 300.0, m.DockUT);
            f.PutInStore();
            var log = new List<string>();
            ParsekLog.SuppressLogging = false;
            ParsekLog.VerboseOverrideForTesting = true;
            ParsekLog.TestSinkForTesting = log.Add;
            LoopFlight l = LoopFlight.FromStore(world, trip).Loop();
            Assert.True(l.Refusal == null, l.Refusal);
            Assert.DoesNotContain(log, s => s.Contains("UnsupportedRendezvous"));
            Assert.NotNull(l.Unit.RelaunchSchedule?.LadderGrid as MoonTurn);
            if (ranBefore)
            {
                double loadUT = l.Mission.LoopAnchorUT + 3.4 * GhostPlaybackLogic.PlayedSpanSeconds(l.Unit);
                l.Mission.LoopRules107FromUT = loadUT;
                l = l.Reload(loadUT);
                Assert.Contains(log, s => s.Contains("one ship at a time hand-over") && s.Contains("finishes=ships-under-way"));
                Assert.True(FirstPassLandingTests.ShipsAt(l, loadUT).Count > 1);
                Assert.NotNull(l.Unit.RelaunchSchedule?.LadderGrid as MoonTurn);
                Assert.True(GhostPlaybackLogic.NextLoopLaunchUT(l.Unit, loadUT) >= l.Unit.EarlierRun.UntilUT - 1e-3);
            }
            Assert.False(GhostPlaybackLogic.OverlapsItself(l.Unit));
        }

        // Before 1.0.7 such a flight to another planet and home had no launch rule, for the same reason, and sent copies.
        // catches: those copies gone at the update, and the run of a ship that never flew drawn instead.
        [Fact]
        public void TheCopiesOfAFlightThereAndBack_FlyToTheirEnd_BeforeAShipLeavesInEveryWindow()
        {
            ParsekFlight.LookRotationOverrideForTesting = TrajectoryMath.PureLookRotation;
            const string trip = "Duna and home";
            var (stops, lander) = Trips[trip];
            double stay = MotherShip.StayToMeet(stops, lander, Hour, s => FlightForge.Forge(world, ForgedFlights.FromUT, s));
            ForgedFlight f = FlightForge.Forge(world, ForgedFlights.FromUT, stops(stay));
            f.Name = trip;
            MotherShip.Meeting m = MotherShip.Part(f, stops(stay), lander, 0.9);
            Recording mother = f.Committed.Single(r => r.RecordingId == f.WaitingRowId);
            Recording own = f.Committed.Single(r => IsLander(r) && r.TerminalStateValue == TerminalState.Docked);
            LandingCompanionTests.CloseIn(world, own, mother, m.DockUT - 300.0, m.DockUT);
            f.PutInStore();
            // The real lander is still there: 1.0.6 took it for the station the launches wait for.
            world.AddStation(own.VesselPersistentId, own.RecordedVesselGuid, own.VesselName, mother.OrbitSegments.Last());
            var log = new List<string>();
            ParsekLog.SuppressLogging = false;
            ParsekLog.VerboseOverrideForTesting = true;
            ParsekLog.TestSinkForTesting = log.Add;
            LoopFlight l = LoopFlight.FromStore(world, trip).Loop(mission =>
            {
                mission.LoopTimeUnit = LoopTimeUnit.Sec;
                mission.LoopIntervalSeconds = LoopTiming.UntouchedLoopIntervalSentinel;
            });
            Assert.True(l.Refusal == null, l.Refusal);
            Assert.Equal(2, l.Ships);
            double loadUT = l.Mission.LoopAnchorUT + 3.4 * GhostPlaybackLogic.PlayedSpanSeconds(l.Unit);
            l.Mission.LoopRules107FromUT = loadUT;
            l = l.Reload(loadUT);
            Assert.True(log.Any(s => s.Contains("one ship at a time hand-over") && s.Contains("finishes=ships-under-way")),
                string.Join("\n", log.Where(s => s.Contains("hand-over") || s.Contains("Launch plan") || s.Contains("not timed past"))));
            Assert.DoesNotContain(log, s => s.Contains("a ship in every window hand-over"));
            Assert.True(FirstPassLandingTests.ShipsAt(l, loadUT).Count > 1);
        }

        [Theory]
        [InlineData("A Mun B", 0.5, true)]
        [InlineData("A up B", 0.02, false)]
        [InlineData("A up B", 0.5, false)]
        [InlineData("A up B", 0.5, true)]
        [InlineData("A up B", 0.9, false)]
        [InlineData("A up B, late laps", 0.5, false)]
        [InlineData("A up B, late laps", 0.5, true)]
        [InlineData("A up B, one lap", 0.5, false)]
        [InlineData("A up B, one lap", 0.5, true)]
        [InlineData("A B up A", 0.5, false)]
        [InlineData("A B up A", 0.5, true)]
        [InlineData("A B up C", 0.5, false)]
        [InlineData("A B up C", 0.5, true)]
        public void ALanderLetGoBetweenTwoStations_MeetsItsShip(string trip, double releaseShare, bool route)
        {
            var (stops, lander) = Trips[trip];
            double stay = MotherShip.StayToMeet(stops, lander, 4 * Hour, s => FlightForge.Forge(world, ForgedFlights.FromUT, s));
            Check(trip, stops(stay), lander, releaseShare, true, true, route);
        }

        // A kerbal takes a walk in the coast whose laps the trip changes, whole ones flown or none.
        // catches: the walk left out or its end played twice, the kerbal back in the ship before it left.
        [Theory]
        [InlineData(10, 0.5, true)]
        [InlineData(10, 0.95, true)]
        [InlineData(0.4, 0.5, true)]
        [InlineData(0.4, 0.5, false)]
        public void AWalkBetweenTwoStations_IsShownWhole(double laps, double share, bool route)
        {
            Stop[] stops = S(Stop.Station("A", "Mun", 20e3), Stop.Station("B", "Mun", 200e3), Low("Mun", 60e3, laps), Stop.Station("C", "Mun", 100e3));
            Check("a walk", stops, 2, share, true, true, route, walk: true);
        }

        // The tug's own way to a tilted moon, or to one of another planet, is aimed anew at every launch, away from its ship; at
        // both ends of it the ship is in place.
        [Theory]
        [InlineData("Tug to the Mun", true)]
        [InlineData("Tug to the Mun, many laps", true)]
        [InlineData("Tug to Minmus", false)]
        [InlineData("Tug from Duna to Ike", false)]
        public void ATugAndItsMotherShip_MeetAsRecorded(string trip, bool sameWay)
        {
            var (stops, moon) = Trips[trip];
            Check(trip, stops(0.0), moon, 0.5, false, sameWay);
        }

        // Something else is let go in the parking orbit and not met again, or a kerbal takes a walk, and then the ship lands.
        // catches: only the laps after it re-timed for the landing and all the others flown, up to 398 of 400.
        [Theory]
        [InlineData(40, 0.5, false)]
        [InlineData(40, 0.965, false)]
        [InlineData(400, 0.9965, false)]
        [InlineData(400, 0.993, false)]
        [InlineData(4200, 0.99965, false)]
        [InlineData(400, 0.995, true)]
        [InlineData(40, 0.5, true)]
        public void ASatelliteOrAWalkBeforeALanding_LeavesFewLapsOnEachSide(double laps, double share, bool walk)
        {
            ForgedFlight f = FlightForge.Forge(world, ForgedFlights.FromUT, Pad(), Low("Kerbin", 90e3, 3), Low("Duna", 80e3, laps), Down("Duna"));
            f.Name = "let go";
            FlightForge.Piece park = f.Pieces.Last(p => p.Body == "Duna" && p.Kind == FlightForge.PieceKind.Coast && p.Conic.Period > 0.0
                && p.EndUT - p.StartUT > 0.99 * p.Conic.Period);
            double ut = park.StartUT + share * (park.EndUT - park.StartUT), back = ut + 900.0;
            List<Recording> mate = LandingCompanionTests.LetGo(f, ut);
            if (walk)
            {
                foreach (Recording r in mate.Where(r => r.StartUT >= back).ToList()) LandingCompanionTests.Drop(f, r);
                Recording kerbal = mate.Last(r => r.StartUT < back);
                LandingCompanionTests.Until(kerbal, back);
                kerbal.OrbitSegments.Clear();
                kerbal.TerminalStateValue = TerminalState.Boarded;
            }
            else
                LandingCompanionTests.StayInOrbit(f, mate, park.EndUT - 60.0);
            f.PutInStore();
            LoopFlight l = LoopFlight.FromStore(world, f.Name).Loop();
            Assert.True(l.Refusal == null, l.Refusal);
            foreach (LaunchTable.Launch la in LaunchTable.First(l.Unit, Launches))
            {
                List<GhostPlaybackLogic.LoopCut> cuts = LaunchTable.Cuts(l.Unit, la.Cycle).Where(c => c.StartUT >= park.StartUT - 1.0).ToList();
                double left = (park.EndUT - park.StartUT - cuts.Sum(c => c.LengthSeconds)) / park.Conic.Period;
                output.WriteLine(string.Format(IC, "launch {0}: {1:F1} laps left, out {2}", la.Cycle, left,
                    string.Join(" ", cuts.Select(c => string.Format(IC, "{0:F0}..{1:F0}", c.StartUT, c.EndUT)))));
                // One part is re-timed for the ground, up to ten laps; the other keeps one.
                Assert.InRange(left, 1.0, DestinationLoiterTrim.DefaultMaxKeepRevs + 3.0 + 1e-6);
                Assert.DoesNotContain(cuts, c => c.StartUT < ut - 1e-3 && c.EndUT > ut + 1e-3);
                Assert.DoesNotContain(cuts, c => walk && c.StartUT < back - 1e-3 && c.EndUT > ut + 1e-3);
            }
            Assert.Empty(Situations.Judge(l, RuleAudit.Run(l, Launches)).Select(b => b.ToString()));
        }

        // catches: a flight of the catalogue whose stay on the ground no longer brings the ship back over the lander.
        [Theory]
        [InlineData("kerbin-mun-lander-mother-ship-and-back")]
        [InlineData("kerbin-duna-lander-mother-ship")]
        public void AFlightOfTheCatalogue_MeetsItsShip(string name)
        {
            ForgedFlights.Entry entry = ForgedFlights.Get(name);
            Stop[] With(double stay)
            {
                Stop[] stops = entry.Stops();
                stops[entry.LanderStop].WaitSeconds = stay;
                return stops;
            }
            double asked = entry.Stops()[entry.LanderStop].WaitSeconds;
            output.WriteLine("stay to meet: " + MotherShip.StayToMeet(With, entry.LanderStop, asked, s => FlightForge.Forge(world, ForgedFlights.FromUT, s)).ToString("R", IC));
            Check(name, entry.Stops(), entry.LanderStop, entry.ReleaseShare, true, true);
        }

        // The docked pair keeps the ship's identity and what undocks from it, station and ship, get new ones.
        // catches: the pair and the station asked as if they were other ships of the launch, on a path that turns with level
        // stations and in the laps docked at tilted ones.
        [Theory]
        [InlineData(false, double.NaN)]
        [InlineData(true, double.NaN)]
        [InlineData(false, 10.0)]
        [InlineData(true, 10.0)]
        public void TheDockedPair_IsNoOtherShip(bool pairKeepsTheShipsIdentity, double inc)
        {
            ForgedFlight f = FlightForge.Forge(world, ForgedFlights.FromUT,
                S(Stop.Station("A", "Mun", 20e3, inc), Stop.Station("B", "Mun", 200e3, inc), Low("Mun", 60e3, 10), Stop.Station("C", "Mun", 100e3, inc)));
            f.Name = "a pair";
            uint pid = f.Stations[1].Pid;
            if (pairKeepsTheShipsIdentity)
                foreach (Recording r in f.Committed.Where(r => r.VesselPersistentId == pid).ToList())
                {
                    BranchPoint from = f.Tree.BranchPoints.Single(b => b.Id == r.ParentBranchPointId);
                    Recording ship = from.Type == BranchPointType.Dock ? f.Committed.Single(s => s.RecordingId == from.ParentRecordingIds[0]) : null;
                    if (ship == null) continue;
                    r.VesselPersistentId = ship.VesselPersistentId;
                    r.RecordedVesselGuid = ship.RecordedVesselGuid;
                }
            f.AddStationsTo(world);
            f.PutInStore();
            var log = new List<string>();
            ParsekLog.VerboseOverrideForTesting = true;
            ParsekLog.TestSinkForTesting = log.Add;
            LoopFlight l = LoopFlight.FromStore(world, f.Name).Loop();
            Assert.True(l.Refusal == null, l.Refusal);
            bool turned = l.Unit.RelaunchSchedule.LadderGrid is TurnedStationsLaunch;
            Assert.Equal(double.IsNaN(inc), turned);
            Assert.True(turned || log.Any(s => s.Contains("stay=[") && !s.Contains("stay=[none")));
            Assert.DoesNotContain(log, s => s.Contains("asked beside"));
        }

        private readonly HashSet<uint> stations = new HashSet<uint>();

        private void Check(string trip, Stop[] stops, int lander, double releaseShare, bool meets, bool sameWay, bool route = false, bool walk = false)
        {
            ForgedFlight f = FlightForge.Forge(world, ForgedFlights.FromUT, stops);
            f.Name = trip;
            FlightForge.Piece coast = walk ? f.Pieces.Where(p => p.Kind == FlightForge.PieceKind.Coast && Math.Abs(p.Conic.PeR - 260e3) < 1.0).OrderBy(p => p.EndUT - p.StartUT).Last() : null;
            MotherShip.Meeting m = walk ? MotherShip.Walk(f, coast.StartUT + releaseShare * (coast.EndUT - coast.StartUT - 300.0), 300.0)
                : MotherShip.Part(f, stops, lander, releaseShare);
            output.WriteLine(string.Format(IC, "{0} docks {1:F0} m along the orbit from its ship, {2:F0} m in all", trip, m.Along, m.Apart));
            if (meets) Assert.True(m.Along < 100.0, "the flight itself misses its ship by " + m.Along.ToString("F0", IC) + " m");
            f.AddStationsTo(world);
            stations.UnionWith(f.Stations.Select(x => x.Pid));
            f.PutInStore();
            var log = new List<string>();
            ParsekLog.SuppressLogging = false;
            ParsekLog.VerboseOverrideForTesting = true;
            ParsekLog.TestSinkForTesting = log.Add;
            LoopFlight l = LoopFlight.FromStore(world, trip);
            l = route ? l.AsRoute() : l.Loop();
            ParsekLog.SuppressLogging = true;
            foreach (string s in log.Where(s => s.Contains("may change only"))) output.WriteLine(s);
            Assert.True(l.Refusal == null, l.Refusal);
            var probe = new ReplayProbe(l);

            foreach (LaunchTable.Launch la in LaunchTable.First(l.Unit, Launches))
            {
                IReadOnlyList<GhostPlaybackLogic.LoopCut> cuts = LaunchTable.Cuts(l.Unit, la.Cycle).ToList();
                string said = string.Join(" ", cuts.Select(c => string.Format(IC, "{0:F0}..{1:F0}", c.StartUT, c.EndUT)));
                string where = string.Format(IC, "{0}, launch {1} (part {2:F0}, dock {3:F0}, left out {4})", trip, la.Cycle, m.ReleaseUT, m.DockUT, said);
                Assert.All(cuts, c => Assert.True(c.EndUT <= m.LeavesUT + 1e-3 || c.StartUT >= m.BackUT - 1e-3, where + ": a part of the landing is left out"));
                double laps = (m.LeavesUT - m.ParkStartUT - cuts.Where(c => c.StartUT >= m.ParkStartUT - 1.0 && c.StartUT < m.LeavesUT).Sum(c => c.LengthSeconds)) / m.LapSeconds;
                // One part is re-timed for the ground, up to ten laps; the other keeps one.
                if (trip.StartsWith("Duna", StringComparison.Ordinal))
                    Assert.True(laps < DestinationLoiterTrim.DefaultMaxKeepRevs + 3.001, where + ": " + laps.ToString("F1", IC) + " laps are left before the landing");
                double from = LiveAt(l, probe, la, m.ReleaseUT + 1.0), to = LiveAt(l, probe, la, m.DockUT - 1.0);
                double leftOut = cuts.Sum(c => Math.Max(0.0, Math.Min(c.EndUT, m.DockUT - 1.0) - Math.Max(c.StartUT, m.ReleaseUT + 1.0)));
                Assert.True(to - from >= m.DockUT - m.ReleaseUT - 2.0 - leftOut - 1.0, where + ": only " + (to - from).ToString("F0", IC) + " s are shown");
                double worst = 0.0, ends = 0.0;
                const int Looks = 400;
                for (int n = 0; n <= Looks; n++)
                {
                    double live = from + (to - from) * n / Looks;
                    ProbeGhost ship = Drawn(l, probe, live, la.Cycle, false, where), lands = Drawn(l, probe, live, la.Cycle, true, where);
                    Assert.True(Math.Abs(ship.ReplayUT - lands.ReplayUT) < 1e-3, where + ": two clocks at " + ship.ReplayUT.ToString("F0", IC));
                    double off = Math.Abs((ship.Pos - lands.Pos).magnitude - RecordedDistance(l, probe, ship.ReplayUT));
                    worst = Math.Max(worst, off);
                    if (n == 0 || n == Looks) ends = Math.Max(ends, off);
                }
                output.WriteLine(string.Format(IC, "{0}: at most {1:F2} m off, {2:F2} m at the ends", where, worst, ends));
                Assert.True((sameWay ? worst : ends) < 1.0, where + ": " + worst.ToString("F1", IC) + " m off the recorded distance");
            }

            List<RuleBreak> breaks = Situations.Judge(l, RuleAudit.Run(l, Launches)), alone = f.Stations.Count > 0 ? OneShip(stops, route) : new List<RuleBreak>();
            foreach (RuleBreak b in alone) output.WriteLine("ALONE " + b);
            // With its mother ship left in orbit the flight keeps the timing it had: todo STATION-GROUND-STATION,
            // `another-ship-in-orbit`. It docks, but jumps where it leaves the Mun. The same flight with one ship is timed.
            bool untimed = trip == "A Mun B", jumped = false;
            foreach (RuleBreak b in breaks)
            {
                output.WriteLine("BREAK " + b);
                if (untimed && (b.Rule == LoopRule.Parts && b.Size <= 32.0
                    || b.Rule == LoopRule.Jump && b.Size <= 3.7e5))
                {
                    jumped |= b.Rule == LoopRule.Jump;
                    continue;
                }
                // What the same flight with one ship does not keep either is no matter of the two.
                // Docked with a little of the approach left out is within what the station's timing allows.
                if (alone.Any(a => a.Rule == b.Rule && (b.Size <= 1.25 * a.Size || b.What.EndsWith(Situations.UpToTheDock, StringComparison.Ordinal) || b.What.EndsWith(" s before it", StringComparison.Ordinal)))) continue;
                // Laps flown in a waiting orbit round a moon: step 5.4 of plan-one-launch-planner.md.
                // Between stations the ship also waits docked for the next one.
                Assert.True(b.Rule == LoopRule.Wait && (b.What.Contains(" s Laps at Mun in ") || alone.Count > 0 && b.What.Contains(" s Docked at Mun in ")), trip + ": " + b);
            }
            Assert.True(jumped == untimed, trip + " no longer jumps: take the open point out of the todo and `untimed` out of this test");
        }

        private List<RuleBreak> OneShip(Stop[] stops, bool route)
        {
            world.Dispose();
            LoopFlight.ResetProduct();
            using (LoopWorld own = LoopWorld.Stock())
            {
                ForgedFlight f = FlightForge.Forge(own, ForgedFlights.FromUT, stops);
                f.Name = "one ship";
                f.AddStationsTo(own);
                f.PutInStore();
                LoopFlight l = LoopFlight.FromStore(own, f.Name);
                l = route ? l.AsRoute() : l.Loop();
                Assert.True(l.Refusal == null, l.Refusal);
                return Situations.Judge(l, RuleAudit.Run(l, Launches));
            }
        }

        private static bool IsLander(Recording r) => r.VesselPersistentId == MotherShip.LanderPid;

        private ProbeGhost Drawn(LoopFlight l, ReplayProbe probe, double live, long launch, bool lander, string where)
        {
            var shown = new List<ProbeGhost>();
            foreach (int i in l.Unit.MemberIndices)
                if (IsLander(l.Committed[i]) == lander && !stations.Contains(l.Committed[i].VesselPersistentId) && !l.Committed[i].IsDebris)
                    probe.Member(i, live, shown);
            shown.RemoveAll(g => g.Cycle != launch);
            Assert.True(shown.Count > 0, where + ": no " + (lander ? "lander" : "mother ship") + " at " + live.ToString("F0", IC));
            ProbeGhost ghost = shown.OrderByDescending(g => l.Committed[g.Member].StartUT).First();
            Assert.True(ghost.Placed, where + ": " + ghost.Reason);
            return ghost;
        }

        private double RecordedDistance(LoopFlight l, ReplayProbe probe, double ut)
        {
            Vector3d At(bool lander)
            {
                foreach (int i in l.Unit.MemberIndices)
                    if (IsLander(l.Committed[i]) == lander && !stations.Contains(l.Committed[i].VesselPersistentId) && !l.Committed[i].IsDebris && l.Committed[i].StartUT <= ut && ut <= l.Committed[i].EndUT
                        && probe.Recorded(i, ut, out ProbeGhost g))
                        return g.Pos;
                throw new InvalidOperationException("nothing recorded at " + ut.ToString("R", IC));
            }
            return (At(false) - At(true)).magnitude;
        }

        // When a launch shows a recorded instant: the first moment its clock is there.
        private static double LiveAt(LoopFlight l, ReplayProbe probe, LaunchTable.Launch la, double ut)
        {
            double Clock(double live)
            {
                var shown = new List<ProbeGhost>();
                foreach (int i in l.Unit.MemberIndices)
                    if (!l.Committed[i].IsDebris) probe.Member(i, live, shown);
                shown.RemoveAll(g => g.Cycle != la.Cycle);
                if (shown.Count > 0) return shown.Max(g => g.ReplayUT);
                // Docked with a real station nothing of the flight is drawn.
                GhostPlaybackLogic.SpanLoopFrame clock = GhostPlaybackLogic.ComputeUnitLoopFrame(l.Unit, live);
                return clock.Resolved && clock.CycleIndex == la.Cycle && !clock.IsInInterCycleTail ? clock.LoopUT : double.NaN;
            }
            double lo = la.UT, hi = la.EndUT;
            for (int n = 0; n < 70 && hi - lo > 1e-6; n++)
            {
                double mid = 0.5 * (lo + hi), at = Clock(mid);
                // Between the rows of one ship nothing is drawn for a moment: look a little earlier.
                for (int k = 0; double.IsNaN(at) && k < 20 && mid > lo; k++) at = Clock(mid -= 0.02 * (mid - lo) + 1e-6);
                if (at < ut) lo = mid; else hi = mid;
            }
            return hi;
        }
    }
}
