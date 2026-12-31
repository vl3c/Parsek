using System;
using System.Collections.Generic;
using System.Linq;
using Parsek.Reaim;
using Xunit;
using TwoBodyOrbit = Parsek.BallisticExtrapolator.TwoBodyOrbit;

namespace Parsek.Tests.LoopRules
{
    /// <summary>Flights that stop at a moon of their own planet and go on from there to another planet (<c>TourWayThere</c>, rules file
    /// section 12): the ship waits at the moon until its window, and comes to it where it then is.</summary>
    [Collection("Sequential")]
    public class TourWayThereTests : IDisposable
    {
        private const double DaySeconds = 21600.0;
        private readonly LoopWorld world;
        private readonly List<string> log = new List<string>();

        public TourWayThereTests()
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

        // catches: a way there that is timed for the first launches only, and one that leaves out windows or waits at the moon for
        // the window after the next.
        [Theory]
        [InlineData("kerbin-mun-ground-duna-orbit", false)]
        [InlineData("kerbin-minmus-station-duna-orbit", false)]
        [InlineData("kerbin-minmus-base-duna-station", true)]
        [InlineData("kerbin-two-stations-duna-station", true)]
        [InlineData("kerbin-station-minmus-station-duna-orbit", false)]
        public void FortyYearsOn_EveryWindowIsFlown_WithNoJump(string name, bool route)
        {
            LoopFlight f = Play(name, route, 40.0);
            Assert.Contains(log, l => l.Contains("tour=Kerbin+") && l.Contains("@"));
            List<LaunchTable.Launch> launches = LaunchTable.First(f.Unit, 6);
            foreach ((LaunchTable.Launch a, LaunchTable.Launch b) in launches.Zip(launches.Skip(1), (a, b) => (a, b)))
                // One that waits near home for three things to fit comes there up to 150 days sooner.
                Assert.InRange((b.UT - a.UT) / DaySeconds, 850.0, name.StartsWith("kerbin-station-minmus") ? 1100.0 : 960.0);
            AuditResult audit = RuleAudit.Run(f, 3, f.NowUT);
            List<RuleBreak> broken = Situations.Judge(f, audit);
            Assert.True(broken.Count == 0, string.Join("; ", broken) + "\n" + audit.Table());
        }

        // catches: the ship of a loop that ran at the update thrown onto the new timing in the middle of its flight, and a loop
        // that keeps the old timing after it.
        [Theory]
        [InlineData("kerbin-minmus-ground-duna-landing")]
        [InlineData("kerbin-minmus-station-duna-orbit")]
        [InlineData("kerbin-station-minmus-ground-duna-orbit")]
        public void TheShipUnderWay_FinishesAsItStarted_AndTheNextOneTakesTheNewTiming(string name)
        {
            LoopFlight l = Play(name);
            double onUT = l.Mission.LoopAnchorUT, lasts = l.Unit.SpanEndUT - l.Unit.SpanStartUT;
            List<double> today = LaunchTable.First(l.Unit, 4).Select(x => x.UT).ToList();
            LoopFlight At(double updateUT, double loadUT)
            {
                l.Mission.LoopRules107FromUT = updateUT;
                LoopFlight again = l.Reload(loadUT);
                Assert.True(again.Refusal == null, again.Refusal);
                return again;
            }
            LoopFlight before = At(onUT + 6.0 * lasts, onUT);
            double leftUT = GhostPlaybackLogic.NextLoopLaunchUT(before.Unit, onUT), updatedUT = leftUT + 0.4 * lasts;
            LoopFlight after = At(updatedUT, updatedUT);
            for (double ut = updatedUT + 1.0; ut < leftUT + 0.98 * lasts; ut += lasts / 23.0)
            {
                double was = Assert.Single(FirstPassLandingTests.ShipsAt(before, ut).Values);
                Assert.Equal(was, Assert.Single(FirstPassLandingTests.ShipsAt(after, ut).Values), 0);
            }
            double nextUT = GhostPlaybackLogic.NextLoopLaunchUT(after.Unit, updatedUT);
            Assert.True(nextUT >= leftUT + 0.99 * lasts, "launches again after " + (nextUT - leftUT));
            Assert.Contains(today, ut => Math.Abs(ut - nextUT) < 1.0);
        }

        // catches: a flight with two things that each want their own time read with one stop: one of the two is missed at every launch.
        [Theory]
        [InlineData("kerbin-station-minmus-base-duna-station", "docked@Kerbin", "stands@Minmus")]
        [InlineData("kerbin-two-stations-duna-orbit", "docked@Kerbin", "docked@Kerbin")]
        [InlineData("kerbin-station-minmus-station-duna-orbit", "docked@Kerbin", "docked@Minmus")]
        public void TwoStopsBeforeTheWindow_AreEachMet(string name, string first, string second)
        {
            LoopFlight f = Play(name);
            Assert.Contains(log, l => l.Contains("tour=Kerbin+" + first + "-Kerbin+" + second));
            AuditResult audit = RuleAudit.Run(f, 6, f.NowUT);
            List<RuleBreak> broken = Situations.Judge(f, audit);
            Assert.True(broken.Count == 0, string.Join("; ", broken) + "\n" + audit.Table());
        }

        // catches: a ship that lets the last time go by when all its stops fit: it then stays docked for 140 days.
        [Theory]
        [InlineData("kerbin-station-minmus-station-duna-orbit", 105.0)]
        [InlineData("kerbin-station-mun-station-duna-orbit", 75.0)]
        public void ItLeavesTheFirstStation_AtTheLastTimeThatFits(string name, double mostDays)
        {
            AuditResult audit = RuleAudit.Run(Play(name), 6);
            Assert.InRange(audit.LongestWait(WaitWhere.Docked) / DaySeconds, 0.0, mostDays);
        }

        // catches: a station that goes round against the turn of its moon timed for a turn the other way: the ship undocks up to 496 km beside it.
        [Fact]
        public void AStationRoundTheMoonTheOtherWay_IsNotTurnedWithTheGroundBelowIt()
        {
            Play("kerbin-mun-backward-station-mun-ground-duna-orbit");
            Assert.Contains(log, l => l.Contains("tour=Kerbin+stands@Mun"));
            Assert.DoesNotContain(log, l => l.Contains("docked@Mun"));
        }

        // catches: a landing turned with the tilted station that the ship left before it: 3.9 km beside its place on the Mun.
        [Fact]
        public void ALandingAfterAStationOfTheSameMoon_IsOnItsPlace()
        {
            LoopFlight f = Play("kerbin-mun-station-mun-ground-duna-orbit");
            AuditResult audit = RuleAudit.Run(f, 6, f.NowUT);
            List<RuleBreak> broken = Situations.Judge(f, audit);
            Assert.True(broken.Count == 0, string.Join("; ", broken) + "\n" + audit.Table());
        }

        // The way the ship of a forged flight is read for its launches, and the first of them.
        private MissionTour Read(string name, out TourLaunches launches)
        {
            ForgedFlights.Make(world, name).PutInStore();
            LoopFlight f = LoopFlight.FromStore(world, "way-there");
            MissionStructure structure = MissionStructureBuilder.Build(f.Tree);
            MissionThroughLineView view = MissionThroughLineBuilder.Build(structure);
            Dictionary<int, GhostPlaybackLogic.LoopUnit.MemberWindow> windows = MissionMemberWindows.ComputeTrimmedMemberWindows(view,
                MissionCompositionBuilder.Build(structure), f.Committed, new HashSet<string>(), null, out _, out _, -1.0);
            MissionTour tour = MissionTour.Read(view, f.Committed, windows, (ITourBodies)world.Bodies, windows.Values.Min(w => w.StartUT),
                MissionMemberWindows.ComputeTimingSpanEndUT(windows, f.Committed, out _), out string reason);
            Assert.True(tour != null, reason);
            launches = new TourLaunches(tour, tour.Plan.EndUT, 0.0);
            while (launches.Count < 2 && !launches.Ended)
                launches.Step();
            Assert.Equal(2, launches.Count);
            return tour;
        }

        // catches: the laps flown while docked left out once as laps and once more with the stop, so that the clock is past the undock
        // a moment after the dock.
        [Fact]
        public void LapsWhileDockedAtTheMoon_AreLeftOutOnlyOnce()
        {
            LoopFlight f = Play("kerbin-minmus-orbit-station-duna-orbit");
            Assert.Contains(log, l => l.Contains("Kerbin+docked@Minmus"));
            foreach (LaunchTable.Launch launch in LaunchTable.First(f.Unit, 3))
            {
                Assert.True(f.Unit.RelaunchSchedule.TryGetLaunchTiming(launch.Cycle, out LaunchTimingEntry timing));
                List<GhostPlaybackLogic.LoopCut> cuts = timing.Cuts.OrderBy(cut => cut.StartUT).ToList();
                foreach ((GhostPlaybackLogic.LoopCut a, GhostPlaybackLogic.LoopCut b) in cuts.Zip(cuts.Skip(1), (a, b) => (a, b)))
                    Assert.True(a.StartUT + a.LengthSeconds <= b.StartUT);
            }
        }

        // catches: a way there that waits for ground which turns with the moon: no launch is ever found.
        [Fact]
        public void AMoonThatGoesRoundWithTheGroundOfItsPlanet_IsNotWaitedAt()
        {
            Play("duna-ground-ike-ground-kerbin-orbit");
            Assert.DoesNotContain(log, l => l.Contains("@Ike"));
        }

        // catches: a stage dropped on the way to the moon, and thrown out of the planet's space, that goes on round the Sun from where the
        // planet is at another time: that of the way on, which waits at the moon for longer or shorter than recorded.
        [Fact]
        public void AStageThatLeftBeforeTheStop_FliesOutByTheClockOfTheWayThere()
        {
            MissionTour tour = Read("kerbin-mun-ground-duna-orbit", out TourLaunches launches);
            TourWayThere there = tour.Plan.WayThere;
            TourBody kerbin = tour.Bodies.Find("Kerbin");
            double from = there.Stay.FromUT - 9000.0, leaves = there.Stay.FromUT - 3000.0;
            Assert.True(TwoBodyOrbit.TryCreate(new Vector3d(0.9 * kerbin.SoiRadius, 0.0, 0.0), new Vector3d(1500.0, 100.0, 0.0), kerbin.Mu, from, out TwoBodyOrbit way));
            for (int i = 0; i < 2; i++)
            {
                TourLaunch launch = launches[i];
                Assert.True(launch.TryFlyOut(tour.Plan, tour.Bodies, BallisticExtrapolator.CreateSegmentStoredFrame(way, "Kerbin", from, leaves), leaves, leaves + 1e6,
                    out OrbitSegment round));
                double live = launch.Aim.WayThere.StopUT - (there.Stay.AtUT - leaves);
                Assert.Equal(live, leaves + round.aimedClockSeconds, 1);
                Assert.True(TwoBodyOrbit.TryCreateFromSegmentStoredFrame(round, tour.Plan.RootMu, out TwoBodyOrbit orbit));
                orbit.GetStateAtUT(leaves, out Vector3d position, out _);
                kerbin.StateAt(live, out Vector3d planet, out _);
                Assert.InRange((position - planet).magnitude, 0.0, 2.0 * kerbin.SoiRadius);
            }
        }
    }
}
