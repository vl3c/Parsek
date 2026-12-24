using System;
using System.Collections.Generic;
using System.Globalization;

namespace Parsek
{
    // A looped mission from one orbiting station to another: which of them are timed by their stations,
    // and their launches (StationLadder.TryBuildLoopSchedule; docs/dev/route-and-loop-rules.md, 3 and 4).
    internal static partial class MissionLoopUnitBuilder
    {
        /// <summary>Whether an interval nobody set (10 s, or Auto's 30 s: shorter than any flight) asks for
        /// copies side by side like one the player set. While true such a loop keeps the timing it has, so
        /// only a loop with an interval at least as long as its flight is timed by both stations.</summary>
        internal static readonly bool UntouchedIntervalAsksForCopies = true;

        /// <summary>True when <paramref name="mission"/>, repeated every
        /// <paramref name="overlapCadenceSeconds"/>, flies copies of itself side by side. Pure.</summary>
        internal static bool CopiesOverlap(
            Mission mission, double overlapCadenceSeconds, double spanSeconds, bool untouchedAsks)
        {
            bool untouched = mission.LoopTimeUnit == LoopTimeUnit.Auto
                || (mission.LoopTimeUnit == LoopTimeUnit.Sec
                    && mission.LoopIntervalSeconds == LoopTiming.UntouchedLoopIntervalSentinel);
            return overlapCadenceSeconds < spanSeconds && (untouchedAsks || !untouched);
        }

        /// <summary>
        /// The stations a loop's launches wait for: <paramref name="read"/> when the flight leaves a
        /// station in orbit and docks with a second one, else null with <paramref name="refusal"/>
        /// (null for a flight that is no such trip). A loop asked for more often than its flight is long
        /// flies copies side by side, and launches that wait for the start station cannot overlap: it
        /// keeps its copies. Pure.
        /// </summary>
        internal static MissionTrip LoopTripOf(MissionTrip read, bool copiesOverlap, out string refusal)
        {
            refusal = null;
            if (read == null || !read.StartFocus.IsSet || !read.DestinationFocus.IsSet)
                return null;
            refusal = read.Problem != null ? LaunchRefusals.TripNotRead
                : copiesOverlap ? LaunchRefusals.CopiesOverlap : null;
            return refusal == null ? read : null;
        }

        /// <summary>
        /// True when the reading of a loop's destination times it: the station is the one thing the
        /// flight waits for (a landing or a moon on the way needs more than two stations in place) and it
        /// was read, matching or not (one that does not match cancels the loop). Pure.
        /// </summary>
        internal static bool TimesByDestination(in ConstraintExtraction focused, in StationLockResult destination)
        {
            if (focused.Support != Support.Supported || !focused.RendezvousFocusApplied
                || (destination.State != StationLockState.Locked && destination.State != StationLockState.NotMatched))
                return false;
            for (int i = 0; i < (focused.Constraints?.Count ?? 0); i++)
                if (focused.Constraints[i].Kind != ConstraintKind.VesselOrbital)
                    return false;
            return true;
        }

        /// <summary>
        /// The launches of a loop between two orbiting stations: it leaves the real start station,
        /// waits docked there in whole laps until the destination is where it was, and never circles.
        /// Counted from the loop's own switch-on. Refused when the two never line up or too rarely, and
        /// when the start station is gone or moved: the destination alone then times it. Every refusal is
        /// logged with its reason.
        /// </summary>
        private static string TimeLoopByBothStations(in LaunchPlanRequest request, LaunchPlan launch)
        {
            Mission mission = request.Mission;
            var ic = CultureInfo.InvariantCulture;
            string refusal = LaunchRefusals.StationsNotTimed;
            ConstraintExtraction stations = request.Extraction;
            stations.Constraints = stations.Constraints != null ? new List<PhaseConstraint>(stations.Constraints) : null;
            if (StationLadder.TryApplyLadderRoles(ref stations, request.OriginLock, out string reason))
            {
                double cadence = request.CadenceSeconds, buildUT = BuildClockUT(request);
                MissionRelaunchSchedule sched = StationLadder.TryBuildLoopSchedule(
                    stations.Constraints, stations.UT0, request.ReferenceUT, cadence, mission.Id, out reason,
                    committedLaunches: StationLaunchCommitment.For(mission.Id, cadence, stations.UT0), buildUT: buildUT);
                if (sched != null)
                {
                    if (!double.IsNaN(buildUT))
                        StationLaunchCommitment.Publish(mission.Id, cadence, sched.ResolvedStationLaunches, stations.UT0);
                    launch.PhaseLocked = true;
                    launch.RelaunchSchedule = sched;
                    launch.PhaseAnchorUT = sched.FirstLaunchUT;
                    launch.CadenceSeconds = Math.Max(cadence, sched.MinIntervalSeconds);
                    launch.OverlapCadenceSeconds = launch.CadenceSeconds;
                    if (!SuppressLogging)
                        ParsekLog.InfoRateLimited("Mission", "station-loop-applied|" + mission.Id,
                            $"MissionLoopUnit: mission='{mission.Name}' tree={request.Tree?.Id ?? "?"} loops between its stations: " +
                            $"start={request.OriginLock.Candidate.StationPid.ToString(ic)} " +
                            $"destination={request.StationLock.Candidate.StationPid.ToString(ic)} " +
                            $"firstLaunch={sched.FirstLaunchUT.ToString("F2", ic)} " +
                            $"spacing={sched.MinSpacingSeconds.ToString("F2", ic)}s cadence={launch.CadenceSeconds.ToString("F2", ic)}s " +
                            $"kept={sched.CommittedLaunchesKept.ToString(ic)}", 60.0);
                    return null;
                }
                refusal = reason != null && reason.StartsWith(StationLadder.LoopNeverLinesUp, StringComparison.Ordinal)
                    ? LaunchRefusals.StationsNeverLineUp : LaunchRefusals.NoSchedule;
            }
            if (!SuppressLogging)
                ParsekLog.InfoRateLimited("Mission", "station-loop-skip|" + mission.Id + "|" + refusal,
                    $"MissionLoopUnit: mission='{mission.Name}' tree={request.Tree?.Id ?? "?"} loops by its destination alone: {reason}",
                    60.0);
            return refusal;
        }
    }
}
