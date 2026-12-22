using System;
using System.Collections.Generic;
using System.Linq;
using Xunit;

namespace Parsek.Tests
{
    // Phase A of the zero-drift per-window reschedule (docs/dev/plans/zero-drift-reschedule.md):
    // the PURE solver - NextJointNearCoincidenceUT / TryFindNextScheduleK / TryBuildRelaunchSchedule
    // / MissionRelaunchSchedule. No engine wiring is exercised here. Each test states the regression
    // it guards. The synthetic dominant=100 / dropped=31 / tol=2 case is fully hand-checkable
    // (7k mod 31); the stock Kerbin-rotation + Mun-orbit case guards the realistic magnitudes +
    // non-accumulation.
    [Collection("Sequential")]
    public class MissionZeroDriftScheduleTests : IDisposable
    {
        private readonly List<string> logLines = new List<string>();

        public MissionZeroDriftScheduleTests()
        {
            ParsekLog.ResetTestOverrides();
            ParsekLog.SuppressLogging = false;
            ParsekLog.TestSinkForTesting = line => logLines.Add(line);
            MissionPeriodicity.SuppressLogging = false;
        }

        public void Dispose()
        {
            ParsekLog.ResetTestOverrides();
            ParsekLog.SuppressLogging = true;
            MissionPeriodicity.SuppressLogging = false;
        }

        // Stock-like values (Kerbin sidereal day, Mun orbit).
        private const double KerbinRotation = 21549.425;
        private const double MunOrbit = 138984.38;

        private sealed class FakeBodyInfo : IBodyInfo
        {
            public double RotationPeriod(string b) => double.NaN;
            public double OrbitPeriod(string b) => double.NaN;
            public string ReferenceBodyName(string b) => null;
            public double SoiRadius(string b) => double.NaN;
            public double OrbitalVelocity(string b) => double.NaN;
            public double GravParameter(string b) => double.NaN;
            public double Radius(string b) => 6.0e5;
            public bool TryGetVesselOrbit(uint pid, string recordedVesselGuid, out double periodSeconds, out string orbitBodyName)
            { periodSeconds = double.NaN; orbitBodyName = null; return false; }
        }

        private static PhaseConstraint Rotation(string body, double period, double offset = 0.0)
            => new PhaseConstraint { Kind = ConstraintKind.Rotation, BodyName = body,
                PeriodSeconds = period, PhaseOffsetSeconds = offset, RelativeToParent = false };

        private static PhaseConstraint Orbital(string body, double period, double offset = 0.0,
            bool crossParent = false)
            => new PhaseConstraint { Kind = ConstraintKind.Orbital, BodyName = body,
                PeriodSeconds = period, PhaseOffsetSeconds = offset, RelativeToParent = crossParent };

        private static PhaseConstraint VesselOrbital(string body, double period, double offset = 0.0,
            uint pid = 4242)
            => new PhaseConstraint { Kind = ConstraintKind.VesselOrbital, BodyName = body,
                PeriodSeconds = period, PhaseOffsetSeconds = offset, AnchorVesselPid = pid };

        // ===================== NextJointNearCoincidenceUT: synthetic, hand-checkable =====================

        [Fact]
        public void NextJoint_Synthetic_ChainsTheWithinTolWindows_NonUniformNonAccumulating()
        {
            // Guards the core rule: dominant=100 locked exactly, dropped period=31, tol=2. The
            // within-tol k (residual <= 2) are 9, 13, 18, 22 (verify 7k mod 31 by hand). Chaining
            // NextJointNearCoincidenceUT from each launch must yield UT 900, 1300, 1800, 2200 -
            // NON-UNIFORM intervals 400, 500, 400 - and each residual stays <= tol (non-accumulating).
            double[] dropped = { 31.0 };
            double[] tol = { 2.0 };

            double l0 = MissionPeriodicity.NextJointNearCoincidenceUT(
                0.0, 0.0, 100.0, dropped, tol, 100, out double r0, out bool w0);
            Assert.Equal(900.0, l0, 6);
            Assert.True(w0);
            Assert.True(r0 <= 2.0);

            double l1 = MissionPeriodicity.NextJointNearCoincidenceUT(
                l0, 0.0, 100.0, dropped, tol, 100, out double r1, out bool w1);
            Assert.Equal(1300.0, l1, 6);
            Assert.True(w1);
            Assert.True(r1 <= 2.0);

            double l2 = MissionPeriodicity.NextJointNearCoincidenceUT(
                l1, 0.0, 100.0, dropped, tol, 100, out double r2, out bool w2);
            Assert.Equal(1800.0, l2, 6);
            Assert.True(w2);

            double l3 = MissionPeriodicity.NextJointNearCoincidenceUT(
                l2, 0.0, 100.0, dropped, tol, 100, out double r3, out bool w3);
            Assert.Equal(2200.0, l3, 6);
            Assert.True(w3);

            // Non-uniform: 400, 500, 400.
            Assert.Equal(400.0, l1 - l0, 6);
            Assert.Equal(500.0, l2 - l1, 6);
            Assert.Equal(400.0, l3 - l2, 6);
        }

        [Fact]
        public void NextJoint_BoundedBestFallback_WhenNoWithinTolInWindow()
        {
            // Guards: with a tolerance tighter than any residual in the look-ahead window, the search
            // returns the bounded-best (min worst-dropped-residual) launch, withinTolerance=false,
            // never throws. From kStart=1 over 8 multiples the residuals are 7,14,10,3,4,11,13,6 ->
            // min at k=4 (residual 3) -> UT 400.
            double[] dropped = { 31.0 };
            double[] tol = { 0.5 };
            double l = MissionPeriodicity.NextJointNearCoincidenceUT(
                0.0, 0.0, 100.0, dropped, tol, 8, out double resid, out bool within);
            Assert.Equal(400.0, l, 6);
            Assert.False(within);
            Assert.Equal(3.0, resid, 6);
        }

        [Fact]
        public void NextJoint_DoesNotReturnTheLaunchAtAfterUT()
        {
            // Guards: afterUT landing exactly on a launch (k=9, UT 900) advances past it (next is
            // k=13, UT 1300), never re-returns the same launch.
            double[] dropped = { 31.0 };
            double[] tol = { 2.0 };
            double next = MissionPeriodicity.NextJointNearCoincidenceUT(
                900.0, 0.0, 100.0, dropped, tol, 100, out _, out _);
            Assert.Equal(1300.0, next, 6);
        }

        [Fact]
        public void NextJoint_DegenerateDominantPeriod_ReturnsNaN()
        {
            // Guards: a zero / NaN / infinite dominant period yields NaN (no schedule), no divide-by-zero.
            double[] dropped = { 31.0 };
            double[] tol = { 2.0 };
            Assert.True(double.IsNaN(MissionPeriodicity.NextJointNearCoincidenceUT(
                0.0, 0.0, 0.0, dropped, tol, 16, out _, out _)));
            Assert.True(double.IsNaN(MissionPeriodicity.NextJointNearCoincidenceUT(
                0.0, 0.0, double.NaN, dropped, tol, 16, out _, out _)));
            Assert.True(double.IsNaN(MissionPeriodicity.NextJointNearCoincidenceUT(
                0.0, double.NaN, 100.0, dropped, tol, 16, out _, out _)));
        }

        // ===================== TryFindNextScheduleK: tolerance boundary =====================

        [Fact]
        public void FindNextK_ToleranceBoundary_FlipsWithinTolerance()
        {
            // Guards the green/amber threshold: searching from k=10, the first candidate with the
            // smallest k that could be within-tol is k=13 (residual exactly 2). tol=2 -> within;
            // tol=1.9 -> not within (falls to bounded-best, still k=13 as the min-residual, residual 2).
            double[] dropped = { 31.0 };

            bool ok1 = MissionPeriodicity.TryFindNextScheduleK(
                100.0, dropped, new double[] { 2.0 }, 10, 10, out long k1, out double r1, out bool w1);
            Assert.True(ok1);
            Assert.Equal(13, k1);
            Assert.True(w1);
            Assert.Equal(2.0, r1, 6);

            bool ok2 = MissionPeriodicity.TryFindNextScheduleK(
                100.0, dropped, new double[] { 1.9 }, 10, 10, out long k2, out double r2, out bool w2);
            Assert.True(ok2);
            Assert.Equal(13, k2);       // bounded-best is still the min-residual k
            Assert.False(w2);            // but not within the tighter tolerance
            Assert.Equal(2.0, r2, 6);
        }

        [Fact]
        public void FindNextK_NonPositiveLookahead_ReturnsFalse()
        {
            Assert.False(MissionPeriodicity.TryFindNextScheduleK(
                100.0, new double[] { 31.0 }, new double[] { 2.0 }, 1, 0, out _, out _, out _));
        }

        // ===================== Stock Mun case: realistic magnitudes + non-accumulation =====================

        [Fact]
        public void MunCase_ZeroDrift_NeverWorseThanFixedCadence_AndDoesNotAccumulate()
        {
            // Guards the actual zero-drift property on the real case: the per-launch dropped residual
            // (Kerbin pad rotation) over the first many relaunches stays bounded and never exceeds the
            // best fixed multiple (m=9 -> ~993 s), whereas a FIXED cadence at m=9 accumulates
            // (~993, ~1986, ~2978, ... s). We compare the two residual streams directly.
            double[] dropped = { KerbinRotation };
            double tolRot = KerbinRotation * (0.25 / 360.0);
            double[] tol = { tolRot };

            // Zero-drift schedule: chain NextJointNearCoincidenceUT for N relaunches from UT0=0.
            const int n = 12;
            double after = 0.0;
            double zeroDriftWorst = 0.0;
            for (int i = 0; i < n; i++)
            {
                double l = MissionPeriodicity.NextJointNearCoincidenceUT(
                    after, 0.0, MunOrbit, dropped, tol, 4096, out double resid, out _);
                Assert.False(double.IsNaN(l));
                Assert.True(l > after);                     // strictly increasing
                if (resid > zeroDriftWorst) zeroDriftWorst = resid;
                after = l;
            }

            // Fixed cadence m=9 (the Phase-2 result): launches at k=9,18,27,... pad residuals grow.
            double fixedWorst = 0.0;
            for (int i = 1; i <= n; i++)
            {
                double resid = MissionPeriodicity.CircularPhaseError(9L * i * MunOrbit, KerbinRotation);
                if (resid > fixedWorst) fixedWorst = resid;
            }

            // Fixed cadence drifts to well over a thousand seconds; zero-drift stays far smaller.
            Assert.True(fixedWorst > 2000.0,
                "fixed-cadence m=9 should accumulate past 2000 s, was " + fixedWorst);
            Assert.True(zeroDriftWorst < fixedWorst,
                "zero-drift worst residual " + zeroDriftWorst + " should be < fixed " + fixedWorst);
            // The first fixed multiple (m=9) residual is ~993 s; zero-drift's best window beats it.
            double fixedM9 = MissionPeriodicity.CircularPhaseError(9.0 * MunOrbit, KerbinRotation);
            Assert.True(zeroDriftWorst <= fixedM9 + 1e-6,
                "zero-drift worst " + zeroDriftWorst + " should be <= the best fixed multiple " + fixedM9);
        }

        [Fact]
        public void Schedule_NCycleResolve_ResidualBoundedNoAccumulation()
        {
            // 4.1 (INV-1 + INV-8). Phase A hardening: the EXISTING non-accumulation test
            // (MunCase_ZeroDrift_NeverWorseThanFixedCadence_AndDoesNotAccumulate above) chains the
            // NextJointNearCoincidenceUT HELPER directly; this test exercises the SAME stock
            // Kerbin-rotation + Mun-orbit math but THROUGH the assembled MissionRelaunchSchedule
            // object (TryResolveActiveLaunch / NextLaunchAfter) over many resolves - the gap the
            // helper chain does not cover (the consumed schedule object across the consumption API).
            //
            // The schedule anchors on the Mun orbit and drops the Kerbin pad rotation (the same
            // shape Schedule_Deterministic_TwoIndependentBuildsResolveIdentically builds). ut0 == 0,
            // so a resolved launchUT is k*MunOrbit directly; the anchor (Mun) residual is exactly 0
            // and the OTHER-constraint residual is CircularPhaseError(launchUT, KerbinRotation).
            //
            // CAVEAT (plan R2 / INV-1): the "<= the m=9 fixed residual (~993 s)" bound is the
            // WITHIN-TOLERANCE 2-constraint stock Mun case. That is exactly this fixture: every
            // resolved launch finds a within-tolerance window (asserted below), so the oracle is
            // scoped to the proven within-tol set per R2(i). The residual is BOUNDED (stays under
            // the rotation tolerance, ~15 s) and does NOT monotonically grow like a fixed-cadence
            // 993, 1986, 2978 s drift.
            double tolRot = KerbinRotation * (0.25 / 360.0);
            var schedule = new MissionRelaunchSchedule(
                ut0: 0.0, anchorPeriod: MunOrbit,
                otherPeriods: new double[] { KerbinRotation },
                otherTolerances: new double[] { tolRot },
                floorUT: 5000.0, lookaheadMultiples: 4096);
            Assert.False(double.IsNaN(schedule.FirstLaunchUT));

            // INV-8: a resolve at a pre-first-launch UT returns NO active launch. FirstLaunchUT sits
            // far after ut0 (the first faithful Mun window past the floor), so any UT below it parks.
            Assert.True(schedule.FirstLaunchUT > 5000.0);
            Assert.False(schedule.TryResolveActiveLaunch(1000.0, out _, out _));
            Assert.False(schedule.TryResolveActiveLaunch(5000.0, out _, out _));

            // The best fixed multiple (m=9) residual - the bound the zero-drift schedule must beat.
            double fixedM9 = MissionPeriodicity.CircularPhaseError(9.0 * MunOrbit, KerbinRotation);

            const int K = 80; // >= 64
            double worst = 0.0;
            double prevLaunch = double.NegativeInfinity;
            long prevIndex = -1;
            var resids = new List<double>();

            double launchUT = schedule.FirstLaunchUT;
            for (int k = 0; k < K; k++)
            {
                // Resolve THROUGH the schedule object: at the launch instant the active launch is the
                // launch itself, at the 0-based list index k (NOT a negative dense cycle index).
                Assert.True(schedule.TryResolveActiveLaunch(launchUT, out double activeUT, out long idx),
                    "resolve at launch " + k + " (UT " + launchUT + ") should find an active launch");
                Assert.Equal(launchUT, activeUT, 6);
                Assert.True(idx >= 0, "list index is 0-based, never negative; was " + idx);
                Assert.True(idx > prevIndex, "list index strictly increasing");
                Assert.True(launchUT > prevLaunch, "launches strictly increasing (monotonic schedule)");
                prevIndex = idx;
                prevLaunch = launchUT;

                // Anchor (Mun) residual is exactly 0 at every launch: launchUT == k'*MunOrbit (ut0=0).
                double anchorResid = MissionPeriodicity.CircularPhaseError(launchUT, MunOrbit);
                Assert.Equal(0.0, anchorResid, 3);

                // Other-constraint (Kerbin rotation) residual: the quantity that must NOT accumulate.
                double otherResid = MissionPeriodicity.CircularPhaseError(launchUT - 0.0, KerbinRotation);
                resids.Add(otherResid);
                if (otherResid > worst) worst = otherResid;

                // Each resolved launch is a WITHIN-TOLERANCE window (the proven 2-constraint set).
                Assert.True(otherResid <= tolRot + 1e-6,
                    "launch " + k + " other-residual " + otherResid + " should be within tol " + tolRot);

                // Step to the next scheduled launch via the schedule object's UI/warp target API.
                launchUT = schedule.NextLaunchAfter(launchUT);
                Assert.False(double.IsNaN(launchUT), "schedule must produce launch " + (k + 1) + " within the cap");
            }

            // Bounded: the worst other-residual stays FAR below the fixed-cadence m=9 drift (~993 s),
            // and below the rotation tolerance the schedule selects on.
            Assert.True(worst <= fixedM9 + 1e-6,
                "zero-drift worst residual " + worst + " should be <= the m=9 fixed residual " + fixedM9);
            Assert.True(worst <= tolRot + 1e-6,
                "every resolved launch is within tolerance, so worst " + worst + " <= tol " + tolRot);

            // NOT monotonically increasing: a fixed cadence would grow 993, 1986, 2978, ...; the
            // zero-drift schedule's residual stream rises and falls within the band. At least one
            // consecutive pair must DECREASE (proves it is not an accumulating ramp).
            bool sawDecrease = false;
            for (int i = 1; i < resids.Count; i++)
                if (resids[i] < resids[i - 1] - 1e-9) { sawDecrease = true; break; }
            Assert.True(sawDecrease,
                "the per-launch residual must not monotonically accumulate (a fixed cadence would)");
        }

        // ===================== TryBuildRelaunchSchedule: gating =====================

        [Fact]
        public void BuildSchedule_MultiDistinctPeriod_BuildsSchedule()
        {
            // Guards: a phase-locked multi-constraint config with distinct periods (Mun intercept +
            // Kerbin rotation) DOES get a schedule, anchored at or after the floor.
            var constraints = new List<PhaseConstraint>
            {
                Rotation("Kerbin", KerbinRotation),
                Orbital("Mun", MunOrbit)
            };
            bool ok = MissionPeriodicity.TryBuildRelaunchSchedule(
                constraints, Support.Supported, ut0: 0.0, floorUT: 1000.0, new FakeBodyInfo(),
                out MissionRelaunchSchedule schedule);
            Assert.True(ok);
            Assert.NotNull(schedule);
            Assert.False(double.IsNaN(schedule.FirstLaunchUT));
            Assert.True(schedule.FirstLaunchUT >= 1000.0);   // first-play floor honored
        }

        [Fact]
        public void BuildSchedule_SingleConstraint_NoSchedule()
        {
            // Guards: a single-constraint config does not drift (uniform schedule == fixed cadence),
            // so no schedule is attached.
            var constraints = new List<PhaseConstraint> { Orbital("Mun", MunOrbit) };
            bool ok = MissionPeriodicity.TryBuildRelaunchSchedule(
                constraints, Support.Supported, 0.0, 0.0, new FakeBodyInfo(), out var schedule);
            Assert.False(ok);
            Assert.Null(schedule);
        }

        [Fact]
        public void BuildSchedule_TidalCollapse_NoSchedule()
        {
            // Guards: when all dropped constraints share the dominant period (tidal lock), they line
            // up at every window -> no drift -> no schedule.
            var constraints = new List<PhaseConstraint>
            {
                Rotation("Mun", MunOrbit),    // tidally locked: rotation == orbit period
                Orbital("Mun", MunOrbit)
            };
            bool ok = MissionPeriodicity.TryBuildRelaunchSchedule(
                constraints, Support.Supported, 0.0, 0.0, new FakeBodyInfo(), out var schedule);
            Assert.False(ok);
            Assert.Null(schedule);
        }

        [Fact]
        public void BuildSchedule_Unsupported_NoSchedule()
        {
            // Guards: an unsupported config (cross-parent / rendezvous) never gets a schedule.
            var constraints = new List<PhaseConstraint>
            {
                Rotation("Kerbin", KerbinRotation),
                Orbital("Duna", 17315400.0, crossParent: true)
            };
            bool ok = MissionPeriodicity.TryBuildRelaunchSchedule(
                constraints, Support.UnsupportedCrossParent, 0.0, 0.0, new FakeBodyInfo(),
                out var schedule);
            Assert.False(ok);
            Assert.Null(schedule);
        }

        [Fact]
        public void BuildSchedule_DegenerateDroppedPeriod_FilteredWithWarn()
        {
            // Guards: a NaN dropped period is FILTERED (not read as spuriously satisfied) with a Warn.
            // Here the only dropped constraint is degenerate, so after filtering there is nothing to
            // drift against -> no schedule, and a Warn is emitted.
            var constraints = new List<PhaseConstraint>
            {
                Orbital("Mun", MunOrbit),
                Rotation("Bad", double.NaN)
            };
            bool ok = MissionPeriodicity.TryBuildRelaunchSchedule(
                constraints, Support.Supported, 0.0, 0.0, new FakeBodyInfo(), out var schedule);
            Assert.False(ok);
            Assert.Null(schedule);
            Assert.Contains(logLines, l =>
                l.Contains("[MissionPeriodicity]") && l.Contains("degenerate") && l.Contains("filtered"));
        }

        // ===================== MissionRelaunchSchedule: resolution =====================

        [Fact]
        public void Schedule_ResolveActiveLaunch_ParkedBeforeFirst_ThenResolvesAndExtends()
        {
            // Guards the consumption contract: parked before L_0; the active launch is the largest
            // scheduled launch <= currentUT; lazily extends for a far-future currentUT; monotonic.
            // Synthetic case (dominant=100, dropped=31, tol=2): launches at UT 900,1300,1800,2200,...
            var schedule = new MissionRelaunchSchedule(
                0.0, 100.0, new double[] { 31.0 }, new double[] { 2.0 }, floorUT: 0.0,
                lookaheadMultiples: 100);
            Assert.Equal(900.0, schedule.FirstLaunchUT, 6);

            // Parked before the first launch.
            Assert.False(schedule.TryResolveActiveLaunch(500.0, out _, out _));

            // Exactly on the first launch.
            Assert.True(schedule.TryResolveActiveLaunch(900.0, out double a0, out long c0));
            Assert.Equal(900.0, a0, 6);
            Assert.Equal(0, c0);

            // Between L_1 and L_2 -> active is L_1 (1300).
            Assert.True(schedule.TryResolveActiveLaunch(1500.0, out double a1, out long c1));
            Assert.Equal(1300.0, a1, 6);
            Assert.Equal(1, c1);

            // Far-future warp: extends the cache and resolves correctly (active is the launch just
            // below currentUT, still increasing).
            Assert.True(schedule.TryResolveActiveLaunch(100000.0, out double aFar, out long cFar));
            Assert.True(aFar <= 100000.0);
            Assert.True(cFar > 1);
        }

        [Fact]
        public void Schedule_NextLaunchAfter_TargetsTheNextScheduledRelaunch()
        {
            // Guards the UI countdown / warp target: the next scheduled launch strictly after now.
            var schedule = new MissionRelaunchSchedule(
                0.0, 100.0, new double[] { 31.0 }, new double[] { 2.0 }, 0.0, 100);
            Assert.Equal(900.0, schedule.NextLaunchAfter(0.0), 6);     // parked -> first launch
            Assert.Equal(1300.0, schedule.NextLaunchAfter(900.0), 6);  // strictly after L_0
            Assert.Equal(1800.0, schedule.NextLaunchAfter(1500.0), 6); // next after a between-time
        }

        [Fact]
        public void Schedule_MinIntervalSeconds_ReflectsTheShortestProbeInterval()
        {
            // Guards the overlap gate input: min interval over the eager prefix. Synthetic intervals
            // are 400,500,400,... so the min is 400.
            var schedule = new MissionRelaunchSchedule(
                0.0, 100.0, new double[] { 31.0 }, new double[] { 2.0 }, 0.0, 100);
            Assert.Equal(400.0, schedule.MinIntervalSeconds, 6);
        }

        [Fact]
        public void Schedule_MaxIntervalSeconds_ReflectsTheLongestProbeInterval()
        {
            // Guards the period-cell RANGE high end: the max gap over the SAME eager prefix the min /
            // average sample. For this geometry the prefix's longest gap is 900s (vs the 400s min from
            // Schedule_MinIntervalSeconds_ReflectsTheShortestProbeInterval), and the max is always
            // >= the min.
            var schedule = new MissionRelaunchSchedule(
                0.0, 100.0, new double[] { 31.0 }, new double[] { 2.0 }, 0.0, 100);
            Assert.Equal(900.0, schedule.MaxIntervalSeconds, 6);
            Assert.True(schedule.MaxIntervalSeconds >= schedule.MinIntervalSeconds);
        }

        [Fact]
        public void Schedule_MaxIntervalSeconds_DegenerateInputs_NaN()
        {
            // A degenerate anchor period yields no launches and no measurable interval -> NaN, matching
            // MinIntervalSeconds.
            var schedule = new MissionRelaunchSchedule(
                0.0, 0.0, new double[] { 31.0 }, new double[] { 2.0 }, 0.0, 100);
            Assert.True(double.IsNaN(schedule.MaxIntervalSeconds));
        }

        [Fact]
        public void Schedule_FutureDatedUT0_FirstLaunchAtOrAfterFloor()
        {
            // Guards future-dated recordings (UT0 > live, e.g. after a career rewind): L_0 is the
            // first faithful window at or after the floor, never before it.
            var schedule = new MissionRelaunchSchedule(
                ut0: 1_000_000.0, anchorPeriod: 100.0,
                otherPeriods: new double[] { 31.0 }, otherTolerances: new double[] { 2.0 },
                floorUT: 1_005_000.0, lookaheadMultiples: 200);
            Assert.False(double.IsNaN(schedule.FirstLaunchUT));
            Assert.True(schedule.FirstLaunchUT >= 1_005_000.0);
        }

        [Fact]
        public void Schedule_DegenerateInputs_NoFirstLaunch()
        {
            // Guards: a degenerate dominant period yields no first launch (NaN), so the builder rejects.
            var schedule = new MissionRelaunchSchedule(
                0.0, 0.0, new double[] { 31.0 }, new double[] { 2.0 }, 0.0, 100);
            Assert.True(double.IsNaN(schedule.FirstLaunchUT));
        }

        [Fact]
        public void Schedule_FloorUT_NaN_NoFirstLaunch()
        {
            // Guards the floorUT=NaN early-return branch.
            var schedule = new MissionRelaunchSchedule(
                0.0, 100.0, new double[] { 31.0 }, new double[] { 2.0 }, double.NaN, 100);
            Assert.True(double.IsNaN(schedule.FirstLaunchUT));
        }

        // ===================== Multiple dropped constraints (the headline multi-constraint path) ===

        [Fact]
        public void FindNextK_MultipleDistinctDroppedPeriods_WorstIsMax_AllWithinTol()
        {
            // Guards the multi-dropped path (worst = max over j; the per-constraint j<Count tolerance
            // check). dominant=100, dropped periods 31 and 23, tol 3 each. The chosen k must have BOTH
            // CircularPhaseError(100k,31) and CircularPhaseError(100k,23) within tol, the reported
            // residual is the MAX of the two, and it is the SMALLEST such k (cross-checked by brute force).
            double[] dropped = { 31.0, 23.0 };
            double[] tol = { 3.0, 3.0 };

            bool ok = MissionPeriodicity.TryFindNextScheduleK(
                100.0, dropped, tol, 1, 1000, out long k, out double resid, out bool within);
            Assert.True(ok);
            Assert.True(within);

            double e31 = MissionPeriodicity.CircularPhaseError(k * 100.0, 31.0);
            double e23 = MissionPeriodicity.CircularPhaseError(k * 100.0, 23.0);
            Assert.True(e31 <= 3.0);
            Assert.True(e23 <= 3.0);
            Assert.Equal(Math.Max(e31, e23), resid, 6);

            // Brute-force the smallest k>=1 with both within tol; must match.
            long expected = -1;
            for (long kk = 1; kk <= 1000 && expected < 0; kk++)
                if (MissionPeriodicity.CircularPhaseError(kk * 100.0, 31.0) <= 3.0
                    && MissionPeriodicity.CircularPhaseError(kk * 100.0, 23.0) <= 3.0)
                    expected = kk;
            Assert.Equal(expected, k);
        }

        [Fact]
        public void FindNextK_FewerTolerancesThanPeriods_MissingToleranceTreatedAsZero()
        {
            // Guards the j<droppedTolerances.Count fallback: a missing tolerance is treated as 0
            // (never within-tol unless an exact alignment happens). With a small look-ahead the
            // second period (tol 0) is never exactly aligned, so the search falls to bounded-best.
            double[] dropped = { 31.0, 23.0 };
            double[] tol = { 100.0 };  // tolerance only for the first; second is missing -> 0
            bool ok = MissionPeriodicity.TryFindNextScheduleK(
                100.0, dropped, tol, 1, 10, out _, out _, out bool within);
            Assert.True(ok);
            Assert.False(within); // the second constraint (tol 0) is not aligned in [1,10] -> bounded-best
        }

        // ===================== Safety cap + monotonicity =====================

        [Fact]
        public void Schedule_SafetyCap_ParksWithoutCrash_AndNextLaunchAfterIsNaN()
        {
            // Guards the MaxScheduleSteps CPU safety valve: a pathological tiny dominant period with a
            // tolerance nothing meets produces densely-spaced bounded-best launches, so a far-future
            // currentUT cannot be reached within the cap. The resolver must park (no crash, no infinite
            // loop), emit a Warn, and NextLaunchAfter must return NaN (not a past target).
            var schedule = new MissionRelaunchSchedule(
                0.0, 0.001, new double[] { 0.0007 }, new double[] { 1e-12 }, 0.0, 8);
            Assert.False(double.IsNaN(schedule.FirstLaunchUT));

            // currentUT astronomically beyond what MaxScheduleSteps launches at ~0.001 spacing can reach.
            Assert.True(schedule.TryResolveActiveLaunch(1e9, out double launchUT, out long parkedIdx));
            Assert.True(launchUT <= 1e9);
            Assert.False(double.IsNaN(launchUT)); // parked at the last cached launch

            Assert.True(double.IsNaN(schedule.NextLaunchAfter(1e9)));
            Assert.Contains(logLines, l =>
                l.Contains("[MissionPeriodicity]") && l.Contains("MaxScheduleSteps"));

            // 4.6 (INV-5a cap boundedness): once the MaxScheduleSteps cap is reached the cache cannot
            // grow further, so a SECOND far-future resolve (even further out) parks at the SAME last
            // cached launch + the SAME 0-based index - the resolver stays bounded and consistent
            // (no crash, no infinite extend, no past target) rather than churning per call. The
            // parked index is the last cached launch's 0-based position, which is <= MaxScheduleSteps.
            Assert.True(schedule.TryResolveActiveLaunch(2e9, out double launchUT2, out long parkedIdx2));
            Assert.Equal(launchUT, launchUT2, 6);
            Assert.Equal(parkedIdx, parkedIdx2);
            Assert.True(parkedIdx >= 0 && parkedIdx < MissionPeriodicity.MaxScheduleSteps,
                "the parked list index stays within the safety cap; was " + parkedIdx);
        }

        [Fact]
        public void Schedule_RepeatedAndDecreasingResolves_StayConsistent()
        {
            // Guards monotonic, stable resolution: after a far-future resolve grows the cache, resolving
            // an earlier UT still returns the correct (earlier) active launch, and re-resolving the same
            // UT is idempotent (the cache only grows, never shrinks).
            var schedule = new MissionRelaunchSchedule(
                0.0, 100.0, new double[] { 31.0 }, new double[] { 2.0 }, 0.0, 100);

            Assert.True(schedule.TryResolveActiveLaunch(50000.0, out double aFar, out long cFar));

            // 4.6 (INV-5a, far-future warp): a SINGLE far-future resolve returns the active launch
            // (the largest launch <= currentUT, idx its 0-based list index) in ONE call - no
            // per-launch replay catch-up. Synthetic 100/31 launches: 900, 1300, 1800, ...; at 50000
            // the active launch is 49600 at list index 79. The list index is 0-based, never negative.
            Assert.Equal(49600.0, aFar, 6);
            Assert.Equal(79, cFar);
            Assert.True(cFar >= 0, "list index is 0-based, never negative");
            Assert.True(aFar <= 50000.0);

            // INV-5a idempotence: a SECOND resolve at a NEARBY UT (still below the next launch, 50500)
            // returns the SAME active launch + index. The cache already covers this UT, so the
            // resolve hits the grown cache via binary search and does NOT re-extend.
            Assert.True(schedule.TryResolveActiveLaunch(50001.0, out double aNear, out long cNear));
            Assert.Equal(aFar, aNear, 6);
            Assert.Equal(cFar, cNear);

            // Now resolve an earlier time.
            Assert.True(schedule.TryResolveActiveLaunch(1500.0, out double aMid, out long cMid));
            Assert.Equal(1300.0, aMid, 6);
            Assert.Equal(1, cMid);
            Assert.True(aMid < aFar && cMid < cFar);
            // Idempotent: re-resolve the same earlier time.
            Assert.True(schedule.TryResolveActiveLaunch(1500.0, out double aMid2, out long cMid2));
            Assert.Equal(aMid, aMid2, 6);
            Assert.Equal(cMid, cMid2);
        }

        // ===================== Span-clock consumption (Phase B) =====================

        // A schedule with launches at UT 900, 1300, 1800, ... (synthetic 100/31 case), used to drive
        // the span clock. The span is 50 s, far shorter than the ~400 s relaunch interval, so the
        // clock parks (inter-cycle tail) between launches. Internal so the Flight==TS param-forwarding
        // parity sweep in MissionSpanClockTests reuses this single factory (4.2) instead of cloning it.
        internal static MissionRelaunchSchedule SyntheticSchedule()
            => new MissionRelaunchSchedule(
                0.0, 100.0, new double[] { 31.0 }, new double[] { 2.0 }, floorUT: 0.0,
                lookaheadMultiples: 100);

        [Fact]
        public void SpanClock_Scheduled_ParkedBeforeFirstLaunch()
        {
            var schedule = SyntheticSchedule();
            bool ok = GhostPlaybackLogic.TryComputeSpanLoopUT(
                500.0, phaseAnchorUT: 900.0, spanStartUT: 0.0, spanEndUT: 50.0, cadenceSeconds: 50.0,
                out _, out _, out _, schedule);
            Assert.False(ok); // before the first scheduled launch -> unresolved (render nothing)
        }

        [Fact]
        public void SpanClock_Scheduled_RendersDuringSpan_ThenParksInTailBetweenLaunches()
        {
            var schedule = SyntheticSchedule();

            // On the first launch (UT 900): phase 0 -> loopUT = spanStart, cycle 0, not tail.
            Assert.True(GhostPlaybackLogic.TryComputeSpanLoopUT(
                900.0, 900.0, 0.0, 50.0, 50.0, out double l0, out long c0, out bool tail0, schedule));
            Assert.Equal(0.0, l0, 6);
            Assert.Equal(0, c0);
            Assert.False(tail0);

            // 25 s into the first launch's span: loopUT = spanStart + 25, still rendering.
            Assert.True(GhostPlaybackLogic.TryComputeSpanLoopUT(
                925.0, 900.0, 0.0, 50.0, 50.0, out double lMid, out _, out bool tailMid, schedule));
            Assert.Equal(25.0, lMid, 6);
            Assert.False(tailMid);

            // 70 s in (past the 50 s span): parked at spanEnd, inter-cycle tail (render nothing).
            Assert.True(GhostPlaybackLogic.TryComputeSpanLoopUT(
                970.0, 900.0, 0.0, 50.0, 50.0, out double lTail, out _, out bool tailGap, schedule));
            Assert.Equal(50.0, lTail, 6);
            Assert.True(tailGap);

            // On the second scheduled launch (UT 1300): phase 0 again, cycle 1.
            Assert.True(GhostPlaybackLogic.TryComputeSpanLoopUT(
                1300.0, 900.0, 0.0, 50.0, 50.0, out double l1, out long c1, out bool tail1, schedule));
            Assert.Equal(0.0, l1, 6);
            Assert.Equal(1, c1);
            Assert.False(tail1);
        }

        [Fact]
        public void DecideUnitMemberRender_Scheduled_RenderInSpan_HiddenInTail_UnresolvedBeforeFirst()
        {
            var schedule = SyntheticSchedule();

            // Member window covers the whole span [0,50].
            var inSpan = GhostPlaybackLogic.DecideUnitMemberRender(
                925.0, 900.0, 0.0, 50.0, 50.0, 0.0, 50.0, out _, out _, out _, schedule);
            Assert.Equal(GhostPlaybackLogic.UnitMemberRenderDecision.Render, inSpan);

            var inGap = GhostPlaybackLogic.DecideUnitMemberRender(
                970.0, 900.0, 0.0, 50.0, 50.0, 0.0, 50.0, out _, out _, out _, schedule);
            Assert.Equal(GhostPlaybackLogic.UnitMemberRenderDecision.HiddenInterCycleTail, inGap);

            var beforeFirst = GhostPlaybackLogic.DecideUnitMemberRender(
                500.0, 900.0, 0.0, 50.0, 50.0, 0.0, 50.0, out _, out _, out _, schedule);
            Assert.Equal(GhostPlaybackLogic.UnitMemberRenderDecision.SpanClockUnresolved, beforeFirst);
        }

        [Fact]
        public void SpanClock_NullSchedule_ByteIdenticalToUniformPath()
        {
            // Guards no-regression: with a null schedule the uniform path is unchanged. anchor=1000,
            // span [0,100], cadence=100. At currentUT=1025 -> cycle 0, loopUT = 0 + 25 = 25.
            Assert.True(GhostPlaybackLogic.TryComputeSpanLoopUT(
                1025.0, 1000.0, 0.0, 100.0, 100.0, out double loopUT, out long cycle, out bool tail));
            Assert.Equal(25.0, loopUT, 6);
            Assert.Equal(0, cycle);
            Assert.False(tail);
            // Before the anchor -> unresolved (the uniform parked-before-anchor behavior).
            Assert.False(GhostPlaybackLogic.TryComputeSpanLoopUT(
                900.0, 1000.0, 0.0, 100.0, 100.0, out _, out _, out _));
            // Degenerate span -> unresolved (guards the reordered span<=0 check: both after-anchor and
            // before-anchor cases must still return false when span<=0, null schedule).
            Assert.False(GhostPlaybackLogic.TryComputeSpanLoopUT(
                1025.0, 1000.0, 0.0, 0.0, 100.0, out _, out _, out _));
            Assert.False(GhostPlaybackLogic.TryComputeSpanLoopUT(
                900.0, 1000.0, 0.0, 0.0, 100.0, out _, out _, out _));
        }

        [Fact]
        public void Schedule_Deterministic_TwoIndependentBuildsResolveIdentically()
        {
            // Guards the determinism the engine/UI separation relies on: two schedules built from the
            // SAME snapshotted inputs (e.g. the engine's LoopUnitSet and the UI's display mirror, or a
            // schedule re-derived after a save/reload) produce IDENTICAL launches, so the displayed
            // countdown can never drift from when the engine actually relaunches.
            var a = new MissionRelaunchSchedule(
                0.0, MunOrbit, new double[] { KerbinRotation },
                new double[] { KerbinRotation * (0.25 / 360.0) }, floorUT: 5000.0, lookaheadMultiples: 4096);
            var b = new MissionRelaunchSchedule(
                0.0, MunOrbit, new double[] { KerbinRotation },
                new double[] { KerbinRotation * (0.25 / 360.0) }, floorUT: 5000.0, lookaheadMultiples: 4096);

            Assert.Equal(a.FirstLaunchUT, b.FirstLaunchUT, 6);
            Assert.Equal(a.MinIntervalSeconds, b.MinIntervalSeconds, 6);
            foreach (double probe in new[] { 0.0, a.FirstLaunchUT, a.FirstLaunchUT + MunOrbit, 5e8 })
            {
                bool ra = a.TryResolveActiveLaunch(probe, out double la, out long ca);
                bool rb = b.TryResolveActiveLaunch(probe, out double lb, out long cb);
                Assert.Equal(ra, rb);
                if (ra)
                {
                    Assert.Equal(la, lb, 6);
                    Assert.Equal(ca, cb);
                }
                Assert.Equal(a.NextLaunchAfter(probe), b.NextLaunchAfter(probe), 6);
            }
        }

        // A fake that supplies the Mun's SOI radius + orbital velocity, so an Orbital constraint's
        // tolerance (SoiRadius/OrbitalVelocity) is the generous SOI-width value (~4475 s for the Mun),
        // far looser than the rotation tolerance (a fraction of a degree).
        private sealed class SoiFake : IBodyInfo
        {
            public double RotationPeriod(string b) => double.NaN;
            public double OrbitPeriod(string b) => double.NaN;
            public string ReferenceBodyName(string b) => null;
            public double SoiRadius(string b) => b == "Mun" ? 2429559.0 : double.NaN;
            public double OrbitalVelocity(string b) => b == "Mun" ? 543.0 : double.NaN;
            public double GravParameter(string b) => double.NaN;
            public double Radius(string b) => 6.0e5;
            public bool TryGetVesselOrbit(uint pid, string recordedVesselGuid, out double periodSeconds, out string orbitBodyName)
            { periodSeconds = double.NaN; orbitBodyName = null; return false; }
        }

        // ===================== Anchor = tightest band (max cadence) =====================

        [Fact]
        public void SelectAnchorConstraintIndex_PicksTightestBand_ThePadNotTheMun()
        {
            // Guards the max-cadence rule: the schedule anchors on the constraint with the SMALLEST duty
            // cycle (tolerance/period). The launch-pad rotation (tol ~0.25 deg) is far tighter than the
            // Mun intercept (tol ~ one SOI width), so the anchor is the ROTATION, not the longest-period
            // Mun. (The OLD wrong choice - longest period = the Mun - made windows ~3.5 years apart.)
            var constraints = new List<PhaseConstraint>
            {
                Orbital("Mun", MunOrbit),        // index 0: generous SOI tolerance
                Rotation("Kerbin", KerbinRotation) // index 1: tight rotation tolerance
            };
            int anchor = MissionPeriodicity.SelectAnchorConstraintIndex(constraints, new SoiFake());
            Assert.Equal(1, anchor); // the Kerbin rotation (tightest band), NOT the Mun
        }

        // ===================== M4a: VesselOrbital (station) in the zero-drift schedule =====================

        [Fact]
        public void SelectAnchorConstraintIndex_PadPlusStation_PicksThePad()
        {
            // M4a test 9 (duty ordering): the pad rotation's duty cycle (0.25deg/360 ~ 7.0e-4) is
            // tighter than the station's (1deg/360 ~ 2.8e-3), so the pad stays the exact-pinned
            // anchor for the canonical LKO-resupply shape and the station floats in tolerance.
            var constraints = new List<PhaseConstraint>
            {
                VesselOrbital("Kerbin", 1800.0),    // index 0: the station (looser band)
                Rotation("Kerbin", KerbinRotation)  // index 1: the pad (tightest band)
            };
            int anchor = MissionPeriodicity.SelectAnchorConstraintIndex(constraints, new FakeBodyInfo());
            Assert.Equal(1, anchor);
        }

        [Fact]
        public void Schedule_PadPlusStation_Commensurate_EveryPadWindowAligned()
        {
            // M4a test 10a: with the station period an exact divisor of the pad period, EVERY pad
            // window is station-aligned - the schedule launches at every k with residual 0.
            var constraints = new List<PhaseConstraint>
            {
                Rotation("Kerbin", 21600.0),
                VesselOrbital("Kerbin", 2160.0)
            };
            Assert.True(MissionPeriodicity.TryBuildRelaunchSchedule(
                constraints, Support.Supported, 0.0, 0.0, new FakeBodyInfo(),
                out MissionRelaunchSchedule schedule));

            Assert.Equal(21600.0, schedule.FirstLaunchUT, 6);             // k=1, residual 0
            Assert.Equal(43200.0, schedule.NextLaunchAfter(21600.0), 6);  // the very next pad window
            Assert.True(schedule.AllLaunchesWithinTolerance);
            Assert.Equal(0.0, schedule.WorstResidualSeconds, 6);
        }

        [Fact]
        public void Schedule_PadPlusStation_Incommensurate_StationWithinToleranceAtEveryLaunch()
        {
            // M4a test 10b: stock-like incommensurate pad/station periods. The schedule pins the
            // pad EXACTLY (every launch is ut0 + k*KerbinRotation) and every resolved launch puts
            // the station within ITS station-phase tolerance (3 degrees = period*3/360 = 15 s,
            // widened from 1 degree on 2026-06-11 playtest evidence) - the zero-drift machinery
            // handles the new kind with no special-casing.
            const double stationPeriod = 1800.0;
            double stationTol = stationPeriod * 3.0 / 360.0;
            var constraints = new List<PhaseConstraint>
            {
                Rotation("Kerbin", KerbinRotation),
                VesselOrbital("Kerbin", stationPeriod)
            };
            Assert.True(MissionPeriodicity.TryBuildRelaunchSchedule(
                constraints, Support.Supported, 0.0, 0.0, new FakeBodyInfo(),
                out MissionRelaunchSchedule schedule));

            double launch = schedule.FirstLaunchUT;
            Assert.False(double.IsNaN(launch));
            for (int i = 0; i < 4; i++)
            {
                double k = launch / KerbinRotation;
                Assert.Equal(Math.Round(k), k, 6);  // pad locked exactly at every launch
                double stationResidual = MissionPeriodicity.CircularPhaseError(launch, stationPeriod);
                Assert.True(stationResidual <= stationTol + 1e-9,
                    $"launch {i} station residual {stationResidual} exceeds tolerance {stationTol}");
                launch = schedule.NextLaunchAfter(launch);
                Assert.False(double.IsNaN(launch));
            }
            Assert.True(schedule.AllLaunchesWithinTolerance);
        }

        // ===================== Player throttle (launch less often than the max cadence) =====================

        [Fact]
        public void Schedule_NoThrottle_LaunchesEveryFaithfulWindow_MaxCadence()
        {
            // Guards: minSpacing=0 (default / Auto) launches at EVERY faithful window - the maximum
            // attainable cadence. Synthetic 100/31 faithful windows: 900, 1300, 1800, 2200, ...
            var schedule = new MissionRelaunchSchedule(
                0.0, 100.0, new double[] { 31.0 }, new double[] { 2.0 }, floorUT: 0.0,
                lookaheadMultiples: 100, minSpacingSeconds: 0.0);
            Assert.Equal(900.0, schedule.FirstLaunchUT, 6);
            Assert.Equal(1300.0, schedule.NextLaunchAfter(900.0), 6); // the very next faithful window
            Assert.Equal(1800.0, schedule.NextLaunchAfter(1300.0), 6);
        }

        [Fact]
        public void Schedule_PlayerThrottle_SkipsFaithfulWindowsToHonorPeriod()
        {
            // Guards the throttle: the player picks a LOWER cadence than the max, so the schedule skips
            // faithful windows. minSpacing=700: each relaunch is >= 700 past the prior, snapped to the
            // next faithful window. Faithful windows: 900,1300,1800,2200,3100,...; with the throttle the
            // schedule launches 900 -> 1800 (>= 900+700, skips 1300) -> 3100 (>= 1800+700, skips 2200).
            var schedule = new MissionRelaunchSchedule(
                0.0, 100.0, new double[] { 31.0 }, new double[] { 2.0 }, floorUT: 0.0,
                lookaheadMultiples: 100, minSpacingSeconds: 700.0);
            Assert.Equal(900.0, schedule.FirstLaunchUT, 6);             // L_0 unaffected by the throttle
            Assert.Equal(1800.0, schedule.NextLaunchAfter(900.0), 6);    // skipped 1300 (only 400 past 900)
            Assert.Equal(3100.0, schedule.NextLaunchAfter(1800.0), 6);   // skipped 2200 (only 400 past 1800)
            // Every scheduled gap honors the throttle.
            Assert.True(1800.0 - 900.0 >= 700.0);
            Assert.True(3100.0 - 1800.0 >= 700.0);
        }

        [Fact]
        public void UnitMemberOverlaps_ScheduleCarryingUnitWithSpanFlooredCadence_False()
        {
            // SCOPE, stated because the old name (LoopUnit_WithSchedule_IsNonOverlapping_Invariant)
            // overclaimed: this pins GhostPlaybackLogic.UnitMemberOverlaps on a HAND-BUILT unit whose
            // OverlapCadenceSeconds the test itself floors at the span. It says nothing about the
            // BUILDER, which is where the floor is actually decided. That production guarantee is
            // already pinned behaviourally by MissionPeriodicityTests.
            // Build_DriftingLongSpan_ThrottleFlooredAtSpan_NonOverlappingByConstruction, which drives
            // MissionLoopUnitBuilder.Build over a drifting Mun config whose span outruns every
            // faithful window gap and reds when the throttle loses its span floor.
            var schedule = SyntheticSchedule();
            double span = 50.0;
            var unit = new GhostPlaybackLogic.LoopUnit(
                ownerIndex: 0, memberIndices: new[] { 0 }, spanStartUT: 0.0, spanEndUT: span,
                cadenceSeconds: Math.Max(span, schedule.MinIntervalSeconds),
                phaseAnchorUT: schedule.FirstLaunchUT,
                overlapCadenceSeconds: Math.Max(span, schedule.MinIntervalSeconds),
                memberWindows: null, relaunchSchedule: schedule);
            Assert.NotNull(unit.RelaunchSchedule);
            Assert.False(GhostPlaybackLogic.UnitMemberOverlaps(unit));
            // The floor is a NO-OP for this fixture: the synthetic schedule relaunches about every
            // 400 s, well past the 50 s span, so Math.Max returns the schedule's own interval either
            // way. That is precisely why this cell cannot witness the floor. What it CAN witness is
            // that UnitMemberOverlaps is not a constant false: the same schedule-carrying unit with
            // an overlap cadence BELOW the span answers true.
            Assert.True(schedule.MinIntervalSeconds > span,
                "fixture note: the synthetic schedule's shortest interval already exceeds the span, " +
                "so the span floor does not bite here");
            var overlapping = new GhostPlaybackLogic.LoopUnit(
                ownerIndex: 0, memberIndices: new[] { 0 }, spanStartUT: 0.0, spanEndUT: span,
                cadenceSeconds: span * 0.5,
                phaseAnchorUT: schedule.FirstLaunchUT,
                overlapCadenceSeconds: span * 0.5,
                memberWindows: null, relaunchSchedule: schedule);
            Assert.True(GhostPlaybackLogic.UnitMemberOverlaps(overlapping));
        }

        // ===================== Transited-body rotation A/B mode (Drop / Loose / Tight) =====================

        [Fact]
        public void IsTransitedBodyRotation_OnlyNonLaunchBodyRotation()
        {
            // Guards which constraints the A/B mode governs: a Rotation of a body OTHER than the launch
            // body (a Mun landing), and ONLY that.
            Assert.True(MissionPeriodicity.IsTransitedBodyRotation(Rotation("Mun", MunOrbit), "Kerbin"));
            Assert.False(MissionPeriodicity.IsTransitedBodyRotation(Rotation("Kerbin", KerbinRotation), "Kerbin")); // the pad
            Assert.False(MissionPeriodicity.IsTransitedBodyRotation(Orbital("Mun", MunOrbit), "Kerbin"));            // not a rotation
            Assert.False(MissionPeriodicity.IsTransitedBodyRotation(Rotation("Mun", MunOrbit), null));               // no launch body
        }

        [Fact]
        public void ScheduleToleranceSecondsFor_LoosensOnlyTransitedBodyRotation_InLooseMode()
        {
            var fake = new SoiFake();
            var munRot = Rotation("Mun", MunOrbit);
            double tight = MissionPeriodicity.ScheduleToleranceSecondsFor(munRot, fake, "Kerbin", TransitedBodyRotationMode.Tight);
            double loose = MissionPeriodicity.ScheduleToleranceSecondsFor(munRot, fake, "Kerbin", TransitedBodyRotationMode.Loose);
            Assert.Equal(MunOrbit * (0.25 / 360.0), tight, 3);  // Tight = the normal 0.25 deg rotation tolerance
            Assert.Equal(MunOrbit * (5.0 / 360.0), loose, 3);   // Loose = 5 deg (TransitedBodyLooseRotationDegrees)
            Assert.True(loose > tight);
            // The launch-body (pad) rotation is NEVER loosened, even in Loose mode.
            var pad = Rotation("Kerbin", KerbinRotation);
            double padLoose = MissionPeriodicity.ScheduleToleranceSecondsFor(pad, fake, "Kerbin", TransitedBodyRotationMode.Loose);
            Assert.Equal(KerbinRotation * (0.25 / 360.0), padLoose, 3);
        }

        [Fact]
        public void TryBuildRelaunchSchedule_TransitedBodyRotationMode_TighterIsRarer_DropLtLooseLtTight()
        {
            // A land-and-return Mun config: pad rotation + Mun intercept + Mun LANDING rotation (tidally
            // locked, so its period == the Mun orbit). The mode sets the Mun-rotation tolerance: Drop
            // excludes it (only the Mun SOI tolerance, ~4474s, governs); Loose uses ~5 deg (~1930s);
            // Tight uses 0.25 deg (~96s). A tighter tolerance is a SUBSET of a looser one, so the FIRST
            // faithful window is strictly LATER (rarer) as the tolerance tightens. We compare the first
            // launch UT (a robust cadence proxy; the min-interval probe can coincide across modes). All
            // anchor on the pad (Kerbin).
            var constraints = new List<PhaseConstraint>
            {
                Rotation("Kerbin", KerbinRotation),
                Rotation("Mun", MunOrbit),   // tidally locked: rotation period == orbit period
                Orbital("Mun", MunOrbit)
            };
            var fake = new SoiFake();

            double FirstLaunch(TransitedBodyRotationMode mode)
            {
                bool ok = MissionPeriodicity.TryBuildRelaunchSchedule(
                    constraints, Support.Supported, ut0: 0.0, floorUT: 0.0, fake, out var sched,
                    minSpacingSeconds: 0.0, launchBodyName: "Kerbin", mode: mode);
                Assert.True(ok, $"schedule should build for mode {mode}");
                Assert.False(double.IsNaN(sched.FirstLaunchUT));
                return sched.FirstLaunchUT;
            }

            double fDrop = FirstLaunch(TransitedBodyRotationMode.Drop);
            double fLoose = FirstLaunch(TransitedBodyRotationMode.Loose);
            double fTight = FirstLaunch(TransitedBodyRotationMode.Tight);

            Assert.True(fDrop < fLoose, $"Drop first window {fDrop} should be < Loose {fLoose}");
            Assert.True(fLoose < fTight, $"Loose first window {fLoose} should be < Tight {fTight}");
        }

        // ===================== M-MIS-10 archetype 3: off-Kerbin (Mun) pad launch =====================
        // Every pre-existing fixture in this file anchors on a KERBIN pad. The zero-drift scheduler is
        // body-name-parametric by construction, but the 2026-07-06 verification sweep marked the
        // off-Kerbin pad launch AUTO-NONE: no test ever ran the schedule with a NON-Kerbin launch pad.
        // These pin the pad-anchoring contract for a Mun surface launch.

        // Mun sidereal rotation: tidally locked, == its orbit period.
        private const double MunRotation = 138984.38;

        [Fact]
        public void BuildSchedule_MunPad_LaunchesPinToMunRotationNotKerbinRotation()
        {
            // Guards: a Mun-pad mission (Rotation(Mun) pad + a station rendezvous in Mun orbit)
            // anchors the zero-drift schedule on the MUN pad rotation - every launch is an exact
            // whole multiple of Mun's rotation period, NOT of Kerbin's. Hand-checkable: with
            // T_station=2500 the station tolerance is 2500*(3/360) ~ 20.83s and
            // k*138984.38 mod 2500 first falls within it at k=32 (residual 0.16s), so the first
            // launch is 32*138984.38 = 4447500.16 - which sits 8318.6s away from the nearest
            // Kerbin-rotation multiple (a Kerbin-anchored schedule could never produce it).
            var constraints = new List<PhaseConstraint>
            {
                Rotation("Mun", MunRotation),                 // the pad (launch body = Mun)
                VesselOrbital("Mun", 2500.0)                  // a low-Mun-orbit station
            };
            var fake = new FakeBodyInfo();

            // The pad rotation has the tightest duty cycle (0.25deg/360 < station 3deg/360), so it
            // is the anchor regardless of ordering.
            int anchorIdx = MissionPeriodicity.SelectAnchorConstraintIndex(
                constraints, fake, launchBodyName: "Mun");
            Assert.Equal(0, anchorIdx);

            bool ok = MissionPeriodicity.TryBuildRelaunchSchedule(
                constraints, Support.Supported, ut0: 0.0, floorUT: 1000.0, fake,
                out MissionRelaunchSchedule schedule, minSpacingSeconds: 0.0,
                launchBodyName: "Mun");
            Assert.True(ok);
            Assert.NotNull(schedule);
            Assert.True(schedule.FirstLaunchUT >= 1000.0);

            Assert.Equal(32.0 * MunRotation, schedule.FirstLaunchUT, 3);
            Assert.True(schedule.AllLaunchesWithinTolerance);

            // Successive launches stay pinned to exact Mun-rotation multiples (zero drift off the
            // Mun pad), and never to Kerbin-rotation multiples.
            double launch = schedule.FirstLaunchUT;
            for (int i = 0; i < 3; i++)
            {
                double munResidual = Math.Abs(Math.IEEERemainder(launch, MunRotation));
                Assert.True(munResidual < 1e-3,
                    $"launch {launch} must be an exact Mun-rotation multiple (residual {munResidual})");

                double kerbinRem = launch % KerbinRotation;
                double kerbinDist = Math.Min(kerbinRem, KerbinRotation - kerbinRem);
                Assert.True(kerbinDist > 60.0,
                    $"launch {launch} must NOT sit on a Kerbin-rotation multiple " +
                    $"(distance {kerbinDist}s) - the schedule anchors on the Mun pad");

                launch = schedule.NextLaunchAfter(launch);
            }
        }

        [Fact]
        public void SelectAnchor_MunPadBeatsLooseTransitedKerbinRotation()
        {
            // Guards: for a Mun-launch mission that also lands on Kerbin (a TRANSITED Kerbin
            // rotation constraint), the launchBodyName="Mun" wiring keeps the MUN pad as the
            // anchor under the production-default Loose mode: the transited Kerbin rotation is
            // loosened to 5 deg (duty 5/360) while the pad stays at 0.25 deg (duty 0.25/360), so
            // the pad has the tightest band. Without the launch-body wiring (null), nothing is
            // transited, both rotations tie on duty, and the tie-break to the SHORTER period would
            // pick Kerbin - the exact off-Kerbin regression this pins against.
            var constraints = new List<PhaseConstraint>
            {
                Rotation("Kerbin", KerbinRotation),           // transited landing rotation
                Rotation("Mun", MunRotation),                 // the pad (launch body = Mun)
                VesselOrbital("Mun", 2500.0)
            };
            var fake = new FakeBodyInfo();

            int anchorIdx = MissionPeriodicity.SelectAnchorConstraintIndex(
                constraints, fake, launchBodyName: "Mun", mode: TransitedBodyRotationMode.Loose);
            Assert.Equal(1, anchorIdx);
            Assert.Equal("Mun", constraints[anchorIdx].BodyName);
            Assert.Equal(ConstraintKind.Rotation, constraints[anchorIdx].Kind);
        }
    }
}
