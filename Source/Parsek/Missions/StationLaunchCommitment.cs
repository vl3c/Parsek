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
    /// meets it. Every OnLoad clears it (<see cref="ResetForLoad"/>), since a load starts another timeline; what that
    /// timeline knew is in its save (<c>MissionLoopUnitBuilder.SaveRuns</c>). Keyed by mission id.
    /// </summary>
    internal static partial class StationLaunchCommitment
    {
        internal sealed class Entry
        {
            public double MinSpacingSeconds;
            public double RecordedStartUT;
            public List<StationCommittedLaunch> Launches;
        }

        private static readonly Dictionary<string, Entry> byMission =
            new Dictionary<string, Entry>(StringComparer.Ordinal);

        /// <summary>The mission's committed launches (null when none), when they were resolved
        /// under the same relaunch spacing: a changed spacing (the player's loop period, or a
        /// changed span) re-derives the schedule, since every launch after the first was spaced
        /// by it. A loop's chain also names its <paramref name="recordedStartUT"/>: trimmed to another
        /// start it is another flight, and an old launch would leave the wrong place. The list is the last
        /// published schedule's own, read-only here.</summary>
        internal static IReadOnlyList<StationCommittedLaunch> For(
            string missionId, double minSpacingSeconds, double recordedStartUT = double.NaN, string chain = null)
        {
            if (string.IsNullOrEmpty(missionId)
                || !byMission.TryGetValue(KeyOf(missionId, chain), out Entry entry))
                return null;
            if (!entry.RecordedStartUT.Equals(recordedStartUT))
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
            string missionId, double minSpacingSeconds, List<StationCommittedLaunch> resolvedLaunches,
            double recordedStartUT = double.NaN, string chain = null)
        {
            if (string.IsNullOrEmpty(missionId) || resolvedLaunches == null)
                return;
            byMission[KeyOf(missionId, chain)] = new Entry
            {
                MinSpacingSeconds = minSpacingSeconds,
                RecordedStartUT = recordedStartUT,
                Launches = resolvedLaunches,
            };
        }

        /// <summary>What a loop flew at its last build (<c>MissionLoopUnitBuilder.FinishesItsRun</c>), or a supply route whose path
        /// goes with its stations (<c>MissionLoopUnitBuilder.KeepsShipOnItsWay</c>).</summary>
        internal sealed class LoopRun
        {
            /// <summary>The settings and drawn recordings it was built from.</summary>
            public string Flight;
            public GhostPlaybackLogic.LoopUnit Unit;
            /// <summary>The same loop on its own clock, before its stations made it finish a run: what the further
            /// ships of the flight are counted from (<c>MissionLoopUnitBuilder.AddShips</c>).</summary>
            public GhostPlaybackLogic.LoopUnit OwnClock;
            /// <summary>The stations it was built on as recorded (<see cref="StationsAsFlown"/>).</summary>
            public uint[] StationsAsRecorded;
            /// <summary>No launch stands before this; 0 while its clock never changed.</summary>
            public double LaunchesFromUT;
            /// <summary>The clock it had before that, with the run it finishes on it; null while its clock never changed.</summary>
            public GhostPlaybackLogic.EarlierLoopRun Finishing;

            /// <summary>The orbits of the stations it docks at as they were read for it, by pid, and those the run it
            /// finishes was timed by: one that has left its place since is no place for that run to dock at.</summary>
            public Dictionary<uint, StationLiveOrbit> Stations, FinishingStations;

            /// <summary>The orbits of its stations as they were read when the run in the air, launched at
            /// <see cref="InTheAirFromUT"/>, was first seen: pushes that are small one by one add up from there.</summary>
            public Dictionary<uint, StationLiveOrbit> StationsAtLaunch;
            public double InTheAirFromUT = double.NaN;

            /// <summary>What <see cref="Unit"/> was built by, and the unit of <see cref="Finishing"/>, whose launches were counted
            /// from <see cref="FinishingFromUT"/>: with these a loaded save has the ship on its way again
            /// (<c>MissionLoopUnitBuilder.SaveRuns</c>). Null where the source of the build cannot be asked again.</summary>
            public StationReadings By, FinishingBy;
            /// <summary>The launches of the mission as they were kept after that build (<see cref="EntriesOf"/>).</summary>
            public Dictionary<string, Entry> Kept, FinishingKept;
            public double FinishingFromUT;

            /// <summary>Of a supply route: the build by which its ship under way left its last stop
            /// (<c>MissionLoopUnitBuilder.KeepsShipOnItsWay</c>), and when it did. Null on a loop and while the ship is docked.
            /// Between planets the time is the ship's launch.</summary>
            public LoopRun LeftBy;
            public double WayFromUT;
            /// <summary>The log has said that the ship flies on by <see cref="LeftBy"/>: the build that finds out may be a silent one.</summary>
            public bool LeftBySaid;

            /// <summary>This run with its loop's first member in row <paramref name="ownerIndex"/>, where a further
            /// ship of a flight stands once the committed list has grown.</summary>
            internal LoopRun OnRowsOf(int ownerIndex)
            {
                int by = ownerIndex - Unit.OwnerIndex;
                return by == 0 ? this : new LoopRun
                {
                    Flight = Flight, StationsAsRecorded = StationsAsRecorded, LaunchesFromUT = LaunchesFromUT,
                    Unit = Unit.WithRowsMoved(by), OwnClock = OwnClock.WithRowsMoved(by),
                    Finishing = Finishing?.WithRowsMoved(by), Stations = Stations, FinishingStations = FinishingStations,
                    StationsAtLaunch = StationsAtLaunch, InTheAirFromUT = InTheAirFromUT,
                    By = By, FinishingBy = FinishingBy, Kept = Kept, FinishingKept = FinishingKept, FinishingFromUT = FinishingFromUT,
                    LeftBy = LeftBy?.OnRowsOf(ownerIndex), WayFromUT = WayFromUT, LeftBySaid = LeftBySaid,
                };
            }
        }

        private static readonly Dictionary<string, LoopRun> runs = new Dictionary<string, LoopRun>(StringComparer.Ordinal);

        /// <summary>The loop's last build, null when it was another flight or there was none.</summary>
        internal static LoopRun RunOf(string missionId, string flight)
            => missionId != null && runs.TryGetValue(missionId, out LoopRun run) && run.Flight == flight ? run : null;

        /// <summary><see cref="LoopRun.OwnClock"/> of the loop's last build, <paramref name="unit"/> where none was kept.</summary>
        internal static GhostPlaybackLogic.LoopUnit OwnClockOf(string missionId, in GhostPlaybackLogic.LoopUnit unit)
            => missionId != null && runs.TryGetValue(missionId, out LoopRun run) ? run.OwnClock : unit;

        /// <summary>The same whatever flight it was of.</summary>
        internal static LoopRun LastRunOf(string missionId)
            => missionId != null && runs.TryGetValue(missionId, out LoopRun run) ? run : null;

        /// <summary>Drops what <see cref="RunOf"/> finds, not what <see cref="RouteRunOf"/> does.</summary>
        internal static void ForgetWayOf(string missionId) => runs.Remove(missionId);

        internal static GhostPlaybackLogic.EarlierLoopRun FinishingOf(string missionId)
            => missionId != null && runs.TryGetValue(missionId, out LoopRun run) ? run.Finishing : null;

        internal static void KeepRun(string missionId, LoopRun run)
        {
            if (!string.IsNullOrEmpty(missionId))
                runs[missionId] = run;
        }

        /// <summary>What a supply route flew at its last build, whatever times it (<c>MissionLoopUnitBuilder.FinishesItsLostRun</c>):
        /// beside <see cref="RunOf"/>, which keeps by what its ship set off.</summary>
        internal static LoopRun RouteRunOf(string missionId, string flight) => RunOf(RouteRunKey(missionId), flight);

        internal static void KeepRouteRun(string missionId, LoopRun run) => KeepRun(RouteRunKey(missionId), run);

        // A mission id holds no line break.
        /// <summary>A supply route is switched on anew at <paramref name="nowUT"/>: a launch announced before that, which a pushed station
        /// had moved (<see cref="LoopRun.LeftBy"/>), is none of its own, and no ship leaves at it.</summary>
        internal static void ForgetLaunchesToCome(string missionId, double nowUT)
        {
            var toCome = new List<string>();
            foreach (KeyValuePair<string, LoopRun> kept in runs)
                if (kept.Value.LeftBy != null && kept.Value.WayFromUT > nowUT && ShipRowId.Recorded(kept.Key) == missionId)
                    toCome.Add(kept.Key);
            foreach (string key in toCome)
                runs.Remove(key);
        }

        private const string RouteRunEnd = "\nrun";
        private static string RouteRunKey(string missionId) => string.IsNullOrEmpty(missionId) ? null : missionId + RouteRunEnd;

        /// <summary>Every kept run with the mission it is of; <c>ofRoute</c> for those of <see cref="KeepRouteRun"/>.</summary>
        internal static IEnumerable<(string missionId, bool ofRoute, LoopRun run)> Runs()
        {
            foreach (KeyValuePair<string, LoopRun> kept in runs)
            {
                bool ofRoute = kept.Key.EndsWith(RouteRunEnd, StringComparison.Ordinal);
                yield return (ofRoute ? kept.Key.Substring(0, kept.Key.Length - RouteRunEnd.Length) : kept.Key, ofRoute, kept.Value);
            }
        }

        /// <summary>The unit the scenes were handed, where a hand-over made it another one than the kept run's.</summary>
        internal static void KeepDrawnUnit(string missionId, in GhostPlaybackLogic.LoopUnit unit)
        {
            if (missionId != null && runs.TryGetValue(missionId, out LoopRun run))
                run.Unit = unit;
        }

        internal static void ForgetRun(string missionId)
        {
            if (missionId == null)
                return;
            runs.Remove(missionId);
            runs.Remove(RouteRunKey(missionId));
        }

        /// <summary>Names a loop's chain of launches by what its flights are counted from: the start of the
        /// recorded run, when the loop was switched on and, for the chain that takes over from an earlier clock, when
        /// it does; not a number for the other one, which such a loop builds too on every rebuild. A loop has no saved
        /// base, so launches kept as they left are only its own while all are the same. <paramref name="earlierClock"/> names the clock
        /// of an earlier release, built beside today's: its launches are not today's. Never the earliest launch
        /// itself: the earlier clock's last run ends where the station is now.</summary>
        internal static string LoopChain(double recordedStartUT, double switchedOnUT, double takesOverAtUT, string earlierClock = null)
            => recordedStartUT.ToString("R", CultureInfo.InvariantCulture) + "|" + switchedOnUT.ToString("R", CultureInfo.InvariantCulture)
                + "|" + takesOverAtUT.ToString("R", CultureInfo.InvariantCulture) + (earlierClock == null ? "" : "|" + earlierClock);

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
            dockedShips.Remove(FlightOf(missionId));
            windowsOf.Remove(missionId);
            ForgetRun(missionId);
        }

        /// <summary>Every OnLoad: a load starts another timeline, so no launch of the last one
        /// is kept.</summary>
        internal static void ResetForLoad()
        {
            runs.Clear();
            dockedShips.Clear();
            windowsOf.Clear();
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
            runs.Clear();
            dockedShips.Clear();
            windowsOf.Clear();
            byMission.Clear();
        }
    }
}
