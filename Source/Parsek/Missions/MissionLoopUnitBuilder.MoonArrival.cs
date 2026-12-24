using System;
using System.Collections.Generic;
using Parsek.Reaim;

namespace Parsek
{
    // A flight round the Sun that ends at a moon of its target (OrbitArrivalTurn.MoonArrival.cs): what the rule
    // reads of the unit.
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
            in DestinationConstraintExtractor.DestinationConstraintSet destination, IBodyInfo bodies)
        {
            if (!hold.Applied || hold.ConfigMoonCount != 1 || destination.HasLandingRotation || destination.HasStation
                || destination.MoonRotations == null || destination.MoonRotations.Count == 0)
                return hold;
            string moon = destination.MoonRotations[0].BodyName;
            double lap = bodies.OrbitPeriod(moon), day = bodies.RotationPeriod(moon);
            return hold.AlignPeriodSeconds == lap || OrbitArrivalTurn.KeepsItsSide(lap, day)
                    || !LandingTurnHold.GroundComesRound(lap, day)
                ? hold : ArrivalHoldPlanner.ForOneMoon(hold, lap);
        }

        /// <summary>
        /// Whether the unit's launches turn to the moon their hold waits for, with the station they dock with there
        /// in place too when that can be had (<see cref="MoonStationLock"/>); without the station when it cannot, for
        /// the reason logged and, where the station alone was asked for, in <paramref name="amber"/>.
        /// </summary>
        private static string DecideMoonArrival(
            in OrbitArrivalTurn.LandingEligibilityInputs unit, in ArrivalHoldPlanner.ArrivalHoldResult hold,
            in LaunchPlanRequest request, in DestinationConstraintExtractor.DestinationConstraintSet destination,
            OrbitArrivalTurn.LandingRiderOutcome outcome, out string moon, out MoonArrivalAim aim,
            out LandingTurnHold.PlaceAtMoon place, out string amber)
        {
            amber = null;
            string held = destination.Constraints != null && destination.Constraints.Count == 1 ? destination.Constraints[0].BodyName : null;
            StationLockResult station = MoonStationLock.Read(held, unit.RecordedArrivalUT, request.Tree,
                MissionMemberWindows.ComputeTimingMemberWindows(request.MemberWindowByIndex, request.Committed),
                request.Committed, request.Bodies as IStationGeometrySource);
            StationLockMemo.Remember(MoonStationLock.MemoKey(request.Mission.Id), station);
            LandingTurnHold.PlaceAtMoon clock = MoonStationLock.ClockOf(station);
            string without = null;
            if (clock.PeriodSeconds > 0.0)
            {
                without = DecideMoonArrival(unit, hold, clock, request, outcome, out moon, out aim, out place);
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
                unit, hold, default(LandingTurnHold.PlaceAtMoon), request, outcome, out moon, out aim, out place);
            if (without != null)
                LogMoonStation(request.Mission, station, "not timed: " + without);
            if (destination.MoonStation.HasValue)
                amber = "station round '" + held + "': " + (without ?? "the flight does not dock with it") + "; the launches wait for the moon alone";
            return decline;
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

        private static string DecideMoonArrival(
            in OrbitArrivalTurn.LandingEligibilityInputs unit, in ArrivalHoldPlanner.ArrivalHoldResult hold,
            in LandingTurnHold.PlaceAtMoon station, in LaunchPlanRequest request,
            OrbitArrivalTurn.LandingRiderOutcome outcome, out string moon, out MoonArrivalAim aim,
            out LandingTurnHold.PlaceAtMoon place)
        {
            place = station;
            MoonArrivalAim aimed = null;
            string target = unit.TargetBody;
            double arrivalUT = unit.RecordedArrivalUT;
            IReadOnlyList<Recording> committed = request.Committed;
            IReadOnlyCollection<int> memberIndices = request.MemberIndices;
            IBodyInfo bodies = request.Bodies;
            IReadOnlyDictionary<int, GhostPlaybackLogic.LoopUnit.MemberWindow> memberWindows = request.MemberWindowByIndex;
            bool toStation = station.PeriodSeconds != 0.0;
            HashSet<string> touched = SurfaceCoupledBodiesOf(unit.Members, unit.LoopRiders, memberIndices, committed);
            IReadOnlyList<Recording> riders = unit.LoopRiders;
            string decline = OrbitArrivalTurn.DecideMoonArrival(new OrbitArrivalTurn.MoonArrivalInputs
            {
                Unit = unit,
                HoldIsForOneMoon = IsHeldForOneMoon(hold),
                OrbitPeriodOf = bodies.OrbitPeriod,
                RotationPeriodOf = bodies.RotationPeriod,
                OffTheTurnOf = m => ReaimPlaybackResolver.MoonOffPoleTurn(m, arrivalUT, bodies.OrbitPeriod(m)),
                AimAt = m => (aimed = AimAtTheMoon(
                    target, m, arrivalUT, toStation ? MoonArrivalAim.MoonPart.StaysWithStation
                        : touched.Contains(m) && !GroundTurnsByItself(m) ? MoonArrivalAim.MoonPart.TurnsWithGround
                        : MoonArrivalAim.MoonPart.TurnsWithPath,
                    memberWindows, committed, riders, memberIndices, bodies, out string why)) != null ? null : why,
                Touched = touched,
                StationLapSeconds = station.PeriodSeconds,
            }, outcome, out moon);
            if (decline != null)
            {
                moon = null;
                aimed = null;
                outcome.TurnedCompanions.Clear();
            }
            else if (!toStation && touched.Contains(moon) && GroundTurnsByItself(moon))
                place.PeriodSeconds = bodies.RotationPeriod(moon);
            aim = aimed;
            if (aim != null && !SuppressLogging)
                ParsekLog.Info("Reaim", $"MissionLoopUnit: the ships are aimed at {aim} of {target} on their last coast");
            return decline;

            bool GroundTurnsByItself(string m) => !OrbitArrivalTurn.KeepsItsSide(bodies.OrbitPeriod(m), bodies.RotationPeriod(m));
        }

        // Everything the unit draws from the arrival on, read for its ships' ways to and from the moon.
        private static MoonArrivalAim AimAtTheMoon(
            string planet, string moon, double arrivalUT, MoonArrivalAim.MoonPart part,
            IReadOnlyDictionary<int, GhostPlaybackLogic.LoopUnit.MemberWindow> memberWindows,
            IReadOnlyList<Recording> committed, IReadOnlyList<Recording> riders, IReadOnlyCollection<int> memberIndices,
            IBodyInfo bodies, out string reason)
        {
            TrajectoryMath.BoundaryFrame.BodyRotation? planetBody = (bodies as IStationGeometrySource)?.BodyRotationOf(planet);
            if (!(bodies is IMoonOrbitSource orbits) || !planetBody.HasValue)
            {
                reason = "the moons' orbits are not known";
                return null;
            }
            var pieces = new List<MoonTrip.Piece>();
            foreach (MoonTrip.Piece whole in DrawnPieces(memberWindows, committed, new List<Recording>()))
                Add(whole);
            foreach (Recording rider in riders)
                if (OrbitArrivalTurn.RidesUnitClock(rider, memberIndices))
                    Add(DrawnPiece(rider, double.NegativeInfinity, double.PositiveInfinity));
            return MoonArrivalAim.TryRead(
                MoonTrip.ReadNear(pieces, planet, moon), pieces, orbits.ReadBodyOrbit(moon), planetBody.Value,
                bodies.GravParameter(moon), bodies.SoiRadius(moon), part, out reason);

            void Add(MoonTrip.Piece piece)
            {
                piece.FromUT = Math.Max(piece.FromUT, arrivalUT);
                if (piece.Recording != null && Math.Min(piece.ToUT, piece.Recording.EndUT) > piece.FromUT)
                    pieces.Add(piece);
            }
        }

        // The set the playback's loop turn-back reads (GhostPlaybackLogic.CollectLoopReplayedSet).
        private static HashSet<string> SurfaceCoupledBodiesOf(
            IReadOnlyList<Recording> members, IReadOnlyList<Recording> riders, IReadOnlyCollection<int> memberIndices,
            IReadOnlyList<Recording> committed)
        {
            var coupled = new HashSet<string>(StringComparer.Ordinal);
            foreach (Recording r in members)
                GhostPlaybackLogic.CollectSurfaceCoupledBodies(r, coupled, committed);
            foreach (Recording r in riders)
                if (OrbitArrivalTurn.RidesUnitClock(r, memberIndices))
                    GhostPlaybackLogic.CollectSurfaceCoupledBodies(r, coupled, committed);
            return coupled;
        }
    }
}
