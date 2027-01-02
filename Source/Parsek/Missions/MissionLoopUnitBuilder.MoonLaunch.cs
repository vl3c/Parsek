using System;
using System.Collections.Generic;
using System.Linq;
using Parsek.Reaim;

namespace Parsek
{
    // The builder half of a looped flight to another planet that starts at a moon (todo
    // REAIM-MOON-LAUNCH, docs/dev/plans/plan-reaim-moon-launch.md). The rules and the arithmetic are
    // MoonLaunchPlanner's; this finds the vessel line in the unit's members and says what it decided.
    internal static partial class MissionLoopUnitBuilder
    {
        /// <summary>
        /// The moon-timed schedule of a re-aim unit whose ship starts at a moon, or null (and nothing
        /// changed) when it does not, or keeps today's look. On success the re-aim plan is the one read
        /// from the planet on: the plan the classifier already gave when the flight was cut after the
        /// moon, or the one it refused when the whole flight is a single recording, in which case the
        /// transfer member is handed back too. <paramref name="cuts"/> are the loiter cuts the schedule
        /// counts, for the unit to run with. One log line whenever the ship starts at a moon and
        /// reaches another planet, a flight the classifier refuses for its own reason (another moon on
        /// the way) included; a flight that stays round the moon's planet logs nothing here.
        /// <paramref name="arrivalRefusal"/> is <see cref="MoonArrivalRefusal"/>'s answer.
        /// </summary>
        private static ReaimWindowPlanner.ReaimWindowSchedule? ResolveMoonLaunch(
            in LaunchPlanRequest request,
            string arrivalRefusal,
            bool roomToWaitAtTarget,
            ref ReaimMissionPlan plan,
            ref List<OrbitSegment> transferSegments,
            ref int transferMemberIndex,
            out List<GhostPlaybackLogic.LoopCut> cuts)
        {
            Mission mission = request.Mission;
            IReadOnlyList<Recording> committed = request.Committed;
            List<int> memberIndices = request.MemberIndices;
            IBodyInfo bodyInfo = request.Bodies;
            ConstraintExtraction extraction = request.Extraction;
            double spanStartUT = request.SpanStartUT, spanEndUT = request.SpanEndUT, referenceUT = request.ReferenceUT;
            cuts = null;
            int memberIndex = -1;
            MoonLaunchShape shape = default(MoonLaunchShape);
            double lineStartUT = double.NaN;
            int refusedIndex = -1;
            MoonLaunchShape refused = default(MoonLaunchShape);
            bool ownPlan = plan.Supported;
            if (ownPlan)
            {
                memberIndex = transferMemberIndex;
                shape = ReaimClassifier.ClassifyMoonLaunch(
                    LineSegmentsUpTo(committed, memberIndices, memberIndex, out lineStartUT), bodyInfo);
                // A hop between moons at the far end is a trip of its own to the classifier. The flight leaves
                // for the planet long before it, in a row that starts at the moon.
                if (shape.Found && plan.LaunchBody != shape.Planet)
                {
                    ownPlan = false;
                    memberIndex = -1;
                    shape = default(MoonLaunchShape);
                }
            }
            if (!ownPlan)
            {
                for (int m = 0; m < memberIndices.Count && !shape.Found; m++)
                {
                    int idx = memberIndices[m];
                    if (idx < 0 || idx >= committed.Count || committed[idx]?.OrbitSegments == null)
                        continue;
                    if (!ReaimClassifier.ClassifyMoonLaunch(committed[idx].OrbitSegments, bodyInfo).Found)
                    {
                        if (refusedIndex < 0)
                        {
                            refused = ReaimClassifier.ClassifyMoonLaunch(
                                LineSegmentsUpTo(committed, memberIndices, idx, out _), bodyInfo);
                            if (!refused.Found && !string.IsNullOrEmpty(refused.FlownTo))
                                refusedIndex = idx;
                        }
                        continue;
                    }
                    memberIndex = idx;
                    shape = ReaimClassifier.ClassifyMoonLaunch(
                        LineSegmentsUpTo(committed, memberIndices, idx, out lineStartUT), bodyInfo);
                }
            }
            if (memberIndex < 0 && refusedIndex >= 0)
            {
                memberIndex = refusedIndex;
                shape = refused;
            }
            if (memberIndex < 0 || string.IsNullOrEmpty(shape.LaunchMoon))
                return null;

            string decline = shape.Found ? null : shape.Reason;
            ReaimWindowPlanner.ReaimWindowSchedule sched = default(ReaimWindowPlanner.ReaimWindowSchedule);
            var segments = new List<OrbitSegment>(committed[memberIndex].OrbitSegments);
            segments.SortCounted((a, b) => a.startUT.CompareTo(b.startUT));
            ReaimMissionPlan moonPlan = ownPlan ? plan : shape.Plan;
            var orbits = new MoonOrbits(bodyInfo.OrbitPeriod(shape.LaunchMoon),
                shape.OuterMoon == null ? 0.0 : bodyInfo.OrbitPeriod(shape.OuterMoon));
            bool groundLaunch = false, needsPadDay = false;
            LaunchStation station = null;
            // Up from the moon's ground to a station round it first: the ship waits there, and leaves as one that starts there.
            ClimbToStation climb = decline != null || arrivalRefusal == MoonLaunchPlanner.DeclineStationNotFollowed ? null
                : ReadClimbAtTheMoon(request, shape, moonPlan, memberIndex, out station);
            if (decline == null)
                decline = MoonLaunchPlanner.DecideDecline(
                    climb != null || StartsBesideItsStation(request, shape.LaunchMoon, lineStartUT) ? lineStartUT : spanStartUT, lineStartUT,
                    shape.LaunchMoon, moonPlan.LaunchBody, moonPlan.TargetBody,
                    orbits.InnerSeconds, bodyInfo.RotationPeriod(shape.LaunchMoon),
                    extraction.Constraints, bodyInfo.ReferenceBodyName, out groundLaunch, out needsPadDay, shape.OuterMoon)
                    ?? arrivalRefusal;
            if (climb == null && decline == null && groundLaunch)
                climb = ReadWayDownAtTheMoon(request, shape, moonPlan, memberIndex, orbits, needsPadDay);
            if (climb?.WaitsOnTheGround == false)
                groundLaunch = needsPadDay = false;
            else if (decline == null || decline == MoonLaunchPlanner.DeclineStationNotFollowed)
                station = ReadStationAtTheMoon(request, shape, groundLaunch || needsPadDay);
            // Left again as before: on whole orbits of the moon, wherever the station then is.
            if (decline == MoonLaunchPlanner.DeclineStationNotFollowed)
            {
                decline = null;
                station = null;
            }
            MoonPadWait pad = null;
            if (decline == null && needsPadDay)
            {
                // A ship that waits on the ground lifts off in time, and waits for nothing in its parking orbit.
                string noParking = climb != null ? MoonLaunchPlanner.WaitsOnTheGround
                    : ResolveMoonPadWait(committed, memberIndices, memberIndex, shape, bodyInfo, out pad);
                if (noParking != null)
                    pad = MoonPadWait.WithoutParking(bodyInfo.RotationPeriod(shape.LaunchMoon), shape.MoonExitUT, noParking);
            }
            if (decline == null)
            {
                cuts = CutsOfAMoonLaunch(request, shape, memberIndex, segments, groundLaunch || station != null, climb);
                double cutBeforeDeparture = moonPlan.RecordedDepartureUT
                    - GhostPlaybackLogic.CompressSpanUT(moonPlan.RecordedDepartureUT, cuts);
                double cutBeforeMoonExit = shape.MoonExitUT
                    - GhostPlaybackLogic.CompressSpanUT(shape.MoonExitUT, cuts);
                while (true)
                {
                    sched = MoonLaunchPlanner.Plan(
                        shape.LaunchMoon, orbits,
                        bodyInfo.OrbitPeriod(moonPlan.LaunchBody), bodyInfo.OrbitPeriod(moonPlan.TargetBody),
                        moonPlan.RecordedDepartureUT, moonPlan.RecordedTransferTofSeconds,
                        cutBeforeDeparture, Math.Max(0.0, cutBeforeDeparture - cutBeforeMoonExit),
                        spanStartUT, spanEndUT, referenceUT, pad, shape.MoonExitUT,
                        launchNotBeforeUT: referenceUT,
                        waitAtTargetSeconds: LongestWaitAtTarget(request, moonPlan.TargetBody, roomToWaitAtTarget),
                        station: station, climb: climb, kept: request.Kept);
                    if (sched.Valid || !(climb?.AimedInstead is ClimbToStation aimed))
                        break;
                    climb = aimed;
                }
                if (!sched.Valid)
                    decline = MoonLaunchPlanner.DeclineSchedule + sched.Reason;
            }

            if (!SuppressLogging)
            {
                ParsekLog.Info("Reaim", MoonLaunchPlanner.FormatDecision(
                    mission.Name, shape.LaunchMoon, moonPlan.LaunchBody ?? shape.Planet,
                    moonPlan.TargetBody ?? shape.FlownTo,
                    shape.MoonExitUT, decline, sched.MoonLaunch));
            }
            if (decline != null)
                return null;

            if (!ownPlan)
            {
                plan = moonPlan;
                transferSegments = segments;
                transferMemberIndex = memberIndex;
            }
            return sched;
        }

        // The laps left out of a flight that starts at a moon.
        private static List<GhostPlaybackLogic.LoopCut> CutsOfAMoonLaunch(
            in LaunchPlanRequest request, in MoonLaunchShape shape, int memberIndex, List<OrbitSegment> segments, bool keepsItsParking,
            ClimbToStation climb)
        {
            List<GhostPlaybackLogic.LoopCut> cuts = KeepOneLapEach(LapsEveryShipLetsChange(request, memberIndex, segments));
            double moonExitUT = shape.MoonExitUT;
            string outerMoon = shape.OuterMoon;
            // A ground launch and the moon exit both need their whole moon orbits (or the pad's day
            // and the wait), so the parking between them is not cut. So do the undock from a station there and the exit.
            if (keepsItsParking)
                cuts.RemoveAll(c => c.StartUT < moonExitUT);
            // From a moon of a moon the ship leaves two: a lap cut between them moves the first exit off its place.
            else if (outerMoon != null)
                cuts.RemoveAll(c => c.StartUT < moonExitUT && c.StartUT >= segments.Find(s => s.bodyName == outerMoon).startUT);
            if (climb != null)
                LeaveOutTheStay(cuts, climb);
            if (GhostPlaybackLogic.TotalCutLength(cuts) >= request.SpanEndUT - request.SpanStartUT)
                cuts.Clear();
            return cuts;
        }

        /// <summary>
        /// Why a flight that starts at a moon does not take the moon's launch times, or null (also when it takes
        /// none for another reason, or does not start at a moon). It starts on the ground of a turning moon, has no
        /// orbit there to wait in and its windows do not turn; or, because of the way it ends, they would leave
        /// something it meets on the way or at the target out of place that is in place without them. What
        /// nothing times either way is no reason, since the moon at least is then right. How the arrival comes
        /// out is only known once the unit is worked out, so both are first worked out unseen on copies of
        /// <paramref name="launch"/>. Changes nothing itself.
        /// </summary>
        private static string MoonArrivalRefusal(in LaunchPlanRequest request, bool keepFirstLeg, LaunchPlan launch)
        {
            if (request.ForceFaithful || request.Settings.FollowsEarlierRules || !StartsAtSomeMoon(request))
                return null;
            string kept = null;
            LaunchPlan withMoon = TryWithMoonRefusal(request, keepFirstLeg, null, launch);
            MoonLaunchTiming timing = withMoon.ReaimSchedule?.MoonLaunch;
            if (withMoon.Reaim.HasValue && timing?.LeavesAStationAtItsMoon == true && !TurnsWithItsMoon(request, withMoon))
            {
                kept = MoonLaunchPlanner.DeclineStationNotFollowed;
                withMoon = TryWithMoonRefusal(request, keepFirstLeg, kept, launch);
                timing = withMoon.ReaimSchedule?.MoonLaunch;
            }
            if (!withMoon.Reaim.HasValue || timing == null)
                return kept;
            if (timing.Pad?.NoParkingReason != null && !TurnsWithItsMoon(request, withMoon))
                return timing.Pad.NoParkingReason;
            string gap = UntimedPart(request, withMoon, timing.MoonExitUT);
            if (gap == null)
                return kept;
            LaunchPlan without = TryWithMoonRefusal(request, keepFirstLeg, gap, launch);
            bool sameTrip = without.Reaim.HasValue
                && without.Reaim.Value.TargetBody == withMoon.Reaim.Value.TargetBody;
            if (sameTrip && UntimedPart(request, without, timing.MoonExitUT) == null)
                return gap;
            if (!SuppressLogging)
                ParsekLog.Info("Reaim",
                    $"MissionLoopUnit: mission='{request.Mission.Name}' moon launch takes the moon's times although a part " +
                    $"stays out of its place either way: {gap}");
            return kept;
        }

        private static LaunchPlan TryWithMoonRefusal(
            in LaunchPlanRequest request, bool keepFirstLeg, string moonRefusal, LaunchPlan launch)
        {
            LaunchPlan trial = launch.Copy();
            bool roomToWait = !LandsWithoutWaiting(request, keepFirstLeg, moonRefusal, launch);
            using (ParsekLog.SuppressScope())
                ApplyReaim(request, keepFirstLeg, moonRefusal, roomToWait, trial);
            return trial;
        }

        // One window may have no path that solves while the others do.
        private const int WindowsAskedForATurn = 3;

        /// <summary>Whether the launches of the worked-out <paramref name="trial"/> turn with their moon, read
        /// from its first windows on a copy: the launch side is settled after everything else.</summary>
        private static bool TurnsWithItsMoon(in LaunchPlanRequest request, LaunchPlan trial)
        {
            LaunchPlan settled = trial.Copy();
            using (ParsekLog.SuppressScope())
            {
                settled.Reaim = StampDepartureTurn(request, settled);
                EngageMoonTurn(request, settled);
            }
            MoonLaunchTurns turns = settled.ReaimSchedule?.MoonLaunch?.Turns;
            for (long window = 0; turns != null && window < WindowsAskedForATurn; window++)
                if (turns.For(window).Decline == null)
                    return true;
            return false;
        }

        /// <summary>The first thing the worked-out <paramref name="trial"/> meets out of its place: something at
        /// the target no wait suits, or a part in air or on the ground after <paramref name="moonExitUT"/> over a
        /// body whose ground is not lined up. Null when there is none. Pure.</summary>
        private static string UntimedPart(in LaunchPlanRequest request, LaunchPlan trial, double moonExitUT)
        {
            ReaimMissionPlan plan = trial.Reaim.Value;
            IBodyInfo bodies = request.Bodies;
            DestinationConstraintExtractor.DestinationConstraintSet dest =
                DestinationConstraintExtractor.ExtractDestinationConstraints(
                    request.Extraction.Constraints, plan.TargetBody, bodies);
            ArrivalHoldPlanner.ArrivalHoldResult hold = trial.ArrivalHold;
            bool landsOnTime = dest.HasLandingRotation
                && ((hold.Applied && !hold.IsConfigHold && (hold.IsJointHold || !hold.IsStationHold))
                || (trial.Descent.MemberIndices != null && !dest.HasStation));
            bool waits = !dest.Supported || dest.HasStation || dest.HasLandingRotation || dest.ConstrainedMoonCount > 0;
            if (waits && !hold.Applied && !landsOnTime)
                return MoonLaunchPlanner.DeclineArrivalNotTimed
                    + (hold.AmberReason != null ? " (" + hold.AmberReason + ")" : string.Empty);
            // Without the moon's times the launches suit the ground of the planet the plan leaves.
            bool suitsThePlanet = trial.ReaimSchedule?.MoonLaunch == null;
            bool GroundIsLinedUp(string body)
                => body == plan.TargetBody ? landsOnTime
                    : (suitsThePlanet && body == plan.LaunchBody)
                        || (hold.IsConfigHold && bodies.ReferenceBodyName(body) == plan.TargetBody
                            && ((hold.AmberReason == null && dest.MoonRotations.Exists(c => c.BodyName == body))
                                || MoonLaunchPlanner.TurnsWithItsOrbit(bodies.RotationPeriod(body), bodies.OrbitPeriod(body))));
            return HasAirOrGroundPartAfter(request.Committed, request.MemberIndices, moonExitUT, GroundIsLinedUp)
                ? MoonLaunchPlanner.DeclineAirOrGround : null;
        }

        /// <summary>Whether any member's first orbit is round a moon, which a flight that starts at one needs.
        /// Pure.</summary>
        private static bool StartsAtSomeMoon(in LaunchPlanRequest request)
        {
            foreach (int m in request.MemberIndices)
            {
                List<OrbitSegment> segments = m >= 0 && m < request.Committed.Count
                    ? request.Committed[m]?.OrbitSegments : null;
                if (segments == null || segments.Count == 0)
                    continue;
                OrbitSegment first = segments[0];
                foreach (OrbitSegment s in segments)
                    if (s.startUT < first.startUT)
                        first = s;
                string planet = string.IsNullOrEmpty(first.bodyName) ? null : request.Bodies.ReferenceBodyName(first.bodyName);
                if (!string.IsNullOrEmpty(planet) && !string.IsNullOrEmpty(request.Bodies.ReferenceBodyName(planet)))
                    return true;
            }
            return false;
        }

        /// <summary>The longest a run may have to wait at the target for what it meets there: one period of
        /// each thing (its ground, a station, its moons), 0 for a plain orbit. A landing whose every launch
        /// turns its way in waits for no ground. Pure.</summary>
        private static double LongestWaitAtTarget(
            in LaunchPlanRequest request, string target, bool roomToWaitAtTarget)
        {
            if (request.StationsAtMoons?.RoomToWaitDocked > 0.0)
                return request.StationsAtMoons.RoomToWaitDocked;
            DestinationConstraintExtractor.DestinationConstraintSet dest =
                DestinationConstraintExtractor.ExtractDestinationConstraints(
                    request.Extraction.Constraints, target, request.Bodies);
            double longest = dest.HasStation ? dest.StationPeriodSeconds : 0.0;
            if (dest.Supported)
                foreach (PhaseConstraint c in dest.Constraints)
                    if (c.Kind != ConstraintKind.Rotation
                        || (roomToWaitAtTarget && request.RotationMode != TransitedBodyRotationMode.Drop))
                        longest += Math.Abs(c.PeriodSeconds);
            return double.IsNaN(longest) || double.IsInfinity(longest) ? 0.0 : longest;
        }

        /// <summary>The anchor and cadence a wait at the target is worked out from. A flight that starts at a
        /// moon gets there later by its first wait round the moon, and its launches may come closer together
        /// than the cadence says; the unit's own on every other. Pure.</summary>
        private static double ArrivalAnchorUT(LaunchPlan launch)
            => launch.PhaseAnchorUT + (launch.ReaimSchedule?.MoonLaunch?.FirstWaitSeconds ?? 0.0);

        private static double ArrivalCadenceSeconds(LaunchPlan launch)
            => launch.CadenceSeconds - (launch.ReaimSchedule?.MoonLaunch?.SpreadSeconds ?? 0.0);

        /// <summary>
        /// Whether the windows of a moon launch may turn (<see cref="MoonLaunchTurns"/>), stamped on
        /// <paramref name="plan"/> with the recordings that turn with the transfer member: the departure
        /// turn's own unit rules (<see cref="OrbitDepartureTurn.DecideEligibility(in OrbitDepartureTurn.EligibilityInputs, out string)"/>
        /// asked for a launch moon) and a moon whose orbit a turn follows, about the planet's pole or about
        /// the orbit's own normal. That second one tilts, which no ground does: it needs a flight that never
        /// touches the air or ground of either body (<paramref name="surfaceCoupled"/> names those), or one that
        /// starts on the moon's ground and is launched when that has turned as far as the moon. A unit
        /// that may not keeps its launches on whole moon orbits, bit for bit; one Info line says why.
        /// </summary>
        private static void StampMoonTurn(
            in LaunchPlanRequest request, OrbitDepartureTurn.EligibilityInputs inputs,
            ReaimWindowPlanner.ReaimWindowSchedule schedule, HashSet<string> surfaceCoupled, ref ReaimMissionPlan plan)
        {
            MoonLaunchTiming timing = schedule.MoonLaunch;
            if (timing.Ground != null)
            {
                StampGroundTurn(request, inputs, schedule, ref plan);
                return;
            }
            IReadOnlyList<Recording> committed = request.Committed;
            inputs.LaunchMoon = timing.LaunchMoon;
            inputs.StartStation = timing.Station;
            inputs.FirstLeg = timing.Climb;
            HashSet<string> atTheStart = RecordingsOf(inputs.StartStation?.Pid ?? 0, inputs.StartStation?.Guid, committed);
            atTheStart.UnionWith(RecordingsOf(timing.Climb?.First?.Pid ?? 0, timing.Climb?.First?.Guid, committed));
            inputs.StartStationRecordings = atTheStart;
            inputs.DockedStayRecordings = timing.Climb?.StayRecordings;
            bool ofAMoon = timing.Orbits.OuterSeconds > 0.0;
            inputs.LaunchOuterMoon = ofAMoon ? request.Bodies.ReferenceBodyName(timing.LaunchMoon) : null;
            // What stands on the moon's ground before a wait docked turns with that ground, not with what is flown after it.
            if (timing.Climb?.WaitsOnTheGround == false && timing.LaunchMoon != null)
                surfaceCoupled = new HashSet<string>(surfaceCoupled.Where(b => b != timing.LaunchMoon));
            string detail = null;
            LaunchTurnAxis axis = null;
            string decline = !OrbitDepartureTurn.IsSwitchOn ? "switch-off"
                : OrbitDepartureTurn.DecideEligibility(inputs, out detail);
            MoonLaunchAim aim = null;
            if (decline == null && timing.LaunchMoon == null)
                axis = timing.Station.Axis;
            else if (decline == null)
            {
                // What stands on the moon's ground or goes round its pole turns about that pole, not with the moon's orbit.
                bool atTheMoon = timing.Pad != null || timing.LeavesAStationAtItsMoon;
                decline = ofAMoon ? MoonLaunchPlanner.DeclineTwoMoons
                    : timing.LeavesAStationAtItsMoon && !timing.Station.GoesRoundEvenly ? MoonLaunchPlanner.DeclineStationNotLevel
                    : ReaimPlaybackResolver.MoonTurnMissesTheMoon(
                    timing.LaunchMoon, plan.LaunchBody, timing.MoonExitUT, timing.MoonPeriodSeconds, out axis, out detail);
                if (decline == null && axis != null)
                    decline = MoonLaunchPlanner.DecideTiltedTurnDecline(
                        surfaceCoupled, timing.LaunchMoon, plan.LaunchBody, atTheMoon, out detail);
                string notAimed = null;
                // Turned with this moon's ground, the ship passes the edge of its space a little off its path past it: there it is
                // aimed where it can be. And no turn carries some moons along, or none this flight can take: it is aimed too.
                if (decline != null || (axis != null && atTheMoon))
                    aim = ReadMoonLaunchAim(request, inputs, timing, surfaceCoupled, plan, out notAimed);
                if (aim != null)
                {
                    axis = null;
                    decline = null;
                }
                else if (decline == null && axis != null && atTheMoon)
                {
                    axis = ReaimPlaybackResolver.MoonTurnAxisFromGround(axis, timing.LaunchMoon, plan.LaunchBody,
                        timing.MoonExitUT, FirstOrbitAfterMoon(inputs.Members, plan.LaunchBody, timing.MoonExitUT));
                    decline = axis == null ? MoonLaunchPlanner.DeclineNoExitOrbit : null;
                }
                if (decline != null)
                {
                    axis = null;
                    detail = (detail != null ? detail + "; " : string.Empty) + "not aimed: " + notAimed;
                }
            }
            LaterPieceSet pieces = null;
            if (decline == null)
            {
                pieces = LaunchPiecesOf(committed, inputs, schedule, plan);
                decline = pieces.Decline;
                detail = pieces.DeclinedPieceId;
            }
            plan.MoonTurnEligible = decline == null;
            plan.MoonTurnDecline = decline;
            plan.MoonTurnAxis = decline == null ? axis : null;
            plan.MoonExitAim = decline == null ? aim : null;
            ClimbToStation climb = timing.Climb;
            if (decline == null)
            {
                plan.LaunchPieces = climb == null ? pieces : pieces.Where(r => !climb.IsFlownBefore(r.StartUT));
                plan.ClimbPieces = climb == null ? null : pieces.Where(r => climb.IsFlownBefore(r.StartUT));
            }
            else if (!SuppressLogging)
                ParsekLog.Info("Reaim", "MissionLoopUnit: mission='" + request.Mission.Name + "' moon turn not eligible reason="
                    + decline + (detail != null ? " at=" + detail : string.Empty) + ": leaves " + timing.StartsAt
                    + (timing.LaunchMoon != null ? " on whole orbits of it" : " on whole laps"));
        }

        /// <summary>The ships of a flight that starts at <paramref name="timing"/>'s moon, aimed on the way from its
        /// edge (<see cref="MoonLaunchAim"/>), or null with <paramref name="reason"/>. From a moon of a moon they are
        /// aimed past both, the inner one's ground being all they may touch. Pure apart from the reads of the
        /// bodies.</summary>
        private static MoonLaunchAim ReadMoonLaunchAim(
            in LaunchPlanRequest request, in OrbitDepartureTurn.EligibilityInputs inputs, MoonLaunchTiming timing,
            HashSet<string> surfaceCoupled, in ReaimMissionPlan plan, out string reason)
        {
            reason = "the bodies' orbits are not known";
            LaunchStation station = timing.LeavesAStationAtItsMoon ? timing.Station : null;
            bool onTheGround = surfaceCoupled.Contains(timing.LaunchMoon);
            if (plan.KeptLeg != null || (station != null && onTheGround))
            {
                reason = plan.KeptLeg != null ? "it is aimed from its burn round the Sun"
                    : "it leaves a station round " + timing.LaunchMoon + " and is on its ground too";
                return null;
            }
            if (!(request.Bodies is IMoonOrbitSource orbits) || !(request.Bodies is IStationGeometrySource geometry))
                return null;
            IBodyInfo bodies = request.Bodies;
            // A second ship may leave a moon after the first has left the space of what that moon goes round.
            double lastUT = plan.RecordedSoiExitUT;
            // The way to this moon from a station of the planet is over by the wait, with a turn and a time of its own.
            double fromUT = timing.Climb?.Moon != null && request.Settings.AimsBetweenItsStations ? timing.Climb.HoldUT : double.NegativeInfinity;
            List<MoonTrip.Piece> pieces = MoonTripPieces.DrawnPieces(request.MemberWindowByIndex, request.Committed, inputs.LoopRiders, fromUT);
            // Everything is worked out against the moon's ground as it stands when the ship leaves, or the station there.
            double groundDay = onTheGround ? bodies.RotationPeriod(timing.LaunchMoon) : double.NaN;
            string outer = inputs.LaunchOuterMoon;
            if (outer == null)
                return OutOf(timing.LaunchMoon, plan.LaunchBody, groundDay,
                    timing.MoonExitUT, plan.RecordedSoiExitUT, plan.ParkingOrbit, out reason, from: station);
            if (surfaceCoupled.Contains(outer))
            {
                reason = "it is on the ground or in the air of " + outer + " too";
                return null;
            }
            OrbitSegment leaving = FirstAndLastOrbitRound(inputs.Members, outer, timing.MoonExitUT, out double innerExitUT);
            StationLiveOrbit lap = orbits.ReadBodyOrbit(timing.LaunchMoon);
            double signedLap = lap.Found && Math.Abs(lap.Elements.inclination) > 90.0
                ? -timing.MoonPeriodSeconds : timing.MoonPeriodSeconds;
            MoonLaunchAim inner = OutOf(timing.LaunchMoon, outer, groundDay, innerExitUT, timing.MoonExitUT, leaving, out reason);
            return inner == null ? null
                : OutOf(outer, plan.LaunchBody, signedLap, timing.MoonExitUT, plan.RecordedSoiExitUT,
                    plan.ParkingOrbit, out reason, timing.LaunchMoon)?.Around(inner);

            MoonLaunchAim OutOf(string moon, string planet, double day, double exitUT, double planetExitUT,
                OrbitSegment atPlanetExit, out string why, string moonOfTheMoon = null, LaunchStation from = null)
            {
                TrajectoryMath.BoundaryFrame.BodyRotation? at = geometry.BodyRotationOf(planet);
                TrajectoryMath.BoundaryFrame.BodyRotation? left = geometry.BodyRotationOf(moon);
                why = "the bodies' orbits are not known";
                return !at.HasValue || !left.HasValue ? null
                    : MoonLaunchAim.TryRead(moon, orbits.ReadBodyOrbit(moon), at.Value, left.Value.GravParameter,
                        bodies.SoiRadius(moon), bodies.OrbitPeriod(moon), day, exitUT, planetExitUT, atPlanetExit, lastUT, pieces, out why,
                        moonOfTheMoon, from);
            }
        }

        /// <summary>The last orbit the members fly round <paramref name="body"/> before
        /// <paramref name="untilUT"/>, and when the first one begins. Pure.</summary>
        private static OrbitSegment FirstAndLastOrbitRound(
            IReadOnlyList<Recording> members, string body, double untilUT, out double firstUT)
        {
            firstUT = double.PositiveInfinity;
            var last = default(OrbitSegment);
            for (int m = 0; members != null && m < members.Count; m++)
                foreach (OrbitSegment s in members[m]?.OrbitSegments ?? new List<OrbitSegment>())
                {
                    if (s.isPredicted || s.bodyName != body || !(s.startUT < untilUT))
                        continue;
                    firstUT = Math.Min(firstUT, s.startUT);
                    if (last.bodyName == null || s.startUT > last.startUT)
                        last = s;
                }
            return last;
        }

        /// <summary>
        /// Gives an eligible moon launch its turned windows (<see cref="MoonLaunchTiming.WithTurns"/>) and
        /// moves the unit's anchor and first departure by window 0's own shift, before anything reads
        /// either. A first window whose turn would leave the planet, or its moon, before the loop may start
        /// (<see cref="MoonLaunchTiming.NotBeforeUT"/>) gives way to the next. The wait at the target follows
        /// the moved departure. From the ground of a planet (<see cref="GroundLaunch"/>) each window first gets the path it
        /// flies (<see cref="WindowPaths"/>), and its launch the hour nearest that path's day. Changes nothing on every
        /// other unit.
        /// </summary>
        private static void EngageMoonTurn(in LaunchPlanRequest request, LaunchPlan launch)
        {
            if (!launch.Reaim.HasValue || !launch.Reaim.Value.MoonTurnEligible || !launch.ReaimSchedule.HasValue)
                return;
            ReaimMissionPlan plan = launch.Reaim.Value;
            LandingTurnHold.Terms landingHold = plan.LandingHold;
            double firstDepartureUT = launch.ReaimSchedule.Value.FirstDepartureUT;
            int transferMemberIndex = launch.TransferMemberIndex;
            Recording transfer = request.Committed[transferMemberIndex];
            MoonLaunchTurns turns;
            MoonWindowTurn first;
            bool fromGround = launch.ReaimSchedule.Value.MoonLaunch.Ground != null;
            string noPaths;
            ReaimWindowPlanner.ReaimWindowSchedule sched;
            ReaimWindowPlanner.ReaimWindowSchedule whole = MoonLaunchPlanner.OnWholeOrbits(launch.ReaimSchedule.Value);
            for (int start = 0; ; start++)
            {
                ReaimWindowPlanner.ReaimWindowSchedule unturned = whole;
                noPaths = null;
                if (fromGround)
                {
                    noPaths = DecideWindowPaths(request, launch, whole, out WindowPathTerms terms);
                    if (noPaths == null)
                        unturned = MoonLaunchPlanner.WithPaths(whole, WindowPaths.For(terms));
                }
                // The wait at the target that goes with this first departure.
                plan.LandingHold = landingHold.ArrivingLater(unturned.FirstDepartureUT - firstDepartureUT);
                ReaimMissionPlan turning = plan;
                ReaimMemberKey key = ReaimMemberKey.Compute(
                    transfer.RecordingId, transfer.OrbitSegments, turning, unturned);
                turns = unturned.MoonLaunch.TurnsFrom(unturned.FirstDepartureUT,
                    (window, ut, exitFixed) => ReaimPlaybackResolver.Shared.SolveMoonTurnAt(
                        key, transfer.OrbitSegments, turning, unturned, ut, exitFixed, window), plan.MoonExitAim,
                    (window, ut) => ReaimPlaybackResolver.Shared.SolveMoonTurnAt(
                        key, transfer.OrbitSegments, turning, unturned, ut, true, window, true));
                first = turns.For(0);
                sched = MoonLaunchPlanner.WithTurns(unturned, turns);
                if (start > 0 || unturned.FirstDepartureUT + (sched.PhaseAnchorUT - unturned.PhaseAnchorUT)
                        >= whole.MoonLaunch.NotBeforeUT)
                    break;
                whole = MoonLaunchPlanner.StartOneWindowLater(whole);
            }
            launch.ReaimSchedule = sched;
            launch.PhaseAnchorUT = sched.PhaseAnchorUT;
            double later = sched.FirstDepartureUT - firstDepartureUT;
            launch.ArrivalHold.HoldSeconds = LandingTurnHold.HoldArrivingLater(
                launch.ArrivalHold.HoldSeconds, later, launch.ArrivalHold.AlignPeriodSeconds);
            plan.LandingHold = landingHold.ArrivingLater(later);
            if (plan.LandingHold.Usable)
            {
                MoonLaunchTiming timing = sched.MoonLaunch;
                WindowPaths paths = sched.Paths;
                plan.LandingHold.WindowOffsetSeconds = paths == null ? (Func<long, double>)timing.DepartureOffsetSeconds
                    : window => timing.DepartureOffsetSeconds(window) + paths.FlightTimeChangeSeconds(window);
            }
            launch.Reaim = plan;
            if (!SuppressLogging)
            {
                var ic = System.Globalization.CultureInfo.InvariantCulture;
                ParsekLog.Info("Reaim", "MissionLoopUnit: mission='" + request.Mission.Name + "' "
                    + (fromGround ? "ground launch turn" : "moon turn") + " ELIGIBLE ("
                    + sched.MoonLaunch.StartsAt + (plan.MoonTurnAxis != null ? ", about its own orbit" : string.Empty)
                    + (plan.MoonExitAim != null ? ", aimed on the way [" + plan.MoonExitAim + "]" : string.Empty)
                    + (sched.MoonLaunch.LeavesAStationAtItsMoon ? ", from " + sched.MoonLaunch.Station.Describe()
                        : sched.MoonLaunch.Pad == null ? string.Empty : ", from its ground")
                    + "): window 0 "
                    + (first.Decline == null
                        ? (first.ExitFixed ? "on a whole lap or between two hours " : string.Empty) + "turn=" + first.TurnDegrees.ToString("F3", ic) + "deg launchShift="
                            + first.ShiftSeconds.ToString("F1", ic) + "s"
                        : (fromGround ? "on its best day reason=" : "on a whole orbit reason=") + first.Decline)
                    + " offBest=" + sched.MoonLaunch.OffBestSeconds(0).ToString("F1", ic)
                    + "s phaseAnchor=" + sched.PhaseAnchorUT.ToString("R", ic)
                    + " D0=" + sched.FirstDepartureUT.ToString("R", ic)
                    + " launch pieces=" + plan.LaunchPieces.TurnedIds.Length.ToString(ic));
            }
            if (fromGround)
                LogWindowPaths(request, noPaths, sched.Paths);
        }

        /// <summary>The launch-side turn of one window, for the unit's shift clocks; null on a unit
        /// whose windows do not turn. Pure.</summary>
        private static Func<MoonWindowTurn, LaunchSideTurn> LaunchSideTurnOf(
            ReaimMissionPlan? reaimPlan, ReaimWindowPlanner.ReaimWindowSchedule? reaimSchedule, IBodyInfo bodyInfo)
        {
            if (!reaimPlan.HasValue || !reaimSchedule.HasValue || reaimSchedule.Value.MoonLaunch?.Turns == null)
                return null;
            string planet = reaimPlan.Value.LaunchBody, moon = reaimSchedule.Value.MoonLaunch.LaunchMoon;
            double endUT = reaimPlan.Value.RecordedSoiExitUT;
            double planetDay = bodyInfo.RotationPeriod(planet), moonDay = moon == null ? 0.0 : bodyInfo.RotationPeriod(moon);
            LaunchTurnAxis axis = reaimPlan.Value.MoonTurnAxis;
            string outer = reaimPlan.Value.LaunchBodies(moon).OuterMoon;
            double outerDay = outer == null ? 0.0 : bodyInfo.RotationPeriod(outer);
            bool fromAStation = reaimSchedule.Value.MoonLaunch.LeavesAStationAtItsMoon;
            double moonInitialRotation = !fromAStation ? 0.0
                : (bodyInfo as IStationGeometrySource)?.BodyRotationOf(moon)?.InitialRotationDeg ?? 0.0;
            return window =>
            {
                var turn = new LaunchSideTurn(window.TurnDegrees, endUT, planet, planetDay, moon, moonDay, axis);
                if (outer == null)
                    return window.Exit == null || !fromAStation ? turn
                        : window.Exit.AtTheMoon.HasValue ? turn.FromTheStation(window.Exit.AtTheMoon.Value, moonInitialRotation)
                        : turn.FromTheStation(window.Exit.ExtraDegreesOn(moon));
                return window.Exit == null ? turn
                    : turn.Past(outer, outerDay, window.Exit.ExtraDegreesOn(outer), window.Exit.ExtraDegreesOn(moon));
            };
        }

        /// <summary>
        /// What a launch from the ground of a turning moon waits in: the last whole recorded revolution
        /// round that moon before the exit that was flown on rails all the way, with nothing on the ground
        /// from there on (the shift that keeps the burn on its orbit, <c>LoopUnit.LaunchCutForCycle</c>,
        /// would move it off its spot). That shift goes by the recorded instant, so it cannot tell one lap
        /// from the next: samples recorded inside the revolution, the ship's or a dropped stage's, would be
        /// drawn over the ground of the recorded lap on every one. Returns why there is none, or null. Pure.
        /// </summary>
        private static string ResolveMoonPadWait(
            IReadOnlyList<Recording> committed, List<int> memberIndices, int memberIndex,
            in MoonLaunchShape shape, IBodyInfo bodyInfo, out MoonPadWait pad)
        {
            pad = null;
            List<int> drawn = MembersAndDroppedStages(committed, memberIndices);
            bool sampled = false;
            bool OnRails(double fromUT, double toUT)
            {
                bool clear = !HasSampledPartIn(committed, drawn, fromUT, toUT);
                sampled |= !clear;
                return clear;
            }
            List<OrbitSegment> line = LineSegmentsUpTo(committed, memberIndices, memberIndex, out _);
            line.SortCounted((a, b) => a.startUT.CompareTo(b.startUT));
            if (!FindParkingRevolution(
                    line, shape.LaunchMoon, shape.MoonExitUT, bodyInfo.GravParameter, OnRails,
                    out double period, out double parkEndUT))
                return sampled ? MoonLaunchPlanner.DeclineSampledParking : MoonLaunchPlanner.DeclineNoParkingOrbit;
            if (HasGroundPartIn(committed, drawn, parkEndUT - period, shape.MoonExitUT))
                return MoonLaunchPlanner.DeclineGroundAfterParking;
            double maxMiss = MoonLaunchPlanner.MaxMoonExitMissSoi
                * bodyInfo.SoiRadius(shape.LaunchMoon) / bodyInfo.OrbitalVelocity(shape.LaunchMoon);
            pad = new MoonPadWait(
                bodyInfo.RotationPeriod(shape.LaunchMoon), period,
                Math.Min(parkEndUT, shape.MoonExitUT), shape.MoonExitUT,
                maxMiss > 0.0 ? maxMiss : double.PositiveInfinity);
            return null;
        }

        /// <summary>
        /// The recorded revolution a pad wait repeats: the last whole one the ship flew on rails round
        /// the launch moon before <paramref name="moonExitUT"/>. One recorded orbit piece that holds a
        /// whole revolution is taken first (it closes on itself exactly); else pieces of the same orbit
        /// (0.1%) that hold one together, which the recorder leaves at time-warp changes. A revolution
        /// <paramref name="onRails"/> refuses is passed over. False when the ship never went round.
        /// <paramref name="lineSegments"/> are the ship's own, sorted. Pure.
        /// </summary>
        internal static bool FindParkingRevolution(
            IReadOnlyList<OrbitSegment> lineSegments, string launchMoon, double moonExitUT,
            Func<string, double> gravParameter, Func<double, double, bool> onRails,
            out double periodSeconds, out double parkEndUT)
        {
            periodSeconds = double.NaN;
            parkEndUT = double.NaN;
            var atMoon = new List<OrbitSegment>();
            for (int i = 0; lineSegments != null && i < lineSegments.Count; i++)
                if (!lineSegments[i].isPredicted && lineSegments[i].bodyName == launchMoon
                    && lineSegments[i].endUT <= moonExitUT + 1.0)
                    atMoon.Add(lineSegments[i]);
            for (int i = atMoon.Count - 1; i >= 0; i--)
            {
                double period = ReaimLoiterCompressor.OrbitalPeriod(
                    atMoon[i].semiMajorAxis, gravParameter(launchMoon));
                if (!(period <= atMoon[i].endUT - atMoon[i].startUT)
                    || (onRails != null && !onRails(atMoon[i].endUT - period, atMoon[i].endUT)))
                    continue;
                periodSeconds = period;
                parkEndUT = atMoon[i].endUT;
                return true;
            }
            List<ReaimLoiterCompressor.LoiterRun> runs = ReaimLoiterCompressor.DetectRuns(
                atMoon, gravParameter, ReaimLoiterCompressor.DefaultSameOrbitRelThreshold);
            for (int i = runs.Count - 1; i >= 0; i--)
            {
                if (onRails != null && !onRails(runs[i].EndUT - runs[i].PeriodSeconds, runs[i].EndUT))
                    continue;
                periodSeconds = runs[i].PeriodSeconds;
                parkEndUT = runs[i].EndUT;
                return true;
            }
            return false;
        }

        /// <summary>The orbit round <paramref name="planet"/> the ship was on when it left its moon at
        /// <paramref name="moonExitUT"/>: the recorded one that begins nearest that; a default one, on no
        /// body, when none covers it. Pure.</summary>
        private static OrbitSegment FirstOrbitAfterMoon(
            IReadOnlyList<Recording> members, string planet, double moonExitUT)
        {
            var found = default(OrbitSegment);
            for (int m = 0; members != null && m < members.Count; m++)
                foreach (OrbitSegment s in members[m]?.OrbitSegments ?? new List<OrbitSegment>())
                    if (!s.isPredicted && s.bodyName == planet && s.endUT > moonExitUT
                        && Math.Abs(s.startUT - moonExitUT) <= OrbitDepartureTurn.ExitSlackSeconds
                        && (found.bodyName == null
                            || Math.Abs(s.startUT - moonExitUT) < Math.Abs(found.startUT - moonExitUT)))
                        found = s;
            return found;
        }

        /// <summary>The members, and the dropped stages drawn on their clock with their shift. Pure.</summary>
        private static List<int> MembersAndDroppedStages(IReadOnlyList<Recording> committed, List<int> memberIndices)
        {
            var drawn = new List<int>(memberIndices);
            var members = new HashSet<string>(StringComparer.Ordinal);
            foreach (int m in memberIndices)
                if (m >= 0 && m < committed.Count && committed[m]?.RecordingId != null)
                    members.Add(committed[m].RecordingId);
            for (int i = 0; i < committed.Count; i++)
                if (committed[i] != null && !memberIndices.Contains(i)
                    && (memberIndices.Contains(committed[i].LoopSyncParentIdx)
                        || (committed[i].IsDebris && !committed[i].UndockedHalf && committed[i].ParentAnchorRecordingId != null
                            && members.Contains(ShipRowId.Of(
                                committed[i].ParentAnchorRecordingId, ShipRowId.ShipOf(committed[i].RecordingId))))))
                    drawn.Add(i);
            return drawn;
        }

        /// <summary>True when any of the recordings was sampled frame by frame, not on rails, for some time
        /// between the two recorded instants (or holds samples and no orbit there, which are then what is
        /// drawn). Pure.</summary>
        internal static bool HasSampledPartIn(
            IReadOnlyList<Recording> committed, IReadOnlyList<int> indices, double fromUT, double toUT)
        {
            const double Touching = 0.01; // sections share their end instants with the orbit pieces
            for (int m = 0; m < indices.Count; m++)
            {
                List<TrackSection> sections = indices[m] >= 0 && indices[m] < committed.Count
                    ? committed[indices[m]]?.TrackSections : null;
                for (int t = 0; sections != null && t < sections.Count; t++)
                    if ((sections[t].referenceFrame != ReferenceFrame.OrbitalCheckpoint
                            || (sections[t].frames?.Count > 0 && !(sections[t].checkpoints?.Count > 0)))
                        && Math.Min(sections[t].endUT, toUT) - Math.Max(sections[t].startUT, fromUT) > Touching)
                        return true;
            }
            return false;
        }

        /// <summary>True when any member stood or drove on ground, or flew in air, between the two
        /// recorded instants. A low pass (Approach) is not asked: a burn out of a low orbit is one. Pure.</summary>
        internal static bool HasGroundPartIn(
            IReadOnlyList<Recording> committed, IReadOnlyList<int> memberIndices, double fromUT, double toUT)
        {
            for (int m = 0; m < memberIndices.Count; m++)
            {
                int idx = memberIndices[m];
                List<TrackSection> sections = idx >= 0 && idx < committed.Count
                    ? committed[idx]?.TrackSections : null;
                for (int t = 0; sections != null && t < sections.Count; t++)
                {
                    SegmentEnvironment env = sections[t].environment;
                    if (sections[t].endUT > fromUT && sections[t].startUT < toUT
                        && (env == SegmentEnvironment.Atmospheric || env == SegmentEnvironment.SurfaceMobile
                            || env == SegmentEnvironment.SurfaceStationary))
                        return true;
                }
            }
            return false;
        }

        /// <summary>
        /// True when any member was recorded in air, near the ground or on it after
        /// <paramref name="moonExitUT"/>, over a body whose ground <paramref name="isLinedUp"/> says no wait
        /// lines up: such a part is drawn over that turning ground, and a launch moved to suit the moon does
        /// not bring it round (the timing constraints do not always name it). Pure.
        /// </summary>
        internal static bool HasAirOrGroundPartAfter(
            IReadOnlyList<Recording> committed, IReadOnlyList<int> memberIndices, double moonExitUT,
            Func<string, bool> isLinedUp)
        {
            for (int m = 0; m < memberIndices.Count; m++)
            {
                int idx = memberIndices[m];
                List<TrackSection> sections = idx >= 0 && idx < committed.Count
                    ? committed[idx]?.TrackSections : null;
                for (int t = 0; sections != null && t < sections.Count; t++)
                {
                    SegmentEnvironment env = sections[t].environment;
                    if (sections[t].endUT > moonExitUT + 1.0
                        && (env == SegmentEnvironment.Atmospheric || env == SegmentEnvironment.Approach
                            || env == SegmentEnvironment.SurfaceMobile
                            || env == SegmentEnvironment.SurfaceStationary)
                        && !isLinedUp(MissionPhaseAnalyzer.SectionBody(sections[t])))
                        return true;
                }
            }
            return false;
        }

        /// <summary>
        /// The orbit segments of one member's vessel line up to and including that member: the chain
        /// pieces of the same launch that start no later than it. A line of one is the member itself.
        /// <paramref name="lineStartUT"/> is the earliest recorded UT of those pieces. Pure.
        /// </summary>
        private static List<OrbitSegment> LineSegmentsUpTo(
            IReadOnlyList<Recording> committed, List<int> memberIndices, int memberIndex, out double lineStartUT)
        {
            Recording last = committed[memberIndex];
            lineStartUT = last.StartUT;
            var segments = new List<OrbitSegment>(last.OrbitSegments);
            if (string.IsNullOrEmpty(last.ChainId))
                return segments;
            for (int m = 0; m < memberIndices.Count; m++)
            {
                int idx = memberIndices[m];
                if (idx == memberIndex || idx < 0 || idx >= committed.Count)
                    continue;
                Recording piece = committed[idx];
                if (piece == null || piece.ChainId != last.ChainId || piece.StartUT > last.StartUT
                    || piece.ChainBranch != last.ChainBranch)
                    continue;
                lineStartUT = Math.Min(lineStartUT, piece.StartUT);
                if (piece.OrbitSegments != null)
                    segments.AddRange(piece.OrbitSegments);
            }
            return segments;
        }
    }
}
