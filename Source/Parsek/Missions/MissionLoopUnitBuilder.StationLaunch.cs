using System;
using System.Collections.Generic;
using Parsek.Reaim;

namespace Parsek
{
    // The builder half of a looped flight or a supply route to another planet that leaves a real station
    // (docs/dev/route-and-loop-rules.md, sections 9 and 10). It is timed the way a start at a moon is
    // (MoonLaunchPlanner), with the station's lap in the moon's place: the ship leaves when the station has gone
    // round as far as the flight has to be turned for its window, so it leaves the real station and passes the
    // planet's edge without a jump.
    internal static partial class MissionLoopUnitBuilder
    {
        internal const string StationLaunchDeclineMoved = "the station is not where the flight left it";
        internal const string StationLaunchDeclineKeptLeg = "the flight is aimed from its burn round the Sun";
        internal const string StationLaunchDeclineOrbit = "the station's orbit cannot be read";
        internal const string StationLaunchDeclineElsewhere = "the station is not in orbit round the planet the flight leaves";

        /// <summary>
        /// The schedule of a re-aim unit whose ship leaves a real station round <paramref name="plan"/>'s own launch
        /// planet, or null (and nothing changed) when it starts at none, or a supply route's is not where the flight left
        /// it, which waits. A loop whose station was moved or lost keeps its launches and leaves the recorded one.
        /// <paramref name="cuts"/> are the loiter cuts the schedule counts. One log line whenever the ship starts at a
        /// station.
        /// </summary>
        private static ReaimWindowPlanner.ReaimWindowSchedule? ResolveStationLaunch(
            in LaunchPlanRequest request, in ReaimMissionPlan plan, IReadOnlyList<OrbitSegment> transferSegments,
            int transferMemberIndex, bool roomToWaitAtTarget, out List<GhostPlaybackLogic.LoopCut> cuts)
        {
            cuts = null;
            if (!plan.Supported || !(request.Bodies is IStationGeometrySource geometry))
                return null;
            MissionTrip upFirst = null;
            if (!TryReadStartStation(request, geometry, out StationLockResult start)
                && !TryReadStationAboveTheGround(request, ref geometry, plan, out upFirst, out start))
                return null;
            // From a station of a moon by way of one of the planet: it waits at the second for its window.
            StationLockResult first = start;
            string moon = upFirst == null && request.Bodies.ReferenceBodyName(start.Meeting.BodyName) == plan.LaunchBody ? start.Meeting.BodyName : null;
            if (moon != null && TryReadSecondStation(request, ref geometry, plan, plan.LaunchBody, ref first, out upFirst, out StationLockResult second))
                start = second;
            else
                moon = null;
            ReaimWindowPlanner.ReaimWindowSchedule sched = default(ReaimWindowPlanner.ReaimWindowSchedule);
            string decline = plan.KeptLeg != null ? StationLaunchDeclineKeptLeg
                : start.Match.Class != StationOrbitClass.Match ? StationLaunchDeclineMoved
                : start.Meeting.BodyName != plan.LaunchBody ? StationLaunchDeclineElsewhere
                : MoonLaunchPlanner.DecideDecline(
                    request.SpanStartUT, request.SpanStartUT, null, plan.LaunchBody, plan.TargetBody, 0.0, 0.0,
                    request.Extraction.Constraints, request.Bodies.ReferenceBodyName, out _, out _);
            if (decline == null)
            {
                LaunchStation station = ReadLaunchStation(geometry, start, plan.LaunchBody, request.Settings.FollowsTimingOf106);
                ClimbToStation climb = null;
                if (station == null)
                    decline = StationLaunchDeclineOrbit;
                else if (upFirst != null)
                    climb = moon != null ? ReadLegWithTheMoon(request, geometry, plan, moon, first, station, upFirst, transferMemberIndex, out decline)
                        : ReadClimb(request, geometry, plan, plan.LaunchBody, station, upFirst, transferMemberIndex, out decline);
                if (decline == null)
                {
                    cuts = ReaimLoiterCompressor.ComputeCuts(
                        transferSegments, request.Bodies.GravParameter, lapsAsFlown: request.Settings.CountsLapsAsFlown);
                    if (climb != null)
                        LeaveOutTheStay(cuts, climb);
                    if (GhostPlaybackLogic.TotalCutLength(cuts) >= request.Span)
                        cuts.Clear();
                    double cutBeforeDeparture = plan.RecordedDepartureUT
                        - GhostPlaybackLogic.CompressSpanUT(plan.RecordedDepartureUT, cuts);
                    double cutBeforeUndock = station.UndockUT - GhostPlaybackLogic.CompressSpanUT(station.UndockUT, cuts);
                    while (true)
                    {
                        sched = MoonLaunchPlanner.Plan(
                            null, new MoonOrbits(station.LapSeconds, 0.0, station.LateSeconds),
                            request.Bodies.OrbitPeriod(plan.LaunchBody), request.Bodies.OrbitPeriod(plan.TargetBody),
                            plan.RecordedDepartureUT, plan.RecordedTransferTofSeconds,
                            cutBeforeDeparture, Math.Max(0.0, cutBeforeDeparture - cutBeforeUndock),
                            request.SpanStartUT, request.SpanEndUT, request.ReferenceUT, null, station.UndockUT,
                            launchNotBeforeUT: request.ReferenceUT,
                            waitAtTargetSeconds: LongestWaitAtTarget(request, plan.TargetBody, roomToWaitAtTarget),
                            station: station, climb: climb, kept: request.Kept);
                        // Two stations and a moon that line up too seldom to wait for are aimed at on the way.
                        if (sched.Valid || !(climb?.AimedInstead is ClimbToStation aimed))
                            break;
                        climb = aimed;
                    }
                    if (!sched.Valid)
                        decline = MoonLaunchPlanner.DeclineSchedule + sched.Reason;
                    else if (climb != null)
                    {
                        ReaimMissionPlan turned = DecideDepartureTurn(
                            request, request.Extraction, plan, transferMemberIndex, sched, out _, out _);
                        if (!turned.MoonTurnEligible)
                            decline = ClimbDeclineTurn + turned.MoonTurnDecline;
                    }
                }
            }
            if (!SuppressLogging)
                ParsekLog.InfoRateLimited("Reaim", "station-launch|" + request.Mission.Id + "|" + decline,
                    $"MissionLoopUnit: mission='{request.Mission.Name}' station launch {plan.LaunchBody}->{plan.TargetBody} " +
                    (decline == null ? "TIMED to the station: " + sched.MoonLaunch.Describe()
                        : $"station={start.Candidate.StationPid} keeps today's look: reason={decline}"), 60.0);
            if (decline == null)
                return sched;
            cuts = null;
            return null;
        }

        /// <summary>
        /// The real station round <paramref name="shape"/>'s launch moon that the flight leaves, or null when it starts at
        /// none, on the ground (<paramref name="fromTheGround"/>) or at a moon of a moon, when the station is not where the
        /// flight left it. The ship leaves a round level one when both have gone round by the same angle
        /// (<see cref="LaunchStation.StepsWithItsMoon"/>); from any other it is aimed on the way (<see cref="MoonLaunchAim"/>).
        /// </summary>
        private static LaunchStation ReadStationAtTheMoon(in LaunchPlanRequest request, in MoonLaunchShape shape, bool fromTheGround)
        {
            if (fromTheGround || shape.OuterMoon != null || !(request.Bodies is IStationGeometrySource geometry)
                || !TryReadStartStation(request, geometry, out StationLockResult start))
                return null;
            string why = start.Match.Class != StationOrbitClass.Match ? StationLaunchDeclineMoved
                : start.Meeting.BodyName != shape.LaunchMoon ? StationLaunchDeclineElsewhere : null;
            LaunchStation station = null;
            if (why == null && (station = ReadLaunchStation(geometry, start, shape.LaunchMoon, request.Settings.FollowsTimingOf106)) == null)
                why = StationLaunchDeclineOrbit;
            if (why == null)
                return station;
            LogStationAtTheMoon(request, start, shape.LaunchMoon, why);
            return null;
        }

        private static void LogStationAtTheMoon(in LaunchPlanRequest request, in StationLockResult start, string moon, string why)
        {
            if (!SuppressLogging)
                ParsekLog.InfoRateLimited("Reaim", "station-launch|" + request.Mission.Id + "|" + why,
                    $"MissionLoopUnit: mission='{request.Mission.Name}' station={start.Candidate.StationPid} at {moon} " +
                    $"does not time the launch: reason={why}", 60.0);
        }

        // The flight begins with the stay at the station it leaves: that recording starts before the ship's own at
        // lineStartUT, and turns with the moon and the station like everything there. Not a flight of its own, unless it
        // came from another body.
        private static bool StartsBesideItsStation(in LaunchPlanRequest request, string moon, double lineStartUT)
        {
            if (!(request.Bodies is IStationGeometrySource geometry)
                || !TryReadStartStation(request, geometry, out StationLockResult start) || start.Meeting.BodyName != moon)
                return false;
            return IsFlownThereAlone(request, moon, lineStartUT);
        }

        // Whether nothing of the flight was anywhere but at a body before an instant.
        private static bool IsFlownThereAlone(in LaunchPlanRequest request, string body, double beforeUT)
        {
            foreach (int m in request.MemberIndices)
            {
                Recording rec = m >= 0 && m < request.Committed.Count ? request.Committed[m] : null;
                if (rec != null && (rec.OrbitSegments.Exists(s => s.startUT < beforeUT && s.bodyName != body)
                        || rec.Points.Exists(p => p.ut < beforeUT && p.bodyName != body)))
                    return false;
            }
            return true;
        }

        private static LaunchStation ReadLaunchStation(IStationGeometrySource geometry, in StationLockResult start, string body, bool asOf106)
        {
            StationLiveOrbit live = geometry.ReadStationOrbit(start.Candidate.StationPid, start.Candidate.StationGuid);
            TrajectoryMath.BoundaryFrame.BodyRotation? round = geometry.BodyRotationOf(body);
            return !live.Found || !round.HasValue ? null
                : LaunchStation.TryRead(start.Candidate.StationPid, start.Candidate.StationGuid, start.StationName, live.Elements,
                    round.Value, start.Match.PeriodSeconds, start.Candidate.UT, start.Match.PassUT, start.AsRecorded, asOf106);
        }

        /// <summary>The recordings of a station a flight is timed to. Pure.</summary>
        private static HashSet<string> RecordingsOf(uint pid, string guid, IReadOnlyList<Recording> committed)
        {
            var ids = new HashSet<string>(StringComparer.Ordinal);
            for (int i = 0; pid != 0 && i < committed.Count; i++)
                if (committed[i] != null && MissionPeriodicity.IsSameAnchorIdentity(
                        pid, guid, committed[i].VesselPersistentId, committed[i].RecordedVesselGuid))
                    ids.Add(committed[i].RecordingId);
            return ids;
        }

        /// <summary>The reading of the station the flight starts at: the trip's own, or, for a flight no trip times,
        /// that of the first station it was docked with. False when it starts at none that was recorded.</summary>
        private static bool TryReadStartStation(
            in LaunchPlanRequest request, IStationGeometrySource geometry, out StationLockResult start)
        {
            start = request.OriginRead ? request.OriginLock : default(StationLockResult);
            MissionTrip trip = request.OriginRead ? null : request.ReadTrip?.FromFirstStation();
            if (trip != null && trip.StartFocus.IsSet)
                start = StationOriginLock.Read(trip, request.Tree, request.MemberWindowByIndex, geometry);
            return start.HaveMeeting && start.LiveRead;
        }
    }
}
