using System;
using System.Collections.Generic;
using System.Globalization;
using System.Text;
using Parsek.Reaim;
using Xunit;
using Xunit.Abstractions;
using Planet = Parsek.Tests.OrbitArrivalTurnFixtureTests.Planet;

namespace Parsek.Tests
{
    /// <summary>
    /// The departure turn's measurement and pins over the committed interplanetary fixtures (plan
    /// docs/dev/plans/plan-reaim-departure-restitch.md section 2): windows 0 to 20 of each real loop
    /// unit, headless stock planets, the product's Lambert solver. The table goes to the test
    /// output. <see cref="DepartureTurnResolverTests"/> holds the resolver to the same table.
    /// </summary>
    [Collection("Sequential")]
    public class OrbitDepartureTurnFixtureTests : IDisposable
    {
        private const int Windows = 20;
        private static readonly CultureInfo IC = CultureInfo.InvariantCulture;
        private readonly ITestOutputHelper output;

        public OrbitDepartureTurnFixtureTests(ITestOutputHelper output)
        {
            this.output = output;
            ParsekLog.ResetTestOverrides();
            ParsekLog.SuppressLogging = true;
            RecordingStore.SuppressLogging = true;
            MissionLoopUnitBuilder.SuppressLogging = true;
            OptimizerRepeatPassSweepTests.Reset();
        }

        public void Dispose()
        {
            OptimizerRepeatPassSweepTests.Reset();
            MissionLoopUnitBuilder.SuppressLogging = false;
            RecordingStore.SuppressLogging = false;
            ParsekLog.ResetTestOverrides();
        }

        private struct Window
        {
            internal OrbitDepartureTurn.Inputs In;
            internal OrbitDepartureTurn.Result Out;
            internal OrbitArrivalTurnFixtureTests.WindowOutcome Arrival;
            internal double RawAdvance;
        }

        private static Window Solve(in OrbitArrivalTurnFixtureTests.LoadedUnit u, Planet k, Planet t, long w, double day)
        {
            ReaimMissionPlan plan = u.Plan;
            Assert.True(BallisticExtrapolator.TwoBodyOrbit.TryCreateFromSegmentStoredFrame(plan.ParkingOrbit, k.Mu, out var escape));
            escape.GetStateAtUT(plan.RecordedSoiExitUT, out Vector3d xp, out Vector3d xv);
            Assert.True(BallisticExtrapolator.TwoBodyOrbit.TryCreateFromSegmentStoredFrame(plan.ArrivalLeg, t.Mu, out var entry));
            entry.GetStateAtUT(plan.RecordedArrivalUT, out Vector3d ep, out Vector3d ev);
            double dep = u.Schedule.DepartureUTForWindow(w), tof = u.Schedule.TofSeconds;
            var r = new Window { Arrival = OrbitArrivalTurnFixtureTests.SolveWindow(plan, k, t, w, dep, tof) };
            k.State(dep, out Vector3d rK, out Vector3d vK);
            t.State(dep + tof, out Vector3d rT, out Vector3d vT);
            r.In = new OrbitDepartureTurn.Inputs
            {
                Mu = OrbitArrivalTurnFixtureTests.SunMu, LaunchPos = rK, LaunchVel = vK,
                DepartureUT = dep, TofSeconds = tof, Prograde = !(plan.HeliocentricLeg.inclination > 90.0),
                TargetPos = rT, TargetVel = vT, TargetSoi = t.Soi, ExitPos = xp.xzy, ExitVel = xv.xzy,
                TurnArrival = r.Arrival.Reason == null, EntryPos = ep.xzy, EntryVel = ev.xzy,
                CentreTiltRepinned = r.Arrival.CentreTilt == "Fire",
                LaunchPositionAtUT = k.Pos, Solver = UvLambertTransferSolver.Default,
            };
            r.Out = OrbitDepartureTurn.Solve(r.In);
            r.RawAdvance = u.Unit.LaunchHoldEngaged
                ? GhostPlaybackLogic.ComputePerLoopLaunchAdvanceSeconds(
                    u.Unit.PhaseAnchorUT, u.Unit.SpanStartUT, w, u.Unit.CadenceSeconds, day)
                : 0.0;
            return r;
        }

        // within30: windows whose leftover bend is at most 30 degrees, the count a cut at that
        // angle would keep (plan section 5, the owner's question).
        [Theory]
        [InlineData("duna-direct-recorded", 0, 21)]
        [InlineData("duna-direct-landing-recorded", 0, 21)]
        [InlineData("duna-one-recorded", 0, 21)]
        [InlineData("eve-orbit-recorded", 0, 3)]
        [InlineData("eve3-landing-stock", 0, 19)]
        [InlineData("moho-orbit-recorded", 0, 10)]
        [InlineData("eeloo-orbit-recorded", 0, 14)]
        [InlineData("jool-orbit-recorded", 0, 16)]
        [InlineData("dres-orbit-recorded", 1, 6)]
        public void Windows_CloseTheLaunchSideGapOrNameTheirReason(string fixture, int declined, int within30)
        {
            OrbitArrivalTurnFixtureTests.LoadedUnit u = OrbitArrivalTurnFixtureTests.BuildUnit(fixture);
            Planet k = OrbitArrivalTurnFixtureTests.Body(u.Plan.LaunchBody);
            Planet t = OrbitArrivalTurnFixtureTests.Body(u.Plan.TargetBody);
            double day = new OrbitArrivalTurnFixtureTests.RotatingStockBodies().RotationPeriod(u.Plan.LaunchBody);
            var problems = new List<string>();
            var sb = new StringBuilder();
            int declines = 0, small = 0;
            for (long w = 0; w <= Windows; w++)
            {
                Window x = Solve(u, k, t, w, day);
                OrbitDepartureTurn.Result r = x.Out;
                string tag = fixture + " w" + w.ToString("D2", IC);
                double advance = OrbitDepartureTurn.TurnedLaunchAdvanceSeconds(x.RawAdvance, r.DepartPsiDeg, day);
                sb.AppendLine(string.Format(IC,
                    "{0} {1} gapTodaySoi={2:F4} today={3:F1} left={4:F2} psiD={5:F2} step={6:G2} psiA={7:F2} psiAToday={8:F2} lat={9:F1} minR={10:F4} endSoi={11:F3} advance={12:F0} {13}",
                    tag, r.Turned ? "turned" : r.Reason, x.In.ExitPos.magnitude / k.Soi, r.TodayMismatchDeg, r.ResidualDeg,
                    r.DepartPsiDeg, r.DepartStepDeg, r.ArrivePsiDeg, x.Arrival.Shell.PsiDeg, r.CentreVinfLatitudeDeg,
                    r.MinExitRadiusRatio, r.EndMissSoi, advance, r.Detail));
                if (!r.Turned)
                {
                    declines++;
                    Assert.False(string.IsNullOrEmpty(r.Reason), tag);
                    continue;
                }
                if (r.ResidualDeg <= 30.0)
                    small++;

                // Both ends through the recorded conics turned the way the assembler turns them.
                Assert.True(BallisticExtrapolator.TwoBodyOrbit.TryCreate(
                    r.R1.xzy, r.V1.xzy, x.In.Mu, x.In.DepartureUT, out var leg));
                double departGap = (leg.GetPositionAtUT(x.In.DepartureUT).xzy
                    - (x.In.LaunchPos + TurnedEnd(u.Plan.ParkingOrbit, r.DepartPsiDeg, k.Mu, u.Plan.RecordedSoiExitUT))).magnitude;
                if (!(departGap < 1.0))
                    problems.Add(tag + " departure gap " + departGap.ToString("F3", IC));
                if (x.In.TurnArrival && !x.In.CentreTiltRepinned)
                {
                    double arriveGap = (leg.GetPositionAtUT(x.In.DepartureUT + x.In.TofSeconds).xzy
                        - (x.In.TargetPos + TurnedEnd(u.Plan.ArrivalLeg, r.ArrivePsiDeg, t.Mu, u.Plan.RecordedArrivalUT))).magnitude;
                    if (!(arriveGap < 1.0))
                        problems.Add(tag + " arrival gap " + arriveGap.ToString("F3", IC));
                }
                // The turn never makes the bend much worse than today's, and settles in its passes.
                if (!(r.ResidualDeg <= r.TodayMismatchDeg + 5.0))
                    problems.Add(tag + " left " + r.ResidualDeg.ToString("F1", IC) + " today " + r.TodayMismatchDeg.ToString("F1", IC));
                if (!(r.DepartStepDeg < 0.1) || !(r.ArriveStepDeg < 0.1))
                    problems.Add(tag + " step " + r.DepartStepDeg.ToString("G3", IC) + "/" + r.ArriveStepDeg.ToString("G3", IC));

                // The clock: at the moved launch the launch body stands psiD further round than at a
                // launch on today's advance, so the body-fixed ascent meets the turned orbit.
                double angle = OrbitArrivalTurn.Wrap180((x.RawAdvance - advance) / day * 360.0 - r.DepartPsiDeg);
                if (!(advance >= 0.0 && advance < Math.Abs(day)) || Math.Abs(angle) > 1e-6)
                    problems.Add(tag + " advance " + advance.ToString("R", IC) + " angle " + angle.ToString("R", IC));
            }
            output.WriteLine(sb.ToString());
            Assert.True(problems.Count == 0, string.Join("\n", problems));
            Assert.Equal(declined, declines);
            Assert.Equal(within30, small);
        }

        private static Vector3d TurnedEnd(OrbitSegment recorded, double psiDeg, double mu, double ut)
        {
            OrbitSegment turned = ReaimSegmentAssembler.RotateLanForParkRephase(recorded, psiDeg);
            Assert.True(BallisticExtrapolator.TwoBodyOrbit.TryCreateFromSegmentStoredFrame(turned, mu, out var orbit));
            return orbit.GetPositionAtUT(ut).xzy;
        }

        private static OrbitDepartureTurn.Inputs DunaWindow0()
        {
            OrbitArrivalTurnFixtureTests.LoadedUnit u = OrbitArrivalTurnFixtureTests.BuildUnit("duna-direct-recorded");
            return Solve(u, OrbitArrivalTurnFixtureTests.Body("Kerbin"), OrbitArrivalTurnFixtureTests.Body("Duna"), 0, 21549.425).In;
        }

        [Fact]
        public void EachGate_NamesItsReason()
        {
            OrbitDepartureTurn.Inputs good = DunaWindow0();
            Assert.True(OrbitDepartureTurn.Solve(good).Turned);

            OrbitDepartureTurn.Inputs i = good;
            i.ExitVel = -good.ExitVel;
            Assert.Equal(OrbitDepartureTurn.ReasonExitState, OrbitDepartureTurn.Solve(i).Reason);

            i = good;
            i.Solver = null;
            Assert.Equal(OrbitDepartureTurn.ReasonSolver, OrbitDepartureTurn.Solve(i).Reason);

            // A launch body moving straight under the leg leaves a polar v-infinity.
            i = good;
            Vector3d v1 = OrbitDepartureTurn.Solve(good).V1;
            i.LaunchVel = v1 + new Vector3d(0, 3000, 0);
            Assert.Equal(OrbitDepartureTurn.ReasonVinfLatitude, OrbitDepartureTurn.Solve(i).Reason);

            // A launch body that keeps pace with the ship never lets it out of the exit radius.
            i = good;
            Vector3d r1 = OrbitDepartureTurn.Solve(good).R1;
            Assert.True(BallisticExtrapolator.TwoBodyOrbit.TryCreate(r1.xzy, v1.xzy, good.Mu, good.DepartureUT, out var leg));
            i.LaunchPositionAtUT = ut => leg.GetPositionAtUT(ut).xzy;
            Assert.Equal(OrbitDepartureTurn.ReasonInsideExitRadius, OrbitDepartureTurn.Solve(i).Reason);

            // A steep recorded escape whose level part points back over the planet: the turn lines up
            // the bearing, and the window's level v-infinity would then cross the SOI inward.
            i = good;
            Vector3d level = new Vector3d(good.ExitVel.x, 0, good.ExitVel.z).normalized, up = new Vector3d(0, 1, 0);
            i.ExitVel = (level + 2.0 * up) * 400.0;
            i.ExitPos = (0.8 * up - 0.5 * level).normalized * good.ExitPos.magnitude;
            Assert.Equal(OrbitDepartureTurn.ReasonNotOutbound, OrbitDepartureTurn.Solve(i).Reason);

            // A re-pinned leg that ends outside the target's (here shrunken) SOI.
            i = good;
            i.CentreTiltRepinned = true;
            i.TargetSoi = good.TargetSoi * 1e-3;
            Assert.Equal(OrbitDepartureTurn.ReasonEndpoint, OrbitDepartureTurn.Solve(i).Reason);
        }

        // catches: a steep way in turned without the gates of a turned way in, which the refusal for its steepness came
        // before; and those gates asked of the arrivals that passed them already.
        [Fact]
        public void ASteepArrival_PassesTheGatesOfATurnedWayIn()
        {
            OrbitDepartureTurn.Inputs good = DunaWindow0();
            good.TurnArrival = true;
            OrbitDepartureTurn.Result r = OrbitDepartureTurn.Solve(good);
            Assert.True(r.Turned && r.ArrivalTurned, r.Reason);
            good.SteepArrival = true;
            Assert.True(OrbitDepartureTurn.Solve(good).Turned);

            // Straight down on the pole: no bearing is left to turn to.
            OrbitDepartureTurn.Inputs i = good;
            i.TargetVel = r.V2 + new Vector3d(0, 3000, 0);
            Assert.Equal(OrbitArrivalTurn.ReasonVinfLatitude, OrbitDepartureTurn.Solve(i).Reason);
            i.SteepArrival = false;
            Assert.NotEqual(OrbitArrivalTurn.ReasonVinfLatitude, OrbitDepartureTurn.Solve(i).Reason);

            // A target that keeps pace with the ship has it inside the entry radius before it comes in.
            i = good;
            Assert.True(BallisticExtrapolator.TwoBodyOrbit.TryCreate(r.R1.xzy, r.V1.xzy, good.Mu, good.DepartureUT, out var leg));
            i.TargetPositionAtUT = ut => leg.GetPositionAtUT(ut).xzy;
            Assert.Equal(OrbitArrivalTurn.ReasonInsideEntryRadius, OrbitDepartureTurn.Solve(i).Reason);
            i.SteepArrival = false;
            Assert.True(OrbitDepartureTurn.Solve(i).Turned);
        }

        [Theory]
        [InlineData(OrbitArrivalTurn.ReasonVinfLatitude, ReaimSegmentAssembler.FoldTooSmall, true)]
        [InlineData(OrbitArrivalTurn.ReasonTiltRepin, ReaimSegmentAssembler.FoldTooSmall, false)]
        [InlineData(OrbitArrivalTurn.ReasonNotInbound, ReaimSegmentAssembler.FoldTooSmall, false)]
        [InlineData(OrbitArrivalTurn.ReasonVinfLatitude, OrbitArrivalTurn.PlaneSolver, false)]
        [InlineData(OrbitArrivalTurn.ReasonVinfLatitude, null, false)]
        public void OnlyAnArcRefusedForItsSteepness_IsSolvedAfterAll(string oneArc, string fold, bool solved)
            => Assert.Equal(solved, OrbitArrivalTurn.IsTheLeastSteepUnsolved(oneArc, fold));

        [Fact]
        public void Solve_IsDeterministic_BitForBit()
        {
            OrbitDepartureTurn.Inputs i = DunaWindow0();
            OrbitDepartureTurn.Result a = OrbitDepartureTurn.Solve(i), b = OrbitDepartureTurn.Solve(i);
            Assert.Equal(BitConverter.DoubleToInt64Bits(a.DepartPsiDeg), BitConverter.DoubleToInt64Bits(b.DepartPsiDeg));
            Assert.Equal(BitConverter.DoubleToInt64Bits(a.V1.x), BitConverter.DoubleToInt64Bits(b.V1.x));
        }

        // A launch on today's advance has the body at the recorded phase; moving it later by
        // psi / 360 of a day carries the body psi further round, whichever way it spins.
        [Theory]
        [InlineData(0.0, 81.0, 21549.425)]
        [InlineData(0.0, -160.0, 21549.425)]
        [InlineData(20000.0, 170.0, 21549.425)]
        [InlineData(100.0, -10.0, -80500.0)]
        public void TurnedLaunchAdvance_PutsTheBodyThePsiFurtherRound(double raw, double psi, double period)
        {
            double advance = OrbitDepartureTurn.TurnedLaunchAdvanceSeconds(raw, psi, period);
            Assert.InRange(advance, 0.0, Math.Abs(period));
            Assert.Equal(0.0, OrbitArrivalTurn.Wrap180((raw - advance) / period * 360.0 - psi), 6);
        }

        [Theory]
        [InlineData(1234.5678, 0.0, 21549.425)]
        [InlineData(1234.5678, double.NaN, 21549.425)]
        [InlineData(1234.5678, 40.0, 0.0)]
        [InlineData(1234.5678, 40.0, double.NaN)]
        public void TurnedLaunchAdvance_NoTurnKeepsTheClockBitEqual(double raw, double psi, double period)
        {
            Assert.Equal(BitConverter.DoubleToInt64Bits(raw),
                BitConverter.DoubleToInt64Bits(OrbitDepartureTurn.TurnedLaunchAdvanceSeconds(raw, psi, period)));
        }
    }
}
