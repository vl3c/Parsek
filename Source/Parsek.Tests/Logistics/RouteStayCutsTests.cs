using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Threading;
using Parsek.Logistics;
using Xunit;

namespace Parsek.Tests.Logistics
{
    /// <summary>
    /// What a supply route's loop leaves out of its docked stays
    /// (plan-route-instant-docks.md step 2): 10 s kept per stop on the ground, everything else
    /// kept with a reason. The fixture's own numbers are pinned in
    /// <c>RouteDockedStaysTests.RoverRelayFixture_HoldsOneLandedGroundStayAtRoverB</c>.
    /// </summary>
    public class RouteStayCutsTests
    {
        private static RouteDockedStay Ground(string id, double dock, double undock, int stop = -1)
        {
            return new RouteDockedStay
            {
                GroundStop = stop >= 0 ? stop : (int)dock,
                WindowId = id,
                DockUT = dock,
                UndockUT = undock,
                StaySeconds = undock - dock,
                Landed = true,
                Row = RouteDockedStays.RowLandedGround,
                KeptSeconds = 0.0,
                MovedMeters = 0.0,
                TurnedDegrees = 0.0
            };
        }

        private static RouteStayCutPlan Plan(params RouteDockedStay[] stays)
        {
            return RouteStayCuts.Plan(stays, 0.0, 1000.0);
        }

        // catches: a docked wait before the way back cut by a fixed length (every launch picks its
        // own), the wait with the fewer laps handed over, or one at a station the route is not
        // timed to (A to C to B to A is timed to C), or from before the timed dock.
        [Fact]
        public void StayBeforeTheWayBack_IsKept_AndTheLongestIsHandedOver()
        {
            RouteDockedStay Wait(string id, double dock, double laps, uint station = 2) => new RouteDockedStay
            {
                WindowId = id, DockUT = dock, UndockUT = dock + 200.0, StaySeconds = 200.0, KeptSeconds = 0.0,
                Row = RouteDockedStays.RowStationReturn, ReturnsToStart = true, StationPid = station,
                OnRailsStartUT = dock, OnRailsEndUT = dock + laps * 10.0, OnRailsLapSeconds = 10.0,
            };

            RouteStayCutPlan Timed(double dock, params RouteDockedStay[] stays) => RouteStayCuts.Plan(stays, 0.0, 1000.0, dock);

            RouteStayCutPlan plan = Timed(100.0, Wait("a", 100.0, 0.5), Wait("b", 300.0, 7.0), Wait("c", 600.0, 2.0));

            Assert.Empty(plan.Cuts);
            Assert.All(plan.Kept, k => Assert.Equal("timed-per-launch", k.Reason));
            Assert.True(plan.ReturnsToStart);
            Assert.Equal("b", plan.ReturnStay.WindowId);
            plan = Timed(100.0, Wait("a", 100.0, 0.5));
            Assert.True(plan.ReturnsToStart);
            Assert.Null(plan.ReturnStay);

            Assert.Equal("c", Timed(600.0, Wait("b", 300.0, 7.0), Wait("c", 600.0, 2.0)).ReturnStay.WindowId);
            foreach (RouteStayCutPlan other in new[]
                { Timed(100.0, Wait("b", 300.0, 7.0)), Timed(double.NaN, Wait("b", 300.0, 7.0)),
                  Timed(300.0, Wait("b", 300.0, 7.0, station: 0)) })
            {
                Assert.False(other.ReturnsToStart);
                Assert.Null(other.ReturnStay);
                Assert.Equal("not-the-timed-station", Assert.Single(other.Kept).Reason);
            }
            Assert.False(Plan(Ground("g", 100.0, 200.0)).ReturnsToStart);
        }

        // catches: a pair that drove or turned while docked losing that from the loop, or a pair
        // whose places or rotations could not be read being taken for a parked one.
        [Theory]
        [InlineData(0.5, 1.0, null)]
        [InlineData(2.0, 5.0, null)]
        [InlineData(2.01, 0.0, "moved-while-docked")]
        [InlineData(0.0, 5.01, "moved-while-docked")]
        [InlineData(double.NaN, 0.0, "movement-unread")]
        [InlineData(0.0, double.NaN, "movement-unread")]
        public void GroundStayThatMoved_IsKept(double moved, double turned, string reason)
        {
            RouteDockedStay stay = Ground("a", 100.0, 160.0);
            stay.MovedMeters = moved;
            stay.TurnedDegrees = turned;

            RouteStayCutPlan plan = Plan(stay);

            Assert.Equal(reason == null ? 1 : 0, plan.Cuts.Count);
            Assert.Equal(reason, reason == null ? null : Assert.Single(plan.Kept).Reason);
        }

        // catches: a stay at or under the pause cut, or one just over it kept whole.
        [Theory]
        [InlineData(100.0, 109.9, 0.0)]
        [InlineData(100.0, 110.0, 0.0)]
        [InlineData(100.0, 110.1, 0.1)]
        [InlineData(100.0, 156.72, 46.72)]
        public void GroundStay_KeepsTenSeconds(double dock, double undock, double cut)
        {
            RouteStayCutPlan plan = Plan(Ground("a", dock, undock));

            Assert.Equal(cut, plan.CutSeconds, 6);
            if (cut <= 0.0)
            {
                Assert.Empty(plan.Cuts);
                Assert.Equal(RouteStayCuts.KeptShort, Assert.Single(plan.Kept).Reason);
                return;
            }
            RouteStayCut only = Assert.Single(plan.Cuts);
            Assert.Equal(dock + 5.0, only.StartUT, 9);
            Assert.Equal(undock - 5.0, only.EndUT, 9);
            Assert.Empty(plan.Kept);
        }

        // catches: a cut of rounding noise on a 10 s stay years into a game.
        [Fact]
        public void TenSecondsLateInAGame_IsNotCut()
        {
            double dock = 9.2e8 + 0.1;
            RouteStayCutPlan plan = RouteStayCuts.Plan(new[] { Ground("a", dock, dock + 10.0 + 2e-7) }, 9.2e8 - 50.0, 9.3e8);
            Assert.Empty(plan.Cuts);
        }

        // catches: the pause taken at every dock of one stop, two stops sharing one pause, the flight
        // between the undock and the re-dock cut with the docks; and cuts out of order (the clock
        // walks them by start).
        [Theory]
        [InlineData(0, 0, 200.25, 229.75)]
        [InlineData(0, 1, 205.0, 225.0)]
        public void TwoStays_OnePausePerStop_InOrder(int stopA, int stopB, double start, double end)
        {
            RouteStayCutPlan plan = Plan(Ground("a2", 200.0, 230.0, stopB), Ground("a", 100.0, 160.0, stopA));

            Assert.Equal(new[] { 105.0, start }, plan.Cuts.Select(c => c.StartUT).ToArray());
            Assert.Equal(new[] { 155.0, end }, plan.Cuts.Select(c => c.EndUT).ToArray());
            Assert.Equal(stopA == stopB, plan.PausingAtEveryDock != null);
            if (plan.PausingAtEveryDock != null)
                Assert.Equal(new[] { 105.0, 205.0 }, plan.PausingAtEveryDock.Cuts.Select(c => c.StartUT).ToArray());
        }

        // catches: the rest of a pause lost when the first dock was shorter, spent twice, or a first dock
        // that is played as recorded followed by another whole pause.
        [Theory]
        [InlineData(104.0, 0.0, "203..227 300.25..329.75")]     // 4 s, then the 6 s left
        [InlineData(109.8, 0.0, "200.25..229.75 300.25..329.75")]
        [InlineData(160.0, 30.0, "200.25..229.75 300.25..329.75")]   // drove while docked, kept whole
        [InlineData(160.0, 0.0, "105..155 200.25..229.75 300.25..329.75")]
        public void ThePauseOfAStop_GoesToItsDocksInOrder(double firstUndock, double moved, string cuts)
        {
            RouteDockedStay first = Ground("a", 100.0, firstUndock, 7);
            first.MovedMeters = moved;
            RouteStayCutPlan plan = Plan(first, Ground("b", 200.0, 230.0, 7), Ground("c", 300.0, 330.0, 7),
                Ground("d", 400.0, 400.4, 7));

            Assert.Equal(cuts, string.Join(" ", plan.Cuts.Select(c =>
                c.StartUT.ToString("0.###", CultureInfo.InvariantCulture) + ".."
                + c.EndUT.ToString("0.###", CultureInfo.InvariantCulture))));
            Assert.Equal(RouteStayCuts.KeptShort, plan.Kept.Last().Reason);
        }

        // catches: a route on the shorter run handed the cuts of the longer one, or the reverse.
        [Fact]
        public void PlayedBy_FollowsTheRunLength()
        {
            RouteStayCutPlan plan = Plan(Ground("a", 100.0, 160.0, 7), Ground("b", 200.0, 230.0, 7));
            Assert.Same(plan, RouteStayCuts.PlayedBy(plan, 1000.0, 1000.0 - 79.5));
            Assert.Same(plan.PausingAtEveryDock, RouteStayCuts.PlayedBy(plan, 1000.0, 1000.0 - 70.0));
            Assert.Same(plan, RouteStayCuts.PlayedBy(plan, 1000.0, double.NaN));
            Assert.Null(RouteStayCuts.PlayedBy(null, 1000.0, 930.0));
        }

        // catches: a stay cut that the reader could not tell, or whose row is not the ground one
        // (whole days and whole orbits are later steps): it stays as recorded, with a reason.
        [Fact]
        public void EveryOtherStay_IsKeptWithAReason()
        {
            RouteDockedStay unread = Ground("a", 100.0, 160.0);
            unread.Reason = RouteDockedStays.ReasonPiecesDisagree;
            RouteDockedStay orbit = Ground("b", 200.0, 400.0);
            orbit.Row = RouteDockedStays.RowLandedOrbit;
            RouteDockedStay station = Ground("c", 500.0, 700.0);
            station.Row = RouteDockedStays.RowStation;
            station.Landed = false;

            RouteStayCutPlan plan = Plan(unread, orbit, station);

            Assert.Empty(plan.Cuts);
            Assert.Equal(new[]
            {
                RouteDockedStays.ReasonPiecesDisagree, RouteStayCuts.KeptRowNotCut, RouteStayCuts.KeptRowNotCut
            }, plan.Kept.Select(k => k.Reason).ToArray());
        }

        private static RouteDockedStay FliesOn(string id, double dock, double undock, RouteDockedStayBefore before)
        {
            RouteDockedStay stay = Ground(id, dock, undock);
            stay.Rest = RouteDockedStayRest.MeetsOrbitStop;
            stay.Before = before;
            if (before == RouteDockedStayBefore.Ground)
                stay.Row = RouteDockedStays.RowLandedLead;
            else
                stay.Reason = RouteDockedStays.ReasonStationSearch;
            return stay;
        }

        // catches: the launch moved by a wait that only ends the run sooner, or not by one before the
        // flight; a short or a moved wait before the flight counted with the ones left out.
        [Fact]
        public void WaitsBeforeTheFlight_AreCounted_ApartFromLaterOnes()
        {
            RouteDockedStay moved = FliesOn("c", 200.0, 260.0, RouteDockedStayBefore.Ground);
            moved.MovedMeters = 30.0;
            RouteStayCutPlan plan = Plan(Ground("t", 800.0, 850.0),
                FliesOn("a", 100.0, 160.0, RouteDockedStayBefore.Ground),
                FliesOn("s", 170.0, 178.0, RouteDockedStayBefore.Ground), moved,
                FliesOn("b", 300.0, 330.0, RouteDockedStayBefore.Ground));

            Assert.Equal(new[] { 105.0, 305.0, 805.0 }, plan.Cuts.Select(c => c.StartUT).ToArray());
            Assert.Equal(2, plan.LeadCuts);
            Assert.Equal(50.0 + 20.0, plan.LeadSeconds, 9);
            Assert.Equal(50.0 + 20.0 + 40.0, plan.CutSeconds, 9);
            Assert.Equal(new[] { RouteStayCuts.KeptShort, RouteStayCuts.KeptMoved }, plan.Kept.Select(k => k.Reason).ToArray());
            Assert.Contains(" lead=2 startsLater=70 ", RouteStayCuts.FormatLogLine("r", 0.0, 1000.0, plan));

            RouteStayCutPlan tail = Plan(Ground("t", 800.0, 850.0));
            Assert.Equal(0, tail.LeadCuts);
            Assert.Equal(0.0, tail.LeadSeconds);
            Assert.DoesNotContain("lead=", RouteStayCuts.FormatLogLine("r", 0.0, 1000.0, tail));
        }

        // catches: a stop on the ground between two flights left out: it would move one of them.
        [Theory]
        [InlineData(true, "flight-before-and-after")]
        [InlineData(false, "run-before-unread")]
        public void StopBetweenTwoFlights_IsKept(bool flew, string reason)
        {
            RouteDockedStayBefore before = flew ? RouteDockedStayBefore.Flight : RouteDockedStayBefore.Unknown;
            RouteStayCutPlan plan = Plan(FliesOn("a", 100.0, 160.0, before));
            Assert.Empty(plan.Cuts);
            Assert.Equal(reason, Assert.Single(plan.Kept).Reason);
        }

        // catches: a cut outside the run, two stays that overlap both cut (the clock would
        // count the shared time twice), or a run with an unknown end cut at all.
        [Fact]
        public void CutsStayInsideTheRunAndApart()
        {
            RouteStayCutPlan plan = Plan(Ground("a", 100.0, 200.0), Ground("b", 190.0, 300.0), Ground("c", 900.0, 1100.0));
            Assert.Equal(105.0, Assert.Single(plan.Cuts).StartUT);
            Assert.Equal(new[] { RouteStayCuts.KeptOverlap, RouteStayCuts.KeptOutsideRun },
                plan.Kept.Select(k => k.Reason).ToArray());

            Assert.Empty(RouteStayCuts.Plan(new[] { Ground("a", 100.0, 200.0) }, double.NaN, 1000.0).Cuts);
            Assert.Empty(RouteStayCuts.Plan(new[] { Ground("a", 100.0, 200.0) }, 0.0, double.NaN).Cuts);
            Assert.Empty(RouteStayCuts.Plan(new[] { Ground("a", double.NaN, 200.0) }, 0.0, 1000.0).Cuts);
            Assert.Empty(RouteStayCuts.Plan(null, 0.0, 1000.0).Cuts);
        }

        // catches: a number in the OS culture, or a kept stay without its reason.
        [Fact]
        public void LogLine_NamesCutsAndKeptStays()
        {
            CultureInfo saved = Thread.CurrentThread.CurrentCulture;
            try
            {
                Thread.CurrentThread.CurrentCulture = new CultureInfo("de-DE");
                Assert.Equal(
                    "Docked stay cuts: id=r run=1000 cuts=1 cut=46.72 shortRun=953.28 [105..151.72] " +
                    "kept=1 [window=b short-stay]",
                    RouteStayCuts.FormatLogLine("r", 0.0, 1000.0,
                        Plan(Ground("a", 100.0, 156.72), Ground("b", 200.0, 206.0))));
            }
            finally
            {
                Thread.CurrentThread.CurrentCulture = saved;
            }
        }
    }
}
