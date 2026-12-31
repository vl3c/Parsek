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
            if (!RarerThanWaiting(overhead, body.Value.RotationPeriod, station.PeriodSeconds, stationLock.ToleranceSeconds, out reason))
                return overhead;
            refusal = LaunchRefusals.RarerThanWaiting;
            return null;
        }

        // Whether a station with a lap of `lapSeconds` passes the turned flight more rarely than it is at its recorded place on
        // a whole turn of the body.
        private static bool RarerThanWaiting(
            StationOverhead overhead, double rotationSeconds, double lapSeconds, double toleranceSeconds, out string reason)
        {
            double unturned = StationOverhead.UnturnedMeanGapSeconds(rotationSeconds, lapSeconds, toleranceSeconds);
            bool rarer = !(overhead.MeanGapSeconds <= unturned);
            var ic = CultureInfo.InvariantCulture;
            reason = !rarer ? null : $"the station's orbit is too tilted or stretched to turn the flight [{overhead}] " +
                $"gap={overhead.MeanGapSeconds.ToString("F0", ic)}s unturned={unturned.ToString("F0", ic)}s";
            return rarer;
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
                : request.StationLock.ReadUT > 0.0 ? request.StationLock.ReadUT
                : request.Bodies is ILaunchClock clock ? clock.NowUT : double.NaN;

        /// <summary>
        /// Times a flight from the ground to a station by the station's passes
        /// (<see cref="ReadStationOverhead"/>), and by the station it flies on to when it names one
        /// (<see cref="ReadGroundLegOn"/>), its chain counted from the route's base like a station
        /// ladder's, or from a loop's own switch-on (<see cref="LaunchSettings.CountsFromItsAnchor"/>).
        /// A refusal (one rate-limited line names why) leaves the flight its windows.
        /// </summary>
        internal static string TimeByStationOverhead(in LaunchPlanRequest request, LaunchPlan launch)
            => TimeByStationOverhead(request, launch, false);

        // `onTrial`: from the recorded flight on, whatever launched since, and nothing is announced or carried on.
        private static string TimeByStationOverhead(in LaunchPlanRequest request, LaunchPlan launch, bool onTrial)
        {
            if (!request.Settings.TurnsGroundLaunch)
                return LaunchRefusals.GroundLaunchNotTurned;
            if (request.OriginRead)
                return LaunchRefusals.StartsAtStation;
            Mission mission = request.Mission;
            RecordingTree tree = request.Tree;
            ConstraintExtraction extraction = request.Extraction;
            string refusal, reason;
            bool fromAnchor = request.Settings.CountsFromItsAnchor;
            if (!onTrial && !fromAnchor && mission.RouteLadderBaseDeferred)
            {
                refusal = LaunchRefusals.BaseDeferred;
                reason = "base deferred (no usable UT for the route's cursors yet)";
            }
            else
            {
                MissionRelaunchSchedule.StayCuts stayCuts = StayCutsAfterTheStation(request, out double undockUT);
                StationOverhead overhead = ReadStationOverhead(
                    extraction, request.StationLock, request.Committed, request.MemberIndices, request.LeavesDockedTimeOut && stayCuts == null,
                    request.Bodies as IStationGeometrySource, out PhaseConstraint station, out refusal, out reason);
                if (overhead != null)
                {
                    LandingAfterLaps landing = ReadLandingAfterTheStations(request);
                    StationLegOn legOn = ReadGroundLegOn(
                        request, landing, out StationLockResult nextLock, out FurtherStations further, out string legWords);
                    if (TimeByTurnedGrid(request, launch, station, overhead, legOn, nextLock, further, legWords, !onTrial, stayCuts, undockUT,
                            legOn != null ? landing : null, onTrial))
                        return null;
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

        // The launches of a flight from the ground on the steps of `grid`, counted from the route's base like
        // a station ladder's or from a loop's own switch-on. `keepsChain` false: a route that takes over from
        // an earlier clock starts its chain at the first launch. `stayCuts`: docked time every launch leaves out, all of it
        // after `lastTimedEventUT`. `landing`: what waits for its place after the stations. `onTrial` as above. False when the
        // schedule does not build.
        private static bool TimeByTurnedGrid(
            in LaunchPlanRequest request, LaunchPlan launch, in PhaseConstraint station, ITurnedLaunchGrid grid,
            StationLegOn legOn, in StationLockResult nextLock, FurtherStations further, string words, bool keepsChain,
            MissionRelaunchSchedule.StayCuts stayCuts = null, double lastTimedEventUT = double.NaN, LandingAfterLaps landing = null, bool onTrial = false)
        {
            Mission mission = request.Mission;
            double cadence = ScheduleSpacing(mission, stayCuts, request.CadenceSeconds), span = request.Span;
            bool fromAnchor = request.Settings.CountsFromItsAnchor;
            double startUT = fromAnchor ? request.Extraction.UT0 : double.NaN, buildUT = onTrial ? double.NaN : BuildClockUT(request);
            IReadOnlyList<StationCommittedLaunch> pins = keepsChain ? StationLaunchCommitment.For(mission.Id, cadence, startUT, ChainOf(request.Settings)) : null;
            if (pins == null && keepsChain && !fromAnchor && mission.RouteLadderNextSet)
                pins = new[] { mission.RouteLadderNext };
            if (!StationLadder.TryBuildOverheadSchedule(
                    station, grid, request.Extraction.UT0, onTrial ? request.SpanEndUT : request.ReferenceUT, out MissionRelaunchSchedule sched, cadence,
                    pins, fromAnchor || !keepsChain ? default : mission.RouteLadderBase, mission.Id, buildUT, next: legOn,
                    loopChain: fromAnchor, spanSeconds: span, further: further.Legs, undocks: ReadUndocks(request, landingWaits: landing != null),
                    stayCuts: stayCuts, lastTimedEventUT: lastTimedEventUT, landing: landing))
                return false;
            if (request.Settings.AnnouncesLaunches && !fromAnchor && !double.IsNaN(buildUT))
                StationLaunchCommitment.Publish(mission.Id, cadence, sched.ResolvedStationLaunches);
            launch.PhaseLocked = true;
            launch.RelaunchSchedule = sched;
            launch.LaterDockLock = legOn != null ? nextLock : default;
            launch.FurtherDockLocks = further.Readings;
            launch.PhaseAnchorUT = sched.IsPendingNoLaunch ? sched.NoLaunchScannedUntilUT : sched.FirstLaunchUT;
            // Launches that leave docked time out as they need to follow each other sooner than a recorded run.
            launch.CadenceSeconds = Math.Max(
                (grid as TurnedStationsLaunch)?.LetsDockedStaysOut == true ? 0.0 : PlayedSpan(stayCuts, span), double.IsNaN(sched.MinIntervalSeconds) ? cadence : sched.MinIntervalSeconds);
            launch.OverlapCadenceSeconds = OneShipAtATime(launch.CadenceSeconds, span);
            if (!SuppressLogging)
            {
                var ic = CultureInfo.InvariantCulture;
                ParsekLog.InfoRateLimited("Mission", "station-overhead-applied|" + mission.Id + "|" + mission.RouteLadderBase,
                    $"MissionLoopUnit: mission='{mission.Name}' tree={request.Tree?.Id ?? "?"} turns with {request.Extraction.LaunchBodyName}: " +
                    $"[{grid}] firstLaunch={sched.FirstLaunchUT.ToString("F2", ic)} " +
                    $"spacing={sched.MinSpacingSeconds.ToString("F2", ic)}s cadence={launch.CadenceSeconds.ToString("F2", ic)}s" + words, 60.0);
            }
            return true;
        }
    }
}
