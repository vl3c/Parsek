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
    /// The measurement behind docs/dev/done/plans/plan-reaim-fixed-vinf-transfer-search.md: the re-aim
    /// window search of <c>ReaimPlaybackResolver.BuildWindowSegments</c>, direct-departure path, run
    /// headless over a run of loop windows for the two committed eccentric-target recordings
    /// (Kerbin to Moho, Kerbin to Eeloo).
    ///
    /// <para>The live synthesizer needs stock <c>Orbit</c> / <c>CelestialBody</c>, so this is a
    /// MODEL of it, not the product path: the planets are two-body conics built from the stock
    /// KSP 1.12 elements, the Lambert solve is the product's own <see cref="UvLambert"/> (with its
    /// bracketed fallback, plan step 1), the candidate list is the product's own
    /// <see cref="ReaimTofSearch"/>, and the guard chain (sane conic, direction, the three tilt
    /// dispositions, the 96-sample SOI proximity check, and the encounter-miss disposition of plan
    /// step 2) calls the synthesizer's pure helpers in the synthesizer's order. Stock's
    /// patched-conic fast path is not modelled; the proximity check plus a fine search near the
    /// arrival stand in for it. The model is tied to the product by the first test: it must
    /// reproduce the transfer conics two flown harness lanes print for window 0 (V11A Moho, V12A
    /// Eeloo). The in-game twin, over the loop's own windows with stock orbits, is
    /// <c>ReaimEccentricLoopWindowsInGameTest.Reaim_EccentricTargets_LoopWindows_TakeRecordedTofAndArriveInSoi</c>.</para>
    /// </summary>
    [Collection("Sequential")]
    public partial class ReaimEccentricWindowMeasurementTests : IDisposable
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
            internal string Tilt;      // noop / retained / fired / retained-on-miss
            internal UvLambert.SolveRoute Route;  // Newton, or the bracketed fallback (plan step 1)
            internal double FiredClosestSoi; // a re-pinned conic that missed: closest approach, SOI radii
            internal Vector3d R1, V1;
            internal double DepartureUT;
        }

        private static bool Conic(Vector3d r, Vector3d v, double epoch, out BallisticExtrapolator.TwoBodyOrbit o)
            => BallisticExtrapolator.TwoBodyOrbit.TryCreate(r.xzy, v.xzy, SunMu, epoch, out o);

        // The encounter checks on one conic: the product's 96-sample proximity rule, then (standing in
        // for stock's patched-conic pass, which can find an encounter between two samples) a fine
        // search near the end of the leg. Returns the closest approach found, in SOI radii.
        private static bool MeetsTarget(Planet target, BallisticExtrapolator.TwoBodyOrbit conic,
            double departureUT, double tof, bool fineEncounterSearch, out double closestSoi)
        {
            closestSoi = double.NaN;
            for (int i = 1; i <= 96; i++)
            {
                double t = departureUT + tof * i / 96;
                target.State(t, out Vector3d dp, out _);
                if ((conic.GetPositionAtUT(t).xzy - dp).magnitude <= target.Soi)
                    return true;
            }
            if (!fineEncounterSearch)
                return false;
            double closest = double.MaxValue;
            for (int i = 0; i <= 1000; i++)
            {
                double t = departureUT + tof * (0.8 + 0.2 * i / 1000.0);
                target.State(t, out Vector3d dp, out _);
                closest = Math.Min(closest, (conic.GetPositionAtUT(t).xzy - dp).magnitude);
            }
            closestSoi = closest / target.Soi;
            return closest <= target.Soi;
        }

        // The synthesizer's guard chain, in its order, on the product's pure helpers.
        private static Synth Synthesize(Planet launch, Planet target, double departureUT, double tof,
            bool fineEncounterSearch = true)
        {
            var s = new Synth { DepartureUT = departureUT, Tilt = "noop" };
            launch.State(departureUT, out Vector3d r1, out Vector3d vLaunch);
            target.State(departureUT + tof, out Vector3d r2, out Vector3d vTarget);
            Vector3d launchPlaneNormal = Vector3d.Cross(r1, vLaunch);
            if (!UvLambert.Solve(SunMu, r1, r2, tof, true, launchPlaneNormal, out Vector3d v1, out _,
                    out UvLambert.SolveRoute route))
            { s.Fail = "lambert"; return s; }
            s.Route = route;
            Vector3d v1Solved = v1;

            if (!Conic(r1, v1, departureUT, out var conic)
                || !ReaimTransferSynthesizer.IsSaneTransferConic(conic.Eccentricity, conic.SemiMajorAxis))
            { s.Fail = "not-sane"; return s; }
            double inc = conic.Inclination * 180.0 / Math.PI;
            if (ReaimTransferSynthesizer.IsRetrogradeTransfer(inc))
            { s.Fail = "direction"; return s; }

            double bound = ReaimTransferSynthesizer.InclinationBoundDegrees(launch.Inc, target.Inc);
            bool safe = false;
            Vector3d nTarget = Vector3d.zero;
            if (ReaimTransferSynthesizer.IsExcessiveTiltTransfer(inc, bound))
            {
                nTarget = ReaimTransferSynthesizer.ComputeIntendedPlaneNormal(r2, vTarget);
                if (nTarget == Vector3d.zero) { s.Fail = "tilt:degenerate-target"; return s; }
                safe = ReaimTransferSynthesizer.ConstrainTransferPlaneIsSafe(
                    r1, nTarget, target.Inc, ReaimTransferSynthesizer.InclinationToleranceDegrees);
            }
            ReaimTransferSynthesizer.TiltDisposition disposition =
                ReaimTransferSynthesizer.DecideTiltDisposition(inc, bound, safe);
            if (disposition == ReaimTransferSynthesizer.TiltDisposition.Retain)
            {
                s.Tilt = "retained";
            }
            else if (disposition == ReaimTransferSynthesizer.TiltDisposition.Fire)
            {
                if (!ReaimTransferSynthesizer.ConstrainTransferPlane(r1, v1, nTarget, out Vector3d v1c))
                { s.Fail = "tilt:degenerate-rotation"; return s; }
                if (!Conic(r1, v1c, departureUT, out conic)
                    || !ReaimTransferSynthesizer.IsSaneTransferConic(conic.Eccentricity, conic.SemiMajorAxis))
                { s.Fail = "tilt:sane-fail"; return s; }
                double incC = conic.Inclination * 180.0 / Math.PI;
                if (ReaimTransferSynthesizer.IsRetrogradeTransfer(incC)) { s.Fail = "tilt:handedness-flip"; return s; }
                if (ReaimTransferSynthesizer.IsExcessiveTiltTransfer(incC, bound)) { s.Fail = "tilt:residual"; return s; }
                v1 = v1c;
                inc = incC;
                s.Tilt = "fired";
            }

            // The fine search only stands in for stock on a re-pinned conic (the one a coarse sample
            // can step over); an un-corrected conic passes through the target's centre at arrival.
            bool met = MeetsTarget(target, conic, departureUT, tof,
                fineEncounterSearch && disposition == ReaimTransferSynthesizer.TiltDisposition.Fire,
                out double closestSoi);
            ReaimTransferSynthesizer.EncounterMissDisposition next =
                ReaimTransferSynthesizer.DecideEncounterMissDisposition(disposition, met);
            if (next == ReaimTransferSynthesizer.EncounterMissDisposition.RetainUncorrected)
            {
                s.FiredClosestSoi = closestSoi;
                if (Conic(r1, v1Solved, departureUT, out conic))
                {
                    v1 = v1Solved;
                    inc = conic.Inclination * 180.0 / Math.PI;
                    s.Tilt = "retained-on-miss";
                    met = MeetsTarget(target, conic, departureUT, tof, false, out _);
                }
            }
            else if (!met && disposition == ReaimTransferSynthesizer.TiltDisposition.Fire)
            {
                s.FiredClosestSoi = closestSoi;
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
                Synth s = Synthesize(launch, target, departureUT, tof,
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
        /// Eeloo arc sweeps 242 degrees, where the Newton iteration of UvLambert can leave the
        /// single-revolution branch on its first step and wander; whether it comes back depends on
        /// the last bits of the inputs (the game converged on this window, this model under mono
        /// does not), so the route is printed, not asserted: either way the product's solve now
        /// returns the conic the game printed.</summary>
        [Fact]
        public void Model_ReproducesTheFlownLanesWindowZeroConics()
        {
            Synth moho = Synthesize(Kerbin(), Moho(), 3361722.05233201, 2446149.5876669968);
            output.WriteLine("moho  fail=" + moho.Fail + " sma=" + F(moho.Sma, "R") + " ecc=" + F(moho.Ecc, "F4")
                + " inc=" + F(moho.IncDeg, "F4") + " tilt=" + moho.Tilt + " route=" + moho.Route);
            Assert.Null(moho.Fail);
            Assert.Equal("retained", moho.Tilt);                       // lane: state=retained
            Assert.InRange(moho.Sma / 9076495318.36614, 0.999999, 1.000001); // lane: sma=9076495318.36614
            Assert.InRange(moho.Ecc, 0.50225, 0.50235);                // lane: ecc=0.5023
            Assert.InRange(moho.IncDeg, 23.5905, 23.5907);             // lane: inc-before=23.5906

            Synth eeloo = Synthesize(Kerbin(), Eeloo(), EelooD0, EelooRecordedTof);
            output.WriteLine("eeloo fail=" + eeloo.Fail + " sma=" + F(eeloo.Sma, "R") + " ecc=" + F(eeloo.Ecc, "F4")
                + " inc=" + F(eeloo.IncDeg, "F4") + " tilt=" + eeloo.Tilt + " route=" + eeloo.Route);
            Assert.Null(eeloo.Fail);
            Assert.Equal("noop", eeloo.Tilt);                            // lane: state=noop
            Assert.InRange(eeloo.Sma / 47537901349.02877, 0.99999, 1.00001); // lane: sma=47537901349.02877
            Assert.InRange(eeloo.Ecc, 0.75285, 0.75295);                 // lane: ecc=0.7529
            Assert.InRange(eeloo.IncDeg, 4.0724, 4.0726);                // lane: inc-before=4.0725
        }

        // The loop's own windows as the flown lanes measured them (the MissionLoopUnit and
        // `re-aimed transfer ready` lines of V11 / V11A and V12A). Moho's schedule is pad-aligned:
        // ReaimWindowPlanner.PadAlignLaunch quantizes the synodic to a whole Kerbin sidereal day
        // (135 days) and moves D0 onto it, so the loop's windows are not the model's synodic steps.
        internal const double MohoLoopD0 = 3361722.05233201;
        internal const double MohoLoopCadence = 2909172.3997171265;
        internal const double MohoRecordedTof = 2446149.5876669968;
        internal const double EelooD0 = 54007648.196326263;
        internal const double EelooLoopCadence = 48883481.632992938;
        internal const double EelooRecordedTof = 95851632.03180024 - 54007648.196326263;
        private const double KerbinSiderealDay = 21549.425183;

        /// <summary>The Moho loop cadence the in-game cell steps is the product's own pad-align of the
        /// synodic period (not a number copied from a log): PadAlignLaunch on the stock periods gives
        /// the V11-measured 135 sidereal days.</summary>
        [Fact]
        public void MohoLoopCadence_IsThePadAlignedSynodic()
        {
            double synodic = TransferWindowMath.SynodicPeriodSeconds(Kerbin().Period, Moho().Period);
            ReaimWindowPlanner.PadAlignResult pad = ReaimWindowPlanner.PadAlignLaunch(
                MohoLoopD0, synodic, MohoLoopD0, synodic, 0.0, KerbinSiderealDay, double.NaN);
            Assert.True(pad.Applied);
            Assert.InRange(pad.CadenceSeconds - MohoLoopCadence, -0.01, 0.01);
        }

        private struct WindowPick
        {
            internal int Used;          // candidate index, -1 = faithful
            internal Synth Accepted;
            internal string Step0Fail, LastFail;
            internal int BracketedSolves;   // candidates walked whose Lambert answer came from the fallback
            internal int RepinMissRetains;  // candidates walked that took the step-2 retain
        }

        private static WindowPick Pick(Planet launch, Planet target, double dk, IReadOnlyList<double> candidates)
        {
            var p = new WindowPick { Used = -1 };
            for (int c = 0; c < candidates.Count; c++)
            {
                Synth s = Synthesize(launch, target, dk, candidates[c]);
                if (c == 0)
                    p.Step0Fail = s.Fail == "no-encounter-after-tilt-fix"
                        ? s.Fail + "(closest=" + F(s.FiredClosestSoi, "F1") + "soi)" : s.Fail;
                if (s.Route == UvLambert.SolveRoute.Bracketed) p.BracketedSolves++;
                if (s.Tilt == "retained-on-miss") p.RepinMissRetains++;
                if (s.Fail == null) { p.Used = c; p.Accepted = s; break; }
                p.LastFail = s.Fail;
            }
            return p;
        }

        /// <summary>The measurement: twenty loop windows per target through the product's search, and
        /// what a fixed v-infinity search would return. With the two repairs every window takes the
        /// recorded time of flight (candidate 0) and the drawn leg ends inside the target's SOI at the
        /// recorded arrival. The printed table is the plan's data.</summary>
        [Theory]
        // The plan's table: from the recorded departure, one synodic per window (Moho; a sample, not
        // the loop's windows) and five (Eeloo; the loop's cadence, its w1 is lane V12A's window).
        [InlineData("moho-orbit-recorded", "Moho", "synodic", 1, 3)]
        [InlineData("eeloo-orbit-recorded", "Eeloo", "synodic", 5, 15)]
        // The windows the in-game twin steps: the loop's own, from the flown lanes' D0 (Moho
        // pad-aligned, V11A; Eeloo V12A). No fixed v-infinity search here (-1).
        [InlineData("moho-orbit-recorded", "Moho", "loop", 0, -1)]
        [InlineData("eeloo-orbit-recorded", "Eeloo", "loop", 0, -1)]
        public void WindowRun_BandSearchAndFixedVInfSearch(
            string fixture, string targetName, string windowSet, int cadenceSynodics,
            int minWindowsWithNoNearbyFixedVInf)
        {
            ReaimMissionPlan plan = PlanFromFixture(fixture, targetName);
            Planet launch = Kerbin();
            Planet target = targetName == "Moho" ? Moho() : Eeloo();

            double recTof = plan.RecordedTransferTofSeconds;
            double synodic = TransferWindowMath.SynodicPeriodSeconds(launch.Period, target.Period);
            double d0, cadence;
            if (windowSet == "synodic")
            {
                d0 = plan.RecordedDepartureUT;
                cadence = cadenceSynodics * synodic;
            }
            else if (targetName == "Moho")
            {
                d0 = MohoLoopD0;
                cadence = MohoLoopCadence;
                Assert.InRange(recTof - MohoRecordedTof, -1.0, 1.0);
            }
            else
            {
                d0 = EelooD0;
                cadence = EelooLoopCadence;
                Assert.InRange(recTof - EelooRecordedTof, -100.0, 100.0);
                Assert.InRange(cadence / synodic, 4.9999, 5.0001);
            }
            double geomTof = TransferWindowMath.HohmannTransferTimeSeconds(launch.Sma, target.Sma, SunMu);
            IReadOnlyList<double> candidates = ReaimTofSearch.BuildCandidateTofs(recTof, geomTof, target.Ecc);

            // The recorded leg's own v-infinity (the heliocentric leg against the launch body).
            double recordedLegVInf = double.NaN;
            if (BallisticExtrapolator.TwoBodyOrbit.TryCreateFromSegmentStoredFrame(
                    plan.HeliocentricLeg, SunMu, out var recLeg))
            {
                recLeg.GetStateAtUT(plan.RecordedDepartureUT, out _, out Vector3d vLeg);
                launch.State(plan.RecordedDepartureUT, out _, out Vector3d vK);
                recordedLegVInf = (vLeg.xzy - vK).magnitude;
            }
            Synth w0 = Synthesize(launch, target, d0, recTof);
            Assert.Null(w0.Fail);
            double vInfRef = w0.VInf;

            var sb = new StringBuilder();
            sb.AppendLine(string.Format(IC,
                "{0} ({1} windows): parkDeparture={2} d0={3:F1} recTof={4:F1} geomTof={5:F1} synodic={6:F1} cadence={7:F1} "
                + "candidates={8} band=+-{9:F3} recordedLegVInf={10:F1} window0VInf={11:F1} helioLegInc={12:F2}",
                targetName, windowSet, plan.DepartedFromHeliocentricPark, d0, recTof, geomTof, synodic, cadence,
                candidates.Count, ReaimTofSearch.HalfWidthFraction(target.Ecc), recordedLegVInf,
                vInfRef, plan.HeliocentricLeg.inclination));

            int step0 = 0, banded = 0, faithful = 0, bracketed = 0, repinRetains = 0;
            int vinfFound = 0, vinfWithinDay = 0;
            double vMin = double.MaxValue, vMax = 0.0, worstMiss = 0.0;
            var shifts = new List<double>();
            for (int k = 0; k < Windows; k++)
            {
                double dk = d0 + k * cadence;
                WindowPick pick = Pick(launch, target, dk, candidates);
                if (pick.Used == 0) step0++; else if (pick.Used > 0) banded++; else faithful++;
                bracketed += pick.BracketedSolves;
                repinRetains += pick.RepinMissRetains;
                double miss = pick.Used < 0 ? double.NaN : MissAtRecordedArrivalSoi(target, pick.Accepted, recTof);
                if (pick.Used >= 0 && miss > worstMiss) worstMiss = miss;
                if (pick.Used == 0)
                {
                    vMin = Math.Min(vMin, pick.Accepted.VInf);
                    vMax = Math.Max(vMax, pick.Accepted.VInf);
                }

                List<double> roots = minWindowsWithNoNearbyFixedVInf < 0 ? new List<double>()
                    : FixedVInfTofs(launch, target, dk, vInfRef, 0.3 * recTof, 2.5 * recTof, 440);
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
                    "  w{0,2} pick:{1} tofOff={2} step0Fail={3} missAtRecArrival={4}soi ecc={5} vInf={6} tilt={7} route={8}"
                    + " | fixedVInf roots={9} nearestShift={10}s",
                    k,
                    pick.Used < 0 ? "FAITHFUL(" + pick.LastFail + ")" : "c" + pick.Used.ToString(IC),
                    pick.Used < 0 ? "-" : F((candidates[pick.Used] / recTof - 1.0) * 100.0, "+0.0;-0.0;0.0") + "%",
                    pick.Step0Fail ?? "-",
                    pick.Used < 0 ? "-" : F(miss, "F1"),
                    pick.Used < 0 ? "-" : F(pick.Accepted.Ecc, "F3"),
                    pick.Used < 0 ? "-" : F(pick.Accepted.VInf, "F0"),
                    pick.Used < 0 ? "-" : pick.Accepted.Tilt,
                    pick.Used < 0 ? "-" : pick.Accepted.Route.ToString(),
                    rootText,
                    double.IsNaN(nearest) ? "-" : F(nearest, "F0")));
            }
            shifts.Sort();
            sb.AppendLine(string.Format(IC,
                "  SUMMARY {0} ({1}): step0={2} banded={3} faithful={4} of {5}; worstMissAtRecordedArrival={6:F4}soi;"
                + " bracketed solves={7}; repin-miss retains={8}",
                targetName, windowSet, step0, banded, faithful, Windows, worstMiss, bracketed, repinRetains));
            sb.AppendLine(string.Format(IC,
                "  SUMMARY {0} ({1}): step-0 vInf range={2:F0}..{3:F0} m/s against {4:F0};"
                + " fixedVInf: a transfer in {5} of {6}, within one Kerbin day of the recorded arrival in {7},"
                + " median |shift|={8:F0}s max={9:F0}s",
                targetName, windowSet, vMin, vMax, vInfRef, vinfFound, Windows, vinfWithinDay,
                shifts.Count == 0 ? double.NaN : shifts[shifts.Count / 2],
                shifts.Count == 0 ? double.NaN : shifts[shifts.Count - 1]));
            output.WriteLine(sb.ToString());

            // Every window takes the recorded time of flight (candidate 0), so the drawn leg ends on
            // the target at the recorded arrival: well inside its SOI.
            Assert.Equal(Windows, step0);
            Assert.True(worstMiss < 1.0, "worst miss at the recorded arrival " + F(worstMiss, "F4") + " SOI radii");
            // A transfer with the recorded v-infinity that also arrives within a Kerbin day of the
            // recorded arrival is missing in at least this many windows (measured: Moho 6, Eeloo
            // 19): the reason the plan does not select the transfer by v-infinity.
            if (minWindowsWithNoNearbyFixedVInf < 0)
                return;
            Assert.True(Windows - vinfWithinDay >= minWindowsWithNoNearbyFixedVInf,
                "fixed v-infinity within a day in " + vinfWithinDay.ToString(IC) + " windows");
        }

    }
}
