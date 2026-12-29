using System;
using System.Collections.Generic;
using System.Linq;
using Parsek.Reaim;
using UnityEngine;
using Xunit;
using TwoBodyOrbit = Parsek.BallisticExtrapolator.TwoBodyOrbit;

namespace Parsek.Tests.LoopRules
{
    /// <summary>
    /// A big burn round the Sun far from any planet, on a flight past other planets (<see cref="TourKeptBurn"/>; rules file section
    /// 13: "The burn stays, once, between the same two arcs").
    /// </summary>
    [Collection("Sequential")]
    public class FarBurnTests : IDisposable
    {
        private const string PastEveToMoho = "kerbin-past-eve-burn-moho", PastEveToDuna = "kerbin-past-eve-burn-duna";
        // Some 12 years after these flights end: later than the launches the tests ask of 1.0.6.
        private const double LaterUT = 1.4e8;
        // While the second launch by the rules of 1.0.6 of the loop PastEveToMoho is under way.
        private const double InTheSecondOldRunUT = 1.3e8;
        private readonly LoopWorld world;
        private readonly List<string> log = new List<string>();

        public FarBurnTests()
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

        private LoopFlight Loop(string name, Action<Mission> change = null)
        {
            ForgedFlights.Make(world, name).PutInStore();
            MissionLoopUnitBuilder.SuppressLogging = false;
            LoopFlight l = LoopFlight.FromStore(world, name).Loop(change);
            Assert.Null(l.Refusal);
            return l;
        }

        private static string ToldOf(LoopCheckReport report, int launch)
            => string.Join("; ", report.Of("A2").Where(x => x.Launch == launch && x.Verdict == CheckVerdict.Fault).Select(x => x.What));

        // catches: a launch that goes from one planet to the next on one arc, past the burn between them; one that makes the burn
        // where it cannot be made, or by a jump, a corner or a wait that no other rule allows.
        [Theory]
        [InlineData(PastEveToMoho, 1100)]
        [InlineData(PastEveToDuna, 840)]
        public void EveryLaunchMakesTheBurn_AndPassesTheTenChecks(string name, int burn)
        {
            LoopFlight l = Loop(name);
            LoopCheckReport report = LoopCheck.Run(l, 3);
            Assert.All(LoopCheckReport.Checks, c => Assert.True(report.Verdict(c) == CheckVerdict.Ok || report.Verdict(c) == CheckVerdict.Accepted,
                c + "\n" + report.Details()));
            string line = log.First(x => x.Contains("farBurn="));
            double size = double.Parse(line.Substring(line.IndexOf("farBurn=", StringComparison.Ordinal) + 8).Split('m')[0]);
            Assert.InRange(size, burn - 60, burn + 60);
        }

        // catches: a ship that coasts with its engines dark through the burn it makes, or is not turned for it; and an engine of a
        // correction on the same way that lights.
        [Fact]
        public void TheEnginesAreLit_InTheBurnAlone()
        {
            LoopFlight l = Loop(PastEveToMoho);
            LaunchTable.Launch first = LaunchTable.First(l.Unit, 1)[0];
            Assert.True(l.Unit.RelaunchSchedule.TryGetLaunchTiming(first.Cycle, out LaunchTimingEntry timing));
            var path = (TourPath)timing.Path;
            string line = log.First(x => x.Contains("farBurn="));
            double burnUT = double.Parse(line.Substring(line.IndexOf('@') + 1).Split(' ')[0]);
            int member = l.Members.First(m => l.Committed[m].OrbitSegments?.Exists(o => o.bodyName == "Sun" && Math.Abs(o.startUT - burnUT) < 1.0) == true);
            Assert.True(((ReaimedTrajectory)path.Of(member, l.Committed[member])).TryGetAimedBurn(burnUT - 5.0, burnUT + 5.0, out _));
            double exactUT = l.Committed[member].OrbitSegments.Find(o => o.bodyName == "Sun" && Math.Abs(o.startUT - burnUT) < 1.0).startUT;
            PartEvent Lit(double ut, uint part) => new PartEvent { ut = ut, eventType = PartEventType.EngineIgnited, partPersistentId = part, value = 1f };
            Assert.Equal(new[] { (exactUT, 2u) }, path.EventsOf(new[] { Lit(exactUT, 2), Lit(exactUT + 5000.0, 3) }).Where(e => e.ut < exactUT + 6000.0)
                .Select(e => (e.ut, e.partPersistentId)));
        }

        // A loop with the burn whose last launch by the rules of 1.0.6, the first or the one asked for, is under way as the save loads.
        // To search for a launch takes 1 to 3 s, so each test asks for few.
        private LoopFlight LoopThatRan(out List<LaunchTable.Launch> old, out double loadUT, int launches = 1)
        {
            LoopFlight l = Loop(PastEveToMoho, m => m.LoopRules107FromUT = LaterUT);
            old = LaunchTable.First(l.Unit, launches);
            loadUT = old[launches - 1].UT + 0.4 * (l.Unit.SpanEndUT - l.Unit.SpanStartUT);
            Assert.True(loadUT < LaterUT);
            Assert.Contains(log, x => x.Contains("farBurn=") && x.Contains("asOf106Until="));
            l.Mission.LoopRules107FromUT = loadUT;
            return l.Reload(loadUT);
        }

        // catches: a loop that ran at the update and whose run under way changes its times; a rebuild after the old launches
        // were taken over handing the tour over a second time, which loses its ship.
        [Fact]
        public void ALoopThatRan_FinishesItsRun_OnEveryRebuild()
        {
            LoopFlight l = LoopThatRan(out List<LaunchTable.Launch> old, out double loadUT);
            List<LaunchTable.Launch> now = LaunchTable.First(l.Unit, 2);
            Assert.Equal(old.Select(x => x.UT), now.Take(1).Select(x => x.UT));
            Assert.True(GhostPlaybackLogic.TryGetRunUnderWay(l.Unit, loadUT, out double leftUT, out double endUT));
            Assert.Equal(old[0].UT, leftUT, 3);
            Assert.True(now[1].UT >= endUT);

            Assert.True(l.Unit.RelaunchSchedule.HandsOverItself);
            l.Build();
            Assert.True(l.Unit.RelaunchSchedule.HandsOverItself);
            Assert.Null(l.Unit.EarlierRun);
            Assert.Equal(now.Select(x => x.UT), LaunchTable.First(l.Unit, 2).Select(x => x.UT));
        }

        // catches: another load that changes a launch.
        [Fact]
        public void ALoopThatRan_FliesTheSameLaunchesAfterAnotherLoad()
        {
            LoopFlight l = LoopThatRan(out List<LaunchTable.Launch> old, out double loadUT);
            MissionLoopUnitBuilder.ForgetToursForTesting();
            Assert.Equal(old.Select(x => x.UT), LaunchTable.First(l.Reload(loadUT + 60.0).Unit, 1).Select(x => x.UT));
        }

        // catches: a launch after the update that still leaves the burn out; the check itself, which has to say of a launch
        // without the burn that it lacks it.
        [Theory]
        [InlineData(1, 2)]
        [InlineData(2, 0)]
        public void ALoopThatRan_MakesTheBurnFromItsNextLaunchOn(int launchesBefore, int launchesAfter)
        {
            LoopFlight l = LoopThatRan(out List<LaunchTable.Launch> old, out double loadUT, launchesBefore);
            LoopCheckReport report = LoopCheck.Run(l, launchesBefore + launchesAfter);
            for (int launch = 0; launch < launchesBefore; launch++)
                Assert.Equal(old[launch].UT, report.Launches.Single(x => x.Launch == launch + 1).LaunchUT, 3);
            for (int launch = 1; launch <= launchesBefore; launch++)
                Assert.Contains("is not made", ToldOf(report, launch));
            for (int launch = launchesBefore + 1; launch <= launchesBefore + launchesAfter; launch++)
                Assert.Equal("", ToldOf(report, launch));
            if (launchesBefore == 2)
                Assert.InRange(InTheSecondOldRunUT, old[1].UT, loadUT);
        }

        // The case above that goes on after two old launches, without the search for the old ones: the two together take over 10 s.
        [Fact]
        public void ALoopWithTwoRunsBehindIt_MakesTheBurnInTheThird()
        {
            LoopFlight l = Loop(PastEveToMoho, m => m.LoopRules107FromUT = InTheSecondOldRunUT).Reload(InTheSecondOldRunUT);
            LoopCheckReport report = LoopCheck.Run(l, 3);
            Assert.True(report.Launches.Single(x => x.Launch == 2).LaunchUT < InTheSecondOldRunUT);
            Assert.Contains("is not made", ToldOf(report, 2));
            Assert.Equal("", ToldOf(report, 3));
        }

        // catches: old launches on a loop switched on today; a burn that changes no launch, on which the tests above say nothing.
        [Fact]
        public void ALoopSwitchedOnToday_HasNoneOfTheOldLaunches()
        {
            LoopFlight l = Loop(PastEveToMoho);
            List<double> today = LaunchTable.First(l.Unit, 2).Select(x => x.UT).ToList();
            l.Mission.LoopRules107FromUT = LaterUT;
            Assert.True(Math.Abs(LaunchTable.First(l.Build().Unit, 1)[0].UT - today[0]) > 10.0 * 86400.0);
            l.Mission.LoopRules107FromUT = l.Mission.LoopAnchorUT;
            Assert.Equal(today, LaunchTable.First(l.Build().Unit, 2).Select(x => x.UT));
        }

        // catches: a loop switched on shortly before the update that sets a ship under way, as from the past, where none was.
        [Fact]
        public void ALoopWithNoShipUnderWay_LaunchesNoneBeforeTheUpdate()
        {
            LoopFlight l = Loop(PastEveToMoho);
            double firstUT = LaunchTable.First(l.Unit, 1)[0].UT, loadUT = firstUT + 1000.0;
            l.Mission.LoopRules107FromUT = loadUT;
            l = l.Reload(loadUT);
            Assert.True(LaunchTable.First(l.Unit, 1)[0].UT >= loadUT);
        }

        private readonly OrbitSegment[] way = new OrbitSegment[4];

        // Orbits round the Sun, each a burn of so many m/s along the way after the one before it, at these times.
        private List<OrbitSegment> Orbits(double endUT, params (double AtUT, double Speed)[] burns)
        {
            double mu = world.Bodies.GravParameter("Sun"), radius = 13.6e9;
            Assert.True(TwoBodyOrbit.TryCreate(new Vector3d(radius, 0, 0), new Vector3d(0, 1.05 * Math.Sqrt(mu / radius), 0), mu, 0.0, out TwoBodyOrbit on));
            var orbits = new List<OrbitSegment>();
            double from = 0.0;
            foreach ((double at, double speed) in burns)
            {
                orbits.Add(TourLaunchSegment(on, from, at));
                on.GetStateAtUT(at, out Vector3d p, out Vector3d v);
                Assert.True(TwoBodyOrbit.TryCreate(p, v + v.normalized * speed, mu, at, out on));
                from = at;
            }
            orbits.Add(TourLaunchSegment(on, from, endUT));
            return orbits;
        }

        private static OrbitSegment TourLaunchSegment(TwoBodyOrbit on, double from, double until)
            => TourLaunch.InRecordedTime(on, "Sun", 0.0, from, until);

        private TourKeptBurn Read(double endUT, out List<string> notKept, params (double, double)[] burns)
            => Read(default, endUT, out notKept, burns);

        private TourKeptBurn Read(SpeedLimits limits, double endUT, out List<string> notKept, params (double, double)[] burns)
        {
            notKept = new List<string>();
            return TourKeptBurn.Read(Orbits(endUT, burns), endUT, world.Bodies.GravParameter("Sun"),
                (some, until) => new TourArc { StartUT = some[0].startUT, EndUT = until, PartTurnSeconds = until - some[0].startUT }, notKept, limits);
        }

        // catches: a correction taken for a burn that has to stay, and one that has to stay taken for a correction.
        [Theory]
        [InlineData(484.0, false)]
        [InlineData(690.0, false)]
        [InlineData(710.0, true)]
        [InlineData(840.0, true)]
        public void OnlyABigBurn_IsKept(double speed, bool kept)
        {
            TourKeptBurn burn = Read(5e6, out List<string> notKept, (2e6, speed));
            Assert.Equal(kept, burn != null);
            Assert.Empty(notKept);
            if (!kept)
                return;
            Assert.Equal(speed, burn.Speed, 1);
            Assert.Equal(2e6, burn.UT, 3);
            Assert.Equal(0.4, burn.Share, 3);
        }

        // catches: a correction as large as the planets are, in a system 2.5 times as large, taken for a burn that has to stay.
        [Theory]
        [InlineData(1090.0, false)]
        [InlineData(1125.0, true)]
        public void InALargerSystem_ABigBurnIsStronger(double speed, bool kept)
            => Assert.Equal(kept, Read(SpeedLimits.OfHome(2.5 * 3.5316e12, 600000.0), 5e6, out _, (2e6, speed)) != null);

        // catches: a second big burn dropped without a word, and one that ends where the arc does.
        [Fact]
        public void ABurnThatIsNotKept_IsSaidWithItsReason()
        {
            TourKeptBurn burn = Read(5e6, out List<string> notKept, (1e6, 900.0), (3e6, 1200.0));
            Assert.Equal(1200.0, burn.Speed, 1);
            Assert.Equal("900m/s@1000000: a stronger one is on the same arc", Assert.Single(notKept));
            Assert.Null(Read(5e6, out notKept, (4.95e6, 900.0)));
            Assert.Equal("900m/s@4950000: at the end of its arc", Assert.Single(notKept));
        }

        // catches: one burn recorded as two orbits taken for two smaller ones.
        [Fact]
        public void ABurnInTwoStretches_IsOne()
        {
            TourKeptBurn burn = Read(5e6, out _, (2e6, 500.0), (2e6 + 600.0, 500.0));
            Assert.Equal(1000.0, burn.Speed, 0);
            Assert.Equal(2e6, burn.FromUT, 3);
            Assert.Equal(2e6 + 600.0, burn.UT, 3);
        }

        // catches: a ship that pushes along its way while the path it is drawn on bends the other way.
        [Fact]
        public void TheShipIsTurned_SoThatItPushesTheWayTheLaunchBends()
        {
            TourKeptBurn burn = Read(5e6, out _, (2e6, 1000.0));
            Vector3d at = new Vector3d(15e9, 0, 0), v = new Vector3d(0, 9000, 0);
            Assert.Equal(1.0, Math.Abs(burn.ThrustTurn(at, v, v + new Vector3d(0, 1000, 0)).w), 4);
            Quaternion back = burn.ThrustTurn(at, v, v - new Vector3d(0, 1000, 0));
            Vector3 pushes = TrajectoryMath.PureRotateVector(back, new Vector3(0, 0, 1));
            Assert.Equal(-1.0, pushes.z, 3);
        }

        // catches: a launch from before the update on the new path; a supply route that never takes the landings of 1.0.7.
        [Fact]
        public void TheLaunchesOf106_FollowNoRuleOf107_AndARouteTakesItsLandings()
        {
            var loop = new Mission("m", "t", "Loop");
            Assert.True(LaunchSettings.For(loop).KeepsFarBurns);
            Assert.True(LaunchSettings.For(loop).LandsWithItsProbes);
            Assert.False(LaunchSettings.For(loop, default(UnitTiming).AsOf106()).LandsWithItsProbes);
            Assert.False(LaunchSettings.For(loop, default(UnitTiming).AsOf106()).KeepsFarBurns);
            loop.IsRouteOwned = true;
            foreach (double fromUT in new[] { 0.0, double.NaN })
            {
                // Without a date it is a route as 1.0.6 has it.
                loop.LoopRules107FromUT = fromUT;
                LaunchSettings route = LaunchSettings.For(loop);
                Assert.All(new[] { route.KeepsFarBurns, route.TurnsPastMoons, route.LandsWithItsProbes, route.RidesPastMoons, route.MeetsMoonsBesideTheGround },
                    on => Assert.Equal(!double.IsNaN(fromUT), on));
            }
            loop.LoopRules107FromUT = 0.0;
            Assert.False(LaunchSettings.For(loop, default(UnitTiming).AsOf106()).LandsWithItsProbes);
        }
    }
}
