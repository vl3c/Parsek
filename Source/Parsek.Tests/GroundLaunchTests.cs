using System;
using System.Collections.Generic;
using System.Linq;
using Parsek.Reaim;
using Parsek.Tests.LoopRules;
using Xunit;

namespace Parsek.Tests
{
    /// <summary>
    /// Looped flights to another planet from the ground of a planet (<see cref="GroundLaunch"/>): the choice of the launch
    /// hour where the day is long, and made-up flights through the real unit builder. What the player sees of it is in the loop rule matrix.
    /// </summary>
    [Collection("Sequential")]
    public class GroundLaunchTests : IDisposable
    {
        private const double Day = 1210000.0, Whole = 5.0e7, Limit = 0.3 * Day;
        private readonly List<string> lines = new List<string>();
        private readonly LoopWorld world = LoopWorld.Stock();

        public GroundLaunchTests()
        {
            Reset();
            ParsekLog.TestSinkForTesting = l => lines.Add(l);
        }

        public void Dispose()
        {
            world.Dispose();
            Reset();
        }

        private static void Reset()
        {
            ParsekLog.ResetTestOverrides();
            RecordingStore.ResetForTesting();
            MissionStore.ResetForTesting();
            ReaimPlaybackResolver.Shared.ResetForTesting();
        }

        private static MoonWindowTurn Settle(double offBest, Func<double, MoonTurnAnswer> at, double day = Day)
            => new GroundLaunch("Moho", day, true).Settle(Whole, offBest, ut => at(ut - Whole));

        // catches: ground that turns backwards taken for ground that turns forwards.
        [Theory]
        [InlineData(Day, 0.25, 90.0)]
        [InlineData(Day, 0.75, -90.0)]
        [InlineData(-Day, 0.25, -90.0)]
        [InlineData(Day, 7.1, 36.0)]
        public void TheGround_TurnsOnceADay(double day, double days, double degrees)
            => Assert.Equal(degrees, new GroundLaunch("Moho", day, true).TurnDegrees(days * Day), 6);

        // catches: the launch that is merely the first to solve, a launch further from its best day than the cadence
        // keeps room for, and a turn that is not the one of the time flown.
        [Theory]
        [InlineData(0.0, 0.1)]
        [InlineData(0.4, -0.22)]
        [InlineData(-0.45, 0.3)]
        [InlineData(0.2, 0.0)]
        public void TheLaunch_IsTheHourThatBendsThePathLeast(double offBestDays, double cheapestDays)
        {
            foreach (double day in new[] { Day, -Day })
            {
                double best = -offBestDays * Day;
                MoonWindowTurn t = Settle(offBestDays * Day,
                    s => new MoonTurnAnswer { BendMetersPerSecond = 500.0 + Math.Abs(s - best - cheapestDays * Day) }, day);
                Assert.Null(t.Decline);
                Assert.Equal(best + cheapestDays * Day, t.ShiftSeconds, 3);
                Assert.Equal(new GroundLaunch("Moho", day, true).TurnDegrees(t.ShiftSeconds), t.TurnDegrees, 9);
                t = Settle(offBestDays * Day, s => new MoonTurnAnswer { BendMetersPerSecond = -s }, day);
                Assert.Equal(best + Limit, t.ShiftSeconds, 3);
                Assert.Equal(2.0 * Limit, new GroundLaunch("Moho", day, true).SpreadSeconds, 3);
            }
        }

        // catches: a cheap path that jumps at the target taken before a dearer one that meets it, and any path at all
        // left for a launch that jumps at both ends.
        [Fact]
        public void APathThatMeetsBothPlanets_ComesFirst()
        {
            MoonTurnAnswer At(double s) => Math.Abs(s) < 0.05 * Day ? new MoonTurnAnswer { Decline = "no" }
                : s < 0.21 * Day ? new MoonTurnAnswer { ArrivalJumps = true, BendMetersPerSecond = 1.0 }
                : new MoonTurnAnswer { BendMetersPerSecond = 900.0 };
            Assert.Equal(0.22 * Day, Settle(0.0, At).ShiftSeconds, 3);
            MoonWindowTurn t = Settle(0.0, s => s < 0.21 * Day ? At(s) : new MoonTurnAnswer { Decline = "no" });
            Assert.Null(t.Decline);
            Assert.InRange(Math.Abs(t.ShiftSeconds), 0.05 * Day, Limit);
        }

        // catches: a window with no path that loses its best day, its reason or the turn its ground has then.
        [Fact]
        public void AWindowWithoutAPath_LeavesOnItsBestDay_AndSaysWhy()
        {
            MoonWindowTurn t = Settle(0.4 * Day, _ => new MoonTurnAnswer { Decline = "not-outbound", Detail = "why" });
            Assert.Equal(("not-outbound", "why"), (t.Decline, t.Detail));
            Assert.Equal(-0.4 * Day, t.ShiftSeconds, 6);
            Assert.Equal(-144.0, t.TurnDegrees, 6);
        }

        // catches: the slow answer asked for at every hour, a launch taken on its quick answer alone, and one hour's slow
        // answer that turns out dearer kept before a cheaper one next to it.
        [Theory]
        [InlineData(false, 0.10, 1)]
        [InlineData(true, 0.06, 5)]
        public void TheSlowAnswer_IsAskedOnlyOfTheBestHours(bool nearestIsDear, double bestDays, int asked)
        {
            double Bend(double s) => 500.0 + Math.Abs(s - 0.1 * Day) / Day * 1000.0;
            var slow = new List<double>();
            MoonWindowTurn t = new GroundLaunch("Moho", Day, true).Settle(Whole, 0.0,
                ut =>
                {
                    slow.Add(ut - Whole);
                    return new MoonTurnAnswer
                    {
                        BendMetersPerSecond = Bend(ut - Whole) + (nearestIsDear && Math.Abs(ut - Whole - 0.1 * Day) < 0.03 * Day ? 400.0 : 1.0),
                    };
                },
                ut => new MoonTurnAnswer { MoonWayLeftOut = true, BendMetersPerSecond = Bend(ut - Whole) });
            Assert.Null(t.Decline);
            Assert.Equal(bestDays * Day, t.ShiftSeconds, 3);
            Assert.InRange(slow.Count, 1, asked);
            Assert.Contains(slow, s => Math.Abs(s - t.ShiftSeconds) < 1.0);
            slow.Clear();
            new GroundLaunch("Moho", Day, true).Settle(Whole, 0.0, ut => { slow.Add(ut); return default(MoonTurnAnswer); },
                ut => new MoonTurnAnswer { BendMetersPerSecond = Bend(ut - Whole) });
            Assert.Empty(slow);
        }

        // Before the quick answers a build of this flight took 11 s a launch, for its 31 hours were each searched for the
        // way in to Minmus.
        // catches: the builder that does not hand the quick answers on.
        [Fact]
        public void ALaunchFromMohoToAMoon_SearchesItsWayInFromAFewHoursOnly()
        {
            LoopFlight f = ForgedFlights.Play(world, FlightForge.Forge(world, ForgedFlights.FromUT,
                Stop.Ground("Moho"), Stop.Station("There", "Minmus", 20e3)), false);
            Assert.True(f.Refusal == null, f.Refusal);
            ReaimPlaybackResolver r = ReaimPlaybackResolver.Shared;
            (int all, int quick) = (r.MoonTurnSolves, r.QuickMoonTurnSolves);
            for (long k = 20; k < 24; k++)
                Assert.Null(f.Unit.ReaimSchedule.Value.MoonLaunch.Turns.For(k).Decline);
            quick = r.QuickMoonTurnSolves - quick;
            Assert.Equal(4 * 31, quick);
            Assert.InRange(r.MoonTurnSolves - all - quick, 4, 4 * 6);
        }

        // catches: a climb drawn beside its ground (the launch offset and the turn of a window are one decision), copies
        // that overlap, a corner over the owner's 90 degrees, and a wait at the planet's edge.
        [Fact]
        public void EveryLaunchFromMoho_StandsOnItsGround_AndLeavesWithinTheCorner()
        {
            LoopFlight f = ForgedFlights.Play(world, "moho-ground-kerbin-orbit", false);
            ReaimWindowPlanner.ReaimWindowSchedule s = f.Unit.ReaimSchedule.Value;
            MoonLaunchTiming timing = s.MoonLaunch;
            Assert.True(f.Unit.ReaimPlan.Value.MoonTurnEligible);
            Assert.Null(timing.LaunchMoon);
            double recorded = f.Unit.ReaimPlan.Value.RecordedDepartureUT, last = double.NegativeInfinity;
            for (long k = 0; k < 12; k++)
            {
                MoonWindowTurn t = timing.Turns.For(k);
                double departs = s.DepartureUTForWindow(k), span = f.Unit.SpanEndUT - f.Unit.SpanStartUT;
                Assert.True(t.Decline == null, "launch " + k + ": " + t.Decline + " " + t.Detail);
                Assert.InRange(Math.Abs(OrbitArrivalTurn.Wrap180(
                    timing.Ground.TurnDegrees(departs - recorded) - t.TurnDegrees)), 0.0, 1e-3);
                Assert.InRange(Math.Abs(timing.OffBestSeconds(k)), 0.0, 0.3 * timing.MoonPeriodSeconds + 1.0);
                Assert.True(departs - last > span, "launch " + k + " overlaps the one before");
                last = departs;
            }
            Assert.Contains(lines, l => l.Contains("[Reaim]") && l.Contains("ground launch Moho->Kerbin TIMED to its ground"));
            Assert.Contains(lines, l => l.Contains("[Reaim]") && l.Contains("ground launch turn ELIGIBLE (Moho)"));
        }

        // catches: a planet that turns backwards, whose climb kept its recorded orbits while the ship's path turned.
        [Theory]
        [InlineData(1.0)]
        [InlineData(-1.0)]
        public void TheClimbsOwnRecording_TurnsWithTheShip(double way)
        {
            LoopWorldBody[] table = LoopWorld.StockTable();
            table.Single(b => b.Name == "Moho").RotationPeriod *= way;
            using (LoopWorld turned = LoopWorld.From(table))
            {
                LoopFlight f = ForgedFlights.Play(turned, "moho-ground-kerbin-orbit", false);
                GhostPlaybackLogic.LoopUnit u = f.Unit;
                Assert.Equal(way * Day, u.MoonLaunch.Ground.DaySeconds, 3);
                List<Recording> climbs = f.Committed.Where(r => u.ReaimPlan.Value.LaunchPieces.TurnedIds.Contains(r.RecordingId)
                    && r.OrbitSegments.Any(o => o.bodyName == "Moho")).ToList();
                Assert.NotEmpty(climbs);
                ReaimMemberKey ship = u.ResolveReaimMemberKey(u.LaterPieceTransferRecordingId, u.LaterPieceTransferSegments);
                foreach (Recording climb in climbs)
                for (long k = 0; k < 3; k++)
                {
                    Assert.True(ReaimPlaybackResolver.Shared.TryResolvePieceWindowSegments(ship, u.LaterPieceTransferSegments,
                        climb.RecordingId, u.ReaimPlan.Value, u.ReaimSchedule.Value, k, out List<OrbitSegment> drawn, out _),
                        "launch " + k + ": the climb is drawn as recorded");
                    OrbitSegment was = climb.OrbitSegments.Last(o => o.bodyName == "Moho"), now = drawn.Last(o => o.bodyName == "Moho");
                    double turn = OrbitArrivalTurn.Wrap180(now.longitudeOfAscendingNode - was.longitudeOfAscendingNode);
                    Assert.InRange(Math.Abs(OrbitArrivalTurn.Wrap180(turn - u.MoonLaunch.Turns.For(k).TurnDegrees)), 0.0, 1e-3);
                }
            }
        }

        // catches: a start from the ground left on whole days with its wait at the edge, a launch hour that is not the one
        // its ground points the climb right at, one more than half a day from the best, and a corner at the edge taken for
        // unavoidable where the day is short.
        [Theory]
        [InlineData("kerbin-duna-orbit", 1.0)]
        [InlineData("eeloo-ground-kerbin-orbit", 1.0)]
        [InlineData("eeloo-ground-kerbin-orbit", -1.0)]
        [InlineData("duna-ground-kerbin-landing", 1.0)]
        [InlineData("kerbin-duna-burn-round-the-sun", 1.0)] // aimed from its burn round the Sun
        public void AShortDay_GivesTheHourThatPointsTheClimbRight(string name, double way)
        {
            LoopWorldBody[] table = LoopWorld.StockTable();
            string from = name.StartsWith("kerbin") ? "Kerbin" : name.StartsWith("eeloo") ? "Eeloo" : "Duna";
            table.Single(b => b.Name == from).RotationPeriod *= way;
            using (LoopWorld turned = LoopWorld.From(table))
            {
                LoopFlight f = ForgedFlights.Play(turned, name, false);
                GhostPlaybackLogic.LoopUnit u = f.Unit;
                ReaimMissionPlan plan = u.ReaimPlan.Value;
                MoonLaunchTiming timing = u.MoonLaunch;
                Assert.False(timing.Ground.LongDay);
                Assert.False(timing.ExitIsFixed(default(MoonWindowTurn)));
                Assert.True(plan.MoonTurnEligible);
                Assert.Equal((false, OrbitDepartureTurn.ReasonLaunchTimeTurns), (plan.DepartureTurnEligible, plan.DepartureTurnDecline));
                double day = Math.Abs(timing.Ground.DaySeconds);
                // Laps left out on the way move the departure against the launch, which stands on the ground.
                double leaves = GhostPlaybackLogic.CompressSpanUT(plan.RecordedDepartureUT, LaunchTable.Cuts(u, 0).ToList());
                for (long k = 0; k < 6; k++)
                {
                    MoonWindowTurn t = timing.Turns.For(k);
                    double departs = u.ReaimSchedule.Value.DepartureUTForWindow(k);
                    Assert.True(t.Decline == null, "launch " + k + ": " + t.Decline + " " + t.Detail);
                    Assert.InRange(Math.Abs(OrbitArrivalTurn.Wrap180(
                        timing.Ground.TurnDegrees(departs - leaves) - t.TurnDegrees)), 0.0, 1e-3);
                    Assert.InRange(Math.Abs(timing.OffBestSeconds(k)), 0.0, 0.5 * day + 0.02 * day);
                }
            }
        }

        // catches: a launch hour looked for round the even step in place of the day of its window's own path, a path flown in
        // the recorded time all the same, and a launch that waits at the edge for the hour it already left at.
        [Theory]
        [InlineData("kerbin-duna-orbit")]
        [InlineData("eeloo-ground-kerbin-orbit")]
        [InlineData("moho-ground-kerbin-orbit")]
        public void AWindowsOwnPath_IsFlownFromTheHourNearestItsDay(string name)
        {
            GhostPlaybackLogic.LoopUnit u = ForgedFlights.Play(world, name, false).Unit;
            ReaimWindowPlanner.ReaimWindowSchedule s = u.ReaimSchedule.Value;
            MoonLaunchTiming timing = u.MoonLaunch;
            Assert.NotNull(s.Paths);
            Assert.NotNull(u.PathClock);
            Assert.False(u.LaunchHoldEngaged);
            double day = Math.Abs(timing.Ground.DaySeconds), step = s.CadenceSeconds, most = 0.0, longest = 0.0;
            double BestUT(long k) => s.DepartureUTForWindow(k) - timing.OffBestSeconds(k);
            for (long k = 0; k < 8; k++)
            {
                WindowPath path = s.Paths.At(k);
                Assert.Null(timing.Turns.For(k).Decline);
                Assert.InRange(Math.Abs(timing.OffBestSeconds(k)), 0.0, 0.52 * day);
                Assert.Equal(path.DepartureOffsetSeconds - s.Paths.At(0).DepartureOffsetSeconds, BestUT(k) - BestUT(0) - k * step, 1);
                Assert.Equal(s.TofForWindow(k), u.ReaimPlan.Value.RecordedTransferTofSeconds + path.FlightTimeChangeSeconds, 1);
                Assert.Equal(s.DepartureUTForWindow(k) - s.DepartureUTForWindow(0), u.Launches.LaunchUT(k) - u.Launches.LaunchUT(0), 1);
                Assert.Equal(u.SpanStartUT + 0.01, Head(u, u.Launches.LaunchUT(k) + 0.01), 3);
                most = Math.Max(most, Math.Abs(path.DepartureOffsetSeconds));
                longest = Math.Max(longest, Math.Abs(path.FlightTimeChangeSeconds));
            }
            Assert.True(most > 21600.0 && longest > 1.0, "no window flies a path of its own: nothing was tested");
        }

        private static double Head(GhostPlaybackLogic.LoopUnit u, double ut)
        {
            Assert.True(GhostPlaybackLogic.TryComputeUnitLoopUT(u, ut, out double head, out _));
            return head;
        }

        // catches: a launch timed twice, by its hour and by a wait before the edge. On the launch times of 1.0.6: today's launches
        // of this flight meet the Mun and Gilly (PastAHomeMoonTests).
        [Fact]
        public void AStartThatCannotTurnWithItsHour_KeepsWholeDays()
        {
            LoopFlight now = LoopFlight.Fixture(world, "eve-gilly-recorded").Loop();
            now.Mission.LoopRules107FromUT = now.Mission.LoopAnchorUT + 1000.0 * (now.Unit.SpanEndUT - now.Unit.SpanStartUT);
            GhostPlaybackLogic.LoopUnit unit = now.Reload(now.Mission.LoopAnchorUT, savedByThisBuild: false).Unit.EarlierRun.Unit;
            Assert.Null(unit.MoonLaunch);
            Assert.False(unit.ReaimPlan.Value.MoonTurnEligible);
        }

        // catches: the recorded flight to Moho held at Kerbin's edge (5 hours on its first launches) for a stage that falls
        // on for 42 minutes after its landing.
        [Fact]
        public void AStageStillFallingAtTheEnd_LeavesTheLaunchItsHour()
        {
            LoopFlight f = LoopFlight.Fixture(world, "moho2-landing-stock").Loop();
            Assert.NotNull(f.Unit.MoonLaunch?.Ground);
            Assert.True(f.Unit.ReaimPlan.Value.MoonTurnEligible);
            Assert.False(f.Unit.LaunchHoldEngaged);
            AuditResult r = RuleAudit.Run(f, 4);
            Assert.Equal(0.0, r.LongestWait(WaitWhere.Edge), 1);
            Assert.InRange(r.Worst(LoopEventKind.Landing), 0.0, 1.0);
        }

        // catches: a climb from slow ground turned by the hour while its path round the Sun turns with the planet, which
        // stood 8 to 168 degrees apart at Moho. The short day keeps its hour, and there the two agree.
        [Theory]
        [InlineData("Moho", 9e9, "Kerbin", false)]
        [InlineData("Moho", 7e9, "Eve", false)]
        [InlineData("Kerbin", 17e9, "Duna", true)]
        public void ABurnRoundTheSun_IsTimedToTheGround_OnlyWhereTheDayIsShort(string from, double sunOrbit, string to, bool timed)
        {
            LoopFlight f = ForgedFlights.Play(world, FlightForge.Forge(world, 1.0e6,
                Stop.Ground(from), Stop.Orbit("Sun", sunOrbit, 0.1), Stop.Orbit(to, 200e3, 2)), false);
            if (!timed)
            {
                Assert.False(f.Unit.ReaimPlan.HasValue && f.Unit.ReaimPlan.Value.MoonTurnEligible);
                Assert.Contains(lines, l => l.Contains("loop=refused reason=launch-" + OrbitDepartureTurn.ReasonLaunchDay));
                return;
            }
            ReaimMissionPlan plan = f.Unit.ReaimPlan.Value;
            Assert.NotNull(plan.KeptLeg);
            Assert.Contains(lines, l => l.Contains("ground launch " + from + "->" + to + " TIMED to its ground"));
            Recording flown = f.Committed.First(r => r.OrbitSegments.Any(o => o.bodyName == "Sun"));
            for (long k = 0; k < 4; k++)
            {
                MoonWindowTurn t = f.Unit.ReaimSchedule.Value.MoonLaunch.Turns.For(k);
                Assert.Null(t.Decline);
                Assert.True(ReaimPlaybackResolver.Shared.TryResolveWindowSegments(
                    flown.RecordingId, flown.OrbitSegments, plan, f.Unit.ReaimSchedule.Value, k, out List<OrbitSegment> path, out _));
                OrbitSegment was = flown.OrbitSegments.First(o => o.bodyName == from), now = path.First(o => o.bodyName == from);
                Assert.InRange(Math.Abs(OrbitArrivalTurn.Wrap180(
                    now.longitudeOfAscendingNode - was.longitudeOfAscendingNode - t.TurnDegrees)), 0.0, 0.05);
            }
        }

        // catches: a cached window that outlives a change of the planet's day.
        [Fact]
        public void TheWindowDigest_ReadsTheGround()
        {
            LoopFlight f = ForgedFlights.Play(world, "moho-ground-kerbin-orbit", false);
            ReaimWindowPlanner.ReaimWindowSchedule s = f.Unit.ReaimSchedule.Value;
            ulong Digest(string planet, double day, bool longDay = true)
            {
                MoonLaunchTiming t = f.Unit.ReaimSchedule.Value.MoonLaunch;
                s.MoonLaunch = new MoonLaunchTiming(null, t.Orbits, t.CadenceSeconds, t.FirstWindowBestMinusFlownSeconds,
                    ground: new GroundLaunch(planet, day, longDay));
                return f.Committed.Select(r => ReaimMemberKey.Compute("m", r.OrbitSegments, f.Unit.ReaimPlan.Value, s))
                    .First(key => key.Eligible).Digest;
            }
            Assert.Equal(Digest("Moho", Day), Digest("Moho", Day));
            Assert.NotEqual(Digest("Moho", Day), Digest("Moho", -Day));
            Assert.NotEqual(Digest("Moho", Day), Digest("Eve", Day));
            Assert.NotEqual(Digest("Moho", Day), Digest("Moho", Day, false));
        }
    }
}
