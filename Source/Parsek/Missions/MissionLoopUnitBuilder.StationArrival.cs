using System;
using System.Collections.Generic;
using Parsek.Reaim;

namespace Parsek
{
    // The builder half of a looped flight or a supply route that docks with a real station round another planet
    // (docs/dev/route-and-loop-rules.md, sections 8 and 9): what is timed to the station, and what the rule
    // (OrbitArrivalTurn.DecideStationArrival) reads of the unit.
    internal static partial class MissionLoopUnitBuilder
    {
        /// <summary>
        /// Reads the first station a flight to another planet docks with there
        /// (<see cref="LaunchPlanRequest.TargetStation"/>), and leaves that one as the only station the arrival waits
        /// for: a flight with a second station (its start) names neither or the other in the extraction. A loop whose
        /// station was moved or lost keeps its launches and arrives where the recording has the station
        /// (<see cref="StationsAsFlown"/>); a supply route is not timed to one that is not where the flight met it, and holds
        /// (<see cref="KeepReading"/>). A flight that also comes down there past a station no turn over the ground follows
        /// (<see cref="LeavesNoTurnToTheGround"/>) and every other flight are untouched. Changes the request, not the lists it was made with.
        /// </summary>
        private static void TimeToTheStationAtTheTarget(ref LaunchPlanRequest request)
        {
            if (request.Settings.FollowsEarlierRules || request.ForceFaithful || request.Extraction.Constraints == null
                || !TryReadStationAtTarget(request, out StationLockResult read)
                || GoesToAMoonOf(read.Meeting.BodyName, request))
                return;
            bool timed = read.Match.Class == StationOrbitClass.Match;
            string planet = read.Meeting.BodyName;
            KeepReading(request, read);
            if (timed && LeavesNoTurnToTheGround(request, read, out string why))
            {
                if (!SuppressLogging)
                    ParsekLog.InfoRateLimited("Reaim", "station-arrival|" + request.Mission.Id + "|" + why,
                        $"MissionLoopUnit: mission='{request.Mission.Name}' docks with station={read.Candidate.StationPid} at {planet} and " +
                        $"comes down there: the arrival is not turned to it, reason={why}", 60.0);
                return;
            }
            request.TargetStation = read;
            ConstraintExtraction extraction = request.Extraction;
            var kept = extraction.Constraints.FindAll(c => c.Kind != ConstraintKind.VesselOrbital || c.BodyName != planet);
            if (timed)
                kept.Add(new PhaseConstraint
                {
                    Kind = ConstraintKind.VesselOrbital,
                    BodyName = planet,
                    PeriodSeconds = read.Match.PeriodSeconds,
                    PhaseOffsetSeconds = read.Candidate.UT - extraction.UT0,
                    AnchorVesselPid = read.Candidate.StationPid,
                    LivePhaseBiasSeconds = read.Match.BiasSeconds,
                    StationLocked = true,
                    StationToleranceSeconds = MissionPeriodicity.ComputeStationToleranceSeconds(
                        read.Match.PeriodSeconds, read.LeadSeconds),
                    StationFinalSeconds = read.FinalSeconds,
                    StationHasNoLead = read.HasNoLead,
                });
            extraction.Constraints = kept;
            request.Extraction = extraction;
            if (!SuppressLogging)
                ParsekLog.InfoRateLimited("Reaim", "station-arrival|" + request.Mission.Id + "|" + timed + read.AsRecorded,
                    $"MissionLoopUnit: mission='{request.Mission.Name}' docks with station={read.Candidate.StationPid} at {planet}: " +
                    (!timed ? "not where the flight met it, so nothing waits for it"
                        : read.AsRecorded ? "it was moved or is gone: the arrival is timed to where the recording has it"
                        : "the arrival is timed to it"), 60.0);
        }

        // A supply route knows the station it is locked to from the station lock. Where that names none, because the
        // flight docks with more than one, this one is what it is rebuilt by and holds for.
        private static void KeepReading(in LaunchPlanRequest request, in StationLockResult read)
        {
            if (request.Settings.ReadsStationsAsFlown || request.StationLock.HaveMeeting)
                return;
            StationLockMemo.Remember(request.Mission.Id, read);
            StationLoopCancel.ObserveRouteBacking(request.Mission, read, request.Committed);
        }

        // The air and the ground turn about the planet's pole alone, so a flight that goes through both cannot follow a
        // tilted or stretched station (todo LOOP-TILTED-STATION-THEN-GROUND).
        private static bool LeavesNoTurnToTheGround(in LaunchPlanRequest request, in StationLockResult read, out string why)
        {
            why = null;
            string planet = read.Meeting.BodyName;
            IReadOnlyList<Recording> committed = request.Committed;
            var members = request.MemberIndices.FindAll(m => m >= 0 && m < committed.Count && committed[m] != null).ConvertAll(m => committed[m]);
            if (!SurfaceCoupledBodiesOf(
                    members, CollectLoopRiders(committed, request.MemberIndices, request.Tree), request.MemberIndices, committed,
                    planet).Contains(planet))
                return false;
            StationLap lap = LapToTurnTo(request, read, true);
            if (!(lap?.MissShare <= StationLap.MaxMissShare))
                why = OrbitArrivalTurn.ReasonStationOffTheTurn;
            else if (StationAndGround.LapsToTheFirst(read.Match.PeriodSeconds, request.Bodies.RotationPeriod(planet), lap.Direction) == 0)
                why = OrbitArrivalTurn.ReasonTouchesTarget;
            return why != null;
        }

        private static StationLap LapToTurnTo(in LaunchPlanRequest request, in StationLockResult read, bool comesDown)
        {
            var geometry = (IStationGeometrySource)request.Bodies;
            StationLiveOrbit live = geometry.ReadStationOrbit(read.Candidate.StationPid, read.Candidate.StationGuid);
            TrajectoryMath.BoundaryFrame.BodyRotation? planet = geometry.BodyRotationOf(read.Meeting.BodyName);
            return live.Found && planet.HasValue
                ? StationLap.TryRead(live.Elements, planet.Value, read.Match.PassUT, comesDown) : null;
        }

        // The reading of the first dock round another planet: the destination a supply route names, else the first dock
        // of the flight there. Without live orbits there is none.
        private static bool TryReadStationAtTarget(in LaunchPlanRequest request, out StationLockResult read)
        {
            read = request.StationLock;
            if (!(request.Bodies is IStationGeometrySource source))
                return false;
            if (read.HaveDock && read.HaveMeeting && read.LiveRead && IsAnotherPlanet(read.Meeting.BodyName, request))
                return true;
            foreach (StationLockFocus dock in StationsAsFlown.DocksOf(
                         request.ReadTrip ?? request.Trip, request.Tree, request.MemberWindowByIndex, request.Committed))
            {
                read = StationOriginLock.ReadDock(
                    dock, "the dock at the other planet did not resolve", request.Tree, request.MemberWindowByIndex,
                    request.Committed, source);
                if (read.HaveMeeting && IsAnotherPlanet(read.Meeting.BodyName, request))
                    return true;
            }
            read = default(StationLockResult);
            return false;
        }

        // A flight that also goes to a moon of that planet is timed to the moon, as it was before (todo
        // LOOP-STATION-THEN-ITS-MOON): the docked wait that would bring both into place is not built.
        private static bool GoesToAMoonOf(string planet, in LaunchPlanRequest request)
        {
            IBodyInfo bodies = request.Bodies;
            return request.Extraction.Constraints.Exists(c => c.BodyName != planet && bodies.ReferenceBodyName(c.BodyName) == planet);
        }

        // A planet the flight did not start at, nor at a moon of it.
        private static bool IsAnotherPlanet(string body, in LaunchPlanRequest request)
        {
            string start = request.Extraction.LaunchBodyName, sun = request.Bodies.ReferenceBodyName(body);
            return !string.IsNullOrEmpty(start) && !string.IsNullOrEmpty(sun) && body != start
                && body != request.Bodies.ReferenceBodyName(start)
                && OrbitArrivalTurn.IsSystemRoot(sun, request.Bodies.ReferenceBodyName);
        }

        /// <summary>True for the hold that waits at the target's edge for its station alone.</summary>
        private static bool IsHeldForTheStation(in LaunchPlanRequest request, in ArrivalHoldPlanner.ArrivalHoldResult hold)
            => hold.Applied && hold.IsStationHold && !hold.IsJointHold && !hold.IsConfigHold
                && request.TargetStation.HaveMeeting
                && request.TargetStation.Match.Class == StationOrbitClass.Match
                && hold.AlignAnchorPid == request.TargetStation.Candidate.StationPid;

        // The wait at the edge that suits the station and the ground both leaves the ship there for days. A flight that can
        // be turned to the two (StationAndGround) is asked with the station's own part of it; a declined one keeps the wait.
        private static ArrivalHoldPlanner.ArrivalHoldResult HoldForTheStationAlone(
            in LaunchPlanRequest request, ArrivalHoldPlanner.ArrivalHoldResult hold)
        {
            if (!hold.IsJointHold || !hold.IsStationHold)
                return hold;
            ArrivalHoldPlanner.ArrivalHoldResult alone = hold;
            alone.IsJointHold = false;
            alone.JointSecondaryPeriodSeconds = double.NaN;
            alone.JointSecondaryToleranceSeconds = double.NaN;
            alone.JointMaxWholeHoldPeriods = 0;
            return IsHeldForTheStation(request, alone) ? alone : hold;
        }

        // hold: the wait for the station alone, changed to the one the launch takes when the flight comes down to the
        // target's ground after its dock (StationAndGround).
        private static string DecideStationArrival(
            in LaunchPlanRequest request, OrbitArrivalTurn.LandingEligibilityInputs unit, double firstShiftSeconds,
            OrbitArrivalTurn.LandingRiderOutcome outcome, ref ReaimMissionPlan plan,
            ref ArrivalHoldPlanner.ArrivalHoldResult hold, out ClockOfTheTurn clock)
        {
            StationLockResult read = request.TargetStation;
            uint pid = read.Candidate.StationPid;
            string guid = read.Candidate.StationGuid;
            HashSet<string> station = RecordingsOf(pid, guid, request.Committed);
            HashSet<string> touched = SurfaceCoupledBodiesOf(
                unit.Members, unit.LoopRiders, unit.MemberIndices, request.Committed, plan.TargetBody);
            bool comesDown = touched.Contains(plan.TargetBody);
            unit.IsBesideItsStation = sec => sec.anchorVesselId == pid
                || (sec.anchorRecordingId != null && station.Contains(sec.anchorRecordingId));
            StationLap lap = LapToTurnTo(request, read, comesDown);
            double daySeconds = request.Bodies.RotationPeriod(plan.TargetBody);
            StationAndGround both = comesDown
                ? StationAndGround.TryMake(
                    lap, read.Match.PeriodSeconds, daySeconds, firstShiftSeconds, hold.HoldSeconds,
                    OrbitArrivalTurn.RoomToWaitSeconds(unit)) : null;
            if (both != null)
                unit.HoldAlignPeriodSeconds = both.PeriodSeconds;
            clock = default(ClockOfTheTurn);
            string decline = OrbitArrivalTurn.DecideStationArrival(new OrbitArrivalTurn.StationArrivalInputs
            {
                Unit = unit,
                HoldIsForTheStation = true,
                LapSeconds = both?.PeriodSeconds ?? read.Match.PeriodSeconds,
                MissShare = lap?.MissShare ?? double.NaN,
                Touched = touched,
                MeetsTheGroundToo = both != null,
                FlownUntilUT = request.SpanEndUT,
            }, outcome);
            if (decline != null)
            {
                outcome.TurnedCompanions.Clear();
                return decline;
            }
            plan.ArrivalStationPid = pid;
            plan.ArrivalLap = lap;
            plan.ArrivalStationLateSeconds = -read.Match.BiasSeconds;
            plan.ArrivalStationRecordings = station;
            plan.ArrivalStationAsRecorded = read.AsRecorded;
            clock.DegreesOf = (arrivalShift, psi) => lap.ClockDegrees(psi);
            clock.PathDegreesOf = lap.PathDegrees;
            if (both == null)
                return null;
            hold.AlignPeriodSeconds = both.PeriodSeconds;
            clock.DegreesOf = both.ClockDegrees;
            clock.PathDegreesOf = both.PathDegrees;
            clock.Place.PeriodSeconds = daySeconds;
            return null;
        }

        /// <summary>What a flight between planets is drawn against at the real stations it is timed to: its dock
        /// round the target, and its stay at the one it starts from. Null for none.</summary>
        private static LoopStationApproachPlan ApproachesBetweenPlanets(in LaunchPlanRequest request, LaunchPlan launch)
        {
            LoopStationApproachPlan approaches = null;
            if (request.TargetStation.HaveDock && IsHeldForTheStation(request, launch.ArrivalHold))
            {
                approaches = LaterApproach(
                    request.TargetStation, 1, null, request.Mission, request.Tree, request.MemberWindowByIndex, request.Committed);
                GuideOntoTheStation(approaches, request.TargetStation, request);
            }
            Parsek.Reaim.LaunchStation start = launch.ReaimSchedule?.MoonLaunch?.Station;
            MissionTrip trip = start != null ? request.Trip ?? request.ReadTrip?.FromFirstStation() : null;
            return trip == null ? approaches
                : AddStartStation(
                    approaches, trip, start.AsRecorded, request.Mission, request.Tree, request.MemberWindowByIndex, request.Committed);
        }

        private static void GuideOntoTheStation(
            LoopStationApproachPlan approach, in StationLockResult read, in LaunchPlanRequest request)
        {
            if (approach != null)
                GuideOntoTheStation(
                    approach, (IStationGeometrySource)request.Bodies, read.Match.PassUT, request.Committed[approach.CarrierIndex],
                    request.MemberWindowByIndex[approach.CarrierIndex].StartUT, request.Mission.Name);
        }

        private static void GuideOntoTheStation(
            LoopStationApproachPlan approach, IStationGeometrySource geometry, double passUT, Recording carrier, double windowStartUT, string name)
        {
            if (!StationApproachGuide.Guides(approach))
                return;
            bool besideAtTheEnd = approach.IsTurnedRound;
            StationLiveOrbit live = geometry.ReadStationOrbit(approach.StationPid, approach.StationGuid);
            bool guided = live.Found && StationApproachGuide.TryApply(
                approach, carrier, windowStartUT, live.Elements, passUT, geometry.BodyRotationOf);
            if (!SuppressLogging)
                ParsekLog.InfoRateLimited(LoopStationAnchor.Tag, "guide|" + name + "|" + approach.CarrierRecordingId + "|" + guided,
                    $"MissionLoopUnit: '{name}' was recorded {(besideAtTheEnd ? "with the station beside the ship for its last seconds alone" : "without the station beside the ship")}: " +
                    (guided ? "guided along its orbit, " + approach.Describe()
                        : "its own path does not say where it was, " + (besideAtTheEnd ? "nothing before them" : "timing only")),
                    60.0);
        }
    }
}
