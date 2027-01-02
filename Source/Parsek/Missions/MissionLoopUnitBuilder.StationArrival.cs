using System;
using System.Collections.Generic;
using System.Linq;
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
        /// (<see cref="KeepReading"/>), except one that waits docked there or passes a moon on its way there
        /// (<see cref="TryReadAsRecorded"/>). A flight that also comes down there past a station no turn over the ground follows
        /// (<see cref="LeavesNoTurnToTheGround"/>) and every other flight are untouched. Changes the request, not the lists it was made with.
        /// </summary>
        private static void TimeToTheStationAtTheTarget(ref LaunchPlanRequest request)
        {
            if (request.Settings.FollowsEarlierRules || request.ForceFaithful || request.Extraction.Constraints == null
                || !TryReadStationAtTarget(request, out StationLockResult read)
                || !TryReadMoonPastTheStation(request, read, out string moon, out bool before))
                return;
            bool timed = read.Match.Class == StationOrbitClass.Match;
            string planet = read.Meeting.BodyName;
            // What the moon leaves of the reading is settled with the launches (WaitsDockedForItsMoon, MeetsBothInOneTurn).
            if (moon == null || !timed)
                KeepReading(request, read);
            if (!timed && (moon != null || TryFindNextStop(request, read, out _, out _, out _)))
            {
                timed = TryReadAsRecorded(ref request, ref read);
                if (moon != null && !timed)
                    return;
            }
            if (!timed && moon == null)
                timed = TryHoldForTheGroundAsRecorded(ref request, ref read);
            if (timed && LeavesNoTurnToTheGround(request, read, out string why))
            {
                string notDocked = "it goes on to a moon after its stay there or before it";
                request.GroundPastTheStation = moon == null && TryFindTheWayDown(request, read, out _, out _, out notDocked);
                if (!request.GroundPastTheStation && !SuppressLogging)
                    ParsekLog.InfoRateLimited("Reaim", "station-arrival|" + request.Mission.Id + "|" + why,
                        $"MissionLoopUnit: mission='{request.Mission.Name}' docks with station={read.Candidate.StationPid} at {planet} and " +
                        $"comes down there: the arrival is not turned to it, reason={why}, and it does not wait docked: {notDocked}", 60.0);
                if (!request.GroundPastTheStation)
                    return;
            }
            request.TargetStation = read;
            request.MoonPastTheStation = before ? null : moon;
            request.MoonBeforeTheStation = before ? moon : null;
            ConstraintExtraction extraction = request.Extraction;
            // Past a moon the arrival waits for that one, and the station decides which turn it takes.
            var kept = extraction.Constraints.FindAll(
                c => (c.Kind != ConstraintKind.VesselOrbital || c.BodyName != planet) && (moon == null || before || c.BodyName != moon));
            if (timed && !before)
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
            if (request.Settings.ReadsStationsAsFlown || request.StationLock.HaveMeeting || read.AsRecorded)
                return;
            StationLockMemo.Remember(request.Mission.Id, read);
            StationLoopCancel.ObserveRouteBacking(request.Mission, read, request.Committed);
        }

        // A supply route with a moon to meet too holds while the station is away, and goes on by the recorded one: a clock
        // without its wait docked there would take the ship there now ahead by the rest of it, and hand its cargo over that
        // early, and one timed to the moon alone would turn the ships under way elsewhere.
        private static bool TryReadAsRecorded(ref LaunchPlanRequest request, ref StationLockResult read)
        {
            if (request.Settings.ReadsStationsAsFlown || !read.LiveRead)
                return false;
            LaunchPlanRequest held = WithStationsInTheirRecordedPlace(request);
            held.StationLock = default(StationLockResult);
            if (!TryReadStationAtTarget(held, out StationLockResult recorded) || recorded.Match.Class != StationOrbitClass.Match)
                return false;
            request.Bodies = held.Bodies;
            read = recorded;
            return true;
        }

        // The same for a supply route that waits docked there for the ground.
        private static bool TryHoldForTheGroundAsRecorded(ref LaunchPlanRequest request, ref StationLockResult read)
        {
            LaunchPlanRequest held = request;
            StationLockResult recorded = read;
            if (!TryReadAsRecorded(ref held, ref recorded) || !LeavesNoTurnToTheGround(held, recorded, out _)
                || !TryFindTheWayDown(held, recorded, out _, out _, out _))
                return false;
            request = held;
            read = recorded;
            return true;
        }

        private static LaunchPlanRequest WithStationsInTheirRecordedPlace(LaunchPlanRequest request)
        {
            if (!(request.Bodies is StationsAsFlown))
                request.Bodies = (IBodyInfo)StationsAsFlown.InPlaceOf(
                    request.Mission, request.Tree, request.ReadTrip ?? request.Trip, request.MemberWindowByIndex, request.Committed, request.Bodies);
            return request;
        }

        // The air and the ground turn about the planet's pole alone, so a flight that goes through both cannot follow a
        // tilted or stretched station with one turn. It waits docked there for the ground instead (GroundPastTheStation).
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
            if (lap?.IsFollowed(request.Settings.FollowsTimingOf106) != true)
                why = OrbitArrivalTurn.ReasonStationOffTheTurn;
            else if (StationAndGround.LapsToTheFirst(read.Match.PeriodSeconds, request.Bodies.RotationPeriod(planet), lap.Direction) == 0)
                why = OrbitArrivalTurn.ReasonTouchesTarget;
            return why != null;
        }

        /// <summary>
        /// The stay at the station with the last undock before the flight first comes down to the planet: from there on it is
        /// drawn over the ground, so a ship that is down before it leaves the station, or meets another station first, does
        /// not wait there. False with a <paramref name="reason"/> then.
        /// </summary>
        private static bool TryFindTheWayDown(
            in LaunchPlanRequest request, in StationLockResult read, out MissionTripStop stay, out double undockUT, out string reason)
        {
            undockUT = double.NaN;
            reason = "it does not leave the station again";
            if (!TryFindStay(request, read, out stay))
                return false;
            if (TryFindNextStop(request, read, out _, out _, out string back) || back != null)
            {
                reason = "it goes on to another station first";
                return false;
            }
            string planet = read.Meeting.BodyName;
            double dockUT = stay.DockUT;
            IReadOnlyList<Recording> committed = request.Committed;
            List<Recording> flown = CollectLoopRiders(committed, request.MemberIndices, request.Tree);
            foreach (int m in request.MemberIndices)
                if (m >= 0 && m < committed.Count && committed[m] != null)
                    flown.Add(committed[m]);
            undockUT = stay.UndockUTs.FindLast(ut => ut > dockUT && !flown.Exists(r => IsDownBefore(r, ut)));
            if (undockUT > dockUT)
                return true;
            reason = "it is down before it leaves the station";
            return false;

            bool IsDownBefore(Recording r, double ut)
            {
                var touched = new HashSet<string>(StringComparer.Ordinal);
                GhostPlaybackLogic.CollectSurfaceCoupledBodies(r, touched, committed, beforeUT: ut, turnsInTheAirOf: planet);
                return touched.Contains(planet);
            }
        }

        // The wait docked there for the ground; null with a reason when no launch can wait for it. holdSeconds,
        // firstShiftSeconds: as for AimFromTheStation.
        private static GroundWaitArrivalAim AimAtTheGround(
            in LaunchPlanRequest request, in OrbitArrivalTurn.LandingEligibilityInputs unit, StationLap lap,
            double holdSeconds, double firstShiftSeconds, out string reason)
        {
            StationLockResult read = request.TargetStation;
            if (!TryFindTheWayDown(request, read, out MissionTripStop stop, out double undockUT, out reason))
                return null;
            double lapSeconds = read.Match.PeriodSeconds;
            if (lap == null || !TryReadStationAndPlanet(request, stop.DockUT, undockUT, out OrbitSegment station,
                    out TrajectoryMath.BoundaryFrame.BodyRotation planet))
            {
                reason = "the station's orbit is not known";
                return null;
            }
            DockedStay stay = DockedStay.TryRead(
                MoonTripPieces.DrawnFrom(unit.RecordedArrivalUT, request.MemberWindowByIndex, request.Committed, unit.LoopRiders, request.MemberIndices),
                stop.DockUT, undockUT, station, planet.BodyName, null, out reason);
            return stay == null ? null : GroundWaitArrivalAim.TryRead(
                stay, station, lapSeconds, lap, planet, RoomToWaitDocked(request, unit) - lapSeconds,
                WaitAtTheEdge(lap, lapSeconds, holdSeconds, firstShiftSeconds), out reason, request.Settings.FollowsTimingOf106);
        }

        /// <summary>Whether the launches worked out for a flight that comes down after its stay at a station no turn over the
        /// ground follows wait docked for that ground. One that cannot is worked out again without the station.</summary>
        private static bool WaitsDockedForTheGround(ref LaunchPlanRequest request, LaunchPlan launch)
        {
            bool waits = launch.Reaim.HasValue && launch.Reaim.Value.LandingTurnEligible && launch.Reaim.Value.LandsFromUT.HasValue;
            if (waits)
                KeepReading(request, request.TargetStation);
            if (!SuppressLogging)
                ParsekLog.InfoRateLimited("Reaim", "docked-wait-ground|" + request.Mission.Id + "|" + waits,
                    $"MissionLoopUnit: mission='{request.Mission.Name}' comes down from station={request.TargetStation.Candidate.StationPid} " +
                    $"to {request.TargetStation.Meeting.BodyName}: " + (waits ? "every launch waits docked until the landing place has come round"
                        : "the arrival is not turned to the station, reason=" + (launch.Reaim?.LandingTurnDecline ?? "no flight between planets")), 60.0);
            return waits;
        }

        private static StationLap LapToTurnTo(in LaunchPlanRequest request, in StationLockResult read, bool comesDown)
        {
            var geometry = (IStationGeometrySource)request.Bodies;
            StationLiveOrbit live = geometry.ReadStationOrbit(read.Candidate.StationPid, read.Candidate.StationGuid);
            TrajectoryMath.BoundaryFrame.BodyRotation? planet = geometry.BodyRotationOf(read.Meeting.BodyName);
            return LapAt(read.Meeting, live, planet, read.Match.PassUT, comesDown);
        }

        private static StationLap LapAt(
            in StationMeetingPoint meeting, in StationLiveOrbit live, TrajectoryMath.BoundaryFrame.BodyRotation? planet, double passUT, bool comesDown = false)
        {
            if (!live.Found || !planet.HasValue)
                return null;
            double pushed = 0.0;
            if (BallisticExtrapolator.TwoBodyOrbit.TryCreateFromSegmentStoredFrame(live.Elements, planet.Value.GravParameter, out BallisticExtrapolator.TwoBodyOrbit orbit))
                StationOrbitMatch.DriftOf(meeting, live, orbit, out pushed, out _);
            // It may stand off its recorded orbit both where the flight meets it and where a turn puts it.
            return StationLap.TryRead(live.Elements, planet.Value, passUT, comesDown, 2.0 * pushed / meeting.Inertial.magnitude);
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

        // The one moon of the station's planet the flight goes on to after its stay there, or passed before it and never came
        // back to; null for none. False for a flight that has several to meet, or that does neither: that one is timed to the
        // moon alone.
        private static bool TryReadMoonPastTheStation(
            in LaunchPlanRequest request, in StationLockResult read, out string moon, out bool before)
        {
            before = false;
            string found = null, planet = read.Meeting.BodyName;
            foreach (PhaseConstraint c in request.Extraction.Constraints)
                if (c.BodyName != planet && request.Bodies.ReferenceBodyName(c.BodyName) == planet)
                {
                    if (found != null && c.BodyName != found)
                    {
                        moon = null;
                        LogGoesOn(request, read, "several moons", false, "the flight goes to several moons there");
                        return false;
                    }
                    found = c.BodyName;
                }
            moon = found;
            if (found == null)
                return true;
            before = IsPassedBefore(request, planet, found, read.Candidate.UT);
            if (before || TryFindStay(request, read, out _))
                return true;
            LogGoesOn(request, read, found, false, "the flight does not leave the station again");
            return false;
        }

        // The flight comes to that moon and leaves it again before it meets the station, for the last time.
        private static bool IsPassedBefore(in LaunchPlanRequest request, string planet, string moon, double meetUT)
        {
            double[] crossings = MoonTrip.ReadNear(
                MoonTripPieces.DrawnFrom(double.NegativeInfinity, request.MemberWindowByIndex, request.Committed, new List<Recording>(), request.MemberIndices),
                planet, moon).CrossingUTs;
            return crossings.Length > 0 && crossings.Length % 2 == 0 && crossings[crossings.Length - 1] < meetUT;
        }

        private static void LogGoesOn(
            in LaunchPlanRequest request, in StationLockResult station, string moon, bool waits, string reason)
        {
            if (!SuppressLogging)
                ParsekLog.InfoRateLimited("Reaim", "docked-wait|" + request.Mission.Id + "|" + waits,
                    $"MissionLoopUnit: mission='{request.Mission.Name}' goes on from station={station.Candidate.StationPid} " +
                    $"to {moon}: " + (waits ? "every launch waits docked until the moon is in place"
                        : "timed to the moon alone, reason=" + reason), 60.0);
        }

        // The stop of the flight at the station it is timed to, when it leaves it again. It may come back there.
        private static bool TryFindStay(in LaunchPlanRequest request, in StationLockResult read, out MissionTripStop stop)
        {
            // The reading's own instant is where the two meet, some way before the dock.
            double meetUT = read.Candidate.UT;
            uint pid = read.Candidate.StationPid;
            stop = (request.Trip ?? request.ReadTrip)?.Stops.Find(
                s => s.StationPid == pid && s.UndockUTs.Exists(ut => ut > meetUT));
            return stop != null;
        }

        // A second station, round that moon: launches timed to the planet's own have the moon in place, not that station.
        private static bool DocksAtItsMoonToo(in LaunchPlanRequest request)
        {
            double afterUT = double.NegativeInfinity;
            if (request.MoonPastTheStation != null && TryFindStay(request, request.TargetStation, out MissionTripStop stay))
                afterUT = stay.UndockUTs.Find(ut => ut > stay.DockUT);
            else if (request.MoonBeforeTheStation == null)
                return false;
            return MoonStationLock.Read(request.MoonPastTheStation ?? request.MoonBeforeTheStation, afterUT, request.Tree,
                MissionMemberWindows.ComputeTimingMemberWindows(request.MemberWindowByIndex, request.Committed),
                request.Committed, request.Bodies as IStationGeometrySource).HaveMeeting;
        }

        /// <summary>
        /// Reads that second station into <see cref="LaunchPlanRequest.StationAtTheMoon"/>. A supply route is timed to its
        /// recorded one while the real one is not in its place, as for a second station round the planet
        /// (<see cref="ReadNextStationThere"/>).
        /// </summary>
        private static bool ReadStationAtItsMoon(ref LaunchPlanRequest request)
        {
            if (request.MoonPastTheStation == null || !TryFindStay(request, request.TargetStation, out MissionTripStop stay))
                return false;
            double afterUT = stay.UndockUTs.Find(ut => ut > stay.DockUT);
            StationLockResult read = Read(request);
            if (read.HaveMeeting && read.LiveRead && read.Match.Class != StationOrbitClass.Match && !request.Settings.ReadsStationsAsFlown)
                read = Read(WithStationsInTheirRecordedPlace(request));
            if (!read.HaveMeeting || StationLoopCancel.IsGroundMeeting(read.Candidate) || !(MoonStationLock.ClockOf(read).PeriodSeconds > 0.0))
                return false;
            request.StationAtTheMoon = read;
            return true;

            StationLockResult Read(in LaunchPlanRequest by) => MoonStationLock.Read(by.MoonPastTheStation, afterUT, by.Tree,
                MissionMemberWindows.ComputeTimingMemberWindows(by.MemberWindowByIndex, by.Committed),
                by.Committed, by.Bodies as IStationGeometrySource);
        }

        // The launches that have the first station in place and then, after the wait docked there, the one round the moon too.
        // False, with the request as without that one, when no launch can wait for both.
        private static bool MeetsBothStations(ref LaunchPlanRequest request, LaunchPlan asRecorded, out LaunchPlan launch)
        {
            launch = LaunchPlanner.Choose(LaunchMethods, request, asRecorded, false);
            StationLockResult there = request.StationAtTheMoon;
            string why = launch.Reaim?.NextStation != null && launch.Reaim.Value.LandingTurnEligible && launch.Reaim.Value.WaitsDockedAtItsStation
                ? null : launch.Reaim?.LandingTurnDecline ?? "no flight between planets";
            LogMoonStation(request.Mission, there, why == null
                ? "timed: every launch waits docked at the station before it until the moon and this one are in place"
                : "not timed together with the station before it: " + why);
            if (why != null)
            {
                request.StationAtTheMoon = default(StationLockResult);
                return false;
            }
            KeepReading(request, request.TargetStation);
            StationLockMemo.Remember(MoonStationLock.MemoKey(request.Mission.Id), there);
            return true;
        }

        private static StationMetNext TheOneAtTheMoon(in LaunchPlanRequest request)
        {
            StationLockResult read = request.StationAtTheMoon;
            return !read.HaveMeeting ? null : new StationMetNext
            {
                Pid = read.Candidate.StationPid,
                Recordings = RecordingsOf(read.Candidate.StationPid, read.Candidate.StationGuid, request.Committed),
                AsRecorded = read.AsRecorded,
                LateSeconds = -read.Match.BiasSeconds,
            };
        }

        // Every launch has that moon in place and what the flight meets there.
        private static bool MeetsThePlaceAtItsMoon(LaunchPlan launch)
            => launch.Reaim is Parsek.Reaim.ReaimMissionPlan plan && plan.LandingTurnEligible && plan.LandingHold.GroundTurnsByItself;

        /// <summary>
        /// Whether the launches worked out for a flight that goes on from its station to a moon wait docked for that moon.
        /// A flight that cannot is worked out again without the station, timed to the moon alone, as a flight to a moon
        /// is.
        /// </summary>
        private static bool WaitsDockedForItsMoon(ref LaunchPlanRequest request, LaunchPlan launch)
        {
            bool waits = launch.Reaim.HasValue && launch.Reaim.Value.LandingTurnEligible && launch.Reaim.Value.WaitsDockedAtItsStation;
            if (waits)
                KeepReading(request, request.TargetStation);
            LogGoesOn(request, request.TargetStation, request.MoonPastTheStation, waits,
                launch.Reaim?.LandingTurnDecline ?? "no flight between planets");
            return waits;
        }

        // Whether the launches worked out for a flight that passes a moon on its way to its station have both in place. One that
        // cannot is worked out again as a flight to that moon alone, like the one above.
        private static bool MeetsBothInOneTurn(ref LaunchPlanRequest request, LaunchPlan launch)
        {
            bool both = launch.Reaim.HasValue && launch.Reaim.Value.LandingTurnEligible && launch.Reaim.Value.MeetsItsMoonFirst;
            if (both)
                KeepReading(request, request.TargetStation);
            if (!SuppressLogging)
                ParsekLog.InfoRateLimited("Reaim", "past-a-moon|" + request.Mission.Id + "|" + both,
                    $"MissionLoopUnit: mission='{request.Mission.Name}' passes {request.MoonBeforeTheStation} on its way to " +
                    $"station={request.TargetStation.Candidate.StationPid}: " + (both ? "every launch has both in place"
                        : "timed to the moon alone, reason=" + (launch.Reaim?.LandingTurnDecline ?? "no flight between planets")), 60.0);
            return both;
        }

        // The aim at the moon from the station, with the wait docked there. holdSeconds, firstShiftSeconds: the wait at the
        // edge for the station in the first launch, and how much later than recorded that one arrives.
        private static OrbitWaitArrivalAim AimFromTheStation(
            in LaunchPlanRequest request, in OrbitArrivalTurn.LandingEligibilityInputs unit, HashSet<string> touched,
            StationLap lap, double holdSeconds, double firstShiftSeconds, out string reason)
        {
            StationLockResult read = request.TargetStation;
            string planet = read.Meeting.BodyName, moon = request.MoonPastTheStation;
            if (!TryFindStay(request, read, out MissionTripStop stay))
            {
                reason = "the stay at the station is not known";
                return null;
            }
            double arrivalUT = unit.RecordedArrivalUT;
            bool toStation = request.StationAtTheMoon.HaveMeeting;
            if (toStation && touched.Contains(moon))
            {
                reason = "the flight comes down to that moon too";
                return null;
            }
            MoonArrivalAim aim = MoonArrivalAim.AimAtTheMoon(planet, moon, arrivalUT,
                toStation ? MoonArrivalAim.MoonPart.StaysWithStation
                    : touched.Contains(moon) ? MoonArrivalAim.MoonPart.TurnsWithGround : MoonArrivalAim.MoonPart.TurnsWithPath,
                request.MemberWindowByIndex, request.Committed, unit.LoopRiders, request.MemberIndices, request.Bodies, request.Limits, out reason);
            if (aim == null)
                return null;
            bool inWholeLaps = lap?.Axis != null || TryReadStationAndPlanet(request, stay.DockUT, stay.UndockUT, out OrbitSegment around, out _)
                && !LowOrbitWait.IsRound(around, lap?.PushedShare ?? 0.0);
            if (toStation || inWholeLaps)
                aim.MetLaterBy = (laterSeconds, psi) => laterSeconds;
            aim.GroundTurnsByTheClock = inWholeLaps;
            List<MoonTrip.Piece> pieces = MoonTripPieces.DrawnFrom(
                arrivalUT, request.MemberWindowByIndex, request.Committed, unit.LoopRiders, request.MemberIndices);
            double atMoonUT = MoonTrip.ReadNear(pieces, planet, moon).CrossingUTs[0];
            double undockUT = stay.UndockUTs.FindLast(ut => ut > stay.DockUT && ut <= atMoonUT);
            if (!(undockUT > stay.DockUT))
            {
                reason = "the flight was at that moon before it left the station";
                return null;
            }
            OrbitWaitArrivalAim docked =
                AimFromTheStation(request, unit, aim, pieces, stay, undockUT, lap, holdSeconds, firstShiftSeconds, out reason);
            if (docked == null || !toStation)
                return docked;
            LaunchPlanRequest moonAlone = request;
            moonAlone.StationAtTheMoon = default(StationLockResult);
            OrbitWaitArrivalAim alone = AimFromTheStation(moonAlone, unit, touched, lap, holdSeconds, firstShiftSeconds, out reason);
            return alone == null ? null : docked.OrElse(alone);
        }

        // The wait docked there up to undockUT for `aim`, whichever that is.
        private static OrbitWaitArrivalAim AimFromTheStation(
            in LaunchPlanRequest request, in OrbitArrivalTurn.LandingEligibilityInputs unit, IWaitedFor aim, List<MoonTrip.Piece> pieces,
            MissionTripStop stay, double undockUT, StationLap lap, double holdSeconds, double firstShiftSeconds, out string reason, bool onlyInWholeLaps = false)
        {
            if (!TryReadStationAndPlanet(request, stay.DockUT, undockUT, out OrbitSegment station,
                    out TrajectoryMath.BoundaryFrame.BodyRotation planet))
            {
                reason = "the station's orbit is not known";
                return null;
            }
            double lapSeconds = request.TargetStation.Match.PeriodSeconds;
            OrbitWaitArrivalAim docked = OrbitWaitArrivalAim.TryReadDocked(
                aim, pieces, stay.DockUT, undockUT, station, lapSeconds, planet,
                WaitAtTheEdge(lap, lapSeconds, holdSeconds, firstShiftSeconds),
                out reason, MoonStationLock.ClockOf(request.StationAtTheMoon), lap?.PushedShare ?? 0.0,
                request.Settings.FollowsTimingOf106 ? null : lap, RoomToWaitDocked(request, unit), onlyInWholeLaps);
            if (docked == null)
                return null;
            if (RoomToWaitDocked(request, unit) >= lapSeconds + docked.LongestWaitSeconds)
                return docked;
            reason = "the next launch leaves too soon for the wait at the station";
            return null;
        }

        // The orbit of the station the arrival is timed to, at the recorded times, and its planet.
        private static bool TryReadStationAndPlanet(
            in LaunchPlanRequest request, double dockUT, double undockUT, out OrbitSegment station, out TrajectoryMath.BoundaryFrame.BodyRotation planet)
        {
            StationLockResult read = request.TargetStation;
            var geometry = (IStationGeometrySource)request.Bodies;
            StationLiveOrbit live = geometry.ReadStationOrbit(read.Candidate.StationPid, read.Candidate.StationGuid);
            TrajectoryMath.BoundaryFrame.BodyRotation? body = geometry.BodyRotationOf(read.Meeting.BodyName);
            station = live.Found ? ClimbStayOrbit.Of(live.Elements, -read.Match.BiasSeconds, dockUT, undockUT) : default(OrbitSegment);
            planet = body ?? default(TrajectoryMath.BoundaryFrame.BodyRotation);
            return live.Found && body.HasValue;
        }

        // How long the clock waits at the edge for that station, for (arrivalShift, turn).
        private static Func<double, double, double> WaitAtTheEdge(StationLap lap, double lapSeconds, double holdSeconds, double firstShiftSeconds)
            => (shift, psi) => LandingTurnHold.TurnedHoldSeconds(
                LandingTurnHold.HoldArrivingLater(holdSeconds, shift - firstShiftSeconds, lapSeconds), lap.ClockDegrees(psi), lapSeconds);

        // How long a launch may wait at the target. Those that may yet leave up to a day early, to turn the way out, need that
        // day too.
        private static double RoomToWaitDocked(in LaunchPlanRequest request, in OrbitArrivalTurn.LandingEligibilityInputs unit)
        {
            double day = unit.LaunchHoldPeriodSeconds > 0.0 ? 0.0 : Math.Abs(request.Bodies.RotationPeriod(request.Extraction.LaunchBodyName));
            return OrbitArrivalTurn.RoomToWaitSeconds(unit) - (day > 0.0 && !double.IsInfinity(day) ? day : 0.0);
        }

        /// <summary>
        /// The second station round the target, where the flight goes on to it from the one it is timed to
        /// (<see cref="StationMetNext"/>), with its live reading and the undock before it; null for a flight that does not,
        /// comes back to the first one after it, or comes to one that goes round as no turn about the planet's pole follows. A
        /// supply route holds while that one is not in its place, and is timed to its recorded one (<see cref="TryReadAsRecorded"/>).
        /// </summary>
        private static StationMetNext ReadNextStationThere(
            in LaunchPlanRequest request, out StationLockResult read, out MissionTripStop stay, out double undockUT, out string reason, bool waitsInWholeLaps = false)
        {
            read = default(StationLockResult);
            undockUT = double.NaN;
            StationLockResult first = request.TargetStation;
            if (!TryFindNextStop(request, first, out stay, out MissionTripStop to, out reason))
                return null;
            undockUT = stay.UndockUT;
            StationLockFocus focus = (request.Trip ?? request.ReadTrip).FocusAt(to.DockUT);
            LaunchPlanRequest by = request;
            read = ReadNext(by, focus);
            if (read.HaveMeeting && read.LiveRead && read.Match.Class != StationOrbitClass.Match && !request.Settings.ReadsStationsAsFlown)
            {
                by = WithStationsInTheirRecordedPlace(request);
                read = ReadNext(by, focus);
            }
            // Another planet's is a tour's to meet.
            if (!read.HaveMeeting || read.Meeting.BodyName != first.Meeting.BodyName || StationLoopCancel.IsGroundMeeting(read.Candidate))
                return null;
            if (read.Match.Class != StationOrbitClass.Match)
            {
                reason = "the second station is " + read.Match.Class;
                return null;
            }
            StationLap lap = LapToTurnTo(by, read, !waitsInWholeLaps);
            if (lap?.IsFollowed(request.Settings.FollowsTimingOf106) != true)
            {
                reason = "no turn about the pole follows the second station";
                return null;
            }
            return new StationMetNext
            {
                Pid = read.Candidate.StationPid,
                Recordings = RecordingsOf(read.Candidate.StationPid, read.Candidate.StationGuid, request.Committed),
                AsRecorded = read.AsRecorded,
                Lap = lap,
                LateSeconds = -read.Match.BiasSeconds,
            };
        }

        private static StationLockResult ReadNext(in LaunchPlanRequest request, StationLockFocus focus)
            => !focus.IsSet ? default(StationLockResult) : StationOriginLock.ReadDock(
                focus, "the dock at the second station did not resolve", request.Tree, request.MemberWindowByIndex, request.Committed,
                (IStationGeometrySource)request.Bodies);

        // The stop after the stay at `first`, at another station in orbit; false, with a reason, for a flight that comes back
        // to the first one after it.
        private static bool TryFindNextStop(
            in LaunchPlanRequest request, in StationLockResult first, out MissionTripStop stay, out MissionTripStop to, out string reason)
        {
            reason = null;
            to = null;
            if (!TryFindStay(request, first, out stay))
                return false;
            List<MissionTripStop> stops = (request.Trip ?? request.ReadTrip).Stops;
            int next = stops.IndexOf(stay) + 1;
            uint here = stay.StationPid;
            if (next >= stops.Count || stops[next].OnGround || stops[next].StationPid == here)
                return false;
            to = stops[next];
            if (stay.UndockUT <= to.DockUT && stops.FindIndex(next, s => s.StationPid == here) < 0)
                return true;
            reason = "the flight comes back to the first station after it";
            return false;
        }

        // The same with the wait docked at the first one for it; null, with one log line, when no launch can wait for it. The
        // arrival is then timed to the first one alone.
        private static StationMetNext WaitForTheNextStation(
            in LaunchPlanRequest request, in OrbitArrivalTurn.LandingEligibilityInputs unit, StationLap lap, bool comesDown,
            double holdSeconds, double firstShiftSeconds, out OrbitWaitArrivalAim wait, bool inWholeLaps = false)
        {
            wait = null;
            StationMetNext next = ReadNextStationThere(request, out StationLockResult read, out MissionTripStop stay, out double undockUT, out string why, inWholeLaps);
            if (next != null && comesDown)
                why = "the flight comes down to the planet's ground too";
            else if (next != null && lap?.IsFollowed(request.Settings.FollowsTimingOf106) != true)
                why = "no turn about the pole follows the first station";
            else if (next != null)
                wait = AimFromTheStation(
                    request, unit, new NextStationAim(next, read.Match.PeriodSeconds, next.Lap.Eccentricity),
                    MoonTripPieces.DrawnFrom(unit.RecordedArrivalUT, request.MemberWindowByIndex, request.Committed, unit.LoopRiders, request.MemberIndices),
                    stay, undockUT, lap, holdSeconds, firstShiftSeconds, out why, inWholeLaps);
            if ((next != null || why != null) && !SuppressLogging)
                ParsekLog.InfoRateLimited("Reaim", "next-station|" + request.Mission.Id + "|" + why,
                    $"MissionLoopUnit: mission='{request.Mission.Name}' goes on from station={request.TargetStation.Candidate.StationPid} " +
                    $"to station={read.Candidate.StationPid}: " + (wait != null ? "every launch waits docked until that one is in place"
                        : "timed to the first one alone, reason=" + why), 60.0);
            return wait == null ? null : next;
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

        private static Func<TrackSection, bool> BesideTheStation(uint pid, HashSet<string> recordings)
            => sec => sec.anchorVesselId == pid || (sec.anchorRecordingId != null && recordings.Contains(sec.anchorRecordingId));

        private static void ArriveAt(in StationLockResult read, StationLap lap, HashSet<string> recordings, ref ReaimMissionPlan plan)
        {
            plan.ArrivalStationPid = read.Candidate.StationPid;
            plan.ArrivalLap = lap;
            plan.ArrivalStationLateSeconds = -read.Match.BiasSeconds;
            plan.ArrivalStationRecordings = recordings;
            plan.ArrivalStationAsRecorded = read.AsRecorded;
        }

        // The flight comes down after its stay at a station no turn over the ground follows, and cannot wait there for the ground.
        private const string ReasonNoDockedWait = "no-docked-wait";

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
            unit.IsBesideItsStation = BesideTheStation(pid, station);
            // A moon goes round near the equator, so the way on to one turns about the pole as the ground does; and as that
            // to a second station does.
            StationMetNext next = TheOneAtTheMoon(request);
            OrbitWaitArrivalAim fromTheStation = null;
            StationLap lap = LapToTurnTo(request, read, true);
            if (request.MoonPastTheStation == null)
            {
                next = WaitForTheNextStation(request, unit, lap, comesDown, hold.HoldSeconds, firstShiftSeconds, out fromTheStation);
                lap = next != null || comesDown ? lap : LapToTurnTo(request, read, false);
                // No turn about the pole leads from the one to the other where one of them is tilted: the ship then leaves the first as it did in the recording.
                if (next == null && !comesDown && !request.Settings.FollowsTimingOf106)
                    next = WaitForTheNextStation(request, unit, lap, false, hold.HoldSeconds, firstShiftSeconds, out fromTheStation, true);
            }
            else if (!comesDown && !request.Settings.FollowsTimingOf106 && lap?.IsFollowed(false) == false)
                lap = LapToTurnTo(request, read, false);
            if (next != null)
            {
                Func<TrackSection, bool> besideTheFirst = unit.IsBesideItsStation;
                unit.IsBesideItsStation = sec => besideTheFirst(sec) || next.IsBeside(sec);
            }
            double daySeconds = request.Bodies.RotationPeriod(plan.TargetBody);
            StationAndGround both = comesDown && !request.GroundPastTheStation
                ? StationAndGround.TryMake(
                    lap, read.Match.PeriodSeconds, daySeconds, firstShiftSeconds, hold.HoldSeconds,
                    OrbitArrivalTurn.RoomToWaitSeconds(unit)) : null;
            if (both != null)
                unit.HoldAlignPeriodSeconds = both.PeriodSeconds;
            GroundWaitArrivalAim toTheGround = null;
            clock = default(ClockOfTheTurn);
            if (request.GroundPastTheStation)
            {
                lap = LapToTurnTo(request, read, false);
                toTheGround = AimAtTheGround(request, unit, lap, hold.HoldSeconds, firstShiftSeconds, out string notDocked);
                if (toTheGround == null)
                    return ReasonNoDockedWait + ":" + notDocked;
            }
            LaunchPlanRequest asked = request;
            OrbitArrivalTurn.LandingEligibilityInputs facts = unit;
            double firstHoldSeconds = hold.HoldSeconds;
            string moon = request.MoonPastTheStation;
            string decline = OrbitArrivalTurn.DecideStationArrival(new OrbitArrivalTurn.StationArrivalInputs
            {
                Unit = unit,
                HoldIsForTheStation = true,
                LapSeconds = both?.PeriodSeconds ?? read.Match.PeriodSeconds,
                MissShare = toTheGround?.OnlyWaits == true ? 0.0 : lap?.IsFollowed(request.Settings.FollowsTimingOf106) == true ? lap.StretchedShare : double.NaN,
                Touched = touched,
                MeetsTheGroundToo = both != null || toTheGround != null,
                FlownUntilUT = request.SpanEndUT,
                MoonPastTheStation = moon,
                MoonLapSeconds = moon == null ? 0.0 : request.Bodies.OrbitPeriod(moon),
                MoonDaySeconds = moon == null ? 0.0 : request.Bodies.RotationPeriod(moon),
                AimAtTheMoon = () =>
                {
                    fromTheStation = AimFromTheStation(
                        asked, facts, touched, lap, firstHoldSeconds, firstShiftSeconds, out string why);
                    return fromTheStation == null ? why : null;
                },
            }, outcome);
            if (decline != null)
            {
                outcome.TurnedCompanions.Clear();
                return decline;
            }
            // A stay recorded in samples alone holds no orbit to turn until the station's is put there.
            IDockedWait wait = (IDockedWait)toTheGround ?? fromTheStation;
            if (wait?.StayOrbit != null && !outcome.TurnedCompanions.Exists(r => r.RecordingId == wait.ShipRecordingId))
                outcome.TurnedCompanions.Add(asked.Committed.First(r => r?.RecordingId == wait.ShipRecordingId));
            plan.ArrivalMoon = moon;
            plan.MoonAim = (IMoonAim)toTheGround ?? fromTheStation;
            plan.LandsFromUT = toTheGround?.StandsFromUT;
            plan.NextStation = next;
            ArriveAt(read, lap, station, ref plan);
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

        /// <summary>What a flight between planets is drawn against at the real stations it is timed to: its docks
        /// round the target, and its stay at the one it starts from. Null for none.</summary>
        private static LoopStationApproachPlan ApproachesBetweenPlanets(in LaunchPlanRequest request, LaunchPlan launch)
        {
            LoopStationApproachPlan approaches = null;
            if (request.TargetStation.HaveDock
                && (launch.Reaim?.MeetsItsMoonFirst == true || IsHeldForTheStation(request, launch.ArrivalHold)))
            {
                approaches = LaterApproach(
                    request.TargetStation, 1, null, request.Mission, request.Tree, request.MemberWindowByIndex, request.Committed);
                GuideOntoTheStation(approaches, request.TargetStation, request);
                StationLockResult read = request.StationAtTheMoon;
                if (launch.Reaim?.NextStation != null && (read.HaveMeeting || ReadNextStationThere(request, out read, out _, out _, out _, true) != null))
                {
                    LoopStationApproachPlan next = LaterApproach(
                        read, GhostPlaybackLogic.SecondWaitAtTarget.NextStationDock, approaches, request.Mission, request.Tree, request.MemberWindowByIndex, request.Committed);
                    GuideOntoTheStation(next, read, request);
                    if (approaches == null)
                        approaches = next;
                    else
                        approaches.Next = next;
                }
                // Everything after the first stay there is turned as far as the station goes round.
                approaches = AddDocksBack(approaches, request.TargetStation, request.TargetStation.Dock.UT, request, launch.LoiterCuts);
            }
            else if (launch.Reaim?.MoonStations != null)
            {
                LaunchPlanRequest by = request;
                if (launch.DockAtTheMoon == null)
                    by.Bodies = request.StationsAtMoons.Bodies;
                approaches = ApproachesAt(DocksMetAtTheMoons(request, launch), by);
            }
            MoonLaunchTiming timing = launch.ReaimSchedule?.MoonLaunch;
            // The stay at the station it waits at, then the one it begins at.
            if (timing?.Station != null)
                approaches = AddStartStation(
                    approaches, TripFromItsStation(request, timing), timing.Station.AsRecorded, request.Mission, request.Tree, request.MemberWindowByIndex, request.Committed);
            return timing?.Climb?.First == null ? approaches
                : AddStartStation(
                    approaches, (request.Trip ?? request.ReadTrip).FromFirstStation(), timing.Climb.First.AsRecorded, request.Mission, request.Tree,
                    request.MemberWindowByIndex, request.Committed);
        }

        private static void GuideOntoTheStation(
            LoopStationApproachPlan approach, in StationLockResult read, in LaunchPlanRequest request, double besideFromUT = double.NaN)
        {
            if (approach != null)
                GuideOntoTheStation(
                    approach, (IStationGeometrySource)request.Bodies, read.Match.PassUT, request.Committed[approach.CarrierIndex],
                    request.MemberWindowByIndex[approach.CarrierIndex].StartUT, request.Mission.Name, besideFromUT);
        }

        private static void GuideOntoTheStation(
            LoopStationApproachPlan approach, IStationGeometrySource geometry, double passUT, Recording carrier, double windowStartUT, string name,
            double besideFromUT = double.NaN)
        {
            if (!StationApproachGuide.Guides(approach, besideFromUT))
                return;
            bool besideAtTheEnd = approach.SectionIndex >= 0;
            StationLiveOrbit live = geometry.ReadStationOrbit(approach.StationPid, approach.StationGuid);
            bool guided = live.Found && StationApproachGuide.TryApply(
                approach, carrier, windowStartUT, live.Elements, passUT, geometry.BodyRotationOf, besideFromUT);
            if (!SuppressLogging)
                ParsekLog.InfoRateLimited(LoopStationAnchor.Tag, "guide|" + name + "|" + approach.CarrierRecordingId + "|" + guided,
                    $"MissionLoopUnit: '{name}' was recorded {(besideAtTheEnd ? "with the station beside the ship for its last seconds alone" : "without the station beside the ship")}: " +
                    (guided ? "guided along its orbit, " + approach.Describe()
                        : "its own path does not say where it was, " + (besideAtTheEnd ? "nothing before them" : "timing only")),
                    60.0);
        }
    }
}
