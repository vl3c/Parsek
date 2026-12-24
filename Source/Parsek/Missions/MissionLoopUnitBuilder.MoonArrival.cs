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

        private static string DecideMoonArrival(
            in OrbitArrivalTurn.LandingEligibilityInputs unit, in ArrivalHoldPlanner.ArrivalHoldResult hold,
            IReadOnlyCollection<int> memberIndices, IReadOnlyList<Recording> committed, IBodyInfo bodies,
            IReadOnlyDictionary<int, GhostPlaybackLogic.LoopUnit.MemberWindow> memberWindows,
            OrbitArrivalTurn.LandingRiderOutcome outcome, ref ReaimMissionPlan plan, out ClockOfTheTurn clock)
        {
            IMoonAim aimed = null;
            ClockOfTheTurn aimedClock = default(ClockOfTheTurn);
            string target = unit.TargetBody;
            double arrivalUT = unit.RecordedArrivalUT;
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
                    MoonArrivalAim one = AimAtTheMoon(outerMoon ?? target, m, arrivalUT, touched.Contains(m) && !GroundTurnsByItself(m),
                        memberWindows, committed, riders, memberIndices, bodies, out string why);
                    if (one == null)
                        return why;
                    aimed = one;
                    aimedClock.DegreesOf = (arrivalShift, psi) => one.ClockDegrees(psi);
                    aimedClock.PathDegreesOf = one.PathDegrees;
                    if (outerMoon == null)
                        return null;
                    MoonArrivalAim other = AimAtTheMoon(target, outerMoon, arrivalUT, false,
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
            }, outcome, out string moon, out string outerOne);
            clock = default(ClockOfTheTurn);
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
            if (touched.Contains(moon) && GroundTurnsByItself(moon))
                clock.GroundDaySeconds = bodies.RotationPeriod(moon);
            return null;

            bool GroundTurnsByItself(string m) => !OrbitArrivalTurn.KeepsItsSide(bodies.OrbitPeriod(m), bodies.RotationPeriod(m));
        }

        // How the clock of an aimed arrival goes with its turn (LandingTurnHold.Terms); empty where they are one angle.
        private struct ClockOfTheTurn
        {
            public Func<double, double, double> DegreesOf;
            public Func<double, double> PathDegreesOf;
            /// <summary><see cref="LandingTurnHold.Terms.GroundDaySeconds"/>.</summary>
            public double GroundDaySeconds;
        }

        // Everything the unit draws from the arrival on, read for its ships' ways to and from the moon.
        private static MoonArrivalAim AimAtTheMoon(
            string planet, string moon, double arrivalUT, bool groundTurnsWithMoon,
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
            var pieces = new List<MoonTrip.Piece>();
            foreach (MoonTrip.Piece whole in DrawnPieces(memberWindows, committed, new List<Recording>()))
                Add(whole);
            foreach (Recording rider in riders)
                if (OrbitArrivalTurn.RidesUnitClock(rider, memberIndices))
                    Add(DrawnPiece(rider, double.NegativeInfinity, double.PositiveInfinity));
            return MoonArrivalAim.TryRead(
                MoonTrip.ReadNear(pieces, planet, moon, moonOfTheMoon: moonOfTheMoon), pieces, orbits.ReadBodyOrbit(moon), planetBody.Value,
                bodies.GravParameter(moon), bodies.SoiRadius(moon), groundTurnsWithMoon, out reason);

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
