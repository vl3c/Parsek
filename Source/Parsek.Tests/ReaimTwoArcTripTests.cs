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
    /// <summary>
    /// The measurements behind docs/dev/plans/plan-reaim-two-arc-trips.md, windows 0 to 10: a flight whose Sun
    /// coast holds a big burn, flown as recorded up to that burn and solved after it. No production path does
    /// this yet; the tests drive the product's own shell solve from the burn point.
    /// </summary>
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

        private static double Cadence(Trip t, out double synodic, out double d0)
        {
            var s = ReaimWindowPlanner.Plan(t.K.Period, t.T.Period, t.BurnUT, t.ArriveUT - t.BurnUT, t.SpanStart, t.SpanEnd, t.SpanEnd);
            Assert.True(s.Valid);
            synodic = s.SynodicPeriodSeconds; d0 = s.FirstDepartureUT;
            return s.CadenceSeconds;
        }

        // One window: everything up to the burn as recorded, turned about the pole with the launch planet's
        // heading, so nothing can jump or bend at that planet's edge; then the product's shell solve from there.
        private static OrbitArrivalTurn.ShellResult Solve(Trip t, double burnLive, double cut, out double turn)
        {
            double exitLive = burnLive - (t.BurnUT - t.ExitUT) + cut;
            t.K.State(t.ExitUT, out _, out Vector3d vkRec);
            t.K.State(exitLive, out Vector3d rk, out Vector3d vk);
            double psi = OrbitArrivalTurn.Wrap180(Brg(vk) - Brg(vkRec));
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
            OrbitArrivalTurn.ShellResult s = OrbitArrivalTurn.SolveShell(new OrbitArrivalTurn.ShellInputs
            {
                Mu = Mu, R1 = r, LaunchVelocity = v, DepartureUT = burnLive, TofSeconds = tof, Prograde = true, TargetPos = rT, TargetVel = vT,
                LaunchIncDeg = t.K.IncDeg, TargetIncDeg = t.T.IncDeg, EntryPos = t.EntryPos, EntryVel = t.EntryVel, TargetPositionAtUT = t.T.Pos,
                Solver = UvLambertTransferSolver.Default, Fold = TransferFoldPolicy.WhereSmaller,
            });
            turn = Ang(v, s.V1);
            return s;
        }

        // Windows 0 to 10: how many have no answer, the largest turn at the burn, corner in mid-course and arrival bend.
        private void Check(Trip t, string label, double d0, double cad, double cut, int refused, double maxTurn, double maxMid, double maxArrive)
        {
            var turns = new List<double>(); var mids = new List<double>(); var arrs = new List<double>();
            for (int k = 0; k <= 10; k++)
            {
                OrbitArrivalTurn.ShellResult s = Solve(t, d0 + k * cad, cut, out double turn);
                if (!s.Turned) continue;
                Assert.True(s.EndpointGapMeters < 1, label + " w" + k + " misses the edge");
                turns.Add(turn); mids.Add(s.MidDeg); arrs.Add(s.ArriveDeg);
            }
            output.WriteLine(string.Format(IC, "{0}: refused {1} recorded burn {2:F0} m/s {3:F1} deg | burn turn {4:F1} mid {5:F1} arrive {6:F1}", label, 11 - turns.Count,
                (t.VelAfter - t.VelBefore).magnitude, Ang(t.VelBefore, t.VelAfter), turns.Max(), mids.Max(), arrs.Max()));
            Assert.Equal(refused, 11 - turns.Count);
            Assert.InRange(turns.Max(), 0, maxTurn);
            Assert.InRange(mids.Max(), 0, maxMid);
            Assert.InRange(arrs.Max(), 0, maxArrive);
        }

        // The last rows leave out the last whole turns of the stay round the Sun; the window then moves so both
        // planets stand as recorded at the burn.
        [Theory]
        [InlineData("duna3-landing-stock", 0, 2, 5, 0, 3.1)]
        [InlineData("moho2-landing-stock", 0, 18, 14, 6.5, 13.5)]
        [InlineData("moho2-landing-stock", 5, 3, 6.5, 6.5, 24.5)]
        [InlineData("kerbin-return-recorded", 0, 4, 13, 4, 22)]
        [InlineData("duna-park-recorded", 0, 2, 4.5, 0, 1)]
        [InlineData("duna-park-recorded", 1, 1, 4.5, 0, 1)]
        public void AFlightThatWaitsRoundTheSun_IsAimedFromItsBurn(string fx, int leftOut, int cadenceWindows, double maxTurn, double maxMid, double maxArrive)
        {
            Trip t = FromFixture(fx);
            double cad = Cadence(t, out double syn, out double d0), cut = 0;
            if (leftOut > 0)
            {
                t.K.State(t.ExitUT, out Vector3d r, out Vector3d v);
                Assert.True(Conic.TryCreate((r + t.ExitPos).xzy, (v + t.ExitVel).xzy, Mu, 0, out var o));
                cut = leftOut * o.Period;
                double nK = 2 * Math.PI / t.K.Period, nT = 2 * Math.PI / t.T.Period;
                d0 += ((nK * cut % (2 * Math.PI)) / (nT - nK) % syn + syn) % syn;
                cad = Math.Ceiling((t.SpanEnd - t.SpanStart - cut) / syn) * syn;
            }
            Assert.Equal(cadenceWindows, (int)Math.Round(cad / syn));
            Check(t, fx + " leaves out " + leftOut, d0, cad, cut, 0, maxTurn, maxMid, maxArrive);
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

        // A burn that moves the Sun orbit's size by six percent, at a fraction of the flight. Late ones have no
        // answer in most windows, which must keep today's look.
        [Theory]
        [InlineData("Duna", 0.3, 0.94, 0, 4, 0.1, 1.1)]
        [InlineData("Eve", 0.3, 1.07, 0, 3.5, 3.5, 9)]
        [InlineData("Jool", 0.5, 0.98, 0, 16, 2.5, 8)]
        [InlineData("Dres", 0.9, 1.03, 9, 69, 0.1, 61)]
        public void AMidCourseBurn_IsAimedFromTheBurn(string to, double at, double aim, int refused, double maxTurn, double maxMid, double maxArrive)
        {
            Trip t = Corrected("Kerbin", to, at, aim);
            double cad = Cadence(t, out _, out double d0);
            Check(t, "Kerbin->" + to + " " + t.Name, d0, cad, 0, refused, maxTurn, maxMid, maxArrive);
        }

        // A flight that starts in orbit round the Sun has no launch planet to follow. Two ways to loop it:
        // the whole flight turned with the target planet at any launch time, or as recorded once a target year.
        [Theory]
        [InlineData("Dres", 15.5e9, 0.03, 0.0, 9.0)]
        [InlineData("Dres", 15.5e9, 0.03, 0.05, 18.0)]
        [InlineData("Duna", 15.5e9, 0.03, 0.0, 1.0)]
        [InlineData("Moho", 11.5e9, 0.03, 0.0, 57.0)]
        public void AFlightThatStartsRoundTheSun_TurnsWithItsTarget(string to, double a, double e, double tilt, double maxArrive)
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
            Assert.Equal(0, no);
            Assert.InRange(turns.Max(), 0, 20);
            Assert.InRange(arr.Max(), 0, maxArrive);
        }
    }
}
