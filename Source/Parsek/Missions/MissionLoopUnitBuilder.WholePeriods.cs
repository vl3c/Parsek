using System;
using System.Collections.Generic;
using System.Globalization;

namespace Parsek
{
    // The launches of a flight whose bodies, ground and stations are waited for: whole periods of them,
    // and one schedule when one period does not fit them all.
    internal static partial class MissionLoopUnitBuilder
    {
        /// <summary>
        /// Whether a mission's build may take the lone-station schedule
        /// (<see cref="MissionPeriodicity.TryBuildLoneStationSchedule"/>): its only constraint is
        /// a locked station and it is not a supply route's backing mission. A route keeps the
        /// station-period cadence (its route cursors count that clock) until the route ladder
        /// (docs/dev/plans/plan-route-destination-lock.md step 2b) gives it the schedule. Pure.
        /// </summary>
        internal static bool ShouldBuildLoneStationSchedule(
            Mission mission, IReadOnlyList<PhaseConstraint> constraints)
        {
            if (mission == null || StationLoopCancel.IsRouteBackingMissionId(mission.Id))
                return false;
            return MissionPeriodicity.IsLoneStationConstraint(constraints);
        }

        /// <summary>
        /// <see cref="ShouldBuildLoneStationSchedule"/> for this build, logging the route skip
        /// (<see cref="LogLoneStationRouteSkip"/>) when a supply route's backing mission has the
        /// lone station shape.
        /// </summary>
        private static bool DecideLoneStationSchedule(
            Mission mission, RecordingTree tree, in StationLockResult stationLock,
            IReadOnlyList<PhaseConstraint> constraints)
        {
            bool loneStation = ShouldBuildLoneStationSchedule(mission, constraints);
            if (!loneStation && MissionPeriodicity.IsLoneStationConstraint(constraints))
                LogLoneStationRouteSkip(mission, tree, stationLock);
            return loneStation;
        }

        /// <summary>
        /// True when <see cref="MissionPeriodicity.Solve"/> asks for a phase lock and gave a
        /// usable next window and period (the Solve gate of the mission unit build). Pure.
        /// </summary>
        internal static bool SolveLocksPhase(in PeriodicitySolution solution)
            => solution.ShouldPhaseLock
                && !double.IsNaN(solution.NextWindowUT)
                && !double.IsNaN(solution.P) && solution.P > 0.0;

        /// <summary>
        /// One Info line when a looped mission's launches are timed to its one station alone
        /// (owner ruling Q6): the station, its period and bias, the relaunch spacing and the
        /// first launch. The unit is cached by its signature, but every rebuild (a changed
        /// signature, a station re-read) prints it again, so the line is rate-limited per mission
        /// and station.
        /// </summary>
        private static void LogLoneStationSchedule(
            Mission mission, RecordingTree tree, in StationLockResult stationLock,
            IReadOnlyList<PhaseConstraint> constraints, MissionRelaunchSchedule sched)
        {
            if (SuppressLogging || sched == null || !sched.IsLoneStation
                || constraints == null || constraints.Count != 1)
                return;
            PhaseConstraint station = constraints[0];
            var ic = CultureInfo.InvariantCulture;
            string pid = station.AnchorVesselPid.ToString(ic);
            double leftover = sched.TryGetStationLeftoverSeconds(0, out double lo) ? lo : double.NaN;
            ParsekLog.InfoRateLimited("Mission", "lone-station-schedule|" + mission.Id + "|" + pid,
                $"MissionLoopUnit: mission='{mission.Name}' tree={tree?.Id ?? "?"} lone station schedule: " +
                $"station={pid} period={station.PeriodSeconds.ToString("F2", ic)}s " +
                $"bias={station.LivePhaseBiasSeconds.ToString("F2", ic)}s " +
                $"spacing={sched.MinSpacingSeconds.ToString("F2", ic)}s " +
                $"firstLaunch={sched.FirstLaunchUT.ToString("F2", ic)} leftover={leftover.ToString("F2", ic)}s " +
                $"source={(stationLock.HaveCandidate && stationLock.Candidate.Origin == StationMeetingOrigin.DockBranchPoint ? "dock" : "relative")}",
                60.0);
        }

        /// <summary>
        /// One Verbose line when a supply route's backing mission has a lone locked station and
        /// keeps the station-period cadence (the lone-station schedule is for missions that are
        /// not routes until the route ladder). Rate-limited per mission.
        /// </summary>
        private static void LogLoneStationRouteSkip(
            Mission mission, RecordingTree tree, in StationLockResult stationLock)
        {
            if (SuppressLogging || mission == null)
                return;
            ParsekLog.VerboseRateLimited("Mission", "lone-station-route|" + mission.Id,
                $"MissionLoopUnit: mission='{mission.Name}' tree={tree?.Id ?? "?"} lone station " +
                $"{(stationLock.HaveCandidate ? stationLock.Candidate.StationPid.ToString(CultureInfo.InvariantCulture) : "-")}: " +
                "a supply route keeps the station-period cadence (no lone station schedule before the route ladder)",
                60.0);
        }
    }
}
