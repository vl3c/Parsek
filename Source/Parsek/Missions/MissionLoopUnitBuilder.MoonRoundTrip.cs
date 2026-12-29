using System;
using System.Collections.Generic;

namespace Parsek
{
    // A flight from a moon to a station of its planet and back to that moon (MoonRoundTrip).
    internal static partial class MissionLoopUnitBuilder
    {
        /// <summary>The launches such a mission can be taken on, or null with <paramref name="refusal"/> and its
        /// <paramref name="reason"/> in words. <paramref name="dock"/> is its station,
        /// <paramref name="from"/> and <paramref name="to"/> the ones round the moon it leaves and comes back to, null for none.</summary>
        private static MoonRoundTrip ReadMoonRoundTrip(
            in LaunchPlanRequest request, in MoonTrip trip, List<MoonTrip.Piece> pieces, StationEnd dock, StationEnd from, StationEnd to, IReadOnlyList<Recording> riders,
            out string refusal, out string reason)
        {
            var geometry = (IStationGeometrySource)request.Bodies;
            refusal = LaunchRefusals.NotAPlanetAndItsMoon;
            string planetName = trip.PlanetName, moonName = trip.MoonName;
            double dockUT = dock.Lock.Meeting.UT;
            int back = Array.FindIndex(trip.ShipCrossings, c => c.To != planetName);
            TrajectoryMath.BoundaryFrame.BodyRotation? planet = geometry.BodyRotationOf(planetName), ground = geometry.BodyRotationOf(moonName);
            reason = "how its bodies turn is not known";
            if (!planet.HasValue || !ground.HasValue)
                return null;
            reason = "the flight stops on the planet's ground too";
            // A stage it let go may pass the edge of the moon's space beside the ship: the one in a low orbit is the ship.
            LowOrbitWait toOrbit = null, backOrbit = null;
            for (int i = 0; i < trip.ShipCrossings.Length; i++)
            {
                MoonTrip.Crossing at = trip.ShipCrossings[i];
                double fromUT = i < back ? at.UT : dockUT, untilUT = i < back ? dockUT : at.UT;
                if (StandsOnGround(pieces.FindAll(p => !p.Recording.IsDebris), at.Ship, planetName, fromUT, untilUT))
                    return null;
                LowOrbitWait orbit = LowOrbitWait.TryFind(pieces, at.Ship, planet.Value, untilUT, out _, fromUT);
                if (i < back)
                    toOrbit = toOrbit ?? orbit;
                else
                    backOrbit = backOrbit ?? orbit;
            }
            var aimed = new MoonBends.Ways
            {
                ComesBack = true, HomeTurnsAlone = toOrbit == null, HomeStretches = toOrbit == null || from != null,
                OutTurnsAlone = backOrbit == null, OutStretches = backOrbit == null || to != null,
            };
            MoonTrip turned = trip;
            turned.TouchesPlanet = false;
            LowOrbitWait upOrbit = null, downOrbit = null;
            var ways = new MoonRoundTrip.FourWays();
            if (trip.TouchesMoon)
            {
                ways.LeavesGround = MeetsGround(pieces, moonName, double.NegativeInfinity, trip.CrossingUTs[0], request.Committed);
                ways.ComesToGround = MeetsGround(pieces, moonName, trip.ShipCrossings[back].UT, double.PositiveInfinity, request.Committed);
                // A moon's ground that turns by itself is waited for in the low orbit flown there. Without one the
                // ship passes the edge at an angle, and a launch where that is too wide is left out.
                if (TurnToMoon(turned, pieces, request.Bodies, out refusal, out reason, null, aimed, limits: request.Limits)?.AnyTime != true)
                {
                    refusal = LaunchRefusals.EndsDoNotMeet;
                    reason = "the moon's ground turns under its station";
                    if ((ways.LeavesGround && from != null) || (ways.ComesToGround && to != null))
                        return null;
                    upOrbit = !ways.LeavesGround ? null : OrbitOfTheLander(pieces, ground.Value, request, double.NegativeInfinity, trip.CrossingUTs[0]);
                    downOrbit = !ways.ComesToGround ? null : OrbitOfTheLander(pieces, ground.Value, request, trip.LastCrossingUT, double.PositiveInfinity);
                }
                ways.LeavesGround &= upOrbit == null;
                ways.ComesToGround &= downOrbit == null;
                turned.TouchesMoon = false;
            }
            aimed.HomeFromGround = ways.LeavesGround;
            aimed.OutToGround = ways.ComesToGround;
            MoonTurn moon = TurnToMoon(turned, pieces, request.Bodies, out refusal, out reason, null, aimed, limits: request.Limits);
            PlanetTie tie = PlanetTie.Ground(ground.Value.RotationPeriod);
            if (moon != null && ((upOrbit != null && (ways.Up = MoonWay.TryBuild(false, tie, moon, upOrbit, out reason)) == null)
                || (downOrbit != null && (ways.Down = MoonWay.TryBuild(true, tie, moon, downOrbit, out reason)) == null)))
                return null;
            if (moon == null)
                return null;
            refusal = LaunchRefusals.StationOutOfReach;
            if ((from != null && (ways.LeavesStation = PassesAtTheMoon(request, from, moon, moonName, geometry, false, out reason)) == null)
                || (to != null && (ways.ComesToStation = PassesAtTheMoon(request, to, moon, moonName, geometry, false, out reason)) == null))
                return null;
            refusal = LaunchRefusals.EndsDoNotMeet;
            if ((ways.ToPlanet = MoonWay.TryBuild(true, dock.Tie, moon, toOrbit, out reason)) == null
                || (ways.Back = MoonWay.TryBuild(false, dock.Tie, moon, backOrbit, out reason)) == null)
                return null;

            refusal = LaunchRefusals.FliesOnBeside;
            double upUntilUT = ways.Up?.TurnsAtUT ?? trip.CrossingUTs[0], downFromUT = ways.Down?.TurnsAtUT ?? trip.LastCrossingUT;
            IReadOnlyList<Recording> committed = request.Committed;
            if (!TryReadCompanions(ways.All(), rec => MeetsGround(rec, planetName, double.NegativeInfinity, double.PositiveInfinity, committed) ? planetName
                    : MeetsGround(rec, moonName, upUntilUT, downFromUT, committed) ? moonName : null,
                    planetName, request, riders, out LowOrbitCompanions companions, out reason))
                return null;
            refusal = LaunchRefusals.StationOutOfReach;
            MoonRoundTrip round = MoonRoundTrip.TryBuild(moon, trip, ways, companions, out reason);
            if (round == null)
                return null;
            refusal = null;
            round.StartStation = from?.Timing;
            round.StartStationAsItStands = from != null;
            return round;
        }

        // The orbit round a body in which the ship that stands on its ground in that time waits for that ground; null for none. `lander` is that
        // ship where it is known, and the time ends as it lands.
        private static LowOrbitWait OrbitOfTheLander(
            List<MoonTrip.Piece> pieces, TrajectoryMath.BoundaryFrame.BodyRotation body, in LaunchPlanRequest request, double fromUT, double untilUT,
            uint? lander = null, bool joinsItsPlaces = false)
        {
            BodyOrbitLimits? limits = OrbitLimitsOf(request.Bodies, body.BodyName);
            if (!limits.HasValue)
                return null;
            foreach (MoonTrip.Piece piece in pieces)
            {
                // A ship is another vessel after it undocks: the one that stands there is looked for, not the one that flew over.
                uint ship = piece.Recording.VesselPersistentId;
                LowOrbitWait orbit = (lander.HasValue ? ship != lander.Value : !StandsOnGround(new[] { piece }, ship, body.BodyName, fromUT, untilUT)) ? null
                    : joinsItsPlaces ? LowOrbitWait.TryFind(pieces, ship, body, untilUT, out _, fromUT) ?? LowOrbitWait.TryFindTilted(pieces, ship, body, fromUT, untilUT, IsClear)
                    : LowOrbitWait.TryFindOverGround(pieces, ship, body, fromUT, untilUT, IsClear, out _);
                if (orbit != null)
                    return orbit;
            }
            return null;

            bool IsClear(OrbitSegment at)
                => StationLadderCoast.JudgeWholeOrbit(limits.Value, at.semiMajorAxis, at.eccentricity) == DirectCoastRefusal.None;
        }
    }
}
