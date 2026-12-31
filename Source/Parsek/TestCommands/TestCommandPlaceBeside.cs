using System;
using System.Collections.Generic;
using System.Globalization;

namespace Parsek.TestCommands
{
    /// <summary>
    /// Pure half of the automation-only <c>PlaceBeside</c> verb: put the ACTIVE vessel in
    /// orbit a few metres from another vessel, through stock's own debug cheat
    /// (<c>FlightGlobals.SetShipOrbitRendezvous</c>, the Alt+F12 Set Orbit "Rendezvous"
    /// page). A lane that needs two vessels side by side in orbit (a crew rescue, an EVA
    /// transfer) gets there without a rendezvous flight.
    /// <para><b>Grammar.</b> <c>cmd=PlaceBeside targetPid=&lt;persistentId&gt; | crew=&lt;full
    /// kerbal name&gt; distance=&lt;m&gt;</c>. Exactly one target selector: <c>targetPid=</c>
    /// names the vessel, <c>crew=</c> names the one vessel carrying that kerbal (a stock
    /// contract's stranded pod, whose pid no spec can know). <c>distance=</c> in
    /// [<see cref="MinDistanceMeters"/>, <see cref="MaxDistanceMeters"/>]: the active vessel
    /// is placed that far AHEAD of the target along its orbit, with the target's velocity.
    /// The target must be a live non-ghost vessel in flight (orbiting, sub-orbital or
    /// escaping), not the active vessel.</para>
    /// <para><b>Answer.</b> SINGLE-PHASE: stock sets the orbit inside the call and packs the
    /// vessel until physics resumes, so a lane waits a few seconds (<c>settleUT</c>) before
    /// the next physical step. OK payload <c>pid= targetPid= target= distance= ut=
    /// settleUT=</c>. Line: <c>placebeside applied: vessel= pid= target= targetPid=
    /// targetSit= distance= before= ut=</c>.</para>
    /// </summary>
    internal static class TestCommandPlaceBeside
    {
        internal const string Verb = "PlaceBeside";
        internal const string TargetPidKey = "targetPid";
        internal const string CrewKey = "crew";
        internal const string DistanceKey = "distance";

        internal const double MinDistanceMeters = 2.0;
        internal const double MaxDistanceMeters = 200.0;

        /// <summary>Seconds after the placement a lane waits before a physical step: stock
        /// holds the vessel packed for a moment after an orbit set.</summary>
        internal const double SettleSeconds = 5.0;

        internal const string TargetArgMissingReason = "placebeside-target-arg-missing";
        internal const string TargetArgConflictReason = "placebeside-target-arg-conflict";
        internal const string TargetPidArgInvalidReason = "placebeside-target-pid-arg-invalid";
        internal const string DistanceArgMissingReason = "placebeside-distance-arg-missing";
        internal const string DistanceArgInvalidReason = "placebeside-distance-arg-invalid";
        internal const string NoActiveVesselReason = "placebeside-no-active-vessel";
        internal const string TargetNotFoundReason = "placebeside-target-not-found";
        internal const string TargetAmbiguousReason = "placebeside-target-ambiguous";
        internal const string TargetIsActiveReason = "placebeside-target-is-active";
        internal const string TargetNotInFlightReason = "placebeside-target-not-in-flight";
        /// <summary>A ship just rolled out, still packed on the ground: stock unpacks it there with the
        /// orbit it was given, its position turns NaN and stock deletes it (CI-21, 2026-12-31_0320).</summary>
        internal const string StillPackedOnTheGroundReason = "placebeside-still-packed-on-the-ground";

        // Literal, in order: hlib's PLACEBESIDE_REASONS mirrors this array
        // (PlaceBesideSourceSyncTests).
        internal static readonly string[] Reasons =
        {
            "placebeside-target-arg-missing", "placebeside-target-arg-conflict",
            "placebeside-target-pid-arg-invalid", "placebeside-distance-arg-missing",
            "placebeside-distance-arg-invalid", "placebeside-no-active-vessel",
            "placebeside-target-not-found", "placebeside-target-ambiguous",
            "placebeside-target-is-active", "placebeside-target-not-in-flight",
            "placebeside-still-packed-on-the-ground",
        };

        /// <summary>One live vessel the target lookup considers (ghost map vessels are
        /// left out by the caller).</summary>
        internal struct Candidate
        {
            public uint Pid;
            public IList<string> Crew;
            public bool InFlight;
        }

        /// <summary>Parses the args; returns null on success or the refusal reason.</summary>
        internal static string ParseArgs(string rawPid, string rawCrew, string rawDistance,
            out uint targetPid, out string crew, out double distance)
        {
            targetPid = 0u;
            crew = null;
            distance = 0.0;
            bool hasPid = !string.IsNullOrEmpty(rawPid);
            bool hasCrew = !string.IsNullOrEmpty(rawCrew);
            if (!hasPid && !hasCrew) return TargetArgMissingReason;
            if (hasPid && hasCrew) return TargetArgConflictReason;
            if (hasPid)
            {
                if (!uint.TryParse(rawPid, NumberStyles.None, CultureInfo.InvariantCulture, out targetPid)
                    || targetPid == 0u)
                {
                    targetPid = 0u;
                    return TargetPidArgInvalidReason;
                }
            }
            else
            {
                crew = rawCrew.Trim();
            }
            string distanceReason = null;
            double d = 0.0;
            if (string.IsNullOrEmpty(rawDistance))
                distanceReason = DistanceArgMissingReason;
            else if (!double.TryParse(rawDistance, NumberStyles.Float, CultureInfo.InvariantCulture, out d)
                || double.IsNaN(d) || double.IsInfinity(d)
                || d < MinDistanceMeters || d > MaxDistanceMeters)
                distanceReason = DistanceArgInvalidReason;
            if (distanceReason != null)
            {
                // A refusal hands back no half-parsed target.
                targetPid = 0u;
                crew = null;
                return distanceReason;
            }
            distance = d;
            return null;
        }

        /// <summary>
        /// Picks the target among <paramref name="candidates"/>: the vessel of
        /// <paramref name="targetPid"/>, or the one vessel whose crew holds
        /// <paramref name="crew"/> (ordinal name match). Returns null with its index, or
        /// the refusal reason (not found, two vessels carry that name, the target is the
        /// active vessel, the target is not in flight).
        /// </summary>
        internal static string PickTarget(IReadOnlyList<Candidate> candidates, uint targetPid,
            string crew, uint activePid, out int index)
        {
            index = -1;
            if (candidates != null)
            {
                for (int i = 0; i < candidates.Count; i++)
                {
                    Candidate c = candidates[i];
                    bool match = targetPid != 0u
                        ? c.Pid == targetPid
                        : CarriesCrew(c.Crew, crew);
                    if (!match) continue;
                    if (index >= 0) return TargetAmbiguousReason;
                    index = i;
                }
            }
            if (index < 0) return TargetNotFoundReason;
            if (candidates[index].Pid == activePid) return TargetIsActiveReason;
            if (!candidates[index].InFlight) return TargetNotInFlightReason;
            return null;
        }

        private static bool CarriesCrew(IList<string> names, string crew)
        {
            if (names == null || string.IsNullOrEmpty(crew)) return false;
            for (int i = 0; i < names.Count; i++)
                if (string.Equals(names[i], crew, StringComparison.Ordinal))
                    return true;
            return false;
        }

        /// <summary>The grep-stable success line.</summary>
        internal static string FormatAppliedLine(string vesselName, uint pid, string targetName,
            uint targetPid, string targetSituation, double distance, double distanceBefore, double ut)
        {
            CultureInfo ic = CultureInfo.InvariantCulture;
            return "placebeside applied: vessel=" + (vesselName ?? string.Empty)
                + " pid=" + pid.ToString(ic)
                + " target=" + (targetName ?? string.Empty)
                + " targetPid=" + targetPid.ToString(ic)
                + " targetSit=" + (targetSituation ?? string.Empty)
                + " distance=" + distance.ToString("F1", ic)
                + " before=" + distanceBefore.ToString("F0", ic)
                + " ut=" + ut.ToString("F1", ic);
        }

        /// <summary>The OK payload.</summary>
        internal static List<KeyValuePair<string, string>> BuildOkPayload(uint pid, uint targetPid,
            string targetName, double distance, double ut)
        {
            CultureInfo ic = CultureInfo.InvariantCulture;
            return new List<KeyValuePair<string, string>>
            {
                new KeyValuePair<string, string>("pid", pid.ToString(ic)),
                new KeyValuePair<string, string>("targetPid", targetPid.ToString(ic)),
                new KeyValuePair<string, string>("target", targetName ?? string.Empty),
                new KeyValuePair<string, string>("distance", distance.ToString("F1", ic)),
                new KeyValuePair<string, string>("ut", ut.ToString("F1", ic)),
                new KeyValuePair<string, string>("settleUT", (ut + SettleSeconds).ToString("F1", ic)),
            };
        }
    }
}
