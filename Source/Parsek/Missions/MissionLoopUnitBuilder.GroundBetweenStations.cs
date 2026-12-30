using System;
using System.Collections.Generic;

namespace Parsek
{
    // A flight from one orbiting station down to the ground of the same body and up again to another station
    // (docs/dev/route-and-loop-rules.md, sections 3 and 5): it leaves the first one when that passes over the
    // recorded ground, once a lap, so all of it up to the climb is flown over that ground, and goes round its
    // first low orbit after the climb until the second one is in place (LowOrbitLaunch). Without a round, level
    // one, or to a tilted or stretched station, it waits on the ground instead (GroundWaitLaunch). Back to the
    // station it left it waits for nothing: the pass it left on repeats all of it (SameStationLaunch).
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
            return TimeByTurnedGrid(request, launch, station, low, null, default, FurtherStations.None, " from station to station by the ground",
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
            bool comesBack = ComesBackFromTheGround(trip);
            if (StationNextLock.FocusFor(request.Mission, trip).IsSet || (!comesBack && !double.IsNaN(trip.ReturnDockUT)))
                return null;
            // Stops back at the start station on the way are flown over the ground with the rest.
            double leavesStartUT = double.NegativeInfinity;
            for (int i = 0; i < trip.DestinationIndex; i++)
                if (!trip.Stops[i].OnGround)
                {
                    if (!ReferenceEquals(trip.Stops[i].Station, trip.StartStation) || double.IsNaN(trip.Stops[i].UndockUT))
                        return null;
                    leavesStartUT = trip.Stops[i].UndockUT;
                }
            refusal = LaunchRefusals.StartsAtStation;
            reason = "it does not come down between its two stations";
            double liftoffUT = LastOnTheGround(request, request.StationLock.Meeting.UT, out double standsUT);
            // An undock may give the ship a new identity: the stops then say that it was down.
            if (double.IsNegativeInfinity(liftoffUT) && (double.IsNegativeInfinity(leavesStartUT) || !trip.Stops[0].OnGround))
                return null;
            string body = request.Extraction.LaunchBodyName;
            StationOverhead start = ReadStartPasses(
                request.OriginLock, request.Extraction.UT0, body, source, out _, out refusal, out reason);
            if (start == null)
                return null;
            if (comesBack)
            {
                // One pass brings the station to every place it was met at.
                StationOverhead back = StationOverhead.TryBuild(
                    request.StationLock.Meeting,
                    source.ReadStationOrbit(request.StationLock.Candidate.StationPid, request.StationLock.Candidate.StationGuid),
                    source.BodyRotationOf(body).Value, request.StationLock.BiasSeconds, request.StationLock.ToleranceSeconds,
                    request.StationLock.LeadSeconds, out reason, MissionPeriodicity.LateLimitSecondsFor(station));
                if (back == null || back.IsInTime(request.StationLock.BiasSeconds - request.OriginLock.Match.BiasSeconds))
                    return back != null ? new SameStationLaunch(start, back, body) : null;
                // Pushed, it goes round in another time and comes by sooner or later than the ship is ready for it: the ship
                // stands on the ground until its next pass.
                if (TryReadShipsBesideTheStay(request, standsUT, out LowOrbitCompanions beside, out reason))
                    return new GroundWaitLaunch(start, back, body, standsUT, beside);
                passes = null;
            }
            LowOrbitLaunch low = ReadLowOrbitTo(request, station, Math.Max(liftoffUT, leavesStartUT), start, out refusal, out reason);
            if (low?.Anywhere == true)
                return low;
            // A wait on the ground would take the start station off its place at a stop there after it.
            if (!(leavesStartUT > liftoffUT) && passes != null && passes.MeanGapSeconds <= StationLadder.LoopLongestWaitSeconds)
            {
                if (TryReadShipsBesideTheStay(request, standsUT, out LowOrbitCompanions companions, out reason))
                    return new GroundWaitLaunch(start, passes, body, standsUT, companions);
                refusal = LaunchRefusals.OtherShipInOrbit;
                return null;
            }
            if (low == null)
                return null;
            refusal = LaunchRefusals.StationOutOfReach;
            reason = $"the station it goes to is met at one place of its tilted or stretched orbit alone [{low}]";
            return null;
        }

        // The passes of the start station `originLock` read over the ground recorded below it at the undock.
        private static StationOverhead ReadStartPasses(
            in StationLockResult originLock, double startUT, string body, IStationGeometrySource source,
            out PhaseConstraint origin, out string refusal, out string reason)
        {
            origin = default;
            refusal = LaunchRefusals.StationNotLocked;
            if (!originLock.HaveMeeting || !StationLadder.TryBuildOriginConstraint(originLock, startUT, out origin))
            {
                reason = "the start station gives no timing (state=" + originLock.State + ")";
                return null;
            }
            refusal = LaunchRefusals.BodyTurningUnknown;
            reason = "the body's turning is not known";
            TrajectoryMath.BoundaryFrame.BodyRotation? turning = source.BodyRotationOf(body);
            if (!turning.HasValue)
                return null;
            refusal = LaunchRefusals.NoPassOverTheSite;
            StationOverhead start = StationOverhead.TryBuild(
                originLock.Meeting, source.ReadStationOrbit(originLock.Candidate.StationPid, originLock.Candidate.StationGuid),
                turning.Value, originLock.Match.BiasSeconds, MissionPeriodicity.ToleranceSecondsFor(origin, null), 0.0,
                out reason, MissionPeriodicity.LateLimitSecondsFor(origin));
            // The longest wait of any launch (owner ruling 2026-12-24): past it the flight keeps the timing it had.
            if (start == null || start.MeanGapSeconds <= StationLadder.LoopLongestWaitSeconds)
                return start;
            reason = $"the start station hardly ever passes over the recorded ground as it did [{start}]";
            return null;
        }

        /// <summary>Whether a flight docks in space with the station it left alone, and lands or calls at the ground
        /// on the way. Pure.</summary>
        internal static bool ComesBackFromTheGround(MissionTrip trip)
            => trip != null && trip.StartFocus.IsSet && trip.DestinationIndex < 0 && trip.ReturnFocus.IsSet;

        // What else is up while the ship waits on the ground. A dropped stage in orbit would go round with the ground: a
        // launch that waits leaves it out. False for another ship in orbit (todo STATION-GROUND-STATION).
        private static bool TryReadShipsBesideTheStay(
            in LaunchPlanRequest request, double standsUT, out LowOrbitCompanions companions, out string reason)
        {
            companions = new LowOrbitCompanions();
            reason = null;
            IReadOnlyList<Recording> committed = request.Committed;
            uint ship = ShipThatDocks(request).VesselPersistentId;
            HashSet<int> hidden = HiddenAtTheStation(request);
            bool knowsLoneStands = request.Settings.KnowsLoneStands;
            bool IsUp(Recording rec) => rec.StartUT < standsUT && rec.EndUT > standsUT + 1.0
                && !StandsOnTheGround(new List<int> { 0 }, standsUT, new[] { rec }, knowsLoneStands);
            foreach (int m in request.MemberWindowByIndex.Keys)
                if (!hidden.Contains(m) && !committed[m].IsDebris && committed[m].VesselPersistentId != ship && IsUp(committed[m]))
                {
                    reason = $"'{committed[m].VesselName}' is in orbit while the ship waits on the ground";
                    return false;
                }
            var stages = new HashSet<Recording>(CollectLoopRiders(committed, request.MemberIndices, request.Tree));
            for (int i = 0; i < committed.Count; i++)
                if (stages.Contains(committed[i]) && IsUp(committed[i]))
                    companions.AddComesDown(i);
            return true;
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
