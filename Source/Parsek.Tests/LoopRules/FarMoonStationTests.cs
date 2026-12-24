using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using Parsek.MapRender;
using Xunit;
using Xunit.Abstractions;

namespace Parsek.Tests.LoopRules
{
    /// <summary>
    /// A flight round the Sun that docks with a station round a moon of its target (<c>MoonStationLock</c>): every
    /// launch has the moon and that station in place, at any tilt of the station's orbit. The part at the moon is not
    /// turned with the path, so the path turns against it at the moon's edge.
    /// </summary>
    [Collection("Sequential")]
    public class FarMoonStationTests : IDisposable
    {
        private static readonly CultureInfo IC = CultureInfo.InvariantCulture;
        private readonly ITestOutputHelper output;
        private readonly LoopWorld world;
        private readonly List<string> log = new List<string>();

        public FarMoonStationTests(ITestOutputHelper output)
        {
            this.output = output;
            LoopFlight.ResetProduct();
            world = LoopWorld.Stock();
        }

        public void Dispose()
        {
            world.Dispose();
            LoopFlight.ResetProduct();
            ParsekLog.ResetTestOverrides();
        }

        private static readonly Stop Pad = Stop.Ground("Kerbin", -0.0972, -74.5577);

        private T Said<T>(Func<T> build)
        {
            ParsekLog.SuppressLogging = false;
            ParsekLog.VerboseOverrideForTesting = true;
            ParsekLog.TestSinkForTesting = log.Add;
            return build();
        }

        private AuditResult Audit(LoopFlight l, int launches = 10, int from = 0)
        {
            Assert.True(l.Refusal == null, l.Refusal);
            double after = from == 0 ? double.NegativeInfinity : LaunchTable.First(l.Unit, from, double.NegativeInfinity).Last().UT;
            AuditResult audit = Said(() => RuleAudit.Run(l, launches, after));
            foreach (string s in log.Where(s => s.Contains("landing turn") || s.Contains(" round ") && s.Contains("station=")).Distinct())
                output.WriteLine(s);
            output.WriteLine(audit.Table());
            return audit;
        }

        private static List<AuditRow> Docks(AuditResult audit, uint station)
            => audit.Rows.Where(r => r.Event.Kind == LoopEventKind.Dock && r.Event.StationPid == station).ToList();

        // jumps: the launches whose own way in is too far round for a turn that has both, which jump at the planet's edge.
        private void Meets(LoopFlight l, uint station, string moon, int jumps, int launches = 10, int from = 0)
        {
            AuditResult audit = Audit(l, launches, from);
            Assert.Equal(moon, l.Unit.ReaimPlan.Value.ArrivalMoon);
            Assert.Null(l.Unit.ArrivalAmberReason);
            List<AuditRow> docks = Docks(audit, station);
            Assert.Equal(launches, docks.Count);
            Assert.All(docks, r => Assert.True(r.MissMeters < 5.0, r.Event.Name + " misses by " + r.MissMeters.ToString("F0", IC) + " m"));
            List<AuditRow> into = audit.Rows.Where(r => r.Event.Kind == LoopEventKind.Edge).ToList();
            Assert.All(into.Where(r => r.Event.Body == moon), r => Assert.True(r.SphereFraction < 0.01, r.Event.Name));
            string planet = l.Unit.ReaimPlan.Value.TargetBody;
            Assert.InRange(into.Count(r => r.Event.Body == planet && r.SphereFraction > 0.01), 0, jumps);
        }

        // catches: a dock with empty space, hundreds of km beside the station.
        [Theory]
        [InlineData("Ike", 0.0, double.NaN, 0.0, 0)]
        [InlineData("Ike", 30e3, double.NaN, 0.0, 0)]
        [InlineData("Ike", 30e3, 30.0, 0.0, 0)]
        [InlineData("Ike", 30e3, 170.0, 0.15, 0)]
        [InlineData("Laythe", 100e3, 30.0, 0.0, 0)]
        [InlineData("Bop", 40e3, double.NaN, 0.0, 0)]
        [InlineData("Gilly", 20e3, double.NaN, 0.0, 2)]
        public void AStationRoundAFarMoon_IsAtTheDock_AtEveryLaunch(string moon, double park, double inclination, double ecc, int jumps)
        {
            var stops = new List<Stop> { Pad };
            if (park > 0.0)
                stops.Add(Stop.Orbit(moon, park, 2));
            stops.Add(Stop.Station("A", moon, park > 0.0 ? 1.5 * park : 45e3, inclination, ecc));
            Meets(Played(stops, false), world.StationPids.Single(), moon, jumps);
        }

        private LoopFlight Played(IEnumerable<Stop> stops, bool route)
        {
            ForgedFlight f = FlightForge.Forge(world, ForgedFlights.FromUT, stops.ToArray());
            f.Name = "to the station";
            return Said(() => ForgedFlights.Play(world, f, route));
        }

        // catches: a launch that has none of the few turns with a high station in place in reach, and docks with
        // empty space although the log calls the flight timed.
        [Theory]
        [InlineData(600e3)]
        [InlineData(450e3)]
        public void AHighStation_IsStillAtTheDock_WhereNoTurnIsInReach(double height)
        {
            LoopFlight l = Played(new[] { Pad, Stop.Orbit("Duna", 60e3, 2), Stop.Station("A", "Ike", height) }, false);
            AuditResult audit = Audit(l);
            Assert.Null(l.Unit.ArrivalAmberReason);
            List<AuditRow> docks = Docks(audit, world.StationPids.Single());
            Assert.Equal(10, docks.Count);
            Assert.All(docks, r => Assert.True(r.MissMeters < 5.0, r.Event.Name + " misses by " + r.MissMeters.ToString("F0", IC) + " m"));
        }

        [Fact]
        public void ARoute_IsTimedToIt_LikeALoop()
            => Meets(Played(new[] { Pad, Stop.Orbit("Ike", 30e3, 2), Stop.Station("A", "Ike", 45e3) }, true), world.StationPids.Single(), "Ike", 0);

        // The same orbit, but the station is somewhere else on it than when the flight met it.
        [Theory]
        [InlineData(0.3)]
        [InlineData(-0.45)]
        public void AStationFurtherRoundItsOrbit_IsMetWhereItIsNow(double laps)
        {
            ForgedFlight f = FlightForge.Forge(world, ForgedFlights.FromUT, Pad, Stop.Orbit("Ike", 30e3, 2), Stop.Station("A", "Ike", 45e3, 30.0));
            f.Name = "station moved on";
            f.AddStationsTo(world);
            uint pid = world.StationPids.Single();
            f.PutInStore();
            HashSet<string> leftOut = f.AsLoopMission().ExcludedIntervalKeys;
            OrbitSegment orbit = world.StationOrbit(pid);
            orbit.meanAnomalyAtEpoch += 2.0 * Math.PI * laps;
            world.AddStation(pid, f.Stations.Single().LaunchGuid, "A", orbit);
            Meets(Said(() => LoopFlight.FromStore(world, f.Name).Loop(m => m.ExcludedIntervalKeys.UnionWith(leftOut))), pid, "Ike", 0);
            Assert.DoesNotContain(log, s => s.Contains("round Ike timed") && s.Contains("ahead=0.0s"));
        }

        private const uint IkeStation = 2710533000;

        // It docks round Duna first. That station is not timed: the turns that have Ike and its station there are few,
        // and none is asked to have a third thing in place. Its ten launches are played in two halves: a launch takes a
        // second, and a test has ten.
        [Theory]
        [InlineData(false, 0)]
        [InlineData(false, 5)]
        [InlineData(true, 0)]
        [InlineData(true, 5)]
        public void TheRecordedFlightToIke_DocksThere_AtEveryLaunch(bool route, int from)
        {
            LoopFlight f = LoopFlight.Fixture(world, "ike-station-recorded");
            Meets(Said(() => route ? f.AsRoute() : f.Loop()), IkeStation, "Ike", from == 0 ? 1 : 0, 5, from);
            Assert.Contains(log, s => s.Contains("station=2710533000 round Ike timed: "));
        }

        // Lane LP-17: the piece from the dock on starts 0.04 s before its first sample, and the map drew the ship's
        // whole orbit for those frames before its flown path took over.
        [Fact]
        public void TheDockedShip_IsOnItsFlownPathFromItsFirstInstant()
        {
            LoopFlight f = LoopFlight.Fixture(world, "ike-station-recorded");
            int i = Enumerable.Range(0, f.Committed.Count).Single(n => f.Committed[n].RecordingId == "d2b057503c054cbdaafbff96d0d3dce2");
            Recording docked = f.Committed[i];
            PhaseChain chain = PhaseFactory.BuildPhaseChain(docked, i, 0, docked.StartUT, docked.EndUT);
            Assert.InRange(chain.Phases[0].StartUt - docked.StartUT, 0.02, 0.1);
            GhostRenderIntent intent = GhostRenderDirector.Decide(
                ChainSampler.Sample(chain, docked.StartUT, GhostPlaybackLogic.LoopUnitSet.Empty), default(GhostRenderIntent), "x");
            Assert.True(intent.Visible);
            Assert.Equal(Treatment.TracedPath, intent.Treatment);
        }

        private LoopFlight WithTheFirstStationMoved(params Stop[] stops)
        {
            ForgedFlight f = FlightForge.Forge(world, ForgedFlights.FromUT, stops);
            f.Name = "first station moved";
            f.AddStationsTo(world);
            f.PutInStore();
            HashSet<string> leftOut = f.AsLoopMission().ExcludedIntervalKeys;
            ForgedStation first = f.Stations[0];
            OrbitSegment orbit = first.Orbit;
            orbit.semiMajorAxis += 60e3;
            world.AddStation(first.Pid, first.LaunchGuid, first.Name, orbit);
            return Said(() => LoopFlight.FromStore(world, f.Name).Loop(m => m.ExcludedIntervalKeys.UnionWith(leftOut)));
        }

        // A loop flies on when the player moved its station, to the recorded one (StationsAsFlown), and that one is at the
        // dock. catches: a loop that stops, or that waits for the moon alone.
        [Theory]
        [InlineData(false)]
        [InlineData(true)]
        public void AStationThePlayerMoved_IsMetWhereTheRecordingHadIt(bool another)
        {
            LoopFlight l = another
                ? WithTheFirstStationMoved(Pad, Stop.Station("A", "Ike", 45e3), Stop.Station("B", "Ike", 80e3))
                : WithTheFirstStationMoved(Pad, Stop.Orbit("Ike", 30e3, 2), Stop.Station("A", "Ike", 45e3));
            Assert.True(l.Refusal == null, l.Refusal);
            Assert.Contains(log, s => s.Contains("Station of a loop") && s.Contains("inPlace=false"));
            Assert.Contains(log, s => s.Contains("round Ike timed: ") && s.Contains("class=Match"));
            Assert.Equal("Ike", l.Unit.ReaimPlan.Value.ArrivalMoon);
            Assert.True(l.Unit.ReaimPlan.Value.LandingHold.GroundTurnsByItself);
        }

        // catches: a run launched by 1.0.5 that gets the wait for the moon halfway, which it was not launched with.
        [Fact]
        public void ARunLaunchedByAnEarlierVersion_KeepsNoWait()
        {
            LoopFlight l = Played(new[] { Pad, Stop.Orbit("Ike", 30e3, 2), Stop.Station("A", "Ike", 45e3) }, false);
            Assert.True(MissionLoopUnitBuilder.TryBuildEarlierLoopUnitForTesting(
                l.Mission, l.Trees, l.Committed, 30.0, world.Bodies, TransitedBodyRotationMode.Loose, false, out GhostPlaybackLogic.LoopUnit earlier));
            Assert.Equal(0.0, earlier.ArrivalHoldSeconds);
            Assert.Contains("a moon of destination 'Duna'", earlier.ArrivalAmberReason);
        }

        // catches: units that go on as built after the station round the moon was moved, the first of several.
        [Fact]
        public void TheStationsPlace_IsInTheBuildSignature()
        {
            ForgedFlight f = FlightForge.Forge(world, ForgedFlights.FromUT, Pad, Stop.Station("A", "Ike", 45e3), Stop.Station("B", "Ike", 80e3));
            f.Name = "two stations";
            LoopFlight l = Said(() => ForgedFlights.Play(world, f, false));
            ForgedStation first = f.Stations[0];
            string key = MoonStationLock.MemoKey(l.Mission.Id), there = StationLockMemo.SignatureToken(key, (IStationGeometrySource)world.Bodies);
            Assert.StartsWith(first.Pid.ToString(IC), there);
            string Whole() => MissionLoopUnitBuilder.BuildSignature(new[] { l.Mission }, l.Trees, l.Committed, 30.0, world.Bodies);
            string whole = Whole();
            Assert.Contains("SM:" + there + "@", whole);

            OrbitSegment orbit = first.Orbit;
            orbit.semiMajorAxis += 60e3;
            world.AddStation(first.Pid, first.LaunchGuid, first.Name, orbit);
            Assert.NotEqual(there, StationLockMemo.SignatureToken(key, (IStationGeometrySource)world.Bodies));
            Assert.NotEqual(whole, Whole());
        }

        // The ground of a moon that keeps its side goes round with the moon and the station's orbit does not.
        [Fact]
        public void AStationAndTheGroundOfItsMoon_KeepTheGround_AndSaySo()
        {
            LoopFlight l = Played(new[] { Pad, Stop.Orbit("Ike", 30e3, 2), Stop.Station("A", "Ike", 45e3), Stop.Ground("Ike") }, false);
            AuditResult audit = Audit(l);
            Assert.Contains(log, s => s.Contains("round Ike not timed: station-and-ground"));
            Assert.Contains("station-and-ground", l.Unit.ArrivalAmberReason);
            Assert.All(audit.Rows.Where(r => r.Event.Kind == LoopEventKind.Landing), r => Assert.True(r.MissMeters < 5.0, r.Event.Name));
        }
    }
}
