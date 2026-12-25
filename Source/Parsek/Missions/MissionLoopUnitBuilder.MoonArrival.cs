using System;
using System.Collections.Generic;
using Parsek.Reaim;

namespace Parsek
{
    // A flight round the Sun that ends at a moon of its target, or visits several (OrbitArrivalTurn.MoonArrival.cs):
    // what the rule reads of the unit.
    internal static partial class MissionLoopUnitBuilder
    {
        /// <summary>True for the hold that waits at the target's edge for one moon to stand as recorded.</summary>
        private static bool IsHeldForOneMoon(in ArrivalHoldPlanner.ArrivalHoldResult hold)
            => hold.Applied && hold.IsConfigHold && hold.ConfigMoonCount == 1;

        /// <summary>
        /// The hold that waits for the moon alone, for a flight down to a moon that turns by itself: every launch
        /// then takes a turn that has the landing place under it (<see cref="LandingTurnHold.Terms.TurnsOntoItsGround"/>),
        /// so a wait for both together, laps longer, is not needed. <paramref name="hold"/> itself for every
        /// other flight.
        /// </summary>
        private static ArrivalHoldPlanner.ArrivalHoldResult HoldForTheMoonAlone(
            in ArrivalHoldPlanner.ArrivalHoldResult hold,
            in DestinationConstraintExtractor.DestinationConstraintSet destination, double arrivalShiftSeconds, IBodyInfo bodies)
        {
            if (!hold.Applied || hold.ConfigMoonCount != 1 || destination.HasLandingRotation || destination.HasStation
                || destination.MoonRotations == null || destination.MoonRotations.Count == 0)
                return hold;
            string moon = destination.MoonRotations[0].BodyName;
            double lap = bodies.OrbitPeriod(moon), day = bodies.RotationPeriod(moon);
            return hold.AlignPeriodSeconds == lap || OrbitArrivalTurn.KeepsItsSide(lap, day)
                    || !LandingTurnHold.GroundComesRound(lap, day)
                ? hold : ArrivalHoldPlanner.HoldForOneMoon(hold.HoldAtUT, arrivalShiftSeconds, lap);
        }

        // How much later than recorded the unit's first launch reaches the target's edge, before any wait.
        private static double FirstArrivalShiftSeconds(LaunchPlan launch, double recordedArrivalUT, double spanStartUT)
            => ArrivalAnchorUT(launch) + (GhostPlaybackLogic.CompressSpanUT(recordedArrivalUT, launch.LoiterCuts) - spanStartUT)
                - recordedArrivalUT;

        // The wait at the target the landing turn is asked with: the unit's own, or on a flight to a moon of a moon
        // the one for the outer moon alone, and down to a moon that turns by itself the one for that moon alone.
        private static ArrivalHoldPlanner.ArrivalHoldResult HoldToTurnWith(
            LaunchPlan launch, in OrbitArrivalTurn.LandingEligibilityInputs unit,
            in DestinationConstraintExtractor.DestinationConstraintSet destination, double arrivalShiftSeconds, IBodyInfo bodies)
        {
            ArrivalHoldPlanner.ArrivalHoldResult own = launch.ArrivalHold;
            if (!own.Applied || own.IsStationHold || !(own.IsJointHold || own.IsConfigHold)
                || !OrbitArrivalTurn.TryFindMoon(unit, out _, out string outerMoon) || outerMoon == null)
                return HoldForTheMoonAlone(own, destination, arrivalShiftSeconds, bodies);
            ArrivalHoldPlanner.ArrivalHoldResult one =
                ArrivalHoldPlanner.HoldForOneMoon(unit.RecordedArrivalUT, arrivalShiftSeconds, bodies.OrbitPeriod(outerMoon));
            return one.Applied ? one : own;
        }

        /// <summary>
        /// Whether the unit's launches turn to the moon their hold waits for, with the station they dock with there
        /// in place too when that can be had (<see cref="MoonStationLock"/>); without the station when it cannot, for
        /// the reason logged and, where the station alone was asked for, in <paramref name="amber"/>.
        /// </summary>
        private static string DecideMoonArrival(
            in OrbitArrivalTurn.LandingEligibilityInputs unit, in ArrivalHoldPlanner.ArrivalHoldResult hold,
            in LaunchPlanRequest request, in DestinationConstraintExtractor.DestinationConstraintSet destination,
            OrbitArrivalTurn.LandingRiderOutcome outcome, ref ReaimMissionPlan plan, out ClockOfTheTurn clock, out string amber)
        {
            amber = null;
            if (request.MoonBeforeTheStation != null)
                return DecidePastAMoonToItsStation(unit, hold, request, outcome, ref plan, out clock);
            string held = destination.Constraints != null && destination.Constraints.Count == 1 ? destination.Constraints[0].BodyName : null;
            StationLockResult station = MoonStationLock.Read(held, unit.RecordedArrivalUT, request.Tree,
                MissionMemberWindows.ComputeTimingMemberWindows(request.MemberWindowByIndex, request.Committed),
                request.Committed, request.Bodies as IStationGeometrySource);
            StationLockMemo.Remember(MoonStationLock.MemoKey(request.Mission.Id), station);
            LandingTurnHold.PlaceAtMoon dock = MoonStationLock.ClockOf(station);
            string without = null;
            if (dock.PeriodSeconds > 0.0)
            {
                without = DecideMoonArrival(unit, hold, dock, true, request, outcome, ref plan, out clock);
                if (without == null)
                {
                    LogMoonStation(request.Mission, station, "timed: every launch takes a turn that has it at the dock");
                    return null;
                }
                outcome.TurnedCompanions.Clear();
                outcome.TurnedRiderIds.Clear();
                outcome.DeclinedCompanionId = outcome.DeclinedRiderId = null;
            }
            else if (station.HaveCandidate)
                without = station.Reason ?? station.State.ToString();
            string decline = DecideMoonArrival(
                unit, hold, default(LandingTurnHold.PlaceAtMoon), false, request, outcome, ref plan, out clock);
            if (without != null)
                LogMoonStation(request.Mission, station, "not timed: " + without);
            if (destination.MoonStation.HasValue)
                amber = "station round '" + held + "': " + (without ?? "the flight does not dock with it") + "; the launches wait for the moon alone";
            return decline;
        }

        // The station round the planet comes round in its own lap, and has to be where the turned way leads after the moon: a
        // place on a clock of its own, like the ground of a moon that turns by itself.
        private static string DecidePastAMoonToItsStation(
            OrbitArrivalTurn.LandingEligibilityInputs unit, in ArrivalHoldPlanner.ArrivalHoldResult hold, in LaunchPlanRequest request,
            OrbitArrivalTurn.LandingRiderOutcome outcome, ref ReaimMissionPlan plan, out ClockOfTheTurn clock)
        {
            clock = default(ClockOfTheTurn);
            StationLockResult read = request.TargetStation;
            StationLap lap = LapToTurnTo(request, read, true);
            if (read.Match.Class != StationOrbitClass.Match || !(lap?.MissShare <= StationLap.MaxMissShare))
                return OrbitArrivalTurn.ReasonStationOffTheTurn;
            if (!LandingTurnHold.GroundComesRound(request.Bodies.OrbitPeriod(request.MoonBeforeTheStation), read.Match.PeriodSeconds))
                return OrbitArrivalTurn.ReasonStationTooSlow;
            HashSet<string> station = RecordingsOf(read.Candidate.StationPid, read.Candidate.StationGuid, request.Committed);
            unit.IsBesideItsStation = BesideTheStation(read.Candidate.StationPid, station);
            string decline = DecideMoonArrival(unit, hold, new LandingTurnHold.PlaceAtMoon
            {
                PeriodSeconds = read.Match.PeriodSeconds, AheadSeconds = read.Match.BiasSeconds, DegreesOf = lap.ClockDegrees,
            }, false, request, outcome, ref plan, out clock);
            if (decline != null)
                return decline;
            ArriveAt(read, lap, station, ref plan);
            plan.MeetsItsMoonFirst = true;
            return null;
        }

        private static void LogMoonStation(Mission mission, in StationLockResult station, string what)
        {
            if (SuppressLogging)
                return;
            var ic = System.Globalization.CultureInfo.InvariantCulture;
            ParsekLog.InfoRateLimited("Reaim", "moon-station-" + (mission.Id ?? "") + "-" + what,
                $"MissionLoopUnit: mission='{mission.Name}' station={station.Candidate.StationPid.ToString(ic)} round " +
                $"{station.Meeting.BodyName ?? "?"} {what} (dock={station.Candidate.UT.ToString("F1", ic)} class={station.Match.Class} " +
                $"lap={station.Match.PeriodSeconds.ToString("F1", ic)}s ahead={station.Match.BiasSeconds.ToString("F1", ic)}s)", 60.0);
        }

        // station: what has to be in place beside the moon; toStation: it goes round that moon, else round the planet.
        private static string DecideMoonArrival(
            in OrbitArrivalTurn.LandingEligibilityInputs unit, in ArrivalHoldPlanner.ArrivalHoldResult hold,
            in LandingTurnHold.PlaceAtMoon station, bool toStation, in LaunchPlanRequest request,
            OrbitArrivalTurn.LandingRiderOutcome outcome, ref ReaimMissionPlan plan, out ClockOfTheTurn clock)
        {
            IMoonAim aimed = null;
            ClockOfTheTurn aimedClock = default(ClockOfTheTurn);
            string target = unit.TargetBody;
            double arrivalUT = unit.RecordedArrivalUT;
            IReadOnlyList<Recording> committed = request.Committed;
            IReadOnlyCollection<int> memberIndices = request.MemberIndices;
            IBodyInfo bodies = request.Bodies;
            IReadOnlyDictionary<int, GhostPlaybackLogic.LoopUnit.MemberWindow> memberWindows = request.MemberWindowByIndex;
            uint transferShip = unit.TransferMember?.VesselPersistentId ?? 0u;
            HashSet<string> touched = SurfaceCoupledBodiesOf(unit.Members, unit.LoopRiders, memberIndices, committed);
            IReadOnlyList<Recording> riders = unit.LoopRiders;
            string decline = OrbitArrivalTurn.DecideMoonArrival(new OrbitArrivalTurn.MoonArrivalInputs
            {
                Unit = unit,
                HoldIsForOneMoon = IsHeldForOneMoon(hold),
                OrbitPeriodOf = bodies.OrbitPeriod,
                RotationPeriodOf = bodies.RotationPeriod,
                OffTheTurnOf = m => ReaimPlaybackResolver.MoonOffPoleTurn(m, arrivalUT, bodies.OrbitPeriod(m)),
                AimAt = (m, outerMoon) =>
                {
                    MoonArrivalAim one = AimAtTheMoon(outerMoon ?? target, m, arrivalUT,
                        toStation ? MoonArrivalAim.MoonPart.StaysWithStation
                            : touched.Contains(m) && !GroundTurnsByItself(m) ? MoonArrivalAim.MoonPart.TurnsWithGround
                            : MoonArrivalAim.MoonPart.TurnsWithPath,
                        memberWindows, committed, riders, memberIndices, bodies, out string why);
                    if (one == null)
                        return why;
                    aimed = one;
                    aimedClock.DegreesOf = (arrivalShift, psi) => one.ClockDegrees(psi);
                    aimedClock.PathDegreesOf = one.PathDegrees;
                    if (outerMoon == null)
                        return null;
                    MoonArrivalAim other = AimAtTheMoon(target, outerMoon, arrivalUT, MoonArrivalAim.MoonPart.TurnsWithPath,
                        memberWindows, committed, riders, memberIndices, bodies, out why, m);
                    if (other == null)
                        return why;
                    var both = new MoonOfAMoonArrivalAim(other, one);
                    aimed = both;
                    aimedClock.DegreesOf = both.ClockDegrees;
                    aimedClock.PathDegreesOf = both.PathDegrees;
                    return null;
                },
                Touched = touched,
                StationLapSeconds = toStation ? station.PeriodSeconds : 0.0,
            }, outcome, out string moon, out string outerOne);
            clock = default(ClockOfTheTurn);
            bool toStationPastIt = station.PeriodSeconds != 0.0 && !toStation;
            // One turn has two things in place, no third.
            if (decline == null && toStationPastIt && (outerOne != null || touched.Contains(moon) && GroundTurnsByItself(moon)))
                decline = OrbitArrivalTurn.ReasonStation;
            if (decline != null)
            {
                outcome.TurnedCompanions.Clear();
                return decline;
            }
            plan.ArrivalMoon = moon;
            plan.ArrivalOuterMoon = outerOne;
            plan.MoonAim = aimed;
            clock = aimedClock;
            if (aimed != null && !SuppressLogging)
                ParsekLog.Info("Reaim", $"MissionLoopUnit: the ships are aimed at {aimed} of {target} on their last coast");
            clock.Place = station;
            if (!toStation && touched.Contains(moon) && GroundTurnsByItself(moon))
                clock.Place.PeriodSeconds = bodies.RotationPeriod(moon);
            // What has to be there beside the moon needs a second wait, which one hold of the clock does not give.
            if (outerOne == null && clock.Place.PeriodSeconds == 0.0)
                WaitInTheOrbit(ref plan, ref clock);
            return null;

            void WaitInTheOrbit(ref ReaimMissionPlan p, ref ClockOfTheTurn c)
            {
                string m = p.ArrivalMoon;
                MoonArrivalAim.MoonPart part = touched.Contains(m)
                    ? MoonArrivalAim.MoonPart.TurnsWithGround : MoonArrivalAim.MoonPart.TurnsWithPath;
                OrbitWaitArrivalAim waits = WaitForTheMoon(p.MoonAim as MoonArrivalAim, target, m, arrivalUT, part, transferShip,
                    memberWindows, committed, riders, memberIndices, bodies, out string why);
                if (!SuppressLogging)
                    ParsekLog.Info("Reaim", waits != null
                        ? $"MissionLoopUnit: the clock waits for {m} in the orbit round {target}: {waits}"
                        : $"MissionLoopUnit: no wait for {m} in an orbit round {target}: {why}");
                if (waits == null)
                    return;
                p.MoonAim = waits;
                c = new ClockOfTheTurn { DegreesOf = waits.ClockDegrees, PathDegreesOf = waits.PathDegrees, WaitsInOrbit = true };
            }

            bool GroundTurnsByItself(string m) => !OrbitArrivalTurn.KeepsItsSide(bodies.OrbitPeriod(m), bodies.RotationPeriod(m));
        }

        // How the clock of an aimed arrival goes with its turn (LandingTurnHold.Terms); empty where they are one angle.
        private struct ClockOfTheTurn
        {
            public Func<double, double, double> DegreesOf;
            public Func<double, double> PathDegreesOf;
            public Func<double, double, double> WaitSecondsOf;
            /// <summary>What has to be in place at the moon as well.</summary>
            public LandingTurnHold.PlaceAtMoon Place;
            /// <summary><see cref="LandingTurnHold.Terms.WaitsInOrbit"/>.</summary>
            public bool WaitsInOrbit;
        }

        // Everything the unit draws from the arrival on, read for its ships' ways to and from the moon.
        private static MoonArrivalAim AimAtTheMoon(
            string planet, string moon, double arrivalUT, MoonArrivalAim.MoonPart part,
            IReadOnlyDictionary<int, GhostPlaybackLogic.LoopUnit.MemberWindow> memberWindows,
            IReadOnlyList<Recording> committed, IReadOnlyList<Recording> riders, IReadOnlyCollection<int> memberIndices,
            IBodyInfo bodies, out string reason, string moonOfTheMoon = null)
        {
            TrajectoryMath.BoundaryFrame.BodyRotation? planetBody = (bodies as IStationGeometrySource)?.BodyRotationOf(planet);
            if (!(bodies is IMoonOrbitSource orbits) || !planetBody.HasValue)
            {
                reason = "the moons' orbits are not known";
                return null;
            }
            List<MoonTrip.Piece> pieces = DrawnFrom(arrivalUT, memberWindows, committed, riders, memberIndices);
            return MoonArrivalAim.TryRead(
                MoonTrip.ReadNear(pieces, planet, moon, moonOfTheMoon: moonOfTheMoon), pieces, orbits.ReadBodyOrbit(moon), planetBody.Value,
                bodies.GravParameter(moon), bodies.SoiRadius(moon), part, out reason);
        }

        // The aim at the moon (read here when a turn alone leads to it) with the wait in the orbit the ship flew
        // round the planet before; null with the reason when it flew none it can wait in.
        private static OrbitWaitArrivalAim WaitForTheMoon(
            MoonArrivalAim aim, string planet, string moon, double arrivalUT, MoonArrivalAim.MoonPart part, uint ship,
            IReadOnlyDictionary<int, GhostPlaybackLogic.LoopUnit.MemberWindow> memberWindows,
            IReadOnlyList<Recording> committed, IReadOnlyList<Recording> riders, IReadOnlyCollection<int> memberIndices,
            IBodyInfo bodies, out string reason)
        {
            reason = null;
            aim = aim ?? AimAtTheMoon(planet, moon, arrivalUT, part, memberWindows, committed, riders, memberIndices, bodies, out reason);
            TrajectoryMath.BoundaryFrame.BodyRotation? planetBody = (bodies as IStationGeometrySource)?.BodyRotationOf(planet);
            if (aim == null || !planetBody.HasValue)
                return null;
            List<MoonTrip.Piece> pieces = DrawnFrom(arrivalUT, memberWindows, committed, riders, memberIndices);
            return OrbitWaitArrivalAim.TryRead(
                aim, pieces, ship, planetBody.Value, MoonTrip.ReadNear(pieces, planet, moon).CrossingUTs[0], out reason);
        }

        private static List<MoonTrip.Piece> DrawnFrom(
            double fromUT, IReadOnlyDictionary<int, GhostPlaybackLogic.LoopUnit.MemberWindow> memberWindows,
            IReadOnlyList<Recording> committed, IReadOnlyList<Recording> riders, IReadOnlyCollection<int> memberIndices)
        {
            var pieces = new List<MoonTrip.Piece>();
            foreach (MoonTrip.Piece whole in DrawnPieces(memberWindows, committed, new List<Recording>()))
                Add(whole);
            foreach (Recording rider in riders)
                if (OrbitArrivalTurn.RidesUnitClock(rider, memberIndices))
                    Add(DrawnPiece(rider, double.NegativeInfinity, double.PositiveInfinity));
            return pieces;

            void Add(MoonTrip.Piece piece)
            {
                piece.FromUT = Math.Max(piece.FromUT, fromUT);
                if (piece.Recording != null && Math.Min(piece.ToUT, piece.Recording.EndUT) > piece.FromUT)
                    pieces.Add(piece);
            }
        }

        // The orbit round the Sun ends in the very instant of the arrival: read from a second later it is no part of
        // the way round the moons.
        private const double PastArrivalSeconds = 1.0;

        /// <summary>
        /// The hold of a flight to several moons of its target: its windows arrive at most this much later, up to
        /// <see cref="MoonsArrivalAim.LongestWaitSeconds"/> as far as the time between two launches allows
        /// (<paramref name="docksThere"/>: it docks with stations round them). False when the flight is none, or when not even one lap fits. <paramref name="unit"/> is
        /// read for its rooms and recordings alone. Pure.
        /// </summary>
        private static bool TryHoldForSeveralMoons(
            in OrbitArrivalTurn.LandingEligibilityInputs unit, IBodyInfo bodies, bool docksThere,
            out ArrivalHoldPlanner.ArrivalHoldResult hold)
        {
            hold = ArrivalHoldPlanner.ArrivalHoldResult.None;
            List<string> moons = OrbitArrivalTurn.MoonsAfterArrival(unit);
            if (moons.Count < 2 || OrbitArrivalTurn.TryFindMoon(unit, out _, out _))
                return false;
            double slowest = 0.0;
            foreach (string moon in moons)
                slowest = Math.Max(slowest, bodies.OrbitPeriod(moon));
            double room = unit.CadenceSeconds - unit.CompressedSpanSeconds
                - (unit.LaunchHoldPeriodSeconds > 0.0 ? unit.LaunchHoldPeriodSeconds : 0.0) - LandingTurnHold.HoldSnapSeconds;
            double within = Math.Min(MoonsArrivalAim.LongestWaitSeconds(slowest, docksThere), room);
            if (!(slowest > 0.0) || !(within >= slowest) || double.IsInfinity(within))
                return false;
            hold.Applied = true;
            hold.HoldSeconds = within;
            hold.HoldAtUT = unit.RecordedArrivalUT;
            hold.AlignPeriodSeconds = within;
            hold.IsConfigHold = true;
            hold.ConfigMoonCount = moons.Count;
            return true;
        }

        /// <summary>The same decision for a flight to several moons, on the hold of
        /// <see cref="TryHoldForSeveralMoons"/>. Window N arrives <paramref name="firstOffsetSeconds"/> + N *
        /// <paramref name="cadenceSeconds"/> after the recorded flight did when nothing waits; one that cannot be aimed
        /// waits as the unit did before, by <paramref name="before"/>.</summary>
        private static string DecideMoonsArrival(
            in LaunchPlanRequest request, in OrbitArrivalTurn.LandingEligibilityInputs unit, ArrivalHoldPlanner.ArrivalHoldResult before,
            double firstOffsetSeconds, double cadenceSeconds, double windowSeconds, IReadOnlyCollection<int> memberIndices,
            IReadOnlyList<Recording> committed, IBodyInfo bodies,
            IReadOnlyDictionary<int, GhostPlaybackLogic.LoopUnit.MemberWindow> memberWindows,
            OrbitArrivalTurn.LandingRiderOutcome outcome, ref ReaimMissionPlan plan, out ClockOfTheTurn clock)
        {
            MoonsArrivalAim aimed = null;
            OrbitArrivalTurn.LandingEligibilityInputs at = unit;
            StationsAtMoons stations = request.StationsAtMoons;
            bool sendsEveryShip = stations == null || request.Settings.ReadsStationsAsFlown;
            if (stations != null)
            {
                List<StationMetNext> beside = stations.Docks.ConvertAll(d => new StationMetNext
                {
                    Pid = d.Candidate.StationPid,
                    Recordings = RecordingsOf(d.Candidate.StationPid, d.Candidate.StationGuid, committed),
                });
                at.IsBesideItsStation = sec => beside.Exists(s => s.IsBeside(sec));
            }
            HashSet<string> touched = SurfaceCoupledBodiesOf(unit.Members, unit.LoopRiders, memberIndices, committed);
            string decline = OrbitArrivalTurn.DecideMoonArrival(new OrbitArrivalTurn.MoonArrivalInputs
            {
                Unit = at,
                OrbitPeriodOf = bodies.OrbitPeriod,
                RotationPeriodOf = bodies.RotationPeriod,
                Touched = touched,
                AimAtAll = moons =>
                {
                    List<MoonTrip.Piece> pieces = DrawnFrom(
                        at.RecordedArrivalUT + PastArrivalSeconds, memberWindows, committed, at.LoopRiders, memberIndices);
                    // Without the ground the flight started from.
                    var touchedMoons = new HashSet<string>(touched, StringComparer.Ordinal);
                    touchedMoons.IntersectWith(moons);
                    if (!MoonTrip.TryRead(pieces, touchedMoons, bodies, out MoonTrip trip, out string why))
                        return why;
                    aimed = MoonsArrivalAim.TryRead(trip, pieces, bodies as IMoonOrbitSource, bodies as IStationGeometrySource,
                        bodies, firstOffsetSeconds, cadenceSeconds, at.HoldAlignPeriodSeconds,
                        shift => before.Applied
                            ? LandingTurnHold.HoldArrivingLater(
                                before.HoldSeconds, shift - firstOffsetSeconds, before.AlignPeriodSeconds) % before.AlignPeriodSeconds
                            : 0.0,
                        stations?.Stops, sendsEveryShip, out why);
                    if (aimed == null)
                        return why;
                    if (sendsEveryShip || aimed.FindsAllStationsWithin(LongestSearchSeconds, windowSeconds))
                        return null;
                    stations.AreNeverTogether = true;
                    return "stations-never-in-place-together";
                },
            }, outcome, out string lastMoon, out _);
            clock = default(ClockOfTheTurn);
            if (decline != null)
                outcome.TurnedCompanions.Clear();
            else
            {
                plan.ArrivalMoon = lastMoon;
                plan.MoonAim = aimed;
                clock.WaitSecondsOf = aimed.WaitSeconds;
                plan.MoonStations = MetAtTheMoons(request, aimed);
                plan.SkipsMissedStations = !sendsEveryShip && plan.MoonStations != null;
            }
            if (!SuppressLogging)
                ParsekLog.Info("Reaim", "MissionLoopUnit: " + (decline == null
                    ? $"launches arrive when all moons of {unit.TargetBody} can be flown to: {aimed}" + StationWords(plan.MoonStations, aimed)
                    : $"the moons of {unit.TargetBody} are not aimed at reason={decline}"));
            return decline;
        }

        private static string StationWords(StationMetNext[] met, MoonsArrivalAim aimed)
            => (met == null ? string.Empty : " stations=" + string.Join(",", Array.ConvertAll(met, s => s.Pid + (s.AsRecorded ? "(recorded)" : ""))))
                + (aimed.StationsNotMet.Count == 0 ? string.Empty : " notMet=[" + string.Join("; ", aimed.StationsNotMet) + "]");

        // The set the playback's loop turn-back reads (GhostPlaybackLogic.CollectLoopReplayedSet).
        private static HashSet<string> SurfaceCoupledBodiesOf(
            IReadOnlyList<Recording> members, IReadOnlyList<Recording> riders, IReadOnlyCollection<int> memberIndices,
            IReadOnlyList<Recording> committed, string turnsInTheAirOf = null)
        {
            var coupled = new HashSet<string>(StringComparer.Ordinal);
            foreach (Recording r in members)
                GhostPlaybackLogic.CollectSurfaceCoupledBodies(r, coupled, committed, turnsInTheAirOf: turnsInTheAirOf);
            foreach (Recording r in riders)
                if (OrbitArrivalTurn.RidesUnitClock(r, memberIndices))
                    GhostPlaybackLogic.CollectSurfaceCoupledBodies(r, coupled, committed, turnsInTheAirOf: turnsInTheAirOf);
            return coupled;
        }
    }
}
