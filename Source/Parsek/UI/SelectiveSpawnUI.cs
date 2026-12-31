using System.Collections.Generic;
using System.Globalization;
using UnityEngine;

namespace Parsek
{
    /// <summary>
    /// A ghost craft drawn near the player: one row of the Real Spawn Control window.
    /// Built by the proximity scan (<c>ParsekFlightSpawnHost.CollectNearbySpawnCandidates</c>).
    /// The recording that is drawn is often not the one at whose end the craft becomes real: a
    /// station that later flights use is a ghost until the last of them ends.
    /// </summary>
    internal struct NearbySpawnCandidate
    {
        public int recordingIndex;     // the recording whose end makes the craft real
        public string vesselName;
        public double endUT;           // when the craft becomes real
        public double distance;
        public double relativeSpeed;   // m/s; double.PositiveInfinity when no valid second sample yet
        public string recordingId;
        public string drawnKey;        // the ghost beside the player (a recording's id, or a stand-in's key)
        public int drawnRecordingIndex; // the recording that ghost plays
        public Vector3d relativeVelocity; // world velocity of the ghost against the player (zero when unmeasured)
        public NeverRealReason neverReal; // why it never becomes real (None = it does); then endUT means nothing
        public bool willDepart;        // ghost will leave current orbit before EndUT
        public double departureUT;     // UT when ghost departs (0 if !willDepart)
        public DepartureKind departureKind; // where it goes when it leaves (None if !willDepart)
        public string destination;     // the body named by departureKind (null if !willDepart)
        public MoveRefusal moveRefusal; // why a Leaves / Ready Warp cannot move the player's group (None = it can)
        public string moveRefusalDetail; // the gate's numeric detail, for the log
    }

    /// <summary>
    /// Where a departing ghost goes when it leaves its current orbit. Player wording comes
    /// from <see cref="SelectiveSpawnUI.FormatDepartureDestination"/>, never from the enum
    /// name.
    /// </summary>
    internal enum DepartureKind
    {
        /// <summary>Not departing.</summary>
        None,
        /// <summary>Into another body's sphere of influence; destination names that body.</summary>
        OtherBody,
        /// <summary>A different orbit around the same body; destination names that body.</summary>
        NewOrbit,
        /// <summary>Down to land or splash down on the body it orbits now.</summary>
        Landing,
        /// <summary>Down to be destroyed on the body it orbits now.</summary>
        Crash
    }

    /// <summary>
    /// Result of departure analysis for a ghost craft.
    /// Indicates whether the ghost will leave its current orbit before recording ends.
    /// </summary>
    internal struct DepartureInfo
    {
        public bool willDepart;
        public double departureUT;     // endUT of the current orbit segment (0 if !willDepart)
        public DepartureKind kind;     // None when !willDepart
        public string destination;     // the body the kind refers to; null when unknown
    }

    /// <summary>
    /// Pure static methods for the Real Spawn Control UI: determining which nearby
    /// ghost craft can be warped to for real-vessel interaction, and formatting UI text.
    ///
    /// The player approaches a ghost vessel and opens the Real Spawn Control window
    /// to fast-forward to the moment the ghost becomes a real craft. The window lists
    /// all nearby ghost craft sorted by distance, with per-craft warp buttons.
    /// </summary>
    internal static class SelectiveSpawnUI
    {
        private static readonly CultureInfo IC = CultureInfo.InvariantCulture;

        /// <summary>
        /// Test hook: delegates to ParsekTimeFormat.KerbinTimeOverrideForTesting.
        /// Kept for backward compatibility with existing tests.
        /// </summary>
        internal static bool? KerbinTimeOverrideForTesting
        {
            get => ParsekTimeFormat.KerbinTimeOverrideForTesting;
            set => ParsekTimeFormat.KerbinTimeOverrideForTesting = value;
        }

        /// <summary>
        /// Pure: derive the relative speed (m/s) between active vessel and ghost from two
        /// position samples taken `dt` seconds apart. Frame-agnostic: any uniform shift
        /// (floating-origin, krakensbane) cancels in the per-sample relative vector.
        /// Returns +infinity when dt is outside [minDt, maxDt] - the sample is either
        /// jitter-dominated (too short) or stale (time warp / scene change).
        /// </summary>
        internal static double ComputeRelativeSpeed(
            Vector3d activePos, Vector3d ghostPos,
            Vector3d prevActivePos, Vector3d prevGhostPos,
            float dt, float minDt, float maxDt)
        {
            if (dt < minDt || dt > maxDt)
                return double.PositiveInfinity;
            Vector3d nowRel = activePos - ghostPos;
            Vector3d prevRel = prevActivePos - prevGhostPos;
            return (nowRel - prevRel).magnitude / dt;
        }

        /// <summary>
        /// Pure: the moment a candidate's Warp acts on. A craft that leaves its orbit before
        /// it would spawn is warped to its departure (<c>departureUT</c>; it does not spawn
        /// here); any other craft to its spawn (<c>endUT</c>). The window's time cells and
        /// its Spawns sort read this same value, so a row sorts where its button goes. A craft
        /// that never becomes real has no such moment: +infinity, after every other row.
        /// </summary>
        internal static double EffectiveWarpUT(NearbySpawnCandidate c)
        {
            if (c.neverReal != NeverRealReason.None)
                return double.PositiveInfinity;
            return c.willDepart ? c.departureUT : c.endUT;
        }

        /// <summary>
        /// Pure: find the candidate with the earliest effective UT in the future.
        /// For departing candidates, the effective UT is departureUT (when the ghost leaves).
        /// For non-departing candidates, the effective UT is endUT (when it spawns).
        /// Skips candidates whose distance exceeds proximityRadius or whose relative speed
        /// exceeds maxRelativeSpeed, and those that never become real - the list keeps them as
        /// greyed rows with their reason.
        /// Returns null if no candidates qualify.
        /// </summary>
        internal static NearbySpawnCandidate? FindNextSpawnCandidate(
            List<NearbySpawnCandidate> candidates, double currentUT,
            double proximityRadius, double maxRelativeSpeed)
        {
            if (candidates == null || candidates.Count == 0)
                return null;

            NearbySpawnCandidate? best = null;
            double bestUT = double.MaxValue;
            for (int i = 0; i < candidates.Count; i++)
            {
                var c = candidates[i];
                if (c.distance > proximityRadius)
                    continue;
                if (c.relativeSpeed > maxRelativeSpeed)
                    continue;
                // A Leaves or Ready row whose move is refused has a greyed Warp; skip it
                // (design 4.3).
                if (c.moveRefusal != MoveRefusal.None || c.neverReal != NeverRealReason.None)
                    continue;
                // The > currentUT filter also skips departing candidates whose departure is
                // already in the past.
                double effectiveUT = EffectiveWarpUT(c);
                if (effectiveUT > currentUT && effectiveUT < bestUT)
                {
                    best = c;
                    bestUT = effectiveUT;
                }
            }
            return best;
        }

        /// <summary>
        /// Pure: whether a ghost the proximity scan sampled belongs in the Real Spawn
        /// Control list, and so whether the main window shows the button (owner, 2026-12-31:
        /// within 200 m of any ghost and under 20 m/s). The Warp needs less of both; until then
        /// the row is greyed and says what is missing.
        /// </summary>
        internal static bool IsListedCandidate(
            double distance, double relativeSpeed,
            double listRadius, double maxListRelativeSpeed)
        {
            return distance <= listRadius && relativeSpeed <= maxListRelativeSpeed;
        }

        /// <summary>
        /// Pure: where a departing ghost goes, as the words that follow "leaves orbit"
        /// ("for Mun", "for a new orbit", "to land on Kerbin", "to come down on Kerbin").
        /// Empty for <see cref="DepartureKind.None"/>.
        /// </summary>
        internal static string FormatDepartureDestination(DepartureKind kind, string body)
        {
            bool hasBody = !string.IsNullOrEmpty(body);
            switch (kind)
            {
                case DepartureKind.OtherBody:
                    return hasBody ? "for " + body : "for another body";
                case DepartureKind.NewOrbit:
                    return "for a new orbit";
                case DepartureKind.Landing:
                    return hasBody ? "to land on " + body : "to land";
                case DepartureKind.Crash:
                    return hasBody ? "to come down on " + body : "to come down";
                default:
                    return string.Empty;
            }
        }

        /// <summary>
        /// Pure: format the one-shot proximity screen message for a newly discovered nearby
        /// ghost craft.
        /// </summary>
        internal static string FormatProximityNotification(NearbySpawnCandidate candidate, double currentUT)
        {
            if (candidate.willDepart)
                return string.Format(IC,
                    "Nearby craft: {0} (leaves orbit {1} in {2}). Open Real Spawn Control.",
                    candidate.vesselName,
                    FormatDepartureDestination(candidate.departureKind, candidate.destination),
                    ParsekTimeFormat.FormatDuration(candidate.departureUT - currentUT));

            return string.Format(IC,
                "Nearby craft: {0}. Open the Real Spawn Control window to fast forward and interact.",
                candidate.vesselName);
        }

        /// <summary>Pure: the craft is round another body or on the ground when it becomes real, so its Warp
        /// goes to just before it leaves. A burn to another orbit round the same body is no reason: the
        /// player is placed beside it on that orbit (owner, 2026-12-31).</summary>
        internal static bool LeavesBeforeItIsReal(DepartureInfo departure)
        {
            return departure.willDepart && departure.kind != DepartureKind.NewOrbit;
        }

        /// <summary>
        /// Pure: format the tooltip for the "Warp to Next Spawn" button. A craft that
        /// leaves its orbit before it would spawn is warped to just before it leaves, and
        /// the hover says it does not spawn here. When the jump loses other ships
        /// (<paramref name="losses"/>, <see cref="TimeJumpManager.BuildLossHover"/>), the hover
        /// is shorter and names them.
        /// </summary>
        internal static string FormatNextSpawnTooltip(
            NearbySpawnCandidate? candidate, double currentUT, string losses = null)
        {
            if (candidate == null)
                return "No craft here can be warped to right now; its row says why.";

            var c = candidate.Value;
            if (!string.IsNullOrEmpty(losses))
                return string.Format(IC,
                    c.willDepart
                        ? "Warps to just before {0} leaves, in {1}. {2}."
                        : "Warps to {0}'s spawn, in {1}. {2}.",
                    c.vesselName, ParsekTimeFormat.FormatDuration(EffectiveWarpUT(c) - currentUT), losses);
            if (c.willDepart)
            {
                double depDelta = c.departureUT - currentUT;
                return string.Format(IC,
                    "Warps to just before {0} leaves orbit in {1}; it does not spawn here.",
                    c.vesselName, ParsekTimeFormat.FormatDuration(depDelta));
            }

            double delta = c.endUT - currentUT;
            return string.Format(IC,
                "Warps to when {0} becomes real, in {1}.",
                c.vesselName, ParsekTimeFormat.FormatDuration(delta));
        }

        // ================================================================
        //  Departure Detection
        // ================================================================

        // Tolerances for OrbitsMatch - tight enough that any intentional maneuver
        // is detected, loose enough to handle float noise from re-captured orbits.
        internal const double SmaRelativeTolerance = 0.001;      // 0.1%
        internal const double EccAbsoluteTolerance = 0.0001;
        internal const double IncDegreeTolerance = 0.01;
        internal const double ArgPeDegreeTolerance = 1.0;
        internal const double EccThresholdForArgPe = 0.01;       // skip argPe below this

        /// <summary>
        /// Pure: compare two orbit segments for functional equivalence.
        /// Checks body, SMA, eccentricity, inclination, and argument of periapsis
        /// (argPe only for eccentric orbits where it is physically meaningful).
        /// LAN and mean anomaly are NOT compared - they are time-dependent.
        /// </summary>
        internal static bool OrbitsMatch(OrbitSegment a, OrbitSegment b)
        {
            // Body must match
            if (a.bodyName != b.bodyName) return false;

            // SMA: relative tolerance using absolute values (handles negative SMA for hyperbolic)
            double absA = System.Math.Abs(a.semiMajorAxis);
            double absB = System.Math.Abs(b.semiMajorAxis);
            double maxAbs = System.Math.Max(absA, absB);
            if (maxAbs > 0 && System.Math.Abs(a.semiMajorAxis - b.semiMajorAxis) / maxAbs > SmaRelativeTolerance)
                return false;

            // Eccentricity: absolute tolerance
            if (System.Math.Abs(a.eccentricity - b.eccentricity) > EccAbsoluteTolerance)
                return false;

            // Inclination: degree tolerance
            if (System.Math.Abs(a.inclination - b.inclination) > IncDegreeTolerance)
                return false;

            // Argument of periapsis: only for eccentric orbits (> 0.01) where it matters
            if (System.Math.Max(a.eccentricity, b.eccentricity) > EccThresholdForArgPe)
            {
                double argPeDiff = System.Math.Abs(a.argumentOfPeriapsis - b.argumentOfPeriapsis);
                // Wrap around 360 degrees
                if (argPeDiff > 180.0) argPeDiff = 360.0 - argPeDiff;
                if (argPeDiff > ArgPeDegreeTolerance)
                    return false;
            }

            return true;
        }

        /// <summary>
        /// Pure: determine whether a ghost will depart its current orbit before the recording ends.
        /// Takes minimal data (not a full Recording) for testability and interface independence.
        ///
        /// A surface terminal (Landed / Splashed / Destroyed) is decided first: a ghost in
        /// orbit now whose flight ends on a surface always leaves its orbit, whatever orbit
        /// the recording last captured on the way down. It comes down on
        /// <paramref name="terminalSurfaceBody"/> (the body it ended on), falling back to the
        /// body it orbits now when that is unknown.
        ///
        /// Otherwise the "final orbit" to compare against resolves by this cascade:
        /// 1. Orbit segment covering endUT
        /// 2. Terminal orbit fields (if body is non-empty and SMA != 0)
        /// 3. Last orbit segment in the list (covers recordings ending in off-rails phase)
        /// </summary>
        internal static DepartureInfo ComputeDepartureInfo(
            System.Collections.Generic.List<OrbitSegment> orbitSegments, double endUT,
            string terminalOrbitBody, double terminalOrbitSMA,
            double terminalOrbitEcc, double terminalOrbitInc,
            double terminalOrbitArgPe,
            TerminalState? terminalState,
            double currentUT,
            string terminalSurfaceBody = null)
        {
            var noDeparture = new DepartureInfo { willDepart = false, kind = DepartureKind.None };

            if (orbitSegments == null || orbitSegments.Count == 0)
                return noDeparture;

            // Find current orbit segment
            OrbitSegment? currentSeg = TrajectoryMath.FindOrbitSegment(orbitSegments, currentUT);
            if (!currentSeg.HasValue)
                return noDeparture;  // off-rails / atmospheric - can't detect departure

            OrbitSegment current = currentSeg.Value;

            bool isSurfaceTerminal = terminalState.HasValue &&
                (terminalState.Value == TerminalState.Landed ||
                 terminalState.Value == TerminalState.Splashed ||
                 terminalState.Value == TerminalState.Destroyed);
            if (isSurfaceTerminal)
            {
                return new DepartureInfo
                {
                    willDepart = true,
                    departureUT = current.endUT,
                    kind = terminalState.Value == TerminalState.Destroyed
                        ? DepartureKind.Crash
                        : DepartureKind.Landing,
                    destination = !string.IsNullOrEmpty(terminalSurfaceBody)
                        ? terminalSurfaceBody
                        : current.bodyName
                };
            }

            // Resolution cascade for the final orbit
            OrbitSegment? finalSeg = TrajectoryMath.FindOrbitSegment(orbitSegments, endUT);
            OrbitSegment finalOrbit;

            if (finalSeg.HasValue)
            {
                finalOrbit = finalSeg.Value;
            }
            else if (!string.IsNullOrEmpty(terminalOrbitBody) && terminalOrbitSMA != 0)
            {
                // Build from terminal orbit fields
                finalOrbit = new OrbitSegment
                {
                    bodyName = terminalOrbitBody,
                    semiMajorAxis = terminalOrbitSMA,
                    eccentricity = terminalOrbitEcc,
                    inclination = terminalOrbitInc,
                    argumentOfPeriapsis = terminalOrbitArgPe
                };
            }
            else
            {
                // Fallback: use last segment in list (recording ends in off-rails phase)
                finalOrbit = orbitSegments[orbitSegments.Count - 1];
            }

            if (OrbitsMatch(current, finalOrbit))
                return noDeparture;

            // Orbits differ - ghost will depart, either into another body's SOI or onto
            // a different orbit around the body it orbits now.
            bool otherBody = current.bodyName != finalOrbit.bodyName;
            return new DepartureInfo
            {
                willDepart = true,
                departureUT = current.endUT,
                kind = otherBody ? DepartureKind.OtherBody : DepartureKind.NewOrbit,
                destination = otherBody ? finalOrbit.bodyName : current.bodyName
            };
        }

        /// <summary>
        /// Convenience overload taking a Recording directly.
        /// Extracts the minimal fields needed for ComputeDepartureInfo.
        /// </summary>
        internal static DepartureInfo ComputeDepartureInfo(Recording rec, double currentUT)
        {
            if (rec == null)
                return new DepartureInfo { willDepart = false };

            return ComputeDepartureInfo(
                rec.OrbitSegments, rec.EndUT,
                rec.TerminalOrbitBody, rec.TerminalOrbitSemiMajorAxis,
                rec.TerminalOrbitEccentricity, rec.TerminalOrbitInclination,
                rec.TerminalOrbitArgumentOfPeriapsis,
                rec.TerminalStateValue,
                currentUT,
                TerminalSurfaceBody(rec));
        }

        /// <summary>
        /// The body a recording's flight ended on: its terminal surface position, else its
        /// endpoint body, else its last trajectory point's body; null when none is known.
        /// </summary>
        internal static string TerminalSurfaceBody(Recording rec)
        {
            if (rec == null)
                return null;
            if (rec.TerminalPosition.HasValue && !string.IsNullOrEmpty(rec.TerminalPosition.Value.body))
                return rec.TerminalPosition.Value.body;
            if (!string.IsNullOrEmpty(rec.EndpointBodyName))
                return rec.EndpointBodyName;
            if (rec.Points != null && rec.Points.Count > 0
                && !string.IsNullOrEmpty(rec.Points[rec.Points.Count - 1].bodyName))
                return rec.Points[rec.Points.Count - 1].bodyName;
            return null;
        }
    }
}
