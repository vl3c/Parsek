using System;
using System.Collections.Generic;
using System.Linq;
using Parsek.Reaim;
using Parsek.Tests.LoopRules;
using Xunit;

namespace Parsek.Tests
{
    /// <summary>
    /// Looped flights to another planet from the ground of a planet with a long day (<see cref="GroundLaunch"/>, todo
    /// LOOP-LAUNCH-FROM-A-SLOW-PLANET): the choice of the launch hour, and the made-up flight from Moho through the real
    /// unit builder. What the player sees of it is in the loop rule matrix.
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
            => new GroundLaunch("Moho", day).Settle(Whole, offBest, ut => at(ut - Whole));

        // catches: ground that turns backwards taken for ground that turns forwards.
        [Theory]
        [InlineData(Day, 0.25, 90.0)]
        [InlineData(Day, 0.75, -90.0)]
        [InlineData(-Day, 0.25, -90.0)]
        [InlineData(Day, 7.1, 36.0)]
        public void TheGround_TurnsOnceADay(double day, double days, double degrees)
            => Assert.Equal(degrees, new GroundLaunch("Moho", day).TurnDegrees(days * Day), 6);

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
                Assert.Equal(new GroundLaunch("Moho", day).TurnDegrees(t.ShiftSeconds), t.TurnDegrees, 9);
                t = Settle(offBestDays * Day, s => new MoonTurnAnswer { BendMetersPerSecond = -s }, day);
                Assert.Equal(best + Limit, t.ShiftSeconds, 3);
                Assert.Equal(2.0 * Limit, new GroundLaunch("Moho", day).SpreadSeconds, 3);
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

        // catches: a flight from a planet whose day is short enough taken off its wait.
        [Theory]
        [InlineData("eeloo-ground-kerbin-orbit")]
        [InlineData("duna-ground-kerbin-landing")]
        public void AShortDay_IsStillWaitedFor(string name)
        {
            LoopFlight f = ForgedFlights.Play(world, name, false);
            Assert.Null(f.Unit.ReaimSchedule.Value.MoonLaunch);
            Assert.DoesNotContain(lines, l => l.Contains("ground launch"));
        }

        // catches: a cached window that outlives a change of the planet's day.
        [Fact]
        public void TheWindowDigest_ReadsTheGround()
        {
            LoopFlight f = ForgedFlights.Play(world, "moho-ground-kerbin-orbit", false);
            ReaimWindowPlanner.ReaimWindowSchedule s = f.Unit.ReaimSchedule.Value;
            ulong Digest(string planet, double day)
            {
                MoonLaunchTiming t = f.Unit.ReaimSchedule.Value.MoonLaunch;
                s.MoonLaunch = new MoonLaunchTiming(null, t.Orbits, t.CadenceSeconds, t.FirstWindowBestMinusFlownSeconds,
                    ground: new GroundLaunch(planet, day));
                return f.Committed.Select(r => ReaimMemberKey.Compute("m", r.OrbitSegments, f.Unit.ReaimPlan.Value, s))
                    .First(key => key.Eligible).Digest;
            }
            Assert.Equal(Digest("Moho", Day), Digest("Moho", Day));
            Assert.NotEqual(Digest("Moho", Day), Digest("Moho", -Day));
            Assert.NotEqual(Digest("Moho", Day), Digest("Eve", Day));
        }
    }
}
