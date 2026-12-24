using System;
using System.Collections.Generic;
using System.Globalization;

namespace Parsek
{
    /// <summary>
    /// The launches the last station-locked loop-unit build of each mission resolved (todo
    /// LOOPED-DOCK-LIVE-STATION, LSD-2 follow-up; design-mission-phasing-alignment.md 5.8). The
    /// unit is re-derived from scratch on every rebuild, and a re-read of the live station
    /// (packed versus loaded elements, physics noise) can tip the schedule's first-fit search to
    /// another window. The next build hands this list to its schedule, which keeps each launch,
    /// in order, while it is still admissible under the new reading
    /// (<c>MissionRelaunchSchedule</c>), so a launch never moves while the station still
    /// meets it. Runtime only, never saved: every OnLoad clears it (<see cref="ResetForLoad"/>),
    /// since a load starts another timeline. Keyed by mission id.
    /// </summary>
    internal static class StationLaunchCommitment
    {
        private sealed class Entry
        {
            public double MinSpacingSeconds;
            public List<StationCommittedLaunch> Launches;
        }

        private static readonly Dictionary<string, Entry> byMission =
            new Dictionary<string, Entry>(StringComparer.Ordinal);

        /// <summary>The mission's committed launches (null when none), when they were resolved
        /// under the same relaunch spacing: a changed spacing (the player's loop period, or a
        /// changed span) re-derives the schedule, since every launch after the first was spaced
        /// by it. The list is the last published schedule's own, read-only here.</summary>
        internal static IReadOnlyList<StationCommittedLaunch> For(
            string missionId, double minSpacingSeconds, string chain = null)
        {
            if (string.IsNullOrEmpty(missionId)
                || !byMission.TryGetValue(KeyOf(missionId, chain), out Entry entry))
                return null;
            if (!entry.MinSpacingSeconds.Equals(minSpacingSeconds))
            {
                ParsekLog.VerboseRateLimited("MissionPeriodicity",
                    "station-commitment-spacing." + missionId,
                    "station lock commitment not used: mission=" + missionId +
                    " relaunch spacing changed " +
                    entry.MinSpacingSeconds.ToString("R", CultureInfo.InvariantCulture) + "s -> " +
                    minSpacingSeconds.ToString("R", CultureInfo.InvariantCulture) +
                    "s; the schedule is re-derived");
                return null;
            }
            return entry.Launches;
        }

        /// <summary>Publishes a station-locked schedule's resolved launches
        /// (<c>MissionRelaunchSchedule.ResolvedStationLaunches</c>) and the relaunch spacing they
        /// were resolved under as the mission's commitment. The schedule keeps appending to the
        /// same list as it extends, so the commitment follows every launch it resolves until the
        /// next build replaces it. A lone station schedule's list is its build prefix: its later
        /// launches follow from the prefix's last one by the spacing alone.</summary>
        internal static void Publish(
            string missionId, double minSpacingSeconds, List<StationCommittedLaunch> resolvedLaunches, string chain = null)
        {
            if (string.IsNullOrEmpty(missionId) || resolvedLaunches == null)
                return;
            byMission[KeyOf(missionId, chain)] = new Entry
            {
                MinSpacingSeconds = minSpacingSeconds,
                Launches = resolvedLaunches,
            };
        }

        /// <summary>Names a loop's chain of launches by what its flights are counted from: the start of the
        /// recorded run, when the loop was switched on and, for the chain that takes over from an earlier clock, when
        /// it does; not a number for the other one, which such a loop builds too on every rebuild. A loop has no saved
        /// base, so launches kept as they left are only its own while all are the same. Never the earliest launch
        /// itself: the earlier clock's last run ends where the station is now.</summary>
        internal static string LoopChain(double recordedStartUT, double switchedOnUT, double takesOverAtUT)
            => recordedStartUT.ToString("R", CultureInfo.InvariantCulture) + "|" + switchedOnUT.ToString("R", CultureInfo.InvariantCulture)
                + "|" + takesOverAtUT.ToString("R", CultureInfo.InvariantCulture);

        // A mission id holds no line break.
        private static string KeyOf(string missionId, string chain)
            => string.IsNullOrEmpty(chain) ? missionId : missionId + "\n" + chain;

        /// <summary>Drops one mission's launches (<see cref="StationLoopCancel.ForgetTrialBuild"/>).</summary>
        internal static void Forget(string missionId)
        {
            if (string.IsNullOrEmpty(missionId))
                return;
            var gone = new List<string>();
            foreach (string key in byMission.Keys)
                if (string.Equals(key, missionId, StringComparison.Ordinal)
                    || key.StartsWith(missionId + "\n", StringComparison.Ordinal))
                    gone.Add(key);
            foreach (string key in gone)
                byMission.Remove(key);
        }

        /// <summary>Every OnLoad: a load starts another timeline, so no launch of the last one
        /// is kept.</summary>
        internal static void ResetForLoad()
        {
            if (byMission.Count == 0)
                return;
            ParsekLog.Verbose("StationApproach",
                "station launch commitment cleared on load: missions=" +
                byMission.Count.ToString(CultureInfo.InvariantCulture));
            byMission.Clear();
        }

        internal static IReadOnlyList<StationCommittedLaunch> LaunchesForTesting(string missionId)
            => missionId != null && byMission.TryGetValue(missionId, out Entry entry) ? entry.Launches : null;

        internal static void ResetForTesting()
        {
            byMission.Clear();
        }
    }
}
