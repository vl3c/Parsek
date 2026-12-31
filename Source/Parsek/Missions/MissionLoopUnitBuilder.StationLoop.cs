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
        /// copies side by side like one the player set. It does not (the planner's choice, the owner may
        /// change it): such a loop flies one ship after the other.</summary>
        internal static readonly bool UntouchedIntervalAsksForCopies = false;

        /// <summary>True when <paramref name="mission"/>, repeated every
        /// <paramref name="overlapCadenceSeconds"/>, flies copies of itself side by side. Pure.</summary>
        internal static bool CopiesOverlap(
            Mission mission, double overlapCadenceSeconds, double spanSeconds, bool untouchedAsks)
        {
            return overlapCadenceSeconds < spanSeconds && (untouchedAsks || !IsUntouchedInterval(mission));
        }

        /// <summary>True for an interval nobody set: the one a mission is made with, or Auto. Pure.</summary>
        internal static bool IsUntouchedInterval(Mission mission)
            => mission.LoopTimeUnit == LoopTimeUnit.Auto
                || (mission.LoopTimeUnit == LoopTimeUnit.Sec
                    && mission.LoopIntervalSeconds == LoopTiming.UntouchedLoopIntervalSentinel);

        /// <summary>
        /// The stations a loop's launches wait for: <paramref name="read"/> when the flight leaves a
        /// station in orbit or a base, or the ground, and docks with two of them one after the other or twice with one
        /// (<see cref="MissionTrip.BackAtDestinationIndex"/>), or leaves a station in orbit and comes back to it, else null with
        /// <paramref name="refusal"/> (null for a flight that is no such trip; one from the ground to a
        /// single station needs no trip to be timed). A flight that begins in space and docks with Station A
        /// first, as one does whose rows the player left alone, starts there
        /// (<see cref="MissionTrip.FromFirstStation"/>). A loop asked for more often than its flight is long
        /// flies copies side by side, and launches that wait for the start station cannot overlap: it
        /// keeps its copies. Pure.
        /// </summary>
        internal static MissionTrip LoopTripOf(MissionTrip read, bool copiesOverlap, out string refusal)
        {
            refusal = null;
            read = read?.FromFirstStation();
            if (read == null || !read.DestinationFocus.IsSet && !read.ReturnFocus.IsSet
                || !read.StartFocus.IsSet && !read.StartOnGround && !WaitsForNext(read) && !GoesOnPastTheGround(read))
                return null;
            refusal = read.Problem != null ? LaunchRefusals.TripNotRead
                : copiesOverlap ? LaunchRefusals.CopiesOverlap : null;
            return refusal == null ? read : null;
        }

        /// <summary>
        /// True when the reading of a loop's destination times it: the station is the one thing the
        /// flight waits for (a landing or a moon on the way needs more than two stations in place) and it
        /// is in place, live or as recorded. A <paramref name="trip"/> that
        /// starts at no station has to leave the ground, and waits for its launch site too. Pure.
        /// </summary>
        internal static bool TimesByDestination(
            in ConstraintExtraction focused, in StationLockResult destination, MissionTrip trip = null)
        {
            if (focused.Support != Support.Supported || !focused.RendezvousFocusApplied
                || destination.State != StationLockState.Locked)
                return false;
            if (trip != null && !trip.StartFocus.IsSet)
                return !GoesOnPastTheGround(trip) && StationOverhead.IsGroundLaunchToStation(focused.Constraints, focused.LaunchBodyName, out _);
            for (int i = 0; i < (focused.Constraints?.Count ?? 0); i++)
                if (focused.Constraints[i].Kind != ConstraintKind.VesselOrbital)
                    return false;
            return true;
        }

        /// <summary>
        /// True when a flight that starts at a station, or docks with two, can be timed by every station it docks with,
        /// though more than they have to be in place: between a planet's station and one round its moon, or from the first
        /// to the moon and back to it (<see cref="ReadMoonMeeting"/>), and from a start station by the ground of one body
        /// between two of its stations, as a loop, or back to the first (<see cref="ReadGroundBetweenStations"/>).
        /// <paramref name="read"/> has everything but the start station.
        /// </summary>
        private static bool MeetsBothStations(
            LaunchPlanRequest read, IReadOnlyDictionary<int, GhostPlaybackLogic.LoopUnit.MemberWindow> timingWindows)
        {
            bool startsAtStation = read.Trip.StartFocus.IsSet;
            if (read.Settings.FollowsEarlierRules || (!startsAtStation && !FocusAfterTheFirst(read).IsSet))
                return false;
            if (startsAtStation)
                read.OriginLock = StationOriginLock.Read(read.Trip, read.Tree, timingWindows, read.Bodies as IStationGeometrySource);
            read.OriginRead = startsAtStation;
            return LandsFromItsStations(read)
                || (read.Extraction.RendezvousFocusApplied && CallsAtTheGroundOnTheWay(read) && ReadGroundOnTheWay(read, out _, out _) != null)
                || (read.Extraction.RendezvousFocusApplied && ReadMoonMeeting(read, out _, out _, out _, out _, out _, out _) != null)
                || (startsAtStation && (read.Settings.CountsFromItsAnchor || ComesBackFromTheGround(read.Trip))
                    && ReadGroundBetweenStations(read, out _, out _) != null);
        }

        // A loop from one orbiting station to another that comes down after the last one: a landing that waits for its place
        // leaves the stations alone to be timed.
        private static bool LandsFromItsStations(in LaunchPlanRequest read)
        {
            if (!read.OriginRead || !read.Settings.CountsFromItsAnchor || !read.OriginLock.HaveMeeting || !read.StationLock.HaveMeeting
                || !read.HasDestinationStation || read.OriginLock.Meeting.BodyName != read.StationLock.Meeting.BodyName)
                return false;
            string body = read.Extraction.LaunchBodyName;
            return TimesByDestination(WithoutTheGround(read.Extraction, body), read.StationLock, read.Trip) && ReadLandingFromAStation(read) != null;
        }

        private static bool IsTheGroundOf(in PhaseConstraint c, string body)
            => c.Kind == ConstraintKind.Rotation && string.Equals(c.BodyName, body, StringComparison.Ordinal);

        private static ConstraintExtraction WithoutTheGround(ConstraintExtraction extraction, string body)
        {
            extraction.Constraints = extraction.Constraints?.FindAll(c => !IsTheGroundOf(c, body));
            return extraction;
        }

        // The landing of such a flight; null for one that calls at the ground before its last station too.
        private static LandingAfterLaps ReadLandingFromAStation(in LaunchPlanRequest request)
        {
            string body = request.Extraction.LaunchBodyName;
            if (!request.OriginRead || !request.StationLock.HaveMeeting || request.StationLock.Meeting.BodyName != body)
                return null;
            LaunchPlanRequest inSpace = request;
            inSpace.Extraction = WithoutTheGround(request.Extraction, body);
            LandingAfterLaps landing = ReadLandingAfterTheStations(inSpace);
            double startUT = request.Extraction.UT0;
            return landing == null || request.Extraction.Constraints.Exists(
                    c => IsTheGroundOf(c, body) && startUT + c.PhaseOffsetSeconds <= landing.Wait.HoldUT)
                || !TryReadShipsAwayFromTheGround(request, body, landing, out _, out _) ? null : landing;
        }

        /// <summary>
        /// The launches of a loop between two orbiting stations: turned with the stations it leaves
        /// (<see cref="TimeByTurnedStations"/>), or, where no turn fits, it leaves the real start station in its recorded place,
        /// waits docked there in whole laps until the destination is where it was, and never circles.
        /// On the way to a third station it waits docked at the destination too (<see cref="ReadWayOn"/>), and
        /// where it flies on in space it leaves a station when that one is where it left it (<see cref="StationUndock"/>).
        /// Counted from the loop's own switch-on. When the two never line up or too rarely, it flies the
        /// closest launch of 20 years. Every refusal is logged with its reason: the destination alone then times it.
        /// </summary>
        private static string TimeLoopByBothStations(in LaunchPlanRequest request, LaunchPlan launch)
        {
            Mission mission = request.Mission;
            var ic = CultureInfo.InvariantCulture;
            string refusal = LaunchRefusals.StationsNotTimed;
            ConstraintExtraction stations = request.Extraction;
            stations.Constraints = stations.Constraints != null ? new List<PhaseConstraint>(stations.Constraints) : null;
            // Its landing place is brought back by a wait of its own.
            LandingAfterLaps landing = ReadLandingFromAStation(request);
            if (landing != null)
                stations = WithoutTheGround(stations, request.Extraction.LaunchBodyName);
            if (StationLadder.TryApplyLadderRoles(ref stations, request.OriginLock, out string reason))
            {
                if (TimeByTurnedStations(request, launch, stations.Constraints.Find(c => c.Role == StationRole.Destination), landing))
                    return null;
                double cadence = request.CadenceSeconds, buildUT = BuildClockUT(request);
                string wayOn = ReadWayOn(
                    request, ref stations, out StationLockResult nextLock, out StationLadderStay stay, out StationLadderCoast coastOn,
                    out FurtherStations further);
                MissionRelaunchSchedule sched = StationLadder.TryBuildLoopSchedule(
                    stations.Constraints, stations.UT0, request.ReferenceUT, cadence, mission.Id, out reason,
                    stay, coastOn, committedLaunches: StationLaunchCommitment.For(mission.Id, cadence, stations.UT0, ChainOf(request.Settings)), buildUT: buildUT,
                    further: further.Legs, undocks: ReadUndocks(request, landingWaits: landing != null), landing: landing);
                if (sched != null)
                {
                    launch.PhaseLocked = true;
                    launch.RelaunchSchedule = sched;
                    launch.LaterDockLock = nextLock;
                    launch.FurtherDockLocks = further.Readings;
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
                            $"kept={sched.CommittedLaunchesKept.ToString(ic)}" + (wayOn != null ? " next=" + wayOn : ""), 60.0);
                    return null;
                }
                refusal = LaunchRefusals.NoSchedule;
            }
            if (!SuppressLogging)
                ParsekLog.InfoRateLimited("Mission", "station-loop-skip|" + mission.Id + "|" + refusal,
                    $"MissionLoopUnit: mission='{mission.Name}' tree={request.Tree?.Id ?? "?"} loops by its destination alone: {reason}",
                    60.0);
            return refusal;
        }

        /// <summary>
        /// The leg of a loop on from its destination to a third station: that station, as the flight knows it
        /// (<see cref="StationsAsFlown"/>), put into the ladder set, and where the ship can wait for it (docked
        /// at the destination, and on the coast after), and every leg after it
        /// (<see cref="ReadFurtherLegs"/>). One with no orbit to read is met by no wait, and new
        /// launches fly on as recorded. Everything is left unset when its dock cannot be told, when the ship calls at the ground on its way
        /// there, and when a wait would take a station it comes back to off its place. The answer is the log's
        /// words, null for a flight that flies on to no third station.
        /// </summary>
        private static string ReadWayOn(
            in LaunchPlanRequest request, ref ConstraintExtraction stations,
            out StationLockResult nextLock, out StationLadderStay stay, out StationLadderCoast coastOn,
            out FurtherStations further)
        {
            further = FurtherStations.None;
            nextLock = default;
            stay = default;
            coastOn = null;
            MissionTrip trip = request.Trip;
            StationLockFocus next = StationNextLock.FocusFor(request.Mission, trip);
            // Only back to the start station, straight from the destination.
            bool back = !next.IsSet && trip.ReturnFocus.IsSet && trip.DestinationIndex + 1 < trip.Stops.Count
                && trip.Stops[trip.DestinationIndex + 1].DockUT == trip.ReturnDockUT;
            if (back)
                next = trip.ReturnFocus;
            if (!next.IsSet)
                return null;
            string words = next.StationPid.ToString(CultureInfo.InvariantCulture) + " ";
            StationLockResult reading = StationNextLock.Read(
                next, request.Tree, MissionMemberWindows.ComputeTimingMemberWindows(request.MemberWindowByIndex, request.Committed),
                request.Committed, request.Bodies as IStationGeometrySource);
            bool inPlace = reading.LiveRead && reading.Match.Class == StationOrbitClass.Match;
            words += inPlace ? (reading.AsRecorded ? "in its recorded place" : "in place") : reading.LiveRead ? reading.Match.Class.ToString() : reading.State + " (" + reading.Reason + ")";
            // Its dock cannot be told from the recording: no later reading can change that.
            if (!reading.HaveCandidate || !request.StationLock.HaveMeeting)
                return words + " as recorded";
            LapsBesideOtherShips beside = ShipsBeside(
                request, FindMemberIndex(request.Committed, request.MemberIndices, reading.Candidate.Carrier));
            string noStay = ReadWaitAtDestination(request, beside, out stay);
            coastOn = ReadCoastBack(
                request.Committed, request.MemberIndices, request.Tree, reading, request.StationLock.Meeting,
                request.SpanStartUT, request.SpanEndUT, request.Bodies, out string noCoast, beside);
            if (back)
            {
                nextLock = StationLadder.TryAppendReturnConstraint(ref stations, reading) ? reading : default;
                if (!nextLock.HaveCandidate)
                {
                    stay = default;
                    coastOn = null;
                }
                return words + $" stay=[{(noStay == null ? stay.ToString() : "none: " + noStay)}]" +
                    $" coast=[{(coastOn != null ? coastOn.ToString() : "none: " + noCoast)}]";
            }
            FurtherStations after = ReadFurtherLegs(request, next, reading, fromGround: false, HasLaps(stay) || coastOn != null);
            if (!after.MayWait)
            {
                stay = default;
                coastOn = null;
                return words + " as recorded" + after.Words;
            }
            // With no orbit to read no wait brings it, so new launches fly on as recorded; the places to
            // wait stay, because a run under way keeps the waits it left with.
            StationLadder.AppendNextConstraint(ref stations, reading, next);
            nextLock = reading;
            further = after;
            return words + (inPlace ? "" : " as recorded") + $" stay=[{(noStay == null ? stay.ToString() : "none: " + noStay)}]" +
                $" coast=[{(coastOn != null ? coastOn.ToString() : "none: " + noCoast)}]" + further.Words;
        }

        // The approaches of a loop whose launches stand on its start station's laps, that station's own first
        // when the drawn part has it (StationApproachPlanBuilder.TryBuildStart).
        private static LoopStationApproachPlan AddStartStation(
            LoopStationApproachPlan approaches, MissionTrip trip, bool asRecorded, Mission mission, RecordingTree tree,
            Dictionary<int, GhostPlaybackLogic.LoopUnit.MemberWindow> memberWindowByIndex, IReadOnlyList<Recording> committed)
        {
            LoopStationApproachPlan start = StationApproachPlanBuilder.TryBuildStart(
                trip, tree, memberWindowByIndex, committed, asRecorded, out string reason);
            if (!SuppressLogging)
                ParsekLog.Info(LoopStationAnchor.Tag,
                    $"MissionLoopUnit: mission='{mission.Name}' tree={tree.Id} start station: " +
                    (start != null ? start.Describe() : reason ?? "?"));
            if (start == null)
                return approaches;
            start.Next = approaches;
            return start;
        }

        /// <summary>Whether <paramref name="trip"/> flies on from its destination to a third station, past no
        /// stop on the ground. Pure.</summary>
        internal static bool WaitsForNext(MissionTrip trip) => trip.WayOnIndex >= 0;

        // From the ground to one station and past a base to another, or to a moon and back to the first: only a launch timed
        // to a moon between them meets both.
        private static bool GoesOnPastTheGround(MissionTrip trip)
            => !trip.StartFocus.IsSet && !trip.StartOnGround && !WaitsForNext(trip) && (trip.NextStationIndex >= 0 || trip.BackAtDestinationIndex >= 0);

        private static string ReadWaitAtDestination(
            in LaunchPlanRequest request, LapsBesideOtherShips beside, out StationLadderStay stay)
            => ReadWaitAt(request, request.Trip.Stops[request.Trip.DestinationIndex], request.StationLock, beside, out stay);
    }
}
