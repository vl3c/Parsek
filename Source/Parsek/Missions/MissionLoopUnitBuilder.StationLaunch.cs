using System;
using System.Collections.Generic;
using Parsek.Reaim;

namespace Parsek
{
    // The builder half of a looped flight or a supply route to another planet that leaves a real station
    // (docs/dev/route-and-loop-rules.md, sections 5 and 6). It is timed the way a start at a moon is
    // (MoonLaunchPlanner), with the station's lap in the moon's place: the ship leaves when the station has gone
    // round as far as the flight has to be turned for its window, so it leaves the real station and passes the
    // planet's edge without a jump.
    internal static partial class MissionLoopUnitBuilder
    {
        internal const string StationLaunchDeclineAsRecorded = "the station is not where the flight left it: a loop leaves its recorded one";
        internal const string StationLaunchDeclineKeptLeg = "the flight is aimed from its burn round the Sun";
        internal const string StationLaunchDeclineOrbit = "the station's orbit cannot be read";
        internal const string StationLaunchDeclineElsewhere = "the station is not in orbit round the planet the flight leaves";

        /// <summary>
        /// The schedule of a re-aim unit whose ship leaves a real station round <paramref name="plan"/>'s own launch
        /// planet, or null (and nothing changed) when it starts at none, or the station is not where the flight left
        /// it: a loop then goes on with a ghost of it, which asks for no time, and a supply route waits.
        /// <paramref name="cuts"/> are the loiter cuts the schedule counts. One log line whenever the ship starts at a
        /// station.
        /// </summary>
        private static ReaimWindowPlanner.ReaimWindowSchedule? ResolveStationLaunch(
            in LaunchPlanRequest request, in ReaimMissionPlan plan, IReadOnlyList<OrbitSegment> transferSegments,
            bool roomToWaitAtTarget, out List<GhostPlaybackLogic.LoopCut> cuts)
        {
            cuts = null;
            if (!plan.Supported || !(request.Bodies is IStationGeometrySource geometry)
                || !TryReadStartStation(request, geometry, out StationLockResult start))
                return null;
            ReaimWindowPlanner.ReaimWindowSchedule sched = default(ReaimWindowPlanner.ReaimWindowSchedule);
            string decline = plan.KeptLeg != null ? StationLaunchDeclineKeptLeg
                : start.Match.Class != StationOrbitClass.Match || start.AsRecorded ? StationLaunchDeclineAsRecorded
                : start.Meeting.BodyName != plan.LaunchBody ? StationLaunchDeclineElsewhere
                : MoonLaunchPlanner.DecideDecline(
                    request.SpanStartUT, request.SpanStartUT, null, plan.LaunchBody, plan.TargetBody, 0.0, 0.0,
                    request.Extraction.Constraints, request.Bodies.ReferenceBodyName, out _, out _);
            if (decline == null)
            {
                StationLiveOrbit live = geometry.ReadStationOrbit(start.Candidate.StationPid, start.Candidate.StationGuid);
                TrajectoryMath.BoundaryFrame.BodyRotation? planet = geometry.BodyRotationOf(plan.LaunchBody);
                LaunchStation station = !live.Found || !planet.HasValue ? null
                    : LaunchStation.TryRead(start.Candidate.StationPid, start.Candidate.StationGuid, start.StationName, live.Elements, planet.Value,
                        start.Match.PeriodSeconds, start.Candidate.UT, start.Match.PassUT);
                if (station == null)
                    decline = StationLaunchDeclineOrbit;
                else
                {
                    cuts = ReaimLoiterCompressor.ComputeCuts(transferSegments, request.Bodies.GravParameter);
                    if (GhostPlaybackLogic.TotalCutLength(cuts) >= request.Span)
                        cuts.Clear();
                    double cutBeforeDeparture = plan.RecordedDepartureUT
                        - GhostPlaybackLogic.CompressSpanUT(plan.RecordedDepartureUT, cuts);
                    double cutBeforeUndock = station.UndockUT - GhostPlaybackLogic.CompressSpanUT(station.UndockUT, cuts);
                    sched = MoonLaunchPlanner.Plan(
                        null, new MoonOrbits(station.LapSeconds, 0.0, station.LateSeconds),
                        request.Bodies.OrbitPeriod(plan.LaunchBody), request.Bodies.OrbitPeriod(plan.TargetBody),
                        plan.RecordedDepartureUT, plan.RecordedTransferTofSeconds,
                        cutBeforeDeparture, Math.Max(0.0, cutBeforeDeparture - cutBeforeUndock),
                        request.SpanStartUT, request.SpanEndUT, request.ReferenceUT, null, station.UndockUT,
                        launchNotBeforeUT: request.ReferenceUT,
                        waitAtTargetSeconds: LongestWaitAtTarget(request, plan.TargetBody, roomToWaitAtTarget),
                        station: station);
                    if (!sched.Valid)
                        decline = MoonLaunchPlanner.DeclineSchedule + sched.Reason;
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

        /// <summary>The recordings of the station a flight is timed to. Pure.</summary>
        private static HashSet<string> RecordingsOf(LaunchStation station, IReadOnlyList<Recording> committed)
        {
            var ids = new HashSet<string>(StringComparer.Ordinal);
            for (int i = 0; station != null && i < committed.Count; i++)
                if (committed[i] != null && MissionPeriodicity.IsSameAnchorIdentity(
                        station.Pid, station.Guid, committed[i].VesselPersistentId, committed[i].RecordedVesselGuid))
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
                start = StationOriginLock.Read(trip, request.Tree, geometry);
            return start.HaveMeeting && start.LiveRead;
        }
    }
}
