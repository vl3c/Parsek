using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using Parsek.Reaim;
using Xunit;
using Xunit.Abstractions;
using Planet = Parsek.Tests.OrbitArrivalTurnFixtureTests.Planet;
using Conic = Parsek.BallisticExtrapolator.TwoBodyOrbit;

namespace Parsek.Tests
{
    [Collection("Sequential")]
    public class ReaimTwoArcTripTests : IDisposable
    {
        private const double Mu = OrbitArrivalTurnFixtureTests.SunMu;
        private static readonly CultureInfo IC = CultureInfo.InvariantCulture;
        private readonly ITestOutputHelper output;

        public ReaimTwoArcTripTests(ITestOutputHelper output)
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

        private sealed class Trip
        {
            internal string Name;
            internal Planet K, T;
            internal double ExitUT, BurnUT, ArriveUT, SpanStart, SpanEnd;
            internal Vector3d ExitPos, ExitVel, EntryPos, EntryVel;
            internal Vector3d BurnPosRec, VelBefore, VelAfter;
            internal List<KeyValuePair<double, Vector3d>> Kicks = new List<KeyValuePair<double, Vector3d>>();
        }

        private static double Ang(Vector3d a, Vector3d b)
            => Math.Atan2(Vector3d.Cross(a, b).magnitude, Vector3d.Dot(a, b)) * 180.0 / Math.PI;

        private static double Brg(Vector3d v) { OrbitArrivalTurn.TryBearing(v, out double b, out _); return b; }

        private static void State(OrbitSegment s, double mu, double ut, out Vector3d r, out Vector3d v)
        {
            Assert.True(Conic.TryCreateFromSegmentStoredFrame(s, mu, out var o));
            o.GetStateAtUT(ut, out Vector3d p, out Vector3d q);
            r = p.xzy; v = q.xzy;
        }

        private static void Fly(ref Vector3d r, ref Vector3d v, double from, double to)
        {
            Assert.True(Conic.TryCreate(r.xzy, v.xzy, Mu, from, out var o));
            o.GetStateAtUT(to, out Vector3d p, out Vector3d q);
            r = p.xzy; v = q.xzy;
        }

        private Trip FromFixture(string fx)
        {
            var bodies = new OrbitArrivalTurnFixtureTests.RotatingStockBodies(true);
            OptimizerRepeatPassSweepTests.Reset();
            OptimizerRepeatPassSweepTests.LoadFixture(Path.Combine(FixtureCorpus.HarnessSavesRoot(), fx));
            List<Recording> all = RecordingStore.CommittedRecordings.ToList();
            Recording rec = all.First(r => r.OrbitSegments != null && r.OrbitSegments.Any(s => s.bodyName == "Sun" && !s.isPredicted));
            var segs = rec.OrbitSegments.Where(s => !s.isPredicted).OrderBy(s => s.startUT).ToList();
            int first = segs.FindIndex(s => s.bodyName == "Sun");
            int arr = segs.FindIndex(first, s => s.bodyName != "Sun");
            int run = arr - 1;
            while (run > first && Math.Abs(segs[run - 1].semiMajorAxis / segs[arr - 1].semiMajorAxis - 1.0) <= 0.05) run--;
            var t = new Trip
            {
                Name = fx, K = OrbitArrivalTurnFixtureTests.Body(segs[first - 1].bodyName), T = OrbitArrivalTurnFixtureTests.Body(segs[arr].bodyName),
                ExitUT = segs[first].startUT, BurnUT = segs[run].startUT, ArriveUT = segs[arr].startUT,
                SpanStart = all.Where(r => !r.IsDebris && r.TreeId == rec.TreeId).Min(r => r.StartUT), SpanEnd = all.Where(r => !r.IsDebris && r.TreeId == rec.TreeId).Max(r => r.EndUT),
            };
            State(segs[first - 1], t.K.Mu, t.ExitUT, out t.ExitPos, out t.ExitVel);
            State(segs[arr], t.T.Mu, t.ArriveUT, out t.EntryPos, out t.EntryVel);
            for (int i = first + 1; i < run; i++)
            {
                if (TrajectoryMath.AreOrbitSegmentsEquivalentForMapDisplay(segs[i - 1], segs[i])) continue;
                State(segs[i - 1], Mu, segs[i].startUT, out _, out Vector3d a);
                State(segs[i], Mu, segs[i].startUT, out _, out Vector3d b);
                t.Kicks.Add(new KeyValuePair<double, Vector3d>(segs[i].startUT, b - a));
            }
            State(segs[run - 1], Mu, t.BurnUT, out Vector3d rp, out t.VelBefore);
            State(segs[run], Mu, t.BurnUT, out t.BurnPosRec, out t.VelAfter);
            // How well the stock planets carry the recording: the exit, the burn point, the entry.
            t.K.State(t.ExitUT, out Vector3d rk, out Vector3d vk);
            State(segs[first], Mu, t.ExitUT, out Vector3d r0, out Vector3d v0);
            State(segs[arr - 1], Mu, t.ArriveUT, out Vector3d r1, out _);
            output.WriteLine(string.Format(IC, "{0}: exit gap {1:F0} m vel {2:F3} m/s; burn gap {3:F0} km; entry gap {4:F0} m; exit speed {5:F0}; burn dv {6:F0} m/s turn {7:F1} deg; waits {8:F3} rev; kicks {9}",
                fx, (rk + t.ExitPos - r0).magnitude, (vk + t.ExitVel - v0).magnitude, (rp - t.BurnPosRec).magnitude / 1000,
                (t.T.Pos(t.ArriveUT) + t.EntryPos - r1).magnitude, t.ExitVel.magnitude, (t.VelAfter - t.VelBefore).magnitude,
                Ang(t.VelBefore, t.VelAfter), (t.BurnUT - t.ExitUT) / segsPeriod(segs[run - 1]), t.Kicks.Count));
            return t;
        }

        private static double segsPeriod(OrbitSegment s) => 2 * Math.PI * Math.Sqrt(s.semiMajorAxis * s.semiMajorAxis * s.semiMajorAxis / Mu);

        private sealed class Win
        {
            internal string Fail;
            internal double PsiD, PsiA, Dv, Turn, DvGap, ArriveBend, ArriveLat, Inc, MissM, MinIn = 1, Ecc;
        }

        // The recorded first leg turned with the launch planet, then one solved arc from the burn.
        private static Win Solve(Trip t, double burnLive, double extraPsi = 0.0, double cut = 0.0)
        {
            var w = new Win();
            double exitLive = burnLive - (t.BurnUT - t.ExitUT) + cut;
            t.K.State(t.ExitUT, out _, out Vector3d vkRec);
            t.K.State(exitLive, out Vector3d rk, out Vector3d vk);
            w.PsiD = OrbitArrivalTurn.Wrap180(Brg(vk) - Brg(vkRec) + extraPsi);
            Vector3d r = rk + OrbitArrivalTurn.RotateAboutPole(t.ExitPos, w.PsiD), v = vk + OrbitArrivalTurn.RotateAboutPole(t.ExitVel, w.PsiD);
            double now = exitLive;
            foreach (var k in t.Kicks)
            {
                double at = burnLive - (t.BurnUT - k.Key);
                Fly(ref r, ref v, now, at); now = at;
                v += OrbitArrivalTurn.RotateAboutPole(k.Value, w.PsiD);
            }
            Fly(ref r, ref v, now, burnLive);
            double tof = t.ArriveUT - t.BurnUT, arr = burnLive + tof;
            t.T.State(arr, out Vector3d rT, out Vector3d vT);
            Vector3d normal = Vector3d.Cross(r, v);
            if (!UvLambert.Solve(Mu, r, rT, tof, true, normal, out Vector3d v1, out Vector3d v2)) { w.Fail = "centre"; return w; }
            double entryB = Brg(t.EntryVel);
            double psi = OrbitArrivalTurn.Wrap180(Brg(v2 - vT) - entryB);
            Vector3d r2 = rT;
            for (int p = 0; p < 4; p++)
            {
                w.PsiA = psi;
                r2 = rT + OrbitArrivalTurn.RotateAboutPole(t.EntryPos, psi);
                if (!UvLambert.Solve(Mu, r, r2, tof, true, normal, out v1, out v2)) { w.Fail = "shell"; return w; }
                psi = OrbitArrivalTurn.Wrap180(Brg(v2 - vT) - entryB);
            }
            Vector3d dvRec = OrbitArrivalTurn.RotateAboutPole(t.VelAfter - t.VelBefore, w.PsiD);
            w.Dv = (v1 - v).magnitude; w.Turn = Ang(v, v1); w.DvGap = (v1 - v - dvRec).magnitude;
            w.ArriveBend = Ang(v2 - vT, OrbitArrivalTurn.RotateAboutPole(t.EntryVel, w.PsiA));
            w.ArriveLat = OrbitArrivalTurn.LatitudeGap(v2 - vT, t.EntryVel);
            if (!Conic.TryCreate(r.xzy, v1.xzy, Mu, burnLive, out var arc)) { w.Fail = "arc"; return w; }
            w.Inc = arc.Inclination * 180 / Math.PI; w.Ecc = arc.Eccentricity;
            w.MissM = (arc.GetPositionAtUT(arr).xzy - r2).magnitude;
            if (!(Vector3d.Dot(OrbitArrivalTurn.RotateAboutPole(t.EntryPos, w.PsiA), v2 - vT) < 0)) w.Fail = "not-inbound";
            for (int i = 0; i < 60; i++)
            {
                double at = arr - 0.2 * tof * (60 - i) / 60.0;
                w.MinIn = Math.Min(w.MinIn, (arc.GetPositionAtUT(at).xzy - t.T.Pos(at)).magnitude / t.EntryPos.magnitude);
            }
            return w;
        }

        // Today's kind of solve over the whole Sun coast: one arc from the exit to the entry, no burn.
        private static OrbitDepartureTurn.Result OneArc(Trip t, double burnLive, TransferFoldPolicy fold)
        {
            double exitLive = burnLive - (t.BurnUT - t.ExitUT), tof = t.ArriveUT - t.ExitUT;
            t.K.State(exitLive, out Vector3d rk, out Vector3d vk);
            t.T.State(exitLive + tof, out Vector3d rT, out Vector3d vT);
            return OrbitDepartureTurn.SolveJoint(new OrbitDepartureTurn.Inputs
            {
                Mu = Mu, LaunchPos = rk, LaunchVel = vk, TargetPos = rT, TargetVel = vT, DepartureUT = exitLive, TofSeconds = tof,
                Prograde = true, ExitPos = t.ExitPos, ExitVel = t.ExitVel, EntryPos = t.EntryPos, EntryVel = t.EntryVel, TurnArrival = true,
                ArrivalMayTurn = true, TargetSoi = t.T.Soi, Fold = fold, LaunchPositionAtUT = t.K.Pos, TargetPositionAtUT = t.T.Pos,
                Solver = UvLambertTransferSolver.Default,
            });
        }

        private static double Cadence(Trip t, out double synodic, out double d0)
        {
            var s = ReaimWindowPlanner.Plan(t.K.Period, t.T.Period, t.BurnUT, t.ArriveUT - t.BurnUT, t.SpanStart, t.SpanEnd, t.SpanEnd);
            Assert.True(s.Valid);
            synodic = s.SynodicPeriodSeconds; d0 = s.FirstDepartureUT;
            return s.CadenceSeconds;
        }

        private void Report(Trip t, bool oneArc = true)
        {
            double cad = Cadence(t, out double syn, out double d0);
            output.WriteLine(string.Format(IC, "== {0} {1}->{2} span {3:F0} d synodic {4:F0} d cadence {5:F0} x", t.Name, t.K.Name, t.T.Name, (t.SpanEnd - t.SpanStart) / 21600, syn / 21600, cad / syn));
            for (int k = 0; k <= 10; k++)
            {
                double b = d0 + k * cad;
                Win w = Solve(t, b);
                string line = string.Format(IC, "w{0}: {1} psiD {2:F1} burn dv {3:F0} turn {4:F2} dvGap {5:F0} | arrive bend {6:F1} lat {7:F1} psiA {8:F1} miss {9:F0} m minIn {10:F3} inc {11:F1} e {12:F3}",
                    k, w.Fail ?? "ok", w.PsiD, w.Dv, w.Turn, w.DvGap, w.ArriveBend, w.ArriveLat, w.PsiA, w.MissM, w.MinIn, w.Inc, w.Ecc);
                Win best = w; double at = 0;
                for (double x = -30; x <= 30; x += 0.5) { Win c = Solve(t, b, x); if (c.Fail == null && c.DvGap < best.DvGap) { best = c; at = x; } }
                line += string.Format(IC, " | best psi {0:F1}: dv {1:F0} turn {2:F2} gap {3:F0} bend {4:F1}", at, best.Dv, best.Turn, best.DvGap, best.ArriveBend);
                if (oneArc)
                {
                    OrbitDepartureTurn.Result o = OneArc(t, b, TransferFoldPolicy.WhereSmaller);
                    t.K.State(b - (t.BurnUT - t.ExitUT), out _, out Vector3d vk);
                    line += string.Format(IC, " | one arc {0}{1} exit {2:F0} m/s (rec {3:F0}) bend {4:F1} mid {5:F1} arr {6:F1}", o.Turned ? "ok" : o.Reason, o.Folded ? " fold" : "", (o.V1 - vk).magnitude, t.ExitVel.magnitude, o.ResidualDeg, o.MidDeg, o.ArriveDeg);
                }
                output.WriteLine(line);
            }
        }


        // The same through the product's shell solve: the arc after the burn may fold.
        private static string Shell(Trip t, double burnLive, TransferFoldPolicy fold, out double worst, out double turn, out OrbitArrivalTurn.ShellResult s, double extraPsi = 0.0, double cut = 0.0)
        {
            double exitLive = burnLive - (t.BurnUT - t.ExitUT) + cut;
            t.K.State(t.ExitUT, out _, out Vector3d vkRec);
            t.K.State(exitLive, out Vector3d rk, out Vector3d vk);
            double psi = OrbitArrivalTurn.Wrap180(Brg(vk) - Brg(vkRec) + extraPsi);
            Vector3d r = rk + OrbitArrivalTurn.RotateAboutPole(t.ExitPos, psi), v = vk + OrbitArrivalTurn.RotateAboutPole(t.ExitVel, psi);
            double now = exitLive;
            foreach (var k in t.Kicks)
            {
                double at = burnLive - (t.BurnUT - k.Key);
                Fly(ref r, ref v, now, at); now = at;
                v += OrbitArrivalTurn.RotateAboutPole(k.Value, psi);
            }
            Fly(ref r, ref v, now, burnLive);
            double tof = t.ArriveUT - t.BurnUT;
            t.T.State(burnLive + tof, out Vector3d rT, out Vector3d vT);
            s = OrbitArrivalTurn.SolveShell(new OrbitArrivalTurn.ShellInputs
            {
                Mu = Mu, R1 = r, LaunchVelocity = v, DepartureUT = burnLive, TofSeconds = tof, Prograde = true, TargetPos = rT, TargetVel = vT,
                LaunchIncDeg = t.K.IncDeg, TargetIncDeg = t.T.IncDeg, EntryPos = t.EntryPos, EntryVel = t.EntryVel, TargetPositionAtUT = t.T.Pos,
                Solver = UvLambertTransferSolver.Default, Fold = fold,
            });
            turn = Ang(v, s.V1);
            double bend = s.Turned ? Ang(s.V2 - vT, OrbitArrivalTurn.RotateAboutPole(t.EntryVel, s.PsiDeg)) : double.NaN;
            worst = Math.Max(Math.Max(turn - Ang(t.VelBefore, t.VelAfter), s.MidDeg), bend);
            return string.Format(IC, "{0}{1} dv {2:F0} turn {3:F2} mid {4:F1} arrive {5:F1} gap {6:F0} m psiD {7:F1}", s.Turned ? "ok" : "NO " + s.Reason, s.Folded ? " fold" : " one", (s.V1 - v).magnitude, turn, s.MidDeg, bend, s.EndpointGapMeters, psi);
        }

        private string Summary(Trip t, double d0, double cad, double cut = 0.0)
        {
            var turns = new List<double>(); var mids = new List<double>(); var arrs = new List<double>(); var dvs = new List<double>(); int no = 0, folds = 0; var why = new List<string>();
            for (int k = 0; k <= 10; k++)
            {
                Shell(t, d0 + k * cad, TransferFoldPolicy.WhereSmaller, out _, out double turn, out OrbitArrivalTurn.ShellResult s, 0.0, cut);
                why.Add(s.PlaneReason + (s.Turned ? "" : "/" + s.Reason));
                if (!s.Turned) { no++; continue; }
                Win w = Solve(t, d0 + k * cad, 0.0, cut);
                if (s.Folded) folds++;
                turns.Add(turn); mids.Add(s.MidDeg); arrs.Add(s.ArriveDeg); dvs.Add(s.Folded ? double.NaN : w.Dv);
            }
            Func<List<double>, string> f = a => a.Count == 0 ? "-" : a.OrderBy(x => x).ElementAt(a.Count / 2).ToString("F1", IC) + " / " + a.Max().ToString("F1", IC);
            return string.Format(IC, "refused {0} folded {1} | recorded burn {2:F0} m/s {3:F1} deg | burn turn {4} | mid {5} | arrive {6} | {7}", no, folds, (t.VelAfter - t.VelBefore).magnitude, Ang(t.VelBefore, t.VelAfter), f(turns), f(mids), f(arrs), string.Join(" ", why.GroupBy(x => x).Select(g => g.Key + "=" + g.Count())));
        }

        [Theory]
        [InlineData("duna3-landing-stock")]
        [InlineData("moho2-landing-stock")]
        [InlineData("kerbin-return-recorded")]
        [InlineData("duna-park-recorded")]
        public void Fixtures(string fx)
        {
            Trip t = FromFixture(fx);
            Report(t);
            double cad = Cadence(t, out double syn, out double d0);
            for (int k = 0; k <= 10; k++)
                output.WriteLine("shell w" + k + ": " + Shell(t, d0 + k * cad, TransferFoldPolicy.Never, out _, out _, out _) + " || " + Shell(t, d0 + k * cad, TransferFoldPolicy.WhereSmaller, out _, out _, out _));
            output.WriteLine("KEPT " + fx + " " + Summary(t, d0, cad));
            // Whole revolutions of the stay left out, each window moved so the planets still stand as recorded at the burn.
            State0(t, out double park);
            int revs = (int)Math.Floor((t.BurnUT - t.ExitUT) / park);
            for (int n = 1; n <= revs; n++)
            {
                double nK = 2 * Math.PI / t.K.Period, nT = 2 * Math.PI / t.T.Period;
                double x = ((nK * n * park) % (2 * Math.PI)) / (nT - nK);
                double m = 2 * Math.PI / Math.Abs(nT - nK);
                x = ((x % m) + m) % m;
                double cad2 = Math.Ceiling((t.SpanEnd - t.SpanStart - n * park) / syn) * syn;
                output.WriteLine(string.Format(IC, "CUT {0} rev (keeps {1:F2}) window moved {2:F0} d cadence {3:F0} x: {4}", n, (t.BurnUT - t.ExitUT) / park - n, x / 21600, cad2 / syn, Summary(t, d0 + x, cad2, n * park)));
            }
        }

        private static void State0(Trip t, out double period)
        {
            t.K.State(t.ExitUT, out Vector3d r, out Vector3d v);
            r += t.ExitPos; v += t.ExitVel;
            Assert.True(Conic.TryCreate(r.xzy, v.xzy, Mu, 0, out var o));
            period = o.Period;
        }

        // ---- synthetic flights ----

        private static void BestDay(Planet k, Planet t, double tof, bool fast, out double dep)
        {
            double syn = 1.0 / Math.Abs(1.0 / k.Period - 1.0 / t.Period), best = double.PositiveInfinity; dep = 0;
            for (int n = 0; n < 1500; n++)
            {
                double d = syn * n / 1500;
                k.State(d, out Vector3d r1, out Vector3d vk); t.State(d + tof, out Vector3d r2, out Vector3d vt);
                if (!UvLambert.Solve(Mu, r1, r2, tof, true, Vector3d.Cross(r1, vk), out Vector3d v1, out Vector3d v2)) continue;
                double c = (v1 - vk).magnitude + (v2 - vt).magnitude;
                if (c < best) { best = c; dep = d; }
            }
        }

        private static double Hohmann(Planet k, Planet t)
        {
            double a = 0.5 * (k.Orbit.SemiMajorAxis + t.Orbit.SemiMajorAxis);
            return Math.PI * Math.Sqrt(a * a * a / Mu);
        }

        private static double Sma(Vector3d r, Vector3d v) => 1.0 / (2.0 / r.magnitude - v.sqrMagnitude / Mu);

        // A transfer flown on a first arc that would miss, put right by a burn at the given fraction of the flight.
        private static Trip Corrected(string from, string to, double fraction, double aim, double tofScale = 1.0)
        {
            Planet k = OrbitArrivalTurnFixtureTests.Body(from), t = OrbitArrivalTurnFixtureTests.Body(to);
            double tof = Hohmann(k, t) * tofScale; BestDay(k, t, tof, false, out double dep);
            k.State(dep, out Vector3d rk, out Vector3d vk); t.State(dep + tof, out Vector3d rt, out Vector3d vt);
            // The first arc in the launch plane, aimed to reach a radius off by the factor.
            Vector3d n = Vector3d.Cross(rk, vk).normalized;
            Vector3d flat = rt - n * Vector3d.Dot(rt, n);
            Vector3d exit = Vector3d.zero, v = Vector3d.zero;
            for (int p = 0; p < 4; p++)
            {
                Assert.True(UvLambert.Solve(Mu, rk + exit, flat * aim, tof, true, n, out v, out _));
                exit = (v - vk).normalized * k.Soi;
            }
            var trip = new Trip { Name = string.Format(IC, "burn at {0:F2} aim {1:F2}", fraction, aim), K = k, T = t, ExitUT = dep, BurnUT = dep + fraction * tof, ArriveUT = dep + tof, SpanStart = dep - 1e5, SpanEnd = dep + tof + 1e5, ExitPos = exit, ExitVel = v - vk };
            Finish(trip);
            return trip;
        }

        private static void Finish(Trip t)
        {
            t.K.State(t.ExitUT, out Vector3d r, out Vector3d v);
            r += t.ExitPos; v += t.ExitVel;
            Fly(ref r, ref v, t.ExitUT, t.BurnUT);
            t.T.State(t.ArriveUT, out Vector3d rT, out Vector3d vT);
            Vector3d entry = Vector3d.zero, v1 = Vector3d.zero, v2 = Vector3d.zero;
            for (int p = 0; p < 6; p++)
            {
                Assert.True(UvLambert.Solve(Mu, r, rT + entry, t.ArriveUT - t.BurnUT, true, Vector3d.Cross(r, v), out v1, out v2));
                entry = (vT - v2).normalized * t.T.Soi;
            }
            t.EntryPos = entry; t.EntryVel = v2 - vT; t.VelBefore = v; t.VelAfter = v1;
        }

        // Burns of a size a player makes: the first arc misses by just enough that the burn moves the Sun orbit's
        // size by six percent. Kept first leg against one arc over the whole trip.
        [Fact]
        public void SixPercentBurns()
        {
            foreach (var pair in new[] { new[] { "Kerbin", "Duna" }, new[] { "Kerbin", "Eve" }, new[] { "Kerbin", "Moho" }, new[] { "Kerbin", "Dres" }, new[] { "Kerbin", "Jool" }, new[] { "Jool", "Kerbin" }, new[] { "Duna", "Kerbin" } })
                foreach (double f in new[] { 0.1, 0.3, 0.5, 0.7, 0.8, 0.9 })
                {
                    Trip best = null; double gap = 9, da = 0;
                    for (double aim = 0.70; aim <= 1.35; aim += 0.005)
                    {
                        if (Math.Abs(aim - 1.0) < 0.004) continue;
                        Trip t; try { t = Corrected(pair[0], pair[1], f, aim); } catch (Xunit.Sdk.XunitException) { continue; }
                        t.T.State(t.ArriveUT, out Vector3d rT, out Vector3d vT);
                        t.K.State(t.ExitUT, out Vector3d rk, out Vector3d vk);
                        double d = Math.Abs(Sma(rk + t.ExitPos, vk + t.ExitVel) / Sma(rT + t.EntryPos, vT + t.EntryVel) - 1);
                        if (d < 0.05 || (t.VelAfter - t.VelBefore).magnitude > 6000) continue;
                        double score = Math.Abs(d - 0.06) + (t.VelAfter - t.VelBefore).magnitude / 1e5;
                        if (score < gap) { gap = score; best = t; da = d; }
                    }
                    if (best == null) { output.WriteLine(pair[0] + "->" + pair[1] + " " + f + " none"); continue; }
                    double cad = Cadence(best, out _, out double d0);
                    var bends = new List<double>(); int no = 0;
                    for (int k = 0; k <= 10; k++)
                    {
                        OrbitDepartureTurn.Result o = OneArc(best, d0 + k * cad, TransferFoldPolicy.WhereSmaller);
                        if (!o.Turned || !o.ArrivalTurned) { no++; continue; }
                        bends.Add(Math.Max(Math.Max(o.ResidualDeg, o.MidDeg), o.ArriveDeg));
                    }
                    output.WriteLine(string.Format(IC, "SIX {0}->{1} at {2:F1} {3} da {4:F1}%: {5} || whole trip one solve: refused {6}, largest bend {7:F1} / {8:F1}", pair[0], pair[1], f, best.Name, 100 * da, Summary(best, d0, cad),
                        no, bends.OrderBy(x => x).ElementAtOrDefault(bends.Count / 2), bends.DefaultIfEmpty(double.NaN).Max()));
                }
        }

        [Fact]
        public void MidCourseBurns()
        {
            foreach (var pair in new[] { new[] { "Kerbin", "Duna" }, new[] { "Kerbin", "Eve" }, new[] { "Kerbin", "Moho" }, new[] { "Kerbin", "Dres" }, new[] { "Kerbin", "Jool" }, new[] { "Kerbin", "Eeloo" }, new[] { "Jool", "Kerbin" }, new[] { "Duna", "Kerbin" } })
                foreach (double aim in new[] { 0.85, 1.15 })
                    foreach (double f in new[] { 0.05, 0.2, 0.4, 0.6, 0.8, 0.9, 0.97 })
                    {
                        Trip t = Corrected(pair[0], pair[1], f, aim);
                        t.K.State(t.ExitUT, out Vector3d rk, out Vector3d vk);
                        double a1 = Sma(rk + t.ExitPos, vk + t.ExitVel);
                        t.T.State(t.ArriveUT, out Vector3d rT, out Vector3d vT);
                        double a2 = Sma(rT + t.EntryPos, vT + t.EntryVel);
                        double cad = Cadence(t, out _, out double d0);
                        output.WriteLine(string.Format(IC, "{0}->{1} {2} da {3:F1}% : {4}", pair[0], pair[1], t.Name, 100 * Math.Abs(a1 / a2 - 1), Summary(t, d0, cad)));
                    }
        }

        // The transfer of N whole turns and a part, by one unknown: the period P whose single-turn answer
        // over the rest of the time (total - N P) has that same period.
        private static bool Multi(Vector3d r1, Vector3d r2, double total, int turns, Vector3d n, double near, out Vector3d v1, out Vector3d v2)
        {
            v1 = v2 = Vector3d.zero;
            Func<double, double> f = P =>
            {
                if (!UvLambert.Solve(Mu, r1, r2, total - turns * P, true, n, out Vector3d a, out _)) return double.NaN;
                double s = Sma(r1, a);
                return s > 0 ? 2 * Math.PI * Math.Sqrt(s * s * s / Mu) - P : double.PositiveInfinity;
            };
            double bestGap = double.PositiveInfinity, root = double.NaN, prev = double.NaN, prevP = 0, max = total / turns;
            for (int i = 1; i < 600; i++)
            {
                double P = max * i / 600, y = f(P);
                if (!double.IsNaN(prev) && !double.IsNaN(y) && !double.IsInfinity(prev) && !double.IsInfinity(y) && prev * y <= 0)
                {
                    double lo = prevP, hi = P, yl = prev;
                    for (int q = 0; q < 80; q++) { double m = 0.5 * (lo + hi), ym = f(m); if (yl * ym <= 0) hi = m; else { lo = m; yl = ym; } }
                    if (Math.Abs(lo - near) < bestGap) { bestGap = Math.Abs(lo - near); root = lo; }
                }
                prev = y; prevP = P;
            }
            return !double.IsNaN(root) && UvLambert.Solve(Mu, r1, r2, total - turns * root, true, n, out v1, out v2);
        }

        [Fact]
        public void LongTransfers()
        {
            foreach (var pair in new[] { new[] { "Kerbin", "Duna" }, new[] { "Kerbin", "Eve" }, new[] { "Kerbin", "Moho" }, new[] { "Kerbin", "Dres" } })
                foreach (int turns in new[] { 1, 2, 3 })
                {
                    Planet k = OrbitArrivalTurnFixtureTests.Body(pair[0]), t = OrbitArrivalTurnFixtureTests.Body(pair[1]);
                    double hoh = Hohmann(k, t), P0 = 2.0 * hoh, best = double.PositiveInfinity;
                    double syn = 1.0 / Math.Abs(1.0 / k.Period - 1.0 / t.Period);
                    double total = turns * P0 * 1.04 + 0.62 * P0 ;
                    Vector3d bv1 = Vector3d.zero, bv2 = Vector3d.zero; double dep = double.NaN;
                    for (int i = 0; i < 40; i++)
                    {
                        double d = syn * i / 40;
                        k.State(d, out Vector3d r1, out Vector3d vk); t.State(d + total, out Vector3d r2, out Vector3d vt);
                        if (!Multi(r1, r2, total, turns, Vector3d.Cross(r1, vk), P0, out Vector3d v1, out Vector3d v2)) continue;
                        double c = (v1 - vk).magnitude + (v2 - vt).magnitude;
                        if (c < best) { best = c; dep = d; bv1 = v1; bv2 = v2; }
                    }
                    if (double.IsNaN(dep)) { output.WriteLine(pair[1] + " " + turns + ": none"); continue; }
                    // On the shells.
                    k.State(dep, out Vector3d rk, out Vector3d vK); t.State(dep + total, out Vector3d rT, out Vector3d vT);
                    Vector3d exit = Vector3d.zero, entry = Vector3d.zero;
                    double near = P0;
                    for (int p = 0; p < 4; p++)
                    {
                        exit = (bv1 - vK).normalized * k.Soi; entry = (vT - bv2).normalized * t.Soi;
                        near = 2 * Math.PI * Math.Sqrt(Math.Pow(Sma(rk + exit, bv1), 3) / Mu);
                        if (!Multi(rk + exit, rT + entry, total, turns, Vector3d.Cross(rk, vK), near, out Vector3d nv1, out Vector3d nv2)) { near = double.NaN; break; }
                        bv1 = nv1; bv2 = nv2;
                    }
                    if (double.IsNaN(near)) { output.WriteLine(pair[1] + " " + turns + ": no shell answer"); continue; }
                    double P = 2 * Math.PI * Math.Sqrt(Math.Pow(Sma(rk + exit, bv1), 3) / Mu);
                    var trip = new Trip { Name = turns + " turns", K = k, T = t, ExitUT = dep, BurnUT = dep + turns * P, ArriveUT = dep + total, SpanStart = dep - 1e5, SpanEnd = dep + total + 1e5, ExitPos = exit, ExitVel = bv1 - vK };
                    Finish(trip);
                    double cad = Cadence(trip, out double s2, out double d0);
                    output.WriteLine(string.Format(IC, "{0}->{1} {2} revs {3:F2} exit {4:F0} m/s cadence {5:F0} x KEPT: {6}", pair[0], pair[1], trip.Name, total / P, trip.ExitVel.magnitude, cad / s2, Summary(trip, d0, cad)));
                    // One multi-turn arc instead.
                    int none = 0; var bo = new List<double>(); var bi = new List<double>(); var sp = new List<double>();
                    for (int w = 0; w <= 10; w++)
                    {
                        double dw = d0 + w * cad - turns * P;
                        k.State(dw, out Vector3d a, out Vector3d va); t.State(dw + total, out Vector3d b, out Vector3d vb);
                        Vector3d x = Vector3d.zero, e = Vector3d.zero, u1 = va, u2 = vb; bool ok = true;
                        for (int p = 0; p < 4 && ok; p++)
                        {
                            ok = Multi(a + x, b + e, total, turns, Vector3d.Cross(a, va), P, out u1, out u2);
                            if (!ok) break;
                            x = OrbitArrivalTurn.RotateAboutPole(trip.ExitPos, Brg(u1 - va) - Brg(trip.ExitVel));
                            e = OrbitArrivalTurn.RotateAboutPole(trip.EntryPos, Brg(u2 - vb) - Brg(trip.EntryVel));
                        }
                        if (!ok) { none++; continue; }
                        bo.Add(OrbitArrivalTurn.LatitudeGap(u1 - va, trip.ExitVel)); bi.Add(OrbitArrivalTurn.LatitudeGap(u2 - vb, trip.EntryVel)); sp.Add((u1 - va).magnitude);
                    }
                    output.WriteLine(string.Format(IC, "      ONE ARC: no answer {0}; exit bend max {1:F1}, arrive bend max {2:F1}, exit speed {3:F0} to {4:F0}", none, bo.DefaultIfEmpty(double.NaN).Max(), bi.DefaultIfEmpty(double.NaN).Max(), sp.DefaultIfEmpty(double.NaN).Min(), sp.DefaultIfEmpty(double.NaN).Max()));
                }
        }

        // A flight that starts in orbit round the Sun has no launch planet to follow. Two ways to loop it:
        // the whole flight turned with the target planet at any launch time, or as recorded once a target year.
        [Theory]
        [InlineData("Dres", 15.5e9, 0.03, 0.0, 14.0)]
        [InlineData("Dres", 15.5e9, 0.03, 0.05, 15.0)]
        [InlineData("Duna", 15.5e9, 0.03, 0.0, 3.0)]
        [InlineData("Moho", 11.5e9, 0.03, 0.0, 30.0)]
        public void SunStart(string to, double a, double e, double tilt, double limit)
        {
            Planet t = OrbitArrivalTurnFixtureTests.Body(to);
            Vector3d r0 = new Vector3d(a * (1 - e), 0, 0);
            Vector3d v0 = new Vector3d(0, 0, 1) * Math.Sqrt(Mu * (1 + e) / (a * (1 - e)));
            v0 = new Vector3d(0, Math.Sin(tilt), Math.Cos(tilt)) * v0.magnitude;
            double tof = Math.PI * Math.Sqrt(Math.Pow(0.5 * (a + t.Orbit.SemiMajorAxis), 3) / Mu), best = double.PositiveInfinity;
            Vector3d r = r0, before = v0, after = v0, entryPos = r0, entryVel = v0; double burn = 0;
            for (int i = 0; i < 400; i++)
            {
                double at = i * t.Period / 400;
                Vector3d p = r0, v = v0; Fly(ref p, ref v, 0, at);
                t.State(at + tof, out Vector3d q, out Vector3d vq);
                if (!UvLambert.Solve(Mu, p, q, tof, true, Vector3d.Cross(p, v), out Vector3d a1, out Vector3d a2)) continue;
                Vector3d entry = (vq - a2).normalized * t.Soi;
                if (!UvLambert.Solve(Mu, p, q + entry, tof, true, Vector3d.Cross(p, v), out a1, out a2)) continue;
                double c = (a1 - v).magnitude + (a2 - vq).magnitude;
                if (c < best) { best = c; burn = at; r = p; before = v; after = a1; entryPos = entry; entryVel = a2 - vq; }
            }
            t.State(burn + tof, out Vector3d rRec, out Vector3d vRec);
            t.State(burn + tof + t.Period, out Vector3d rNext, out _);
            Assert.True((rNext - rRec).magnitude < 1000, "a target year brings the planet back");
            var turns = new List<double>(); var arr = new List<double>(); var mid = new List<double>(); int no = 0;
            for (int k = 0; k <= 10; k++)
            {
                double at = burn + (k + 1) * 997 * 21600.0;
                t.State(at + tof, out Vector3d rT, out Vector3d vT);
                double psi = OrbitArrivalTurn.Wrap180(Brg(rT) - Brg(rRec));
                Vector3d v = OrbitArrivalTurn.RotateAboutPole(before, psi);
                var s = OrbitArrivalTurn.SolveShell(new OrbitArrivalTurn.ShellInputs
                {
                    Mu = Mu, R1 = OrbitArrivalTurn.RotateAboutPole(r, psi), LaunchVelocity = v, DepartureUT = at, TofSeconds = tof, Prograde = true, TargetPos = rT, TargetVel = vT,
                    LaunchIncDeg = tilt * 180 / Math.PI, TargetIncDeg = t.IncDeg, EntryPos = entryPos, EntryVel = entryVel, TargetPositionAtUT = t.Pos,
                    Solver = UvLambertTransferSolver.Default, Fold = TransferFoldPolicy.WhereSmaller,
                });
                if (!s.Turned) { no++; output.WriteLine("w" + k + " " + s.Reason); continue; }
                turns.Add(Ang(v, s.V1)); mid.Add(s.MidDeg); arr.Add(s.ArriveDeg);
            }
            output.WriteLine(string.Format(IC, "SUN -> {0} tilt {1}: refused {2} recorded burn {3:F0} m/s {4:F1} deg | burn turn {5:F1} mid {6:F1} arrive {7:F1}", to, tilt, no, (after - before).magnitude, Ang(before, after), turns.DefaultIfEmpty().Max(), mid.DefaultIfEmpty().Max(), arr.DefaultIfEmpty().Max()));
        }

        [Fact]
        public void FastTransfers()
        {
            foreach (var pair in new[] { new[] { "Kerbin", "Duna" }, new[] { "Kerbin", "Eve" }, new[] { "Kerbin", "Moho" }, new[] { "Kerbin", "Dres" }, new[] { "Kerbin", "Jool" }, new[] { "Kerbin", "Eeloo" } })
                foreach (double scale in new[] { 0.6, 0.45, 0.3, 0.2 })
                {
                    Trip t = Corrected(pair[0], pair[1], 0.5, 1.0, scale);
                    // The direct flight itself, no burn.
                    Planet k = t.K, g = t.T; double tof = t.ArriveUT - t.ExitUT;
                    double cad = Cadence(t, out _, out _), dep0 = t.ExitUT + cad;
                    k.State(t.ExitUT, out Vector3d r0, out Vector3d v0); g.State(t.ArriveUT, out Vector3d q0, out Vector3d w0);
                    Vector3d x0 = Vector3d.zero, e0 = Vector3d.zero, a1 = v0, a2 = w0;
                    for (int p = 0; p < 5; p++) { Assert.True(UvLambert.Solve(Mu, r0 + x0, q0 + e0, tof, true, Vector3d.Cross(r0, v0), out a1, out a2)); x0 = (a1 - v0).normalized * k.Soi; e0 = (w0 - a2).normalized * g.Soi; }
                    Vector3d xv = a1 - v0, ev = a2 - w0;
                    Assert.True(Conic.TryCreate((r0 + x0).xzy, a1.xzy, Mu, 0, out var rec));
                    double eMin = 9, eMax = 0, outMax = 0, inMax = 0, miss = 0, spMin = 1e9, spMax = 0; int bad = 0, hyper = 0;
                    for (int w = 0; w <= 10; w++)
                    {
                        double d = dep0 + w * cad;
                        k.State(d, out Vector3d a, out Vector3d va); g.State(d + tof, out Vector3d b, out Vector3d vb);
                        Vector3d x = Vector3d.zero, e = Vector3d.zero, u1 = va, u2 = vb; bool ok = true;
                        for (int p = 0; p < 4 && ok; p++)
                        {
                            ok = UvLambert.Solve(Mu, a + x, b + e, tof, true, Vector3d.Cross(a, va), out u1, out u2);
                            if (p == 3 || !ok) break;
                            x = OrbitArrivalTurn.RotateAboutPole(x0, Brg(u1 - va) - Brg(xv)); e = OrbitArrivalTurn.RotateAboutPole(e0, Brg(u2 - vb) - Brg(ev));
                        }
                        if (!ok || !Conic.TryCreate((a + x).xzy, u1.xzy, Mu, 0, out var c)) { bad++; continue; }
                        if (c.Eccentricity >= 1) hyper++;
                        eMin = Math.Min(eMin, c.Eccentricity); eMax = Math.Max(eMax, c.Eccentricity);
                        outMax = Math.Max(outMax, Ang(OrbitArrivalTurn.RotateAboutPole(xv, Brg(u1 - va) - Brg(xv)), u1 - va)); inMax = Math.Max(inMax, Ang(OrbitArrivalTurn.RotateAboutPole(ev, Brg(u2 - vb) - Brg(ev)), u2 - vb));
                        spMin = Math.Min(spMin, (u1 - va).magnitude); spMax = Math.Max(spMax, (u1 - va).magnitude);
                        miss = Math.Max(miss, (c.GetPositionAtUT(tof).xzy - b - e).magnitude);
                    }
                    output.WriteLine(string.Format(IC, "{0}->{1} time x{2} recorded e {3:F2} exit {4:F0} m/s | bad {5} hyperbolic {6}/11 e {7:F2}..{8:F2} exit {9:F0}..{10:F0} bend out {11:F1} in {12:F1} miss {13:F0} m",
                        pair[0], pair[1], scale, rec.Eccentricity, xv.magnitude, bad, hyper, eMin, eMax, spMin, spMax, outMax, inMax, miss));
                }
        }
    }
}
