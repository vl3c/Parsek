using System;
using System.Collections.Generic;
using System.Linq;
using Parsek.Reaim;
using Parsek.Tests.Generators;
using Xunit;

namespace Parsek.Tests
{
    // Looped flights that leave a moon and meet something at the other end: a station, the ground, a moon
    // or several there. The launch suits the moon and the wait at the target suits what is met there, in
    // every window.
    public partial class ReaimMoonLaunchTests
    {
        private const uint StationPid = 4242;

        /// <summary>The stock bodies with one station in the save.</summary>
        private sealed class BodiesWithStation : IBodyInfo
        {
            private readonly MoonLaunchBodies table = new MoonLaunchBodies();
            private readonly string at;
            private readonly double period;
            internal BodiesWithStation(string at, double period) { this.at = at; this.period = period; }
            public double RotationPeriod(string b) => table.RotationPeriod(b);
            public double OrbitPeriod(string b) => table.OrbitPeriod(b);
            public string ReferenceBodyName(string b) => table.ReferenceBodyName(b);
            public double SoiRadius(string b) => table.SoiRadius(b);
            public double OrbitalVelocity(string b) => table.OrbitalVelocity(b);
            public double GravParameter(string b) => table.GravParameter(b);
            public double Radius(string b) => table.Radius(b);
            public bool TryGetVesselOrbit(uint pid, string guid, out double periodSeconds, out string orbitBodyName)
            {
                periodSeconds = period; orbitBodyName = at;
                return pid == StationPid && at != null;
            }
        }

        /// <summary>What a flight meets at the target besides its orbit there.</summary>
        private sealed class Meets
        {
            internal string StationAt;
            internal double StationPeriod = 5400.0;
            /// <summary>Moons of the target visited in turn after its orbit.</summary>
            internal string[] Moons = new string[0];
            internal bool LandsOnLastMoon;
        }

        // The chain with the visits added after its last orbit. Only bodies and times of these pieces are read.
        private static MoonLaunchFixture.Chain Visiting(MoonLaunchFixture.Chain from, Meets meets)
        {
            var c = new MoonLaunchFixture.Chain
            {
                Opt = from.Opt, StartBody = from.StartBody, Segments = from.Segments.ToList(), LaunchUT = from.LaunchUT,
                MoonParkStartUT = from.MoonParkStartUT, MoonBurnUT = from.MoonBurnUT, MoonExitUT = from.MoonExitUT,
                KerbinParkStartUT = from.KerbinParkStartUT, KerbinExitUT = from.KerbinExitUT, ArrivalUT = from.ArrivalUT,
                EndUT = from.EndUT, MoonParkPeriod = from.MoonParkPeriod, KerbinParkPeriod = from.KerbinParkPeriod,
                TargetArcs = from.TargetArcs, AirStartUTs = from.AirStartUTs, AirEndUTs = from.AirEndUTs,
                DepartureVinf = from.DepartureVinf,
            };
            OrbitSegment Piece(string body, double start, double span, double sma, double ecc)
                => new OrbitSegment { bodyName = body, startUT = start, endUT = start + span, semiMajorAxis = sma, eccentricity = ecc,
                    epoch = start, meanAnomalyAtEpoch = 0.5 };
            foreach (string moon in meets.Moons)
            {
                SplitRuleV4.Body m = SplitRuleV4.BodyOf(moon);
                double go = 0.35 * MoonLaunchFixture.Period(moon);
                c.Segments.Add(Piece(c.Opt.Target, c.EndUT, go, 0.6 * m.Sma, 0.6));
                c.Segments.Add(Piece(moon, c.EndUT + go, 4000.0, -2.0 * m.Radius, 1.8));
                double low = m.Radius + m.AtmosphereDepth + 30000.0;
                c.Segments.Add(Piece(moon, c.EndUT + go + 4000.0, 3000.0, low, 0.001));
                c.EndUT += go + 7000.0;
            }
            return c;
        }

        private Built CommitAndBuild(MoonLaunchFixture.Chain chain, Meets meets, out double metUT)
        {
            MoonLaunchFixture.Chain c = Visiting(chain, meets);
            OptimizerRepeatPassSweepTests.Reset();
            Recording rec = MoonLaunchFixture.BuildRecording(c, "moonlaunch");
            metUT = c.EndUT - 1000.0;
            if (meets.LandsOnLastMoon)
            {
                string moon = meets.Moons[meets.Moons.Length - 1];
                TrackSection On(SegmentEnvironment env, double start, double end, double alt)
                    => new TrackSection { referenceFrame = ReferenceFrame.Absolute, environment = env, source = TrackSectionSource.Active,
                        startUT = start, endUT = end, frames = new List<TrajectoryPoint> {
                            new TrajectoryPoint { ut = start, altitude = alt, bodyName = moon, rotation = UnityEngine.Quaternion.identity },
                            new TrajectoryPoint { ut = end, altitude = alt, bodyName = moon, rotation = UnityEngine.Quaternion.identity } } };
                rec.TrackSections.Add(On(SegmentEnvironment.Approach, c.EndUT, c.EndUT + 300.0, 9000.0));
                rec.TrackSections.Add(On(SegmentEnvironment.SurfaceStationary, c.EndUT + 300.0, c.EndUT + 400.0, 10.0));
                foreach (double ut in new[] { c.EndUT + 300.0, c.EndUT + 400.0 })
                    rec.Points.Add(new TrajectoryPoint { ut = ut, altitude = 10.0, bodyName = moon, rotation = UnityEngine.Quaternion.identity });
                rec.TerminalStateValue = TerminalState.Landed;
                metUT = c.EndUT + 300.0;
                c.EndUT += 400.0;
            }
            var tree = new RecordingTree
            { Id = "t-moonlaunch", TreeName = "Moon Launch", RootRecordingId = rec.RecordingId, ActiveRecordingId = rec.RecordingId };
            tree.AddOrReplaceRecording(rec);
            SplitRuleV4.CurrentVersionForTesting = SplitRuleV4.Version;
            rec.TreeId = tree.Id;
            rec.SplitRuleVersion = RecordingOptimizer.SplitRuleVersionUnset;
            rec.SplitPending = false;
            rec.SplitCommitEnd = false;
            Assert.True(TreeCommitService.CommitTree(tree));
            CommittedListOptimizer.RunOptimizationPass();
            List<Recording> committed = RecordingStore.CommittedRecordings.ToList();
            if (meets.StationAt != null)
            {
                // The docking is flown beside the station in the last minutes round its body.
                OrbitSegment last = c.Segments.Last(s => s.bodyName == meets.StationAt);
                double dock = metUT = last.endUT - 200.0;
                committed.Add(new Recording { RecordingId = "station", VesselName = "Station", VesselPersistentId = StationPid, TreeId = "t-station" });
                Recording row = committed.First(r => r.StartUT <= dock && r.EndUT >= dock && r.TreeId == tree.Id);
                row.TrackSections.Add(new TrackSection { referenceFrame = ReferenceFrame.Relative, environment = SegmentEnvironment.ExoBallistic,
                    anchorRecordingId = "station", startUT = dock, endUT = dock + 60.0, frames = new List<TrajectoryPoint> {
                        new TrajectoryPoint { ut = dock, bodyName = meets.StationAt }, new TrajectoryPoint { ut = dock + 60.0, bodyName = meets.StationAt } } });
            }
            var mission = new Mission("m-moonlaunch", tree.Id, "Moon Launch")
            { LoopPlayback = true, LoopTimeUnit = LoopTimeUnit.Auto, LoopIntervalSeconds = 0.0 };
            logLines.Clear();
            bool ok = MissionLoopUnitBuilder.TryBuildLoopUnitForSelection(
                mission, RecordingStore.CommittedTrees.ToList(), committed, 30.0,
                new BodiesWithStation(meets.StationAt, meets.StationPeriod),
                TransitedBodyRotationMode.Loose, false, out GhostPlaybackLogic.LoopUnit unit);
            return new Built { Chain = c, Rows = committed.OrderBy(r => r.StartUT).ToList(), HasUnit = ok, Unit = unit };
        }

        // How far the thing with this period is from where it stood when the flight met it, in seconds.
        private static double OffItsPlace(double liveUT, double recordedUT, double period)
            => Math.Abs(WrapHalf(liveUT - recordedUT, period));

        /// <summary>When window <paramref name="k"/> plays <paramref name="recordedUT"/>, through the clock.</summary>
        private static double PlaysAt(GhostPlaybackLogic.LoopUnit u, long k, double recordedUT)
        {
            Assert.True(GhostPlaybackLogic.TryResolveLiveUTAtLoopUT(u, u.LaunchUTForCycle(k) + 1.0, recordedUT, out double liveUT),
                "window " + k + " never plays " + recordedUT.ToString("R", IC));
            Assert.True(GhostPlaybackLogic.TryComputeUnitLoopUT(u, liveUT, out _, out long cycle));
            Assert.Equal(k, cycle);
            return liveUT;
        }

        /// <summary><see cref="PlaysAt"/>, and a supply route on the same loop counts it at that moment too.</summary>
        private static double DeliversAt(GhostPlaybackLogic.LoopUnit u, long k, double recordedUT)
        {
            double liveUT = PlaysAt(u, k, recordedUT);
            foreach (double off in new[] { -30.0, 30.0 })
            {
                Assert.True(Parsek.Logistics.RouteLoopClock.TryGetRouteLoopState(u, liveUT + off, out double loopUT, out long cycle, out _));
                Assert.Equal(k, cycle);
                Assert.InRange(loopUT - recordedUT - off, -0.01, 0.01);
            }
            return liveUT;
        }

        private void LogTheBuild()
        {
            foreach (string l in logLines.Where(l => l.Contains("moon launch") || l.Contains("ARRIVAL HOLD") || l.Contains("landing turn") || l.Contains("loiter")))
                output.WriteLine(l);
        }

        private static MoonLaunchFixture.Start From(bool orbit)
            => orbit ? MoonLaunchFixture.Start.MoonOrbit : MoonLaunchFixture.Start.Surface;

        // Every arrival is read twice: on whole moon orbits, and with the game's bodies there, where each window
        // turns its path at the moon and the launch moves by up to half a moon orbit.
        private static IDisposable StandingBodies(bool turning) => turning ? new StockReaimBodies() : null;

        // catches: a wait at the target worked out for the even step, while the launch and with it the arrival
        // came up to a moon orbit earlier or later.
        [Theory]
        [InlineData("Mun", true, "Duna", 5400.0)]
        [InlineData("Mun", false, "Duna", 1800.0)]
        [InlineData("Minmus", true, "Duna", 21600.0)]
        [InlineData("Minmus", false, "Duna", 5400.0)]
        [InlineData("Minmus", false, "Eve", 3300.0)]
        [InlineData("Mun", true, "Jool", 40000.0)]
        [InlineData("Mun", false, "Dres", 7200.0)]
        public void AFlightThatDocksAtTheTarget_MeetsTheStationInEveryWindow(string moon, bool fromOrbit, string target, double period)
        {
            foreach (bool turning in new[] { false, true })
                using (StandingBodies(turning))
                {
                    Built b = CommitAndBuild(ChainOf(Opt(moon, From(fromOrbit), null, target)),
                        new Meets { StationAt = target, StationPeriod = period }, out double dockUT);
                    LogTheBuild();
                    GhostPlaybackLogic.LoopUnit u = b.Unit;
                    Assert.NotNull(u.MoonLaunch);
                    Assert.Equal(turning, u.MoonLaunch.WindowAt(1).TurnDegrees != 0.0);
                    Assert.True(u.ArrivalHoldSeconds > 0.0);
                    double worst = 0.0;
                    for (long k = 0; k < Windows; k++)
                    {
                        double live = DeliversAt(u, k, dockUT);
                        worst = Math.Max(worst, OffItsPlace(live, dockUT, period));
                        // One launch at a time: the docking is over before the next one leaves.
                        Assert.True(live < u.LaunchUTForCycle(k + 1));
                    }
                    output.WriteLine(string.Format(IC, "station off by {0:F4} s at worst, cadence {1:F0}", worst, u.CadenceSeconds));
                    Assert.True(worst < 0.01, "station off its place by " + worst.ToString("F2", IC) + " s");
                }
        }

        [Theory]
        [InlineData("Mun", true, "Duna", "Ike", false)]
        [InlineData("Minmus", false, "Duna", "Ike", false)]
        [InlineData("Minmus", true, "Duna", "Ike", true)]
        [InlineData("Mun", false, "Eve", "Gilly", false)]
        // Gilly turns once in 7.8 hours, which never fits its month: Gilly is there, the landing site is not.
        [InlineData("Mun", false, "Eve", "Gilly", true)]
        [InlineData("Minmus", true, "Jool", "Laythe", true)]
        // Two moons: the hops between them are trips of their own to the classifier, and the flight still starts at the Mun.
        [InlineData("Mun", true, "Jool", "Laythe Vall", false)]
        [InlineData("Minmus", false, "Jool", "Tylo Vall", true)]
        [InlineData("Mun", false, "Jool", "Bop", false)]
        [InlineData("Mun", false, "Jool", "Pol", true)]
        public void AFlightToTheTargetsMoons_MeetsThemInEveryWindow(string moon, bool fromOrbit, string target, string moons, bool lands)
        {
            foreach (bool turning in new[] { false, true })
                using (StandingBodies(turning))
                {
                    var meets = new Meets { Moons = moons.Split(' '), LandsOnLastMoon = lands };
                    Built b = CommitAndBuild(ChainOf(Opt(moon, From(fromOrbit), null, target)), meets, out _);
                    LogTheBuild();
                    GhostPlaybackLogic.LoopUnit u = b.Unit;
                    Assert.NotNull(u.MoonLaunch);
                    Assert.Equal(target, u.ReaimPlan.Value.TargetBody);
                    Assert.True(u.ArrivalHoldSeconds > 0.0);
                    Assert.Equal(moons == "Gilly" && lands, u.ArrivalAmberReason != null);
                    foreach (string visited in meets.Moons)
                    {
                        double at = b.Chain.Segments.First(s => s.bodyName == visited).startUT, worst = 0.0;
                        // Two moons of Jool come back together a little less exactly every time.
                        for (long k = 0; k < (meets.Moons.Length > 1 ? 9 : Windows); k++)
                            worst = Math.Max(worst, OffItsPlace(DeliversAt(u, k, at), at, Bodies.OrbitPeriod(visited)));
                        double room = Bodies.SoiRadius(visited) / Bodies.OrbitalVelocity(visited);
                        output.WriteLine(string.Format(IC, "{0} off by {1:F1} s at worst of {2:F1}, cadence {3:F0}", visited, worst, room, u.CadenceSeconds));
                        Assert.True(worst <= room + 0.01, visited + " off its place by " + worst.ToString("F2", IC) + " s");
                    }
                }
        }

        // The landing comes down over the recorded ground, or, where the window turns its way in, over that
        // ground turned by the same angle. shape: 0 straight in, 1 through the air into orbit, 2 from an orbit.
        [Theory]
        [InlineData("Mun", true, "Duna", 0)]
        [InlineData("Minmus", false, "Duna", 0)]
        [InlineData("Mun", false, "Eve", 0)]
        [InlineData("Mun", false, "Moho", 0)]
        [InlineData("Minmus", true, "Duna", 1)]
        [InlineData("Minmus", true, "Duna", 2)]
        [InlineData("Mun", false, "Duna", 2)]
        [InlineData("Mun", false, "Eve", 2)]
        [InlineData("Mun", true, "Dres", 2)]
        public void AFlightThatLandsAtTheTarget_ComesDownOverItsGroundInEveryWindow(string moon, bool fromOrbit, string target, int shape)
        {
            MoonLaunchFixture.Options o = Opt(moon, From(fromOrbit), null, target,
                shape == 0 ? MoonLaunchFixture.Arrival.DirectEntry : MoonLaunchFixture.Arrival.Aerocapture);
            if (shape == 2) { o.AirPasses = 0; o.ParkFirstRevs = 3.0; o.LandInTheEnd = true; }
            MoonLaunchFixture.Chain chain = MoonLaunchFixture.BuildChain(o);
            foreach (bool turning in new[] { false, true })
                using (StandingBodies(turning))
                {
                    Built b = CommitAndBuild(chain, new Meets(), out _);
                    LogTheBuild();
                    GhostPlaybackLogic.LoopUnit u = b.Unit;
                    Assert.NotNull(u.MoonLaunch);
                    Assert.Equal(turning, u.MoonLaunch.WindowAt(1).TurnDegrees != 0.0);
                    double day = Bodies.RotationPeriod(target);
                    double at = shape == 0 ? b.Chain.EndUT - 60.0 : b.Chain.AirStartUTs.Last() + 5.0, worst = 0.0;
                    for (long k = 0; k < 8; k++)
                    {
                        double turned = u.ArrivalTurnSource.TurnDegrees(k) / 360.0 * day;
                        worst = Math.Max(worst, Math.Abs(WrapHalf(PlaysAt(u, k, at) - at - turned, day)));
                    }
                    output.WriteLine(string.Format(IC, "ground off by {0:F3} s at worst, cadence {1:F0}", worst, u.CadenceSeconds));
                    Assert.True(worst < 0.01, "ground off by " + worst.ToString("F2", IC) + " s");
                }
        }

        // A dock in orbit and a landing after it: the station is exact, and the ground within the tolerance every
        // such flight has where up to 64 laps of the station reach it. Elsewhere the station still counts.
        [Theory]
        [InlineData(8000.0, true, double.NaN)]
        [InlineData(5000.0, false, double.NaN)]
        [InlineData(8000.0, true, 1.006)]     // slower than the plain transfer: the landing's own trigger would engage
        [InlineData(8000.0, true, 1.05)]
        [InlineData(5000.0, false, 1.05)]
        public void AFlightThatDocksAndThenLands_HasTheStationInPlaceInEveryWindow_AndTheGroundWhereBothFit(
            double period, bool groundToo, double flightTime)
        {
            MoonLaunchFixture.Options o = Opt("Mun", MoonLaunchFixture.Start.MoonOrbit, null, "Duna", MoonLaunchFixture.Arrival.Aerocapture);
            o.AirPasses = 0; o.ParkFirstRevs = 3.0; o.LandInTheEnd = true; o.FlightTimeOfHohmann = flightTime;
            Built b = CommitAndBuild(MoonLaunchFixture.BuildChain(o), new Meets { StationAt = "Duna", StationPeriod = period }, out double dockUT);
            LogTheBuild();
            GhostPlaybackLogic.LoopUnit u = b.Unit;
            Assert.NotNull(u.MoonLaunch);
            Assert.False(u.HasDescentTrigger);
            double day = Bodies.RotationPeriod("Duna"), landing = b.Chain.AirStartUTs.Last() + 5.0;
            for (long k = 0; k < Windows; k++)
            {
                Assert.True(OffItsPlace(DeliversAt(u, k, dockUT), dockUT, period) < 0.01);
                Assert.True(DeliversAt(u, k, landing) > DeliversAt(u, k, dockUT));
                if (groundToo)
                    Assert.True(OffItsPlace(PlaysAt(u, k, landing), landing, day) <= day * 5.0 / 360.0 + 0.01);
            }
            Assert.Equal(groundToo, u.ArrivalAmberReason == null);
        }

        // Nothing times a station the ship leaves, or one round a moon of the target, with or without the moon's
        // times. The moon is then right at least, which it was not before.
        [Theory]
        [InlineData("Mun")]
        [InlineData("Kerbin")]
        public void AStationOnTheWay_IsNoReasonAgainstTheMoonsTimes(string stationAt)
        {
            Built b = CommitAndBuild(ChainOf(Opt("Mun", MoonLaunchFixture.Start.MoonOrbit)), new Meets { StationAt = stationAt }, out _);
            LogTheBuild();
            Assert.NotNull(b.Unit.MoonLaunch);
            for (long k = 0; k < Windows; k++)
                Assert.True(OffItsPlace(PlaysAt(b.Unit, k, b.Chain.MoonExitUT), b.Chain.MoonExitUT, Bodies.OrbitPeriod("Mun")) < 0.01);
        }

        // catches: a wait at the target that grew the gap between two launches where it does not have to.
        [Fact]
        public void AWaitAtTheTarget_CostsNoWindow_WhereThereIsRoom()
        {
            MoonLaunchFixture.Chain c = ChainOf(Opt("Mun", MoonLaunchFixture.Start.MoonOrbit));
            Built plain = CommitAndBuild(c, new Meets(), out _);
            Built docks = CommitAndBuild(c, new Meets { StationAt = "Duna", StationPeriod = 5400.0 }, out _);
            Assert.Equal(0.0, plain.Unit.ArrivalHoldSeconds, 6);
            Assert.Equal(plain.Unit.CadenceSeconds, docks.Unit.CadenceSeconds);
            for (long k = 0; k < Windows; k++)
                Assert.Equal(plain.Unit.LaunchUTForCycle(k), docks.Unit.LaunchUTForCycle(k), 6);
        }

        [Theory]
        [InlineData(100.0, 0.0, 300.0, 100.0)]
        [InlineData(100.0, 40.0, 300.0, 60.0)]
        [InlineData(100.0, 140.0, 300.0, 260.0)]
        [InlineData(100.0, -250.0, 300.0, 50.0)]
        [InlineData(100.0, 1000.0, 300.0, 300.0)]   // lined up on arrival: a whole period stands for no wait
        [InlineData(0.0, 40.0, 300.0, 0.0)]         // a unit that waits for nothing goes on waiting for nothing
        [InlineData(100.0, double.NaN, 300.0, 100.0)]
        [InlineData(100.0, 40.0, double.NaN, 100.0)]
        [InlineData(100.0, 40.0, 0.0, 100.0)]
        public void HoldArrivingLater_IsShorterByTheDelay_RoundThePeriod(double hold, double later, double period, double want)
            => Assert.Equal(want, LandingTurnHold.HoldArrivingLater(hold, later, period), 9);

        [Fact]
        public void LandingTerms_FollowEachWindowsOwnArrival()
        {
            var even = new LandingTurnHold.Terms { FirstHoldSeconds = 100.0, CadenceSeconds = 1000.0, TargetDaySeconds = 300.0 };
            LandingTurnHold.Terms own = even;
            own.WindowOffsetSeconds = w => 37.0 * w;
            for (long w = 0; w < 12; w++)
            {
                // Arrival plus wait is the same place of the day, whenever the window arrives.
                Assert.Equal(100.0, ((w * 1000.0 + even.HoldSeconds(w)) % 300.0 + 300.0) % 300.0, 6);
                Assert.Equal(100.0, ((w * 1037.0 + own.HoldSeconds(w)) % 300.0 + 300.0) % 300.0, 6);
            }
            Assert.Equal(own.HoldSeconds(0), even.HoldSeconds(0));
            Assert.Equal(63.0, even.ArrivingLater(37.0).HoldSeconds(0), 9);
        }
    }
}
