using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;
using Parsek.Reaim;
using Xunit;
using Xunit.Abstractions;

namespace Parsek.Tests
{
    /// <summary>
    /// The measurement behind docs/dev/plans/plan-reaim-fixed-vinf-transfer-search.md: the re-aim
    /// window search of <c>ReaimPlaybackResolver.BuildWindowSegments</c>, direct-departure path, run
    /// headless over a run of loop windows for the two committed eccentric-target recordings
    /// (Kerbin to Moho, Kerbin to Eeloo).
    ///
    /// <para>The live synthesizer needs stock <c>Orbit</c> / <c>CelestialBody</c>, so this is a
    /// MODEL of it, not the product path: the planets are two-body conics built from the stock
    /// KSP 1.12 elements, the Lambert solve is the product's own <see cref="UvLambert"/>, the
    /// candidate list is the product's own <see cref="ReaimTofSearch"/>, and the guard chain
    /// (sane conic, direction, the three tilt dispositions, the 96-sample SOI proximity check)
    /// calls the synthesizer's pure helpers in the synthesizer's order. Stock's patched-conic fast
    /// path is not modelled; the proximity check stands in for it. The model is tied to the
    /// product by the first test: it must reproduce the transfer conics two flown harness lanes
    /// print for window 0 (V11A Moho, V12A Eeloo).</para>
    /// </summary>
    [Collection("Sequential")]
    public class ReaimEccentricWindowMeasurementTests : IDisposable
    {
        private const double SunMu = 1.1723328e18;
        private const int Windows = 20;

        private readonly ITestOutputHelper output;
        private static readonly CultureInfo IC = CultureInfo.InvariantCulture;

        public ReaimEccentricWindowMeasurementTests(ITestOutputHelper output)
        {
            this.output = output;
            ParsekLog.ResetTestOverrides();
            ParsekLog.SuppressLogging = true;
            RecordingStore.SuppressLogging = true;
            OptimizerRepeatPassSweepTests.Reset();
        }

        public void Dispose()
        {
            OptimizerRepeatPassSweepTests.Reset();
            RecordingStore.SuppressLogging = false;
            ParsekLog.ResetTestOverrides();
        }

        // ------------------------------------------------------------------ the stock planets

        private sealed class Planet
        {
            internal string Name;
            internal double Inc, Ecc, Sma, Soi, Period;
            internal BallisticExtrapolator.TwoBodyOrbit Orbit;

            internal Planet(string name, double sma, double ecc, double incDeg, double lanDeg,
                double argPeDeg, double meanAnomalyAtEpoch, double soi)
            {
                Name = name; Inc = incDeg; Ecc = ecc; Sma = sma; Soi = soi;
                var seg = new OrbitSegment
                {
                    bodyName = "Sun",
                    inclination = incDeg,
                    eccentricity = ecc,
                    semiMajorAxis = sma,
                    longitudeOfAscendingNode = lanDeg,
                    argumentOfPeriapsis = argPeDeg,
                    meanAnomalyAtEpoch = meanAnomalyAtEpoch,
                    epoch = 0.0,
                };
                Assert.True(BallisticExtrapolator.TwoBodyOrbit.TryCreateFromSegmentStoredFrame(seg, SunMu, out Orbit));
                Period = Orbit.Period;
            }

            // Sun-relative state in the synthesizer's working frame (the .xzy un-swizzled one, pole
            // on the Y axis), so its pure helpers read the same components they read in the game.
            internal void State(double ut, out Vector3d r, out Vector3d v)
            {
                Orbit.GetStateAtUT(ut, out Vector3d p, out Vector3d q);
                r = p.xzy; v = q.xzy;
            }
        }

        // Stock KSP 1.12 planet elements (GameData/Squad bodies; epoch 0, mean anomaly 3.14 rad).
        private static Planet Kerbin() => new Planet("Kerbin", 13599840256.0, 0.0, 0.0, 0.0, 0.0, 3.14, 84159286.0);
        private static Planet Moho() => new Planet("Moho", 5263138304.0, 0.2, 7.0, 70.0, 15.0, 3.14, 9646663.0);
        private static Planet Eeloo() => new Planet("Eeloo", 90118820000.0, 0.26, 6.15, 50.0, 260.0, 3.14, 119082942.0);

        // ------------------------------------------------------------------ the synthesizer model

        private struct Synth
        {
            internal string Fail;      // null = a transfer the guard chain accepts
            internal double Ecc, Sma, IncDeg, VInf;
            internal string Tilt;      // noop / retained / fired
            internal bool NewtonOffBranch;   // UvLambert returned a root other than the single-revolution one
            internal double FiredClosestSoi; // a re-pinned conic that missed: closest approach, SOI radii
            internal Vector3d R1, V1;
            internal double DepartureUT;
        }

        private static bool Conic(Vector3d r, Vector3d v, double epoch, out BallisticExtrapolator.TwoBodyOrbit o)
            => BallisticExtrapolator.TwoBodyOrbit.TryCreate(r.xzy, v.xzy, SunMu, epoch, out o);

        /// <summary>Which synthesizer the model runs.</summary>
        private enum Variant
        {
            /// <summary>The product as it is.</summary>
            Today,
            /// <summary>Today, plus a bracketed solve when the Lambert Newton iteration fails.</summary>
            GuardedSolve,
            /// <summary>GuardedSolve, plus: a tilt re-pin that then misses the target keeps the
            /// un-corrected conic (the Retain disposition) instead of losing the candidate.</summary>
            GuardedSolveAndRetainOnMiss,
        }

        // A bracketed universal-variable Lambert solve for the single-revolution prograde arc:
        // the time equation rises with z over (-inf, (2 pi)^2), so bisection on z cannot leave the
        // single-revolution branch the way the Newton iteration in UvLambert does on a transfer
        // angle over 180 degrees. Measurement prototype of build step 1; same equations as
        // UvLambert (Curtis, Algorithm 5.2).
        private static bool SolveBracketed(Vector3d r1, Vector3d r2, double tof, Vector3d planeNormal, out Vector3d v1)
        {
            v1 = Vector3d.zero;
            double r1m = r1.magnitude, r2m = r2.magnitude;
            double cosd = Math.Max(-1.0, Math.Min(1.0, Vector3d.Dot(r1, r2) / (r1m * r2m)));
            double handed = Vector3d.Dot(Vector3d.Cross(r1, r2), planeNormal);
            double dnu = handed >= 0.0 ? Math.Acos(cosd) : 2.0 * Math.PI - Math.Acos(cosd);
            double sin = Math.Sin(dnu);
            if (Math.Abs(sin) < UvLambert.MinSinTransferAngle) return false;
            double a = (sin > 0.0 ? 1.0 : -1.0) * Math.Sqrt(r1m * r2m * (1.0 + cosd));
            double sqrtMuTof = Math.Sqrt(SunMu) * tof;
            Func<double, double> y = z => r1m + r2m + a * (z * UvLambert.StumpffS(z) - 1.0) / Math.Sqrt(UvLambert.StumpffC(z));
            Func<double, double> f = z =>
            {
                double yz = y(z);
                if (yz <= 0.0) return double.NegativeInfinity; // below the usable range: z must rise
                return Math.Pow(yz / UvLambert.StumpffC(z), 1.5) * UvLambert.StumpffS(z) + a * Math.Sqrt(yz) - sqrtMuTof;
            };
            double lo = -400.0, hi = 4.0 * Math.PI * Math.PI - 1e-6;
            if (!(f(lo) < 0.0) || !(f(hi) > 0.0)) return false;
            for (int i = 0; i < 200 && hi - lo > 1e-13 * Math.Max(1.0, Math.Abs(lo)); i++)
            {
                double mid = 0.5 * (lo + hi);
                if (f(mid) < 0.0) lo = mid; else hi = mid;
            }
            double zf = 0.5 * (lo + hi);
            double yf = y(zf);
            if (!(yf > 0.0)) return false;
            double fLag = 1.0 - yf / r1m;
            double gLag = a * Math.Sqrt(yf / SunMu);
            v1 = (r2 - fLag * r1) / gLag;
            return !double.IsNaN(v1.x);
        }

        private static Synth Synthesize(Planet launch, Planet target, double departureUT, double tof,
            Variant variant = Variant.Today, bool fineEncounterSearch = true)
        {
            var s = new Synth { DepartureUT = departureUT, Tilt = "noop" };
            launch.State(departureUT, out Vector3d r1, out Vector3d vLaunch);
            target.State(departureUT + tof, out Vector3d r2, out Vector3d vTarget);
            Vector3d launchPlaneNormal = Vector3d.Cross(r1, vLaunch);
            if (!UvLambert.Solve(SunMu, r1, r2, tof, true, launchPlaneNormal, out Vector3d v1, out _)
                && (variant == Variant.Today || !SolveBracketed(r1, r2, tof, launchPlaneNormal, out v1)))
            { s.Fail = "lambert"; return s; }
            // A Newton answer that is not the single-revolution one (the iteration can settle on a
            // root past z = (2 pi)^2, which the residual check accepts): counted, never used here.
            if (variant == Variant.Today && SolveBracketed(r1, r2, tof, launchPlaneNormal, out Vector3d vSingle)
                && (v1 - vSingle).magnitude > 1e-6 * vSingle.magnitude)
                s.NewtonOffBranch = true;
            Vector3d v1Solved = v1;

            if (!Conic(r1, v1, departureUT, out var conic)
                || !ReaimTransferSynthesizer.IsSaneTransferConic(conic.Eccentricity, conic.SemiMajorAxis))
            { s.Fail = "not-sane"; return s; }
            double inc = conic.Inclination * 180.0 / Math.PI;
            if (ReaimTransferSynthesizer.IsRetrogradeTransfer(inc))
            { s.Fail = "direction"; return s; }

            double bound = ReaimTransferSynthesizer.InclinationBoundDegrees(launch.Inc, target.Inc);
            if (ReaimTransferSynthesizer.IsExcessiveTiltTransfer(inc, bound))
            {
                Vector3d nTarget = ReaimTransferSynthesizer.ComputeIntendedPlaneNormal(r2, vTarget);
                if (nTarget == Vector3d.zero) { s.Fail = "tilt:degenerate-target"; return s; }
                bool safe = ReaimTransferSynthesizer.ConstrainTransferPlaneIsSafe(
                    r1, nTarget, target.Inc, ReaimTransferSynthesizer.InclinationToleranceDegrees);
                if (!safe)
                {
                    s.Tilt = "retained";
                }
                else
                {
                    if (!ReaimTransferSynthesizer.ConstrainTransferPlane(r1, v1, nTarget, out Vector3d v1c))
                    { s.Fail = "tilt:degenerate-rotation"; return s; }
                    v1 = v1c;
                    if (!Conic(r1, v1, departureUT, out conic)
                        || !ReaimTransferSynthesizer.IsSaneTransferConic(conic.Eccentricity, conic.SemiMajorAxis))
                    { s.Fail = "tilt:sane-fail"; return s; }
                    inc = conic.Inclination * 180.0 / Math.PI;
                    if (ReaimTransferSynthesizer.IsRetrogradeTransfer(inc)) { s.Fail = "tilt:handedness-flip"; return s; }
                    if (ReaimTransferSynthesizer.IsExcessiveTiltTransfer(inc, bound)) { s.Fail = "tilt:residual"; return s; }
                    s.Tilt = "fired";
                }
            }

            // The proximity check: 96 samples over the transfer, the target within its SOI.
            bool met = false;
            for (int i = 1; i <= 96 && !met; i++)
            {
                double t = departureUT + tof * i / 96;
                Vector3d tp = conic.GetPositionAtUT(t).xzy;
                target.State(t, out Vector3d dp, out _);
                met = (tp - dp).magnitude <= target.Soi;
            }
            // Stock's patched-conic pass can find an encounter between two of those samples, so a
            // re-pinned conic is also searched finely near its end before it is called a miss.
            if (!met && s.Tilt == "fired" && fineEncounterSearch)
            {
                double closest = double.MaxValue;
                for (int i = 0; i <= 1000; i++)
                {
                    double t = departureUT + tof * (0.8 + 0.2 * i / 1000.0);
                    target.State(t, out Vector3d dp, out _);
                    closest = Math.Min(closest, (conic.GetPositionAtUT(t).xzy - dp).magnitude);
                }
                s.FiredClosestSoi = closest / target.Soi;
                met = closest <= target.Soi;
            }
            if (!met && s.Tilt == "fired" && variant == Variant.GuardedSolveAndRetainOnMiss
                && Conic(r1, v1Solved, departureUT, out conic))
            {
                // The un-corrected conic passes through the target's centre at arrival.
                v1 = v1Solved;
                inc = conic.Inclination * 180.0 / Math.PI;
                s.Tilt = "retained-on-miss";
                met = true;
            }
            if (!met) { s.Fail = s.Tilt == "fired" ? "no-encounter-after-tilt-fix" : "no-encounter"; return s; }

            s.Ecc = conic.Eccentricity; s.Sma = conic.SemiMajorAxis; s.IncDeg = inc;
            s.VInf = (v1 - vLaunch).magnitude;
            s.R1 = r1; s.V1 = v1;
            return s;
        }

        // Distance from the target, in target SOI radii, of the accepted transfer at the moment the
        // loop clock ends the heliocentric leg (departure + RECORDED tof): the direct path draws
        // the leg over the recorded span whatever tof the search used.
        private static double MissAtRecordedArrivalSoi(Planet target, Synth s, double recordedTof)
        {
            if (!Conic(s.R1, s.V1, s.DepartureUT, out var conic)) return double.NaN;
            double t = s.DepartureUT + recordedTof;
            target.State(t, out Vector3d dp, out _);
            return (conic.GetPositionAtUT(t).xzy - dp).magnitude / target.Soi;
        }

        // ------------------------------------------------------------------ the fixed v-infinity search

        // Every single-revolution prograde transfer leaving the launch body at departureUT with
        // the given v-infinity magnitude: sample tof, bracket the sign changes of
        // (v-infinity(tof) - wanted), bisect each. A prototype of what the compatibility method
        // returns, done with the owned Lambert solver instead of its quartic.
        private static List<double> FixedVInfTofs(
            Planet launch, Planet target, double departureUT, double vInf, double tofLo, double tofHi, int samples)
        {
            var roots = new List<double>();
            Func<double, double> f = tof =>
            {
                Synth s = Synthesize(launch, target, departureUT, tof, Variant.GuardedSolveAndRetainOnMiss,
                    fineEncounterSearch: false); // the tof scan only needs the v-infinity
                return s.Fail == null ? s.VInf - vInf : double.NaN;
            };
            double prevT = double.NaN, prevF = double.NaN;
            for (int i = 0; i <= samples; i++)
            {
                double t = tofLo + (tofHi - tofLo) * i / samples;
                double ft = f(t);
                if (!double.IsNaN(ft) && !double.IsNaN(prevF) && (ft > 0.0) != (prevF > 0.0))
                {
                    double a = prevT, fa = prevF, b = t;
                    bool ok = true;
                    for (int it = 0; it < 60 && b - a > 1.0; it++)
                    {
                        double m = 0.5 * (a + b);
                        double fm = f(m);
                        if (double.IsNaN(fm)) { ok = false; break; }
                        if ((fm > 0.0) == (fa > 0.0)) { a = m; fa = fm; } else b = m;
                    }
                    if (ok) roots.Add(0.5 * (a + b));
                }
                prevT = t; prevF = ft;
            }
            return roots;
        }

        // ------------------------------------------------------------------ the fixture's plan

        private static ReaimMissionPlan PlanFromFixture(string fixture, string wantTarget)
        {
            OptimizerRepeatPassSweepTests.Reset();
            string dir = Path.Combine(FixtureCorpus.HarnessSavesRoot(), fixture);
            Assert.True(OptimizerRepeatPassSweepTests.LoadFixture(dir) > 0, fixture + " did not load");
            var bodies = new OptimizerBurnCutsPhase0Tests.StockBodies();
            foreach (Recording rec in RecordingStore.CommittedRecordings
                .OrderBy(r => r.RecordingId, StringComparer.Ordinal))
            {
                if (rec.OrbitSegments == null || rec.OrbitSegments.Count == 0) continue;
                ReaimMissionPlan plan = ReaimClassifier.Classify(rec.OrbitSegments, bodies);
                if (plan.Supported && plan.TargetBody == wantTarget) return plan;
            }
            // The mission-level view: every member's segments together.
            var all = RecordingStore.CommittedRecordings
                .Where(r => r.OrbitSegments != null)
                .SelectMany(r => r.OrbitSegments).OrderBy(s => s.startUT).ToList();
            ReaimMissionPlan joined = ReaimClassifier.Classify(all, bodies);
            Assert.True(joined.Supported && joined.TargetBody == wantTarget,
                fixture + ": no Supported re-aim plan to " + wantTarget + " (" + joined.Reason + ")");
            return joined;
        }

        private static string F(double v, string fmt) => v.ToString(fmt, IC);

        // ------------------------------------------------------------------ tests

        /// <summary>The model reproduces the window-0 transfer the product printed in two flown
        /// lanes (the armed tokens of V11A-moho-loop-arrival and V12A-eeloo-loop-arrival). The
        /// Eeloo arc sweeps 242 degrees, where the Newton iteration of UvLambert leaves the
        /// single-revolution branch on its first step and wanders; whether it comes back depends on
        /// the last bits of the inputs (the game converged on this window, this model does not), so
        /// the Eeloo conic is read through the bracketed solve and the Newton outcome is only
        /// printed.</summary>
        [Fact]
        public void Model_ReproducesTheFlownLanesWindowZeroConics()
        {
            Synth moho = Synthesize(Kerbin(), Moho(), 3361722.05233201, 2446149.5876669968);
            output.WriteLine("moho  fail=" + moho.Fail + " sma=" + F(moho.Sma, "R") + " ecc=" + F(moho.Ecc, "F4")
                + " inc=" + F(moho.IncDeg, "F4") + " tilt=" + moho.Tilt);
            Assert.Null(moho.Fail);
            Assert.Equal("retained", moho.Tilt);                       // lane: state=retained
            Assert.InRange(moho.Sma / 9076495318.36614, 0.999999, 1.000001); // lane: sma=9076495318.36614
            Assert.InRange(moho.Ecc, 0.50225, 0.50235);                // lane: ecc=0.5023
            Assert.InRange(moho.IncDeg, 23.5905, 23.5907);             // lane: inc-before=23.5906

            double eelooD0 = 54007648.196326263, eelooTof = 95851632.03180024 - 54007648.196326263;
            Synth newton = Synthesize(Kerbin(), Eeloo(), eelooD0, eelooTof);
            output.WriteLine("eeloo newton-only fail=" + (newton.Fail ?? "-"));
            Synth eeloo = Synthesize(Kerbin(), Eeloo(), eelooD0, eelooTof, Variant.GuardedSolve);
            output.WriteLine("eeloo fail=" + eeloo.Fail + " sma=" + F(eeloo.Sma, "R") + " ecc=" + F(eeloo.Ecc, "F4")
                + " inc=" + F(eeloo.IncDeg, "F4") + " tilt=" + eeloo.Tilt);
            Assert.Null(eeloo.Fail);
            Assert.Equal("noop", eeloo.Tilt);                            // lane: state=noop
            Assert.InRange(eeloo.Sma / 47537901349.02877, 0.99999, 1.00001); // lane: sma=47537901349.02877
            Assert.InRange(eeloo.Ecc, 0.75285, 0.75295);                 // lane: ecc=0.7529
            Assert.InRange(eeloo.IncDeg, 4.0724, 4.0726);                // lane: inc-before=4.0725
        }

        /// <summary>Where the Newton solve converges, the bracketed solve returns the same
        /// velocity (the prototype is the same equation, not a second answer).</summary>
        [Fact]
        public void BracketedSolve_AgreesWithUvLambertWhereNewtonConverges()
        {
            Planet launch = Kerbin(), target = Moho();
            int compared = 0;
            for (int k = 0; k < 12; k++)
            {
                double d = 434377.6 + k * 2918346.4, tof = 2446149.6;
                launch.State(d, out Vector3d r1, out Vector3d vl);
                target.State(d + tof, out Vector3d r2, out _);
                Vector3d n = Vector3d.Cross(r1, vl);
                if (!UvLambert.Solve(SunMu, r1, r2, tof, true, n, out Vector3d vNewton, out _)) continue;
                Assert.True(SolveBracketed(r1, r2, tof, n, out Vector3d vBracketed));
                Assert.True((vNewton - vBracketed).magnitude <= 1e-6 * vNewton.magnitude,
                    "window " + k.ToString(IC) + ": " + F((vNewton - vBracketed).magnitude, "R"));
                compared++;
            }
            Assert.True(compared >= 8, "compared " + compared.ToString(IC));
        }

        private struct WindowPick
        {
            internal int Used;          // candidate index, -1 = faithful
            internal Synth Accepted;
            internal string Step0Fail, LastFail;
            internal int OffBranchSolves;   // candidates walked whose Newton answer was off the branch
        }

        private static WindowPick Pick(Planet launch, Planet target, double dk, IReadOnlyList<double> candidates, Variant v)
        {
            var p = new WindowPick { Used = -1 };
            for (int c = 0; c < candidates.Count; c++)
            {
                Synth s = Synthesize(launch, target, dk, candidates[c], v);
                if (c == 0)
                    p.Step0Fail = s.Fail == "no-encounter-after-tilt-fix"
                        ? s.Fail + "(closest=" + F(s.FiredClosestSoi, "F1") + "soi)" : s.Fail;
                if (s.NewtonOffBranch) p.OffBranchSolves++;
                if (s.Fail == null) { p.Used = c; p.Accepted = s; break; }
                p.LastFail = s.Fail;
            }
            return p;
        }

        /// <summary>The measurement: twenty loop windows per target, the band search as it is and
        /// under the two candidate repairs, and what a fixed v-infinity search would return. The
        /// printed table is the plan's data; the asserts hold only what does not depend on the
        /// Newton iteration's last-bit behaviour.</summary>
        [Theory]
        [InlineData("moho-orbit-recorded", "Moho", 1, 3)]    // cadence multiple as measured by lane V11
        [InlineData("eeloo-orbit-recorded", "Eeloo", 5, 15)] // cadence multiple as measured by lane V12A
        public void WindowRun_BandSearchAndFixedVInfSearch(
            string fixture, string targetName, int cadenceSynodics, int minWindowsWithNoNearbyFixedVInf)
        {
            ReaimMissionPlan plan = PlanFromFixture(fixture, targetName);
            Planet launch = Kerbin();
            Planet target = targetName == "Moho" ? Moho() : Eeloo();

            double recTof = plan.RecordedTransferTofSeconds;
            double d0 = plan.RecordedDepartureUT;
            double synodic = TransferWindowMath.SynodicPeriodSeconds(launch.Period, target.Period);
            double cadence = cadenceSynodics * synodic;
            double geomTof = TransferWindowMath.HohmannTransferTimeSeconds(launch.Sma, target.Sma, SunMu);
            IReadOnlyList<double> candidates = ReaimTofSearch.BuildCandidateTofs(recTof, geomTof, target.Ecc);

            // The recorded leg's own v-infinity (the heliocentric leg against the launch body).
            double recordedLegVInf = double.NaN;
            if (BallisticExtrapolator.TwoBodyOrbit.TryCreateFromSegmentStoredFrame(
                    plan.HeliocentricLeg, SunMu, out var recLeg))
            {
                recLeg.GetStateAtUT(d0, out _, out Vector3d vLeg);
                launch.State(d0, out _, out Vector3d vK);
                recordedLegVInf = (vLeg.xzy - vK).magnitude;
            }
            Synth w0 = Synthesize(launch, target, d0, recTof, Variant.GuardedSolveAndRetainOnMiss);
            Assert.Null(w0.Fail);
            double vInfRef = w0.VInf;

            var sb = new StringBuilder();
            sb.AppendLine(string.Format(IC,
                "{0}: parkDeparture={1} recDep={2:F1} recTof={3:F1} geomTof={4:F1} synodic={5:F1} cadence={6}x "
                + "candidates={7} band=+-{8:F3} recordedLegVInf={9:F1} window0VInf={10:F1} helioLegInc={11:F2}",
                targetName, plan.DepartedFromHeliocentricPark, d0, recTof, geomTof, synodic, cadenceSynodics,
                candidates.Count, ReaimTofSearch.HalfWidthFraction(target.Ecc), recordedLegVInf,
                vInfRef, plan.HeliocentricLeg.inclination));

            var variants = new[] { Variant.Today, Variant.GuardedSolve, Variant.GuardedSolveAndRetainOnMiss };
            var step0 = new int[3]; var banded = new int[3]; var faithful = new int[3];
            int vinfFound = 0, vinfWithinDay = 0, offBranchSolves = 0, offBranchPicks = 0;
            double vMin = double.MaxValue, vMax = 0.0, worstMiss = 0.0;
            var shifts = new List<double>();
            for (int k = 0; k < Windows; k++)
            {
                double dk = d0 + k * cadence;
                var picks = new WindowPick[3];
                for (int v = 0; v < 3; v++)
                {
                    picks[v] = Pick(launch, target, dk, candidates, variants[v]);
                    if (picks[v].Used == 0) step0[v]++; else if (picks[v].Used > 0) banded[v]++; else faithful[v]++;
                }
                WindowPick today = picks[0], repaired = picks[2];
                offBranchSolves += today.OffBranchSolves;
                if (today.Used >= 0 && today.Accepted.NewtonOffBranch) offBranchPicks++;
                double miss = today.Used < 0 ? double.NaN : MissAtRecordedArrivalSoi(target, today.Accepted, recTof);
                if (today.Used > 0 && miss > worstMiss) worstMiss = miss;
                if (repaired.Used == 0)
                {
                    vMin = Math.Min(vMin, repaired.Accepted.VInf);
                    vMax = Math.Max(vMax, repaired.Accepted.VInf);
                }

                List<double> roots = FixedVInfTofs(launch, target, dk, vInfRef, 0.3 * recTof, 2.5 * recTof, 440);
                if (roots.Count > 0) vinfFound++;
                string rootText = roots.Count == 0 ? "none" : string.Join(",",
                    roots.Select(r => F((r / recTof - 1.0) * 100.0, "+0.0;-0.0") + "%"));
                double nearest = roots.Count == 0 ? double.NaN
                    : roots.OrderBy(r => Math.Abs(r - recTof)).First() - recTof;
                if (!double.IsNaN(nearest))
                {
                    shifts.Add(Math.Abs(nearest));
                    if (Math.Abs(nearest) <= 21600.0) vinfWithinDay++;
                }

                sb.AppendLine(string.Format(IC,
                    "  w{0,2} today:{1} tofOff={2} step0Fail={3} missAtRecArrival={4}soi | repaired:{5} ecc={6} vInf={7} tilt={8}"
                    + " | fixedVInf roots={9} nearestShift={10}s",
                    k,
                    today.Used < 0 ? "FAITHFUL(" + today.LastFail + ")" : "c" + today.Used.ToString(IC),
                    today.Used < 0 ? "-" : F((candidates[today.Used] / recTof - 1.0) * 100.0, "+0.0;-0.0;0.0") + "%",
                    today.Step0Fail ?? "-",
                    today.Used < 0 ? "-" : F(miss, "F1"),
                    repaired.Used < 0 ? "FAITHFUL(" + repaired.LastFail + ")" : "c" + repaired.Used.ToString(IC),
                    repaired.Used < 0 ? "-" : F(repaired.Accepted.Ecc, "F3"),
                    repaired.Used < 0 ? "-" : F(repaired.Accepted.VInf, "F0"),
                    repaired.Used < 0 ? "-" : repaired.Accepted.Tilt,
                    rootText,
                    double.IsNaN(nearest) ? "-" : F(nearest, "F0")));
            }
            shifts.Sort();
            for (int v = 0; v < 3; v++)
                sb.AppendLine(string.Format(IC, "  SUMMARY {0} {1}: step0={2} banded={3} faithful={4} of {5}",
                    targetName, variants[v], step0[v], banded[v], faithful[v], Windows));
            sb.AppendLine(string.Format(IC,
                "  SUMMARY {0}: worst banded miss today={1:F1}soi; step-0 vInf range (repaired)={2:F0}..{3:F0} m/s against {4:F0};"
                + " fixedVInf: a transfer in {5} of {6}, within one Kerbin day of the recorded arrival in {7},"
                + " median |shift|={8:F0}s max={9:F0}s",
                targetName, worstMiss, vMin, vMax, vInfRef, vinfFound, Windows, vinfWithinDay,
                shifts.Count == 0 ? double.NaN : shifts[shifts.Count / 2],
                shifts.Count == 0 ? double.NaN : shifts[shifts.Count - 1]));
            sb.AppendLine(string.Format(IC,
                "  SUMMARY {0}: Newton answers off the single-revolution branch today: {1} candidate solves, {2} accepted picks",
                targetName, offBranchSolves, offBranchPicks));
            output.WriteLine(sb.ToString());

            // With both repairs every window takes the recorded time of flight (candidate 0), so
            // the drawn leg ends on the target at the recorded arrival.
            Assert.Equal(Windows, step0[2]);
            // The bracketed solve never loses a window the Newton solve had.
            Assert.True(step0[1] >= step0[0]);
            // A transfer with the recorded v-infinity that also arrives within a Kerbin day of the
            // recorded arrival is missing in at least this many windows (measured: Moho 6, Eeloo
            // 19): the reason the plan does not select the transfer by v-infinity.
            Assert.True(Windows - vinfWithinDay >= minWindowsWithNoNearbyFixedVInf,
                "fixed v-infinity within a day in " + vinfWithinDay.ToString(IC) + " windows");
        }
    }
}
