using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using Parsek.Logistics;
using Parsek.Reaim;
using Xunit;
using Xunit.Abstractions;

namespace Parsek.Tests.LoopRules
{
    /// <summary>
    /// A flight round the Sun that passes a moon of its target on the way in and docks with a station round the target
    /// after it (docs/dev/route-and-loop-rules.md, case 4 of the coverage check): every launch turns its way in so that
    /// the moon and the station are both in place.
    /// </summary>
    [Collection("Sequential")]
    public class PastAMoonToAStationTests : IDisposable
    {
        private const int Launches = 10;
        private static readonly CultureInfo IC = CultureInfo.InvariantCulture;
        private static readonly Stop Pad = Stop.Ground("Kerbin", -0.0972, -74.5577);
        private readonly ITestOutputHelper output;
        private readonly LoopWorld world;
        private ForgedFlight forged;
        private readonly List<string> log = new List<string>();

        public PastAMoonToAStationTests(ITestOutputHelper output)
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

        private static readonly Dictionary<string, Stop[]> Flights = new Dictionary<string, Stop[]>
        {
            ["Tylo to Jool"] = new[] { Pad, Stop.FlyBy("Tylo", 50e3), Stop.Station("J", "Jool", 3000e3) },
            ["Tylo to a low one"] = new[] { Pad, Stop.FlyBy("Tylo", 50e3), Stop.Station("J", "Jool", 1000e3, 0.0) },
            ["Laythe to Jool"] = new[] { Pad, Stop.FlyBy("Laythe", 80e3), Stop.Station("J", "Jool", 3000e3) },
            ["an orbit after Tylo"] = new[] { Pad, Stop.FlyBy("Tylo", 50e3), Stop.Orbit("Jool", 2000e3, 2), Stop.Station("J", "Jool", 3000e3) },
            ["two laps of Tylo"] = new[] { Pad, Stop.Orbit("Tylo", 100e3, 2), Stop.Station("J", "Jool", 3000e3) },
            ["down on Vall"] = new[] { Pad, Stop.Ground("Vall"), Stop.Station("J", "Jool", 3000e3) },
            ["Ike's orbit"] = new[] { Pad, Stop.Orbit("Ike", 30e3, 2), Stop.Station("J", "Duna", 300e3) },
            ["Tylo from a station"] = new[] { Stop.Station("K", "Kerbin", 100e3), Stop.FlyBy("Tylo", 50e3), Stop.Station("J", "Jool", 3000e3) },
            ["a low orbit first"] = new[] { Pad, Stop.Orbit("Jool", 1000e3, 2), Stop.Orbit("Tylo", 100e3, 2), Stop.Station("J", "Jool", 3000e3) },
            ["a high one"] = new[] { Pad, Stop.FlyBy("Tylo", 50e3), Stop.Station("J", "Jool", 25000e3) },
            ["a station round Ike first"] = new[] { Pad, Stop.Station("I", "Ike", 45e3), Stop.Station("D", "Duna", 300e3) },
            ["Tylo to a tilted one"] = new[] { Pad, Stop.FlyBy("Tylo", 50e3), Stop.Station("J", "Jool", 3000e3, 25.0) },
        };

        private T Said<T>(Func<T> build)
        {
            ParsekLog.SuppressLogging = false;
            ParsekLog.VerboseOverrideForTesting = true;
            ParsekLog.TestSinkForTesting = log.Add;
            return build();
        }

        // moved: what the player did to the station since, null for nothing.
        private LoopFlight Played(string flight, bool route, Func<OrbitSegment, OrbitSegment> moved = null)
        {
            ForgedFlight f = FlightForge.Forge(world, ForgedFlights.FromUT, Flights[flight]);
            forged = f;
            f.Name = "past a moon to a station";
            f.AddStationsTo(world);
            f.PutInStore();
            HashSet<string> leftOut = f.AsLoopMission().ExcludedIntervalKeys;
            if (moved != null)
            {
                ForgedStation station = f.Stations.Last();
                world.AddStation(station.Pid, station.LaunchGuid, station.Name, moved(world.StationOrbit(station.Pid)));
            }
            LoopFlight l = LoopFlight.FromStore(world, f.Name);
            l = Said(() => route ? l.AsRoute() : l.Loop(m => m.ExcludedIntervalKeys.UnionWith(leftOut)));
            foreach (string s in log.Where(s => s.Contains("landing turn") || s.Contains("on its way to station") || s.Contains("Station of a loop")).Distinct())
                output.WriteLine(s);
            return l;
        }

        // jumpsAtTheEdge: how many of the launches may have no path to a turn with both in place.
        private void HasBothInPlace(LoopFlight l, int jumpsAtTheEdge = 0)
        {
            Assert.True(l.Refusal == null, l.Refusal);
            Assert.True(l.Unit.ReaimPlan.Value.MeetsItsMoonFirst);
            Assert.False(l.Unit.ReaimPlan.Value.WaitsDockedAtItsStation);
            AuditResult audit = Said(() => RuleAudit.Run(l, Launches));
            output.WriteLine(audit.Table());
            Assert.InRange(audit.Of(LoopEventKind.Edge).Where(r => r.SphereFraction > 0.01).Select(r => r.Launch).Distinct().Count(), 0, jumpsAtTheEdge);
            List<AuditRow> docks = audit.Of(LoopEventKind.Dock).Where(r => r.Event.StationPid == l.Unit.ReaimPlan.Value.ArrivalStationPid).ToList();
            Assert.Equal(Launches, docks.Count);
            Assert.All(docks, r => Assert.True(r.MissMeters < 5.0, r.Event.Name + " of launch " + r.Launch + " misses by " + r.MissMeters.ToString("F1", IC) + " m " + r.Reason));
        }

        // catches: a way in turned to the station with the moon elsewhere, or to the moon with empty space at the dock.
        [Theory]
        [InlineData("Tylo to Jool", false)]
        [InlineData("Tylo to Jool", true)]
        [InlineData("Tylo to a low one", false)]
        [InlineData("Laythe to Jool", false)]
        [InlineData("an orbit after Tylo", false)]
        [InlineData("two laps of Tylo", false)]
        [InlineData("down on Vall", true)]
        [InlineData("Ike's orbit", false)]
        [InlineData("Tylo from a station", false)]
        [InlineData("a low orbit first", false)]
        public void EveryLaunch_HasTheMoonAndTheStationInPlace(string flight, bool route)
            => HasBothInPlace(Played(flight, route));

        // A station that goes round only three times in a lap of the moon leaves two turns to choose from, so now and then a
        // launch has a path to neither. That one jumps at the edge, and still has both in place.
        [Fact]
        public void AHighStation_IsMetByEveryLaunch()
            => HasBothInPlace(Played("a high one", false), 1);

        // The same orbit, but the station is somewhere else on it than when the flight met it.
        [Theory]
        [InlineData(0.3, false)]
        [InlineData(-0.45, true)]
        public void AStationFurtherRoundItsOrbit_IsMetWhereItIsNow(double laps, bool route)
            => HasBothInPlace(Played("Tylo to Jool", route, orbit =>
            {
                orbit.meanAnomalyAtEpoch += 2.0 * Math.PI * laps;
                return orbit;
            }));

        private static OrbitSegment Higher(OrbitSegment orbit)
        {
            orbit.semiMajorAxis += 600e3;
            return orbit;
        }

        // A loop goes on to the station as it was recorded; a route needs the real one.
        [Fact]
        public void AStationThePlayerMoved_IsMetByALoopWhereTheRecordingHadIt()
        {
            LoopFlight l = Played("Tylo to Jool", false, Higher);
            Assert.True(l.Refusal == null, l.Refusal);
            Assert.Contains(log, s => s.Contains("Station of a loop") && s.Contains("inPlace=false"));
            Assert.True(l.Unit.ReaimPlan.Value.MeetsItsMoonFirst);
            Assert.True(l.Unit.ReaimPlan.Value.ArrivalStationAsRecorded);
        }

        [Theory]
        [InlineData(false)]
        [InlineData(true)]
        public void ARoute_HoldsWhileItsStationIsAway(bool moved)
        {
            LoopFlight l = Played("Tylo to Jool", true, moved ? Higher : (Func<OrbitSegment, OrbitSegment>)null);
            Assert.Equal(moved, RouteStationOrbitGate.TryGetHold(l.Route, l.Mission.Id, out _, out _, out _));
            Assert.Equal(moved, l.Unit.ReaimPlan.Value.ArrivalStationAsRecorded);
        }

        // With one station round the moon and one round the planet the launches go by the moon's own.
        // catches: a way in turned to the planet's station, with empty space where the ship docks at the moon.
        [Theory]
        [InlineData(false)]
        [InlineData(true)]
        public void AStationRoundTheMoonItself_ComesFirst(bool route)
        {
            LoopFlight l = Played("a station round Ike first", route);
            Assert.True(l.Refusal == null, l.Refusal);
            Assert.False(l.Unit.ReaimPlan.Value.MeetsItsMoonFirst);
            AuditResult audit = Said(() => RuleAudit.Run(l, Launches));
            output.WriteLine(audit.Table());
            uint atIke = forged.Stations.First().Pid;
            Assert.All(audit.Of(LoopEventKind.Dock).Where(r => r.Event.StationPid == atIke), r => Assert.True(r.MissMeters < 5.0, r.Event.Name + " of launch " + r.Launch + " misses by " + r.MissMeters.ToString("F1", IC) + " m " + r.Reason));
        }

        // The path keeps the moon's place only when it turns about the pole, and a tilted station is not on a path turned so.
        // catches: a flight that is said to meet both and jumps to the station.
        [Fact]
        public void ATiltedStation_IsSaidNotToBeTimed()
        {
            LoopFlight l = Played("Tylo to a tilted one", false);
            Assert.False(l.Unit.ReaimPlan.Value.MeetsItsMoonFirst);
            Assert.Contains(log, s => s.Contains("timed to the moon alone, reason=" + OrbitArrivalTurn.ReasonStationOffTheTurn));
        }

        // catches: launches kept from a plan that waited for another place of the station.
        [Fact]
        public void TheStationsPlace_TellsOnePlanFromAnother()
        {
            LoopFlight l = Played("Tylo to Jool", false);
            ReaimMissionPlan here = l.Unit.ReaimPlan.Value, further = here, moonAlone = here;
            Assert.True(here.LandingHold.GroundTurnsByItself);
            further.LandingHold.GroundAheadSeconds += 500.0;
            moonAlone.MeetsItsMoonFirst = false;
            ulong Digest(ReaimMissionPlan plan) => ReaimWindowDigest.Compute(new List<OrbitSegment>(), plan, l.Unit.ReaimSchedule.Value);
            Assert.NotEqual(Digest(here), Digest(further));
            Assert.NotEqual(Digest(here), Digest(moonAlone));
        }
    }
}
