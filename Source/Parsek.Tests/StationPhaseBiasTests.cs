using System;
using System.Collections.Generic;
using System.Globalization;
using Parsek.Reaim;
using Xunit;

namespace Parsek.Tests
{
    // Step 3 of the looped station dock (todo LOOPED-DOCK-LIVE-STATION): the schedule scores a
    // locked station with its live phase bias, takes no launch that misses the station's
    // tolerance (the other constraints keep their bounded-best), scans on past
    // its look-ahead window (the rolling horizon), stores the per-launch leftover, and the
    // station arrival hold aligns to the live station. A bias of 0 scores exactly today's
    // expression.
    [Collection("Sequential")]
    public class StationPhaseBiasTests : IDisposable
    {
        private const double PadPeriod = 21600.0;
        private const double StationPeriod = 2000.0;
        // The 3-degree bound of a 2000 s station orbit.
        private const double StationTol = StationPeriod * 3.0 / 360.0;

        public StationPhaseBiasTests()
        {
            MissionPeriodicity.SuppressLogging = true;
            MissionLoopUnitBuilder.SuppressLogging = true;
        }

        public void Dispose()
        {
            MissionPeriodicity.SuppressLogging = false;
            MissionLoopUnitBuilder.SuppressLogging = false;
        }

        private sealed class PadBodies : IBodyInfo
        {
            public double RotationPeriod(string bodyName) => bodyName == "Kerbin" ? PadPeriod : double.NaN;
            public double OrbitPeriod(string bodyName) => double.NaN;
            public string ReferenceBodyName(string bodyName) => null;
            public double SoiRadius(string bodyName) => 8.4e7;
            public double Radius(string bodyName) => 6.0e5;
            public double OrbitalVelocity(string bodyName) => 9285.0;
            public double GravParameter(string bodyName) => bodyName == "Kerbin" ? 3.5316e12 : double.NaN;
            public bool TryGetVesselOrbit(
                uint vesselPid, string recordedVesselGuid,
                out double periodSeconds, out string orbitBodyName)
            {
                periodSeconds = double.NaN;
                orbitBodyName = null;
                return false;
            }
        }

        // The pad (anchor: its 0.25 deg duty is the tightest) plus a 2000 s station. 21600 mod 2000
        // = 1600, so k * 1600 mod 2000 walks 1600, 1200, 800, 400, 0: with no bias the first
        // faithful launch is k = 5 (UT 108000).
        private static List<PhaseConstraint> PadAndStation(
            bool locked, double bias, double tolerance = StationTol, double stationOffset = 1500.0)
        {
            return new List<PhaseConstraint>
            {
                new PhaseConstraint
                {
                    Kind = ConstraintKind.Rotation, BodyName = "Kerbin",
                    PeriodSeconds = PadPeriod, PhaseOffsetSeconds = 0.0,
                },
                new PhaseConstraint
                {
                    Kind = ConstraintKind.VesselOrbital, BodyName = "Kerbin",
                    PeriodSeconds = StationPeriod, PhaseOffsetSeconds = stationOffset,
                    AnchorVesselPid = 42,
                    StationLocked = locked,
                    LivePhaseBiasSeconds = locked ? bias : 0.0,
                    StationToleranceSeconds = locked ? tolerance : 0.0,
                },
            };
        }

        private static MissionRelaunchSchedule Build(List<PhaseConstraint> constraints, PhasingKnobInput knob = null)
        {
            Assert.True(MissionPeriodicity.TryBuildRelaunchSchedule(
                constraints, Support.Supported, 0.0, 0.0, new PadBodies(),
                out MissionRelaunchSchedule sched, 0.0, "Kerbin",
                TransitedBodyRotationMode.Tight, knob));
            return sched;
        }

        private static void AssertBitwiseEqual(double expected, double actual)
        {
            Assert.Equal(BitConverter.DoubleToInt64Bits(expected), BitConverter.DoubleToInt64Bits(actual));
        }

        // --- Bias 0 ---

        [Fact]
        public void ZeroBias_ScanByteIdenticalToToday()
        {
            // (1) The scan: a null bias list (every caller before step 3) and an explicit zero
            // list return the same k, d, residual bits and flag, with and without the knob.
            var cases = new[]
            {
                (anchor: PadPeriod, others: new[] { 2000.0, 9203.545 }, tols: new[] { 16.6, 3.0 }),
                (anchor: 1234.567, others: new[] { 7000.1 }, tols: new[] { 0.5 }),
                (anchor: PadPeriod, others: new[] { 2000.37 }, tols: new[] { 1.0 }),
            };
            foreach (var c in cases)
            {
                foreach (long kStart in new long[] { 1, 7, 333 })
                {
                    bool okA = MissionPeriodicity.TryFindNextScheduleK(
                        c.anchor, c.others, c.tols, kStart, 4096,
                        out long kA, out double rA, out bool wA);
                    bool okB = MissionPeriodicity.TryFindNextScheduleK(
                        c.anchor, c.others, c.tols, null, null, 0.0, 0, 0, kStart, 4096,
                        out long kB, out long dB, out double rB, out bool wB,
                        new double[c.others.Length], null);
                    Assert.Equal(okA, okB);
                    Assert.Equal(kA, kB);
                    Assert.Equal(0L, dB);
                    Assert.Equal(wA, wB);
                    AssertBitwiseEqual(rA, rB);

                    bool okC = MissionPeriodicity.TryFindNextScheduleK(
                        c.anchor, c.others, c.tols, new[] { StationPeriod }, new[] { StationTol },
                        200.0, -4, 10, kStart, 4096,
                        out long kC, out long dC, out double rC, out bool wC);
                    bool okD = MissionPeriodicity.TryFindNextScheduleK(
                        c.anchor, c.others, c.tols, new[] { StationPeriod }, new[] { StationTol },
                        200.0, -4, 10, kStart, 4096,
                        out long kD, out long dD, out double rD, out bool wD,
                        new double[c.others.Length], new double[1]);
                    Assert.Equal(okC, okD);
                    Assert.Equal(kC, kD);
                    Assert.Equal(dC, dD);
                    Assert.Equal(wC, wD);
                    AssertBitwiseEqual(rC, rD);
                }
            }

            // (2) The schedule: a station locked at bias 0 with today's tolerance resolves the
            // same launches, bit for bit, as the unlocked station (every launch is in tolerance,
            // so dropping the bounded-best fallback changes nothing).
            MissionRelaunchSchedule today = Build(PadAndStation(locked: false, bias: 0.0));
            MissionRelaunchSchedule locked = Build(PadAndStation(locked: true, bias: 0.0));
            Assert.False(today.IsStationLocked);
            Assert.True(locked.IsStationLocked);
            AssertBitwiseEqual(today.FirstLaunchUT, locked.FirstLaunchUT);
            AssertBitwiseEqual(today.AverageIntervalSeconds, locked.AverageIntervalSeconds);
            AssertBitwiseEqual(today.MinIntervalSeconds, locked.MinIntervalSeconds);
            AssertBitwiseEqual(today.MaxIntervalSeconds, locked.MaxIntervalSeconds);
            for (long i = 0; i < 12; i++)
            {
                double ut = today.NextLaunchAfter(i * 50000.0);
                AssertBitwiseEqual(ut, locked.NextLaunchAfter(i * 50000.0));
            }
            Assert.True(today.AllLaunchesWithinTolerance);
            Assert.True(locked.AllLaunchesWithinTolerance);
            Assert.True(locked.TryGetStationLeftoverSeconds(0, out double leftover0));
            Assert.Equal(0.0, leftover0, 9);
            Assert.False(today.TryGetStationLeftoverSeconds(0, out _));
        }

        // --- The bias moves the window ---

        [Fact]
        public void BiasShiftsAcceptedWindow()
        {
            // Scan level: a bias of +400 s makes k = 1 (1600 + 400 = 2000 = 0 mod T) faithful.
            Assert.True(MissionPeriodicity.TryFindNextScheduleK(
                PadPeriod, new[] { StationPeriod }, new[] { StationTol }, null, null, 0.0, 0, 0, 1, 4096,
                out long k0, out _, out _, out bool w0));
            Assert.Equal(5L, k0);
            Assert.True(w0);
            Assert.True(MissionPeriodicity.TryFindNextScheduleK(
                PadPeriod, new[] { StationPeriod }, new[] { StationTol }, null, null, 0.0, 0, 0, 1, 4096,
                out long k1, out _, out _, out bool w1, new[] { 400.0 }, null));
            Assert.Equal(1L, k1);
            Assert.True(w1);

            // Schedule level: the first launch moves from k = 5 to k = 1, and the stored leftover
            // is the signed miss the approach still has to absorb (+5 s: the ghost is 5 s late).
            Assert.Equal(5 * PadPeriod, Build(PadAndStation(locked: false, bias: 0.0)).FirstLaunchUT, 6);
            MissionRelaunchSchedule biased = Build(PadAndStation(locked: true, bias: 405.0));
            Assert.Equal(PadPeriod, biased.FirstLaunchUT, 6);
            Assert.True(biased.TryGetStationLeftoverSeconds(0, out double leftover));
            Assert.Equal(5.0, leftover, 6);
            Assert.True(biased.AllLaunchesWithinTolerance);

            // A negative bias: no k lands exactly, so the first launch is the first k whose error
            // is within the 16.7 s tolerance (brute force over the same expression).
            MissionRelaunchSchedule neg = Build(PadAndStation(locked: true, bias: -395.0));
            long expectK = -1;
            for (long k = 1; k < 100 && expectK < 0; k++)
                if (MissionPeriodicity.CircularPhaseError(k * PadPeriod - 395.0, StationPeriod) <= StationTol)
                    expectK = k;
            Assert.True(expectK > 0);
            Assert.Equal(expectK * PadPeriod, neg.FirstLaunchUT, 6);
        }

        [Fact]
        public void StationAnchor_PinsTheLiveStationNotTheRecording()
        {
            // A station whose own tolerance is tighter than the pad's duty becomes the anchor: the
            // schedule is pinned at UT0 - bias + k * T, so the ghost arrives exactly when the live
            // station passes the meeting point (leftover 0).
            List<PhaseConstraint> constraints = PadAndStation(locked: true, bias: 123.0, tolerance: 1.0);
            constraints[0] = new PhaseConstraint
            {
                Kind = ConstraintKind.Rotation, BodyName = "Kerbin",
                PeriodSeconds = 3601.0, PhaseOffsetSeconds = 0.0,
            };
            MissionRelaunchSchedule sched = Build(constraints);
            Assert.True(sched.IsStationLocked);
            double offset = (sched.FirstLaunchUT + 123.0) % StationPeriod;
            Assert.True(Math.Min(offset, StationPeriod - offset) < 1e-6,
                "launch not on the live station's grid: " + sched.FirstLaunchUT);
            Assert.True(sched.TryGetStationLeftoverSeconds(0, out double leftover));
            Assert.Equal(0.0, leftover);
        }

        // --- Bias plus the phasing knob ---

        private static PhasingKnobInput KnobInput(double parkPeriod) => new PhasingKnobInput
        {
            RunStartUT = 100.0,
            RunEndUT = 1350.0,
            PeriodSeconds = parkPeriod,
            RecordedRevs = 5,
            StaticCuts = new List<GhostPlaybackLogic.LoopCut>(),
            SpanSeconds = 2000.0,
        };

        [Fact]
        public void BiasPlusKnob_PicksKeptRevs()
        {
            // Station is shiftable (its event at 1500 is after the run end 1350); T_park = 200 s.
            // At k = 1 the station sits 1600 s into its period, so 1600 + 200 d = 0 mod 2000 needs
            // d = 2 (keep 7 revs). A +200 s live bias needs one rev less (d = 1); a -200 s bias
            // one more (d = 3).
            var cases = new[] { (bias: 0.0, d: 2L), (bias: 200.0, d: 1L), (bias: -200.0, d: 3L) };
            foreach (var c in cases)
            {
                Assert.True(MissionPeriodicity.TryFindNextScheduleK(
                    PadPeriod, null, null, new[] { StationPeriod }, new[] { StationTol },
                    200.0, -4, 10, 1, 4096,
                    out long k, out long d, out double resid, out bool within,
                    null, c.bias == 0.0 ? null : new[] { c.bias }));
                Assert.Equal(1L, k);
                Assert.Equal(c.d, d);
                Assert.True(within);
                Assert.Equal(0.0, resid, 6);

                MissionRelaunchSchedule sched = Build(PadAndStation(locked: true, bias: c.bias), KnobInput(200.0));
                Assert.True(sched.HasPhasingKnob);
                Assert.Equal(PadPeriod, sched.FirstLaunchUT, 6);
                Assert.True(sched.TryGetLaunchTiming(0, out LaunchTimingEntry entry));
                Assert.Equal(5 + c.d, entry.KeptRevs);
                Assert.True(sched.TryGetStationLeftoverSeconds(0, out double leftover));
                Assert.Equal(0.0, leftover, 6);
            }
        }

        // --- No bounded-best for a locked station ---

        [Fact]
        public void OutOfTolerance_NoBoundedBestForStationLock()
        {
            // A 200 s bias leaves every k at least 200 s off (k * 1600 + 200 mod 2000 walks 1800,
            // 1400, 1000, 600, 200): the old scan takes the bounded-best launch, the strict scan
            // takes none.
            Assert.True(MissionPeriodicity.TryFindNextScheduleK(
                PadPeriod, new[] { StationPeriod }, new[] { StationTol }, null, null, 0.0, 0, 0, 1, 4096,
                out long kOld, out _, out double rOld, out bool wOld, new[] { 200.0 }, null));
            Assert.False(wOld);
            Assert.Equal(200.0, rOld, 6);
            Assert.True(kOld >= 1);

            Assert.False(MissionPeriodicity.TryFindNextScheduleK(
                PadPeriod, new[] { StationPeriod }, new[] { StationTol }, null, null, 0.0, 0, 0, 1, 4096,
                out long kNew, out _, out double rNew, out bool wNew, new[] { 200.0 }, null,
                stationOtherIndex: 0));
            Assert.Equal(-1L, kNew);
            Assert.True(double.IsNaN(rNew));
            Assert.False(wNew);

            // The schedule is attached but holds no launch: "no launch scheduled yet".
            MissionRelaunchSchedule sched = Build(PadAndStation(locked: true, bias: 200.0));
            Assert.True(sched.IsPendingNoLaunch);
            Assert.True(double.IsNaN(sched.FirstLaunchUT));
            Assert.True(double.IsNaN(sched.NextLaunchAfter(0.0)));
            Assert.False(sched.TryResolveActiveLaunch(1.0e6, out _, out _));
            Assert.True(sched.NoLaunchScannedUntilUT > 0.0);
            Assert.True(sched.AllLaunchesWithinTolerance);
        }

        // --- Only the station must be within tolerance ---

        [Fact]
        public void StationWithin_TightSecondConstraint_KeepsBoundedBest()
        {
            // Anchor 100 s; the station (1000 s, 1 s tolerance) is within at k = 10, 20, ...; a
            // second constraint (777 s, 0.001 s) is never within in the window. Today's scan
            // takes the bounded-best k = 1 (worst 100 s, the station 100 s off); a station-locked
            // scan keeps the bounded-best but only over the k where the station is within: k = 30
            // (the second constraint 108 s off, the best of k = 10..60), still a launch.
            double[] periods = { 1000.0, 777.0 };
            double[] tols = { 1.0, 0.001 };
            Assert.True(MissionPeriodicity.TryFindNextScheduleK(
                100.0, periods, tols, null, null, 0.0, 0, 0, 1, 64,
                out long kOld, out _, out double rOld, out bool wOld));
            Assert.Equal(1L, kOld);
            Assert.Equal(100.0, rOld, 6);
            Assert.False(wOld);

            Assert.True(MissionPeriodicity.TryFindNextScheduleK(
                100.0, periods, tols, null, null, 0.0, 0, 0, 1, 64,
                out long kNew, out long dNew, out double rNew, out bool wNew,
                null, null, stationOtherIndex: 0));
            Assert.Equal(30L, kNew);
            Assert.Equal(0L, dNew);
            Assert.Equal(108.0, rNew, 6);
            Assert.False(wNew);

            // The same with both constraints in the knob's shiftable group (step 37 s, d in
            // [-2, 3]): today's pick is k = 1, d = -2 (worst 26 s, the station off); the station
            // is within only at d = 0, so the locked scan picks k = 30, d = 0.
            Assert.True(MissionPeriodicity.TryFindNextScheduleK(
                100.0, null, null, periods, tols, 37.0, -2, 3, 1, 64,
                out long kOldS, out long dOldS, out double rOldS, out bool wOldS));
            Assert.Equal(1L, kOldS);
            Assert.Equal(-2L, dOldS);
            Assert.Equal(26.0, rOldS, 6);
            Assert.False(wOldS);
            Assert.True(MissionPeriodicity.TryFindNextScheduleK(
                100.0, null, null, periods, tols, 37.0, -2, 3, 1, 64,
                out long kNewS, out long dNewS, out double rNewS, out bool wNewS,
                null, null, -1, stationShiftIndex: 0));
            Assert.Equal(30L, kNewS);
            Assert.Equal(0L, dNewS);
            Assert.Equal(108.0, rNewS, 6);
            Assert.False(wNewS);

            // The schedule: the launch is scheduled (not pending), the station leftover is 0, and
            // the second constraint's miss is reported the way today reports a bounded-best.
            var input = new StationLockScheduleInput
            {
                AnchorBiasSeconds = 0.0,
                StationPeriodSeconds = 1000.0,
                StationRelativeBiasSeconds = 0.0,
                StationGroup = StationScheduleGroup.Other,
                StationIndex = 0,
            };
            var sched = new MissionRelaunchSchedule(0.0, 100.0, periods, tols, 0.0, 64, 0.0, null, input);
            Assert.False(sched.IsPendingNoLaunch);
            Assert.Equal(3000.0, sched.FirstLaunchUT, 9);
            Assert.True(sched.TryGetStationLeftoverSeconds(0, out double leftover));
            Assert.Equal(0.0, leftover, 9);
            Assert.False(sched.AllLaunchesWithinTolerance);
            // The next window [31, 95): the station is within at 40..90, the second constraint
            // best at k = 70 (7 s off).
            Assert.Equal(7000.0, sched.NextLaunchAfter(3000.0), 9);

            // A station that is the anchor is pinned exactly: the scan is today's, bounded-best
            // and all, and the schedule is never pending.
            var anchored = new MissionRelaunchSchedule(0.0, 100.0, new[] { 777.0 }, new[] { 0.001 }, 0.0, 64, 0.0, null,
                new StationLockScheduleInput { StationGroup = StationScheduleGroup.Anchor, StationIndex = -1 });
            var plain = new MissionRelaunchSchedule(0.0, 100.0, new[] { 777.0 }, new[] { 0.001 }, 0.0, 64, 0.0);
            Assert.False(anchored.IsPendingNoLaunch);
            AssertBitwiseEqual(plain.FirstLaunchUT, anchored.FirstLaunchUT);
        }

        // --- The rolling horizon ---

        internal static MissionRelaunchSchedule StrictSchedule(int lookahead, double bias)
        {
            // Anchor 100 s, station 1000 s with a 1 s tolerance: k * 100 + bias = 0 mod 1000.
            var input = new StationLockScheduleInput
            {
                AnchorBiasSeconds = 0.0,
                OtherBiases = bias == 0.0 ? null : new[] { bias },
                StationPeriodSeconds = 1000.0,
                StationRelativeBiasSeconds = bias,
                StationGroup = StationScheduleGroup.Other,
                StationIndex = 0,
            };
            return new MissionRelaunchSchedule(
                0.0, 100.0, new[] { 1000.0 }, new[] { 1.0 }, 0.0, lookahead, 0.0, null, input);
        }

        [Fact]
        public void RollingHorizon_ResumesAfterWindow()
        {
            // An 8-multiple window [1, 9) holds no admissible k (the first is k = 10): pending.
            MissionRelaunchSchedule sched = StrictSchedule(8, 0.0);
            Assert.True(sched.IsPendingNoLaunch);
            Assert.Equal(900.0, sched.NoLaunchScannedUntilUT, 9);

            // Asked at UT 0 the horizon is still [.., 9): nothing new to scan.
            Assert.True(double.IsNaN(sched.NextLaunchAfter(0.0)));
            Assert.True(sched.IsPendingNoLaunch);

            // At UT 500 the horizon reaches k = 13: the scan resumes at 9 and finds k = 10.
            Assert.Equal(1000.0, sched.NextLaunchAfter(500.0), 9);
            Assert.False(sched.IsPendingNoLaunch);
            Assert.Equal(1000.0, sched.FirstLaunchUT, 9);

            // The launch after it: the window from k = 11 is empty again, so no next launch is
            // scheduled yet at UT 1000; at UT 1500 the scan reaches k = 20.
            Assert.True(double.IsNaN(sched.NextLaunchAfter(1000.0)));
            Assert.Equal(1900.0, sched.NoLaunchScannedUntilUT, 9);
            Assert.Equal(2000.0, sched.NextLaunchAfter(1500.0), 9);
            Assert.True(double.IsNaN(sched.NoLaunchScannedUntilUT));

            // The chunked search finds what one wide window finds.
            MissionRelaunchSchedule wide = StrictSchedule(64, 0.0);
            Assert.False(wide.IsPendingNoLaunch);
            Assert.Equal(1000.0, wide.FirstLaunchUT, 9);
            Assert.Equal(2000.0, wide.NextLaunchAfter(1500.0), 9);

            // With a live bias of +300 s the first admissible k is 7.
            MissionRelaunchSchedule biased = StrictSchedule(64, 300.0);
            Assert.Equal(700.0, biased.FirstLaunchUT, 9);
            Assert.True(biased.TryGetStationLeftoverSeconds(0, out double leftover));
            Assert.Equal(0.0, leftover, 9);
        }

        // catches: a pad + station route's Next cell reading "No run scheduled" while the strict
        // search is only waiting for its horizon to reach the next window (lock plan gap 7). The
        // recheck UT is the first UT whose look-ahead passes the scanned window: one anchor
        // period past (scanned window end - lookahead).
        [Fact]
        public void NoLaunchRecheck_IsTheUTTheRollingHorizonScansAgain()
        {
            MissionRelaunchSchedule sched = StrictSchedule(8, 0.0);
            Assert.True(sched.IsPendingNoLaunch);
            // Scanned k = [1, 9): the horizon reaches k = 9 at UT 200 (floor(200 / 100) + 8 = 10 > 9).
            Assert.True(sched.TryGetNoLaunchRecheckUT(0.0, out double recheck));
            Assert.Equal(200.0, recheck, 9);
            // A UT past that point rechecks at the next anchor window after it.
            Assert.True(sched.TryGetNoLaunchRecheckUT(250.0, out recheck));
            Assert.Equal(300.0, recheck, 9);

            // Found: nothing is pending, so no recheck.
            Assert.Equal(1000.0, sched.NextLaunchAfter(500.0), 9);
            Assert.False(sched.TryGetNoLaunchRecheckUT(500.0, out recheck));
            Assert.True(double.IsNaN(recheck));

            // The tail: scanned k = [11, 19) at UT 1000, so the scan runs again at UT 1200.
            Assert.True(double.IsNaN(sched.NextLaunchAfter(1000.0)));
            Assert.True(sched.TryGetNoLaunchRecheckUT(1000.0, out recheck));
            Assert.Equal(1200.0, recheck, 9);
            Assert.True(double.IsNaN(sched.NextLaunchAfter(1199.0)));
            Assert.Equal(2000.0, sched.NextLaunchAfter(1200.0), 9);

            // A schedule with a launch found at build time never reports a recheck.
            Assert.False(StrictSchedule(64, 0.0).TryGetNoLaunchRecheckUT(0.0, out _));
            // Nor does a schedule with no station lock.
            var plain = new MissionRelaunchSchedule(0.0, 100.0, new[] { 1000.0 }, new[] { 1.0 }, 0.0, 8, 0.0);
            Assert.False(plain.TryGetNoLaunchRecheckUT(0.0, out _));
        }

        // --- Tolerance ---

        // catches: the schedule's station tolerance admitting a leftover the lead skew's clamp
        // does not apply whole (fable review R2: 0.05 * lead against 0.05 * lead / 1.55), which
        // a recording with no hand-over (timing only) never closes. Every accepted leftover must
        // pass the clamp unclamped, for every lead the floor does not decide.
        [Fact]
        public void Tolerance_NeverExceedsTheLeftoverTheLeadSkewAbsorbs()
        {
            double[] periods = { 1900.0, 2000.0, 5400.0, 40000.0 };
            double[] leads = { 31.0, 45.0, 60.0, 120.0, 300.0, 505.0, 600.0, 1000.0, 1900.0, 5000.0 };
            foreach (double period in periods)
            {
                foreach (double lead in leads)
                {
                    double tol = MissionPeriodicity.ComputeStationToleranceSeconds(period, lead);
                    double absorbable = LoopStationAnchor.MaxAbsorbableLeftoverSeconds(lead);
                    Assert.True(tol <= absorbable + 1e-9,
                        "period " + period.ToString("R", CultureInfo.InvariantCulture) + " lead "
                        + lead.ToString("R", CultureInfo.InvariantCulture) + ": tolerance "
                        + tol.ToString("R", CultureInfo.InvariantCulture) + " > absorbable "
                        + absorbable.ToString("R", CultureInfo.InvariantCulture));
                    foreach (double sign in new[] { 1.0, -1.0 })
                    {
                        double applied = LoopStationAnchor.ClampLeftoverToRate(sign * tol, lead, out bool clamped);
                        Assert.False(clamped);
                        Assert.Equal(sign * tol, applied, 12);
                    }
                }
            }
            // The review's case: lead 300 s on a 1900 s station read 15 s, which the clamp cut to
            // 9.68 s; the tolerance is now the 9.68 s itself.
            Assert.Equal(0.05 * 300.0 / 1.55, MissionPeriodicity.ComputeStationToleranceSeconds(1900.0, 300.0), 9);
            // Under a 31 s lead the 1 s floor decides (the only case left over).
            Assert.Equal(1.0, MissionPeriodicity.ComputeStationToleranceSeconds(1900.0, 20.0), 9);
            Assert.True(LoopStationAnchor.MaxAbsorbableLeftoverSeconds(20.0) < 1.0);
            Assert.True(double.IsNaN(LoopStationAnchor.MaxAbsorbableLeftoverSeconds(double.NaN)));
            Assert.True(double.IsNaN(LoopStationAnchor.MaxAbsorbableLeftoverSeconds(0.0)));
        }

        [Fact]
        public void ToleranceIsMinOfStationAndAbsorb()
        {
            // 3-degree bound of a 2000 s orbit = 16.67 s; the lead skew absorbs 0.05 lead / 1.55
            // (its peak rate held at 5 percent), the same limit its clamp applies.
            Assert.Equal(StationTol, MissionPeriodicity.ComputeStationToleranceSeconds(StationPeriod, double.NaN), 9);
            Assert.Equal(StationTol, MissionPeriodicity.ComputeStationToleranceSeconds(StationPeriod, 0.0), 9);
            Assert.Equal(StationTol, MissionPeriodicity.ComputeStationToleranceSeconds(StationPeriod, 1000.0), 9);
            Assert.Equal(5.0 / 1.55, MissionPeriodicity.ComputeStationToleranceSeconds(StationPeriod, 100.0), 9);
            // Floored at 1 s.
            Assert.Equal(1.0, MissionPeriodicity.ComputeStationToleranceSeconds(StationPeriod, 10.0), 9);
            Assert.True(double.IsNaN(MissionPeriodicity.ComputeStationToleranceSeconds(double.NaN, 100.0)));
            Assert.True(double.IsNaN(MissionPeriodicity.ComputeStationToleranceSeconds(0.0, 100.0)));

            // A locked constraint carries its own tolerance; an unlocked one keeps the 3-degree bound.
            List<PhaseConstraint> locked = PadAndStation(locked: true, bias: 0.0, tolerance: 5.0);
            List<PhaseConstraint> unlocked = PadAndStation(locked: false, bias: 0.0);
            Assert.Equal(5.0, MissionPeriodicity.ToleranceSecondsFor(locked[1], new PadBodies()), 9);
            Assert.Equal(StationTol, MissionPeriodicity.ToleranceSecondsFor(unlocked[1], new PadBodies()), 9);
        }

        // --- The station arrival hold ---

        private sealed class DunaBodies : IBodyInfo
        {
            public double RotationPeriod(string b) => b == "Duna" ? 999999.0 : double.NaN;
            public double OrbitPeriod(string b) => double.NaN;
            public string ReferenceBodyName(string b) => b == "Duna" ? "Sun" : null;
            public double SoiRadius(string b) => double.NaN;
            public double OrbitalVelocity(string b) => double.NaN;
            public double GravParameter(string b) => double.NaN;
            public double Radius(string b) => 6.0e5;
            public bool TryGetVesselOrbit(uint pid, string recordedVesselGuid, out double periodSeconds, out string orbitBodyName)
            { periodSeconds = double.NaN; orbitBodyName = null; return false; }
        }

        private static List<PhaseConstraint> DunaStation(bool locked, double bias) => new List<PhaseConstraint>
        {
            new PhaseConstraint
            {
                Kind = ConstraintKind.Orbital, BodyName = "Duna",
                PeriodSeconds = 1.0e7, PhaseOffsetSeconds = 0.0, RelativeToParent = true,
            },
            new PhaseConstraint
            {
                Kind = ConstraintKind.VesselOrbital, BodyName = "Duna",
                PeriodSeconds = 100.0, PhaseOffsetSeconds = 650.0, AnchorVesselPid = 4242,
                StationLocked = locked, LivePhaseBiasSeconds = bias, StationToleranceSeconds = locked ? 1.0 : 0.0,
            },
        };

        [Fact]
        public void ArrivalHold_TakesBias()
        {
            // Unlocked (today): liveEntry = 350 + 1000 = 1350, W = (1000 - 1350) mod 100 = 50.
            var today = ArrivalHoldPlanner.ComputeArrivalHold(
                DunaStation(false, 0.0), "Duna", 1000.0, TransitedBodyRotationMode.Loose, 350.0, 0.0, null,
                new DunaBodies());
            Assert.True(today.Applied);
            Assert.True(today.IsStationHold);
            Assert.Equal(50.0, today.HoldSeconds, 9);

            // Locked at bias 0: the same hold, bit for bit.
            var zero = ArrivalHoldPlanner.ComputeArrivalHold(
                DunaStation(true, 0.0), "Duna", 1000.0, TransitedBodyRotationMode.Loose, 350.0, 0.0, null,
                new DunaBodies());
            Assert.Equal(BitConverter.DoubleToInt64Bits(today.HoldSeconds), BitConverter.DoubleToInt64Bits(zero.HoldSeconds));

            // The live station passes the meeting point 20 s before the recorded instant: the
            // arrival lands 20 s earlier on the station's period, W = (980 - 1350) mod 100 = 30.
            var biased = ArrivalHoldPlanner.ComputeArrivalHold(
                DunaStation(true, 20.0), "Duna", 1000.0, TransitedBodyRotationMode.Loose, 350.0, 0.0, null,
                new DunaBodies());
            Assert.True(biased.Applied);
            Assert.True(biased.IsStationHold);
            Assert.Equal(30.0, biased.HoldSeconds, 9);
            Assert.Equal(100.0, biased.AlignPeriodSeconds, 9);

            // An unlocked constraint's bias field is never read.
            List<PhaseConstraint> stale = DunaStation(false, 20.0);
            var staleHold = ArrivalHoldPlanner.ComputeArrivalHold(
                stale, "Duna", 1000.0, TransitedBodyRotationMode.Loose, 350.0, 0.0, null, new DunaBodies());
            Assert.Equal(50.0, staleHold.HoldSeconds, 9);
        }
    }
}
