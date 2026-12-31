using System;
using System.Collections.Generic;
using System.Globalization;

namespace Parsek.TestCommands
{
    /// <summary>
    /// Pure half of the automation-only <c>SetVesselOrbit</c> verb: move a NON-active orbiting
    /// vessel off its orbit on rails, and put it back. A lane that needs a station moved off the
    /// orbit a route or a looped mission recorded (the station hold of todo
    /// LOOPED-DOCK-LIVE-STATION step 6 and 7, lane LSD-5) moves it here instead of burning an
    /// engine on it (todo LSD5-SEPRATRON-NO-PUSH: the Sepratron push never moved the station).
    /// <para><b>Grammar.</b> <c>cmd=SetVesselOrbit pid=&lt;persistentId&gt; op=shift
    /// [dSma=&lt;m&gt;] [dInc=&lt;deg&gt;]</c> | <c>op=phase dDeg=&lt;deg&gt;</c> |
    /// <c>op=restore</c>, in FLIGHT. <c>op=phase</c> keeps the orbit itself (every element but
    /// the mean anomaly) and moves the vessel <c>dDeg</c> degrees of mean anomaly along it, ahead
    /// for a positive value (0 &lt; |dDeg| &lt;= <see cref="MaxAbsDDegDegrees"/>): the vessel
    /// passes every point of its orbit <c>dDeg / 360</c> of a period earlier, the out-of-step
    /// station of lock plan step 3 (lane LSD-7). <c>op=shift</c>
    /// keeps the vessel's eccentricity, longitude of the ascending node, argument of periapsis and
    /// its mean anomaly at the current UT, and adds <c>dSma</c> metres to the semi-major axis and
    /// <c>dInc</c> degrees to the inclination (at least one non-zero; |dSma| at most
    /// <see cref="MaxAbsDSmaMeters"/>, |dInc| at most <see cref="MaxAbsDIncDegrees"/>). The first
    /// shift or phase move of a pid remembers the orbit it had; <c>op=restore</c> sets that orbit back (its
    /// own elements and epoch, so the vessel is where it would have been had it never moved) and
    /// forgets it. The memory lives on the seam addon for the process (scene changes and loads
    /// included), so a restore after a load of an earlier save still sets the remembered orbit.</para>
    /// <para><c>op=lift alt=&lt;m&gt;</c> is the other half of a teleport mod: a vessel that
    /// STANDS on the ground (landed, splashed, prelaunch), not the active one, goes onto a
    /// circular equatorial orbit <c>alt</c> metres above the surface (above 0, at most
    /// <see cref="MaxLiftAltMeters"/>), at the same clear height a shift needs. It is not
    /// remembered, so <c>op=restore</c> does not undo it (todo
    /// UNFOCUSED-SHIP-MOVED-KEEPS-ITS-OLD-ORBIT, lane PRB-2).</para>
    /// <para><b>Target.</b> A live vessel that is not a Parsek ghost map vessel, not the active
    /// vessel, and ORBITING (a landed, splashed or prelaunch vessel and any other situation are
    /// refused; op=lift takes only the landed ones). The new orbit must stay a closed orbit of the same body with its periapsis at
    /// least <see cref="PeriapsisClearanceMeters"/> above the atmosphere top (or the surface)
    /// and its apoapsis inside the sphere of influence.</para>
    /// <para><b>How.</b> Stock's own Set Orbit path (<c>FlightGlobals.SetShipOrbit</c>,
    /// decompiled: <c>PrepForOrbitSet</c> packs the vessels in physics with
    /// <c>Vessel.GoOnRails</c>, <c>Orbit.SetOrbit(inc, e, sma, lan, argPe, mEp, t, body)</c>,
    /// <c>PostOrbitSet</c> calls <c>OrbitDriver.updateFromParameters</c> and
    /// <c>OrbitPhysicsManager.HoldVesselUnpack(10)</c>) applied to the target instead of the
    /// active vessel: a loaded target in physics is packed first, nothing else is touched, and the
    /// floating origin stays (the active vessel does not move).</para>
    /// <para><b>Answer.</b> SINGLE-PHASE: OK <c>op= pid= vessel= body= ut= sma= inc= ecc= pe= ap=
    /// posDelta= settleUT=</c> (<c>pe</c> / <c>ap</c> altitudes above the surface, <c>posDelta</c>
    /// the metres the vessel moved at this UT). Line <c>setvesselorbit applied:</c>; a refusal
    /// logs <c>setvesselorbit rejected reason=</c>.</para>
    /// </summary>
    internal static class TestCommandSetVesselOrbit
    {
        internal const string Verb = "SetVesselOrbit";
        internal const string PidKey = "pid";
        internal const string OpKey = "op";
        internal const string DSmaKey = "dSma";
        internal const string DIncKey = "dInc";
        internal const string DDegKey = "dDeg";
        internal const string AltKey = "alt";
        internal const string ShiftOp = "shift";
        internal const string RestoreOp = "restore";
        internal const string PhaseOp = "phase";
        internal const string LiftOp = "lift";

        internal const double MaxAbsDSmaMeters = 1000000.0;
        internal const double MaxAbsDIncDegrees = 90.0;
        internal const double MaxAbsDDegDegrees = 180.0;
        internal const double MaxLiftAltMeters = 10000000.0;

        /// <summary>Metres the new periapsis must clear the atmosphere top (or the surface of an
        /// airless body) by: a station is never sent into the air or the ground.</summary>
        internal const double PeriapsisClearanceMeters = 1000.0;

        /// <summary>Seconds after the move a lane waits before it reads the vessel again: stock
        /// holds every vessel packed for 10 fixed updates after an orbit set.</summary>
        internal const double SettleSeconds = 2.0;

        /// <summary>Fixed updates the unpack is held after the move (stock PostOrbitSet's 10).</summary>
        internal const int UnpackHoldFixedUpdates = 10;

        internal const string PidArgMissingReason = "setvesselorbit-pid-arg-missing";
        internal const string PidArgInvalidReason = "setvesselorbit-pid-arg-invalid";
        internal const string OpArgMissingReason = "setvesselorbit-op-arg-missing";
        internal const string OpArgInvalidReason = "setvesselorbit-op-arg-invalid";
        internal const string DSmaArgInvalidReason = "setvesselorbit-dsma-arg-invalid";
        internal const string DIncArgInvalidReason = "setvesselorbit-dinc-arg-invalid";
        internal const string ShiftArgMissingReason = "setvesselorbit-shift-arg-missing";
        internal const string VesselNotFoundReason = "setvesselorbit-vessel-not-found";
        internal const string VesselIsActiveReason = "setvesselorbit-vessel-is-active";
        internal const string VesselLandedReason = "setvesselorbit-vessel-landed";
        internal const string VesselNotOrbitingReason = "setvesselorbit-vessel-not-orbiting";
        internal const string PeriapsisTooLowReason = "setvesselorbit-periapsis-too-low";
        internal const string ApoapsisPastSoiReason = "setvesselorbit-apoapsis-past-soi";
        internal const string InclinationOutOfRangeReason = "setvesselorbit-inclination-out-of-range";
        internal const string NoSavedOrbitReason = "setvesselorbit-no-saved-orbit";
        internal const string RestoreBodyChangedReason = "setvesselorbit-restore-body-changed";
        internal const string PackFailedReason = "setvesselorbit-pack-failed";
        internal const string DDegArgInvalidReason = "setvesselorbit-ddeg-arg-invalid";
        internal const string PhaseArgMissingReason = "setvesselorbit-phase-arg-missing";
        internal const string AltArgMissingReason = "setvesselorbit-alt-arg-missing";
        internal const string AltArgInvalidReason = "setvesselorbit-alt-arg-invalid";
        internal const string VesselNotLandedReason = "setvesselorbit-vessel-not-landed";

        // Literal, in order: hlib's SETVESSELORBIT_REASONS mirrors this array
        // (SetVesselOrbitSourceSyncTests).
        internal static readonly string[] Reasons =
        {
            "setvesselorbit-pid-arg-missing", "setvesselorbit-pid-arg-invalid",
            "setvesselorbit-op-arg-missing", "setvesselorbit-op-arg-invalid",
            "setvesselorbit-dsma-arg-invalid", "setvesselorbit-dinc-arg-invalid",
            "setvesselorbit-shift-arg-missing", "setvesselorbit-vessel-not-found",
            "setvesselorbit-vessel-is-active", "setvesselorbit-vessel-landed",
            "setvesselorbit-vessel-not-orbiting", "setvesselorbit-periapsis-too-low",
            "setvesselorbit-apoapsis-past-soi", "setvesselorbit-inclination-out-of-range",
            "setvesselorbit-no-saved-orbit", "setvesselorbit-restore-body-changed",
            "setvesselorbit-pack-failed", "setvesselorbit-ddeg-arg-invalid",
            "setvesselorbit-phase-arg-missing", "setvesselorbit-alt-arg-missing",
            "setvesselorbit-alt-arg-invalid", "setvesselorbit-vessel-not-landed",
        };

        /// <summary>The live vessel situation as the target check reads it.</summary>
        internal enum TargetSituation
        {
            Orbiting = 0,
            Grounded, // LANDED, SPLASHED or PRELAUNCH
            Other,    // FLYING, SUB_ORBITAL, ESCAPING, DOCKED
        }

        /// <summary>One live vessel the target lookup considers (ghost map vessels are left
        /// out by the caller).</summary>
        internal struct Candidate
        {
            public uint Pid;
            public TargetSituation Situation;
        }

        /// <summary>Kepler elements in KSP's native units: inclination, LAN and argument of
        /// periapsis in degrees, mean anomaly at epoch in radians, epoch in UT seconds.</summary>
        internal struct OrbitElements
        {
            public double Inclination;
            public double Eccentricity;
            public double SemiMajorAxis;
            public double Lan;
            public double ArgumentOfPeriapsis;
            public double MeanAnomalyAtEpoch;
            public double Epoch;
            public string BodyName;
        }

        /// <summary>The body limits a new orbit is checked against.</summary>
        internal struct BodyLimits
        {
            public double Radius;
            public double AtmosphereDepth; // 0 for an airless body
            public double SphereOfInfluence;
        }

        /// <summary>Parses the args; returns null on success or the refusal reason. A missing
        /// <c>dSma</c> / <c>dInc</c> is 0; op=shift reads only those two, op=phase only
        /// <c>dDeg</c> (required, non-zero), op=restore none.</summary>
        internal static string ParseArgs(string rawPid, string rawOp, string rawDSma, string rawDInc,
            out uint pid, out string op, out double dSma, out double dInc)
            => ParseArgs(rawPid, rawOp, rawDSma, rawDInc, null, null,
                out pid, out op, out dSma, out dInc, out _, out _);

        /// <summary>The full parse, with op=phase's <c>dDeg</c> and op=lift's <c>alt</c>; null on
        /// success or the refusal reason.</summary>
        internal static string ParseArgs(string rawPid, string rawOp, string rawDSma, string rawDInc,
            string rawDDeg, string rawAlt, out uint pid, out string op, out double dSma, out double dInc,
            out double dDeg, out double alt)
        {
            pid = 0u;
            op = null;
            dSma = 0.0;
            dInc = 0.0;
            dDeg = 0.0;
            alt = 0.0;
            if (string.IsNullOrEmpty(rawPid)) return PidArgMissingReason;
            if (!uint.TryParse(rawPid, NumberStyles.None, CultureInfo.InvariantCulture, out uint p) || p == 0u)
                return PidArgInvalidReason;
            if (string.IsNullOrEmpty(rawOp)) return OpArgMissingReason;
            if (!string.Equals(rawOp, ShiftOp, StringComparison.Ordinal)
                && !string.Equals(rawOp, RestoreOp, StringComparison.Ordinal)
                && !string.Equals(rawOp, PhaseOp, StringComparison.Ordinal)
                && !string.Equals(rawOp, LiftOp, StringComparison.Ordinal))
                return OpArgInvalidReason;
            if (string.Equals(rawOp, ShiftOp, StringComparison.Ordinal))
            {
                if (!TryParseDelta(rawDSma, MaxAbsDSmaMeters, out double s)) return DSmaArgInvalidReason;
                if (!TryParseDelta(rawDInc, MaxAbsDIncDegrees, out double i)) return DIncArgInvalidReason;
                if (s == 0.0 && i == 0.0) return ShiftArgMissingReason;
                dSma = s;
                dInc = i;
            }
            else if (string.Equals(rawOp, PhaseOp, StringComparison.Ordinal))
            {
                if (!TryParseDelta(rawDDeg, MaxAbsDDegDegrees, out double d)) return DDegArgInvalidReason;
                if (d == 0.0) return PhaseArgMissingReason;
                dDeg = d;
            }
            else if (string.Equals(rawOp, LiftOp, StringComparison.Ordinal))
            {
                if (string.IsNullOrEmpty(rawAlt)) return AltArgMissingReason;
                if (!TryParseDelta(rawAlt, MaxLiftAltMeters, out double a) || a <= 0.0) return AltArgInvalidReason;
                alt = a;
            }
            pid = p;
            op = rawOp;
            return null;
        }

        private static bool TryParseDelta(string raw, double maxAbs, out double value)
        {
            value = 0.0;
            if (string.IsNullOrEmpty(raw)) return true;
            if (!double.TryParse(raw, NumberStyles.Float, CultureInfo.InvariantCulture, out double v)
                || double.IsNaN(v) || double.IsInfinity(v) || Math.Abs(v) > maxAbs)
                return false;
            value = v;
            return true;
        }

        /// <summary>
        /// Picks the vessel of <paramref name="pid"/> among <paramref name="candidates"/>.
        /// Returns null with its index, or the refusal reason: not found, the active vessel,
        /// on the ground, not orbiting; for op=lift (<paramref name="wantGrounded"/>) not on the
        /// ground instead of the last two.
        /// </summary>
        internal static string PickTarget(IReadOnlyList<Candidate> candidates, uint pid, uint activePid,
            out int index, bool wantGrounded = false)
        {
            index = -1;
            for (int i = 0; candidates != null && i < candidates.Count; i++)
            {
                if (candidates[i].Pid != pid) continue;
                index = i;
                break;
            }
            if (index < 0) return VesselNotFoundReason;
            if (pid == activePid) return VesselIsActiveReason;
            if (wantGrounded)
                return candidates[index].Situation == TargetSituation.Grounded ? null : VesselNotLandedReason;
            if (candidates[index].Situation == TargetSituation.Grounded) return VesselLandedReason;
            if (candidates[index].Situation != TargetSituation.Orbiting) return VesselNotOrbitingReason;
            return null;
        }

        /// <summary>
        /// The shifted orbit: <paramref name="now"/>'s elements re-based to <paramref name="ut"/>
        /// (epoch <paramref name="ut"/>, mean anomaly <paramref name="meanAnomalyAtUt"/>) with
        /// <paramref name="dSma"/> metres on the semi-major axis and <paramref name="dInc"/>
        /// degrees on the inclination. Returns null with the new elements, or the refusal reason.
        /// </summary>
        internal static string ComputeShift(in OrbitElements now, double meanAnomalyAtUt, double ut,
            double dSma, double dInc, in BodyLimits limits, out OrbitElements shifted)
        {
            shifted = now;
            shifted.Epoch = ut;
            shifted.MeanAnomalyAtEpoch = meanAnomalyAtUt;
            shifted.SemiMajorAxis = now.SemiMajorAxis + dSma;
            shifted.Inclination = now.Inclination + dInc;
            if (shifted.Inclination < 0.0 || shifted.Inclination > 180.0)
                return InclinationOutOfRangeReason;
            string reason = CheckOrbitFits(shifted, limits);
            return reason;
        }

        /// <summary>
        /// The phase move: <paramref name="now"/>'s orbit re-based to <paramref name="ut"/>
        /// (epoch <paramref name="ut"/>) with its mean anomaly at that UT moved
        /// <paramref name="dDeg"/> degrees ahead (behind for a negative value), wrapped to
        /// [0, 2 pi). Every other element is kept, so the orbit is the same and only where the
        /// vessel is on it changes. Returns null with the new elements, or the refusal reason of
        /// <see cref="CheckOrbitFits"/>.
        /// </summary>
        internal static string ComputePhase(in OrbitElements now, double meanAnomalyAtUt, double ut,
            double dDeg, in BodyLimits limits, out OrbitElements moved)
        {
            moved = now;
            moved.Epoch = ut;
            double m = meanAnomalyAtUt + dDeg * Math.PI / 180.0;
            double twoPi = 2.0 * Math.PI;
            m %= twoPi;
            if (m < 0.0) m += twoPi;
            moved.MeanAnomalyAtEpoch = m;
            return CheckOrbitFits(moved, limits);
        }

        /// <summary>
        /// The lift: a circular equatorial orbit <paramref name="alt"/> metres above the surface of
        /// <paramref name="bodyName"/>, the vessel at its start at <paramref name="ut"/>. Returns
        /// null with the elements, or the refusal reason of <see cref="CheckOrbitFits"/>.
        /// </summary>
        internal static string ComputeLift(string bodyName, double ut, double alt, in BodyLimits limits,
            out OrbitElements lifted)
        {
            lifted = new OrbitElements
            {
                SemiMajorAxis = limits.Radius + alt,
                Epoch = ut,
                BodyName = bodyName,
            };
            return CheckOrbitFits(lifted, limits);
        }

        /// <summary>Seconds a phase move of <paramref name="dDeg"/> degrees puts the vessel
        /// ahead on an orbit of <paramref name="periodSeconds"/>: dDeg / 360 of a period
        /// (negative for a move behind; 0 for a non-finite or non-positive period).</summary>
        internal static double PhaseAheadSeconds(double dDeg, double periodSeconds)
        {
            if (double.IsNaN(periodSeconds) || double.IsInfinity(periodSeconds) || periodSeconds <= 0.0)
                return 0.0;
            return dDeg / 360.0 * periodSeconds;
        }

        /// <summary>Null when <paramref name="e"/> is a closed orbit of its body with its
        /// periapsis clear of the atmosphere (or surface) and its apoapsis inside the sphere of
        /// influence; otherwise the refusal reason.</summary>
        internal static string CheckOrbitFits(in OrbitElements e, in BodyLimits limits)
        {
            if (!(e.SemiMajorAxis > 0.0) || !(e.Eccentricity >= 0.0) || !(e.Eccentricity < 1.0))
                return PeriapsisTooLowReason;
            double pe = e.SemiMajorAxis * (1.0 - e.Eccentricity);
            double ap = e.SemiMajorAxis * (1.0 + e.Eccentricity);
            double floor = limits.Radius + Math.Max(0.0, limits.AtmosphereDepth) + PeriapsisClearanceMeters;
            if (pe < floor) return PeriapsisTooLowReason;
            if (limits.SphereOfInfluence > 0.0 && ap >= limits.SphereOfInfluence) return ApoapsisPastSoiReason;
            return null;
        }

        /// <summary>Null when the remembered orbit of a restore can be set; otherwise the
        /// refusal reason (nothing remembered, or the vessel now orbits another body).</summary>
        internal static string CheckRestore(bool haveSaved, in OrbitElements saved, string currentBody)
        {
            if (!haveSaved) return NoSavedOrbitReason;
            if (!string.Equals(saved.BodyName, currentBody, StringComparison.Ordinal))
                return RestoreBodyChangedReason;
            return null;
        }

        /// <summary>The grep-stable success line; <c>dDeg=</c> and <c>ahead=</c> (the seconds a
        /// phase move put the vessel ahead, <see cref="PhaseAheadSeconds"/>) close it, 0 for the
        /// other ops.</summary>
        internal static string FormatAppliedLine(string op, uint pid, string vesselName, string body,
            double ut, bool loaded, bool packedBefore, double dSma, double dInc,
            in OrbitElements before, in OrbitElements after, double bodyRadius, double posDelta,
            string memory, double dDeg = 0.0, double aheadSeconds = 0.0)
        {
            CultureInfo ic = CultureInfo.InvariantCulture;
            return "setvesselorbit applied: op=" + (op ?? string.Empty)
                + " pid=" + pid.ToString(ic)
                + " vessel='" + (vesselName ?? string.Empty) + "'"
                + " body=" + (body ?? string.Empty)
                + " ut=" + ut.ToString("F1", ic)
                + " loaded=" + (loaded ? "true" : "false")
                + " packedBefore=" + (packedBefore ? "true" : "false")
                + " dSma=" + dSma.ToString("F1", ic)
                + " dInc=" + dInc.ToString("F3", ic)
                + " smaBefore=" + before.SemiMajorAxis.ToString("F1", ic)
                + " smaAfter=" + after.SemiMajorAxis.ToString("F1", ic)
                + " incBefore=" + before.Inclination.ToString("F3", ic)
                + " incAfter=" + after.Inclination.ToString("F3", ic)
                + " ecc=" + after.Eccentricity.ToString("F6", ic)
                + " peAfter=" + PeriapsisAltitude(after, bodyRadius).ToString("F0", ic)
                + " apAfter=" + ApoapsisAltitude(after, bodyRadius).ToString("F0", ic)
                + " posDelta=" + posDelta.ToString("F1", ic)
                + " memory=" + (memory ?? string.Empty)
                + " dDeg=" + dDeg.ToString("F3", ic)
                + " ahead=" + aheadSeconds.ToString("F2", ic) + "s";
        }

        /// <summary>The OK payload.</summary>
        internal static List<KeyValuePair<string, string>> BuildOkPayload(string op, uint pid,
            string vesselName, string body, double ut, in OrbitElements after, double bodyRadius,
            double posDelta)
        {
            CultureInfo ic = CultureInfo.InvariantCulture;
            return new List<KeyValuePair<string, string>>
            {
                new KeyValuePair<string, string>("op", op ?? string.Empty),
                new KeyValuePair<string, string>("pid", pid.ToString(ic)),
                new KeyValuePair<string, string>("vessel", vesselName ?? string.Empty),
                new KeyValuePair<string, string>("body", body ?? string.Empty),
                new KeyValuePair<string, string>("ut", ut.ToString("F1", ic)),
                new KeyValuePair<string, string>("sma", after.SemiMajorAxis.ToString("F1", ic)),
                new KeyValuePair<string, string>("inc", after.Inclination.ToString("F3", ic)),
                new KeyValuePair<string, string>("ecc", after.Eccentricity.ToString("F6", ic)),
                new KeyValuePair<string, string>("pe", PeriapsisAltitude(after, bodyRadius).ToString("F0", ic)),
                new KeyValuePair<string, string>("ap", ApoapsisAltitude(after, bodyRadius).ToString("F0", ic)),
                new KeyValuePair<string, string>("posDelta", posDelta.ToString("F1", ic)),
                new KeyValuePair<string, string>("settleUT", (ut + SettleSeconds).ToString("F1", ic)),
            };
        }

        internal static double PeriapsisAltitude(in OrbitElements e, double bodyRadius)
            => e.SemiMajorAxis * (1.0 - e.Eccentricity) - bodyRadius;

        internal static double ApoapsisAltitude(in OrbitElements e, double bodyRadius)
            => e.SemiMajorAxis * (1.0 + e.Eccentricity) - bodyRadius;
    }

    /// <summary>
    /// The orbits <c>SetVesselOrbit op=shift</c> / <c>op=phase</c> moved vessels off, by pid:
    /// the first move remembers, later shifts keep the first, <c>op=restore</c> takes it back out. Held by the
    /// seam addon (one instance for the process). Pure.
    /// </summary>
    internal sealed class SetVesselOrbitMemory
    {
        private readonly Dictionary<uint, TestCommandSetVesselOrbit.OrbitElements> saved =
            new Dictionary<uint, TestCommandSetVesselOrbit.OrbitElements>();

        internal int Count => saved.Count;

        /// <summary>Remembers <paramref name="original"/> for <paramref name="pid"/> unless an
        /// orbit is already remembered. Returns "new" or "kept".</summary>
        internal string RememberFirst(uint pid, in TestCommandSetVesselOrbit.OrbitElements original)
        {
            if (saved.ContainsKey(pid)) return "kept";
            saved[pid] = original;
            return "new";
        }

        internal bool TryPeek(uint pid, out TestCommandSetVesselOrbit.OrbitElements original)
            => saved.TryGetValue(pid, out original);

        internal bool Forget(uint pid) => saved.Remove(pid);
    }
}
