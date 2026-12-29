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
    }
}
