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

        private static string DecideMoonArrival(
            in OrbitArrivalTurn.LandingEligibilityInputs unit, in ArrivalHoldPlanner.ArrivalHoldResult hold,
            IReadOnlyCollection<int> memberIndices, IReadOnlyList<Recording> committed, IBodyInfo bodies,
            IReadOnlyDictionary<int, GhostPlaybackLogic.LoopUnit.MemberWindow> memberWindows,
            OrbitArrivalTurn.LandingRiderOutcome outcome, out string moon, out MoonArrivalAim aim, out double groundDaySeconds)
        {
            groundDaySeconds = 0.0;
            MoonArrivalAim aimed = null;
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
                AimAt = m => (aimed = AimAtTheMoon(
                    target, m, arrivalUT, touched.Contains(m) && !GroundTurnsByItself(m), memberWindows, committed, riders, memberIndices, bodies,
                    out string why)) != null ? null : why,
                Touched = touched,
            }, outcome, out moon);
            if (decline != null)
            {
                moon = null;
                aimed = null;
                outcome.TurnedCompanions.Clear();
            }
            else if (touched.Contains(moon) && GroundTurnsByItself(moon))
                groundDaySeconds = bodies.RotationPeriod(moon);
            aim = aimed;
            if (aim != null && !SuppressLogging)
                ParsekLog.Info("Reaim", $"MissionLoopUnit: the ships are aimed at {aim} of {target} on their last coast");
            return decline;

            bool GroundTurnsByItself(string m) => !OrbitArrivalTurn.KeepsItsSide(bodies.OrbitPeriod(m), bodies.RotationPeriod(m));
        }

        // Everything the unit draws from the arrival on, read for its ships' ways to and from the moon.
        private static MoonArrivalAim AimAtTheMoon(
            string planet, string moon, double arrivalUT, bool groundTurnsWithMoon,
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
            var pieces = new List<MoonBends.Piece>();
            foreach (MoonBends.Piece whole in DrawnPieces(memberWindows, committed, new List<Recording>()))
                Add(whole);
            foreach (Recording rider in riders)
                if (OrbitArrivalTurn.RidesUnitClock(rider, memberIndices))
                    Add(DrawnPiece(rider, double.NegativeInfinity, double.PositiveInfinity));
            return MoonArrivalAim.TryRead(
                MoonTrip.ReadArrival(pieces, planet, moon), pieces, orbits.ReadBodyOrbit(moon), planetBody.Value,
                bodies.GravParameter(moon), bodies.SoiRadius(moon), groundTurnsWithMoon, out reason);

            void Add(MoonBends.Piece piece)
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
