using System;
using System.Collections.Generic;
using System.Linq;
using Parsek.Reaim;
using Xunit;
using TwoBodyOrbit = Parsek.BallisticExtrapolator.TwoBodyOrbit;

namespace Parsek.Tests.LoopRules
{
    /// <summary>Flights that never leave their planet and wait for 200 days on the way (rules file section 15): the wait is as short as what
    /// comes after it allows.</summary>
    [Collection("Sequential")]
    public class LongWaitTests : IDisposable
    {
        private const double DaySeconds = 21600.0;
        private readonly LoopWorld world;
        private readonly List<string> log = new List<string>();

        public LongWaitTests()
        {
            LoopFlight.ResetProduct();
            world = LoopWorld.Stock();
            ParsekLog.TestSinkForTesting = log.Add;
        }

        public void Dispose()
        {
            world.Dispose();
            LoopFlight.ResetProduct();
            ParsekLog.ResetTestOverrides();
        }

        private LoopFlight Play(string name, bool route = false, double laterYears = 0.0)
        {
            MissionLoopUnitBuilder.SuppressLogging = false;
            LoopFlight f = ForgedFlights.Play(world, name, route, laterYears);
            Assert.True(f.Refusal == null, f.Refusal);
            return f;
        }

        // catches: a launch every 200 days all the same, for one a route whose interval still counts the time that is left out; a timing
        // that holds for the first launches only.
        [Theory]
        [InlineData("kerbin-long-low-orbit-landing", false, 1.0)]
        [InlineData("kerbin-long-low-orbit-station", false, 2.0)]
        [InlineData("kerbin-long-low-orbit-station", true, 2.0)]
        [InlineData("kerbin-long-docked-landing", false, 1.0)]
        [InlineData("kerbin-long-ground-mun", false, 3.0)]
        [InlineData("kerbin-mun-long-orbit-landing", false, 5.0)]
        [InlineData("kerbin-mun-long-ground-and-back", false, 5.0)]
        [InlineData("kerbin-mun-long-ground-hop", false, 3.0)]
        [InlineData("kerbin-mun-long-ground-mun-station", true, 3.0)]
        [InlineData("kerbin-mun-long-base-kerbin-station", false, 6.0)]
        [InlineData("kerbin-mun-long-base-kerbin-station", true, 6.0)]
        [InlineData("kerbin-long-low-orbit-station" + ForgedFlights.LeftInItsWait, true, 2.0)]
        [InlineData("kerbin-long-docked-landing" + ForgedFlights.LeftInItsWait, false, 1.0)]
        [InlineData("kerbin-mun-long-orbit-landing" + ForgedFlights.LeftInItsWait, false, 5.0)]
        [InlineData("kerbin-mun-long-ground-and-back" + ForgedFlights.LeftInItsWait, false, 5.0)]
        [InlineData("kerbin-mun-long-base-kerbin-station" + ForgedFlights.LeftInItsWait, false, 6.0)]
        public void TwentyYearsOn_ALaunchComesEveryFewDays_WithNoJump(string name, bool route, double days)
        {
            LoopFlight f = Play(name, route, 20.0);
            Assert.Contains(log, l => l.Contains("method=long-wait refused=[]"));
            List<LaunchTable.Launch> launches = LaunchTable.First(f.Unit, 8);
            Assert.Equal(8, launches.Count);
            Assert.InRange((launches[7].UT - launches[0].UT) / 7.0 / DaySeconds, 0.0, days);
            AuditResult audit = RuleAudit.Run(f, 3, f.NowUT);
            List<RuleBreak> broken = Situations.Judge(f, audit).Where(b => b.Rule != LoopRule.Wait).ToList();
            Assert.True(broken.Count == 0, string.Join("; ", broken) + "\n" + audit.Table());
        }

        // catches: a launch missed for weeks where the station goes round nearly as the low orbit does and that orbit is tilted by a hair: the part of
        // a lap the ship goes on for then comes to more than half of one in the middle of the search.
        [Theory]
        [InlineData(false)]
        [InlineData(true)]
        public void LapsJustAboveTheStation_NoLaunchIsMissedForWeeks(bool route)
        {
            MissionLoopUnitBuilder.SuppressLogging = false;
            ForgedFlight made = FlightForge.Forge(world, ForgedFlights.FromUT, new[]
                { Stop.Ground("Kerbin", -0.0972, -74.5577), Stop.Orbit("Kerbin", 210e3, 400.0), Stop.Station("K", "Kerbin", 200e3) });
            made.Name = "long-wait";
            LoopFlight f = ForgedFlights.Play(world, made, route);
            Assert.True(f.Refusal == null, f.Refusal);
            Assert.Contains(log, l => l.Contains("method=long-wait"));
            List<LaunchTable.Launch> launches = LaunchTable.First(f.Unit, 40);
            Assert.Equal(40, launches.Count);
            for (int i = 1; i < launches.Count; i++)
                Assert.InRange((launches[i].UT - launches[i - 1].UT) / DaySeconds, 0.0, 10.0);
        }

        // catches: the ship of a loop that ran at the update thrown out of its long wait, and a loop that keeps the wait after it.
        [Theory]
        [InlineData("kerbin-mun-long-ground-and-back", 1.4)]
        [InlineData("kerbin-long-low-orbit-station", 1.4)]
        [InlineData("kerbin-mun-long-orbit-landing", 2.1)]
        public void TheShipUnderWay_FinishesAsItStarted_AndTheNextOneWaitsShortly(string name, double runs)
        {
            LoopFlight l = Play(name);
            double lasts = l.Unit.SpanEndUT - l.Unit.SpanStartUT, updatedUT = l.Mission.LoopAnchorUT + runs * lasts;
            l.Mission.LoopRules107FromUT = updatedUT;
            l = l.Reload(updatedUT);
            Assert.True(l.Refusal == null, l.Refusal);
            Assert.True(GhostPlaybackLogic.TryGetRunUnderWay(l.Unit.EarlierRun.Unit, updatedUT, out double leftUT, out double endUT));
            Assert.InRange(endUT - leftUT, 0.99 * lasts, lasts + 2.0 * DaySeconds);
            double at = Assert.Single(FirstPassLandingTests.ShipsAt(l, updatedUT + 1.0).Values);
            for (double later = 0.0; updatedUT + 1.0 + later < endUT - 5.0 * DaySeconds; later += lasts / 23.0)
                Assert.Equal(at + later, Assert.Single(FirstPassLandingTests.ShipsAt(l, updatedUT + 1.0 + later).Values), 0);
            double nextUT = GhostPlaybackLogic.NextLoopLaunchUT(l.Unit, updatedUT);
            Assert.InRange((nextUT - endUT) / DaySeconds, -0.01, 10.0);
            Assert.InRange((GhostPlaybackLogic.NextLoopLaunchUT(l.Unit, nextUT + 1.0) - nextUT) / DaySeconds, 0.0, 10.0);
        }

        // catches: a ship left standing on Duna and flown home later that waits there for as long as the player was away; one flown on from
        // another place taken for the same stand; a loop that ran at the update thrown onto the shorter wait.
        [Fact]
        public void LeftOnDunaAndFlownHomeLater_ItWaitsForTheNextWindowOnly()
        {
            List<double> whole = LaunchTable.First(Play("kerbin-duna-and-back").Unit, 3).ConvertAll(l => Math.Round(l.UT));
            RecordingStore.ResetForTesting();
            LoopFlight left = Play("kerbin-duna-and-back" + ForgedFlights.LeftInItsWait);
            Assert.Equal(whole, LaunchTable.First(left.Unit, 3).Select(l => Math.Round(l.UT)));
            left.Mission.LoopRules107FromUT = left.NowUT + 1e7;
            log.Clear();
            left = left.Reload(left.NowUT);
            Assert.Contains(log, l => l.Contains("asOf106Until="));
        }

        [Theory]
        [InlineData(0.0, true)]
        [InlineData(0.2, false)]
        public void FlownOnFromAnotherPlace_ItIsNoStand(double degreesOff, bool isOne)
        {
            ForgedFlight f = ForgedFlights.Make(world, "kerbin-mun-long-ground-and-back" + ForgedFlights.LeftInItsWait);
            BranchPoint on = f.Tree.BranchPoints.Single(b => b.Type == BranchPointType.VesselSwitchContinuation);
            TrackSection stands = f.Tree.Recordings[on.ChildRecordingIds[0]].TrackSections[0];
            Assert.Equal(SegmentEnvironment.SurfaceStationary, stands.environment);
            for (int i = 0; i < stands.frames.Count; i++)
            {
                TrajectoryPoint p = stands.frames[i];
                p.latitude += degreesOff;
                stands.frames[i] = p;
            }
            f.PutInStore();
            MissionLoopUnitBuilder.SuppressLogging = false;
            LoopFlight.FromStore(world, "flown on").Loop();
            Assert.Equal(isOne, log.Exists(l => l.Contains("method=long-wait")));
        }

        // catches: a wait cut short while another ship of the mission flies: that one would be thrown forward with it.
        [Fact]
        public void AProbeLetGoInTheWait_KeepsTheWait()
        {
            ForgedFlight f = ForgedFlights.Make(world, "kerbin-mun-long-orbit-landing");
            f.PutInStore();
            Recording ship = f.Committed.First(r => r.OrbitSegments.Any(s => s.bodyName == "Mun" && s.endUT - s.startUT > 1e6));
            OrbitSegment laps = ship.OrbitSegments.First(s => s.bodyName == "Mun" && s.endUT - s.startUT > 1e6);
            double parts = 0.5 * (laps.startUT + laps.endUT), mu = ((ITourBodies)world.Bodies).Find("Mun").Mu;
            Assert.True(TwoBodyOrbit.TryCreateFromSegmentStoredFrame(laps, mu, out TwoBodyOrbit orbit));
            orbit.GetStateAtUT(parts, out Vector3d at, out Vector3d velocity);
            Assert.True(TwoBodyOrbit.TryCreate(at, 1.05 * velocity, mu, parts, out TwoBodyOrbit away));
            var probe = new Recording
            {
                RecordingId = "probe", TreeId = f.Tree.Id, VesselName = "Probe", VesselPersistentId = 777u, RecordedVesselGuid = Guid.NewGuid().ToString("N"),
                ParentAnchorRecordingId = ship.RecordingId, StartBodyName = "Mun", StartSituation = "Orbiting", ParentBranchPointId = "parts",
                ExplicitStartUT = parts, ExplicitEndUT = parts + 1e5,
            };
            probe.OrbitSegments.Add(BallisticExtrapolator.CreateSegmentStoredFrame(away, "Mun", parts, parts + 1e5));
            var let = new BranchPoint { Id = "parts", UT = parts, Type = BranchPointType.JointBreak };
            let.ParentRecordingIds.Add(ship.RecordingId);
            let.ChildRecordingIds.Add(probe.RecordingId);
            f.Tree.BranchPoints.Add(let);
            f.Tree.Recordings[probe.RecordingId] = probe;
            RecordingStore.AddRecordingWithTreeForTesting(probe);
            MissionLoopUnitBuilder.SuppressLogging = false;
            LoopFlight flight = LoopFlight.FromStore(world, "a probe in the wait").Loop();
            Assert.True(flight.Refusal == null, flight.Refusal);
            Assert.Contains(log, l => l.Contains("refused=[long-wait: "));
            Assert.DoesNotContain(log, l => l.Contains("method=long-wait"));
        }

        // catches: a wait that another way of timing launches as often with, taken over for nothing.
        [Fact]
        public void AWaitOfAFewLaps_IsLeftToTheOtherMethods()
        {
            Play("kerbin-ground-orbit-station");
            Assert.Contains(log, l => l.Contains("refused=[long-wait: no-long-wait; "));
        }

        private const double Long = 4.32e5;
        private static Stop Pad() => Stop.Ground("Kerbin", -0.0972, -74.5577);
        private static Stop Low(string body, double height, double laps = 1.3, double tilt = double.NaN) => Stop.Orbit(body, height, laps, tilt);
        private static Stop Down(string body, double stay = 600.0) => Stop.Ground(body, waitSeconds: stay);
        private static Stop At(string name, string body, double height, double tilt = double.NaN) => Stop.Station(name, body, height, tilt);
        private static Stop[] Flown(params Stop[] stops) => stops;

        private static readonly Dictionary<string, Func<Stop[]>> Shapes = new Dictionary<string, Func<Stop[]>>
        {
            // A moon on a tilted or stretched orbit is higher or further out than the turned way: the coasts to and from it are aimed.
            { "past Minmus and home", () => Flown(Pad(), Low("Kerbin", 100e3, 500), Low("Minmus", 20e3, 2), Down("Kerbin")) },
            { "docked, then to Minmus", () => Flown(Pad(), Stop.Station("K", "Kerbin", 200e3, waitSeconds: Long), Low("Minmus", 20e3)) },
            { "Minmus to Minmus", () => Flown(Pad(), Low("Kerbin", 100e3), Down("Minmus", 2.0 * Long), Down("Minmus")) },
            { "Eve to Gilly", () => Flown(Low("Eve", 150e3, 500), Low("Gilly", 20e3)) },
            { "Gilly and back", () => Flown(Low("Eve", 1000e3, 60), Low("Gilly", 20e3, 2), Low("Eve", 300e3)) },
            { "Gilly and back, seldom in reach", () => Flown(Low("Eve", 1000e3, 100), Low("Gilly", 20e3, 2), Low("Eve", 1000e3)) },
            { "docked, then Gilly and back", () => Flown(Low("Eve", 150e3), Stop.Station("E", "Eve", 200e3, waitSeconds: 10.0 * Long), Low("Gilly", 20e3, 2), Low("Eve", 300e3)) },
            // The ground of such a moon is not where a turn has it.
            { "Duna to the ground of Ike", () => Flown(Down("Duna"), Low("Duna", 80e3, 500), Down("Ike")) },
            { "the ground of Bop", () => Flown(Low("Jool", 1000e3), Down("Bop", 1.08e6), Low("Jool", 1000e3)) },
            // Laps turned about the axis of a tilted station do not go on as those before them.
            { "to a tilted station", () => Flown(Pad(), Low("Kerbin", 100e3, 500), At("K", "Kerbin", 250e3, 5.0)) },
            { "Mun laps to a tilted station", () => Flown(Down("Mun"), Low("Mun", 30e3, 300), At("M", "Mun", 50e3, 0.6)) },
            { "Mun ground and a tilted station", () => Flown(Down("Mun", Long), At("M", "Mun", 50e3, 40.0)) },
            { "a tilted station, then laps at home", () => Flown(Pad(), Low("Kerbin", 100e3), At("M", "Mun", 50e3, 40.0), Low("Kerbin", 100e3, 500), Down("Kerbin")) },
            { "into another plane among the laps", () => Flown(Pad(), Low("Kerbin", 100e3, 200), Low("Kerbin", 100e3, 200, 20.0), Down("Kerbin")) },
            // The second dock is with the real station as well.
            { "down and back to the station", () => Flown(Pad(), At("K", "Kerbin", 200e3), Down("Kerbin", Long), Stop.Again("K")) },
            { "laps and back to the station", () => Flown(Pad(), At("K", "Kerbin", 200e3), Low("Kerbin", 400e3, 200), Stop.Again("K")) },
        };

        // catches: a step, or a landing or a dock beside its place, in a flight whose wait is cut though a turn and a time do not have all in place.
        [Theory]
        [InlineData("past Minmus and home", true)]
        [InlineData("docked, then to Minmus", true)]
        [InlineData("Minmus to Minmus", true)]
        [InlineData("Eve to Gilly", true)]
        [InlineData("Gilly and back", true)]
        [InlineData("Gilly and back, seldom in reach", false)]
        [InlineData("docked, then Gilly and back", true)]
        [InlineData("Duna to the ground of Ike", false)]
        [InlineData("the ground of Bop", false)]
        [InlineData("to a tilted station", false)]
        [InlineData("Mun laps to a tilted station", false)]
        [InlineData("Mun ground and a tilted station", false)]
        [InlineData("a tilted station, then laps at home", true)]
        // The laps on one side of the burn are left out, never those over it.
        [InlineData("into another plane among the laps", true)]
        [InlineData("down and back to the station", true)]
        [InlineData("laps and back to the station", true)]
        public void AWaitIsCut_OnlyWhereAllStaysInPlace(string shape, bool isCut)
        {
            ForgedFlight made = FlightForge.Forge(world, ForgedFlights.FromUT, Shapes[shape]());
            made.Name = shape;
            MissionLoopUnitBuilder.SuppressLogging = false;
            LoopFlight f = ForgedFlights.Play(world, made, false);
            Assert.True(f.Refusal == null, f.Refusal);
            Assert.Equal(isCut, log.Exists(l => l.Contains("method=long-wait")));
            AuditResult audit = RuleAudit.Run(f, 8);
            Assert.Equal(8, audit.Launches.Count);
            Assert.True(audit.WorstJump < 2.0 && audit.WorstEdgeFraction < 0.01 && !audit.Rows.Any(r => r.MissMeters > 2.0)
                && audit.Launches.All(l => l.Missing.Count + l.Unplaced.Count == 0), audit.Table());
        }

        // catches: a loop the player has fly every day, several ships at a time, sent one ship at a time because its wait is cut.
        [Fact]
        public void AnIntervalShorterThanTheFlight_KeepsItsShips()
        {
            LoopFlight f = Play("kerbin-long-low-orbit-landing");
            f.Mission.LoopTimeUnit = LoopTimeUnit.Sec;
            f.Mission.LoopIntervalSeconds = 20.0 * DaySeconds;
            log.Clear();
            f = f.Reload(f.NowUT);
            Assert.True(f.Refusal == null, f.Refusal);
            Assert.Contains(log, l => l.Contains("refused=[long-wait: launches-while-one-is-under-way; "));
            Assert.True(f.Unit.OverlapCadenceSeconds < f.Unit.SpanEndUT - f.Unit.SpanStartUT);
        }
    }
}
