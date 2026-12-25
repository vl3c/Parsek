using System;
using System.Collections.Generic;
using System.Globalization;

namespace Parsek
{
    // A flight from the ground to a station round the same body, launched whenever the station passes
    // the launch site as recorded (StationOverhead).
    internal static partial class MissionLoopUnitBuilder
    {
        /// <summary>
        /// The passes a mission's launches can be taken on, or null with
        /// <paramref name="refusal"/> and its <paramref name="reason"/> in words:
        /// its only constraints are the turning of its launch body and one locked station round it,
        /// it flies nowhere else, no docked time is left out of it (that would move the station
        /// against the ground under the later legs), and turning brings launches at least as often as
        /// waiting for the station at its recorded place does. Pure apart from the station read.
        /// </summary>
        internal static StationOverhead ReadStationOverhead(
            in ConstraintExtraction extraction, in StationLockResult stationLock,
            IReadOnlyList<Recording> committed, IReadOnlyList<int> memberIndices, bool leavesTimeOut,
            IStationGeometrySource source, out PhaseConstraint station, out string refusal, out string reason)
        {
            station = default;
            refusal = null;
            if (extraction.Support != Support.Supported
                || !StationOverhead.IsGroundLaunchToStation(extraction.Constraints, extraction.LaunchBodyName, out station))
            {
                refusal = LaunchRefusals.NotGroundToOneStation;
                reason = "not a launch from the ground to one station round the same body";
                return null;
            }
            if (source == null || stationLock.State != StationLockState.Locked || !stationLock.HaveMeeting)
            {
                refusal = LaunchRefusals.StationNotLocked;
                reason = "the station is not locked";
                return null;
            }
            if (leavesTimeOut)
            {
                refusal = LaunchRefusals.DockedTimeLeftOut;
                reason = "docked time is left out of the run";
                return null;
            }
            if (!StaysAt(extraction.LaunchBodyName, committed, memberIndices))
            {
                refusal = LaunchRefusals.LeavesTheBody;
                reason = "the flight leaves " + extraction.LaunchBodyName;
                return null;
            }
            TrajectoryMath.BoundaryFrame.BodyRotation? body = source.BodyRotationOf(extraction.LaunchBodyName);
            if (!body.HasValue)
            {
                refusal = LaunchRefusals.BodyTurningUnknown;
                reason = "the body's turning is not known";
                return null;
            }
            StationLiveOrbit live = source.ReadStationOrbit(
                stationLock.Candidate.StationPid, stationLock.Candidate.StationGuid);
            StationOverhead overhead = StationOverhead.TryBuild(
                stationLock.Meeting, live, body.Value, stationLock.BiasSeconds,
                stationLock.ToleranceSeconds, stationLock.LeadSeconds, out reason,
                MissionPeriodicity.LateLimitSecondsFor(station));
            if (overhead == null)
            {
                refusal = LaunchRefusals.NoPassOverTheSite;
                return null;
            }
            double unturned = StationOverhead.UnturnedMeanGapSeconds(
                body.Value.RotationPeriod, station.PeriodSeconds, stationLock.ToleranceSeconds);
            if (overhead.MeanGapSeconds <= unturned)
                return overhead;
            refusal = LaunchRefusals.RarerThanWaiting;
            var ic = CultureInfo.InvariantCulture;
            reason = $"the station's orbit is too tilted or stretched to turn the flight [{overhead}] " +
                $"gap={overhead.MeanGapSeconds.ToString("F0", ic)}s unturned={unturned.ToString("F0", ic)}s";
            return null;
        }

        // True when no recorded orbit of the members is round another body.
        private static bool StaysAt(string bodyName, IReadOnlyList<Recording> committed, IReadOnlyList<int> memberIndices)
        {
            for (int i = 0; i < memberIndices.Count; i++)
            {
                List<OrbitSegment> segments = committed[memberIndices[i]].OrbitSegments;
                for (int j = 0; segments != null && j < segments.Count; j++)
                {
                    if (!string.Equals(segments[j].bodyName, bodyName, StringComparison.Ordinal))
                        return false;
                }
            }
            return true;
        }

        /// <summary>What a build may take for now: a route's own clock, or when the destination was read
        /// for a launch chain that is handed none. NaN when neither is known. It decides only which
        /// launches have left already and are kept as they flew, never a new one's time.</summary>
        private static double BuildClockUT(in LaunchPlanRequest request)
            => !request.Settings.CountsFromItsAnchor ? request.Mission.RouteLadderBuildUT
                : request.StationLock.ReadUT > 0.0 ? request.StationLock.ReadUT : double.NaN;

        /// <summary>
        /// Times a flight from the ground to a station by the station's passes
        /// (<see cref="ReadStationOverhead"/>), and by the station it flies on to when it names one
        /// (<see cref="ReadGroundLegOn"/>), its chain counted from the route's base like a station
        /// ladder's, or from a loop's own switch-on (<see cref="LaunchSettings.CountsFromItsAnchor"/>).
        /// A refusal (one rate-limited line names why) leaves the flight its windows.
        /// </summary>
        internal static string TimeByStationOverhead(in LaunchPlanRequest request, LaunchPlan launch)
        {
            if (!request.Settings.TurnsGroundLaunch)
                return LaunchRefusals.GroundLaunchNotTurned;
            Mission mission = request.Mission;
            RecordingTree tree = request.Tree;
            ConstraintExtraction extraction = request.Extraction;
            double cadence = request.CadenceSeconds, span = request.Span;
            string refusal, reason;
            bool fromAnchor = request.Settings.CountsFromItsAnchor;
            if (!fromAnchor && mission.RouteLadderBaseDeferred)
            {
                refusal = LaunchRefusals.BaseDeferred;
                reason = "base deferred (no usable UT for the route's cursors yet)";
            }
            else
            {
                StationOverhead overhead = ReadStationOverhead(
                    extraction, request.StationLock, request.Committed, request.MemberIndices, request.LeavesDockedTimeOut,
                    request.Bodies as IStationGeometrySource, out PhaseConstraint station, out refusal, out reason);
                if (overhead != null)
                {
                    StationLegOn legOn = ReadGroundLegOn(
                        request, out StationLockResult nextLock, out FurtherStations further, out string legWords);
                    double startUT = fromAnchor ? extraction.UT0 : double.NaN, buildUT = BuildClockUT(request);
                    IReadOnlyList<StationCommittedLaunch> pins = StationLaunchCommitment.For(mission.Id, cadence, startUT);
                    if (pins == null && !fromAnchor && mission.RouteLadderNextSet)
                        pins = new[] { mission.RouteLadderNext };
                    if (StationLadder.TryBuildOverheadSchedule(
                            station, overhead, extraction.UT0, request.ReferenceUT, out MissionRelaunchSchedule sched, cadence,
                            pins, fromAnchor ? default : mission.RouteLadderBase, mission.Id, buildUT, next: legOn, loopChain: fromAnchor,
                            further: further.Legs))
                    {
                        if (request.Settings.AnnouncesLaunches && !fromAnchor && !double.IsNaN(buildUT))
                            StationLaunchCommitment.Publish(mission.Id, cadence, sched.ResolvedStationLaunches);
                        launch.PhaseLocked = true;
                        launch.RelaunchSchedule = sched;
                        launch.LaterDockLock = legOn != null ? nextLock : default;
                        launch.FurtherDockLocks = further.Readings;
                        launch.PhaseAnchorUT = sched.IsPendingNoLaunch ? sched.NoLaunchScannedUntilUT : sched.FirstLaunchUT;
                        launch.CadenceSeconds = double.IsNaN(sched.MinIntervalSeconds)
                            ? Math.Max(span, cadence)
                            : Math.Max(span, sched.MinIntervalSeconds);
                        launch.OverlapCadenceSeconds = launch.CadenceSeconds;
                        if (!SuppressLogging)
                        {
                            var ic = CultureInfo.InvariantCulture;
                            ParsekLog.InfoRateLimited("Mission", "station-overhead-applied|" + mission.Id + "|" + mission.RouteLadderBase,
                                $"MissionLoopUnit: mission='{mission.Name}' tree={tree?.Id ?? "?"} turns with {extraction.LaunchBodyName}: " +
                                $"[{overhead}] firstLaunch={sched.FirstLaunchUT.ToString("F2", ic)} " +
                                $"spacing={sched.MinSpacingSeconds.ToString("F2", ic)}s cadence={launch.CadenceSeconds.ToString("F2", ic)}s" + legWords, 60.0);
                        }
                        return null;
                    }
                    refusal = LaunchRefusals.NoSchedule;
                    reason = "the schedule did not build";
                }
            }
            // Most loops are no such flight: the launch plan's own line says so.
            if (!SuppressLogging && !(fromAnchor && refusal == LaunchRefusals.NotGroundToOneStation))
                ParsekLog.VerboseRateLimited("Mission", "station-overhead-skip|" + mission.Id,
                    $"MissionLoopUnit: mission='{mission.Name}' tree={tree?.Id ?? "?"} keeps its launch windows: {reason}", 10.0);
            return refusal;
        }
    }
}
