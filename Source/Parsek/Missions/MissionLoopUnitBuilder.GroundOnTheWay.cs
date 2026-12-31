using System;
using System.Collections.Generic;
using System.Linq;

namespace Parsek
{
    // A flight that docks with stations round one body and comes down to the ground of that body between two of those docks
    // (docs/dev/route-and-loop-rules.md, sections 3 to 5): loops and supply routes alike. From a station its path is turned with
    // that station, up to its last orbit, where it waits until the ground is under its way down again (LandingWait). From there
    // on it is flown over that ground, where the ship stands until the station it goes up to passes over it as it did. So it
    // goes on from station to station (TurnedStationsLaunch). From one station by the ground to one other it is timed as
    // before (ReadGroundBetweenStations).
    // So is a flight from the ground over several stations that never lands between them, where it then launches more often than
    // with the turn of its launch.
    internal static partial class MissionLoopUnitBuilder
    {
        /// <summary>Times such a flight, a loop from its own anchor and a route from its chain's base. A refusal
        /// leaves it the timing it had; its reason is on one rate-limited line.</summary>
        internal static string TimeByGroundOnTheWay(in LaunchPlanRequest request, LaunchPlan launch)
        {
            bool byTheGround = CallsAtTheGroundOnTheWay(request);
            if (!byTheGround && !GoesOnFromTheGround(request))
                return LaunchRefusals.NoGroundOnTheWay;
            bool fromAnchor = request.Settings.CountsFromItsAnchor;
            if (!fromAnchor && request.Mission.RouteLadderBaseDeferred)
                return LaunchRefusals.BaseDeferred;
            TurnedStationsLaunch grid = ReadGroundOnTheWay(request, out PhaseConstraint station, out List<StationLockResult> later);
            LaunchPlanRequest by = request;
            if ((grid == null || request.StationLock.State != StationLockState.Locked || request.OriginLock.State == StationLockState.NotMatched)
                && TryGoOnByTheRecordedOnes(request, out by))
            {
                grid = ReadGroundOnTheWay(by, out station, out later);
                later = ReadLaterStations(request);
            }
            if (grid == null)
                return LaunchRefusals.StationsNotTimed;
            if (!byTheGround && LeavesMoreOftenAsLaunched(by))
                return LaunchRefusals.MoreOftenAsLaunched;
            string words = byTheGround ? " from station to station with the ground on the way" : " from the ground and on from station to station";
            if (!TimeByTurnedGrid(by, launch, station, grid, null, default, FurtherStations.None,
                    words, fromAnchor || request.Settings.KeepsLaunchChain))
                return LaunchRefusals.NoSchedule;
            if (later.Count > 0)
            {
                launch.LaterDockLock = later[0];
                launch.FurtherDockLocks = later.GetRange(1, later.Count - 1);
            }
            if (!request.Settings.ReadsStationsAsFlown)
                HoldByLaterStations(request, later);
            return null;
        }

        // A supply route with a station out of its place waits, and goes on by the orbit the recordings left that one on: its
        // ship in the air keeps its run, and its launches stay where they are (rules file section 9). The others are read as
        // they are. False where none is out of its place.
        private static bool TryGoOnByTheRecordedOnes(in LaunchPlanRequest live, out LaunchPlanRequest request)
        {
            request = live;
            if (live.Settings.ReadsStationsAsFlown || live.Settings.FollowsEarlierRules || live.Trip == null || !(live.Bodies is IStationGeometrySource))
                return false;
            var windows = MissionMemberWindows.ComputeTimingMemberWindows(live.MemberWindowByIndex, live.Committed);
            StationsAsFlown stations = StationsAsFlown.InPlaceOfTheMoved(live.Mission, live.Tree, live.Trip, live.ReadTrip, windows, live.Committed, live.Bodies);
            if (!stations.ReadsAnyAsRecorded || !TryReadBy(live, stations, windows, out LaunchPlanRequest by))
                return false;
            by.OriginLock = live.OriginRead ? StationOriginLock.Read(live.Trip, live.Tree, windows, stations) : live.OriginLock;
            request = by;
            return true;
        }

        // The real stations of the docks in orbit after the first.
        private static List<StationLockResult> ReadLaterStations(in LaunchPlanRequest request)
        {
            var later = new List<StationLockResult>();
            var windows = MissionMemberWindows.ComputeTimingMemberWindows(request.MemberWindowByIndex, request.Committed);
            foreach (MissionTripStop stop in request.Trip.Stops.FindAll(s => !s.OnGround).Skip(1))
                later.Add(StationNextLock.Read(
                    request.Trip.FocusAt(stop.DockUT), request.Tree, windows, request.Committed, (IStationGeometrySource)request.Bodies));
            return later;
        }

        // A supply route waits for each of its later stations while one is not in its place, and is timed again when one moves.
        private static void HoldByLaterStations(in LaunchPlanRequest request, List<StationLockResult> later)
        {
            for (int i = 0; i < later.Count; i++)
            {
                StationLockMemo.Remember(StationNextLock.MemoKey(request.Mission.Id, i), later[i]);
                StationLoopCancel.ObserveRouteBackingNext(request.Mission, later[i], request.Committed, i);
            }
            StationNextLock.Forget(request.Mission, later.Count);
        }

        /// <summary>The launches of such a flight, or null, the reason on one rate-limited line.</summary>
        private static TurnedStationsLaunch ReadGroundOnTheWay(
            in LaunchPlanRequest request, out PhaseConstraint station, out List<StationLockResult> later)
        {
            TurnedStationsLaunch grid = TryReadGroundOnTheWay(request, out station, out later, out string reason);
            if (grid == null && !SuppressLogging)
                ParsekLog.VerboseRateLimited("Mission", "ground-on-the-way-skip|" + request.Mission.Id,
                    $"MissionLoopUnit: mission='{request.Mission.Name}' tree={request.Tree?.Id ?? "?"} is not timed from station to " +
                    $"station with the ground on the way: {reason}", 10.0);
            return grid;
        }

        // Whether the ship is on the ground between two docks in orbit, or between the station it starts at and the first of
        // several. What it does there is not asked.
        private static bool CallsAtTheGroundOnTheWay(in LaunchPlanRequest request)
        {
            MissionTrip trip = request.Trip;
            if (!request.Settings.LandsAfterItsStations || trip == null || trip.Problem != null || trip.DestinationIndex < 0)
                return false;
            List<MissionTripStop> stops = trip.Stops.FindAll(s => !s.OnGround);
            double leftUT = trip.StartFocus.IsSet ? trip.StartUndockUT : double.NaN;
            if (trip.StartFocus.IsSet && stops.Count < 2)
                return false;
            foreach (MissionTripStop stop in stops)
            {
                if (!double.IsNaN(leftUT) && IsOnTheGroundBetween(request, trip, leftUT, stop.DockUT))
                    return true;
                leftUT = stop.UndockUT;
            }
            return false;
        }

        // Whether the ship goes from the ground to a station and on to another, or back to one.
        private static bool GoesOnFromTheGround(in LaunchPlanRequest request)
        {
            MissionTrip trip = request.Trip;
            return request.Settings.LandsAfterItsStations && request.Settings.TurnsGroundLaunch && !request.OriginRead
                && trip != null && trip.Problem == null && trip.DestinationIndex >= 0 && !trip.StartFocus.IsSet
                && trip.Stops.FindAll(s => !s.OnGround).Count > 1;
        }

        // Launches of both ways that are compared, and how far ahead.
        private const int LaunchesCompared = 12;
        private const double LongestComparedSeconds = 0.5 * StationLadder.LoopLongestWaitSeconds;

        // Such a flight can also keep the turn it launched with (TimeByStationOverhead): it waits docked until the next station is
        // back at its recorded place on that path. Of the two the one that launches more often is flown. Both are counted from the
        // recorded flight on and by the orbits its stations were left on, so every build takes the same one: a real dock pushes a
        // station a little, and a ship in the air cannot change from one to the other.
        private static bool LeavesMoreOftenAsLaunched(in LaunchPlanRequest live)
        {
            LaunchPlan turned = new LaunchPlan(), asLaunched = new LaunchPlan();
            bool quiet = SuppressLogging, quietSchedule = MissionPeriodicity.SuppressLogging;
            SuppressLogging = MissionPeriodicity.SuppressLogging = true;
            int without, with;
            try
            {
                if (!TryReadByTheOrbitsTheyWereLeftOn(live, out LaunchPlanRequest request))
                    return false;
                TurnedStationsLaunch grid = TryReadGroundOnTheWay(request, out PhaseConstraint station, out _, out _);
                if (TimeByStationOverhead(request, asLaunched, true) != null)
                    return false;
                if (grid == null || !TimeByTurnedGrid(request, turned, station, grid, null, default, FurtherStations.None, "", false, onTrial: true))
                    return true;
                double untilUT = request.SpanEndUT + LongestComparedSeconds;
                with = turned.RelaunchSchedule.CountLaunchesThatMeetAll(untilUT, LaunchesCompared, out double lastUT);
                without = asLaunched.RelaunchSchedule.CountLaunchesThatMeetAll(
                    with < LaunchesCompared ? untilUT : lastUT, LaunchesCompared + 1, out _);
            }
            finally
            {
                SuppressLogging = quiet;
                MissionPeriodicity.SuppressLogging = quietSchedule;
            }
            if (!quiet)
                ParsekLog.VerboseRateLimited("Mission", "ground-goes-on|" + live.Mission.Id,
                    $"MissionLoopUnit: mission='{live.Mission.Name}' tree={live.Tree?.Id ?? "?"} turned at each station: {with} launches, " +
                    $"as launched: {without} in that time", 10.0);
            return without > with;
        }

        // The same request with each station where the recordings left it. False when one is not told by them.
        private static bool TryReadByTheOrbitsTheyWereLeftOn(in LaunchPlanRequest live, out LaunchPlanRequest request)
        {
            LaunchPlanRequest compared = live;
            compared.OnlyCompares = true;
            Dictionary<int, GhostPlaybackLogic.LoopUnit.MemberWindow> windows =
                MissionMemberWindows.ComputeTimingMemberWindows(live.MemberWindowByIndex, live.Committed);
            StationsAsFlown left = StationsAsFlown.AllAsLeft(live.Mission, live.Tree, live.Trip, live.ReadTrip, windows, live.Committed, live.Bodies);
            return TryReadBy(compared, left, windows, out request);
        }

        // The same request with its stations read off `stations`. False when the first one is not told by it.
        private static bool TryReadBy(
            in LaunchPlanRequest live, StationsAsFlown stations, Dictionary<int, GhostPlaybackLogic.LoopUnit.MemberWindow> windows,
            out LaunchPlanRequest request)
        {
            request = live;
            request.Bodies = stations;
            StationMeetingCandidate first = live.StationLock.Candidate;
            int at = live.Extraction.Constraints.FindIndex(c => c.Kind == ConstraintKind.VesselOrbital);
            if (at < 0 || !stations.TryGetVesselOrbit(first.StationPid, first.StationGuid, out double lapSeconds, out _))
                return false;
            request.Extraction.Constraints = new List<PhaseConstraint>(live.Extraction.Constraints);
            PhaseConstraint station = request.Extraction.Constraints[at];
            station.PeriodSeconds = lapSeconds;
            request.Extraction.Constraints[at] = station;
            request.StationLock = StationPhaseLock.Apply(
                ref request.Extraction, live.Tree, windows, live.Committed, stations, stations,
                live.Extraction.RendezvousFocusApplied ? live.Trip.LockFocus : StationLockFocus.None);
            return request.StationLock.State == StationLockState.Locked;
        }

        private static bool IsOnTheGroundBetween(in LaunchPlanRequest request, MissionTrip trip, double fromUT, double untilUT)
            => trip.Stops.Exists(s => s.OnGround && s.DockUT > fromUT && s.DockUT < untilUT)
                || TryReadGroundCall(request, fromUT, untilUT, out _);

        // A stay on the ground between two docks in orbit.
        private struct GroundCall
        {
            // The ship that comes down, by its row, and when.
            public int Lander;
            public double ContactUT;
            // The last stay before the climb, by its row, and an instant in it at which the ship surely still stands there. An
            // undock from a base may have given the ship another identity.
            public int Stands;
            public double FromUT, UntilUT, StandsUT;
        }

        // The first landing of a ship after `fromUT` out of an orbit, and its last stay on the ground before `untilUT`.
        private static bool TryReadGroundCall(in LaunchPlanRequest request, double fromUT, double untilUT, out GroundCall call)
        {
            call = new GroundCall { Lander = -1, ContactUT = double.PositiveInfinity, UntilUT = double.NegativeInfinity };
            var rows = new Dictionary<string, List<int>>(StringComparer.Ordinal);
            foreach (int m in request.MemberWindowByIndex.Keys)
                if (request.Committed[m] != null && !request.Committed[m].IsDebris)
                    AddRow(rows, request.Committed[m], m);
            foreach (List<int> ship in rows.Values)
            {
                // A base stands there from before the ship came.
                if (StandsOnTheGround(ship, fromUT, request.Committed, request.Settings.KnowsLoneStands))
                    continue;
                foreach (int m in ship)
                    foreach (TrackSection at in request.Committed[m].TrackSections ?? new List<TrackSection>())
                    {
                        if (at.environment != SegmentEnvironment.SurfaceStationary && at.environment != SegmentEnvironment.SurfaceMobile
                            || at.startUT <= fromUT || at.startUT >= untilUT)
                            continue;
                        if (at.startUT < call.ContactUT)
                        {
                            call.Lander = m;
                            call.ContactUT = at.startUT;
                        }
                        if (at.endUT > call.UntilUT && at.endUT < untilUT)
                        {
                            call.Stands = m;
                            call.FromUT = at.startUT;
                            call.UntilUT = at.endUT;
                            call.StandsUT = Math.Max(at.startUT, at.endUT - StandsBeforeLiftoffSeconds);
                        }
                    }
            }
            return call.Lander >= 0 && !double.IsNegativeInfinity(call.UntilUT);
        }

        private static TurnedStationsLaunch TryReadGroundOnTheWay(
            in LaunchPlanRequest request, out PhaseConstraint station, out List<StationLockResult> later, out string reason)
        {
            station = default;
            later = new List<StationLockResult>();
            reason = "it finishes a run it began on its earlier launches";
            if (request.Settings.FollowsEarlierRules || KeepsRecordedPlacesForTesting)
                return null;
            MissionTrip trip = request.Trip;
            StationLockResult met = request.StationLock, start = request.OriginLock;
            string body = request.Extraction.LaunchBodyName;
            reason = "its stations are not read round one body";
            if (!(request.Bodies is IStationGeometrySource source) || !met.HaveMeeting || met.Meeting.BodyName != body
                || (request.OriginRead && (!start.HaveMeeting || start.Meeting.BodyName != body)))
                return null;
            reason = "it begins neither at a station nor on the ground";
            if (!request.OriginRead && trip.Start != MissionTripStart.Ground && !trip.StartOnGround)
                return null;
            List<MissionTripStop> stops = trip.Stops.FindAll(s => !s.OnGround);
            reason = "it comes back to its start station first";
            if (stops[0].DockUT != trip.Stops[trip.DestinationIndex].DockUT)
                return null;
            reason = "it is timed to more than its stations and the ground";
            List<PhaseConstraint> constraints = request.Extraction.Constraints ?? new List<PhaseConstraint>();
            if (request.Extraction.Support != Support.Supported || constraints.FindAll(c => c.Kind == ConstraintKind.VesselOrbital).Count != 1
                || constraints.Exists(c => c.Kind != ConstraintKind.VesselOrbital && !IsTheGroundOf(c, body)))
                return null;
            station = constraints.Find(c => c.Kind == ConstraintKind.VesselOrbital);
            var round = new StationsRoundOneBody { Source = source, Body = body };
            TrajectoryMath.BoundaryFrame.BodyRotation? turning = source.BodyRotationOf(body);
            reason = "the body does not turn, or it flies elsewhere too";
            if (!turning.HasValue || !turning.Value.Rotates || turning.Value.RotationPeriod == 0.0
                || !StaysAt(body, request.Committed, request.MemberIndices))
                return null;
            round.Turning = turning.Value;

            var way = new WayWithTheGround { Ground = new GroundTurn(body, round.Turning.RotationPeriod), Companions = new LowOrbitCompanions() };
            AddWhatStands(request, way.Companions);
            if (!TryReadWays(request, round, stops, station, way, later, out reason)
                || !TryReadShipsOffTheirGround(request, body, way, out reason))
                return null;
            reason = "a ship of the flight flies on beside the docked one and beside its last orbit too";
            if (way.Landing != null && GoesOnTwice(request, way.Companions, way.Landing))
                return null;
            double spacing = Math.Max(request.CadenceSeconds, request.Span);
            TurnedStationsLaunch grid = TurnedStationsLaunch.TryBuild(
                way.Legs.ToArray(), round.Turning.RotationPeriod, spacing, StationLadder.LoopLongestWaitSeconds, way.Companions, out reason,
                request.Span, RequestedCadence(request.Mission, 0.0), way.Landing, fartherOff: true);
            if (grid != null && request.OriginRead)
                grid.StartStation = StartStationOf(start, body);
            return grid;
        }

        // What the ways of such a flight are read into.
        private sealed class WayWithTheGround
        {
            public GroundTurn Ground;
            public readonly List<TurnedStationsLaunch.Leg> Legs = new List<TurnedStationsLaunch.Leg>();
            public LowOrbitCompanions Companions;
            public LandingAfterLaps Landing;
            // The recorded stretches in which the path does not go with the ground.
            public readonly List<KeyValuePair<double, double>> OffTheGround = new List<KeyValuePair<double, double>>();
            // Where the ship waits with nothing beside it that could.
            public readonly List<double> WaitUTs = new List<double>();
            private double offFromUT = double.NaN;

            public bool OverTheGround => double.IsNaN(offFromUT);

            public void LeavesTheGround(double ut)
            {
                if (OverTheGround)
                    offFromUT = ut;
            }

            public void IsOverTheGroundFrom(double ut)
            {
                if (!OverTheGround)
                    OffTheGround.Add(new KeyValuePair<double, double>(offFromUT, ut));
                offFromUT = double.NaN;
            }
        }

        // The ways from stop to stop. False for one that no turn fits.
        private static bool TryReadWays(
            in LaunchPlanRequest request, in StationsRoundOneBody round, List<MissionTripStop> stops, in PhaseConstraint destination,
            WayWithTheGround way, List<StationLockResult> later, out string reason)
        {
            MissionTrip trip = request.Trip;
            IStationGeometrySource source = round.Source;
            Dictionary<int, GhostPlaybackLogic.LoopUnit.MemberWindow> windows =
                MissionMemberWindows.ComputeTimingMemberWindows(request.MemberWindowByIndex, request.Committed);
            List<StationUndock> undocks = ReadUndocks(request, ofRoutesToo: true, landingWaits: true);
            StationLockResult at = request.OriginLock;
            for (int i = 0; i < stops.Count; i++)
            {
                MissionTripStop left = i > 0 ? stops[i - 1] : null, stop = stops[i];
                StationLockResult to = request.StationLock;
                PhaseConstraint station = destination;
                if (i > 0)
                {
                    reason = "it docks at a station the recording does not tell";
                    StationLockFocus focus = trip.FocusAt(stop.DockUT);
                    if (!focus.IsSet)
                        return false;
                    to = StationNextLock.Read(focus, request.Tree, windows, request.Committed, source);
                    station = StationLadder.NextConstraint(to, request.Extraction.UT0, focus, out bool read);
                    if (!read || !to.HaveMeeting || to.Meeting.BodyName != round.Body)
                        return false;
                    later.Add(to);
                }
                double leftUT = left?.UndockUT ?? (request.OriginRead ? request.OriginLock.Candidate.UT : double.NaN);
                bool byTheGround = !double.IsNaN(leftUT) && IsOnTheGroundBetween(request, trip, leftUT, stop.DockUT);
                if (byTheGround)
                {
                    if (!TryReadWayByTheGround(request, round, windows, undocks, left, stop, at, to, station, way, out reason))
                        return false;
                }
                else
                {
                    StationTurn from = double.IsNaN(leftUT) ? way.Ground : StationTurn.TryBuild(
                        source.ReadStationOrbit(at.Candidate.StationPid, at.Candidate.StationGuid), at.Meeting,
                        left == null ? at.Match.BiasSeconds : StationOriginLock.BiasWhenLeft(at, leftUT, request.Tree, windows, source), leftUT, out reason);
                    reason = "the station it leaves gives no turn";
                    if (from == null || !TryAddLeg(request, round, from, to, station, way.Legs, out reason))
                        return false;
                    if (left != null)
                    {
                        TurnedStationsLaunch.Leg leg = way.Legs[way.Legs.Count - 1];
                        int undock = undocks.FindIndex(u => u.DockUT == left.DockUT);
                        reason = "it has no moment to wait at while docked before it flies on";
                        if (undock < 0 || double.IsNaN(undocks[undock].WaitUT)
                            || !TryReadDockedTime(request, at, undocks[undock], leg.To.PeriodSeconds, way.Companions, ref leg, out reason))
                            return false;
                        way.Legs[way.Legs.Count - 1] = leg;
                        way.LeavesTheGround(leg.WaitUT);
                    }
                    else if (request.OriginRead)
                        way.LeavesTheGround(double.NegativeInfinity);
                }
                at = to;
            }
            return TryReadWayAfterTheLast(request, round, windows, undocks, stops[stops.Count - 1], at, way, out reason);
        }

        // Down from the station `at` read, which the ship left at `left` (null: where the flight begins), and up to the one `to` read.
        private static bool TryReadWayByTheGround(
            in LaunchPlanRequest request, in StationsRoundOneBody round, Dictionary<int, GhostPlaybackLogic.LoopUnit.MemberWindow> windows,
            List<StationUndock> undocks, MissionTripStop left, MissionTripStop stop, in StationLockResult at, in StationLockResult to,
            in PhaseConstraint station, WayWithTheGround way, out string reason)
        {
            double leftUT = left?.UndockUT ?? request.OriginLock.Candidate.UT;
            reason = "its stay on the ground cannot be read";
            if (!TryReadGroundCall(request, leftUT, stop.DockUT, out GroundCall call))
                return false;
            LandingWait down = null;
            if (left == null)
            {
                // It leaves on the station's pass over that ground, and nothing waits on the way down.
                StationOverhead start = ReadStartPasses(
                    request.OriginLock, request.Extraction.UT0, round.Body, round.Source, out _, out _, out reason);
                if (start == null)
                    return false;
                way.Legs.Add(new TurnedStationsLaunch.Leg { From = way.Ground, To = start, BeginsThere = true, WaitUT = double.NaN });
            }
            else if (!way.OverTheGround)
            {
                if (!TryAddWayFrom(request, round, windows, undocks, left, at, way, out reason)
                    || !TryReadWaitBefore(request, round.Body, leftUT, call, out down, out reason))
                    return false;
                way.IsOverTheGroundFrom(LandingAfterLaps.TurnsFromUTOf(down));
                if (!TryReadShipsBesideTheLine(request, call.Lander, round.Body, down.HoldUT, down.LongestNeeded(), way, out reason))
                    return false;
            }
            if (!TryAddLeg(request, round, way.Ground, to, station, way.Legs, out reason))
                return false;
            TurnedStationsLaunch.Leg leg = way.Legs[way.Legs.Count - 1];
            reason = "the station it goes up to hardly ever passes over the ground as it did";
            if (leg.To.MeanGapSeconds > StationLadder.LoopLongestWaitSeconds
                || !TryReadShipsBesideTheLine(request, call.Stands, round.Body, call.StandsUT, leg.To.MeanGapSeconds, way, out reason))
                return false;
            leg.WaitUT = call.StandsUT;
            leg.StayFromUT = call.FromUT - 1.0;
            leg.StayUntilUT = call.UntilUT + 1.0;
            leg.Down = down;
            leg.Lander = request.Committed[call.Lander].VesselPersistentId;
            way.Legs[way.Legs.Count - 1] = leg;
            return true;
        }

        // The way from the station `at` read to no other one: down to the ground, or on in space.
        private static bool TryAddWayFrom(
            in LaunchPlanRequest request, in StationsRoundOneBody round, Dictionary<int, GhostPlaybackLogic.LoopUnit.MemberWindow> windows,
            List<StationUndock> undocks, MissionTripStop left, in StationLockResult at, WayWithTheGround way, out string reason)
        {
            StationTurn from = StationTurn.TryBuild(
                round.Source.ReadStationOrbit(at.Candidate.StationPid, at.Candidate.StationGuid), at.Meeting,
                StationOriginLock.BiasWhenLeft(at, left.UndockUT, request.Tree, windows, round.Source), left.UndockUT, out reason);
            if (from == null)
                return false;
            int undock = undocks.FindIndex(u => u.DockUT == left.DockUT);
            var leg = new TurnedStationsLaunch.Leg { From = from, WaitUT = double.NaN };
            if (undock >= 0 && !double.IsNaN(undocks[undock].WaitUT))
                TryReadDockedTime(request, at, undocks[undock], from.PeriodSeconds, way.Companions, ref leg, out _);
            way.Legs.Add(leg);
            if (!double.IsNaN(leg.WaitUT))
                way.LeavesTheGround(leg.WaitUT);
            return true;
        }

        // What it flies after its last station. Down to the ground it waits for its place as after a flight with no ground on
        // the way; a path that is over the ground already brings it there by itself.
        private static bool TryReadWayAfterTheLast(
            in LaunchPlanRequest request, in StationsRoundOneBody round, Dictionary<int, GhostPlaybackLogic.LoopUnit.MemberWindow> windows,
            List<StationUndock> undocks, MissionTripStop last, in StationLockResult at, WayWithTheGround way, out string reason)
        {
            reason = null;
            if (!(last.UndockUT < request.SpanEndUT))
                return true;
            bool comesDown = TryReadLastLanding(request, last, out LandingAfterLaps landing, out reason);
            if (reason != null && !way.OverTheGround)
                return false;
            reason = null;
            if (comesDown && way.OverTheGround)
                return true;
            if (!TryAddWayFrom(request, round, windows, undocks, last, at, way, out reason))
                return false;
            way.Landing = landing;
            return true;
        }

        // The landing after the last dock in orbit; false for none, with a reason for one that cannot wait.
        private static bool TryReadLastLanding(
            in LaunchPlanRequest request, MissionTripStop last, out LandingAfterLaps landing, out string reason)
        {
            landing = new LandingAfterLaps();
            var run = new PhasingKnobInput
            {
                RunStartUT = request.SpanStartUT, RunEndUT = last.UndockUT, BodyName = request.Extraction.LaunchBodyName,
            };
            ConstraintExtraction inSpace = WithoutTheGround(request.Extraction, run.BodyName);
            reason = ReadLanding(
                landing, run, request.Tree, inSpace, request.MemberWindowByIndex, request.Committed, request.Bodies,
                HiddenAtTheStation(request), request.Settings.KnowsLoneStands, request.Limits);
            if (reason != null || landing.Wait == null)
            {
                landing = null;
                return reason != null;
            }
            AddDroppedStages(
                landing, run, run.BodyName, request.Tree, request.MemberWindowByIndex, request.Committed, request.Bodies);
            return true;
        }

        // The wait in the last whole orbit after `fromUT` before such a landing.
        private static bool TryReadWaitBefore(
            in LaunchPlanRequest request, string body, double fromUT, in GroundCall call, out LandingWait wait, out string reason)
        {
            wait = null;
            reason = "the body's facts could not be read";
            BodyOrbitLimits? limits = OrbitLimitsOf(request.Bodies, body);
            if (!limits.HasValue)
                return false;
            List<OrbitSegment> line = GatherSelfLineSegments(
                request.Committed, request.MemberIndices, call.Lander, out _, out HashSet<string> shipIds);
            reason = "no whole orbit between its station and the way down";
            if (!TryFindLastWholeOrbit(line, body, fromUT, call.ContactUT, limits.Value, out OrbitSegment last))
                return false;
            foreach (double ut in CollectDockEventUTs(request.Tree, shipIds))
                if (ut > last.startUT + 1.0 && ut < call.ContactUT)
                {
                    reason = "it docks or undocks after its last whole orbit began";
                    return false;
                }
            wait = LandingWait.TryBuild(
                last, request.Bodies.GravParameter(body), request.Bodies.RotationPeriod(body), out reason, LandingWait.TurnsOfASettledLaunch);
            if (wait == null)
                return false;
            wait.WayDown = WayDownAfter(
                wait, request.Committed[call.Lander].VesselPersistentId, request.MemberIndices, request.Committed, request.Tree, request.Bodies, request.Limits);
            double holdUT = wait.HoldUT;
            reason = "the last whole orbit is not on rails";
            foreach (int m in request.MemberIndices)
                if (shipIds.Contains(request.Committed[m].RecordingId ?? "") && GhostPlaybackLogic.MemberFliesOrbitAt(request.Committed[m], holdUT))
                    return true;
            return false;
        }

        // What is up beside the ship of row `ship` while it waits at `waitUT`.
        private static bool TryReadShipsBesideTheLine(
            in LaunchPlanRequest request, int ship, string body, double waitUT, double longestWait, WayWithTheGround way, out string reason)
        {
            way.WaitUTs.Add(waitUT);
            IReadOnlyList<Recording> committed = request.Committed;
            return TryReadShipsBeside(
                request, m => m == ship || committed[m].IsDebris || VesselLaunchIdentity.RecordingsShareLaunch(committed[ship], committed[m]),
                body, waitUT, longestWait, way.Companions, out reason);
        }

        // A ship or base that stands on the ground through the whole flight is there at every instant.
        private static void AddWhatStands(in LaunchPlanRequest request, LowOrbitCompanions companions)
        {
            var ships = new Dictionary<string, List<int>>(StringComparer.Ordinal);
            foreach (int m in request.MemberWindowByIndex.Keys)
                if (!request.Committed[m].IsDebris)
                    AddRow(ships, request.Committed[m], m);
            foreach (List<int> rows in ships.Values)
                if (StandsOnTheGround(rows, double.NegativeInfinity, request.Committed, request.Settings.KnowsLoneStands))
                    foreach (int m in rows)
                        companions.AddStands(m, double.NegativeInfinity, request.Committed[m].RecordingId);
        }

        // False for a ship that is on the ground, or in the air low over it, where the path does not go with it. A dropped stage
        // that is, or that is up while the ship waits, is left out.
        private static bool TryReadShipsOffTheirGround(in LaunchPlanRequest request, string body, WayWithTheGround way, out string reason)
        {
            IReadOnlyList<Recording> committed = request.Committed;
            if (!way.OverTheGround)
                way.IsOverTheGroundFrom(double.PositiveInfinity);
            reason = null;
            bool Meets(int m)
            {
                foreach (KeyValuePair<double, double> off in way.OffTheGround)
                    if (MeetsGround(committed[m], body, off.Key, Math.Min(off.Value, way.Landing?.ConicsTurnFromUT(m) ?? double.PositiveInfinity), committed))
                        return true;
                return false;
            }
            foreach (int m in request.MemberWindowByIndex.Keys)
                if (!committed[m].IsDebris && !way.Companions.Stands(m, double.PositiveInfinity) && Meets(m))
                {
                    reason = $"'{committed[m].VesselName}' is on the ground of {body} or in its air where the path goes with a station";
                    return false;
                }
            var stages = new HashSet<Recording>(CollectLoopRiders(committed, request.MemberIndices, request.Tree));
            foreach (int m in request.MemberIndices)
                if (committed[m].IsDebris)
                    stages.Add(committed[m]);
            for (int i = 0; i < committed.Count; i++)
            {
                if (!stages.Contains(committed[i]) || ComesDownWithTheLanding(i, way.Landing))
                    continue;
                Recording stage = committed[i];
                bool waits = way.WaitUTs.Exists(ut => stage.StartUT < ut && stage.EndUT > ut + 1.0
                    && !StandsOnTheGround(new List<int> { 0 }, ut, new[] { stage }, true));
                if (waits || Meets(i))
                    way.Companions.AddComesDown(i);
            }
            return true;
        }
    }
}
