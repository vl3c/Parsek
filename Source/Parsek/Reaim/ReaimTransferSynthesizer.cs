using System;
using System.Globalization;

namespace Parsek.Reaim
{
    // Live synthesis of a re-aimed heliocentric transfer (docs/dev/plans/
    // reaim-interplanetary-transfers.md, Phase 2). Given a launch body, a cross-parent target, a
    // departure UT, and a time-of-flight, this re-plans the transfer to the target's CURRENT position
    // (the pure UvLambert solve) and builds a stock KSP Orbit for it, then propagates it through stock
    // PatchedConics to find the target-SOI entry. The PURE math (window + Lambert) is unit-tested
    // elsewhere; THIS class is the Unity-bound glue (live orbits + UpdateFromStateVectors +
    // CalculatePatch) and is exercised by the in-game canary (CrossParentReaimCanaryInGameTest).
    //
    // Frame handling (the load-bearing detail): a body's orbit relative position/velocity come back
    // YZ-swizzled (AliceWorld); we un-swizzle with .xzy to do the Lambert solve in a consistent world
    // frame, then re-swizzle (.xzy is its own inverse) when feeding Orbit.UpdateFromStateVectors,
    // which expects swizzled inputs. v1 single-hop only: launch + target must share a reference body
    // (the Sun); deeper chains (Ike via Duna) are deferred.
    internal static class ReaimTransferSynthesizer
    {
        // Workstream B (design §6.9): the pure Lambert solve is taken through a replaceable
        // ITransferSolver seam (the swap-a-library boundary) instead of calling UvLambert.Solve
        // directly. Defaults to the verbatim UvLambert delegation, so behaviour is identical and the
        // existing UvLambertTests + canaries still guard the math. Tests can substitute a stub to
        // verify the synthesizer routes through the interface and to fault-inject a no-solution
        // without needing a degenerate-geometry fixture.
        // NOTE: process-wide mutable static. A test that overrides it MUST restore the default in its
        // teardown (try/finally or IDisposable), or it leaks into sibling tests and causes a flaky-test
        // trap. No test mutates it today (TransferSolverInterfaceTests only assert the default type).
        internal static ITransferSolver TransferSolver = UvLambertTransferSolver.Default;

        // Reject an absurd Lambert result before it reaches CalculatePatch (plan review M3): a sane
        // heliocentric transfer between two bound planets is elliptic (0 <= e < 1) with a positive,
        // finite semi-major axis. A hyperbolic / NaN / non-positive-sma result means the window's
        // geometry + tof did not yield a usable transfer; the caller steps to the next window.
        internal static bool IsSaneTransferConic(double eccentricity, double semiMajorAxis)
        {
            if (double.IsNaN(eccentricity) || double.IsInfinity(eccentricity)
                || double.IsNaN(semiMajorAxis) || double.IsInfinity(semiMajorAxis))
                return false;
            return eccentricity >= 0.0 && eccentricity < 1.0 && semiMajorAxis > 0.0;
        }

        // Nearer to a parabola than this the elements lose the place of the ship.
        private const double OpenPathEccentricityMargin = 1e-6;

        /// <summary><see cref="IsSaneTransferConic(double, double)"/>, or with <paramref name="mayLeave"/> also a path
        /// that would leave the Sun: a flight recorded that fast, or a window whose path was chosen by its cost
        /// (<see cref="WindowPaths"/>).</summary>
        internal static bool IsSaneTransferConic(double eccentricity, double semiMajorAxis, bool mayLeave)
            => IsSaneTransferConic(eccentricity, semiMajorAxis)
                || (mayLeave && eccentricity > 1.0 + OpenPathEccentricityMargin && !double.IsInfinity(eccentricity)
                    && semiMajorAxis < 0.0 && !double.IsInfinity(semiMajorAxis));

        // --- Bug A (heliocentric transfer plane tilt) post-solve correction ---
        // A re-aimed Kerbin->Duna looping transfer renders the heliocentric leg TILTED out of plane:
        // a Hohmann sweeps ~180 deg so r1/r2 are near-antiparallel, r1 x r2 (== the conic's angular
        // momentum direction by construction, since UvLambert returns v1 in span(r1,r2)) has near-zero
        // magnitude whose DIRECTION is dominated by the target's out-of-ecliptic z-offset DIVIDED by the
        // tiny chord-perpendicular distance, so the rendered inclination is an amplified projection of the
        // target's z-offset (2-5 deg for Duna's real 0.06 deg). The launchPlaneNormal handedness axis fixed
        // the near-180 DECLINE (branch flip) but does NOT constrain the solved PLANE (it only picks the
        // branch sign), so the tilt persists. The fix (docs/dev/plans/reaim-transfer-plane-tilt-plan.md) is a
        // POST-solve, target-derived, achievability-GATED plane re-pin onto the target body's own
        // well-conditioned orbital plane, holding r1 fixed and rotating only v1's transverse component.
        // Fail-closed throughout: when holding r1 fixed cannot reach the target plane (Moho at adverse
        // phase) it DECLINES to faithful rather than over-flatten an inclined target.

        // Single tuning point: how far the solved transfer-plane inclination may exceed the target body's
        // own orbital inclination before it is treated as the spurious near-antiparallel tilt. Must exceed
        // any inc(nTarget)-vs-orbit.inclination numerical / RAAN jitter but stay below the smallest spurious
        // tilt caught (the reported Duna window is 2.36 deg; Duna's real inc 0.06 deg => ~0.56 deg bound).
        internal const double InclinationToleranceDegrees = 0.5;

        // Diagnostic counters for the tilt correction, snapshotted before/after a resolve by the in-game
        // canary. Process-wide statics (single-threaded synth path). FiredCorrectionCount = re-pins that
        // passed all re-validation; DeclinedCorrectionCount = every fail-closed decline of any reason.
        // RetainedTiltCount = the RETAIN disposition (gate unsafe => skip the correction, keep the
        // un-corrected conic, continue to the downstream guards); a retain is NOT a decline, so it does NOT
        // bump DeclinedCorrectionCount. The other decline reasons (degenerate / sane-fail / handedness-flip /
        // residual-tilt) are legitimate per-candidate fail-closes that can fire transiently during the
        // resolver's tof-candidate sweep even on a window that ultimately resolves.
        //
        // UnreachablePlaneDeclineCount counts every achievability-gate "unreachable-plane" HIT - retained or
        // declined. Its MEANING WIDENED with the inclined-target retention change (docs/dev/plans/
        // reaim-inclined-target-tilt-retention.md, Phase 1): before that change the gate's only disposition
        // was a decline, so hits == declines and the name was literal; now an unreachable plane RETAINS the
        // conic instead of killing the candidate, and this counter keeps counting the same GATE EVENT so the
        // invariant built on it does not silently change what it measures. The name is deliberately NOT
        // changed: it is the PRECISE tell of the .z-vs-.y world-frame bug (incAch ~90 deg => gate fails =>
        // Duna's transfer is not re-pinned onto Duna's plane), and the in-game Duna NEVER-UNREACHABLE
        // invariant (ReaimEndToEndInGameTest.cs:~384-417 (the Duna NEVER-UNREACHABLE invariant; anchor updated post-review)) relies on it staying ZERO for Duna - a Duna hit is
        // still the regression tell whether it retains or declines.
        internal static long FiredCorrectionCount;
        internal static long DeclinedCorrectionCount;
        internal static long UnreachablePlaneDeclineCount;
        internal static long RetainedTiltCount;
        // RepinMissRetainedCount = a FIRED re-pin whose conic then missed the target, so the un-corrected
        // conic was kept instead (EncounterMissDisposition.RetainUncorrected; plan-reaim-fixed-vinf-
        // transfer-search.md step 2). Its own counter on purpose: the gate said the target plane WAS
        // reachable, so this is not an unreachable-plane hit and must never move
        // UnreachablePlaneDeclineCount, whose zero for Duna is an in-game invariant. It does not touch
        // RetainedTiltCount either (that one counts the gate's own Retain verdict).
        internal static long RepinMissRetainedCount;

        /// <summary>
        /// The target-derived inclination bound (degrees): the inclination a CORRECT re-aimed transfer
        /// SHOULD carry, namely the larger of the launch/target body's own orbital inclination plus
        /// <see cref="InclinationToleranceDegrees"/>. NaN-safe (a NaN body inclination contributes 0). Pure.
        /// </summary>
        internal static double InclinationBoundDegrees(double launchInc, double targetInc)
        {
            double l = double.IsNaN(launchInc) ? 0.0 : launchInc;
            double t = double.IsNaN(targetInc) ? 0.0 : targetInc;
            return Math.Max(Math.Max(l, t), 0.0) + InclinationToleranceDegrees;
        }

        /// <summary>
        /// True when a solved transfer-plane inclination is the SPURIOUS near-antiparallel tilt rather than
        /// the target's real inclination: <c>!NaN(inc) AND inc &lt;= 90 AND inc &gt; bound</c>. The
        /// <c>inc &lt;= 90</c> clause keeps this orthogonal to <see cref="IsRetrogradeTransfer"/> (a
        /// retrograde conic is declined upstream), so the correction only ever runs on a sane, prograde
        /// conic. Pure.
        /// </summary>
        internal static bool IsExcessiveTiltTransfer(double inc, double bound)
        {
            return !double.IsNaN(inc) && inc <= 90.0 && inc > bound;
        }

        /// <summary>
        /// The target body's orbital angular-momentum direction <c>normalize(r2 x v2Target)</c> - a large,
        /// well-conditioned vector carrying the target's REAL inclination + RAAN (plane-invariant for a
        /// Kepler orbit, so an eccentric target's true anomaly at arrival does not perturb it). r2 and
        /// v2Target must be in the SAME (.xzy-unswizzled) Lambert frame as r1. Returns
        /// <see cref="Vector3d.zero"/> as a degenerate sentinel when either input is NaN or the cross
        /// product is ~zero (collinear / zero-length). Pure.
        /// </summary>
        internal static Vector3d ComputeIntendedPlaneNormal(Vector3d r2, Vector3d v2Target)
        {
            if (IsNanVec(r2) || IsNanVec(v2Target))
                return Vector3d.zero;
            Vector3d h = Vector3d.Cross(r2, v2Target);
            double m = h.magnitude;
            if (m <= 0.0 || double.IsNaN(m) || double.IsInfinity(m))
                return Vector3d.zero;
            return h / m;
        }

        /// <summary>
        /// The inclination (degrees) of the BEST plane achievable while holding the fixed departure point
        /// <paramref name="r1"/>: the normal closest to <paramref name="nIntended"/> that is orthogonal to
        /// r-hat is <c>n_ach = normalize(nIntended - (r-hat . nIntended) r-hat)</c>; its inclination is the
        /// angle from the reference-plane (ecliptic) normal, <c>acos(|n_ach.y| / |n_ach|) * Rad2Deg</c>.
        /// Equals nIntended's inclination only when r-hat is perpendicular to nIntended; at adverse phase
        /// (r-hat near the node-perpendicular) it collapses toward 0. Returns NaN on degenerate input
        /// (zero/NaN r1, or n_ach collapses to zero). Pure.
        ///
        /// FRAME (load-bearing): r1 / nIntended here are in the SAME un-swizzled (.xzy) frame the synthesizer
        /// builds, which is KSP's WORLD frame - and KSP world up (the heliocentric reference-plane normal) is
        /// +Y, NOT +Z. So inclination is measured against the Y axis. Using .z here computes ~90deg for an
        /// ecliptic-coplanar target plane (e.g. Duna), which wrongly declines every firing window to faithful.
        /// </summary>
        internal static double AchievablePlaneInclinationDegrees(Vector3d r1, Vector3d nIntended)
        {
            if (IsNanVec(r1) || IsNanVec(nIntended))
                return double.NaN;
            double r1m = r1.magnitude;
            if (r1m <= 0.0 || double.IsNaN(r1m) || double.IsInfinity(r1m))
                return double.NaN;
            Vector3d rHat = r1 / r1m;
            Vector3d nAch = nIntended - Vector3d.Dot(rHat, nIntended) * rHat;
            double nm = nAch.magnitude;
            if (nm <= 0.0 || double.IsNaN(nm) || double.IsInfinity(nm))
                return double.NaN;
            double cosInc = Math.Abs(nAch.y) / nm;
            if (cosInc > 1.0) cosInc = 1.0;
            if (cosInc < -1.0) cosInc = -1.0;
            return Math.Acos(cosInc) * (180.0 / Math.PI);
        }

        /// <summary>
        /// The achievability GATE (the over-determination resolution): the correction is SAFE to apply only
        /// when the best plane through the fixed <paramref name="r1"/> lands ON the target plane, i.e.
        /// <c>n_ach non-degenerate AND |incAch - targetInc| &lt;= tol</c>. For Duna (nTarget ~ ecliptic)
        /// incAch ~ targetInc at all r1 phases => always safe. For Moho at adverse phase incAch collapses
        /// toward 0 => |incAch - 7| &gt; tol => UNsafe => the caller declines to faithful (never over-flattens
        /// an inclined target). Pure.
        /// </summary>
        internal static bool ConstrainTransferPlaneIsSafe(
            Vector3d r1, Vector3d nIntended, double targetInc, double tol)
        {
            double incAch = AchievablePlaneInclinationDegrees(r1, nIntended);
            if (double.IsNaN(incAch))
                return false;
            double t = double.IsNaN(targetInc) ? 0.0 : targetInc;
            return Math.Abs(incAch - t) <= tol;
        }

        /// <summary>
        /// What <see cref="TrySynthesizeTransfer"/> does with a solved conic at the tilt seam.
        /// <c>Noop</c> = the tilt is not excessive, leave the conic alone. <c>Fire</c> = excessive AND the
        /// achievability gate is safe, re-pin the plane onto the target's. <c>Retain</c> = excessive but the
        /// gate is UNSAFE: skip the correction and KEEP the un-corrected conic (see
        /// <see cref="DecideTiltDisposition"/>).
        /// </summary>
        internal enum TiltDisposition
        {
            Noop,
            Fire,
            Retain,
        }

        /// <summary>
        /// The tilt seam's whole decision, pure: <c>!IsExcessiveTiltTransfer</c> =&gt;
        /// <see cref="TiltDisposition.Noop"/>; excessive + gate safe =&gt; <see cref="TiltDisposition.Fire"/>;
        /// excessive + gate UNSAFE =&gt; <see cref="TiltDisposition.Retain"/>.
        ///
        /// THE RETAIN ARM IS THE 2026-08-11 CHANGE (docs/dev/done/plans/reaim-inclined-target-tilt-retention.md,
        /// Design A). It used to be a decline, which killed the candidate and - when every candidate died -
        /// dropped the whole window to the FAITHFUL recorded transfer. Measured consequence: an ENGAGED
        /// Kerbin-&gt;Eve loop unit whose cycle-0 window declined on all 27 tof candidates (incAch constant
        /// 1.2358 vs Eve's 2.1, so no tof choice could ever pass the gate) rendered the recorded transfer one
        /// synodic late, missing the moved Eve by 4.62 SOI radii. The gate answered its OWN question
        /// correctly - flattening at that geometry misses Eve by ~271-290 Mm vs an 85.1 Mm SOI - so the defect
        /// was the disposition, not the arithmetic: the un-corrected conic in hand was already sane, already
        /// prograde, and passes through the target's centre at arrival BY CONSTRUCTION.
        ///
        /// <paramref name="planeGateSafe"/> is <see cref="ConstrainTransferPlaneIsSafe"/>'s verdict; it is
        /// only consulted on the excessive branch, so a caller that has not evaluated the gate may pass
        /// false when the tilt is not excessive. Pure.
        /// </summary>
        internal static TiltDisposition DecideTiltDisposition(
            double incBeforeDeg, double boundDeg, bool planeGateSafe)
        {
            if (!IsExcessiveTiltTransfer(incBeforeDeg, boundDeg))
                return TiltDisposition.Noop;
            return planeGateSafe ? TiltDisposition.Fire : TiltDisposition.Retain;
        }

        /// <summary>
        /// Records the RETAIN disposition: the grep-stable
        /// <c>tilt-correction ... state=retained reason=unreachable-plane</c> line plus BOTH counters
        /// (<see cref="RetainedTiltCount"/> and <see cref="UnreachablePlaneDeclineCount"/>, whose widened
        /// meaning is documented on the field). Split out of the Unity-bound
        /// <see cref="TrySynthesizeTransfer"/> so that contract is headless-testable. Does NOT touch
        /// <see cref="DeclinedCorrectionCount"/>: a retain is not a decline.
        /// </summary>
        internal static void RecordRetainedTilt(
            double incBefore, double bound, double targetInc, double incAch)
        {
            LogTiltCorrection(incBefore, bound, targetInc, incAch, double.NaN, "retained", "unreachable-plane");
            RetainedTiltCount++;
            UnreachablePlaneDeclineCount++;
        }

        /// <summary>
        /// What <see cref="TrySynthesizeTransfer"/> does once the encounter checks (stock's patched conics,
        /// then the proximity sweep) have run on the conic the tilt seam left. <c>Accept</c> = the target
        /// was found. <c>Decline</c> = it was not, and there is nothing else to try. <c>RetainUncorrected</c>
        /// = it was not, but the conic checked was a FIRED re-pin: rebuild the conic from the un-corrected
        /// velocity and run the same checks on it (see <see cref="DecideEncounterMissDisposition"/>).
        /// </summary>
        internal enum EncounterMissDisposition
        {
            Accept,
            Decline,
            RetainUncorrected,
        }

        /// <summary>
        /// The encounter seam's decision, pure: target found =&gt; <see cref="EncounterMissDisposition.Accept"/>;
        /// not found after a <see cref="TiltDisposition.Fire"/> re-pin =&gt;
        /// <see cref="EncounterMissDisposition.RetainUncorrected"/>; not found otherwise =&gt;
        /// <see cref="EncounterMissDisposition.Decline"/>.
        ///
        /// WHY THE FIRED MISS RETAINS (docs/dev/done/plans/plan-reaim-fixed-vinf-transfer-search.md, step 2). The
        /// re-pin holds r1 and turns v1 onto the target's plane, so the re-pinned conic no longer passes
        /// through the target at arrival; measured on the eccentric targets (Moho, Eeloo) it can then pass 8
        /// to 30 SOI radii away, which would refuse the candidate and send the window down the tof band
        /// (a line ending off the target) or to the faithful recorded transfer. The un-corrected conic it
        /// started from is sane, prograde and passes through the target's centre at arrival by
        /// construction, which is exactly the conic the <see cref="TiltDisposition.Retain"/> arm keeps; this
        /// is that outcome reached one step later. A <see cref="TiltDisposition.Noop"/> or
        /// <see cref="TiltDisposition.Retain"/> conic that misses still declines: it already IS the
        /// un-corrected conic. Pure.
        /// </summary>
        internal static EncounterMissDisposition DecideEncounterMissDisposition(
            TiltDisposition tiltDisposition, bool targetEncountered)
        {
            if (targetEncountered)
                return EncounterMissDisposition.Accept;
            return tiltDisposition == TiltDisposition.Fire
                ? EncounterMissDisposition.RetainUncorrected
                : EncounterMissDisposition.Decline;
        }

        /// <summary>
        /// Records the RetainUncorrected outcome: the grep-stable
        /// <c>tilt-correction ... state=retained reason=repin-missed-target</c> line (inc-after is the kept
        /// conic's own inclination, the inc-before) and <see cref="RepinMissRetainedCount"/>. Touches none of
        /// the other tilt counters. Split out of the Unity-bound <see cref="TrySynthesizeTransfer"/> so the
        /// contract is headless-testable.
        /// </summary>
        internal static void RecordRepinMissRetained(
            double incBefore, double bound, double targetInc, double incAch)
        {
            LogTiltCorrection(incBefore, bound, targetInc, incAch, incBefore, "retained", "repin-missed-target");
            RepinMissRetainedCount++;
        }

        /// <summary>
        /// The correction body: re-orients the solved velocity <paramref name="v1"/> onto the intended
        /// plane while keeping r1 fixed, by holding the RADIAL part (<c>v_rad = (v1 . r-hat) r-hat</c>) and
        /// rotating only the TRANSVERSE part onto <c>t-hat = normalize(nIntended x r-hat)</c>:
        /// <c>v1' = v_rad + |v_perp| * sign(v_perp . t-hat) * t-hat</c>. This preserves |v1| exactly (so
        /// sma/energy are unchanged), preserves the prograde handedness sign (via the sign term; <paramref name="prograde"/>,
        /// when given, says it instead: a plane next to 90 degrees off may lean to the other side of the target's), and keeps
        /// r1 untouched (no departure-seam shift). Because r1 is fixed the resulting plane normal is n_ach,
        /// not exactly nIntended - the achievability gate guarantees n_ach is within tol of nIntended.
        /// Returns false (and <paramref name="v1Out"/> = v1 unchanged) on degenerate input (zero/NaN r1,
        /// zero/NaN nIntended, degenerate t-hat, or zero transverse component). Pure.
        /// </summary>
        internal static bool ConstrainTransferPlane(
            Vector3d r1, Vector3d v1, Vector3d nIntended, out Vector3d v1Out, bool? prograde = null)
        {
            v1Out = v1;
            if (IsNanVec(r1) || IsNanVec(v1) || IsNanVec(nIntended))
                return false;
            double r1m = r1.magnitude;
            if (r1m <= 0.0 || double.IsNaN(r1m) || double.IsInfinity(r1m))
                return false;
            Vector3d rHat = r1 / r1m;

            // t-hat: the in-plane transverse direction of the INTENDED plane at r1.
            Vector3d tDir = Vector3d.Cross(nIntended, rHat);
            double tm = tDir.magnitude;
            if (tm <= 0.0 || double.IsNaN(tm) || double.IsInfinity(tm))
                return false;
            Vector3d tHat = tDir / tm;

            // Decompose v1 into radial + transverse; preserve the radial part and the transverse MAGNITUDE
            // and SIGN (prograde sense), re-aiming only its direction onto the intended plane.
            double vRadMag = Vector3d.Dot(v1, rHat);
            Vector3d vRad = vRadMag * rHat;
            Vector3d vPerp = v1 - vRad;
            double vPerpMag = vPerp.magnitude;
            if (vPerpMag <= 0.0 || double.IsNaN(vPerpMag) || double.IsInfinity(vPerpMag))
                return false;
            double sign = prograde ?? Vector3d.Dot(vPerp, tHat) >= 0.0 ? 1.0 : -1.0;

            Vector3d corrected = vRad + (vPerpMag * sign) * tHat;
            if (IsNanVec(corrected))
                return false;
            v1Out = corrected;
            return true;
        }

        // True if any component of the vector is NaN (degenerate-input guard for the pure helpers).
        private static bool IsNanVec(Vector3d v)
        {
            return double.IsNaN(v.x) || double.IsNaN(v.y) || double.IsNaN(v.z);
        }

        /// <summary>
        /// Projects <paramref name="v"/> onto the plane through the origin whose normal is
        /// <paramref name="planeNormal"/> (subtracts the component of v along the normal). Returns v
        /// unchanged when the normal is degenerate (zero-length / NaN). Pure.
        /// </summary>
        /// <remarks>
        /// RETAINED but no longer called from <see cref="TrySynthesizeTransfer"/>: it formerly flattened the
        /// target endpoint into the launch body's orbital plane to dodge the near-180-degree Lambert plane
        /// singularity, but flattening r2 toward antiparallel collapsed sin(dnu) onto the
        /// MinSinTransferAngle cliff and removed the target's out-of-plane offset (capping re-aim to
        /// low-inclination targets). It is superseded by feeding the stable launch-plane normal as the
        /// Lambert handedness axis with the UN-projected target endpoint (see TrySynthesizeTransfer). Kept
        /// here as a tested general-purpose helper (its xUnit tests stay green) and as the documented
        /// gated contingency should a future solver want a pre-flattened endpoint.
        /// </remarks>
        internal static Vector3d ProjectOntoPlane(Vector3d v, Vector3d planeNormal)
        {
            double n2 = planeNormal.sqrMagnitude;
            if (n2 <= 0.0 || double.IsNaN(n2))
                return v;
            return v - (Vector3d.Dot(v, planeNormal) / n2) * planeNormal;
        }

        /// <summary>
        /// Relative slack allowed on the target SOI radius when validating a patched-conic SOI-entry instant
        /// (<see cref="IsGenuineTargetSoiEntry"/>). A GENUINE entry sits exactly ON the SOI sphere by
        /// definition, so the measured distance is the radius up to double rounding through the Kepler solve
        /// - the in-game genuine entries read the SOI radius to the metre. This absorbs that rounding without
        /// coming remotely close to admitting the failure mode: 1e-6 of Eve's 85.1 Mm SOI is ~85 m, against
        /// the 4.6-23.4 Gm the launch-transition instant misses by (a margin of 54x-274x in ORDERS, not
        /// percent). Do not widen it to "be safe" - a wide tolerance is how a launch-SOI instant sneaks back
        /// in on a body with a large SOI.
        /// </summary>
        internal const double SoiEntryRadiusRelativeTolerance = 1e-6;

        /// <summary>
        /// Whether a patched-conic-reported SOI-entry instant is genuinely the TARGET's entry, rather than
        /// the launch-body transition that <c>Orbit.UTsoi</c> reports when the transfer starts inside the
        /// launch SOI (finding SYNTH-SOI-ENTRY-FASTPATH-LAUNCH-TRANSITION). Two independent conditions, both
        /// required:
        /// <list type="number">
        /// <item>the instant is finite and STRICTLY AFTER departure - the measured pathology reports
        /// <c>soiEntryUT == departureUT</c> exactly, and an "arrival" at the departure instant is not an
        /// arrival on any reading (this is also the in-game canary's own long-standing bar); and</item>
        /// <item>the transfer is actually WITHIN the target's SOI at that instant, within
        /// <see cref="SoiEntryRadiusRelativeTolerance"/> - the condition that makes the check about the
        /// target rather than about the clock.</item>
        /// </list>
        /// A false verdict is NOT a decline: the caller falls through to the proximity sweep, which derives a
        /// genuine instant from the same conic. NaN/Infinity in any argument, and a non-positive SOI radius,
        /// are all false (fail closed onto the sweep). Pure.
        /// </summary>
        internal static bool IsGenuineTargetSoiEntry(
            double soiEntryUT, double departureUT, double distanceAtSoiEntry, double targetSoiRadius)
        {
            if (double.IsNaN(soiEntryUT) || double.IsInfinity(soiEntryUT))
                return false;
            if (double.IsNaN(departureUT) || double.IsInfinity(departureUT))
                return false;
            if (soiEntryUT <= departureUT)
                return false;
            if (double.IsNaN(distanceAtSoiEntry) || double.IsInfinity(distanceAtSoiEntry)
                || distanceAtSoiEntry < 0.0)
                return false;
            if (double.IsNaN(targetSoiRadius) || double.IsInfinity(targetSoiRadius) || targetSoiRadius <= 0.0)
                return false;
            return distanceAtSoiEntry <= targetSoiRadius * (1.0 + SoiEntryRadiusRelativeTolerance);
        }

        /// <summary>
        /// True when a synthesized transfer is RETROGRADE relative to the parent's reference plane
        /// (inclination &gt; 90 deg). A transfer between two prograde planets must be prograde; a
        /// retrograde solution (inclination ~180 deg) connects the endpoints but travels the wrong way and
        /// must be rejected. Pure; KSP <c>Orbit.inclination</c> is in degrees, 0..180. The strict
        /// <c>&gt; 90</c> classifies an exactly-polar (90 deg) transfer as prograde. Since the launch-plane
        /// normal now drives the Lambert handedness (the r2-projection was removed in the near-180 fix),
        /// a correctly-handed transfer comes back near 0 (prograde) / near 180 (retrograde) - it carries
        /// the target's small real inclination rather than being flattened to exactly 0 - so the 90 deg
        /// boundary is not reached in practice.
        /// </summary>
        internal static bool IsRetrogradeTransfer(double inclinationDegrees)
        {
            return !double.IsNaN(inclinationDegrees) && inclinationDegrees > 90.0;
        }

        /// <summary>
        /// Whether a leg flown from <paramref name="r1"/> with <paramref name="v1"/> goes round against the body it leaves, whose
        /// plane's normal is <paramref name="launchPlaneNormal"/>: the solver's own handedness axis. Not read against the reference
        /// plane: next to half way round the plane through both ends stands steeply, and one of 90.6 degrees is as good as one of
        /// 89.4 where that body's orbit is tilted. Pure.
        /// </summary>
        internal static bool GoesAgainst(Vector3d launchPlaneNormal, Vector3d r1, Vector3d v1)
            => IsRetrogradeTransfer(Vector3d.Angle(Vector3d.Cross(r1, v1), launchPlaneNormal));

        /// <summary><paramref name="prograde"/>, said of the body the leg leaves, as said of the plane <paramref name="nTarget"/>,
        /// which may belong to a body that goes round the other way. Pure.</summary>
        internal static bool AlongTarget(bool prograde, Vector3d launchPlaneNormal, Vector3d nTarget)
            => prograde == Vector3d.Dot(launchPlaneNormal, nTarget) >= 0.0;

        /// <summary>
        /// Re-plans + builds the heliocentric transfer Orbit for one window and finds its target-SOI
        /// entry. Returns true with <paramref name="transferOrbit"/> (Sun-relative conic),
        /// <paramref name="soiEntryUT"/> (a target-SOI handoff instant - see the precision contract in
        /// the remarks), and <paramref name="encounterBody"/> (== targetBody) on success. Returns false
        /// (with a reason) when the bodies do not share a parent, the Lambert solve fails / is
        /// degenerate, or PatchedConics finds no target encounter - the caller then steps to the next
        /// window. Live (reads FlightGlobals body orbits + stock PatchedConics); not unit-testable
        /// off-Unity (the in-game canary is its test). <paramref name="tofSeconds"/> should be the
        /// Hohmann time for THIS window's geometry (plan review M3), not the recorded tof.
        /// </summary>
        /// <remarks>
        /// <paramref name="soiEntryUT"/> PRECISION IS PATH-DEPENDENT (todo entry
        /// REAIM-SYNTH-GEOMETRY-SOI-CHECK, settled 2026-08-19). The contract is the one
        /// <see cref="IsGenuineTargetSoiEntry"/> states - an instant strictly after departure at which
        /// the transfer is proven WITHIN the target's SOI - and NOT "the sphere-boundary crossing". On
        /// the patched-conic fast path stock's <c>UTsoi</c> IS the boundary (measured: the geometry
        /// line's @soi check reads the SOI radius to within 1 m at Dres, exactly at Moho). On the
        /// proximity fallback it is the FIRST of 96 coarse samples inside the sphere - up to
        /// tofSeconds/96 LATE, degenerating to arrivalUT itself (the target's centre, @soi = 0 m) when
        /// only the final sample is inside (measured at Eeloo; Jool read 0.844 SOI). A consumer that
        /// needs the actual boundary must refine it - ReaimPlaybackResolver.RefineSoiEntryUT is that
        /// seam (the S4 restitch bisects before reading the entry bearing). Deliberately NOT refined
        /// here: the sweep's job is encounter detection, the emitted sample is the datum that proved
        /// the encounter, and two armed harness lanes (V12A, V13A) pin the emitted value
        /// byte-for-byte.
        /// </remarks>
        internal static bool TrySynthesizeTransfer(
            CelestialBody launchBody, CelestialBody targetBody, double departureUT, double tofSeconds,
            bool prograde,
            out Orbit transferOrbit, out double soiEntryUT, out CelestialBody encounterBody,
            out string failReason,
            Vector3d departureOverridePosUnswizzled = default(Vector3d),
            Vector3d departureOverrideVelUnswizzled = default(Vector3d),
            bool hasDepartureOverride = false)
        {
            return TrySynthesizeTransfer(
                launchBody, targetBody, departureUT, tofSeconds, prograde,
                out transferOrbit, out soiEntryUT, out encounterBody, out failReason, out _,
                departureOverridePosUnswizzled, departureOverrideVelUnswizzled, hasDepartureOverride);
        }

        /// <summary>
        /// <see cref="TrySynthesizeTransfer(CelestialBody, CelestialBody, double, double, bool, out Orbit, out double, out CelestialBody, out string, Vector3d, Vector3d, bool)"/>,
        /// also saying whether the returned conic is the tilt guard's RE-PINNED one
        /// (<paramref name="tiltRepinned"/>: disposition Fire and the re-pinned conic met the
        /// target, so it was kept). The orbit-arrival turn reads it: a window whose drawn transfer
        /// is re-pinned flat is the one the tilt rule decides on (OrbitArrivalTurn).
        /// </summary>
        internal static bool TrySynthesizeTransfer(
            CelestialBody launchBody, CelestialBody targetBody, double departureUT, double tofSeconds,
            bool prograde,
            out Orbit transferOrbit, out double soiEntryUT, out CelestialBody encounterBody,
            out string failReason, out bool tiltRepinned,
            Vector3d departureOverridePosUnswizzled = default(Vector3d),
            Vector3d departureOverrideVelUnswizzled = default(Vector3d),
            bool hasDepartureOverride = false, bool mayLeave = false)
        {
            tiltRepinned = false;
            transferOrbit = null;
            soiEntryUT = double.NaN;
            encounterBody = null;
            failReason = null;

            if (launchBody == null || targetBody == null)
            {
                failReason = "null launch/target body";
                return false;
            }
            if (launchBody == targetBody)
            {
                failReason = "launch == target";
                return false;
            }
            CelestialBody parent = launchBody.referenceBody;
            if (parent == null || targetBody.referenceBody != parent)
            {
                // v1 single-hop: both bodies must orbit the same parent (the Sun). A deeper chain
                // (Ike via Duna) is deferred; the caller leaves such a mission on the faithful path.
                failReason = "launch/target do not share a parent (deep chain not supported in v1)";
                return false;
            }
            if (double.IsNaN(departureUT) || double.IsNaN(tofSeconds) || tofSeconds <= 0.0)
            {
                failReason = "bad departureUT/tof";
                return false;
            }

            double mu = parent.gravParameter;
            double arrivalUT = departureUT + tofSeconds;

            // Heliocentric endpoints, un-swizzled to a consistent world frame for the Lambert solve.
            // Both bodies' orbits are relative to the shared parent (the Sun), so r1/r2 are in the same
            // frame. NOTE (deliberate, do NOT "simplify"): the Lambert solve is frame-agnostic, so the
            // .xzy here and the .xzy below are a round-trip through the orbit API's native swizzled
            // frame - applied identically to r1 and v1, the conic is invariant. Dropping one .xzy would
            // silently corrupt the orbit. (Verified correct in-game by the C2 canary.)
            //
            // PARKING-DEPARTURE OVERRIDE (gated to the heliocentric-parking-departure path): for a two-burn
            // departure the icon is coasting on the heliocentric PARK at the trans-target burn (the launch
            // SOI escape happened far earlier), so the transfer must emanate from the vessel's re-phased
            // PARK-END state, NOT the launch body's center. The caller passes r1 / vel ALREADY .xzy-unswizzled
            // (same frame as the launchBody.getRelativePositionAtUT(...).xzy default below), evaluated on the
            // LAN-rotated park at the RECORDED burn UT (see ReaimPlaybackResolver + DecideDepartureAnchor).
            // Default args (hasDepartureOverride=false) reproduce the launch-center conic byte-for-byte.
            Vector3d r1 = hasDepartureOverride
                ? departureOverridePosUnswizzled
                : launchBody.orbit.getRelativePositionAtUT(departureUT).xzy;
            Vector3d r2 = targetBody.orbit.getRelativePositionAtUT(arrivalUT).xzy;

            // Resolve the near-180-degree Lambert plane singularity by feeding the STABLE launch-plane
            // normal as the solver's handedness axis with the UN-PROJECTED target endpoint - NOT by
            // flattening r2 into the launch plane. At a Hohmann (~180 deg) transfer angle the plane normal
            // from r1 x r2 is ill-conditioned: its sign (which selects the prograde vs retrograde branch)
            // rides the tiny out-of-plane component and flips on rounding noise, so the solver returns the
            // wrong (retrograde inc=180) branch and the caller declined to faithful even though a perfectly
            // good prograde transfer exists. The earlier fix projected r2 onto the launch plane to fix the
            // branch sign, but that flattened r2 toward antiparallel to r1, collapsing sin(dnu) onto the
            // MinSinTransferAngle cliff (the very degeneracy it tried to dodge) AND removing the target's
            // out-of-plane offset.
            // Instead: compute the launch-plane normal r1 x v_launch (which lies along the reference-plane
            // normal - world +Y in the un-swizzled .xzy frame the synth works in, NOT +Z; see
            // AchievablePlaneInclinationDegrees - a well-defined fixed axis) and pass it to the solver as the handedness axis, with
            // the RAW (un-projected) r2. Un-projecting restores the target's out-of-plane component so r1 x r2
            // regains a well-conditioned magnitude and sin(dnu) lifts off the MinSinTransferAngle cliff, while
            // the small residual sign ambiguity is resolved by dot(r1 x r2, launchPlaneNormal) instead of the
            // noise-dominated z component. Both edits are required together: un-projecting alone restores
            // conditioning but leaves the sign noisy; the normal alone cannot help while r2 is flattened to
            // near-antiparallel.
            // The MinSinTransferAngle guard, the IsSaneTransferConic check, and the IsRetrogradeTransfer
            // direction guard below all stay as the fail-closed backstop: a window that still cannot produce
            // a same-handedness sane conic declines to faithful (never a wrong conic). Because the offset is
            // no longer removed, re-aiming an inclined target is now bounded only by the downstream proximity
            // check (the target must still pass within its SOI), not by the projection.
            // The handedness axis comes from r1 x v at the SAME point r1 is anchored: for the parking-
            // departure override that is the park-end velocity (caller-supplied, .xzy-unswizzled); for the
            // direct path it is the launch body's velocity at departureUT. Keeping the velocity source
            // consistent with r1 keeps launchPlaneNormal well-defined for the near-180 stabilization.
            Vector3d launchPlaneNormal = hasDepartureOverride
                ? Vector3d.Cross(r1, departureOverrideVelUnswizzled)
                : Vector3d.Cross(r1, launchBody.orbit.getOrbitalVelocityAtUT(departureUT).xzy);

            if (!TransferSolver.Solve(mu, r1, r2, tofSeconds, prograde, launchPlaneNormal, out Vector3d v1, out _))
            {
                failReason = "lambert no solution (degenerate geometry / non-convergence)";
                return false;
            }

            // Build the Sun-relative transfer conic. UpdateFromStateVectors expects SWIZZLED inputs, so
            // re-swizzle (.xzy is its own inverse).
            var transfer = new Orbit();
            transfer.UpdateFromStateVectors(r1.xzy, v1.xzy, parent, departureUT);

            if (!IsSaneTransferConic(transfer.eccentricity, transfer.semiMajorAxis, mayLeave))
            {
                failReason = $"degenerate transfer conic ecc={transfer.eccentricity.ToString("R", CultureInfo.InvariantCulture)} " +
                             $"sma={transfer.semiMajorAxis.ToString("R", CultureInfo.InvariantCulture)}";
                return false;
            }

            // Match the recorded mission's DIRECTION (handedness), adapting to what was recorded instead of
            // forcing prograde: the caller passes <paramref name="prograde"/> reflecting the recorded
            // transfer's handedness (prograde => recorded transfer was prograde; if the recorded transfer
            // was retrograde the caller passes false). The launch-plane normal now stabilizes the Lambert
            // branch near a ~180-degree (Hohmann) transfer angle, so the nominal-departure window should
            // converge with the requested handedness instead of flipping on the noisy r1 x r2 sign. This
            // guard REMAINS as the fail-closed backstop: should a window still come back with the wrong
            // handedness (a valid ellipse that connects the endpoints but travels the WRONG way relative to
            // the recording, which IsSaneTransferConic accepts as ecc < 1, sma > 0), reject it and let the
            // localized tof search step (or fall back to faithful) rather than render a wrong conic.
            bool resultRetrograde = GoesAgainst(launchPlaneNormal, r1, v1);
            if (resultRetrograde != !prograde)
            {
                failReason = $"transfer direction mismatch inc={transfer.inclination.ToString("F2", CultureInfo.InvariantCulture)} deg " +
                             $"(resultRetrograde={resultRetrograde}, recordedRetrograde={!prograde})";
                return false;
            }

            // --- Bug A: post-solve heliocentric-plane TILT correction (achievability-gated). ---
            // The first Lambert solve above ran VERBATIM on raw r2 + launchPlaneNormal (the 0dd6bd3a6 decline
            // fix is structurally untouched). The solved transfer plane is plane(r1,r2) by construction, which
            // near a ~180 deg transfer carries an amplified projection of the target's out-of-plane z-offset as
            // a 2-5 deg tilt (vs Duna's real 0.06 deg). If the inclination exceeds the TARGET-DERIVED bound,
            // re-pin the plane onto the target body's own well-conditioned orbital plane - but ONLY when holding
            // r1 fixed can actually reach that plane (the achievability gate); otherwise RETAIN the un-corrected
            // conic rather than over-flatten an inclined target. Inserted AFTER the sane+direction guards so it
            // only ever runs on an already-prograde, already-sane conic. See the plan doc for the full mechanism.
            //
            // THE THREE DISPOSITIONS are decided by the pure DecideTiltDisposition; this block only ACTS on the
            // verdict (the geometry stays here, where the live orbits are).
            //   Noop   - not excessive: nothing to do.
            //   Fire   - excessive + gate safe: re-pin, then re-validate sane -> direction -> tilt.
            //   Retain - excessive + gate UNSAFE: skip the correction and KEEP the un-corrected conic, then
            //            FALL THROUGH to exactly the validation a Noop conic takes. This is the 2026-08-11
            //            inclined-target change (docs/dev/done/plans/reaim-inclined-target-tilt-retention.md);
            //            it used to `return false`, which dropped whole windows (every Eve cycle-0 candidate)
            //            to the faithful recorded transfer.
            // FAIL-CLOSED IS PRESERVED BY THE DOWNSTREAM GUARDS, NOT BY A SPECIAL CASE HERE. A retained conic
            // still faces, in this order: the direction guard already run above (so a retained conic at
            // inc >= 90 deg was ALREADY declined as retrograde before reaching this block - the measured Eve
            // band tops out at 87.48 deg, only ~2.5 deg under that line, and a nearby window crossing it fails
            // closed through that OTHER, unchanged branch), the IsSaneTransferConic check already run above,
            // and - below - CalculatePatch plus the proximity encounter check, which remains the arbiter: a
            // retained conic that never enters the target SOI declines exactly as it does today. Deliberately
            // NO near-90 special-casing lives here.
            double launchInc = launchBody.orbit.inclination;
            double targetInc = targetBody.orbit.inclination;
            double tiltBound = InclinationBoundDegrees(launchInc, targetInc);
            double incBefore = transfer.inclination;

            // Gate inputs (two live orbit evaluations) are only computed - and only meaningful - on the
            // excessive branch; DecideTiltDisposition returns Noop regardless of the flag when the tilt is not
            // excessive. NOTE the unsafe-gate arm covers "plane unreachable OR incAch uncomputable (NaN)":
            // a NaN incAch (r-hat parallel to the target normal / degenerate r1 - geometrically
            // unreachable past the upstream sane guard) now RETAINS rather than declines, and the
            // encounter check arbitrates. The degenerate-target plane stays a DECLINE (an unusable target normal is not a
            // "cannot reach the plane" verdict; there is no plane to reach).
            Vector3d nTarget = Vector3d.zero;
            double incAch = double.NaN;
            bool planeGateSafe = false;
            if (IsExcessiveTiltTransfer(incBefore, tiltBound))
            {
                // v2Target in the SAME .xzy-unswizzled Lambert frame as r1/r2.
                Vector3d v2Target = targetBody.orbit.getOrbitalVelocityAtUT(arrivalUT).xzy;
                nTarget = ComputeIntendedPlaneNormal(r2, v2Target);
                if (nTarget == Vector3d.zero)
                {
                    LogTiltCorrection(incBefore, tiltBound, targetInc, double.NaN, double.NaN,
                        "declined", "degenerate-target");
                    DeclinedCorrectionCount++;
                    failReason = $"tilt correction: degenerate target plane (inc={incBefore.ToString("F2", CultureInfo.InvariantCulture)} > bound={tiltBound.ToString("F2", CultureInfo.InvariantCulture)})";
                    return false;
                }

                incAch = AchievablePlaneInclinationDegrees(r1, nTarget);
                planeGateSafe = ConstrainTransferPlaneIsSafe(r1, nTarget, targetInc, InclinationToleranceDegrees);
            }

            TiltDisposition disposition = DecideTiltDisposition(incBefore, tiltBound, planeGateSafe);
            if (disposition == TiltDisposition.Retain)
            {
                // The gate says holding r1 fixed cannot reach the target plane (Eve at an off-node departure;
                // Moho at adverse phase), so re-pinning would over-flatten the inclined target - the flatten
                // would arrive ~3.4 target-SOI radii away and die at the encounter check below anyway. KEEP the
                // conic the solver already produced: it is the unique plane through both endpoints, and it
                // passes through the target's centre at arrivalUT by construction. No correction is applied,
                // nothing is rebuilt, and control falls through to the same CalculatePatch + proximity
                // encounter validation a Noop conic takes.
                RecordRetainedTilt(incBefore, tiltBound, targetInc, incAch);
            }
            else if (disposition == TiltDisposition.Fire)
            {
                if (!ConstrainTransferPlane(r1, v1, nTarget, out Vector3d v1Corrected,
                        AlongTarget(prograde, launchPlaneNormal, nTarget)))
                {
                    LogTiltCorrection(incBefore, tiltBound, targetInc, incAch, double.NaN,
                        "declined", "degenerate-rotation");
                    DeclinedCorrectionCount++;
                    failReason = "tilt correction: degenerate rotation (r1/nTarget/v_perp degenerate)";
                    return false;
                }

                // Rebuild the conic from (r1, v1') and re-validate, IN ORDER: sane -> direction -> tilt.
                transfer.UpdateFromStateVectors(r1.xzy, v1Corrected.xzy, parent, departureUT);

                if (!IsSaneTransferConic(transfer.eccentricity, transfer.semiMajorAxis, mayLeave))
                {
                    LogTiltCorrection(incBefore, tiltBound, targetInc, incAch, transfer.inclination,
                        "declined", "sane-fail");
                    DeclinedCorrectionCount++;
                    failReason = $"tilt correction: corrected conic not sane ecc={transfer.eccentricity.ToString("R", CultureInfo.InvariantCulture)} sma={transfer.semiMajorAxis.ToString("R", CultureInfo.InvariantCulture)}";
                    return false;
                }

                // The rotation keeps the wanted sense, but re-running the direction guard on the corrected conic closes the door on any handedness flip.
                bool correctedRetrograde = GoesAgainst(launchPlaneNormal, r1, v1Corrected);
                if (correctedRetrograde != !prograde)
                {
                    LogTiltCorrection(incBefore, tiltBound, targetInc, incAch, transfer.inclination,
                        "declined", "handedness-flip");
                    DeclinedCorrectionCount++;
                    failReason = $"tilt correction: handedness flip inc={transfer.inclination.ToString("F2", CultureInfo.InvariantCulture)} deg " +
                                 $"(correctedRetrograde={correctedRetrograde}, recordedRetrograde={!prograde})";
                    return false;
                }

                if (IsExcessiveTiltTransfer(transfer.inclination, tiltBound))
                {
                    LogTiltCorrection(incBefore, tiltBound, targetInc, incAch, transfer.inclination,
                        "declined", "residual-tilt");
                    DeclinedCorrectionCount++;
                    failReason = $"tilt correction: residual tilt inc={transfer.inclination.ToString("F2", CultureInfo.InvariantCulture)} > bound={tiltBound.ToString("F2", CultureInfo.InvariantCulture)}";
                    return false;
                }

                // Correction FIRED: the plane is re-pinned within tol of the target plane and all re-checks
                // passed. The conic was already rebuilt from v1Corrected above; v1 stays the un-corrected
                // velocity, which the encounter seam below rebuilds from if this re-pin then misses the target.
                LogTiltCorrection(incBefore, tiltBound, targetInc, incAch, transfer.inclination,
                    "fired", "ok");
                FiredCorrectionCount++;
            }
            else
            {
                // The already-in-plane case (e.g. the reported 0.13 deg Duna window) - no correction needed.
                LogTiltCorrection(incBefore, tiltBound, targetInc, double.NaN, incBefore, "noop", "in-plane");
            }

            // Bound the SOI search to the transfer span and propagate through stock patched conics to
            // detect the target encounter (fast path: when stock cleanly promotes it, we get an accurate
            // SOI-entry UT for free), then the proximity sweep (TryFindTargetEncounter).
            bool encountered = TryFindTargetEncounter(
                transfer, launchBody, targetBody, departureUT, arrivalUT, hasDepartureOverride, r1,
                out soiEntryUT);
            EncounterMissDisposition next = DecideEncounterMissDisposition(disposition, encountered);
            if (next == EncounterMissDisposition.RetainUncorrected)
            {
                // The re-pinned conic missed the target: keep the conic the solver produced instead (the
                // Retain outcome, one step later; see DecideEncounterMissDisposition) and run the same
                // encounter checks on it. A fresh Orbit, so nothing CalculatePatch left on the re-pinned one
                // carries over; built exactly as the first conic above was.
                RecordRepinMissRetained(incBefore, tiltBound, targetInc, incAch);
                transfer = new Orbit();
                transfer.UpdateFromStateVectors(r1.xzy, v1.xzy, parent, departureUT);
                encountered = TryFindTargetEncounter(
                    transfer, launchBody, targetBody, departureUT, arrivalUT, hasDepartureOverride, r1,
                    out soiEntryUT);
            }
            if (encountered)
            {
                transferOrbit = transfer;
                encounterBody = targetBody;
                tiltRepinned = disposition == TiltDisposition.Fire
                    && next != EncounterMissDisposition.RetainUncorrected;
                return true;
            }

            soiEntryUT = double.NaN;
            failReason = $"no target encounter (transition={transfer.patchEndTransition} " +
                         $"closest={(transfer.closestEncounterBody != null ? transfer.closestEncounterBody.bodyName : "<none>")}; " +
                         $"proximity check also failed)";
            return false;
        }

        // The encounter checks on one conic, in order: stock's patched-conic pass (its SOI-entry instant
        // validated before it is trusted), then the 96-sample proximity sweep. True with the SOI-entry UT
        // and the `synth geometry` line on a hit; false (soiEntryUT NaN) when neither finds the target.
        private static bool TryFindTargetEncounter(
            Orbit transfer, CelestialBody launchBody, CelestialBody targetBody,
            double departureUT, double arrivalUT, bool hasDepartureOverride, Vector3d r1,
            out double soiEntryUT)
        {
            soiEntryUT = double.NaN;
            transfer.StartUT = departureUT;
            transfer.EndUT = arrivalUT;
            var nextPatch = new Orbit();
            PatchedConics.CalculatePatch(
                transfer, nextPatch, departureUT, new PatchedConics.SolverParameters(), targetBody);
            if (transfer.patchEndTransition == Orbit.PatchTransitionType.ENCOUNTER
                && transfer.closestEncounterBody == targetBody)
            {
                // VALIDATE THE REPORTED INSTANT BEFORE TRUSTING IT (2026-08-11, finding
                // SYNTH-SOI-ENTRY-FASTPATH-LAUNCH-TRANSITION in docs/dev/todo-and-known-bugs.md). The two
                // conditions above say stock PROMOTED an encounter and the closest one is our target - they do
                // NOT say `UTsoi` is that encounter's ENTRY. r1 sits at the launch body's CENTRE (or a park-end
                // right beside it), i.e. deep inside the launch SOI, so the transfer's FIRST SOI transition is
                // the launch-body one at departureUT. Measured in-game (run 2026-08-11_1213), `UTsoi` comes back
                // EXACTLY EQUAL to departureUT on a substantial fraction of Kerbin->Eve windows, where the
                // transfer is 4.6-23.4 Gm from the target against an 85.1 Mm SOI. Trusting that instant is not
                // cosmetic: it is the handoff UT the arrival seam / capture re-time consume downstream.
                double fastPathSoiUT = transfer.UTsoi;
                double fastPathDistance = TargetDistanceAtUT(transfer, targetBody, fastPathSoiUT);
                if (IsGenuineTargetSoiEntry(
                        fastPathSoiUT, departureUT, fastPathDistance, targetBody.sphereOfInfluence))
                {
                    soiEntryUT = fastPathSoiUT;
                    LogSynthGeometry(transfer, launchBody, targetBody, departureUT, arrivalUT, soiEntryUT,
                        "patched-conic", hasDepartureOverride, r1);
                    return true;
                }

                // NOT A DECLINE, and deliberately so: the conic itself is untouched and still passes through
                // the target's position at arrivalUT by construction - only the REPORTED INSTANT is unusable.
                // Fall through to the proximity sweep below, which derives its own genuine entry from the same
                // conic. Failing the candidate here would re-introduce exactly the window-killing this branch
                // spent Phase 1 removing.
                LogSoiEntryFastPathRejected(fastPathSoiUT, departureUT, fastPathDistance, targetBody);
            }

            // CalculatePatch resolved to the LAUNCH body instead (or did not promote an encounter): the
            // heliocentric transfer STARTS at the launch body's position (inside its SOI), so the first
            // patch is that launch-SOI transition, which masks the downstream target encounter. The
            // Lambert solution passes through the target's exact position at arrivalUT BY CONSTRUCTION, so
            // validate the encounter DIRECTLY by proximity: sample the transfer-to-target distance over
            // the leg and accept if it comes within the target's SOI. Robust to the launch-SOI masking.
            if (TryFindTargetEncounterByProximity(transfer, targetBody, departureUT, arrivalUT, out double geomSoiUT))
            {
                soiEntryUT = geomSoiUT;
                LogSynthGeometry(transfer, launchBody, targetBody, departureUT, arrivalUT, soiEntryUT,
                    "proximity", hasDepartureOverride, r1);
                return true;
            }

            return false;
        }

        // The transfer's distance to the target body at one UT, both parent-relative in the orbit API's
        // native (swizzled) frame - no swizzle on either side, so the difference is frame-consistent. NaN in
        // (NaN UT / null target) gives NaN out, which IsGenuineTargetSoiEntry treats as "not genuine" and
        // LogSynthGeometry prints as NaN. Shared by the fast-path validation and the geometry diagnostic.
        private static double TargetDistanceAtUT(Orbit transfer, CelestialBody targetBody, double ut)
        {
            if (transfer == null || targetBody == null || targetBody.orbit == null
                || double.IsNaN(ut) || double.IsInfinity(ut))
                return double.NaN;
            return (transfer.getRelativePositionAtUT(ut)
                - targetBody.orbit.getRelativePositionAtUT(ut)).magnitude;
        }

        // Diagnostic: the patched-conic fast path reported an encounter whose SOI-entry instant did not
        // survive IsGenuineTargetSoiEntry, so the candidate falls through to the proximity sweep. Grep
        // `soi-entry fastpath rejected`. NOT a Warn: the fall-through is the designed, fail-closed recovery
        // and the candidate normally still resolves through the sweep on the very next lines - a Warn here
        // would cry wolf on a working path. The COUNT of these lines against the count of `synth geometry
        // (proximity)` lines is the measurement surface if the balance ever needs re-reading.
        private static void LogSoiEntryFastPathRejected(
            double soiEntryUT, double departureUT, double distanceAtSoiEntry, CelestialBody targetBody)
        {
            var ic = CultureInfo.InvariantCulture;
            double soi = targetBody != null ? targetBody.sphereOfInfluence : double.NaN;
            ParsekLog.Verbose("ReaimSeam",
                $"soi-entry fastpath rejected: soiUT={soiEntryUT.ToString("R", ic)} dep={departureUT.ToString("R", ic)} " +
                $"dist={(double.IsNaN(distanceAtSoiEntry) ? "NaN" : distanceAtSoiEntry.ToString("F0", ic))}m " +
                $"soi={(double.IsNaN(soi) ? "NaN" : soi.ToString("F0", ic))}m " +
                $"target={(targetBody != null ? targetBody.bodyName : "<null>")} " +
                $"afterDeparture={(soiEntryUT > departureUT ? "yes" : "no")} - proximity fallback");
        }

        // Diagnostic: one-shot Verbose line on the tilt-correction decision (plan 3.3). state is
        // fired|noop|declined; reason names the fail-closed branch on a decline. Grep `tilt-correction`.
        private static void LogTiltCorrection(
            double incBefore, double bound, double targetInc, double incAch, double incAfter,
            string state, string reason)
        {
            var ic = CultureInfo.InvariantCulture;
            ParsekLog.Verbose("ReaimSeam",
                $"tilt-correction inc-before={incBefore.ToString("F4", ic)} bound={bound.ToString("F4", ic)} " +
                $"targetInc={targetInc.ToString("F4", ic)} " +
                $"incAch={(double.IsNaN(incAch) ? "NaN" : incAch.ToString("F4", ic))} " +
                $"inc-after={(double.IsNaN(incAfter) ? "NaN" : incAfter.ToString("F4", ic))} " +
                $"state={state} reason={reason}");
        }

        // Diagnostic: log the synthesized transfer's geometry against the bodies/points it connects.
        // xfer-vs-{depart} and xfer-vs-target@arrival are ~0 BY CONSTRUCTION on BOTH paths (the Lambert
        // connects r1->r2 exactly): for the DIRECT path the departure anchor r1 is the launch body's center
        // (xfer-vs-launch@depart), for the PARKING-OVERRIDE path r1 is the caller-supplied park-end
        // (xfer-vs-parkEnd@depart). These two lines are a FRAME-CONSISTENCY sanity canary - they catch a
        // dropped/extra .xzy swizzle (which would make the round-trip miss), NOT a mis-aimed r1: r1 is
        // whatever the caller passed, so the line cannot detect that the WRONG r1 was chosen. The ACTUAL
        // departure-seam geometric proof (that r1 == the rendered park-end, evaluated at RecordedDepartureUT
        // rather than departureUT) lives in the in-game r1==park-end gate (ReaimEndToEndInGameTest) + the
        // pure DecideDepartureAnchor eval-UT unit test, not here. xfer-vs-target@soi must be <= the target
        // SOI - and that inequality is the WHOLE cross-path contract (REAIM-SYNTH-GEOMETRY-SOI-CHECK,
        // settled 2026-08-19): on the (patched-conic) path soiEntryUT is stock's boundary crossing, so the
        // check reads the SOI radius itself; on the (proximity) path it is the first coarse within-SOI
        // sample, so the check reads anywhere in [0, SOI) - 0 m when the sample degenerated to arrivalUT
        // (the measured Eeloo case), 0.844 SOI at Jool. The two variants are NOT comparable with each
        // other, and lane specs must not arm the proximity reading as a boundary measurement (V13A
        // deliberately pins only the `(SOI=...)` constant). All positions are parent-relative in the
        // orbit API's native frame. Verbose, one-shot per window resolve (the resolver caches the window).
        private static void LogSynthGeometry(
            Orbit transfer, CelestialBody launchBody, CelestialBody targetBody,
            double departureUT, double arrivalUT, double soiEntryUT, string path,
            bool hasDepartureOverride, Vector3d departureOverridePosUnswizzled)
        {
            var ic = CultureInfo.InvariantCulture;
            // departureOverridePosUnswizzled is .xzy-unswizzled (the Lambert frame); the transfer position
            // is in the orbit API's native (swizzled) frame, so re-swizzle the override (.xzy is its own
            // inverse) before differencing - matching how r1.xzy was fed to UpdateFromStateVectors.
            double depMiss = hasDepartureOverride
                ? (transfer.getRelativePositionAtUT(departureUT) - departureOverridePosUnswizzled.xzy).magnitude
                : (transfer.getRelativePositionAtUT(departureUT)
                    - launchBody.orbit.getRelativePositionAtUT(departureUT)).magnitude;
            string depAnchorLabel = hasDepartureOverride ? "parkEnd" : launchBody.bodyName;
            double arrMiss = (transfer.getRelativePositionAtUT(arrivalUT)
                - targetBody.orbit.getRelativePositionAtUT(arrivalUT)).magnitude;
            // SAME computation the fast-path validation runs (TargetDistanceAtUT), deliberately shared: this
            // diagnostic's stated contract is "xfer-vs-target@soi must be <= the target SOI", and the
            // validation is that contract turned into a guard. Two copies could drift apart and let the
            // diagnostic vouch for an instant the guard rejects.
            double soiMiss = TargetDistanceAtUT(transfer, targetBody, soiEntryUT);
            double inc = transfer.inclination;
            double bound = InclinationBoundDegrees(launchBody.orbit.inclination, targetBody.orbit.inclination);
            ParsekLog.Verbose("ReaimSeam",
                $"synth geometry ({path}): departUT={departureUT.ToString("F0", ic)} " +
                $"arrivalUT={arrivalUT.ToString("F0", ic)} soiEntryUT={soiEntryUT.ToString("F0", ic)} " +
                $"sma={transfer.semiMajorAxis.ToString("R", ic)} ecc={transfer.eccentricity.ToString("F4", ic)} " +
                $"inc={inc.ToString("F4", ic)} bound={bound.ToString("F4", ic)} | " +
                $"xfer-vs-{depAnchorLabel}@depart={depMiss.ToString("F0", ic)}m (~0) | " +
                $"xfer-vs-{targetBody.bodyName}@arrival={arrMiss.ToString("F0", ic)}m (~0) | " +
                $"xfer-vs-{targetBody.bodyName}@soi={(double.IsNaN(soiMiss) ? "NaN" : soiMiss.ToString("F0", ic))}m " +
                $"(SOI={targetBody.sphereOfInfluence.ToString("F0", ic)})");
        }

        /// <summary>The first of the proximity sweep's samples inside the target's SOI on a conic the
        /// departure turn re-solved, NaN when none is.</summary>
        internal static double FirstSampleInTargetSoi(
            Orbit transfer, CelestialBody target, double departureUT, double arrivalUT)
            => TryFindTargetEncounterByProximity(transfer, target, departureUT, arrivalUT, out double ut)
                ? ut : double.NaN;

        // Direct geometric encounter check: samples the heliocentric transfer's distance to the target
        // over [departureUT, arrivalUT] (both positions parent-relative, .xzy-unswizzled to a consistent
        // frame) and returns true with the first within-SOI UT when the closest approach falls inside the
        // target's sphere of influence. The Lambert solve aims the transfer at the target's position at
        // arrivalUT, so a converged solution always passes near arrivalUT; this bypasses
        // PatchedConics.CalculatePatch masking the target behind the launch body's SOI.
        //
        // The returned soiEntryUT is the first within-SOI SAMPLE, not the sphere-boundary crossing: the
        // true crossing is up to (arrivalUT - departureUT)/96 earlier, and when only the final sample
        // (i == samples, t == arrivalUT) is inside, soiEntryUT == arrivalUT exactly - the conic sits at
        // the target's CENTRE there (the measured Eeloo case, @soi = 0 m in the geometry line). That is
        // the contract, not a defect (REAIM-SYNTH-GEOMETRY-SOI-CHECK, settled 2026-08-19): boundary
        // refinement is the consumer's job (ReaimPlaybackResolver.RefineSoiEntryUT bisects before the S4
        // restitch reads the entry bearing) - read the soiEntryUT remarks on TrySynthesizeTransfer
        // before "fixing" this to bisect at source (two armed lanes pin the emitted value).
        private static bool TryFindTargetEncounterByProximity(
            Orbit transfer, CelestialBody target, double departureUT, double arrivalUT, out double soiEntryUT)
        {
            soiEntryUT = double.NaN;
            if (transfer == null || target == null || target.orbit == null)
                return false;
            double soi = target.sphereOfInfluence;
            if (double.IsNaN(soi) || soi <= 0.0 || arrivalUT <= departureUT)
                return false;

            const int samples = 96;
            double span = arrivalUT - departureUT;
            // From the mean motion, by which stock places an orbit (decompiled Orbit.getRelativePositionAtT).
            double topSpeed = ClosestSample.TopSpeed(transfer.semiMajorAxis, transfer.eccentricity, transfer.meanMotion)
                + ClosestSample.TopSpeed(target.orbit.semiMajorAxis, target.orbit.eccentricity, target.orbit.meanMotion);
            soiEntryUT = ClosestSample.FirstInside(
                t => (transfer.getRelativePositionAtUT(t).xzy - target.orbit.getRelativePositionAtUT(t).xzy).magnitude,
                topSpeed, soi, departureUT, span, samples);
            return !double.IsNaN(soiEntryUT);
        }
    }
}
