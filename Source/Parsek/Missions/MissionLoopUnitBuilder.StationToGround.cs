using System.Collections.Generic;

namespace Parsek
{
    // A flight from an orbiting station down to the ground of the same body, to a base or a landing place, that meets no
    // station after it left (docs/dev/route-and-loop-rules.md, sections 3 and 5). It leaves when the station passes over
    // the recorded ground as it did, once a lap, and all of it is flown over that ground: the ship leaves the station
    // where that stands and comes down on its place. What it stood docked on the ground may be left out.
    internal static partial class MissionLoopUnitBuilder
    {
        /// <summary>Times such a flight, a loop from its own anchor and a route from its chain's base. A refusal
        /// leaves it the timing it had; its reason is on one rate-limited line.</summary>
        internal static string TimeByStationToGround(in LaunchPlanRequest request, LaunchPlan launch)
        {
            // A loop has a trip of its own only where a second station times it.
            MissionTrip trip = request.Trip ?? request.ReadTrip;
            if (trip == null || trip.Problem != null)
                return LaunchRefusals.TripNotRead;
            if (!trip.StartFocus.IsSet)
                return LaunchRefusals.StartsAtNoStation;
            if (request.Settings.FollowsEarlierRules)
                return LaunchRefusals.TimedAsBefore;
            bool fromAnchor = request.Settings.CountsFromItsAnchor;
            if (!fromAnchor && request.Mission.RouteLadderBaseDeferred)
                return LaunchRefusals.BaseDeferred;
            SameStationLaunch grid = ReadStationToGround(
                request, trip, out PhaseConstraint station, out double undockUT, out string refusal, out string reason);
            if (grid != null)
            {
                // A stay left out moves what comes after it: the undock, the one thing that is timed, comes before all of them.
                MissionRelaunchSchedule.StayCuts stayCuts = request.LeavesDockedTimeOut && request.LeadCuts == 0
                    && MissionRelaunchSchedule.StayCuts.Refuse(
                        request.DockedCuts, 0, false, undockUT, request.SpanStartUT, request.SpanEndUT) == null
                        ? new MissionRelaunchSchedule.StayCuts(request.DockedCuts, 0, request.Span) : null;
                if (TimeByTurnedGrid(request, launch, station, grid, null, default, FurtherStations.None,
                        " from its station down to the ground", fromAnchor || request.Settings.KeepsLaunchChain, stayCuts, undockUT))
                    return null;
                refusal = LaunchRefusals.NoSchedule;
                reason = "the schedule did not build";
            }
            if (!SuppressLogging && refusal != LaunchRefusals.NotGroundToOneStation)
                ParsekLog.VerboseRateLimited("Mission", "station-to-ground-skip|" + request.Mission.Id,
                    $"MissionLoopUnit: mission='{request.Mission.Name}' tree={request.Tree?.Id ?? "?"} is not timed from its " +
                    $"station down to the ground: {reason}", 10.0);
            return refusal;
        }

        private static SameStationLaunch ReadStationToGround(
            in LaunchPlanRequest request, MissionTrip trip, out PhaseConstraint station, out double undockUT,
            out string refusal, out string reason)
        {
            station = default;
            undockUT = trip.StartUndockUT;
            string body = request.Extraction.LaunchBodyName;
            refusal = LaunchRefusals.MeetsAStationLater;
            reason = "it meets a station after the one it leaves";
            if (trip.Stops.Exists(s => !s.OnGround))
                return null;
            // The ground it comes down on and the station it left, round the same body, are all that has to be in place.
            refusal = LaunchRefusals.NotGroundToOneStation;
            reason = "not a flight from one station to the ground of the same body";
            if (request.Extraction.Support != Support.Supported
                || !StationOverhead.IsGroundLaunchToStation(request.Extraction.Constraints, body, out _))
                return null;
            refusal = LaunchRefusals.LeavesTheBody;
            reason = "the flight leaves " + body;
            if (!StaysAt(body, request.Committed, request.MemberIndices))
                return null;
            refusal = LaunchRefusals.StationNotLocked;
            reason = "no station can be read";
            if (!(request.Bodies is IStationGeometrySource source))
                return null;
            StationLockResult originLock = request.OriginRead ? request.OriginLock : StationOriginLock.Read(
                trip, request.Tree, MissionMemberWindows.ComputeTimingMemberWindows(request.MemberWindowByIndex, request.Committed), source);
            StationOverhead start = ReadStartPasses(
                originLock, request.Extraction.UT0, body, source, out station, out refusal, out reason);
            if (start == null)
                return null;
            if (RarerThanWaiting(start, source.BodyRotationOf(body).Value.RotationPeriod, station.PeriodSeconds,
                    MissionPeriodicity.ToleranceSecondsFor(station, null), out reason))
            {
                refusal = LaunchRefusals.RarerThanWaiting;
                return null;
            }
            return new SameStationLaunch(start, null, body);
        }
    }
}
