using System;
using System.Collections.Generic;
using System.Globalization;
using Parsek.Reaim;

namespace Parsek
{
    // The waits of a supply route that flies on from its destination, back to its start station or
    // to one other station (docs/dev/plans/plan-one-wait-schedule.md 4.2 and 4.4): the docked wait
    // at the destination comes with the mission (Mission.RouteLadderStay), the coast of the leg
    // after it is read here.
    internal static partial class MissionLoopUnitBuilder
    {
        /// <summary>The docked wait a mission hands its station ladder, unset when it hands none.</summary>
        private static StationLadderStay LadderStayOf(
            Mission mission, bool waitsAfterDock, in StationLockResult station, double spanStartUT, double spanEndUT, LapsBesideOtherShips beside)
        {
            StationLadderStay stay = waitsAfterDock ? mission.RouteLadderStay.WithLapOf(station) : default;
            stay.SpanSeconds = spanEndUT - spanStartUT;
            return StayBeside(stay, beside);
        }

        /// <summary>
        /// The coast of the way back, or of the leg on to the next station, whose laps a launch may
        /// change (<paramref name="returnLock"/> is the reading of the dock that leg ends at): the
        /// ship's last one with a whole lap between its last undock and that meeting when laps of
        /// it move the arrival at the station, else the direct hop's coast under one lap
        /// (<see cref="StationLadderCoast.FromDirect"/>), else null. Every number comes from the
        /// recording (the stations' laps from the recorded meetings), never from the live
        /// stations: a run under way must find the coast its saved laps were counted in, whatever
        /// the stations do meanwhile. <paramref name="beside"/>: the other ships the launch draws, null
        /// for none. Pure.
        /// </summary>
        internal static StationLadderCoast ReadCoastBack(
            IReadOnlyList<Recording> committed, IReadOnlyList<int> memberIndices, RecordingTree tree,
            in StationLockResult returnLock, in StationMeetingPoint destinationMeeting,
            double spanStartUT, double spanEndUT, IBodyInfo bodyInfo, out string why, LapsBesideOtherShips beside = null)
        {
            why = "return meeting unread";
            if (!returnLock.HaveMeeting || bodyInfo == null)
                return null;
            if (!TryFindLegOn(committed, memberIndices, tree, returnLock, destinationMeeting,
                    out List<OrbitSegment> segments, out HashSet<string> _, out List<double> dockEvents,
                    out double undockUT, out double meetingUT))
            {
                why = "no undock before the way back";
                return null;
            }

            string body = returnLock.Meeting.BodyName;
            BodyOrbitLimits? limits = bodyInfo is IBodyOrbitLimitsSource source
                && source.TryGetOrbitLimits(body, out BodyOrbitLimits l) ? l : (BodyOrbitLimits?)null;
            double mu = bodyInfo.GravParameter(body);
            double startLap = RecordedLapSeconds(returnLock.Meeting, mu);
            double startTolerance = MissionPeriodicity.ComputeStationToleranceSeconds(startLap, double.NaN);

            List<ReaimLoiterCompressor.LoiterRun> runs =
                ReaimLoiterCompressor.DetectRuns(segments, bodyInfo.GravParameter);
            if (beside != null)
                runs = beside.FreeParts(runs, segments, null, StationLadder.MaxExtraLaps);
            for (int i = runs.Count - 1; i >= 0; i--)
            {
                ReaimLoiterCompressor.LoiterRun run = runs[i];
                if (run.BodyName != body || run.StartUT < undockUT - 1e-6 || run.EndUT > meetingUT + 1e-6)
                    continue;
                if (!StationLadder.LapsMoveTheArrival(run.PeriodSeconds, startLap, startTolerance))
                    break;
                why = null;
                return new StationLadderCoast
                {
                    StartUT = run.StartUT,
                    EndUT = run.EndUT,
                    PeriodSeconds = run.PeriodSeconds,
                    RecordedLaps = run.WholeRevs,
                    SpanSeconds = spanEndUT - spanStartUT,
                };
            }

            double destinationLap = RecordedLapSeconds(destinationMeeting, mu);
            StationLadderCoast direct = StationLadderCoast.FromDirect(
                new DirectCoastQuery
                {
                    Segments = segments,
                    UndockUT = undockUT,
                    MeetingUT = meetingUT,
                    DockEventUTs = dockEvents,
                    StationBody = body == destinationMeeting.BodyName ? body : null,
                    Limits = limits,
                    OriginPeriodSeconds = destinationLap,
                    OriginToleranceSeconds = MissionPeriodicity.ComputeStationToleranceSeconds(destinationLap, double.NaN),
                    DestinationPeriodSeconds = startLap,
                    DestinationToleranceSeconds = startTolerance,
                    SpanSeconds = spanEndUT - spanStartUT,
                    Beside = beside,
                },
                out DirectCoastRefusal refusal, out string detail);
            why = direct != null ? null : refusal + (detail.Length > 0 ? " (" + detail + ")" : "");
            return direct;
        }

        // The leg that ends at the dock `returnLock` read: the docking ship's own line, from its last
        // undock before that meeting. False when there is none after the destination's meeting.
        private static bool TryFindLegOn(
            IReadOnlyList<Recording> committed, IReadOnlyList<int> memberIndices, RecordingTree tree,
            in StationLockResult returnLock, in StationMeetingPoint destinationMeeting,
            out List<OrbitSegment> segments, out HashSet<string> shipRecordingIds, out List<double> dockEvents,
            out double undockUT, out double meetingUT)
        {
            int carrier = FindMemberIndex(committed, memberIndices, returnLock.Candidate.Carrier);
            segments = GatherSelfLineSegments(committed, memberIndices, carrier, out _, out shipRecordingIds);
            dockEvents = CollectDockEventUTs(tree, shipRecordingIds);
            meetingUT = Math.Min(returnLock.Meeting.UT, returnLock.Candidate.UT);
            undockUT = double.NegativeInfinity;
            for (int i = 0; i < dockEvents.Count; i++)
                if (dockEvents[i] < meetingUT)
                    undockUT = Math.Max(undockUT, dockEvents[i]);
            return undockUT > destinationMeeting.UT;
        }

        /// <summary>One lap of the orbit a recorded meeting was on, from its place and speed; NaN
        /// without a speed or off a closed orbit. Pure.</summary>
        internal static double RecordedLapSeconds(in StationMeetingPoint meeting, double mu)
        {
            if (!meeting.HasVelocity || !(mu > 0.0))
                return double.NaN;
            double inverseAxis = 2.0 / meeting.Inertial.magnitude - meeting.InertialVelocity.sqrMagnitude / mu;
            return inverseAxis > 0.0 ? ReaimLoiterCompressor.OrbitalPeriod(1.0 / inverseAxis, mu) : double.NaN;
        }

        // The next station of a route or a loop that has one, read once per build. False with `reading` unset
        // for every other one, and when its dock there cannot be told from the recording: no later reading
        // can change that, so a ladder that waited for it would never launch again and give no reason. That
        // ship flies on as recorded.
        private static bool ReadNextStation(
            Mission mission, MissionTrip trip, RecordingTree tree,
            Dictionary<int, GhostPlaybackLogic.LoopUnit.MemberWindow> memberWindowByIndex,
            IReadOnlyList<Recording> committed, IBodyInfo bodyInfo, out StationLockFocus next, out StationLockResult reading, bool onlyCompares = false)
        {
            next = StationNextLock.FocusFor(mission, trip);
            return ReadLaterStation(mission, next, tree, memberWindowByIndex, committed, bodyInfo, out reading, onlyCompares);
        }

        // A route waits for its later stations only where a landing after them can wait for its place.
        private static bool MayFlyOnTo(Mission mission, LandingAfterLaps landing) => !mission.RouteLandsAfterNext || landing != null;

        // The same for any later dock of the flight at a station in orbit: it is read, remembered for the
        // signature and holds the route while it is not in its place.
        private static bool ReadLaterStation(
            Mission mission, in StationLockFocus next, RecordingTree tree,
            Dictionary<int, GhostPlaybackLogic.LoopUnit.MemberWindow> memberWindowByIndex,
            IReadOnlyList<Recording> committed, IBodyInfo bodyInfo, out StationLockResult reading, bool onlyCompares = false)
        {
            reading = default;
            if (!next.IsSet)
                return false;
            reading = StationNextLock.Read(
                next, tree, MissionMemberWindows.ComputeTimingMemberWindows(memberWindowByIndex, committed),
                committed, bodyInfo as IStationGeometrySource);
            if (!onlyCompares)
            {
                StationLockMemo.Remember(StationNextLock.MemoKey(mission.Id), reading);
                StationLoopCancel.ObserveRouteBackingNext(mission, reading, committed);
            }
            if (reading.State == StationLockState.NoStation || reading.State == StationLockState.NoMeetingPoint)
            {
                if (!SuppressLogging)
                    ParsekLog.InfoRateLimited("Mission", "station-next-untold|" + mission.Id,
                        $"MissionLoopUnit: mission='{mission.Name}' tree={tree?.Id ?? "?"} next station " +
                        $"pid={next.StationPid.ToString(CultureInfo.InvariantCulture)} not told from the " +
                        $"recording: {reading.State} ({reading.Reason}); the ship flies on as recorded",
                        60.0);
                reading = default;
                if (!onlyCompares)
                    StationNextLock.Forget(mission, 1);
                return false;
            }
            return true;
        }

        /// <summary>
        /// The leg a run from the ground flies on from its first station to one more, null for a run that
        /// ends there. That station's own passes are read like the first one's: where the flight meets it
        /// turns with the planet too, and the ship waits docked until it is there. One that is gone, off
        /// its recorded orbit or unread is met by no launch. <paramref name="words"/> is the log's.
        /// </summary>
        private static StationLegOn ReadGroundLegOn(
            in LaunchPlanRequest request, LandingAfterLaps landing, out StationLockResult reading, out FurtherStations further, out string words)
        {
            words = "";
            reading = default;
            further = FurtherStations.None;
            Mission mission = request.Mission;
            if (!MayFlyOnTo(mission, landing) || !ReadNextStation(mission, request.Trip, request.Tree, request.MemberWindowByIndex, request.Committed, request.Bodies,
                    out StationLockFocus next, out reading, request.OnlyCompares))
                return null;
            var leg = new StationLegOn
            {
                Station = StationLadder.NextConstraint(reading, request.Extraction.UT0, next, out bool read),
            };
            LapsBesideOtherShips beside = ShipsBeside(
                request, FindMemberIndex(request.Committed, request.MemberIndices, reading.Candidate.Carrier));
            // A route knows its docked stay; a loop reads it from the recording.
            if (!request.Settings.CountsFromItsAnchor)
                leg.Stay = LadderStayOf(mission, true, request.StationLock, request.SpanStartUT, request.SpanEndUT, beside);
            else if (request.StationLock.HaveMeeting)
                ReadWaitAtDestination(request, beside, out leg.Stay);
            string why = reading.State + " (" + reading.Reason + ")";
            if (read)
                ReadPasses(request, next, reading, leg, ref why);
            string noCoast = "not asked";
            CirclingRefusal noCircling = CirclingRefusal.None;
            if (request.StationLock.HaveMeeting)
            {
                leg.Coast = ReadCoastBack(request.Committed, request.MemberIndices, request.Tree, reading, request.StationLock.Meeting,
                    request.SpanStartUT, request.SpanEndUT, request.Bodies, out noCoast, beside);
                if (request.Settings.MayCircle && StationLadder.CirclingEnabled)
                    leg.Circling = ReadCirclingBack(request.Committed, request.MemberIndices, request.Tree, reading,
                        request.StationLock.Meeting, request.SpanStartUT, request.SpanEndUT, request.Bodies, out noCircling, beside);
            }
            further = ReadFurtherLegs(request, next, reading, fromGround: true, HasLaps(leg.Stay) || leg.Coast != null || leg.Circling != null);
            words = $" next=[{next.StationPid.ToString(CultureInfo.InvariantCulture)} {leg.Passes?.ToString() ?? "not met: " + why}] " +
                $"stay=[{(leg.Stay.IsSet ? leg.Stay.ToString() : "none")}] " +
                $"coastBack=[{leg.Coast?.ToString() ?? "none: " + noCoast}] circlingBack=[{leg.Circling?.ToString() ?? "none: " + noCircling}]" + further.Words;
            if (further.MayWait)
                return leg;
            further = FurtherStations.None;
            return null;
        }

        // The unit's approaches with those at the docks the run flies on to after `first`, when the
        // ladder read some.
        private static LoopStationApproachPlan AddLaterApproach(
            LoopStationApproachPlan first, LaunchPlan launch, Mission mission, RecordingTree tree,
            Dictionary<int, GhostPlaybackLogic.LoopUnit.MemberWindow> memberWindowByIndex, IReadOnlyList<Recording> committed, LaterCoastAim aim)
        {
            if (!launch.LaterDockLock.HaveCandidate)
                return first;
            LoopStationApproachPlan last = LastOf(first);
            for (int dock = 1; dock <= 1 + (launch.FurtherDockLocks?.Count ?? 0); dock++)
            {
                StationLockResult reading = dock == 1 ? launch.LaterDockLock : launch.FurtherDockLocks[dock - 2];
                LoopStationApproachPlan later = LaterApproach(
                    reading, dock, last, mission, tree, memberWindowByIndex, committed);
                if (later == null)
                    continue;
                AimCoastToLaterStation(later, reading, aim, tree, memberWindowByIndex, committed);
                if (last == null)
                    first = later;
                else
                    last.Next = later;
                last = later;
            }
            return first;
        }

        private static LoopStationApproachPlan LaterApproach(
            in StationLockResult reading, int laterDock, LoopStationApproachPlan previous, Mission mission, RecordingTree tree,
            Dictionary<int, GhostPlaybackLogic.LoopUnit.MemberWindow> memberWindowByIndex, IReadOnlyList<Recording> committed)
        {
            LoopStationApproachPlan later = StationApproachPlanBuilder.TryBuildLater(
                reading, laterDock, previous, tree, memberWindowByIndex, committed, out string reason);
            if (!SuppressLogging)
                ParsekLog.Info(LoopStationAnchor.Tag,
                    $"MissionLoopUnit: mission='{mission.Name}' tree={tree.Id} " +
                    (later != null ? "station approach plan: " + later.Describe()
                        : "no approach at the later dock: " + (reason ?? "?")));
            return later;
        }

        // The signature token of a run on to a next station: the dock there, the docked wait before it, and the live station's
        // class and bias from the last build's reading, with those of the stops after it. The station itself is in the known trip's.
        private static void AppendRouteNextStation(System.Text.StringBuilder sb, Mission mission, IBodyInfo bodyInfo)
        {
            if (double.IsNaN(mission.RouteNextDockUT) || !TripTiming.KnowsItsStations(mission))
                return;
            var ic = CultureInfo.InvariantCulture;
            StationLadderStay stay = mission.RouteLadderStay;
            sb.Append("NS:").Append(mission.RouteNextDockUT.ToString("R", ic)).Append('=').Append(stay.StartUT.ToString("R", ic))
                .Append('+').Append(stay.EndUT.ToString("R", ic)).Append('/').Append(stay.LapSeconds.ToString("R", ic))
                .Append('/').Append(stay.HoldUT.ToString("R", ic)).Append(mission.RouteLandsAfterNext ? "/lands" : "");
            if (bodyInfo is IStationGeometrySource source)
                for (int n = 0; ; n++)
                {
                    string token = StationLockMemo.SignatureToken(StationNextLock.MemoKey(mission.Id, n), source);
                    sb.Append('@').Append(token);
                    if (token == "-")
                        break;
                }
            sb.Append('|');
        }

        // The signature token of the stations a mission is timed by, without reading a trip: the
        // recordings are in the committed-set tokens, which leaves the known trip and the identity
        // link rows, by which the reader tells one vessel under two identities. Nothing for a mission
        // that no station of its trip times.
        private static void AppendKnownTrip(System.Text.StringBuilder sb, Mission mission)
        {
            if (!LaunchSettings.For(mission).UsesTripStations)
                return;
            sb.Append("KT:");
            if (TripTiming.KnowsItsStations(mission))
                mission.KnownTrip?.AppendDigest(sb);
            sb.Append('@').Append(VesselLaunchIdentity.LinkRowsVersion.ToString(CultureInfo.InvariantCulture)).Append('|');
        }

        // The signature token of a run that goes back; nothing for every other mission.
        private static void AppendRouteWayBack(System.Text.StringBuilder sb, Mission mission)
        {
            if (!mission.RouteGoesBack)
                return;
            var ic = CultureInfo.InvariantCulture;
            StationLadderStay stay = mission.RouteLadderStay;
            sb.Append("WB:").Append(stay.StartUT.ToString("R", ic)).Append('+')
                .Append(stay.EndUT.ToString("R", ic)).Append('/')
                .Append(stay.LapSeconds.ToString("R", ic)).Append('|');
        }
    }
}
