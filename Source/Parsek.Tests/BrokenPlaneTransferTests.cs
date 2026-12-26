using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text;
using Parsek.Reaim;
using Xunit;
using Xunit.Abstractions;

namespace Parsek.Tests
{
    /// <summary>
    /// The broken-plane transfer (<see cref="BrokenPlaneTransfer"/>, plan
    /// docs/dev/plans/plan-reaim-transfer-plane.md): the folded leg's own properties, and the measurement
    /// that decided for it: windows 0 to 20 of the eight interplanetary fixtures with both ends on
    /// their SOI shells, one arc against two, and every ordered pair of stock planets. Two-body
    /// stock planets, the product's Lambert solver.
    /// </summary>
    [Collection("Sequential")]
    public class BrokenPlaneTransferTests : IDisposable
    {
        private const double Mu = OrbitArrivalTurnFixtureTests.SunMu;
        private const int LastWindow = 20;
        private static readonly CultureInfo IC = CultureInfo.InvariantCulture;
        private readonly ITestOutputHelper output;

        public BrokenPlaneTransferTests(ITestOutputHelper output)
        {
            this.output = output;
            ParsekLog.ResetTestOverrides();
            ParsekLog.SuppressLogging = true;
            RecordingStore.SuppressLogging = true;
            MissionLoopUnitBuilder.SuppressLogging = true;
        }

        public void Dispose()
        {
            OptimizerRepeatPassSweepTests.Reset();
            MissionLoopUnitBuilder.SuppressLogging = false;
            RecordingStore.SuppressLogging = false;
            ParsekLog.ResetTestOverrides();
        }

        // ------------------------------------------------------------------ helpers

        private static double Angle(Vector3d a, Vector3d b)
        {
            return Math.Atan2(Vector3d.Cross(a, b).magnitude, Vector3d.Dot(a, b)) * 180.0 / Math.PI;
        }

        private static double Latitude(Vector3d v)
        {
            Assert.True(OrbitArrivalTurn.TryBearing(v, out _, out double lat));
            return lat;
        }

        private static Vector3d Propagate(Vector3d r, Vector3d v, double seconds, double mu = Mu)
        {
            Assert.True(BallisticExtrapolator.TwoBodyOrbit.TryCreate(r.xzy, v.xzy, mu, 0.0, out var o));
            return o.GetPositionAtUT(seconds).xzy;
        }

        private static double Median(IEnumerable<double> xs)
        {
            double[] a = xs.OrderBy(x => x).ToArray();
            return a.Length == 0 ? double.NaN : 0.5 * (a[(a.Length - 1) / 2] + a[a.Length / 2]);
        }

        private static string Spread(IEnumerable<double> xs, string f = "F1")
        {
            double[] a = xs.ToArray();
            return a.Length == 0 ? "-" : Median(a).ToString(f, IC) + " / " + a.Max().ToString(f, IC);
        }

        // ------------------------------------------------------------------ the folded leg

        private static void MohoWindow(out Vector3d r1, out Vector3d r2, out Vector3d vTarget, out Vector3d normal, out double tof)
        {
            var k = OrbitArrivalTurnFixtureTests.Body("Kerbin");
            var t = OrbitArrivalTurnFixtureTests.Body("Moho");
            tof = 2.6e6;
            // A departure whose sweep is near 170 degrees, where one plane stands steeply.
            double dep = 0.0;
            for (; dep < 3.0e6; dep += 2.0e4)
                if (Math.Abs(Angle(k.Pos(dep), t.Pos(dep + tof)) - 170.0) < 2.0) break;
            k.State(dep, out r1, out Vector3d vK);
            t.State(dep + tof, out r2, out vTarget);
            normal = Vector3d.Cross(r1, vK);
        }

        [Theory]
        [InlineData(false)]
        [InlineData(true)]
        public void FoldedLeg_ClosesBothEnds_AndMeetsItselfAtTheHinge(bool retrograde)
        {
            MohoWindow(out Vector3d r1, out Vector3d r2, out Vector3d vT, out Vector3d normal, out double tof);
            Vector3d sweep = retrograde ? -1.0 * normal : normal;
            Assert.True(BrokenPlaneTransfer.TryChooseHinge(UvLambertTransferSolver.Default, Mu, r1, r2, tof,
                sweep, vT, 0.0, out BrokenPlaneTransfer.Choice c));
            BrokenPlaneTransfer.Legs l = c.Legs;

            Assert.True((Propagate(r1, l.V1, l.HingeSeconds) - l.HingePos).magnitude < 1.0e3);
            Assert.True((Propagate(l.HingePos, l.HingeVelOut, tof - l.HingeSeconds) - r2).magnitude < 1.0e3);
            Assert.Equal(l.HingeVelIn.magnitude, l.HingeVelOut.magnitude, 6);
            Assert.Equal(Angle(l.HingeVelIn, l.HingeVelOut), l.BendDeg, 6);
            Assert.True(Vector3d.Dot(Vector3d.Cross(r1, l.V1), sweep) > 0.0);
            Assert.True(Vector3d.Dot(Vector3d.Cross(r2, l.V2), sweep) > 0.0);
            // The first arc lies in the launch plane, the second in the plane of the hinge and r2.
            Assert.True(Angle(Vector3d.Cross(r1, l.V1), sweep) < 1e-6);
            Assert.True(Math.Abs(Vector3d.Dot(l.V2.normalized, Vector3d.Cross(c.HingeDir, r2).normalized)) < 1e-9);
            // The arrival velocity is the end velocity of the second arc.
            Assert.True(BallisticExtrapolator.TwoBodyOrbit.TryCreate(l.HingePos.xzy, l.HingeVelOut.xzy, Mu, 0.0, out var o));
            o.GetStateAtUT(tof - l.HingeSeconds, out _, out Vector3d vEnd);
            Assert.True((vEnd.xzy - l.V2).magnitude < 1e-3);
        }

        // catches: a bend in the part of a late trip that is only flown on, where it cannot be drawn.
        [Fact]
        public void TheHinge_LiesWithinTheRecordedLeg()
        {
            MohoWindow(out Vector3d r1, out Vector3d r2, out Vector3d vT, out Vector3d normal, out double tof);
            bool Choose(double within, out double at)
            {
                bool found = BrokenPlaneTransfer.TryChooseHinge(UvLambertTransferSolver.Default, Mu, r1, r2, tof,
                    normal, vT, 0.0, out BrokenPlaneTransfer.Choice c, within);
                at = c.Legs.HingeSeconds;
                return found;
            }
            Assert.True(Choose(double.PositiveInfinity, out double free));
            Assert.True(Choose(tof, out double whole));
            Assert.Equal(free, whole);
            Assert.True(Choose(free, out double earlier));
            Assert.InRange(earlier, 0.0, free - BrokenPlaneTransfer.EndMarginFraction * tof);
            Assert.False(Choose(0.0, out _));
        }

        [Fact]
        public void ATargetInTheLaunchPlane_GivesTheOneArcAnswer_WithNoCorner()
        {
            MohoWindow(out Vector3d r1, out Vector3d r2, out Vector3d vT, out Vector3d normal, out double tof);
            Vector3d axis = normal.normalized;
            Vector3d flat = r2 - axis * Vector3d.Dot(r2, axis);
            Assert.True(BrokenPlaneTransfer.TryChooseHinge(UvLambertTransferSolver.Default, Mu, r1, flat, tof,
                normal, vT, 0.0, out BrokenPlaneTransfer.Choice c));
            Assert.True(UvLambert.Solve(Mu, r1, flat, tof, true, normal, out Vector3d v1, out Vector3d v2));
            Assert.True((c.Legs.V1 - v1).magnitude < 1e-3);
            Assert.True((c.Legs.V2 - v2).magnitude < 1e-3);
            Assert.True(c.Legs.BendDeg < 1e-6);
        }

        [Fact]
        public void DegenerateHinges_AreRefused()
        {
            MohoWindow(out Vector3d r1, out Vector3d r2, out Vector3d vT, out Vector3d normal, out double tof);
            ITransferSolver s = UvLambertTransferSolver.Default;
            Assert.False(BrokenPlaneTransfer.TrySolve(s, Mu, r1, r2, tof, normal, r1, out _));          // on r1
            Assert.False(BrokenPlaneTransfer.TrySolve(s, Mu, r1, r2, tof, normal, r2, out _));          // on r2
            Assert.False(BrokenPlaneTransfer.TrySolve(s, Mu, r1, r2, tof, normal, Vector3d.zero, out _));
            Vector3d behind = Vector3d.Cross(r1, normal);                                                // a quarter turn back
            Assert.False(BrokenPlaneTransfer.TrySolve(s, Mu, r1, r2, tof, normal, behind, out _));
            Assert.False(BrokenPlaneTransfer.TrySolve(s, Mu, r1, r2, 0.0, normal, -1.0 * behind, out _));
            Assert.False(BrokenPlaneTransfer.TrySolve(null, Mu, r1, r2, tof, normal, -1.0 * behind, out _));
            Assert.False(BrokenPlaneTransfer.TryChooseHinge(s, Mu, r1, r2, tof, Vector3d.zero, vT, 0.0, out _));
        }

        // ------------------------------------------------------------------ both ends on their shells

        private sealed class Turned
        {
            internal string DepReason, ArrReason;   // null = that end turned
            internal double DepKink = double.NaN, ArrKink = double.NaN, Mid, HingeFraction = double.NaN;
            internal double DepSpeed, ArrSpeed, HingeSoiGap = double.PositiveInfinity;
            internal bool Both => DepReason == null && ArrReason == null;
            /// <summary>The largest corner the player sees; an end that is not turned jumps.</summary>
            internal double Worst => Both ? Math.Max(Math.Max(DepKink, Mid), ArrKink) : double.PositiveInfinity;
            internal Turned Fail(string reason) { DepReason = ArrReason = reason; return this; }
        }

        private struct Ends
        {
            internal Vector3d ExitPos, ExitVel, EntryPos, EntryVel;
        }

        // The departure turn's own latitude limit (plan-reaim-departure-restitch.md, OrbitDepartureTurn).
        private const double MaxDepartureLatitudeDeg = 80.0;

        /// <summary>One window with r1 and r2 on the turned SOI shells (three passes, as both turns do),
        /// the leg one arc or folded. An end that fails its latitude gate stays at the body's centre;
        /// each end keeps its own reason.</summary>
        private static Turned SolveBothEnds(OrbitArrivalTurnFixtureTests.Planet k, OrbitArrivalTurnFixtureTests.Planet t,
            double dep, double tof, in Ends e, bool folded)
        {
            var o = new Turned();
            ITransferSolver s = UvLambertTransferSolver.Default;
            k.State(dep, out Vector3d rK, out Vector3d vK);
            t.State(dep + tof, out Vector3d rT, out Vector3d vT);
            Vector3d normal = Vector3d.Cross(rK, vK);
            Vector3d v1, v2;
            BrokenPlaneTransfer.Choice c = default(BrokenPlaneTransfer.Choice);
            if (folded)
            {
                if (!BrokenPlaneTransfer.TryChooseHinge(s, Mu, rK, rT, tof, normal, vT, Latitude(e.EntryVel), out c))
                    return o.Fail("no-hinge");
                v1 = c.Legs.V1; v2 = c.Legs.V2;
            }
            else if (!UvLambert.Solve(Mu, rK, rT, tof, true, normal, out v1, out v2))
                return o.Fail("solver");
            if (Math.Abs(Latitude(v1 - vK)) > MaxDepartureLatitudeDeg) o.DepReason = "departure-vinf-latitude";
            if (Math.Abs(Latitude(v2 - vT)) > OrbitArrivalTurn.MaxVinfLatitudeDeg) o.ArrReason = OrbitArrivalTurn.ReasonVinfLatitude;

            OrbitArrivalTurn.TryBearing(e.ExitVel, out double exitBearing, out double exitLat);
            OrbitArrivalTurn.TryBearing(e.EntryVel, out double entryBearing, out double entryLat);
            Vector3d r1 = rK, r2 = rT, exit = Vector3d.zero, entry = Vector3d.zero;
            BrokenPlaneTransfer.Legs l = c.Legs;
            for (int pass = 0; pass < OrbitArrivalTurn.ShellPasses; pass++)
            {
                OrbitArrivalTurn.TryBearing(v1 - vK, out double b1, out _);
                OrbitArrivalTurn.TryBearing(v2 - vT, out double b2, out _);
                if (o.DepReason == null) exit = OrbitArrivalTurn.RotateAboutPole(e.ExitPos, b1 - exitBearing);
                if (o.ArrReason == null) entry = OrbitArrivalTurn.RotateAboutPole(e.EntryPos, b2 - entryBearing);
                r1 = rK + exit;
                r2 = rT + entry;
                bool ok = folded
                    ? BrokenPlaneTransfer.TrySolve(s, Mu, r1, r2, tof, normal, c.HingeDir, out l)
                    : UvLambert.Solve(Mu, r1, r2, tof, true, normal, out v1, out v2);
                if (!ok) return o.Fail("solver-pass");
                if (folded) { v1 = l.V1; v2 = l.V2; }
            }
            o.DepKink = Math.Abs(Latitude(v1 - vK) - exitLat);
            o.ArrKink = Math.Abs(Latitude(v2 - vT) - entryLat);
            o.DepSpeed = (v1 - vK).magnitude;
            o.ArrSpeed = (v2 - vT).magnitude;
            if (o.DepReason == null && !(Vector3d.Dot(exit, v1 - vK) > 0.0)) o.DepReason = "not-outbound";
            if (o.ArrReason == null && !(Vector3d.Dot(entry, v2 - vT) < 0.0)) o.ArrReason = OrbitArrivalTurn.ReasonNotInbound;

            Assert.True(BallisticExtrapolator.TwoBodyOrbit.TryCreate(r1.xzy, v1.xzy, Mu, dep, out var first));
            var second = first;
            double hingeUT = dep;
            if (folded)
            {
                hingeUT = dep + l.HingeSeconds;
                Assert.True(BallisticExtrapolator.TwoBodyOrbit.TryCreate(l.HingePos.xzy, l.HingeVelOut.xzy, Mu, hingeUT, out second));
                Assert.True((first.GetPositionAtUT(hingeUT).xzy - l.HingePos).magnitude < 1.0e4);
                o.Mid = l.BendDeg;
                o.HingeFraction = l.HingeSeconds / tof;
                o.HingeSoiGap = Math.Min((l.HingePos - k.Pos(hingeUT)).magnitude / k.Soi,
                    (l.HingePos - t.Pos(hingeUT)).magnitude / t.Soi);
            }
            Assert.True((second.GetPositionAtUT(dep + tof).xzy - r2).magnitude < 1.0e4);
            for (int n = 1; n < 192; n++)
            {
                double early = dep + 0.2 * tof * n / 192, late = dep + tof * (0.8 + 0.2 * n / 192);
                Vector3d pe = (early < hingeUT || !folded ? first : second).GetPositionAtUT(early).xzy;
                Vector3d pl = (late < hingeUT ? first : second).GetPositionAtUT(late).xzy;
                if (o.DepReason == null && (pe - k.Pos(early)).magnitude < exit.magnitude * (1.0 - 1e-6)) o.DepReason = "inside-exit-radius";
                if (o.ArrReason == null && (pl - t.Pos(late)).magnitude < entry.magnitude * (1.0 - 1e-6)) o.ArrReason = OrbitArrivalTurn.ReasonInsideEntryRadius;
            }
            return o;
        }

        private static Ends ReadEnds(ReaimMissionPlan p, OrbitArrivalTurnFixtureTests.Planet k, OrbitArrivalTurnFixtureTests.Planet t)
        {
            Assert.True(BallisticExtrapolator.TwoBodyOrbit.TryCreateFromSegmentStoredFrame(p.ParkingOrbit, k.Mu, out var esc));
            Assert.True(BallisticExtrapolator.TwoBodyOrbit.TryCreateFromSegmentStoredFrame(p.ArrivalLeg, t.Mu, out var arr));
            esc.GetStateAtUT(p.RecordedSoiExitUT, out Vector3d xp, out Vector3d xv);
            arr.GetStateAtUT(p.RecordedArrivalUT, out Vector3d ep, out Vector3d ev);
            return new Ends { ExitPos = xp.xzy, ExitVel = xv.xzy, EntryPos = ep.xzy, EntryVel = ev.xzy };
        }

        // The worst corner of one arc, up to which a window keeps one arc (the plan's rule).
        private const double KeepOneArcDeg = 5.0;

        private static string Count(IEnumerable<string> reasons)
        {
            string[] r = reasons.Where(x => x != null).ToArray();
            return r.Length + (r.Length == 0 ? "" : " (" + string.Join(" ", r.GroupBy(x => x).Select(g => g.Key + "=" + g.Count())) + ")");
        }

        private static string Summary(string name, List<Turned> ws)
        {
            List<Turned> both = ws.Where(x => x.Both).ToList();
            return "\n  " + name + ": departure declines " + Count(ws.Select(x => x.DepReason)) + ", arrival declines " + Count(ws.Select(x => x.ArrReason))
                + ", dep " + Spread(ws.Where(x => x.DepReason == null).Select(x => x.DepKink)) + " mid " + Spread(both.Select(x => x.Mid))
                + " arr " + Spread(ws.Where(x => x.ArrReason == null).Select(x => x.ArrKink))
                + " worst<=10: " + ws.Count(x => x.Worst <= 10.0) + " <=30: " + ws.Count(x => x.Worst <= 30.0);
        }

        // Pins, windows 0 to 20: arrivals today's shell turn declines; windows the rule folds; windows
        // whose worst corner is at most 10 and 30 degrees with one arc and both turns; at most 10 with
        // the rule (every window is at most 30 then).
        [Theory]
        [InlineData("duna-direct-recorded", 0, 0, 21, 21, 21)]
        [InlineData("duna-one-recorded", 7, 8, 13, 17, 21)]
        [InlineData("eve-orbit-recorded", 17, 20, 0, 2, 19)]
        [InlineData("eve3-landing-stock", 0, 19, 0, 16, 19)]
        [InlineData("moho-orbit-recorded", 8, 20, 0, 8, 20)]
        [InlineData("eeloo-orbit-recorded", 0, 15, 0, 14, 11)]
        [InlineData("jool-orbit-recorded", 7, 19, 6, 15, 21)]
        [InlineData("dres-orbit-recorded", 0, 19, 0, 6, 19)]
        public void FixtureWindows_OneArcAgainstTwo(string fixture, int arrivalDeclinesToday,
            int foldedWindows, int oneArcWithin10, int oneArcWithin30, int ruleWithin10)
        {
            OrbitArrivalTurnFixtureTests.LoadedUnit u = OrbitArrivalTurnFixtureTests.BuildUnit(fixture);
            ReaimMissionPlan p = u.Plan;
            var k = OrbitArrivalTurnFixtureTests.Body(p.LaunchBody);
            var t = OrbitArrivalTurnFixtureTests.Body(p.TargetBody);
            Ends e = ReadEnds(p, k, t);
            double tof = u.Schedule.TofSeconds;
            var one = new List<Turned>();
            var two = new List<Turned>();
            var picked = new List<Turned>();
            var today = new List<string>();
            var sb = new StringBuilder();
            for (long w = 0; w <= LastWindow; w++)
            {
                double dep = u.Schedule.DepartureUTForWindow(w);
                Turned a = SolveBothEnds(k, t, dep, tof, e, false), b = SolveBothEnds(k, t, dep, tof, e, true);
                bool keep = a.Worst <= KeepOneArcDeg || a.Worst <= b.Worst;
                one.Add(a);
                two.Add(b);
                picked.Add(keep ? a : b);
                var now = OrbitArrivalTurnFixtureTests.SolveWindow(p, k, t, w, dep, tof);
                today.Add(now.Reason);
                sb.AppendLine(string.Format(IC,
                    "  w{0:D2} arrival today={1} tilt={2} | one arc {3},{4} dep={5:F1} arr={6:F1} | two arcs {7},{8} dep={9:F1} mid={10:F1} arr={11:F1} at={12:F2} soi={13:F1} v={14:F0}/{15:F0} | {16}",
                    w, now.Reason ?? "turned", now.CentreTilt, a.DepReason ?? "ok", a.ArrReason ?? "ok", a.DepKink, a.ArrKink,
                    b.DepReason ?? "ok", b.ArrReason ?? "ok", b.DepKink, b.Mid, b.ArrKink, b.HingeFraction, b.HingeSoiGap, b.DepSpeed, b.ArrSpeed,
                    keep ? "one" : "two"));
            }
            List<Turned> f = picked.Where(x => !double.IsNaN(x.HingeFraction)).ToList();
            output.WriteLine(fixture + " exitLat=" + Latitude(e.ExitVel).ToString("F1", IC) + " entryLat=" + Latitude(e.EntryVel).ToString("F1", IC)
                + " arrival declines today " + Count(today) + Summary("one arc", one) + Summary("two arcs", two)
                + Summary("picked (two in " + f.Count + ")", picked)
                + (f.Count == 0 ? "" : string.Format(IC, " at {0:F2}-{1:F2} minSoi {2:F1}", f.Min(x => x.HingeFraction), f.Max(x => x.HingeFraction), f.Min(x => x.HingeSoiGap))));
            output.WriteLine(sb.ToString());

            Assert.Equal(arrivalDeclinesToday, today.Count(x => x != null));
            Assert.Equal(foldedWindows, f.Count);
            Assert.Equal(oneArcWithin10, one.Count(x => x.Worst <= 10.0));
            Assert.Equal(oneArcWithin30, one.Count(x => x.Worst <= 30.0));
            Assert.Equal(ruleWithin10, picked.Count(x => x.Worst <= 10.0));
            Assert.All(picked, x => Assert.True(x.Worst <= 30.0));
            // Folded, both ends turn in every window, the departure up/down kink is gone and the
            // corner is out in the coast.
            Assert.All(two, x => Assert.True(x.Both, x.DepReason + " " + x.ArrReason));
            Assert.All(two, x => Assert.True(x.DepKink < 1.5));
            Assert.All(f, x => Assert.True(x.HingeSoiGap > 1.9));
        }

        private static double Worst(in OrbitArrivalTurn.ShellResult r)
        {
            return Math.Max(r.MidDeg, Math.Max(r.ArriveDeg, r.DepartDeg));
        }

        // The rule as the product's own solve applies it (SolveShell), windows 0 to 20: arrivals one
        // arc leaves at the planet's centre; windows folded; windows whose largest corner is at most
        // 10 degrees. The launch end stays at the planet's centre here (the departure turn is not
        // built); the counts are the cell above's, less one duna-one window that keeps one arc.
        [Theory]
        [InlineData("duna-direct-recorded", 0, 0, 21)]
        [InlineData("duna-one-recorded", 7, 8, 21)]
        [InlineData("eve-orbit-recorded", 17, 20, 19)]
        [InlineData("eve3-landing-stock", 0, 19, 19)]
        [InlineData("moho-orbit-recorded", 8, 20, 20)]
        [InlineData("eeloo-orbit-recorded", 0, 15, 11)]
        [InlineData("jool-orbit-recorded", 7, 19, 21)]
        [InlineData("dres-orbit-recorded", 0, 19, 19)]
        public void FixtureWindows_ThroughTheProductSolve(string fixture, int oneArcDeclines, int foldedWindows, int within10)
        {
            OrbitArrivalTurnFixtureTests.LoadedUnit u = OrbitArrivalTurnFixtureTests.BuildUnit(fixture);
            var k = OrbitArrivalTurnFixtureTests.Body(u.Plan.LaunchBody);
            var t = OrbitArrivalTurnFixtureTests.Body(u.Plan.TargetBody);
            double tof = u.Schedule.TofSeconds;
            int declines = 0, folded = 0, within = 0;
            var sb = new StringBuilder(fixture + "\n");
            for (long w = 0; w <= LastWindow; w++)
            {
                double dep = u.Schedule.DepartureUTForWindow(w);
                Func<TransferFoldPolicy, OrbitArrivalTurnFixtureTests.WindowOutcome> solve = p =>
                    OrbitArrivalTurnFixtureTests.SolveWindow(u.Plan, k, t, w, dep, tof, fold: p);
                var one = solve(TransferFoldPolicy.Never);
                var smaller = solve(TransferFoldPolicy.WhereSmaller);
                var jump = solve(TransferFoldPolicy.WhereArrivalWouldJump);
                OrbitArrivalTurn.ShellResult a = one.Shell, b = smaller.Shell, c = jump.Shell;
                sb.AppendLine(string.Format(IC, "  w{0:D2} one={1} dep={2:F1} arr={3:F1} | {4} psi={5:F2} mid={6:F2} arr={7:F2} dep={8:F2} at={9:F2} gap={10:F3} foldUT={11:R}",
                    w, one.Reason ?? "turned", a.DepartDeg, a.ArriveDeg, b.PlaneReason, b.PsiDeg, b.MidDeg, b.ArriveDeg, b.DepartDeg,
                    (b.FoldUT - dep) / tof, smaller.ArrivalGapMeters, b.FoldUT));
                if (one.Reason != null) declines++;
                if (b.Folded) folded++;
                if (b.Turned && Worst(b) <= 10.0) within++;

                output.WriteLine(sb.ToString());
                sb.Clear();
                Assert.Equal(OrbitArrivalTurn.PlaneFoldOff, a.PlaneReason);
                Assert.False(a.Folded);
                Assert.Null(smaller.Reason);
                Assert.Null(jump.Reason);
                Assert.True(smaller.ArrivalGapMeters < (b.Folded ? 1.0e3 : 1.0), "gap " + smaller.ArrivalGapMeters.ToString("R", IC));
                Assert.True(jump.ArrivalGapMeters < (c.Folded ? 1.0e3 : 1.0), "gap " + jump.ArrivalGapMeters.ToString("R", IC));
                Assert.True(b.InboundDot < 0.0);
                Assert.True(b.MinEntryRadiusRatio >= 1.0 - OrbitArrivalTurn.InsideRadiusMargin);
                // The three choices are one constant apart: the middle one folds exactly the
                // arrivals one arc leaves at the centre.
                Assert.Equal(one.Reason != null, c.Folded);
                if (one.Reason != null)
                    Assert.Equal(OrbitArrivalTurn.PlaneFoldTurnsArrival, c.PlaneReason);
                if (b.Folded)
                {
                    if (one.Reason == null) Assert.True(Worst(b) < Worst(a) && Worst(a) > OrbitArrivalTurn.KeepOneArcDeg);
                    Assert.True(b.FoldUT > dep && b.FoldUT < dep + tof);
                }
                else AssertSameLeg(a, b);
                if (!c.Folded) AssertSameLeg(a, c);
            }
            output.WriteLine(string.Format(IC, "{0}: declines {1} folded {2} within10 {3}", fixture, declines, folded, within));
            Assert.Equal(oneArcDeclines, declines);
            Assert.Equal(foldedWindows, folded);
            Assert.Equal(within10, within);
        }

        // Bit for bit, everything playback reads from a window that keeps one arc.
        private static void AssertSameLeg(OrbitArrivalTurn.ShellResult a, OrbitArrivalTurn.ShellResult b)
        {
            Func<OrbitArrivalTurn.ShellResult, string> bits = x => string.Join(" ", new[]
            {
                x.PsiDeg, x.FirstPsiDeg, x.LastStepDeg, x.R2.x, x.R2.y, x.R2.z, x.V1.x, x.V1.y, x.V1.z,
                x.V2.x, x.V2.y, x.V2.z, x.CentreVinfLatitudeDeg, x.InboundDot, x.MinEntryRadiusRatio,
                x.EndpointGapMeters, x.IncDeg, x.RepinPlaneAngleDeg, x.MidDeg, x.ArriveDeg, x.DepartDeg, x.FoldUT,
            }.Select(v => BitConverter.DoubleToInt64Bits(v).ToString(IC)))
                + " " + x.Turned + " " + x.Reason + " " + x.Detail + " " + x.Tilt + " " + x.Folded;
            Assert.Equal(bits(a), bits(b));
        }

        // The recorded time of flight is accepted in every loop window up to 200, so no window falls
        // back to the recorded path or to another time of flight. The folded leg is found in all of
        // them too, except Moho past window 130: its whole-day window spacing (weakness W12) has by
        // then drifted the sweep to 10 degrees.
        [Theory]
        [InlineData("duna-direct-recorded", 0)]
        [InlineData("eve-orbit-recorded", 0)]
        [InlineData("eve3-landing-stock", 0)]
        [InlineData("moho-orbit-recorded", 13)]
        [InlineData("eeloo-orbit-recorded", 0)]
        [InlineData("jool-orbit-recorded", 0)]
        [InlineData("dres-orbit-recorded", 0)]
        public void TwoHundredWindows_NoneLosesTheRecordedTime(string fixture, int foldDeclines)
        {
            OrbitArrivalTurnFixtureTests.LoadedUnit u = OrbitArrivalTurnFixtureTests.BuildUnit(fixture);
            var k = OrbitArrivalTurnFixtureTests.Body(u.Plan.LaunchBody);
            var t = OrbitArrivalTurnFixtureTests.Body(u.Plan.TargetBody);
            Ends e = ReadEnds(u.Plan, k, t);
            double tof = u.Schedule.TofSeconds, worst = 0.0;
            int declined = 0, first = int.MaxValue;
            for (int w = 0; w <= 200; w++)
            {
                double dep = u.Schedule.DepartureUTForWindow(w);
                Assert.NotEqual(OrbitArrivalTurn.ReasonTofCandidate,
                    OrbitArrivalTurnFixtureTests.SolveWindow(u.Plan, k, t, w, dep, tof).Reason);
                Turned b = SolveBothEnds(k, t, dep, tof, e, true);
                if (b.Both) worst = Math.Max(worst, b.Worst);
                else { declined++; first = Math.Min(first, w); }
            }
            output.WriteLine(string.Format(IC, "{0}: fold declines {1} (first w{2}), worst corner {3:F1}", fixture, declined, first, worst));
            Assert.Equal(foldDeclines, declined);
            Assert.True(first > 130);
        }

        [Fact]
        public void AllStockPairs_OneArcAgainstTwo()
        {
            string[] names = { "Moho", "Eve", "Kerbin", "Duna", "Dres", "Jool", "Eeloo" };
            var all = new List<PairRow>();
            foreach (string from in names)
            foreach (string to in names)
            {
                if (from == to) continue;
                var k = OrbitArrivalTurnFixtureTests.Body(from);
                var t = OrbitArrivalTurnFixtureTests.Body(to);
                var rows = AllPairWindows(k, t, LastWindow + 1).ToList();
                output.WriteLine(string.Format(IC, "{0}->{1} hinge {2}/{3} | one arc dep {4} arr {5} worst<=10: {6} | two arcs dep {7} mid {8} arr {9} worst<=10: {10}",
                    from, to, rows.Count(r => r.Folded), rows.Count,
                    Spread(rows.Where(r => r.Solved).Select(r => r.Dep1)), Spread(rows.Where(r => r.Solved).Select(r => r.Arr1)),
                    rows.Count(r => r.Solved && Math.Max(r.Dep1, r.Arr1) <= 10.0),
                    Spread(rows.Where(r => r.Folded).Select(r => r.Dep2)), Spread(rows.Where(r => r.Folded).Select(r => r.Mid)),
                    Spread(rows.Where(r => r.Folded).Select(r => r.Arr2)),
                    rows.Count(r => r.Folded && Math.Max(Math.Max(r.Dep2, r.Mid), r.Arr2) <= 10.0)));
                all.AddRange(rows);
                // The first arc is in the launch planet's plane, so the departure kink is at most
                // that plane's own tilt.
                Assert.All(rows, r => Assert.True(r.Folded && r.Dep2 <= k.IncDeg + 0.1));
            }
            int one = all.Count(r => r.Solved && Math.Max(r.Dep1, r.Arr1) <= 10.0);
            int two = all.Count(r => Math.Max(Math.Max(r.Dep2, r.Mid), r.Arr2) <= 10.0);
            output.WriteLine("windows " + all.Count + ": worst corner at most 10 degrees, one arc " + one + ", two arcs " + two
                + "; at most 30, " + all.Count(r => r.Solved && Math.Max(r.Dep1, r.Arr1) <= 30.0) + ", "
                + all.Count(r => Math.Max(Math.Max(r.Dep2, r.Mid), r.Arr2) <= 30.0));
            Assert.Equal(42 * (LastWindow + 1), all.Count);
            Assert.Equal(72, one);
            Assert.Equal(822, two);
        }

        private struct PairRow
        {
            internal bool Solved, Folded;
            internal double Dep1, Arr1, Dep2, Mid, Arr2;
        }

        // Centre to centre, recorded exit and entry level with the equator: a Hohmann time of
        // flight at the mean radii, the first departure with the target half a turn ahead, then a
        // synodic step.
        private static IEnumerable<PairRow> AllPairWindows(OrbitArrivalTurnFixtureTests.Planet k, OrbitArrivalTurnFixtureTests.Planet t, int count)
        {
            FirstWindow(k, t, out double dep0, out double tof, out double synodic);
            for (int w = 0; w < count; w++)
            {
                double dep = dep0 + w * synodic;
                k.State(dep, out Vector3d rK, out Vector3d vK);
                t.State(dep + tof, out Vector3d rT, out Vector3d vT);
                Vector3d n = Vector3d.Cross(rK, vK);
                var r = new PairRow();
                if (UvLambert.Solve(Mu, rK, rT, tof, true, n, out Vector3d v1, out Vector3d v2))
                {
                    r.Solved = true;
                    r.Dep1 = Math.Abs(Latitude(v1 - vK));
                    r.Arr1 = Math.Abs(Latitude(v2 - vT));
                }
                if (BrokenPlaneTransfer.TryChooseHinge(UvLambertTransferSolver.Default, Mu, rK, rT, tof, n, vT, 0.0, out var c))
                {
                    r.Folded = true;
                    r.Dep2 = Math.Abs(Latitude(c.Legs.V1 - vK));
                    r.Mid = c.Legs.BendDeg;
                    r.Arr2 = c.ArrivalKinkDeg;
                }
                yield return r;
            }
        }

        private static void FirstWindow(OrbitArrivalTurnFixtureTests.Planet k, OrbitArrivalTurnFixtureTests.Planet t,
            out double dep0, out double tof, out double synodic)
        {
            double a = 0.5 * (k.Orbit.SemiMajorAxis + t.Orbit.SemiMajorAxis);
            tof = Math.PI * Math.Sqrt(a * a * a / Mu);
            synodic = 1.0 / Math.Abs(1.0 / k.Period - 1.0 / t.Period);
            dep0 = 0.0;
            double best = -1.0;
            for (int n = 0; n < 3600; n++)
            {
                double dep = synodic * n / 3600;
                double angle = Angle(k.Pos(dep), t.Pos(dep + tof));
                if (angle > best) { best = angle; dep0 = dep; }
            }
        }

        // ------------------------------------------------------------------ W6: the Lambert solver

        // An independent single-revolution Lambert answer: the Lancaster-Blanchard time equation
        // (x in (-1, inf), falling with x) by bisection. Radial and transverse speed at both ends.
        private static bool SolveIndependently(double mu, Vector3d r1, Vector3d r2, double tof, Vector3d normal,
            out Vector3d v1, out Vector3d v2)
        {
            double m1 = r1.magnitude, m2 = r2.magnitude;
            Vector3d a = r1 / m1, b = r2 / m2, n = Vector3d.Cross(a, b).normalized;
            double sweep = Math.Atan2(Vector3d.Cross(a, b).magnitude, Vector3d.Dot(a, b));
            if (Vector3d.Dot(n, normal) < 0.0) { n = -1.0 * n; sweep = 2.0 * Math.PI - sweep; }
            double c = (r2 - r1).magnitude, s = 0.5 * (m1 + m2 + c);
            double lam = Math.Sqrt(m1 * m2) * Math.Cos(0.5 * sweep) / s;
            double target = Math.Sqrt(2.0 * mu / (s * s * s)) * tof;
            Func<double, double> time = x =>
            {
                double y = Math.Sqrt(1.0 - lam * lam * (1.0 - x * x)), q = 1.0 - x * x;
                if (Math.Abs(q) < 1e-9) return 2.0 / 3.0 * (1.0 - lam * lam * lam);
                double psi = q > 0.0
                    ? Math.Acos(Math.Max(-1.0, Math.Min(1.0, x * y + lam * q))) / Math.Sqrt(q)
                    : Math.Log((y - x * lam) * Math.Sqrt(-q) + Math.Sqrt((y - x * lam) * (y - x * lam) * -q + 1.0)) / Math.Sqrt(-q);
                return (psi - x + lam * y) / q;
            };
            double lo = -1.0 + 1e-12, hi = 2.0;
            while (time(hi) > target) { hi *= 2.0; if (hi > 1e6) { v1 = v2 = Vector3d.zero; return false; } }
            for (int i = 0; i < 100; i++) { double mid = 0.5 * (lo + hi); if (time(mid) > target) lo = mid; else hi = mid; }
            double X = 0.5 * (lo + hi), Y = Math.Sqrt(1.0 - lam * lam * (1.0 - X * X));
            double g = Math.Sqrt(0.5 * mu * s), rho = (m1 - m2) / c, sigma = Math.Sqrt(Math.Max(0.0, 1.0 - rho * rho));
            v1 = a * (g * (lam * Y - X - rho * (lam * Y + X)) / m1) + Vector3d.Cross(n, a) * (g * sigma * (Y + lam * X) / m1);
            v2 = b * (-g * (lam * Y - X + rho * (lam * Y + X)) / m2) + Vector3d.Cross(n, b) * (g * sigma * (Y + lam * X) / m2);
            return true;
        }

        private sealed class SolverTally
        {
            internal int Solves, Refused, Lost, Wrong, Newton, Bracketed, Hyperbolic;
            internal double WorstRelative;
            public override string ToString() => string.Format(IC,
                "solves={0} refused={1} lost={2} wrong={3} newton={4} bracketed={5} hyperbolic={6} worstRel={7:G3}",
                Solves, Refused, Lost, Wrong, Newton, Bracketed, Hyperbolic, WorstRelative);
        }

        private static void Compare(OrbitArrivalTurnFixtureTests.Planet k, OrbitArrivalTurnFixtureTests.Planet t,
            double dep, double tof, double scale, SolverTally tally)
        {
            k.State(dep, out Vector3d rK, out Vector3d vK);
            t.State(dep + tof, out Vector3d rT, out _);
            // A rescale mod: lengths x s, mu x s^2 (surface gravity kept), so times x sqrt(s).
            double mu = Mu * scale * scale, seconds = tof * Math.Sqrt(scale);
            rK *= scale; rT *= scale;
            Vector3d n = Vector3d.Cross(rK, vK);
            tally.Solves++;
            bool ok = UvLambert.Solve(mu, rK, rT, seconds, true, n, out Vector3d v1, out Vector3d v2, out UvLambert.SolveRoute route);
            bool other = SolveIndependently(mu, rK, rT, seconds, n, out Vector3d w1, out Vector3d w2);
            if (!ok) { tally.Refused++; if (other) tally.Lost++; return; }
            if (route == UvLambert.SolveRoute.Newton) tally.Newton++; else tally.Bracketed++;
            double rel = Math.Max((v1 - w1).magnitude / w1.magnitude, (v2 - w2).magnitude / w2.magnitude);
            tally.WorstRelative = Math.Max(tally.WorstRelative, rel);
            if (!(rel < 1e-5)) tally.Wrong++;
            if (w1.sqrMagnitude * 0.5 - mu / rK.magnitude >= 0.0) tally.Hyperbolic++;
        }

        [Fact]
        public void TheLambertSolver_LosesNoWindow_AtStockAndRescaledSizes()
        {
            string[] names = { "Moho", "Eve", "Kerbin", "Duna", "Dres", "Jool", "Eeloo" };
            foreach (double scale in new[] { 1.0, 2.5, 10.0 })
            {
                var recorded = new SolverTally();
                var others = new SolverTally();
                foreach (string from in names)
                foreach (string to in names)
                {
                    if (from == to) continue;
                    var k = OrbitArrivalTurnFixtureTests.Body(from);
                    var t = OrbitArrivalTurnFixtureTests.Body(to);
                    FirstWindow(k, t, out double dep0, out double tof, out double synodic);
                    for (int w = 0; w <= 200; w++)
                    {
                        Compare(k, t, dep0 + w * synodic, tof, scale, recorded);
                        if (w > LastWindow) continue;
                        for (int step = -40; step <= 40; step++)
                            if (step != 0) Compare(k, t, dep0 + w * synodic, tof * (1.0 + 0.005 * step), scale, others);
                    }
                }
                output.WriteLine("scale " + scale.ToString(IC) + " recorded time: " + recorded + "\n         +-20%: " + others);
                foreach (SolverTally x in new[] { recorded, others })
                {
                    Assert.Equal(0, x.Refused);
                    Assert.Equal(0, x.Wrong);
                    Assert.True(x.WorstRelative < 1e-5);
                }
            }
        }
    }
}
