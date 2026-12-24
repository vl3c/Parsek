using System;
using System.Collections.Generic;

namespace Parsek
{
    // A flight from one orbiting station down to the ground of the same body and up again to another station
    // (docs/dev/route-and-loop-rules.md, sections 3 and 5): it leaves the first one when that passes over the
    // recorded ground, once a lap, so all of it up to the climb is flown over that ground, and goes round its
    // first low orbit after the climb until the second one is in place (LowOrbitLaunch). Without a round, level
    // one, or to a tilted or stretched station, it waits on the ground instead (GroundWaitLaunch).
    internal static partial class MissionLoopUnitBuilder
    {
        // The last landed sample stands up to a sample interval before the lift-off.
        private const double StandsBeforeLiftoffSeconds = 2.0;

        /// <summary>Times such a flight, a loop from its own anchor and a route from its chain's base. A refusal
        /// leaves it the timing it had; its reason is on one rate-limited line.</summary>
        internal static string TimeByGroundBetweenStations(in LaunchPlanRequest request, LaunchPlan launch)
        {
            if (!request.OriginRead)
                return LaunchRefusals.StartsAtNoStation;
            bool fromAnchor = request.Settings.CountsFromItsAnchor;
            if (!fromAnchor && request.Mission.RouteLadderBaseDeferred)
                return LaunchRefusals.BaseDeferred;
            LowOrbitMeeting low = ReadGroundBetweenStations(request, out PhaseConstraint station, out string refusal);
            if (low == null)
                return refusal;
            return TimeByTurnedGrid(request, launch, station, low, null, default, " from station to station by the ground",
                fromAnchor || request.Settings.KeepsLaunchChain) ? null : LaunchRefusals.NoSchedule;
        }

        /// <summary>The launches of such a flight, or null with <paramref name="refusal"/>.</summary>
        private static LowOrbitMeeting ReadGroundBetweenStations(
            in LaunchPlanRequest request, out PhaseConstraint station, out string refusal)
        {
            LowOrbitMeeting low = TryReadGroundBetweenStations(request, out station, out refusal, out string reason);
            if (low == null && !SuppressLogging && refusal != LaunchRefusals.NotGroundToOneStation)
                ParsekLog.VerboseRateLimited("Mission", "ground-between-stations-skip|" + request.Mission.Id,
                    $"MissionLoopUnit: mission='{request.Mission.Name}' tree={request.Tree?.Id ?? "?"} is not timed from " +
                    $"station to station by the ground: {reason}", 10.0);
            return low;
        }

        private static LowOrbitMeeting TryReadGroundBetweenStations(
            in LaunchPlanRequest request, out PhaseConstraint station, out string refusal, out string reason)
        {
            var source = request.Bodies as IStationGeometrySource;
            station = default;
            refusal = LaunchRefusals.TimedAsBefore;
            reason = "it finishes a run it began on its earlier launches";
            if (request.Settings.FollowsEarlierRules)
                return null;
            // What has to be in place is what a flight from the ground to a station needs, and the start station.
            StationOverhead passes = ReadStationOverhead(
                request.Extraction, request.StationLock, request.Committed, request.MemberIndices,
                request.LeavesDockedTimeOut, source, out station, out refusal, out reason);
            if (passes == null && refusal != LaunchRefusals.NoPassOverTheSite && refusal != LaunchRefusals.RarerThanWaiting)
                return null;
            MissionTrip trip = request.Trip;
            refusal = LaunchRefusals.FliesOnToAnotherStation;
            reason = "it meets a station more than once, or a third one";
            if (StationNextLock.FocusFor(request.Mission, trip).IsSet || !double.IsNaN(trip.ReturnDockUT))
                return null;
            for (int i = 0; i < trip.DestinationIndex; i++)
                if (!trip.Stops[i].OnGround)
                    return null;
            refusal = LaunchRefusals.StartsAtStation;
            reason = "it does not come down between its two stations";
            double liftoffUT = LastOnTheGround(request, request.StationLock.Meeting.UT, out double standsUT);
            if (double.IsNegativeInfinity(liftoffUT))
                return null;
            refusal = LaunchRefusals.StationNotLocked;
            StationLockResult originLock = request.OriginLock;
            if (!originLock.HaveMeeting || !StationLadder.TryBuildOriginConstraint(originLock, request.Extraction.UT0, out PhaseConstraint origin))
            {
                reason = "the start station gives no timing (state=" + originLock.State + ")";
                return null;
            }
            refusal = LaunchRefusals.NoPassOverTheSite;
            string body = request.Extraction.LaunchBodyName;
            StationOverhead start = StationOverhead.TryBuild(
                originLock.Meeting, source.ReadStationOrbit(originLock.Candidate.StationPid, originLock.Candidate.StationGuid),
                source.BodyRotationOf(body).Value, originLock.Match.BiasSeconds, MissionPeriodicity.ToleranceSecondsFor(origin, null), 0.0,
                out reason, MissionPeriodicity.LateLimitSecondsFor(origin));
            if (start == null)
                return null;
            if (!(start.UsableShare > 0.0))
            {
                reason = $"the start station's orbit is too tilted or stretched to leave it over the recorded ground [{start}]";
                return null;
            }
            LowOrbitLaunch low = ReadLowOrbitTo(request, station, liftoffUT, start, out refusal, out reason);
            if (low?.Anywhere == true)
                return low;
            if (passes?.UsableShare > 0.0)
                return new GroundWaitLaunch(start, passes, source.BodyRotationOf(body).Value.RotationPeriod, standsUT);
            if (low == null)
                return null;
            refusal = LaunchRefusals.StationOutOfReach;
            reason = $"the station it goes to is met at one place of its tilted or stretched orbit alone [{low}]";
            return null;
        }

        // The recorded end of the last time the ship that docks was on the ground before `beforeUT`; negative
        // infinity for a ship that never was. `standsUT`: an instant at which it surely still stands there.
        private static double LastOnTheGround(in LaunchPlanRequest request, double beforeUT, out double standsUT)
        {
            standsUT = double.NaN;
            uint ship = ShipThatDocks(request).VesselPersistentId;
            double last = double.NegativeInfinity;
            foreach (int m in request.MemberIndices)
            {
                List<TrackSection> sections = request.Committed[m].VesselPersistentId == ship ? request.Committed[m].TrackSections : null;
                for (int s = 0; s < (sections?.Count ?? 0); s++)
                    if ((sections[s].environment == SegmentEnvironment.SurfaceStationary
                            || sections[s].environment == SegmentEnvironment.SurfaceMobile) && sections[s].endUT < beforeUT
                        && sections[s].endUT > last)
                    {
                        last = sections[s].endUT;
                        standsUT = Math.Max(sections[s].startUT, last - StandsBeforeLiftoffSeconds);
                    }
            }
            return last;
        }
    }
}
