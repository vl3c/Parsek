using System.Collections;
using System.Collections.Generic;
using System.Globalization;
using System.Text;
using Parsek.Reaim;

namespace Parsek.InGameTests
{
    // Phase 3c end-to-end re-aim verification, made DETERMINISTIC for M-MIS-1
    // (docs/dev/plans/reaim-resolver-reliability.md). Where the C2 canary proves a SINGLE
    // synthesized transfer can encounter Duna, these tests prove the CONGRUENT-WINDOW model end
    // to end: build a re-aim plan + synodic schedule anchored on a known-good Kerbin->Duna
    // departure, then drive the live ReaimPlaybackResolver.TryResolveWindowSegments for several
    // consecutive synodic windows.
    //
    // PARAMETRIZATION (M-MIS-3 stage B prep): the geometry/scan/member-plan/assertion machinery is
    // generic over a (launchBodyName, targetBodyName) pair and target-appropriate synthetic leg
    // elements (ReaimFixture). The Kerbin->Duna tests below are the regression fence: they call the
    // parametrized helpers with KerbinToDuna() and assert exactly what they asserted when they were
    // hardcoded. The eccentric-target (Moho, Eeloo) fixtures that exercise stage B's tof centering
    // reuse the SAME helpers with a different ReaimFixture (added in a later step); nothing in the
    // pinned-scan / mid-band / band-edge / sweep / determinism machinery is Kerbin/Duna specific.
    //
    // DETERMINISM (the M-MIS-1 fix): the old test seeded its departure scan off the live
    // Planetarium.GetUniversalTime() and took the FIRST departure that synthesized. That made
    // every run a different geometry (irreproducible failures) and parked the chosen departure
    // on the leading EDGE of the feasibility band by construction (first success in scan order),
    // where eccentric-target drift across synodic windows (Duna ecc 0.051 breaks exact synodic
    // recurrence) pushes later windows outside the resolver's +-6% recorded-tof search. Now the
    // scan base is a PINNED constant: stock ephemerides are functions of UT and nothing in the
    // driven path reads the live clock (the resolver's currentUT is synthesized from the
    // schedule fields).
    //
    // Determinism is PER-FRAME, not absolute (measured, 2026-06-10 in-game run): KSP re-bases
    // each body orbit's epoch/meanAnomalyAtEpoch every frame, so positions at a FIXED UT carry
    // ~1e-15 relative frame-dependent rounding noise. Within one frame results are exactly
    // reproducible (the band-edge test's cache-cleared re-solve check); across frames only
    // KNIFE-EDGE scan entries flip (observed feasible=17..20 of 48, edge index flickering 1<->2,
    // while the contiguous band and its center index stayed fixed in every invocation). The
    // tests are insensitive by design: the strict test picks the band CENTER (stable), and the
    // band-edge test asserts the resolve-or-decline-cleanly CONTRACT, not which departure is the
    // edge.
    //
    // Four tests:
    //  1. Strict (mid-band): every window must resolve a sane re-aimed transfer, and the
    //     orientation must rotate across windows - asserted on the LONGITUDE OF PERIAPSIS
    //     (LAN + AoP), because the plane-constrained transfer is near-equatorial and LAN alone
    //     is degenerate there (the old "lan0=lanLast=0.00" intermittent failure).
    //  2. Band-edge (weak contract): the deterministic pin of the old test's accidental
    //     band-edge pick. Each window must either resolve sane segments or DECLINE CLEANLY to
    //     faithful (null segments, correct window index), deterministically. Makes NO claim
    //     that any window resolves; all-decline is a valid fail-closed outcome.
    //  3. Observed-failure pin (2026-06-11): the exact departure UT reconstructed from the one
    //     observed in-game "window k must resolve" failure with a recoverable geometry, driven
    //     under the same weak contract (M-MIS-1 item 1: pin at least one UT from each observed
    //     failure mode). See ObservedEdgeDepartureUT.
    //  4. Feasibility sweep (manual-only diagnostic): the M-MIS-1 "measure before knob math"
    //     artifact - maps the whole departure band x window grid into KSP.log.
    //
    // All tests run at the Space Center (no vessel), use PRIVATE resolver instances (never
    // ReaimPlaybackResolver.Shared, so the real playback cache is untouched), and skip cleanly
    // on a non-stock body graph.
    public class ReaimEndToEndInGameTest
    {
        // Arbitrary fixed scan base (roughly Kerbin year 24). NOT derived from any observed
        // failure; any fixed value gives full determinism (see header). Changing it changes the
        // pinned geometry, so treat it as part of the test contract.
        private const double PinnedScanBaseUT = 5000000.0;
        private const int ScanSteps = 48;
        private const int WindowsToCheck = 5;

        // The one OBSERVED in-game window-resolution failure with a fully reconstructable
        // geometry (2026-06-11 18:06 SPACECENTER batch, logs `2026-06-11_1811_m1-ingame-tests`,
        // KSP.log ~:9952). That session ran a PRE-#1116 DLL (logistics branch base, proven by
        // the in-log behavioral signatures - see plan section 10),
        // i.e. the OLD live-UT-seeded strict test: it scanned from live UT ~5.5s, took the
        // FIRST success at one scan step (synodic/48) above it - the leading band EDGE by
        // construction - and asserted every window resolves. Windows 0/1 resolved (w1 stretched
        // tof +5.0%, inside the +-6% search); window 2 (departUT=39700685.32 = dep + 2*synodic)
        // declined across the WHOLE +-6% recorded-tof search with the retrograde-branch
        // direction mismatch (inc=180.00: Duna's eccentric drift pushed the window's transfer
        // angle past 180 deg, so every plane-PROJECTED Lambert candidate travelled the wrong
        // way; ReaimTransferSynthesizer rejected it and the resolver fell back to faithful).
        //
        // ROOT CAUSE (near-180 handedness fix): that decline was NOT infeasibility - it was a
        // HANDEDNESS FLIP. The old code projected r2 onto the launch plane and chose the
        // prograde/retrograde branch by sign(cross.z) of the flattened r1 x r2, which rides
        // rounding noise near 180 deg and selected the inc=180 retrograde branch. The plan
        // section 10 "unresolvable-by-design" classification of THIS handedness mode is now
        // OBSOLETE. With the launch-plane normal threaded as the Lambert handedness axis and the
        // UN-projected r2 endpoint, the near-180 window CONVERGES prograde at the nominal departure
        // (step 0) - the regression the offline UvLambert.Solve_AntipodalNear180_* test proves and
        // the requireWindow0Resolve hard assert below pins. The later synodic windows are EXPECTED
        // to resolve too (all-R map), but a later decline can still come from the SEPARATE, open
        // M-MIS-3 eccentric-drift tof-band mode (independent of handedness), so the all-windows
        // claim stays a SOFT/observational one (requireAllWindowsResolve:false) until a live
        // in-game Periodicity batch confirms all-R.
        private const double ObservedEdgeDepartureUT = 409290.81937705079;

        // A target fixture: the two stock bodies of an interplanetary re-aim transfer plus the
        // synthetic member-segment leg elements (parking / heliocentric / arrival sma+ecc) that
        // stand in for a recorded mission's on-rails SOI chain. Kerbin/Duna values are the legacy
        // hardcoded constants; an eccentric-target fixture (Moho, Eeloo) supplies its own arrival
        // elements so the same helpers exercise stage B's tof centering. The leg elements are
        // placement stand-ins only - the resolver re-solves the heliocentric leg's conic per window
        // from the real stock ephemerides (BuildGeometryOrSkip's Hohmann tof), so they do not need
        // to be the body's true orbit; they only need to be sane OrbitSegments the assembler can
        // place across the recorded span.
        private sealed class ReaimFixture
        {
            public string LaunchBodyName;
            public string TargetBodyName;

            public double ParkingSma;          // S0 launch-body parking orbit sma (metres)
            public double ParkingEcc;
            public double HeliocentricSma;     // S2 recorded heliocentric leg sma (metres)
            public double HeliocentricEcc;
            public double ArrivalSma;          // S3 target-body arrival orbit sma (metres)
            public double ArrivalEcc;

            // The OFFSET-RECORDED-TOF construction (plan section 4.2.2, the silent-no-op trap). The harness
            // uses ctx.TofSeconds as the STAND-IN recorded tof (fed to ReaimWindowPlanner.Plan as
            // recordedTof => schedule.TofSeconds, AND to the scan). Stage B (ReaimPlaybackResolver) centers
            // its tof search on schedule.TofSeconds and EXTENDS it toward the GEOMETRIC Hohmann time
            // (geomTof), gated by target eccentricity. If a fixture leaves the recorded tof EQUAL to geomTof
            // (the legacy Kerbin->Duna pattern: RecordedTofOffsetFraction = 0), the band is already centered
            // on geomTof, so stage B changes nothing and an eccentric fixture proves NOTHING.
            //
            // To actually exercise limitation B, an eccentric fixture sets RecordedTofOffsetFraction != 0:
            // ctx.TofSeconds = geomTof * (1 + RecordedTofOffsetFraction), i.e. a recorded tof DELIBERATELY
            // displaced from the geometric center. This stands in for a recording captured when the target
            // sat at one specific true anomaly (a longer-than-Hohmann recorded tof => the target was farther
            // out, toward apoapsis). The offset must be CHOSEN so geomTof falls OUTSIDE the recorded +-6%
            // base band (|offset| > ReaimTofSearch.BaseHalfWidthFraction) but INSIDE the eccentricity-scaled
            // band (|offset| < ReaimTofSearch.HalfWidthFraction(eTarget)): then the pre-stage-B +-6% search
            // cannot reach geomTof for the drifted windows (they decline), while stage B's ecc-gated
            // expansion can (they resolve). That delta IS the in-game measurement the user gates on.
            // 0 = legacy Duna behaviour (recorded tof == geomTof, no offset).
            public double RecordedTofOffsetFraction;
        }

        // The legacy Kerbin->Duna fixture: the exact synthetic leg elements the four tests used
        // when launch/target were hardcoded, so routing them through the parametrized helpers is a
        // pure refactor (byte-identical geometry + assertions).
        private static ReaimFixture KerbinToDuna()
        {
            return new ReaimFixture
            {
                LaunchBodyName = "Kerbin",
                TargetBodyName = "Duna",
                ParkingSma = 700000.0,
                ParkingEcc = 0.0,
                HeliocentricSma = 1.5e10,
                HeliocentricEcc = 0.2,
                ArrivalSma = 500000.0,
                ArrivalEcc = 0.1,
                // Regression fence: recorded tof == geometric Hohmann time (no offset), so stage B's band is
                // centered exactly where it always was and the Duna windows resolve byte-identically. Duna's
                // ecc (~0.051) is below the offset, so even with a nonzero offset stage B would barely widen;
                // keeping 0 makes the no-regression contract explicit.
                RecordedTofOffsetFraction = 0.0,
            };
        }

        // The eccentric-target fixtures (plan section 4.2.3 Moho, 4.2.4 Eeloo). Both use the same
        // OFFSET-RECORDED-TOF construction (see ReaimFixture.RecordedTofOffsetFraction): the stand-in
        // recorded tof is displaced from the geometric Hohmann center so the geometric tof lands OUTSIDE the
        // recorded +-6% base band but INSIDE the eccentricity-scaled band - the pre-stage-B search cannot
        // reach it, stage B's ecc-gated expansion can. The offset is a POSITIVE fraction (a longer recorded
        // tof than the Hohmann time, standing in for a recording captured with the target toward apoapsis);
        // it is sized between ReaimTofSearch.BaseHalfWidthFraction (0.06) and the per-target scaled
        // HalfWidthFraction so the construction is correct against the stage-B band law, NOT a magic number.
        //
        // The leg sma/ecc are placement stand-ins only (the resolver re-solves the heliocentric conic per
        // window from the real stock ephemerides); the arrival leg uses a higher ecc to flag visually that
        // these are eccentric targets, but no assertion reads it (requirement 3: sma/ecc are EXPECTED to vary
        // per window, never asserted congruent).

        // Moho: high inclination (~7 deg) + near-180 Hohmann transfer + moderate eccentricity (~0.2). The
        // COMBINED case - validates stage A's un-projection inclination lift (the transfer must aim at Moho's
        // actual out-of-plane position and the proximity check must find the SOI) AND stage B's ecc tof
        // centering. Offset +0.10: above the 0.06 base band, below Moho's scaled band
        // (clamp(0.06 + 0.5*0.20, .., 0.20) = 0.16).
        private static ReaimFixture KerbinToMoho()
        {
            return new ReaimFixture
            {
                LaunchBodyName = "Kerbin",
                TargetBodyName = "Moho",
                ParkingSma = 700000.0,
                ParkingEcc = 0.0,
                HeliocentricSma = 1.0e10,
                HeliocentricEcc = 0.3,
                ArrivalSma = 200000.0,
                ArrivalEcc = 0.2,
                RecordedTofOffsetFraction = 0.10,
            };
        }

        // Eeloo: high eccentricity (~0.26), the clean stage-B isolate. Offset +0.12: above the 0.06 base
        // band, below Eeloo's scaled band (clamp(0.06 + 0.5*0.26, .., 0.20) = 0.19).
        private static ReaimFixture KerbinToEeloo()
        {
            return new ReaimFixture
            {
                LaunchBodyName = "Kerbin",
                TargetBodyName = "Eeloo",
                ParkingSma = 700000.0,
                ParkingEcc = 0.0,
                HeliocentricSma = 4.0e10,
                HeliocentricEcc = 0.4,
                ArrivalSma = 400000.0,
                ArrivalEcc = 0.26,
                RecordedTofOffsetFraction = 0.12,
            };
        }

        // Eve: the INCLINED-TARGET RETENTION fixture (docs/dev/done/plans/reaim-inclined-target-tilt-retention.md).
        // Eve is inclined 2.1 deg with a near-circular orbit (ecc ~0.01) INSIDE Kerbin's, so a Kerbin->Eve
        // Hohmann sweeps ~180 deg and plane(r1,r2) - the only plane a single conic through both endpoints can
        // use - picks up a large amplified tilt (10-18 deg measured at the V8 cycle-0 geometry) against a
        // target-derived bound of just max(0, 2.1) + 0.5 = 2.6 deg. Meanwhile the achievability gate's inputs
        // (r1 at departure, Eve's plane normal) are candidate-INVARIANT, so at an off-node departure every tof
        // candidate gets the identical "target plane unreachable from r1" verdict. That combination is what
        // made this the measured defect: pre-2026-08-11 the gate's unsafe verdict killed every candidate and
        // the whole window fell to the faithful recorded transfer.
        //
        // RecordedTofOffsetFraction = 0 DELIBERATELY, and this fixture does NOT route through
        // RunEccentricTargetWindows. That driver asserts base < |offset| < HalfWidthFraction(eTarget); with
        // Eve's ecc ~0.01 the scaled band is ~0.065 against a 0.06 base, so no offset can satisfy it. The
        // retention contract is about the TILT seam, not the stage-B tof band, so the fixture stays on the
        // geometric Hohmann center (like Duna) and the Eve cell drives the windows itself.
        //
        // The leg elements are placement stand-ins as everywhere else, but the heliocentric ones are taken
        // from the committed eve-orbit-recorded fixture's own broken-plane Sun leg (sma 1.1769e10, ecc 0.1552)
        // so a reader tracing this cell back to the V8 lane sees the same numbers.
        private static ReaimFixture KerbinToEve()
        {
            return new ReaimFixture
            {
                LaunchBodyName = "Kerbin",
                TargetBodyName = "Eve",
                ParkingSma = 700000.0,
                ParkingEcc = 0.0,
                HeliocentricSma = 1.1769e10,
                HeliocentricEcc = 0.1552,
                ArrivalSma = 900000.0,
                ArrivalEcc = 0.1,
                RecordedTofOffsetFraction = 0.0,
            };
        }

        // A HELIOCENTRIC-PARKING-DEPARTURE fixture (Kerbin->Duna two-burn): ascend + park in Kerbin orbit,
        // escape into a near-circular co-orbital heliocentric PARK, coast the park, then a 2nd burn onto the
        // transfer to Duna, then capture. Unlike the direct fixtures this carries a Sun PARK sub-coast ENDING
        // at the burn (RecordedDepartureUT) with full Kepler elements (LAN/argPe/mEp/epoch), so the resolver
        // engages the park-end r1 override (DepartedFromHeliocentricPark=true). The park is near-circular and
        // near-equatorial (co-orbital with Kerbin) so it passes the ParkRephaseMaxInclinationDeg guard.
        //
        // CO-LOCATION (the load-bearing fix): the park's Kepler elements are NOT arbitrary constants - they
        // are CLONED from the LAUNCH BODY's live heliocentric orbit and offset only a small along-track
        // amount (see AssertParkEndSeam). A real two-burn park is co-orbital AND co-located with the launch
        // body (the vessel has just escaped its SOI, so the heliocentric park sits right beside the body).
        // The re-aimed transfer's r1 is the park-end, so the park-end MUST land near the launch body's own
        // known-good departure geometry or the Lambert solve is degenerate (an arbitrary-phase park on the
        // far side of the Sun connects to the target at a random transfer angle => "no solution" every tof
        // candidate). Cloning the body's elements + a tiny along-track lead keeps the park genuinely off the
        // body center (> the 1000 km seam floor) while inheriting the direct transfer's ~180 deg Hohmann
        // geometry, so the park-end window resolves exactly as the direct window at the same departure does.
        private sealed class ParkingDepartureFixture
        {
            public string LaunchBodyName = "Kerbin";
            public string TargetBodyName = "Duna";
            // The Sun PARK sub-coast (co-orbital + co-located with the launch body's heliocentric orbit; the
            // icon abuts this at the burn). Every element is set live from the body in AssertParkEndSeam.
            public double ParkSma;            // launch-body heliocentric sma (co-orbital)
            public double ParkEcc;            // launch-body eccentricity (near-circular)
            public double ParkInc;            // launch-body inclination, degrees (co-planar, under the 15 deg guard)
            public double ParkLan;            // launch-body LAN, degrees
            public double ParkArgPe;          // launch-body argPe, degrees
            public double ParkMEp;            // launch-body mEp + a small along-track lead, radians
            public double ParkEpoch;          // launch-body epoch (mEp is defined at THIS epoch, not parkStart)
        }

        private sealed class ScanContext
        {
            public ReaimFixture Fixture;
            public CelestialBody LaunchBody;
            public CelestialBody TargetBody;
            public double TofSeconds;          // the STAND-IN recorded tof (geomTof for Duna; geomTof*(1+offset) for eccentric fixtures)
            public double GeomTofSeconds;      // the GEOMETRIC Hohmann tof (== stage B's center; == TofSeconds when no offset)
            public double SynodicSeconds;
            public bool[] Scan;                // per scan step: window-0 transfer synthesizes?
            public double[] ScanDepartureUTs;  // per scan step: candidate departure UT

            public string LaunchBodyName => Fixture.LaunchBodyName;
            public string TargetBodyName => Fixture.TargetBodyName;
        }

        [InGameTest(Category = "Periodicity", Scene = GameScenes.SPACECENTER,
            Description = "Re-aim end-to-end (deterministic, mid-band departure): every synodic window resolves a sane re-aimed Kerbin->Duna transfer whose orientation rotates (congruent-window model)")]
        public void Reaim_KerbinToDuna_EveryWindowResolvesSaneTransfer()
        {
            var ic = CultureInfo.InvariantCulture;
            ScanContext ctx = BuildPinnedScanOrSkip(KerbinToDuna());
            if (ctx == null)
                return;

            int midIdx = ReaimFeasibilityScan.CenterOfLongestRunIndex(ctx.Scan, cyclic: true);
            if (midIdx < 0)
            {
                InGameAssert.Skip($"no good {ctx.LaunchBodyName}->{ctx.TargetBodyName} departure found in the pinned synodic scan (unexpected on stock)");
                return;
            }
            double goodDep = ctx.ScanDepartureUTs[midIdx];

            BuildMemberAndPlan(ctx, goodDep,
                out List<OrbitSegment> memberSegments, out ReaimMissionPlan plan,
                out double spanStart, out double spanEnd);
            ReaimWindowPlanner.ReaimWindowSchedule sched = ReaimWindowPlanner.Plan(
                ctx.LaunchBody.orbit.period, ctx.TargetBody.orbit.period, goodDep, ctx.TofSeconds,
                spanStart, spanEnd, referenceUT: goodDep - 1.0);
            InGameAssert.IsTrue(sched.Valid, "window schedule must be valid: " + (sched.Reason ?? ""));
            InGameAssert.IsTrue(System.Math.Abs(sched.FirstDepartureUT - goodDep) < 1.0,
                "window 0 should be the pinned departure");

            // Drive the resolver for several consecutive windows; assert EVERY one resolves a
            // sane 3-segment re-aimed trajectory. Private resolver instance: clean cache, and
            // the Shared playback cache stays untouched.
            var resolver = new ReaimPlaybackResolver();
            string memberId = "reaim-e2e-mid-" + midIdx.ToString(ic);
            double span = spanEnd - spanStart;
            int resolved = 0;
            // Bug A NEVER-UNREACHABLE invariant (plan section 5.2 #3): snapshot the tilt-correction counters
            // before driving the windows. A re-aimed Duna window must never hit the achievability gate's
            // "unreachable-plane" decline (the precise .z-vs-.y world-frame-bug tell: incAch ~90 deg => gate
            // fails => Duna flies the stale faithful transfer and misses). Asserted == 0 below. (Not firedDelta
            // > 0: the pinned harness geometry is well-conditioned and may be entirely in-plane => NO-OP. Not
            // declinedDelta == 0 either: the resolver's tof-candidate sweep can fire-then-revalidation-decline a
            // candidate transiently on a window that still resolves via a neighbor.)
            long firedBefore = ReaimTransferSynthesizer.FiredCorrectionCount;
            long declinedBefore = ReaimTransferSynthesizer.DeclinedCorrectionCount;
            long unreachableBefore = ReaimTransferSynthesizer.UnreachablePlaneDeclineCount;
            long retainedBefore = ReaimTransferSynthesizer.RetainedTiltCount;
            long repinMissBefore = ReaimTransferSynthesizer.RepinMissRetainedCount;
            double firstEcc = double.NaN, firstSma = double.NaN;
            double firstInc = double.NaN, lastInc = double.NaN;
            double firstLan = double.NaN, lastLan = double.NaN;
            double firstAop = double.NaN, lastAop = double.NaN;
            for (long k = 0; k < WindowsToCheck; k++)
            {
                // A synthetic live UT inside window k's recorded span (phaseAnchor + k*cadence + mid-span).
                double currentUT = sched.PhaseAnchorUT + k * sched.CadenceSeconds + 0.5 * span;
                // Per-window retain snapshot (see AssertSaneWindowSegments). For Duna this MUST stay 0 in
                // every window - the loop-level assert below states that as its own contract - so the
                // fired/noop tilt bound is what actually runs here, unchanged.
                long retainedBeforeWindow = ReaimTransferSynthesizer.RetainedTiltCount;
                long repinMissBeforeWindow = ReaimTransferSynthesizer.RepinMissRetainedCount;
                bool ok = resolver.TryResolveWindowSegments(
                    memberId, memberSegments, plan, sched,
                    sched.PhaseAnchorUT, spanStart, spanEnd, sched.CadenceSeconds, currentUT,
                    out List<OrbitSegment> segs, out long windowIndex);
                long retainedInWindow = ReaimTransferSynthesizer.RetainedTiltCount - retainedBeforeWindow;
                // Both retain routes keep an un-corrected conic above the tilt bound (the gate's Retain and a
                // fired re-pin that missed the target); the per-window bound reads either.
                long keptUncorrectedInWindow = retainedInWindow
                    + (ReaimTransferSynthesizer.RepinMissRetainedCount - repinMissBeforeWindow);

                InGameAssert.IsTrue(ok, $"window k={k} must resolve a re-aimed transfer (congruent-window model, mid-band departure)");
                InGameAssert.AreEqual(k, windowIndex, $"resolved window index must equal k={k}");
                AssertSaneWindowSegments(ctx, segs, plan, goodDep, spanEnd, k, keptUncorrectedInWindow);

                OrbitSegment transfer = segs[1];
                if (k == 0)
                {
                    firstEcc = transfer.eccentricity;
                    firstSma = transfer.semiMajorAxis;
                    firstInc = transfer.inclination;
                    firstLan = transfer.longitudeOfAscendingNode;
                    firstAop = transfer.argumentOfPeriapsis;
                }
                lastInc = transfer.inclination;
                lastLan = transfer.longitudeOfAscendingNode;
                lastAop = transfer.argumentOfPeriapsis;
                resolved++;
            }

            long firedDelta = ReaimTransferSynthesizer.FiredCorrectionCount - firedBefore;
            long declinedDelta = ReaimTransferSynthesizer.DeclinedCorrectionCount - declinedBefore;
            long unreachableDelta = ReaimTransferSynthesizer.UnreachablePlaneDeclineCount - unreachableBefore;
            long retainedDelta = ReaimTransferSynthesizer.RetainedTiltCount - retainedBefore;
            // Bug A NEVER-UNREACHABLE invariant: a re-aimed Duna window must never HIT the achievability gate's
            // "unreachable-plane" branch. Duna's gate always passes (nTarget ~ ecliptic => the achievable plane
            // through the fixed r1 lands within tol of the target plane at EVERY r1 phase), so a window FIRES
            // (spurious near-180 tilt) or NO-OPs (already in-plane) - never unreachable. A hit means the gate is
            // mis-measuring the target plane (the .z-vs-.y world-frame bug: incAch ~90 deg), so Duna's transfer
            // is not re-pinned onto Duna's plane. unreachableDelta>0 is the precise regression tell (firedDelta
            // is informational; the well-conditioned harness may be entirely in-plane).
            //
            // THE INVARIANT'S MEANING SURVIVED THE 2026-08-11 RETENTION CHANGE UNCHANGED, and that is deliberate.
            // The branch's DISPOSITION moved from decline to retain, but UnreachablePlaneDeclineCount was kept
            // incrementing on it precisely so this counter still measures the GATE EVENT rather than the
            // disposition (see the field's doc comment in ReaimTransferSynthesizer). So a Duna gate hit still
            // trips this assert whether it retains or declines - the tell did not weaken. What DID change is the
            // consequence of a hit: it used to fly the stale faithful transfer, it would now render a tilted
            // conic; either way it is the same frame bug and the same stop-the-line signal.
            // A fired re-pin that misses Duna would now keep the un-corrected (tilted) conic instead of declining,
            // so the Duna tilt floor also needs this count at zero: Duna's re-pin always reaches Duna.
            long repinMissDelta = ReaimTransferSynthesizer.RepinMissRetainedCount - repinMissBefore;
            InGameAssert.IsTrue(repinMissDelta == 0L,
                $"a re-aimed Duna window's tilt re-pin must reach Duna (repinMissRetained={repinMissDelta.ToString(ic)} fired={firedDelta.ToString(ic)})");
            InGameAssert.IsTrue(unreachableDelta == 0L,
                $"a re-aimed Duna window must never hit the unreachable-plane gate branch (fired={firedDelta.ToString(ic)} declined={declinedDelta.ToString(ic)} unreachable={unreachableDelta.ToString(ic)} retained={retainedDelta.ToString(ic)}); " +
                "a Duna hit means the achievability gate is mis-measuring the target plane, so the transfer is not re-pinned onto Duna's plane (it misses Duna)");
            // The retention change's own Duna floor, stated separately from the gate-hit invariant above so a red
            // names the right thing. retainedDelta <= unreachableDelta ALWAYS (RecordRetainedTilt bumps both), so
            // this is implied by the assert above - it is here because "Duna must never RETAIN a tilted conic" is
            // the claim Phase 2 of the plan owes, and an implied claim nobody asserts is one nobody reads.
            InGameAssert.IsTrue(retainedDelta == 0L,
                $"a re-aimed Duna window must never RETAIN an un-corrected tilted conic (retained={retainedDelta.ToString(ic)} unreachable={unreachableDelta.ToString(ic)}); " +
                "Duna's achievability gate passes at every r1 phase, so the retain arm is unreachable for Duna BY ARITHMETIC - a nonzero delta means the gate arithmetic moved, not just the disposition");

            double firstLpe = TransferWindowMath.LongitudeOfPeriapsisDegrees(firstLan, firstAop);
            double lastLpe = TransferWindowMath.LongitudeOfPeriapsisDegrees(lastLan, lastAop);
            ParsekLog.Info("ReaimE2E",
                $"{ctx.LaunchBodyName}->{ctx.TargetBodyName} congruent windows (pinned mid-band): checked={WindowsToCheck} resolved={resolved} " +
                $"scanIdx={midIdx} goodDep={goodDep.ToString("F1", ic)} tof={ctx.TofSeconds.ToString("F0", ic)} synodic={ctx.SynodicSeconds.ToString("F0", ic)} " +
                $"ecc0={firstEcc.ToString("R", ic)} sma0={firstSma.ToString("R", ic)} " +
                $"w0 inc={firstInc.ToString("F4", ic)} lan={firstLan.ToString("F2", ic)} aop={firstAop.ToString("F2", ic)} lpe={firstLpe.ToString("F2", ic)} | " +
                $"wLast inc={lastInc.ToString("F4", ic)} lan={lastLan.ToString("F2", ic)} aop={lastAop.ToString("F2", ic)} lpe={lastLpe.ToString("F2", ic)}");

            InGameAssert.AreEqual(WindowsToCheck, resolved,
                "every congruent synodic window must resolve a sane re-aimed transfer (the model's core claim)");
            // Re-aimed, not transplanted: the conic SHAPE is preserved across windows (congruent)
            // while the inertial ORIENTATION rotates (it aims at where Duna actually is each
            // window). Asserted on the longitude of periapsis (LAN + AoP): the plane-constrained
            // transfer is near-equatorial, where LAN alone is degenerate (KSP pins it to 0 with a
            // +X default node - the old intermittent lan0=lanLast=0.00 failure), while LAN + AoP
            // stays the well-defined periapsis longitude. Wrapped delta so a 360 wrap cannot mask
            // or fake the rotation.
            double lpeDelta = System.Math.Abs(TransferWindowMath.ClampDegrees180(lastLpe - firstLpe));
            InGameAssert.IsTrue(lpeDelta > 1.0,
                $"the transfer orientation must rotate across windows (longitude of periapsis delta={lpeDelta.ToString("F2", ic)} deg; lpe0={firstLpe.ToString("F2", ic)} lpeLast={lastLpe.ToString("F2", ic)})");
        }

        [InGameTest(Category = "Periodicity", Scene = GameScenes.SPACECENTER,
            Description = "Re-aim end-to-end (deterministic, band-edge departure): every synodic window either resolves a sane transfer or declines cleanly to faithful, with identical outcome on re-solve")]
        public void Reaim_KerbinToDuna_BandEdgeWindows_ResolveOrDeclineCleanly()
        {
            var ic = CultureInfo.InvariantCulture;
            ScanContext ctx = BuildPinnedScanOrSkip(KerbinToDuna());
            if (ctx == null)
                return;

            int edgeIdx = ReaimFeasibilityScan.FirstSuccessIndex(ctx.Scan);
            if (edgeIdx < 0)
            {
                InGameAssert.Skip($"no good {ctx.LaunchBodyName}->{ctx.TargetBodyName} departure found in the pinned synodic scan (unexpected on stock)");
                return;
            }
            double edgeDep = ctx.ScanDepartureUTs[edgeIdx];

            // The WEAK (designed) contract at the band edge: per window, resolve sane segments OR
            // decline cleanly to faithful (fail closed, never garbage), and do so DETERMINISTICALLY
            // (cache-cleared re-solve gives the identical outcome). This is the pinned regression
            // case for the old intermittent "window k must resolve" failures: those runs had
            // accidentally picked this band-edge departure off the live clock. Deliberately makes
            // NO claim that any window resolves here; the strong claim is test 1's, on the
            // mid-band departure.
            DriveWindowsResolveOrDeclineCleanly(ctx, edgeDep, "reaim-e2e-edge-" + edgeIdx.ToString(ic),
                requireWindow0Resolve: false, requireAllWindowsResolve: false,
                out string map, out int resolvedCount, out int declinedCount, out long retainedTiltTotal);

            // retained is reported, NOT asserted, at the band edge: this is a Duna departure, so the retain arm
            // is unreachable by the same arithmetic the strict test asserts on - the number is here so a
            // surprise shows up in the log of the cell whose contract is deliberately weak.
            ParsekLog.Info("ReaimE2E",
                $"{ctx.LaunchBodyName}->{ctx.TargetBodyName} band-edge windows (pinned): scanIdx={edgeIdx} edgeDep={edgeDep.ToString("F1", ic)} " +
                $"map={map} resolved={resolvedCount} declined={declinedCount} of {WindowsToCheck} retainedTilt={retainedTiltTotal.ToString(ic)} " +
                $"(decline = clean faithful fall-back; all-decline is a valid fail-closed outcome)");
        }

        [InGameTest(Category = "Periodicity", Scene = GameScenes.SPACECENTER,
            Description = "Re-aim end-to-end (pinned observed 2026-06-11 failure geometry): the near-180 handedness fix resolves the nominal departure prograde (the previous inc=180 retrograde-branch decline); later windows resolve or decline cleanly, expected all-R")]
        public void Reaim_KerbinToDuna_ObservedEdgeDeparture_ResolvesOrDeclinesCleanly()
        {
            var ic = CultureInfo.InvariantCulture;
            ScanContext ctx = BuildGeometryOrSkip(KerbinToDuna());
            if (ctx == null)
                return;

            // M-MIS-1 item 1 + the near-180 handedness fix: a pinned departure UT from the OBSERVED
            // failure mode (see the ObservedEdgeDepartureUT constant for the full reconstruction).
            // BEFORE the fix window k=2 declined with the inc=180 retrograde-branch mismatch; the root
            // cause was a HANDEDNESS FLIP, not infeasibility.
            //
            // CONTRACT (deliberately split - the strong all-R claim is NOT yet live-verified):
            //  - HARD (requireWindow0Resolve): window 0 is the nominal departure at the exact near-180
            //    geometry that used to flip retrograde. The handedness fix makes it converge prograde -
            //    this is the regression the offline UvLambert test (Solve_AntipodalNear180_*) proves, so
            //    it is asserted hard here too.
            //  - SOFT (requireAllWindowsResolve = false): the later synodic windows are EXPECTED to all
            //    resolve too (the R/d map should read all-R), but a decline on a later window can come
            //    from the SEPARATE, still-open M-MIS-3 eccentric-drift tof-band mode (Duna's true anomaly
            //    drifts the required tof outside the resolver's +-6% search), which the handedness fix does
            //    NOT address. That is a clean fail-closed fall-back to faithful, not a handedness
            //    regression, so it must NOT hard-fail this test. The logged R/d map is the live-run
            //    confirmation surface: when an in-game Periodicity batch reads all-R, the strong claim is
            //    confirmed and this can be promoted to requireAllWindowsResolve:true.
            DriveWindowsResolveOrDeclineCleanly(ctx, ObservedEdgeDepartureUT, "reaim-e2e-observed-20260611",
                requireWindow0Resolve: true, requireAllWindowsResolve: false,
                out string map, out int resolvedCount, out int declinedCount, out long retainedTiltTotal);

            ParsekLog.Info("ReaimE2E",
                $"{ctx.LaunchBodyName}->{ctx.TargetBodyName} observed-failure departure (pinned 2026-06-11): depUT={ObservedEdgeDepartureUT.ToString("R", ic)} " +
                $"map={map} resolved={resolvedCount} declined={declinedCount} of {WindowsToCheck} retainedTilt={retainedTiltTotal.ToString(ic)} " +
                $"(near-180 handedness fix: the nominal-departure inc=180 retrograde-branch decline is now resolved prograde; " +
                $"map expected all-R, a later 'd' is the separate M-MIS-3 eccentric-drift mode falling back cleanly, not a handedness regression)");
        }

        // ----- Eccentric-target fixtures (M-MIS-3 stage B): Moho + Eeloo. -----
        //
        // CONTRACT (measure-first; plan section 4.2 + this step's requirements 2-4):
        //  - HARD (asserted every run): the STRUCTURAL contract via DriveWindowsResolveOrDeclineCleanly with
        //    requireWindow0Resolve:true - window 0 (the recorded departure, where the offset recorded tof
        //    synthesizes by construction of the scan) MUST resolve; every window resolves a sane elliptic
        //    PROGRADE conic OR declines cleanly to faithful (null segments, correct window index); the
        //    render-span placement holds (transfer starts at the recorded departure, arrival keeps the span
        //    end); and the outcome is deterministic on a cache-cleared re-solve. requireAllWindowsResolve is
        //    FALSE - an eccentric window that still declines is a clean fail-closed fall-back, NOT a test
        //    failure (the eccentric-window pass/fail is the USER's in-game gate, below).
        //  - SOFT / OBSERVATIONAL (the measurement artifact, NOT an assertion): the per-window R/d map +
        //    the resolved/declined counts logged via ParsekLog.Info. This is the in-game gate the USER reads
        //    to confirm stage B actually pulled the drifted windows from 'd' to 'R'. A pre-stage-B build (or
        //    stage B disabled) is EXPECTED to decline the windows whose geometric tof drifted outside the
        //    recorded +-6% base band; stage B is EXPECTED to resolve them. That delta is the proof, and it is
        //    left to the live run exactly as stage A left requireAllWindowsResolve soft.
        //  - Requirement 3 (NO shape-congruence assertion): like the Duna strict test, these assert per-window
        //    SANE conic + prograde + render-span only. They DO NOT assert sma/ecc recur across windows -
        //    varying sma/ecc per window is CORRECT for an eccentric target (the congruent-window premise is
        //    shape-congruent only for circular targets). The per-window sma/ecc are LOGGED, never asserted.
        //
        // RE-BASELINED 2026-08-11 for the tilt-retention change (docs/dev/plans/
        // reaim-inclined-target-tilt-retention.md, Phase 2). NOTHING WAS DELETED and no assertion was weakened
        // at the structural level - what moved is a POPULATION, not a contract:
        //  - Both targets are genuinely inclined (Moho ~7.0 deg, Eeloo ~6.15 deg), so their adverse-phase
        //    windows hit the achievability gate that used to kill the candidate. Those windows previously had
        //    only one possible reading here - 'd', a clean decline to faithful, with no segments to assert on.
        //    They can now RESOLVE instead, carrying a retained conic whose inclination is deliberately ABOVE the
        //    target-derived bound, which is precisely the case AssertSaneWindowSegments' re-scoped tilt block
        //    now routes to the retention contract (finite + prograde + resolved) instead of the fired/noop bound.
        //    Had the bound been left un-scoped, a legal retained resolve would have red this cell.
        //  - The contract these cells declare is UNCHANGED in both directions: 'R' and 'd' were both legal
        //    before and are both legal now (requireAllWindowsResolve stays false), window 0 is still a HARD
        //    resolve, determinism is still asserted, and the R/d map is still the observational artifact.
        //  - What is NOT claimed: any statement that the new population is better, larger, or correct. Per the
        //    plan's open question 3 the retention change's claim scope is EVE ONLY; Moho/Eeloo are unmeasured
        //    collateral and their retainedTilt count is logged report-only. Do not promote it to an assertion
        //    without a measured A/B, and do not cite these cells as evidence in a lane spec.

        [InGameTest(Category = "Periodicity", Scene = GameScenes.SPACECENTER,
            Description = "Re-aim end-to-end (Moho, eccentric + inclined + near-180): structural contract holds + window 0 resolves; the per-window R/d map is the measure-first stage-B + stage-A-inclination artifact (eccentric-window pass/fail is the user's in-game gate)")]
        public void Reaim_KerbinToMoho_StructuralContractAndWindow0_MeasureRdMap()
        {
            RunEccentricTargetWindows(KerbinToMoho(), "reaim-e2e-moho",
                combinedInclinationCase: true);
        }

        [InGameTest(Category = "Periodicity", Scene = GameScenes.SPACECENTER,
            Description = "Re-aim end-to-end (Eeloo, high eccentricity): structural contract holds + window 0 resolves; the per-window R/d map is the measure-first stage-B isolate artifact (eccentric-window pass/fail is the user's in-game gate)")]
        public void Reaim_KerbinToEeloo_StructuralContractAndWindow0_MeasureRdMap()
        {
            RunEccentricTargetWindows(KerbinToEeloo(), "reaim-e2e-eeloo",
                combinedInclinationCase: false);
        }

        // ----- The BAND WALK cell (M-MIS-3 behavioural half): the expansion region is USED, not just computed. -----
        //
        // WHAT WAS OPEN. V12A pinned the band as COMPUTED at Eeloo's e=0.26 (`halfWidthFraction=0.1900`), but
        // across the whole log archive no ACCEPTED candidate ever sat outside the recorded +-6% base band: 79
        // `devFromRecorded` emissions, 4 genuine non-zero accepts, max |k| = 7 against baseSteps 12. So the
        // eccentricity-widened region (|k| > 12) had never been entered and MaxHalfWidthFraction was an
        // unreached ceiling. This cell is the closure: it drives departures at which the FIRST candidate the
        // synthesizer accepts lies in that region.
        //
        // WHY THE SIBLING CELL COULD NEVER SHOW THIS, and it is not a defect in it. RunEccentricTargetWindows
        // drives `midIdx = ReaimFeasibilityScan.CenterOfLongestRunIndex(ctx.Scan, cyclic: true)` - the centre
        // of the longest run of departures whose STEP-0 tof synthesizes, i.e. BY CONSTRUCTION the most
        // comfortable departure in the band. At such a departure step 0 is accepted immediately and no
        // expansion step is ever probed. The departures that walk the band are exactly the ones `ctx.Scan`
        // marks INFEASIBLE (scan[i] tests the recorded tof ALONE), which the mid-band pick is built to skip.
        // This cell drives those, and asserts that premise rather than assuming it.
        //
        // WHAT INFLUENCES ACCEPTANCE, AND WHAT DECIDES IT. The band does not decide. The TILT GATE is the
        // first filter: a candidate whose transfer-plane inclination exceeds
        // ReaimTransferSynthesizer.InclinationBoundDegrees takes the correction path (`state=fired`), one
        // under it takes the noop path. But the gate is NOT the arbiter - PatchedConics is, and a
        // fired-correction conic can still find the encounter and be accepted. That distinction was measured,
        // not reasoned: a pure tilt-gate model named five departures whose gate first opens outside the base
        // band, and on the 2026-08-15 flight the live synthesizer accepted STEP 0 at two of them (scan
        // indices 0 and 1, step-0 inclinations 35 and 44 deg) while accepting exactly where the model said at
        // the other three. So a gate opening outside the base band is NECESSARY for a walk and not
        // SUFFICIENT, which is why this cell measures the map rather than asserting a predicted one, and why
        // the count below is whatever the arbiter reports (three, on that flight) rather than a pinned five.
        //
        // WHY IT DRIVES TrySynthesizeTransfer DIRECTLY rather than reading the resolved segments. The accepted
        // tof is NOT recoverable from the assembled transfer segment: ReaimPlaybackResolver clamps the render
        // span with `newArrivalUT = min(rawArrivalUT, plan.RecordedArrivalUT)` (ReaimPlaybackResolver.cs:571),
        // so a LONGER-than-recorded accepted tof - which is exactly what every walking departure here produces
        // - reads back as the recorded tof and the assertion would silently pass on the wrong quantity.
        // TrySynthesizeTransfer IS the accept/reject arbiter the resolver consults, PatchedConics tail
        // included, so walking the product's own candidate list through it measures the real thing. The
        // resolver is then driven once end to end, so the cell also states that a walking departure produces a
        // window that actually resolves.
        //
        // COST: the candidate walk short-circuits at the first accept, so this is a few hundred synth calls -
        // a small fraction of the manual-only feasibility sweep's work, and batch-safe.
        //
        // The headless siblings (Source/Parsek.Tests/EelooBandWalkTests.cs) PREDICT these indices and step
        // counts from a calibrated two-body model; they cannot prove acceptance because the encounter check is
        // Unity-bound. This cell is that prediction's arbiter, so a disagreement is a real finding either way.
        [InGameTest(Category = "Periodicity", Scene = GameScenes.SPACECENTER,
            Description = "Re-aim band WALK (Eeloo, e=0.26): maps where the FIRST accepted candidate lands at the pinned-scan departures whose step-0 tof is infeasible, and whether any sits OUTSIDE the recorded +-6% base band (M-MIS-3 behavioural half; reading posture since the 2026-12-18 re-aim repairs, the band bound is asserted)")]
        public void Reaim_KerbinToEeloo_BandWalk_AcceptsOutsideTheBaseBand()
        {
            var ic = CultureInfo.InvariantCulture;
            ScanContext ctx = BuildPinnedScanOrSkip(KerbinToEeloo());
            if (ctx == null)
                return;

            double eTarget = ctx.TargetBody.orbit != null ? ctx.TargetBody.orbit.eccentricity : 0.0;
            double scaledHalfWidth = ReaimTofSearch.HalfWidthFraction(eTarget);
            if (!(scaledHalfWidth > ReaimTofSearch.BaseHalfWidthFraction))
            {
                InGameAssert.Skip(
                    $"{ctx.TargetBodyName} eTarget={eTarget.ToString("F4", ic)} no longer widens the band past " +
                    $"the {ReaimTofSearch.BaseHalfWidthFraction.ToString("F2", ic)} base - there is no expansion " +
                    "region to walk (stock ecc drifted); re-pin the fixture");
                return;
            }

            // READING POSTURE (2026-08-15). This cell MEASURES where the first accepted candidate lands at
            // every departure in the pinned scan and logs the map; the closure assertion is armed only for
            // what the map shows. It is deliberately not pinned to a headless prediction: the first
            // attempt pinned five departures the pure tilt-gate model said would walk, and the live
            // synthesizer ACCEPTED step 0 at the first of them. The model was not wrong about the tilt gate
            // - it reproduces the logged inclinations exactly - it was wrong to assume a fired correction
            // then dies at the encounter check. That is true at the M2 window-1 geometry and is NOT a law,
            // and it is precisely the Unity-bound half a headless cell cannot see. So the arbiter measures.
            IReadOnlyList<double> candidateTofs = ReaimTofSearch.BuildCandidateTofs(
                ctx.TofSeconds, ctx.GeomTofSeconds, eTarget);

            // WHY THE SIBLING CELL NEVER WALKS, asserted as a structural fact rather than re-measured. The
            // mid-band pick is the centre of a run of scan-FEASIBLE departures, so step 0 synthesizes there
            // by definition of the scan and no expansion step is ever probed. Deliberately NOT written as
            // "re-drive the synthesizer at midIdx and assert it accepts candidate 0": that assertion is
            // implied by the scan the same function already built, so it could only ever fail on the
            // synthesizer non-determinism documented at the log line below - a flake source wearing a
            // control's name, proving nothing it does not already know.
            int midIdx = ReaimFeasibilityScan.CenterOfLongestRunIndex(ctx.Scan, cyclic: true);
            if (midIdx >= 0)
            {
                InGameAssert.IsTrue(ctx.Scan[midIdx],
                    $"the mid-band pick (scanIdx={midIdx.ToString(ic)}) must be a step-0-FEASIBLE departure - " +
                    "that is the structural reason the sibling cell can never walk the band");
            }

            // The map. Only step-0-INFEASIBLE departures can possibly walk (scan[i] tests the recorded tof
            // alone), so the walk search runs on those; a feasible departure accepts at candidate 0 by
            // definition of the scan and is counted without re-driving the synthesizer.
            int walked = 0;
            int declinedEntirely = 0;
            int acceptedInsideBase = 0;
            int deepestWalking = -1;
            double deepestWalkFraction = 0.0; // deepest OUTSIDE-band accept; stays 0.0000 if none walked
            var detail = new StringBuilder();
            for (int idx = 0; idx < ctx.Scan.Length; idx++)
            {
                if (ctx.Scan[idx])
                    continue; // step 0 synthesizes here; nothing to walk

                double depUT = ctx.ScanDepartureUTs[idx];
                int accepted = FirstAcceptedCandidateIndex(ctx, depUT, candidateTofs);
                if (accepted < 0)
                {
                    declinedEntirely++;
                    detail.Append($" {idx.ToString(ic)}:declined");
                    continue;
                }

                double usedTof = candidateTofs[accepted];
                double devFraction = System.Math.Abs(usedTof - ctx.TofSeconds) / ctx.TofSeconds;

                // Invariant (c) holds regardless of where the walk lands: the widening is BOUNDED. This one
                // is safe to assert unconditionally because it is a property of the band law, not of the
                // geometry, and a breach would mean the law leaked rather than that the window walked.
                InGameAssert.IsTrue(devFraction <= scaledHalfWidth + 1e-9,
                    $"scanIdx={idx.ToString(ic)} accepted at |dev|/recordedTof={devFraction.ToString("F4", ic)} " +
                    $"beyond the scaled half-width {scaledHalfWidth.ToString("F4", ic)} (invariant c)");

                if (devFraction > ReaimTofSearch.BaseHalfWidthFraction)
                {
                    walked++;
                    if (devFraction > deepestWalkFraction)
                    {
                        deepestWalkFraction = devFraction;
                        deepestWalking = idx;
                    }
                }
                else
                {
                    acceptedInsideBase++;
                }
                detail.Append($" {idx.ToString(ic)}:cand={accepted.ToString(ic)}" +
                              $",dev={devFraction.ToString("F4", ic)}");
            }

            // Grep-stable measurement line. A NEW line deliberately, NOT a token appended to
            // ReaimPlaybackResolver's `re-aimed transfer ready:` line - V12A arms adjacent substrings of that
            // line and a sibling lane arms more, so editing it would red correct runs elsewhere.
            // FIELD ORDER IS LOAD-BEARING, because the harness arms a SUBSTRING of this line. The
            // closure's stable quantities come FIRST as one contiguous run - the out-of-band count, how deep
            // the deepest one went, and the three band constants it is judged against - and everything
            // volatile is pushed after the first `|`. The reason is measured: TrySynthesizeTransfer's
            // PatchedConics tail is NOT reproducible run to run. Two runs of this very cell five minutes
            // apart (logs/2026-08-15_1517 and _1521, same DLL, same fixture) disagreed at scanIdx=36, where
            // the first accepted candidate moved k=+2 -> k=+3. That flip stayed inside the base band and so
            // moved none of the armed numbers, but a flip at a departure sitting near the 0.06 edge WOULD
            // move `insideBaseBand`/`declined`/`step0Infeasible`. Those counts stay in the log, where a
            // reader wants them, and OUT of the armed prefix, where they would red a daily-tier spec on a
            // non-defect. The walking departures themselves are deep in the expansion (candidates 32/48/62,
            // nowhere near a boundary) and reproduced exactly across both runs, which is why the leading
            // fields are the safe ones to pin.
            ParsekLog.Info("ReaimE2E",
                $"band walk {ctx.LaunchBodyName}->{ctx.TargetBodyName}: " +
                $"outsideBaseBand={walked.ToString(ic)} " +
                $"deepestWalk={deepestWalkFraction.ToString("F4", ic)} " +
                $"baseHalfWidth={ReaimTofSearch.BaseHalfWidthFraction.ToString("F4", ic)} " +
                $"scaledHalfWidth={scaledHalfWidth.ToString("F4", ic)} eTarget={eTarget.ToString("F4", ic)} " +
                $"| scanSteps={ctx.Scan.Length.ToString(ic)} " +
                $"step0Infeasible={(walked + declinedEntirely + acceptedInsideBase).ToString(ic)} " +
                $"insideBaseBand={acceptedInsideBase.ToString(ic)} declined={declinedEntirely.ToString(ic)} " +
                $"recordedTof={ctx.TofSeconds.ToString("F0", ic)} geomTof={ctx.GeomTofSeconds.ToString("F0", ic)} |" +
                detail.ToString());

            // THE CLOSURE ASSERTION WAS DISARMED 2026-12-18, READING POSTURE AGAIN. It was armed 2026-08-15
            // as `walked >= 1` (at least one departure accepts OUTSIDE the recorded +-6% base band, the
            // M-MIS-3 behavioural closure). The three walking departures (scan indices 24, 25, 26) left
            // step 0 because a fired tilt re-pin then missed Eeloo (in the headless model; there the
            // Newton iteration of UvLambert also fails to converge at 25 and 26); the two repairs of
            // docs/dev/plans/plan-reaim-fixed-vinf-transfer-search.md (the bracketed Lambert fallback and
            // the re-pin-miss retain) remove both causes, and the headless model then accepts step 0 at all
            // 48 pinned departures, so nothing walks. Whether the widened band is still reached on the
            // direct path is exactly the plan's step-3 reading: the next flight of M2 prints this cell's
            // `outsideBaseBand=` and decides whether the cell is deleted or re-armed on what it shows
            // (todo REAIM-ECCENTRIC-FIXED-VINF-SEARCH). Invariant (c) above stays asserted.

            // END TO END, ON THE DEEPEST WALK. Driving the resolver here is what makes the closure
            // PRODUCT-VISIBLE rather than synthesizer-level, and it is driven at the DEEPEST-walking
            // departure deliberately: that is the strongest available statement, and it is the one the
            // resolver's own `re-aimed transfer ready:` line then reports a devFromRecorded for. That line -
            // not this one - is the primary evidence, because it is ReaimPlaybackResolver itself, not this
            // cell's re-walk, choosing a tof outside the base band. `map` is REPORTED, not asserted beyond
            // window 0: requireAllWindowsResolve stays false, so a later window declining cleanly is a legal
            // outcome for an awkward departure and must not red the closure.
            if (deepestWalking >= 0)
            {
                DriveWindowsResolveOrDeclineCleanly(
                    ctx, ctx.ScanDepartureUTs[deepestWalking],
                    "reaim-e2e-eeloo-bandwalk-" + deepestWalking.ToString(ic),
                    requireWindow0Resolve: true, requireAllWindowsResolve: false,
                    out string map, out int resolvedCount, out int declinedCount, out long retainedTiltTotal);

                ParsekLog.Info("ReaimE2E",
                    $"band walk {ctx.LaunchBodyName}->{ctx.TargetBodyName} resolver end-to-end: " +
                    $"scanIdx={deepestWalking.ToString(ic)} deepestWalk={deepestWalkFraction.ToString("F4", ic)} " +
                    $"map={map} resolved={resolvedCount.ToString(ic)} " +
                    $"declined={declinedCount.ToString(ic)} retainedTilt={retainedTiltTotal.ToString(ic)}");
            }
        }

        /// <summary>
        /// Walks <paramref name="candidateTofs"/> in the builder's own order and returns the index of the
        /// FIRST candidate <see cref="ReaimTransferSynthesizer.TrySynthesizeTransfer"/> accepts for a
        /// departure at <paramref name="departureUT"/>, or -1 when every candidate is rejected. Short-circuits
        /// at the first accept.
        /// <para>
        /// This matches what ReaimPlaybackResolver's candidate loop does (ReaimPlaybackResolver.cs:465-477)
        /// only because THIS FIXTURE satisfies three conditions, none of which this helper enforces:
        /// (1) the resolver derives <c>progradeWanted</c> from the recorded heliocentric inclination
        /// (ReaimPlaybackResolver.cs:319-322), which BuildMemberAndPlan leaves at 0, so prograde is correct
        /// here; (2) the fixture's park segment is launch-body rather than heliocentric, so
        /// <c>hasDepartureOverride</c> is false and the resolver selects BuildCandidateTofs rather than
        /// BuildParkingCandidateTofs (ReaimPlaybackResolver.cs:456-458); and (3) the caller passes the
        /// resolver's own window-0 departure UT. A fixture breaking any of the three would make this a
        /// DIFFERENT search from the resolver's. The claim is corroborated rather than assumed: on the
        /// 2026-08-15 flight the resolver's own `re-aimed transfer ready:` line reported the same tof this
        /// helper picked for the driven departure.
        /// </para>
        /// </summary>
        private static int FirstAcceptedCandidateIndex(
            ScanContext ctx, double departureUT, IReadOnlyList<double> candidateTofs)
        {
            for (int i = 0; i < candidateTofs.Count; i++)
            {
                double tof = candidateTofs[i];
                if (tof <= 0.0)
                    continue;
                if (ReaimTransferSynthesizer.TrySynthesizeTransfer(
                        ctx.LaunchBody, ctx.TargetBody, departureUT, tof, prograde: true,
                        out _, out _, out _, out _))
                    return i;
            }
            return -1;
        }

        // ----- Inclined-target RETENTION cell (Kerbin->Eve): the 2026-08-11 disposition change, in-game. -----
        //
        // WHAT THIS PROVES that no other cell here does. The Duna cells prove the tilt correction FIRES and the
        // gate never reports unreachable; the Moho/Eeloo cells accept resolve-or-decline and claim nothing about
        // which. None of them can distinguish "the gate said unreachable and we kept the conic" from "the gate
        // said unreachable and we threw the window away" - which is exactly the disposition that changed. This
        // cell drives a geometry where the gate REALLY DOES report unreachable (Eve at an off-node departure)
        // and asserts all four halves of the retention contract on it:
        //   1. the retain arm actually executed (RetainedTiltCount delta >= 1) - the premise check, without
        //      which the rest is vacuous. If the pinned band contains no retaining departure the cell SKIPS
        //      rather than asserting against an assumed geometry;
        //   2. it emitted the grep-stable `state=retained reason=unreachable-plane` line (the log surface the
        //      harness and the V8 lane read; asserted through a scoped observer so a Verbose setting cannot
        //      silently make the claim untestable);
        //   3. the retained conic still ENCOUNTERS Eve - the encounter check remained the arbiter. Asserted as
        //      metres-vs-SOI distances rather than inferred from the boolean, at BOTH instants: the ARRIVAL
        //      (the premise - it would fail if the change's premise were wrong) and the REPORTED SOI ENTRY
        //      (the downstream handoff instant - it DID fail on run 2026-08-11_1213, which is how finding
        //      SYNTH-SOI-ENTRY-FASTPATH-LAUNCH-TRANSITION was caught and fixed in this branch);
        //   4. at least one driven window RESOLVES rather than falling back faithful - the product-visible
        //      outcome the whole change exists for.
        // Read together, 1+3 are the statement "an unreachable-plane verdict no longer costs the window".
        [InGameTest(Category = "Periodicity", Scene = GameScenes.SPACECENTER,
            Description = "Re-aim end-to-end (Eve, inclined target at an off-node departure): the unreachable-plane tilt gate RETAINS the un-corrected conic instead of killing the candidate - the retain arm fires, logs state=retained reason=unreachable-plane, the retained transfer still arrives inside Eve's SOI, and the window resolves instead of falling back faithful")]
        public void Reaim_KerbinToEve_UnreachablePlaneRetainsTiltAndStillEncounters()
        {
            var ic = CultureInfo.InvariantCulture;
            ScanContext ctx = BuildPinnedScanOrSkip(KerbinToEve());
            if (ctx == null)
                return;

            // Find a departure in the pinned band that actually EXERCISES the retain arm. Deliberately NOT the
            // mid-band pick the sibling cells use: whether the achievability gate reports unreachable depends on
            // where r1 sits relative to Eve's node line, so the mid-band departure is not guaranteed to be a
            // retaining one and asserting >=1 retain on it would be a bet on the pinned scan base rather than a
            // test of the disposition. Re-running TrySynthesizeTransfer per feasible step is the same call the
            // scan already made (deterministic within a frame - see the header) and stops at the first hit, so
            // this normally costs one extra solve.
            int retainIdx = -1;
            int feasible = 0;
            long probeRetains = 0L;
            double probeSoiEntryUT = double.NaN;
            Orbit probeTransfer = null;
            CelestialBody probeEncounter = null;
            for (int i = 0; i < ScanSteps; i++)
            {
                if (!ctx.Scan[i])
                    continue;
                feasible++;
                long retainedBeforeProbe = ReaimTransferSynthesizer.RetainedTiltCount;
                bool probeOk = ReaimTransferSynthesizer.TrySynthesizeTransfer(
                    ctx.LaunchBody, ctx.TargetBody, ctx.ScanDepartureUTs[i], ctx.TofSeconds, prograde: true,
                    out Orbit transfer, out double soiEntryUT, out CelestialBody enc, out _);
                long retainsHere = ReaimTransferSynthesizer.RetainedTiltCount - retainedBeforeProbe;
                if (probeOk && retainsHere > 0L)
                {
                    retainIdx = i;
                    probeRetains = retainsHere;
                    probeSoiEntryUT = soiEntryUT;
                    probeTransfer = transfer;
                    probeEncounter = enc;
                    break;
                }
            }
            if (retainIdx < 0)
            {
                // Self-set-up failed: no departure in this pinned synodic period both retains AND encounters, so
                // there is no retention to observe. SKIP rather than assert against an assumed geometry - the
                // required context is a Kerbin->Eve departure OFF Eve's node line (near the nodes the gate is
                // safe and the correction simply fires, which is the Duna cells' contract, not this one).
                // Re-pin PinnedScanBaseUT if a stock rebalance ever empties the band.
                InGameAssert.Skip(
                    $"no {ctx.LaunchBodyName}->{ctx.TargetBodyName} departure in the pinned scan both RETAINS an unreachable-plane conic and encounters " +
                    $"(feasible={feasible.ToString(ic)}/{ScanSteps.ToString(ic)} of the band); the retain arm needs an off-node departure geometry - re-pin PinnedScanBaseUT");
                return;
            }
            double retainDep = ctx.ScanDepartureUTs[retainIdx];

            // (2) THE LOG SURFACE. Re-run the same solve with a scoped observer + a forced Verbose gate, so the
            // assertion measures the EMISSION rather than the runtime verboseLogging setting. TestObserverForTesting
            // (not TestSinkForTesting) is used on purpose: it observes the rendered line and STILL lets Debug.Log
            // run, so the evidence also lands in KSP.log for the flight reading. Both fields are restored to their
            // previous values in a finally - never ResetTestOverrides, which would clear unrelated state the batch
            // runner owns.
            bool sawRetainedLine = false;
            string retainedLine = null;
            System.Action<string> previousObserver = ParsekLog.TestObserverForTesting;
            bool? previousVerbose = ParsekLog.VerboseOverrideForTesting;
            try
            {
                ParsekLog.VerboseOverrideForTesting = true;
                ParsekLog.TestObserverForTesting = line =>
                {
                    if (!sawRetainedLine && line != null
                        && line.Contains("tilt-correction") && line.Contains("state=retained reason=unreachable-plane"))
                    {
                        sawRetainedLine = true;
                        retainedLine = line;
                    }
                };
                ReaimTransferSynthesizer.TrySynthesizeTransfer(
                    ctx.LaunchBody, ctx.TargetBody, retainDep, ctx.TofSeconds, prograde: true,
                    out _, out _, out _, out _);
            }
            finally
            {
                ParsekLog.TestObserverForTesting = previousObserver;
                ParsekLog.VerboseOverrideForTesting = previousVerbose;
            }
            InGameAssert.IsTrue(sawRetainedLine,
                $"the retain disposition must emit the grep-stable tilt-correction line at the departure that retained " +
                $"(scanIdx={retainIdx.ToString(ic)} depUT={retainDep.ToString("F1", ic)}); " +
                "expected a `tilt-correction ... state=retained reason=unreachable-plane` line - the harness and the V8 lane read that token");

            // (3) THE ENCOUNTER, measured on BOTH instants. The synthesizer only returns true when patched
            // conics promote the target encounter or the proximity sweep finds the SOI, but assert the geometry
            // directly rather than trusting the boolean. TWO SEPARATE CLAIMS, kept separate because they failed
            // separately once (harness run 2026-08-11_1213):
            //   3a. THE PREMISE - at arrivalUT the conic is at the target's CENTRE. This is what tilt retention
            //       rests on (plane(r1,r2) is the unique plane through both endpoints, so the un-flattened conic
            //       hits r2 exactly), and it measured 0 m on all 34 successful Eve syntheses of that run,
            //       including every retained one, up to 43.5 deg of retained tilt.
            //   3b. THE REPORTED HANDOFF INSTANT is genuinely a target SOI entry - strictly after departure and
            //       inside the SOI. This is the one that red: stock's patched-conic fast path reported
            //       `UTsoi == departureUT` (the LAUNCH-body transition, since r1 sits at Kerbin's centre) while
            //       the transfer was 23.4 Gm from Eve. Fixed in the same branch by
            //       ReaimTransferSynthesizer.IsGenuineTargetSoiEntry + fall-through to the proximity sweep
            //       (finding SYNTH-SOI-ENTRY-FASTPATH-LAUNCH-TRANSITION); this cell is the in-game guard that
            //       the fix holds. Asserting only 3a would let the bad instant keep shipping to the seam
            //       machinery; asserting only 3b would never state the premise at all.
            // All positions are parent-relative from the same orbit API (no swizzle on either side), so every
            // difference below is frame-consistent.
            InGameAssert.AreEqual(ctx.TargetBody, probeEncounter,
                $"the retained conic's encounter body must be {ctx.TargetBodyName}");
            InGameAssert.IsTrue(probeTransfer != null, "the retained conic must be returned for inspection");
            double targetSoi = ctx.TargetBody.sphereOfInfluence;
            InGameAssert.IsTrue(targetSoi > 0.0 && !double.IsNaN(targetSoi),
                $"{ctx.TargetBodyName} must report a finite positive SOI radius (got {targetSoi.ToString("R", ic)})");

            // 3a - the premise, at the ARRIVAL instant (deliberately not the reported entry).
            double retainArrivalUT = retainDep + ctx.TofSeconds;
            double arrivalMiss = (probeTransfer.getRelativePositionAtUT(retainArrivalUT)
                - ctx.TargetBody.orbit.getRelativePositionAtUT(retainArrivalUT)).magnitude;
            InGameAssert.IsTrue(arrivalMiss <= targetSoi,
                $"THE PREMISE: the RETAINED (un-flattened) transfer must reach {ctx.TargetBodyName} at arrivalUT - " +
                $"arrivalMiss={arrivalMiss.ToString("F0", ic)}m vs SOI={targetSoi.ToString("F0", ic)}m at arrivalUT={retainArrivalUT.ToString("R", ic)}. " +
                "plane(r1,r2) passes through the target's centre at arrival BY CONSTRUCTION, while the flatten the gate refused " +
                "would have missed by several SOI radii. A failure HERE means the retention premise itself is wrong, not the reporting");

            // 3b - the reported handoff instant, post-fix.
            InGameAssert.IsTrue(!double.IsNaN(probeSoiEntryUT) && !double.IsInfinity(probeSoiEntryUT)
                    && probeSoiEntryUT > retainDep && probeSoiEntryUT <= retainArrivalUT + 1.0,
                $"the reported SOI-entry UT must be finite and STRICTLY inside the transfer span " +
                $"(soiEntryUT={probeSoiEntryUT.ToString("R", ic)} span=({retainDep.ToString("R", ic)},{retainArrivalUT.ToString("R", ic)}]); " +
                "soiEntryUT == departureUT is the launch-SOI transition leaking out of stock's patched-conic fast path " +
                "(SYNTH-SOI-ENTRY-FASTPATH-LAUNCH-TRANSITION) - the synthesizer must reject it and fall through to the proximity sweep");
            double soiEntryMiss = (probeTransfer.getRelativePositionAtUT(probeSoiEntryUT)
                - ctx.TargetBody.orbit.getRelativePositionAtUT(probeSoiEntryUT)).magnitude;
            InGameAssert.IsTrue(
                ReaimTransferSynthesizer.IsGenuineTargetSoiEntry(probeSoiEntryUT, retainDep, soiEntryMiss, targetSoi),
                $"the reported SOI-entry instant must be a GENUINE {ctx.TargetBodyName} entry: " +
                $"miss={soiEntryMiss.ToString("F0", ic)}m vs SOI={targetSoi.ToString("F0", ic)}m at soiEntryUT={probeSoiEntryUT.ToString("R", ic)} " +
                $"(dep={retainDep.ToString("R", ic)}). Shares the production predicate so test and code agree on 'genuine'; " +
                "this instant is what the arrival seam / capture re-time consume downstream");

            // (4) THE PRODUCT-VISIBLE OUTCOME. Drive the real per-window resolver at that departure under the
            // same structural contract the sibling cells use (window 0 HARD - the probe just proved it
            // synthesizes; all-windows SOFT - a later window's own geometry may legitimately decline).
            long retainedTiltBeforeDrive = ReaimTransferSynthesizer.RetainedTiltCount;
            DriveWindowsResolveOrDeclineCleanly(ctx, retainDep, "reaim-e2e-eve-" + retainIdx.ToString(ic),
                requireWindow0Resolve: true, requireAllWindowsResolve: false,
                out string map, out int resolvedCount, out int declinedCount, out long retainedTiltTotal);

            double launchInc = ctx.LaunchBody.orbit.inclination;
            double targetInc = ctx.TargetBody.orbit.inclination;
            ParsekLog.Info("ReaimE2E",
                $"{ctx.LaunchBodyName}->{ctx.TargetBodyName} inclined-target retention (pinned): scanIdx={retainIdx} depUT={retainDep.ToString("F1", ic)} " +
                $"feasible={feasible}/{ScanSteps} probeRetains={probeRetains.ToString(ic)} " +
                $"targetInc={targetInc.ToString("F4", ic)} bound={ReaimTransferSynthesizer.InclinationBoundDegrees(launchInc, targetInc).ToString("F4", ic)} " +
                $"probeInc={probeTransfer.inclination.ToString("F4", ic)} arrivalMiss={arrivalMiss.ToString("F0", ic)}m " +
                $"soiEntryMiss={soiEntryMiss.ToString("F0", ic)}m soi={targetSoi.ToString("F0", ic)}m " +
                $"arrivalUT={retainArrivalUT.ToString("R", ic)} soiEntryUT={probeSoiEntryUT.ToString("R", ic)} " +
                $"| map={map} resolved={resolvedCount} declined={declinedCount} of {WindowsToCheck} " +
                $"retainedTilt={retainedTiltTotal.ToString(ic)} (drive base={retainedTiltBeforeDrive.ToString(ic)}) | " +
                $"retainedLine={(retainedLine ?? "<none>")}");

            InGameAssert.IsTrue(resolvedCount >= 1,
                $"at least one {ctx.LaunchBodyName}->{ctx.TargetBodyName} window must RESOLVE rather than fall back to the faithful recorded transfer " +
                $"(map={map} resolved={resolvedCount} declined={declinedCount}); before the retention change every candidate of an unreachable-plane window died and the whole window went faithful");
            InGameAssert.IsTrue(retainedTiltTotal >= 1L,
                $"the driven windows must exercise the retain arm at least once (retainedTilt={retainedTiltTotal.ToString(ic)}); " +
                "a zero here means this departure no longer reaches the unreachable-plane branch through the resolver's own tof band, so the cell would be asserting the resolve of a fired/noop window and proving nothing about retention");
        }

        // The shared eccentric-target driver. Picks the band CENTER departure (the stable mid-band pick, like
        // the strict Duna test) from the pinned scan run with the OFFSET recorded tof, then drives the windows
        // under the structural-hard / all-resolve-soft contract and emits the per-window R/d measurement map.
        // combinedInclinationCase only flavours the log line (Moho also exercises stage A's un-projection
        // inclination lift); the assertions are identical for both targets.
        private static void RunEccentricTargetWindows(
            ReaimFixture fixture, string memberIdPrefix, bool combinedInclinationCase)
        {
            var ic = CultureInfo.InvariantCulture;
            ScanContext ctx = BuildPinnedScanOrSkip(fixture);
            if (ctx == null)
                return;

            // Sanity-check the offset construction against the live stage-B band law so a fixture that has
            // been mis-tuned (offset inside the base band => stage B is a no-op, or outside the scaled band
            // => geomTof is unreachable even after stage B) is caught here instead of silently proving
            // nothing. This is a STRUCTURAL assertion on the fixture's own numbers, not on a magic constant:
            // it reads ReaimTofSearch's BaseHalfWidthFraction / HalfWidthFraction, so re-pinning those
            // measure-first placeholders cannot break it as long as the fixture offset is chosen sanely.
            double eTarget = ctx.TargetBody.orbit.eccentricity;
            double absOffset = System.Math.Abs(fixture.RecordedTofOffsetFraction);
            double scaledHalfWidth = ReaimTofSearch.HalfWidthFraction(eTarget);
            // Lower bound: a HARD assert. It compares two FIXED constants (the fixture's authored offset vs the
            // fixed base band), independent of stock numbers, so a failure here is always a fixture-authoring
            // bug (offset placed inside the base band => stage B is a no-op and the fixture proves nothing).
            InGameAssert.IsTrue(absOffset > ReaimTofSearch.BaseHalfWidthFraction,
                $"{ctx.TargetBodyName} recorded-tof offset ({absOffset.ToString("F4", ic)}) must exceed the base band " +
                $"({ReaimTofSearch.BaseHalfWidthFraction.ToString("F4", ic)}) so geomTof lands OUTSIDE the pre-stage-B +-6% search (else stage B proves nothing)");
            // Upper bound: a clean SKIP, not a hard assert. This guard reads the LIVE stock eccentricity
            // (ctx.TargetBody.orbit.eccentricity), so a future stock rebalance that drops the target's ecc far
            // enough would shrink the scaled band below the fixture's fixed offset and make geomTof unreachable
            // even after stage B. That is a fixture-tuning issue for the new stock numbers, NOT a regression in
            // the production code under test, so it must skip (re-pin the fixture offset or PinnedScanBaseUT),
            // not fail. The measure-first canary stays honest either way.
            if (absOffset >= scaledHalfWidth)
            {
                InGameAssert.Skip(
                    $"{ctx.TargetBodyName} recorded-tof offset ({absOffset.ToString("F4", ic)}) is no longer INSIDE the eccentricity-scaled band " +
                    $"({scaledHalfWidth.ToString("F4", ic)} for live eTarget={eTarget.ToString("F4", ic)}) - stage B cannot reach geomTof for this fixture; " +
                    "re-pin the fixture offset (stock ecc may have drifted)");
                return;
            }

            int midIdx = ReaimFeasibilityScan.CenterOfLongestRunIndex(ctx.Scan, cyclic: true);
            if (midIdx < 0)
            {
                // No feasible window-0 departure for the OFFSET recorded tof on stock. Skip (not a failure):
                // the scan tests window-0 synthesis at the offset tof, and a target/offset pairing that finds
                // none in this pinned synodic period cannot drive the contract. The user re-pins the offset
                // or PinnedScanBaseUT (open question 3) if this skips in the live batch.
                InGameAssert.Skip($"no feasible {ctx.LaunchBodyName}->{ctx.TargetBodyName} window-0 departure for the offset recorded tof in the pinned scan");
                return;
            }
            double midDep = ctx.ScanDepartureUTs[midIdx];

            // HARD: structural contract + window 0 resolves. SOFT: all-windows (requireAllWindowsResolve:false).
            DriveWindowsResolveOrDeclineCleanly(ctx, midDep, memberIdPrefix + "-mid-" + midIdx.ToString(ic),
                requireWindow0Resolve: true, requireAllWindowsResolve: false,
                out string map, out int resolvedCount, out int declinedCount, out long retainedTiltTotal);

            // The measurement artifact (SOFT/observational): the R/d map + the recorded/geom tof centers + the
            // offset, so the live-run reader can see whether stage B's ecc band pulled the drifted windows from
            // 'd' to 'R'. The eccentric-window pass/fail is the USER's in-game gate, NOT an assertion here.
            //
            // retainedTilt is the SAME KIND of number for the 2026-08-11 retention change, and it is REPORT-ONLY
            // for exactly the reason the plan's open question 3 settles: the claim scope of that change is EVE
            // ONLY (measured + lane-re-pinned). Moho (inc ~7 deg) and Eeloo (inc ~6.15 deg) are inclined enough
            // that their adverse-phase windows hit the same achievability gate, so windows that previously
            // declined to faithful may now RESOLVE carrying a retained tilt above the target-derived bound. That
            // is the intended collateral, but it is UNMEASURED collateral - no lane pins it, no A/B run has read
            // it - so nothing here asserts a count, a direction, or an improvement. Both outcomes stay legal:
            // 'R' with retainedTilt>0 (a retained conic that genuinely encounters) and 'd' (a retained conic that
            // still missed the SOI, or any other fail-closed branch), and a 'd' now co-occurs with the Phase-1
            // `reaim window fell back faithful:` Warn in KSP.log naming the window and its failReason. Read those
            // two numbers together off a live run before anyone promotes this to a claim.
            double offsetSeconds = ctx.TofSeconds - ctx.GeomTofSeconds;
            ParsekLog.Info("ReaimE2E",
                $"{ctx.LaunchBodyName}->{ctx.TargetBodyName} eccentric windows (pinned mid-band, stage-B measure-first): " +
                $"scanIdx={midIdx} midDep={midDep.ToString("F1", ic)} eTarget={eTarget.ToString("F4", ic)} " +
                $"targetInc={ctx.TargetBody.orbit.inclination.ToString("F4", ic)} " +
                $"recordedTof={ctx.TofSeconds.ToString("F0", ic)} geomTof={ctx.GeomTofSeconds.ToString("F0", ic)} " +
                $"offset={fixture.RecordedTofOffsetFraction.ToString("F4", ic)}({offsetSeconds.ToString("F0", ic)}s) " +
                $"scaledHalfWidth={scaledHalfWidth.ToString("F4", ic)} synodic={ctx.SynodicSeconds.ToString("F0", ic)} | " +
                $"map={map} resolved={resolvedCount} declined={declinedCount} of {WindowsToCheck} retainedTilt={retainedTiltTotal.ToString(ic)} | " +
                (combinedInclinationCase
                    ? "COMBINED case: also validates stage A's un-projection inclination lift (transfer aims at the target's actual out-of-plane position, prograde inc carried). "
                    : "clean high-ecc isolate. ") +
                "OBSERVATIONAL: a 'd' on a drifted window pre-stage-B should flip to 'R' under stage B - that delta is the user's in-game gate, not asserted; " +
                "retainedTilt is the 2026-08-11 tilt-retention collateral on an inclined target - REPORT-ONLY, unmeasured, no lane-grade claim (plan open question 3); " +
                "per-window sma/ecc EXPECTED to vary (requirement 3, never asserted congruent)");
        }

        // Manual-only per-target measurement sweep (the M-MIS-1 "measure before knob math" artifact, applied
        // to the eccentric fixtures): maps the WHOLE pinned departure scan x WindowsToCheck into KSP.log for
        // the offset recorded tof, so the regression boundary (which windows decline pre-stage-B vs resolve
        // post-stage-B) is visible across the whole band, not just the mid-band pick. AllowBatchExecution=false
        // (tens of seconds of Lambert/CalculatePatch work). Reuses the Duna sweep machinery verbatim via
        // RunEccentricFeasibilitySweep.
        [InGameTest(Category = "Periodicity", Scene = GameScenes.SPACECENTER,
            AllowBatchExecution = false,
            BatchSkipReason = "diagnostic measurement sweep (M-MIS-3 stage B); run manually from the test runner",
            Description = "Re-aim feasibility sweep (Moho, eccentric): per-departure x per-window resolve/decline map for the offset recorded tof (measure-first artifact, manual-only)")]
        public IEnumerator Reaim_KerbinToMoho_FeasibilitySweep_Diagnostic()
        {
            return RunEccentricFeasibilitySweep(KerbinToMoho(), "reaim-e2e-moho-sweep");
        }

        [InGameTest(Category = "Periodicity", Scene = GameScenes.SPACECENTER,
            AllowBatchExecution = false,
            BatchSkipReason = "diagnostic measurement sweep (M-MIS-3 stage B); run manually from the test runner",
            Description = "Re-aim feasibility sweep (Eeloo, high eccentricity): per-departure x per-window resolve/decline map for the offset recorded tof (measure-first artifact, manual-only)")]
        public IEnumerator Reaim_KerbinToEeloo_FeasibilitySweep_Diagnostic()
        {
            return RunEccentricFeasibilitySweep(KerbinToEeloo(), "reaim-e2e-eeloo-sweep");
        }

        // Drives the whole-band x per-window sweep for an eccentric fixture (offset recorded tof). Mirrors the
        // Duna FeasibilitySweep_Diagnostic body; kept as a shared coroutine so the two eccentric sweeps differ
        // only in their fixture. Purely a KSP.log measurement product - NO assertions (it is the measure-first
        // input, not a contract).
        private static IEnumerator RunEccentricFeasibilitySweep(ReaimFixture fixture, string memberIdPrefix)
        {
            var ic = CultureInfo.InvariantCulture;
            ScanContext ctx = BuildPinnedScanOrSkip(fixture);
            if (ctx == null)
                yield break;

            int feasible = 0;
            var bandMap = new StringBuilder(ScanSteps);
            for (int i = 0; i < ScanSteps; i++)
            {
                bandMap.Append(ctx.Scan[i] ? 'X' : '.');
                if (ctx.Scan[i])
                    feasible++;
            }
            int firstIdx = ReaimFeasibilityScan.FirstSuccessIndex(ctx.Scan);
            int centerIdx = ReaimFeasibilityScan.CenterOfLongestRunIndex(ctx.Scan, cyclic: true);
            var perWindowResolved = new int[WindowsToCheck];

            for (int i = 0; i < ScanSteps; i++)
            {
                if (!ctx.Scan[i])
                    continue;
                double dep = ctx.ScanDepartureUTs[i];
                BuildMemberAndPlan(ctx, dep,
                    out List<OrbitSegment> memberSegments, out ReaimMissionPlan plan,
                    out double spanStart, out double spanEnd);
                ReaimWindowPlanner.ReaimWindowSchedule sched = ReaimWindowPlanner.Plan(
                    ctx.LaunchBody.orbit.period, ctx.TargetBody.orbit.period, dep, ctx.TofSeconds,
                    spanStart, spanEnd, referenceUT: dep - 1.0);
                if (!sched.Valid)
                {
                    ParsekLog.Warn("ReaimE2E", $"{ctx.TargetBodyName} sweep dep={i}/{ScanSteps} schedule invalid ({sched.Reason}) - skipped");
                    continue;
                }

                var resolver = new ReaimPlaybackResolver();
                string memberId = memberIdPrefix + "-" + i.ToString(ic);
                double span = spanEnd - spanStart;
                var map = new StringBuilder(WindowsToCheck);
                int resolvedCount = 0;
                for (long k = 0; k < WindowsToCheck; k++)
                {
                    double currentUT = sched.PhaseAnchorUT + k * sched.CadenceSeconds + 0.5 * span;
                    bool ok = resolver.TryResolveWindowSegments(
                        memberId, memberSegments, plan, sched,
                        sched.PhaseAnchorUT, spanStart, spanEnd, sched.CadenceSeconds, currentUT,
                        out List<OrbitSegment> _, out long _);
                    if (ok)
                    {
                        resolvedCount++;
                        perWindowResolved[k]++;
                    }
                    map.Append(ok ? 'R' : 'd');
                }
                ParsekLog.Info("ReaimE2E",
                    $"{ctx.TargetBodyName} sweep dep={i}/{ScanSteps} depUT={dep.ToString("F1", ic)} windows={map} resolved={resolvedCount}/{WindowsToCheck}");
                yield return null;
            }

            double offsetSeconds = ctx.TofSeconds - ctx.GeomTofSeconds;
            var perWindow = new StringBuilder();
            for (int k = 0; k < WindowsToCheck; k++)
                perWindow.Append(k == 0 ? "k0=" : $" k{k.ToString(ic)}=").Append(perWindowResolved[k].ToString(ic));
            ParsekLog.Info("ReaimE2E",
                $"{ctx.LaunchBodyName}->{ctx.TargetBodyName} sweep summary (offset recorded tof): feasible={feasible}/{ScanSteps} band={bandMap} " +
                $"first={firstIdx} center={centerIdx} recordedTof={ctx.TofSeconds.ToString("F0", ic)} geomTof={ctx.GeomTofSeconds.ToString("F0", ic)} " +
                $"offset={fixture.RecordedTofOffsetFraction.ToString("F4", ic)}({offsetSeconds.ToString("F0", ic)}s) " +
                $"perWindowResolved {perWindow} (stage-B measure-first: declines = the windows whose geometric tof drifted outside the recorded +-6% band; " +
                $"compare a pre-stage-B build to see the resolve delta - the user's in-game gate)");
        }

        // Drives WindowsToCheck consecutive windows for one departure. The base contract (shared by the
        // band-edge test) is the WEAK (designed) one: per window, resolve sane segments OR decline
        // cleanly to faithful (null segments, correct window index), DETERMINISTICALLY (a cache-cleared
        // re-solve reproduces the outcome and the transfer conic). With requireWindow0Resolve, window 0
        // (the recorded departure itself) must additionally resolve - the premise check for a departure
        // known to synthesize. requireAllWindowsResolve is the STRONG contract switch (EVERY window must
        // resolve a sane prograde re-aimed transfer; any decline fails): it is wired but currently passed
        // false at both call sites, pending a live in-game Periodicity batch confirming the observed-pin
        // R/d map reads all-R (a later 'd' can be the separate, still-open M-MIS-3 eccentric-drift mode,
        // not a handedness regression). Promote to true only after that live confirmation.
        // retainedTiltTotal reports the RetainedTiltCount delta summed over the windows' FIRST resolve (the
        // determinism re-solve is deliberately excluded - it would double-count the same dispositions). It is
        // the measurement surface the inclined-target cells read: for Duna it must stay 0, for Eve it is the
        // hard >=1 proof that the retain arm actually fired, and for Moho/Eeloo it is report-only collateral.
        private static void DriveWindowsResolveOrDeclineCleanly(
            ScanContext ctx, double departureUT, string memberId, bool requireWindow0Resolve,
            bool requireAllWindowsResolve,
            out string outcomeMap, out int resolvedCount, out int declinedCount, out long retainedTiltTotal)
        {
            BuildMemberAndPlan(ctx, departureUT,
                out List<OrbitSegment> memberSegments, out ReaimMissionPlan plan,
                out double spanStart, out double spanEnd);
            ReaimWindowPlanner.ReaimWindowSchedule sched = ReaimWindowPlanner.Plan(
                ctx.LaunchBody.orbit.period, ctx.TargetBody.orbit.period, departureUT, ctx.TofSeconds,
                spanStart, spanEnd, referenceUT: departureUT - 1.0);
            InGameAssert.IsTrue(sched.Valid, "window schedule must be valid: " + (sched.Reason ?? ""));

            var resolver = new ReaimPlaybackResolver();
            double span = spanEnd - spanStart;
            resolvedCount = 0;
            declinedCount = 0;
            retainedTiltTotal = 0L;
            var map = new StringBuilder(WindowsToCheck);
            for (long k = 0; k < WindowsToCheck; k++)
            {
                double currentUT = sched.PhaseAnchorUT + k * sched.CadenceSeconds + 0.5 * span;
                long retainedBeforeWindow = ReaimTransferSynthesizer.RetainedTiltCount;
                long repinMissBeforeWindow = ReaimTransferSynthesizer.RepinMissRetainedCount;
                bool ok = resolver.TryResolveWindowSegments(
                    memberId, memberSegments, plan, sched,
                    sched.PhaseAnchorUT, spanStart, spanEnd, sched.CadenceSeconds, currentUT,
                    out List<OrbitSegment> segs, out long windowIndex);
                long retainedInWindow = ReaimTransferSynthesizer.RetainedTiltCount - retainedBeforeWindow;
                // Both retain routes keep an un-corrected conic above the tilt bound (the gate's Retain and a
                // fired re-pin that missed the target); the per-window bound reads either.
                long keptUncorrectedInWindow = retainedInWindow
                    + (ReaimTransferSynthesizer.RepinMissRetainedCount - repinMissBeforeWindow);
                retainedTiltTotal += retainedInWindow;
                InGameAssert.AreEqual(k, windowIndex, $"window index must equal k={k} on resolve AND on decline");
                if (ok)
                {
                    AssertSaneWindowSegments(ctx, segs, plan, departureUT, spanEnd, k, keptUncorrectedInWindow);
                    resolvedCount++;
                    map.Append('R');
                }
                else
                {
                    InGameAssert.IsTrue(!(requireWindow0Resolve && k == 0),
                        "window k=0 (the recorded departure itself) must resolve a re-aimed transfer");
                    InGameAssert.IsTrue(!requireAllWindowsResolve,
                        $"window k={k} must RESOLVE a sane prograde re-aimed transfer after the near-180 handedness fix " +
                        "(the observed inc=180 retrograde-branch decline is no longer the designed outcome - it was a handedness flip)");
                    InGameAssert.IsTrue(segs == null,
                        $"window k={k} decline must return null segments (clean fall-back to faithful)");
                    declinedCount++;
                    map.Append('d');
                }

                // Determinism: a cache-cleared re-solve of the SAME window must reproduce the
                // outcome (and the same transfer conic when resolved). Also locks cache-vs-fresh
                // equivalence. (OnLoopUnitsRebuilt keeps entries, so this private resolver drops
                // them through the test reset to force the re-solve.)
                resolver.ResetForTesting();
                bool ok2 = resolver.TryResolveWindowSegments(
                    memberId, memberSegments, plan, sched,
                    sched.PhaseAnchorUT, spanStart, spanEnd, sched.CadenceSeconds, currentUT,
                    out List<OrbitSegment> segs2, out long windowIndex2);
                InGameAssert.IsTrue(ok == ok2,
                    $"window k={k} outcome must be deterministic (first={ok} re-solve={ok2})");
                InGameAssert.AreEqual(windowIndex, windowIndex2, $"window k={k} re-solve index must match");
                if (ok && ok2)
                {
                    OrbitSegment a = segs[1], b = segs2[1];
                    InGameAssert.IsTrue(
                        NearlyEqual(a.semiMajorAxis, b.semiMajorAxis) && NearlyEqual(a.eccentricity, b.eccentricity)
                        && NearlyEqual(a.inclination, b.inclination)
                        && NearlyEqual(a.longitudeOfAscendingNode, b.longitudeOfAscendingNode)
                        && NearlyEqual(a.argumentOfPeriapsis, b.argumentOfPeriapsis),
                        $"window k={k} re-solved transfer conic must match the first solve");
                }
            }
            outcomeMap = map.ToString();
        }

        // The M-MIS-1 "measure before knob math" artifact: maps the WHOLE pinned departure scan
        // (one synodic period, 48 steps) x 5 windows into KSP.log. Manual-only: tens of seconds
        // of Lambert/CalculatePatch work, not for the shared batch. Per-departure lines are the
        // measurement product (bounded by the feasible-band size, typically a fraction of 48);
        // infeasible departures are skipped (their window-0 synth already failed in the scan) and
        // appear only in the final band map.
        [InGameTest(Category = "Periodicity", Scene = GameScenes.SPACECENTER,
            AllowBatchExecution = false,
            BatchSkipReason = "diagnostic measurement sweep (M-MIS-1); run manually from the test runner",
            Description = "Re-aim feasibility sweep: per-departure x per-window resolve/decline map for the pinned Kerbin->Duna scan (measurement artifact, manual-only)")]
        public IEnumerator Reaim_KerbinToDuna_FeasibilitySweep_Diagnostic()
        {
            var ic = CultureInfo.InvariantCulture;
            ScanContext ctx = BuildPinnedScanOrSkip(KerbinToDuna());
            if (ctx == null)
                yield break;

            int feasible = 0;
            var bandMap = new StringBuilder(ScanSteps);
            for (int i = 0; i < ScanSteps; i++)
            {
                bandMap.Append(ctx.Scan[i] ? 'X' : '.');
                if (ctx.Scan[i])
                    feasible++;
            }
            int firstIdx = ReaimFeasibilityScan.FirstSuccessIndex(ctx.Scan);
            int centerIdx = ReaimFeasibilityScan.CenterOfLongestRunIndex(ctx.Scan, cyclic: true);
            var perWindowResolved = new int[WindowsToCheck];

            for (int i = 0; i < ScanSteps; i++)
            {
                if (!ctx.Scan[i])
                    continue;
                double dep = ctx.ScanDepartureUTs[i];
                BuildMemberAndPlan(ctx, dep,
                    out List<OrbitSegment> memberSegments, out ReaimMissionPlan plan,
                    out double spanStart, out double spanEnd);
                ReaimWindowPlanner.ReaimWindowSchedule sched = ReaimWindowPlanner.Plan(
                    ctx.LaunchBody.orbit.period, ctx.TargetBody.orbit.period, dep, ctx.TofSeconds,
                    spanStart, spanEnd, referenceUT: dep - 1.0);
                if (!sched.Valid)
                {
                    ParsekLog.Warn("ReaimE2E", $"sweep dep={i}/{ScanSteps} schedule invalid ({sched.Reason}) - skipped");
                    continue;
                }

                var resolver = new ReaimPlaybackResolver();
                string memberId = "reaim-e2e-sweep-" + i.ToString(ic);
                double span = spanEnd - spanStart;
                var map = new StringBuilder(WindowsToCheck);
                int resolvedCount = 0;
                for (long k = 0; k < WindowsToCheck; k++)
                {
                    double currentUT = sched.PhaseAnchorUT + k * sched.CadenceSeconds + 0.5 * span;
                    bool ok = resolver.TryResolveWindowSegments(
                        memberId, memberSegments, plan, sched,
                        sched.PhaseAnchorUT, spanStart, spanEnd, sched.CadenceSeconds, currentUT,
                        out List<OrbitSegment> _, out long _);
                    if (ok)
                    {
                        resolvedCount++;
                        perWindowResolved[k]++;
                    }
                    map.Append(ok ? 'R' : 'd');
                }
                ParsekLog.Info("ReaimE2E",
                    $"sweep dep={i}/{ScanSteps} depUT={dep.ToString("F1", ic)} windows={map} resolved={resolvedCount}/{WindowsToCheck}");
                yield return null; // keep the scene responsive; progress is observable per departure
            }

            var perWindow = new StringBuilder();
            for (int k = 0; k < WindowsToCheck; k++)
                perWindow.Append(k == 0 ? "k0=" : $" k{k.ToString(ic)}=").Append(perWindowResolved[k].ToString(ic));
            ParsekLog.Info("ReaimE2E",
                $"sweep summary: feasible={feasible}/{ScanSteps} band={bandMap} first={firstIdx} center={centerIdx} " +
                $"perWindowResolved {perWindow} (resolver declines are the fail-closed faithful path; " +
                $"this map is the M-MIS-1 measurement input for the widen-vs-classify decision)");
        }

        // Resolves the stock launch/target geometry (bodies, Hohmann tof, synodic period) shared by
        // all four tests for the given fixture, or returns null after InGameAssert.Skip on a
        // non-stock body graph / degenerate geometry. Scan fields stay null; the scan-driven tests
        // fill them via BuildPinnedScanOrSkip.
        private static ScanContext BuildGeometryOrSkip(ReaimFixture fixture)
        {
            CelestialBody launchBody = FlightGlobals.Bodies?.Find(b => b.bodyName == fixture.LaunchBodyName);
            CelestialBody targetBody = FlightGlobals.Bodies?.Find(b => b.bodyName == fixture.TargetBodyName);
            if (launchBody == null || targetBody == null)
            {
                InGameAssert.Skip($"{fixture.LaunchBodyName}/{fixture.TargetBodyName} not in FlightGlobals.Bodies (non-stock pack)");
                return null;
            }
            if (launchBody.referenceBody == null || launchBody.referenceBody != targetBody.referenceBody)
            {
                InGameAssert.Skip($"{fixture.LaunchBodyName} and {fixture.TargetBodyName} do not share a parent in this pack");
                return null;
            }

            double muParent = launchBody.referenceBody.gravParameter;
            double geomTof = TransferWindowMath.HohmannTransferTimeSeconds(
                launchBody.orbit.semiMajorAxis, targetBody.orbit.semiMajorAxis, muParent);
            double synodic = TransferWindowMath.SynodicPeriodSeconds(launchBody.orbit.period, targetBody.orbit.period);
            InGameAssert.IsTrue(geomTof > 0.0 && !double.IsInfinity(synodic) && synodic > 0.0,
                "Hohmann tof + synodic period must be finite/positive");

            // The stand-in recorded tof. For Duna (offset 0) it IS the geometric Hohmann time, byte-identical
            // to before. For an eccentric fixture (offset != 0) it is DISPLACED from the geometric center
            // (plan section 4.2.2) so geomTof lands outside the recorded +-6% base band and stage B has real
            // work to do - the resolver re-centers on THIS recorded tof and extends toward geomTof.
            double recordedTof = geomTof * (1.0 + fixture.RecordedTofOffsetFraction);
            InGameAssert.IsTrue(recordedTof > 0.0, "stand-in recorded tof must be positive");

            return new ScanContext
            {
                Fixture = fixture,
                LaunchBody = launchBody,
                TargetBody = targetBody,
                TofSeconds = recordedTof,
                GeomTofSeconds = geomTof,
                SynodicSeconds = synodic
            };
        }

        // Builds the pinned deterministic scan on top of the shared geometry for the given fixture,
        // or returns null after InGameAssert.Skip.
        private static ScanContext BuildPinnedScanOrSkip(ReaimFixture fixture)
        {
            ScanContext ctx = BuildGeometryOrSkip(fixture);
            if (ctx == null)
                return null;

            // One pinned synodic period of candidate departures: which synthesize a window-0
            // transfer (Hohmann tof, prograde)? Batch-counted; per-candidate detail is the sweep
            // test's job.
            var scan = new bool[ScanSteps];
            var depUTs = new double[ScanSteps];
            int hits = 0;
            for (int i = 0; i < ScanSteps; i++)
            {
                double tDep = PinnedScanBaseUT + (ctx.SynodicSeconds * i) / ScanSteps;
                depUTs[i] = tDep;
                scan[i] = ReaimTransferSynthesizer.TrySynthesizeTransfer(
                    ctx.LaunchBody, ctx.TargetBody, tDep, ctx.TofSeconds, prograde: true,
                    out _, out _, out _, out _);
                if (scan[i])
                    hits++;
            }
            ParsekLog.Verbose("ReaimE2E",
                $"pinned scan {ctx.LaunchBodyName}->{ctx.TargetBodyName} base={PinnedScanBaseUT.ToString("F0", CultureInfo.InvariantCulture)} steps={ScanSteps} feasible={hits}");

            ctx.Scan = scan;
            ctx.ScanDepartureUTs = depUTs;
            return ctx;
        }

        // Builds the synthetic member segments + re-aim plan for one departure: launch-body parking
        // just before, common-ancestor heliocentric leg = [dep, dep+tof], target-body arrival just
        // after. Stands in for a recorded mission's segment list; the congruent-window model
        // relaunches this geometry every synodic period. The leg sma/ecc come from the fixture so an
        // eccentric target supplies target-appropriate arrival elements.
        private static void BuildMemberAndPlan(
            ScanContext ctx, double departureUT,
            out List<OrbitSegment> memberSegments, out ReaimMissionPlan plan,
            out double spanStart, out double spanEnd)
        {
            ReaimFixture fx = ctx.Fixture;
            string launchName = fx.LaunchBodyName;
            string targetName = fx.TargetBodyName;
            string parent = ctx.LaunchBody.referenceBody.bodyName;
            spanStart = departureUT - 600.0;
            double recordedArrivalUT = departureUT + ctx.TofSeconds;
            spanEnd = recordedArrivalUT + 600.0;
            memberSegments = new List<OrbitSegment>
            {
                new OrbitSegment { bodyName = launchName, startUT = spanStart, endUT = departureUT,
                    semiMajorAxis = fx.ParkingSma, eccentricity = fx.ParkingEcc, epoch = spanStart },
                new OrbitSegment { bodyName = parent, startUT = departureUT, endUT = recordedArrivalUT,
                    semiMajorAxis = fx.HeliocentricSma, eccentricity = fx.HeliocentricEcc, epoch = departureUT }, // recorded heliocentric leg
                new OrbitSegment { bodyName = targetName, startUT = recordedArrivalUT, endUT = spanEnd,
                    semiMajorAxis = fx.ArrivalSma, eccentricity = fx.ArrivalEcc, epoch = recordedArrivalUT },
            };
            plan = new ReaimMissionPlan
            {
                Supported = true,
                LaunchBody = launchName,
                TargetBody = targetName,
                CommonAncestor = parent,
                ParkingOrbit = memberSegments[0],
                HeliocentricLeg = memberSegments[1],
                ArrivalLeg = memberSegments[2],
                RecordedDepartureUT = departureUT,
                RecordedArrivalUT = recordedArrivalUT,
                RecordedTransferTofSeconds = ctx.TofSeconds
            };
        }

        // ----- Heliocentric-parking-departure window-0 geometry gate (the r1==park-end fix) -----

        [InGameTest(Category = "Periodicity", Scene = GameScenes.SPACECENTER,
            Description = "Re-aim end-to-end (heliocentric-parking departure): the re-aimed transfer starts from the ghost's re-phased PARK-END position (r1==park-end), not the launch body's center, so the icon traverses park->transfer continuously. Covers window 0 (identity rotation) AND a non-identity window (real LAN rotation + departureUT != RecordedDepartureUT, exercising the Unity park reconstruction and the ParkEvalUT==RecordedDepartureUT contract end to end).")]
        public void Reaim_KerbinToDuna_ParkingDeparture_TransferStartsAtParkEnd()
        {
            ScanContext ctx = BuildGeometryOrSkip(KerbinToDuna());
            if (ctx == null)
                return;

            // A pinned departure that synthesizes window 0 (the mid-band pick, deterministic).
            ScanContext scanCtx = BuildPinnedScanOrSkip(KerbinToDuna());
            if (scanCtx == null)
                return;
            int midIdx = ReaimFeasibilityScan.CenterOfLongestRunIndex(scanCtx.Scan, cyclic: true);
            if (midIdx < 0)
            {
                InGameAssert.Skip("no good Kerbin->Duna departure in the pinned scan (unexpected on stock)");
                return;
            }
            double goodDep = scanCtx.ScanDepartureUTs[midIdx];

            // CASE A (window 0, identity rotation): referenceUT < recordedDeparture => D0 == RecordedDepartureUT,
            // so parkDeltaLon == 0 and departureUT == RecordedDepartureUT. The seam fix's primary case (the two
            // clocks coincide). The transfer MUST resolve here (the pinned mid-band departure is a known-good
            // window-0 geometry), so this is a HARD seam assertion.
            AssertParkEndSeam(ctx, goodDep, referenceUT: goodDep - 1.0, memberId: "reaim-e2e-parking-w0",
                requireResolve: true, requireNonIdentityRotation: false);

            // CASE B (non-identity window): referenceUT ~ RecordedDeparture + one synodic => D0 = RecordedDeparture
            // + N*synodic (N>=1), so departureUT != RecordedDepartureUT AND parkDeltaLon != 0 (a real LAN
            // rotation). This exercises the Unity park reconstruction with a non-identity rotation AND
            // distinguishes ParkEvalUT==RecordedDepartureUT from ==departureUT (evaluating at departureUT would
            // re-open the seam). requireResolve:false - the synthesis at a later synodic window can decline via
            // the separate, still-open eccentric-drift tof-band mode (I cannot run KSP to debug a decline), so
            // the full transfer-start==park-end seam sub-assertion runs ONLY when the window resolves; the pure
            // decision (ParkEvalUT + non-zero rotation) + the Unity reconstruction are asserted regardless.
            AssertParkEndSeam(ctx, goodDep, referenceUT: goodDep + ctx.SynodicSeconds, memberId: "reaim-e2e-parking-wN",
                requireResolve: false, requireNonIdentityRotation: true);
        }

        // The shared per-window park-end seam gate. Builds the parking-departure fixture at goodDep, plans the
        // schedule from referenceUT (which selects D0 and so the window-0 rotation magnitude), drives the
        // resolver at window 0 of THAT schedule, and asserts:
        //  - the pure DecideDepartureAnchor returns ParkEndOverride with ParkEvalUT == RecordedDepartureUT
        //    (NEVER departureUT / parkReplayUT) - the BLOCKER-1 contract;
        //  - when requireNonIdentityRotation, parkDeltaLon != 0 and departureUT != RecordedDepartureUT (the
        //    case actually exercises a real LAN rotation, not the window-0 identity);
        //  - the Unity park reconstruction (new Orbit(...) on the LAN-rotated park) evaluates without NaN;
        //  - when the window resolves (always, if requireResolve), the rendered transfer leg's start at
        //    RecordedDepartureUT equals the re-phased park-end at RecordedDepartureUT (the r1==park-end seam),
        //    and the park-end is genuinely off the launch body's center (so the gate is not vacuous).
        private static void AssertParkEndSeam(
            ScanContext ctx, double goodDep, double referenceUT, string memberId,
            bool requireResolve, bool requireNonIdentityRotation)
        {
            var ic = CultureInfo.InvariantCulture;

            // Build a CO-LOCATED heliocentric park: clone the launch body's own live orbit and lead it a
            // small along-track amount. offset / sma is the mean-anomaly advance that shifts a near-circular
            // co-orbital park along-track by ~offset metres, so the park-end r1 lands ~offset off the launch
            // body's center - genuinely off-center (>> the 1000 km seam floor asserted below) but only ~0.7%
            // of the orbit radius, so the transfer angle to the target is essentially the launch body's own
            // known-good ~180 deg Hohmann geometry and the Lambert resolves like the direct window does. An
            // arbitrary-phase park (the old fixed 200/40/1.2 constants) put the park-end on a random longitude
            // of the ring, giving a degenerate transfer angle that declined every tof candidate. Co-planar
            // (park inc == launch-body inc) so the transfer plane stays the launch body's, avoiding the
            // near-180 out-of-plane tilt amplification entirely.
            Orbit lo = ctx.LaunchBody.orbit;
            const double parkAlongTrackLeadMetres = 1.0e8; // ~100 Mm: off-center, << the interplanetary scale
            double parkAlongTrackLeadRad = parkAlongTrackLeadMetres / lo.semiMajorAxis;
            var fx = new ParkingDepartureFixture
            {
                LaunchBodyName = ctx.LaunchBodyName,
                TargetBodyName = ctx.TargetBodyName,
                ParkSma = lo.semiMajorAxis,
                ParkEcc = lo.eccentricity,
                ParkInc = lo.inclination,
                ParkLan = lo.LAN,
                ParkArgPe = lo.argumentOfPeriapsis,
                ParkMEp = lo.meanAnomalyAtEpoch + parkAlongTrackLeadRad,
                ParkEpoch = lo.epoch,
            };
            BuildParkingMemberAndPlan(ctx, goodDep, fx,
                out List<OrbitSegment> memberSegments, out ReaimMissionPlan plan,
                out double spanStart, out double spanEnd, out double recordedTofSeconds);
            InGameAssert.IsTrue(plan.DepartedFromHeliocentricPark,
                "the parking-departure fixture plan must have DepartedFromHeliocentricPark=true");

            // Plan the schedule with the member's OWN (inflated) recorded tof so the span stays coherent. The
            // parking path's tof candidate band is centered on geomTof, NOT this schedule tof, so the inflated
            // recorded tof does not bias the synthesis - it only sets the recorded arrival the capture re-times from.
            ReaimWindowPlanner.ReaimWindowSchedule sched = ReaimWindowPlanner.Plan(
                ctx.LaunchBody.orbit.period, ctx.TargetBody.orbit.period, goodDep, recordedTofSeconds,
                spanStart, spanEnd, referenceUT: referenceUT);
            InGameAssert.IsTrue(sched.Valid, "window schedule must be valid: " + (sched.Reason ?? ""));

            const long k = 0; // window 0 OF THIS SCHEDULE; referenceUT selects whether D0 == RecordedDeparture
            double departureUT = sched.DepartureUTForWindow(k);
            double parkReplayUT = sched.RelaunchUTForWindow(k);

            // The pure decision the resolver runs: must take the park-end override, evaluated at the RECORDED
            // burn UT (NOT departureUT / parkReplayUT). This is the BLOCKER-1 contract, asserted independent of
            // whether the live synthesis then resolves a target encounter.
            double parkInc = ReaimSegmentAssembler.FindHeliocentricParkInclination(
                memberSegments, plan.CommonAncestor, plan.RecordedDepartureUT);
            ReaimSegmentAssembler.DepartureAnchorDecision anchor =
                ReaimSegmentAssembler.DecideDepartureAnchor(
                    plan.DepartedFromHeliocentricPark, parkInc,
                    parkReplayUT, plan.RecordedDepartureUT, ctx.LaunchBody.orbit.period);
            InGameAssert.AreEqual(ReaimSegmentAssembler.DepartureAnchorMode.ParkEndOverride, anchor.Mode,
                "the parking departure must take the park-end override (near-equatorial co-orbital park)");
            InGameAssert.IsTrue(System.Math.Abs(anchor.ParkEvalUT - plan.RecordedDepartureUT) < 1.0,
                $"r1 must be evaluated at RecordedDepartureUT (BLOCKER 1), got evalUT={anchor.ParkEvalUT.ToString("R", ic)} vs recDep={plan.RecordedDepartureUT.ToString("R", ic)}");
            InGameAssert.IsTrue(System.Math.Abs(anchor.ParkEvalUT - departureUT) > 1.0 || !requireNonIdentityRotation,
                $"on the non-identity window the eval UT must NOT equal departureUT (D0={departureUT.ToString("R", ic)}); evaluating r1 at D0 would re-open the seam");

            if (requireNonIdentityRotation)
            {
                InGameAssert.IsTrue(System.Math.Abs(departureUT - plan.RecordedDepartureUT) > 1.0,
                    $"non-identity case must have departureUT != RecordedDepartureUT (D0={departureUT.ToString("R", ic)} recDep={plan.RecordedDepartureUT.ToString("R", ic)})");
                double deltaMod = anchor.ParkDeltaLonDeg % 360.0;
                InGameAssert.IsTrue(System.Math.Abs(deltaMod) > 0.5 && System.Math.Abs(deltaMod) < 359.5,
                    $"non-identity case must apply a real LAN rotation (parkDeltaLon mod 360 = {deltaMod.ToString("F2", ic)} deg)");
            }

            // The Unity park reconstruction with the (possibly non-identity) rotation: new Orbit(...) on the
            // LAN-rotated park, evaluated at RecordedDepartureUT - exactly what the resolver feeds as r1.
            OrbitSegment? parkSeg = ReaimSegmentAssembler.FindHeliocentricParkSegment(
                memberSegments, plan.CommonAncestor, plan.RecordedDepartureUT);
            InGameAssert.IsTrue(parkSeg.HasValue, "the parking fixture must expose a recorded park segment");
            OrbitSegment rotatedPark = ReaimSegmentAssembler.RotateLanForParkRephase(parkSeg.Value, anchor.ParkDeltaLonDeg);
            CelestialBody sun = ctx.LaunchBody.referenceBody;
            Orbit parkOrbit = new Orbit(
                rotatedPark.inclination, rotatedPark.eccentricity, rotatedPark.semiMajorAxis,
                rotatedPark.longitudeOfAscendingNode, rotatedPark.argumentOfPeriapsis,
                rotatedPark.meanAnomalyAtEpoch, rotatedPark.epoch, sun);
            Vector3d parkEndPos = parkOrbit.getRelativePositionAtUT(anchor.ParkEvalUT); // == RecordedDepartureUT
            InGameAssert.IsTrue(!double.IsNaN(parkEndPos.x) && !double.IsNaN(parkEndPos.y) && !double.IsNaN(parkEndPos.z),
                "the LAN-rotated park reconstruction must evaluate to a finite position at RecordedDepartureUT");
            Vector3d launchCenter = ctx.LaunchBody.orbit.getRelativePositionAtUT(plan.RecordedDepartureUT);
            double parkEndOffLaunchCenter = (parkEndPos - launchCenter).magnitude;

            // Drive the resolver at window 0 of this schedule.
            var resolver = new ReaimPlaybackResolver();
            double span = spanEnd - spanStart;
            double currentUT = sched.PhaseAnchorUT + k * sched.CadenceSeconds + 0.5 * span;
            bool ok = resolver.TryResolveWindowSegments(
                memberId, memberSegments, plan, sched,
                sched.PhaseAnchorUT, spanStart, spanEnd, sched.CadenceSeconds, currentUT,
                out List<OrbitSegment> segs, out long windowIndex);
            if (requireResolve)
                InGameAssert.IsTrue(ok, "this parking-departure window must resolve a re-aimed transfer");
            InGameAssert.AreEqual(k, windowIndex, "resolved window index must equal k=0 of this schedule");

            const double seamTolMetres = 1.0e6; // 1000 km: sub-pixel at interplanetary map scale

            if (!ok)
            {
                // A non-identity window can decline via the separate eccentric-drift tof-band mode (NOT a
                // departure-seam regression). Coverage boundary: the pure decision + the Unity reconstruction
                // above are still asserted; the end-to-end transfer-start==park-end sub-assertion needs a
                // resolved transfer, so log and skip it here.
                ParsekLog.Info("ReaimE2E",
                    $"parking-departure seam gate ({memberId}): window DECLINED to faithful (separate eccentric-drift mode, " +
                    $"not a seam regression) - decision+reconstruction asserted, end-to-end seam sub-assert skipped. " +
                    $"parkDeltaLon={anchor.ParkDeltaLonDeg.ToString("F2", ic)}deg D0={departureUT.ToString("R", ic)} recDep={plan.RecordedDepartureUT.ToString("R", ic)}");
                return;
            }

            InGameAssert.IsTrue(segs != null && segs.Count >= 3,
                $"resolved window must keep the parking/transfer/arrival legs (got {(segs == null ? 0 : segs.Count)})");

            // Find the re-aimed transfer leg (common-ancestor-bodied, the IN-WINDOW Sun segment whose UT span
            // covers the recorded departure). The departure-side PARK is also Sun-bodied but ENDS at the burn.
            OrbitSegment transferSeg = FindInWindowSunTransfer(segs, plan);
            InGameAssert.IsTrue(!string.IsNullOrEmpty(transferSeg.bodyName),
                "the resolved window must contain an in-window common-ancestor transfer segment");

            // The rendered transfer leg, reconstructed and evaluated at the RECORDED departure UT (the transfer
            // segment was ShiftInTime'd into recorded-span time, so at RecordedDepartureUT it sits where r1 was
            // placed). Same parent-relative native frame as parkEndPos (both getRelativePositionAtUT, no swizzle).
            Orbit transferOrbit = new Orbit(
                transferSeg.inclination, transferSeg.eccentricity, transferSeg.semiMajorAxis,
                transferSeg.longitudeOfAscendingNode, transferSeg.argumentOfPeriapsis,
                transferSeg.meanAnomalyAtEpoch, transferSeg.epoch, sun);
            Vector3d transferStartPos = transferOrbit.getRelativePositionAtUT(plan.RecordedDepartureUT);
            double seamMiss = (transferStartPos - parkEndPos).magnitude;

            ParsekLog.Info("ReaimE2E",
                $"parking-departure seam gate ({memberId}): seamMiss={seamMiss.ToString("F0", ic)}m " +
                $"parkEndOffLaunchCenter={parkEndOffLaunchCenter.ToString("F0", ic)}m " +
                $"parkSma={rotatedPark.semiMajorAxis.ToString("R", ic)} parkDeltaLon={anchor.ParkDeltaLonDeg.ToString("F2", ic)}deg " +
                $"evalUT={anchor.ParkEvalUT.ToString("R", ic)}=RecordedDepartureUT D0={departureUT.ToString("R", ic)} goodDep={goodDep.ToString("F1", ic)}");

            InGameAssert.IsTrue(seamMiss < seamTolMetres,
                $"re-aimed transfer must START at the re-phased park-end (r1==park-end): seamMiss={seamMiss.ToString("F0", ic)}m must be < {seamTolMetres.ToString("F0", ic)}m");
            InGameAssert.IsTrue(parkEndOffLaunchCenter > seamTolMetres,
                $"the park-end must be genuinely OFF the launch body's center (else the gate is vacuous): off={parkEndOffLaunchCenter.ToString("F0", ic)}m");

            // F2 PLACEMENT CONTRACT: the parking-departure transfer uses the GEOMETRIC Hohmann tof (shorter
            // than the recorded tof), so it ARRIVES at RecordedDepartureUT + usedTof - EARLIER than the recorded
            // arrival - and the recorded Duna capture leg is re-timed to begin at that SAME UT (the seam closes).
            // usedTof is read off the rendered transfer leg's own span (startUT==RecordedDepartureUT, so
            // endUT - RecordedDepartureUT == usedTof); the capture leg must start where the transfer ends.
            double newArrivalUT = transferSeg.endUT;
            double usedTof = newArrivalUT - plan.RecordedDepartureUT;
            OrbitSegment captureSeg = FindTargetCaptureLeg(segs, plan);
            InGameAssert.IsTrue(!string.IsNullOrEmpty(captureSeg.bodyName),
                "the resolved window must contain a re-timed target capture leg");

            // The transfer ends and the capture begins at the SAME UT (no gap, no overlap).
            InGameAssert.IsTrue(System.Math.Abs(captureSeg.startUT - newArrivalUT) < 1.0,
                $"the re-timed capture leg must begin where the transfer ends: captureStart={captureSeg.startUT.ToString("R", ic)} vs transferEnd={newArrivalUT.ToString("R", ic)}");
            // NIT #4 (catches the FIX #1 latent gap): no OTHER segment may sit in the (transferEnd, captureStart)
            // window. If the render clamp ever fell back to the full recorded span while captureShift stayed
            // positive (usedTof > recordedTof, uncoupled), a stale recorded Sun/Duna segment would be left
            // straddling that gap. With FIX #1's coupling transferEnd == captureStart, so the open interval is
            // empty and any segment whose start lands strictly inside it is the regression.
            double gapLo = System.Math.Min(newArrivalUT, captureSeg.startUT) + 1.0;
            double gapHi = System.Math.Max(newArrivalUT, captureSeg.startUT) - 1.0;
            for (int gi = 0; gi < segs.Count; gi++)
            {
                OrbitSegment gseg = segs[gi];
                InGameAssert.IsTrue(!(gseg.startUT > gapLo && gseg.startUT < gapHi),
                    $"no segment may sit in the transfer->capture gap [{newArrivalUT.ToString("R", ic)},{captureSeg.startUT.ToString("R", ic)}]: " +
                    $"found body={gseg.bodyName} startUT={gseg.startUT.ToString("R", ic)} endUT={gseg.endUT.ToString("R", ic)}");
            }
            // The new arrival is EARLIER than the recorded arrival (Hohmann tof << recorded tof for a two-burn
            // departure), proving the capture was re-timed back, not left at its recorded UT.
            InGameAssert.IsTrue(newArrivalUT < plan.RecordedArrivalUT - 1.0,
                $"the re-aimed (Hohmann) arrival must be EARLIER than the recorded arrival: new={newArrivalUT.ToString("R", ic)} recorded={plan.RecordedArrivalUT.ToString("R", ic)}");
            // usedTof lands within the parking band of the geometric Hohmann tof (step 0 == geomTof; the band is
            // +-HalfWidthFraction(eTarget), capped at MaxHalfWidthFraction). A generous bound covers the widest band.
            double tofBandTol = ctx.GeomTofSeconds * (ReaimTofSearch.MaxHalfWidthFraction + ReaimTofSearch.DefaultStepFraction);
            InGameAssert.IsTrue(System.Math.Abs(usedTof - ctx.GeomTofSeconds) <= tofBandTol,
                $"the re-aimed tof must be within the parking band of geomTof: usedTof={usedTof.ToString("R", ic)} geomTof={ctx.GeomTofSeconds.ToString("R", ic)} tol={tofBandTol.ToString("R", ic)}");

            ParsekLog.Info("ReaimE2E",
                $"parking-departure F2 placement ({memberId}): usedTof={usedTof.ToString("R", ic)} geomTof={ctx.GeomTofSeconds.ToString("R", ic)} " +
                $"recordedTof={plan.RecordedTransferTofSeconds.ToString("R", ic)} newArrivalUT={newArrivalUT.ToString("R", ic)} (recordedArrival={plan.RecordedArrivalUT.ToString("R", ic)}) " +
                $"captureStartUT={captureSeg.startUT.ToString("R", ic)}");
        }

        // The re-timed target-body capture leg in a resolved segment list: the non-predicted targetBody-bodied
        // segment whose startUT is at/after the (re-timed) arrival. The LAST targetBody segment is the capture
        // (a chained mission could in principle carry earlier targetBody legs, but the parking fixture has one).
        private static OrbitSegment FindTargetCaptureLeg(List<OrbitSegment> segs, ReaimMissionPlan plan)
        {
            if (segs == null)
                return default(OrbitSegment);
            OrbitSegment found = default(OrbitSegment);
            for (int i = 0; i < segs.Count; i++)
            {
                OrbitSegment s = segs[i];
                if (!s.isPredicted && s.bodyName == plan.TargetBody)
                    found = s; // keep the latest targetBody leg (the capture)
            }
            return found;
        }

        // Builds a HELIOCENTRIC-PARKING-DEPARTURE member + plan: Kerbin ascent/park [spanStart, depUT-parkDur],
        // a Sun PARK sub-coast ENDING at the burn (depUT), the recorded heliocentric transfer leg [depUT, arrUT],
        // then the Duna arrival. plan.DepartedFromHeliocentricPark=true, RecordedDepartureUT=depUT (the burn).
        // The recorded transfer tof is DELIBERATELY inflated to ~1.44x the geometric Hohmann time (the real s15
        // "Kerbal X #2" ratio), so the F2 fix has real work to do: the re-aimed (Hohmann) transfer arrives
        // EARLIER than the recorded arrival, exercising the render-span trim + capture re-time. recordedTofSeconds
        // is output so the caller plans the schedule with the SAME recorded tof (keeps the span coherent).
        private static void BuildParkingMemberAndPlan(
            ScanContext ctx, double departureUT, ParkingDepartureFixture fx,
            out List<OrbitSegment> memberSegments, out ReaimMissionPlan plan,
            out double spanStart, out double spanEnd, out double recordedTofSeconds)
        {
            string launchName = fx.LaunchBodyName;
            string targetName = fx.TargetBodyName;
            string parent = ctx.LaunchBody.referenceBody.bodyName;

            // Recorded tof = 1.44x the geometric Hohmann time (the s15 ratio): a two-burn departure flies a
            // slower transfer than the optimal Hohmann, so the recorded arrival is genuinely LATER than the
            // re-aimed (Hohmann) arrival - the F2 fix re-times the capture back to the earlier arrival.
            recordedTofSeconds = 1.44 * ctx.GeomTofSeconds;

            const double parkDur = 1200.0;        // the Sun PARK sub-coast duration before the burn
            double parkStart = departureUT - parkDur;
            spanStart = parkStart - 600.0;        // a brief Kerbin park/ascent before the heliocentric park
            double recordedArrivalUT = departureUT + recordedTofSeconds;
            spanEnd = recordedArrivalUT + 600.0;

            // epoch == fx.ParkEpoch (the launch body's epoch), NOT parkStart: fx.ParkMEp is the launch body's
            // mean anomaly at ITS epoch plus the along-track lead, so the park must carry the same epoch for
            // the phase to co-locate with the launch body at RecordedDepartureUT. startUT/endUT still bracket
            // the recorded coast [parkStart, burn]; the Kepler epoch is independent of the segment's UT window.
            var parkSeg = new OrbitSegment
            {
                bodyName = parent, startUT = parkStart, endUT = departureUT, epoch = fx.ParkEpoch,
                semiMajorAxis = fx.ParkSma, eccentricity = fx.ParkEcc, inclination = fx.ParkInc,
                longitudeOfAscendingNode = fx.ParkLan, argumentOfPeriapsis = fx.ParkArgPe,
                meanAnomalyAtEpoch = fx.ParkMEp, isPredicted = false
            };
            var transferLeg = new OrbitSegment
            {
                bodyName = parent, startUT = departureUT, endUT = recordedArrivalUT, epoch = departureUT,
                semiMajorAxis = 1.5e10, eccentricity = 0.2, inclination = 0.5,
                longitudeOfAscendingNode = 10.0, argumentOfPeriapsis = 20.0, meanAnomalyAtEpoch = 0.3,
                isPredicted = false
            };
            memberSegments = new List<OrbitSegment>
            {
                new OrbitSegment { bodyName = launchName, startUT = spanStart, endUT = parkStart,
                    semiMajorAxis = 700000.0, eccentricity = 0.0, epoch = spanStart }, // Kerbin park/ascent
                parkSeg,        // Sun PARK ending at the burn (the icon abuts this)
                transferLeg,    // recorded heliocentric transfer leg (re-aimed)
                new OrbitSegment { bodyName = targetName, startUT = recordedArrivalUT, endUT = spanEnd,
                    semiMajorAxis = 500000.0, eccentricity = 0.1, epoch = recordedArrivalUT }, // Duna capture
            };
            plan = new ReaimMissionPlan
            {
                Supported = true,
                LaunchBody = launchName,
                TargetBody = targetName,
                CommonAncestor = parent,
                ParkingOrbit = memberSegments[0],
                HeliocentricLeg = transferLeg,
                ArrivalLeg = memberSegments[3],
                RecordedDepartureUT = departureUT,        // the trans-target BURN (park end)
                RecordedArrivalUT = recordedArrivalUT,
                RecordedTransferTofSeconds = recordedTofSeconds,
                DepartedFromHeliocentricPark = true
            };
        }

        // The re-aimed transfer leg in a resolved segment list: the common-ancestor-bodied segment whose UT
        // span COVERS the recorded departure (the in-window transfer). The departure-side park is also
        // common-ancestor-bodied but ENDS at/before the burn, so the strict-cover predicate excludes it.
        private static OrbitSegment FindInWindowSunTransfer(List<OrbitSegment> segs, ReaimMissionPlan plan)
        {
            if (segs == null)
                return default(OrbitSegment);
            for (int i = 0; i < segs.Count; i++)
            {
                OrbitSegment s = segs[i];
                if (!s.isPredicted && s.bodyName == plan.CommonAncestor
                    && s.startUT <= plan.RecordedDepartureUT + 1.0 && s.endUT > plan.RecordedDepartureUT + 1.0)
                    return s;
            }
            return default(OrbitSegment);
        }

        // The shared per-window sanity assertions: 3 segments (launch parking / re-aimed
        // common-ancestor transfer / target arrival), sane elliptic transfer conic, recorded-span
        // placement. Reads the launch/target body names from the fixture so it is target-agnostic.
        //
        // retainedTiltDelta is the count of un-corrected conics kept in THIS window's resolve, measured by the
        // CALLER: the RetainedTiltCount delta plus the RepinMissRetainedCount delta (a fired re-pin that
        // missed the target keeps the un-corrected conic the same way); see the tilt-bound block below for why
        // the assertion depends on it. 0 == no candidate in this window kept an un-corrected excessive conic,
        // so every conic the resolver considered was fired-or-noop and the historical bound applies unchanged.
        private static void AssertSaneWindowSegments(
            ScanContext ctx, List<OrbitSegment> segs, ReaimMissionPlan plan, double departureUT, double spanEnd, long k,
            long retainedTiltDelta)
        {
            var ic = CultureInfo.InvariantCulture;
            string launchName = ctx.LaunchBodyName;
            string targetName = ctx.TargetBodyName;
            InGameAssert.IsTrue(segs != null && segs.Count == 3,
                $"window k={k} must keep 3 segments ({launchName} parking / re-aimed transfer / {targetName} arrival)");
            OrbitSegment transfer = segs[1];
            InGameAssert.AreEqual(plan.CommonAncestor, transfer.bodyName,
                $"window k={k} transfer must be common-ancestor-bodied");
            InGameAssert.IsTrue(
                ReaimTransferSynthesizer.IsSaneTransferConic(transfer.eccentricity, transfer.semiMajorAxis),
                $"window k={k} transfer must be a sane elliptic conic (ecc={transfer.eccentricity.ToString("R", ic)} sma={transfer.semiMajorAxis.ToString("R", ic)})");
            // PROGRADE: a resolved transfer must travel the right way (inc < 90). The synthesizer's
            // IsRetrogradeTransfer direction guard already declines a retrograde solution to faithful (it never
            // returns segments), so a resolved window is prograde BY CONSTRUCTION - this asserts it explicitly
            // as the regression backstop, sharing the production predicate so test + code agree on "prograde".
            // Same predicate at both targets.
            InGameAssert.IsTrue(
                !ReaimTransferSynthesizer.IsRetrogradeTransfer(transfer.inclination),
                $"window k={k} transfer must be prograde (inc={transfer.inclination.ToString("F2", ic)} deg < 90; a retrograde result declines to faithful, never resolves)");

            // Bug A (heliocentric plane tilt) UPPER BOUND, SCOPED BY THE WINDOW'S OWN TILT DISPOSITION.
            //
            // The bound is max(launchInc, targetInc) + tol, read off the RENDERED quantity (segs[1].inclination,
            // populated from orbit.inclination), NOT the tilt-blind endpoint-proximity diagnostic. It is the
            // correct assertion for a window whose candidates all FIRED the plane re-pin or NO-OPed: for Duna the
            // loop1/loop2 consecutive synodic windows (pre-fix 2.36 -> 5.06 deg) must both fall under the
            // ~0.56 deg Duna bound, because the achievability-gated re-pin collapses the spurious
            // near-antiparallel tilt onto the target's own plane.
            //
            // It is the WRONG assertion for a RETAINED window. Since 2026-08-11
            // (docs/dev/done/plans/reaim-inclined-target-tilt-retention.md, Phase 1) an excessive tilt whose
            // achievability gate says the target plane is UNREACHABLE from r1 no longer kills the candidate: the
            // synthesizer KEEPS the un-corrected conic - deliberately above this bound - and lets CalculatePatch
            // plus the proximity encounter check arbitrate. plane(r1,r2) is the only plane a single conic through
            // both endpoints can use, so for an inclined target at an off-node departure the tilt is LOAD-BEARING:
            // flattening it onto the target plane arrives multiple target-SOI radii away (measured for Eve cycle 0:
            // 271-290 Mm flatten miss vs an 85.1 Mm SOI). Asserting the old bound on such a window would demand the
            // exact geometry that misses.
            //
            // So: retainedTiltDelta == 0 => the historical bound, byte-identical. retainedTiltDelta > 0 => the
            // RETENTION contract instead (finite, prograde, and RESOLVED). CONSERVATIVE BY CONSTRUCTION: the delta
            // counts retains across ALL of the window's tof candidates, so it can be > 0 while the candidate that
            // ultimately won was fired/noop and sits under the bound anyway - that case is LOGGED below rather
            // than asserted, because the resolver does not report which candidate won and a bound assert keyed on
            // a guess would red on a legal retained resolve.
            double launchInc = ctx.LaunchBody.orbit.inclination;
            double targetInc = ctx.TargetBody.orbit.inclination;
            double tiltBound = ReaimTransferSynthesizer.InclinationBoundDegrees(launchInc, targetInc);
            if (retainedTiltDelta == 0L)
            {
                InGameAssert.IsTrue(transfer.inclination <= tiltBound,
                    $"window k={k} transfer inc ({transfer.inclination.ToString("F4", ic)} deg) must be <= the target-derived plane-tilt bound " +
                    $"({tiltBound.ToString("F4", ic)} deg = max({launchName}={launchInc.ToString("F4", ic)}, {targetName}={targetInc.ToString("F4", ic)}) + tol); the post-solve tilt correction collapses the spurious near-antiparallel tilt onto the target plane " +
                    "(no candidate in this window took the retain disposition, so this is the fired/noop contract)");
            }
            else
            {
                // THE RETENTION CONTRACT. A retained conic exists ONLY because it passed every downstream guard:
                // the sane + direction guards run BEFORE the tilt seam, and CalculatePatch + the proximity
                // encounter check run AFTER it and remain the arbiter - a retained conic that never enters the
                // target SOI declines to faithful and produces no segments at all. So reaching this helper with
                // retainedTiltDelta > 0 is itself the encounter proof; what is left to assert is that the conic
                // handed to the renderer is well-formed rather than tilt-bounded.
                InGameAssert.IsTrue(!double.IsNaN(transfer.inclination) && !double.IsInfinity(transfer.inclination),
                    $"window k={k} RETAINED transfer inc must be finite (got {transfer.inclination.ToString("R", ic)})");
                InGameAssert.IsTrue(!ReaimTransferSynthesizer.IsRetrogradeTransfer(transfer.inclination),
                    $"window k={k} RETAINED transfer must still be prograde (inc={transfer.inclination.ToString("F4", ic)} deg < 90); " +
                    "the retain disposition skips the plane re-pin, it does NOT bypass the direction guard - a retained conic past 90 deg " +
                    "must fail closed there instead of rendering a retrograde transfer");
                InGameAssert.IsTrue(segs != null && segs.Count == 3,
                    $"window k={k} RETAINED window must have RESOLVED (3 segments); a retained conic that misses the target SOI declines to faithful and returns null");
                ParsekLog.Info("ReaimE2E",
                    $"{launchName}->{targetName} window k={k} RETAINED tilt: retains={retainedTiltDelta.ToString(ic)} " +
                    $"renderedInc={transfer.inclination.ToString("F4", ic)} bound={tiltBound.ToString("F4", ic)} " +
                    $"aboveBound={(transfer.inclination > tiltBound ? "yes" : "no (the winning candidate was fired/noop; another candidate retained)")} " +
                    "(retention contract: finite + prograde + resolved; the encounter check already arbitrated)");
            }

            // Bug A: NO lower inclination bound is asserted for inclined targets (intentional). The post-solve
            // correction fixes only EXCESS tilt (inc > bound); it does NOT touch a window whose near-antiparallel
            // solve produced a spurious UNDER-tilt (inc < targetInc but still <= bound => NO-OP). So a resolved
            // inclined target (Moho/Eeloo) CAN render below its real inclination - that is the inherent near-180
            // ill-conditioning (present before this fix too), NOT the correction over-flattening: a FIRED
            // correction lands within tol of the target plane by the achievability gate (proven headless in
            // ReaimTransferSynthesizerTests #4), and an unreachable-plane window now RETAINS its un-corrected
            // conic and is asserted under the retention contract above (before 2026-08-11 it declined to faithful
            // and there were no segments to assert on). Asserting inc >= targetInc - tol here wrongly fails on
            // that inherent under-tilt (observed in-game: Eeloo ~2.55 deg, Moho ~4.72 deg under-tilts that the
            // correction correctly no-ops). Full inclined-target re-aim (handling the under-tilt half) is out of
            // scope for this Duna-focused over-tilt fix; the fired/noop upper bound above still guards the
            // over-tilt collapse.
            // Per-member: only the heliocentric leg is re-aimed (placed at [departure, recordedArrival]);
            // the launch parking + target arrival legs keep their recorded UTs + bodies.
            InGameAssert.AreEqual(launchName, segs[0].bodyName, $"window k={k} must keep the {launchName} parking leg");
            InGameAssert.AreEqual(targetName, segs[2].bodyName, $"window k={k} must keep the {targetName} arrival leg");
            InGameAssert.IsTrue(System.Math.Abs(segs[1].startUT - departureUT) < 1.0,
                $"window k={k} transfer must start at the recorded departure (recorded-span)");
            InGameAssert.IsTrue(System.Math.Abs(segs[2].endUT - spanEnd) < 1.0,
                $"window k={k} arrival must keep its recorded span end (fits span)");
        }

        // Identical-solve comparison: the re-solve runs the same FP path on the same inputs, so
        // bitwise equality is expected; the tiny relative margin only guards exotic FP modes.
        private static bool NearlyEqual(double a, double b)
        {
            if (double.IsNaN(a) && double.IsNaN(b))
                return true;
            double scale = System.Math.Max(1.0, System.Math.Max(System.Math.Abs(a), System.Math.Abs(b)));
            return System.Math.Abs(a - b) <= 1e-9 * scale;
        }
    }
}
