using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text;
using Parsek.Reaim;
using Xunit;

namespace Parsek.Tests
{
    /// <summary>
    /// The slow drift of a pad-aligned loop (loop solver weakness W12, todo
    /// REAIM-PAD-ALIGNED-WINDOWS-DRIFT): <see cref="ReaimWindowPlanner.PadAlignLaunch"/> rounds the
    /// window spacing to whole launch-body days and reuses it as the cadence, so window k leaves
    /// k times the rounding error off the synodic grid. Per planet pair: the phase angle, the
    /// departure and arrival speeds against window 0's, and the first window the product's search
    /// cannot serve with the recorded time of flight, on three grids: the pad-aligned one the loop
    /// runs, the remainder-keeping one (each launch at the whole day nearest its own synodic time)
    /// and the exact synodic one (what a loop on the launch hold runs).
    /// </summary>
    public partial class ReaimEccentricWindowMeasurementTests
    {
        private static Planet StockPlanet(string name)
        {
            SplitRuleV4.Body b = SplitRuleV4.BodyOf(name);
            Assert.True(b.Known, name);
            return new Planet(name, b.Sma, b.Ecc, b.Inc, b.Lan, b.ArgPe, b.MeanAnomalyAtEpoch, b.SoiRadius);
        }

        private static double Day(string name) =>
            name == "Kerbin" ? KerbinSiderealDay : SplitRuleV4.BodyOf(name).RotationPeriod;

        private double Speeds(Planet launch, Planet target, Synth s, double tof, out double arrive)
        {
            arrive = double.NaN;
            if (s.Fail != null || !Conic(s.R1, s.V1, s.DepartureUT, out var conic)) return double.NaN;
            conic.GetStateAtUT(s.DepartureUT + tof, out _, out Vector3d v);
            target.State(s.DepartureUT + tof, out _, out Vector3d vt);
            arrive = (v.xzy - vt).magnitude;
            return s.VInf;
        }

        // The window a player would fly: the smallest departure plus arrival speed over one
        // synodic period of departures (from year 1 on) and times of flight around the Hohmann one.
        private void BestWindow(Planet launch, Planet target, double synodic, out double d0, out double tof)
        {
            double hohmann = TransferWindowMath.HohmannTransferTimeSeconds(launch.Sma, target.Sma, SunMu);
            double best = double.MaxValue;
            d0 = double.NaN; tof = double.NaN;
            for (int i = 0; i < 120; i++)
                for (int j = 0; j < 21; j++)
                {
                    double d = 9203545.0 + synodic * i / 120.0, t = hohmann * (0.7 + 0.03 * j);
                    Synth s = Synthesize(launch, target, d, t, fineEncounterSearch: false);
                    double go = Speeds(launch, target, s, t, out double come);
                    if (double.IsNaN(go) || go + come >= best) continue;
                    best = go + come; d0 = d; tof = t;
                }
            Assert.False(double.IsNaN(d0));
        }

        private sealed class GridRun
        {
            internal int FirstBanded = -1, FirstFaithful = -1, Banded, Faithful;
            internal readonly double[] Go = new double[DriftWindows + 1], Come = new double[DriftWindows + 1];
        }

        private const int DriftWindows = 100;

        private GridRun Run(Planet launch, Planet target, double tof, Func<int, double> departure)
        {
            double geom = TransferWindowMath.HohmannTransferTimeSeconds(launch.Sma, target.Sma, SunMu);
            IReadOnlyList<double> candidates = ReaimTofSearch.BuildCandidateTofs(tof, geom, target.Ecc);
            var run = new GridRun();
            for (int k = 0; k <= DriftWindows; k++)
            {
                WindowPick p = Pick(launch, target, departure(k), candidates);
                run.Go[k] = run.Come[k] = double.NaN;
                if (p.Used < 0) { run.Faithful++; if (run.FirstFaithful < 0) run.FirstFaithful = k; continue; }
                if (p.Used > 0) { run.Banded++; if (run.FirstBanded < 0) run.FirstBanded = k; }
                run.Go[k] = Speeds(launch, target, p.Accepted, candidates[p.Used], out run.Come[k]);
            }
            return run;
        }

        private static string Range(double[] v, int from, int to)
        {
            var q = v.Skip(from).Take(to - from + 1).Where(x => !double.IsNaN(x)).ToList();
            return q.Count == 0 ? "-" : F(q.Min(), "F0") + ".." + F(q.Max(), "F0");
        }

        /// <summary>
        /// What the true windows are worth on three committed flights, through the product's own resolver
        /// (turned, folded): the speed leaving Kerbin plus the speed arriving, every fifth window to 200, for
        /// a loop as an older build timed it and as it is timed now. The older clock's trip to Moho grows
        /// to several times the recorded one, to Eve to twice; the Duna flight left off the best window, so
        /// the drift first helps it. On the true windows all three stay where they start.
        /// catches: a true-window clock whose transfers are not the ones of its own windows.
        /// </summary>
        [Theory]
        [InlineData("moho-orbit-recorded", "Moho", 0.0, 30000.0, 40000.0, 7000.0)]
        [InlineData("eve3-landing-stock", "Eve", 149661400.0, 4000.0, 5000.0, 2200.0)]
        [InlineData("duna-direct-landing-recorded", "Duna", 0.0, 3000.0, 3700.0, 3750.0)]
        public void OnTheTrueWindows_ATripStaysAsItStarted(
            string fixture, string to, double loopAnchorUT, double driftsPast, double driftsTo, double staysUnder)
        {
            Planet launch = StockPlanet("Kerbin"), target = StockPlanet(to);
            using (new StockReaimBodies())
                foreach (bool trueWindows in new[] { false, true })
                {
                    ReaimPlaybackResolver.Shared.ResetForTesting();
                    MissionLoopUnitBuilder.KeepsWholeDaysForTesting = !trueWindows;
                    GhostPlaybackLogic.LoopUnit u;
                    Recording t;
                    try
                    {
                        u = DepartureTurnLaneSyncTests.Unit(fixture, loopAnchorUT, out t);
                    }
                    finally
                    {
                        MissionLoopUnitBuilder.KeepsWholeDaysForTesting = false;
                    }
                    ReaimMissionPlan plan = u.ReaimPlan.Value;
                    ReaimWindowPlanner.ReaimWindowSchedule s = u.ReaimSchedule.Value;
                    double worst = 0.0;
                    var said = new StringBuilder(fixture + (trueWindows ? " true" : " whole days"));
                    for (long w = 0; w <= 200; w += 5)
                    {
                        Assert.True(ReaimPlaybackResolver.Shared.TryResolveWindowSegments(
                            u.ResolveReaimMemberKey(t.RecordingId, t.OrbitSegments), t.OrbitSegments, plan, s, w, out List<OrbitSegment> segs, out _));
                        List<OrbitSegment> sun = segs.Where(x => x.bodyName == "Sun").ToList();
                        double shift = s.DepartureUTForWindow(w) - plan.RecordedDepartureUT, total = 0.0;
                        foreach (bool leaving in new[] { true, false })
                        {
                            OrbitSegment leg = leaving ? sun[0] : sun[sun.Count - 1];
                            double at = leaving ? leg.startUT : leg.endUT + (u.ArrivalTurnSource?.ArrivesLaterSeconds(w) ?? 0.0);
                            Assert.True(BallisticExtrapolator.TwoBodyOrbit.TryCreateFromSegmentStoredFrame(leg, SunMu, out var orbit));
                            orbit.GetStateAtUT(at, out Vector3d r, out Vector3d v);
                            (leaving ? launch : target).State(at + shift, out Vector3d rp, out Vector3d vp);
                            Assert.True((r.xzy - rp).magnitude < 1.01 * (leaving ? launch : target).Soi, said + " window " + w.ToString(IC));
                            total += (v.xzy - vp).magnitude;
                        }
                        worst = Math.Max(worst, total);
                        said.Append(' ').Append(F(total, "F0"));
                    }
                    output.WriteLine(said.ToString());
                    if (trueWindows)
                        Assert.InRange(worst, 0.0, staysUnder);
                    else
                        Assert.InRange(worst, driftsPast, driftsTo);
                }
        }

        /// <summary>Printed for the pairs a player loops most, plus the worst one (a launch from Moho,
        /// whose day is 56 Kerbin days). The todo entry sums up all 18 stock pairs.
        /// Asserted: no window in 100 loses its transfer on any grid, and keeping the remainder
        /// moves a launch by window 2 to 4 already, so an existing loop cannot be switched to it in
        /// place (its launches would jump on load).</summary>
        [Fact]
        public void PadAlignedDrift_PerStockPair_Printed()
        {
            var pairs = new[]
            {
                ("Kerbin", "Moho"), ("Kerbin", "Eve"), ("Kerbin", "Duna"), ("Duna", "Kerbin"), ("Moho", "Kerbin"),
            };
            var sb = new StringBuilder();
            foreach ((string a, string b) in pairs)
            {
                Planet launch = StockPlanet(a), target = StockPlanet(b);
                double synodic = TransferWindowMath.SynodicPeriodSeconds(launch.Period, target.Period);
                double hohmann = TransferWindowMath.HohmannTransferTimeSeconds(launch.Sma, target.Sma, SunMu);
                Assert.True(hohmann < synodic); // else: every Nth window, on the launch hold, no rounding
                BestWindow(launch, target, synodic, out double d0, out double tof);
                ReaimWindowPlanner.PadAlignResult pad = ReaimWindowPlanner.PadAlignLaunch(
                    d0, synodic, d0, synodic, 0.0, Day(a), double.NaN);
                Assert.True(pad.Applied);
                double start = pad.FirstDepartureUT, day = Day(a);
                GridRun drift = Run(launch, target, tof, k => start + k * pad.CadenceSeconds);
                GridRun kept = Run(launch, target, tof, k => start + Math.Round(k * synodic / day) * day);
                GridRun exact = Run(launch, target, tof, k => start + k * synodic);
                double perWindow = pad.CadenceSeconds - synodic;
                int firstMoved = Enumerable.Range(0, DriftWindows)
                    .First(k => Math.Abs(k * pad.CadenceSeconds - Math.Round(k * synodic / day) * day) > 1.0);
                Assert.InRange(firstMoved, 2, 4); // inside the first five windows
                Assert.Equal(0, drift.Faithful + kept.Faithful + exact.Faithful);
                sb.AppendLine(string.Format(IC,
                    "{0}->{1}: window every {2:F2} y, drift {3:F0} s per window; phase off at 10/50/100: {4:F1}/{5:F1}/{6:F1} deg; tof {7:F0} d",
                    a, b, synodic / 9203545.0, perWindow, 360.0 * 10 * perWindow / synodic,
                    360.0 * 50 * perWindow / synodic, 360.0 * 100 * perWindow / synodic, tof / 21600.0));
                foreach (var g in new[] { ("aligned", drift), ("kept", kept), ("exact", exact) })
                    sb.AppendLine(string.Format(IC,
                        "   {0,-8} leave/arrive m/s w0={1:F0}/{2:F0} w10={3:F0}/{4:F0} w50={5:F0}/{6:F0} w100={7:F0}/{8:F0}; range w0-10 {9} / {10}, w11-50 {11} / {12}, w51-100 {13} / {14};"
                        + " other tof {15} (first w{16}), faithful {17} (first w{18})",
                        g.Item1, g.Item2.Go[0], g.Item2.Come[0], g.Item2.Go[10], g.Item2.Come[10],
                        g.Item2.Go[50], g.Item2.Come[50], g.Item2.Go[100], g.Item2.Come[100],
                        Range(g.Item2.Go, 0, 10), Range(g.Item2.Come, 0, 10), Range(g.Item2.Go, 11, 50),
                        Range(g.Item2.Come, 11, 50), Range(g.Item2.Go, 51, 100), Range(g.Item2.Come, 51, 100),
                        g.Item2.Banded, g.Item2.FirstBanded, g.Item2.Faithful, g.Item2.FirstFaithful));
            }
            output.WriteLine(sb.ToString());
        }
    }
}
