using System;
using System.Collections.Generic;
using System.Linq;

namespace Parsek
{
    // Where ships and kerbals flew, drove and stood, how fast and how far.
    internal static partial class FlightRules
    {
        /// <summary>A hull that floats has its middle a few metres under water.</summary>
        private const double DiveMetres = 10;
        private const double VisitMetres = 100;
        private const string HopWorld = "Mun";

        internal static StatValue? Splashdown(OwnFacts facts, string world) => Earliest(Ships(facts).SelectMany(s => s.Landings)
            .Where(l => l.World == world && l.Touchdown.On == Footing.Water).Select(At));

        internal static StatValue? OnePieceOrbit(OwnFacts facts) => Earliest(Ships(facts).Select(s => OrbitInOnePiece(facts, s)));

        internal static StatValue? JetpackOrbit(OwnFacts facts, string world) => Earliest(Of(facts, FlightKind.Kerbal).Select(k => JetpackOrbitOf(k, world)));

        internal static StatValue? Landings(OwnFacts facts) => StatValue.Total(Ships(facts).Sum(s => s.Landings.Count()));

        internal static StatValue? Dockings(OwnFacts facts) => StatValue.Total(facts.Ships.Sum(s => s.Docks.Count(d => d.IsMine)));

        internal static StatValue? KerbalsOutside(OwnFacts facts) => StatValue.Total(facts.Ships.Sum(s => s.Exits.Count));

        internal static StatValue? TimeInFlight(OwnFacts facts) => StatValue.Total(Ships(facts).Sum(s => s.TimeOffGround));

        internal static StatValue? DistanceDriven(OwnFacts facts) => StatValue.Total(Ships(facts).Sum(s => s.WayDriven));

        /// <summary>The Sun too, once something left every planet.</summary>
        internal static StatValue? WorldsVisited(OwnFacts facts) => StatValue.Total(Abroad(facts).Count(w => ShipsAndKerbals(facts).Any(s => s.FirstSpan(x => x.Visits, w) != null)));

        internal static StatValue? WorldsLanded(OwnFacts facts) => StatValue.Total(Abroad(facts).Count(w => Ships(facts).Any(s => s.Landings.Any(l => l.World == w))));

        private static IEnumerable<string> Abroad(OwnFacts facts) => facts.Worlds.Where(w => w != facts.StartWorld);

        /// <summary>Flags of the rivals that a ship or a kerbal stood beside while they stood, each once.</summary>
        internal static StatValue? RivalFlagsVisited(OwnFacts facts)
        {
            return StatValue.Total(facts.TheirFlags.Count(flag => flag.BodyName != facts.StartWorld && ShipsAndKerbals(facts).Any(s =>
                s.StoodNear(flag.BodyName, flag.Latitude, flag.Longitude, VisitMetres, flag.UT, flag.PickupUT ?? double.PositiveInfinity) != null)));
        }

        internal static StatValue? AroundByAir(OwnFacts facts, string world) => Best(Ships(facts).Select(s => s.AroundByAir(world)), least: true);

        internal static StatValue? HighestPeak(OwnFacts facts, string world) => Best(ShipsAndKerbals(facts).Select(s => s.BestOfStays(world, l => l.HighestGround)));

        internal static StatValue? LowestPoint(OwnFacts facts, string world) => Best(ShipsAndKerbals(facts).Select(s => s.BestOfStays(world, l => l.LowestGround, least: true)), least: true);

        internal static StatValue? DeepestDive(OwnFacts facts, string world) => AtLeast(DiveMetres, Best(Ships(facts).Select(s => s.BestOfStays(world, l => l.Depth))));

        internal static StatValue? DeepestInAir(OwnFacts facts, string world) => Best(Ships(facts).Select(s => DeepestInAirOf(s, world)), least: true);

        internal static StatValue? FastestShip(OwnFacts facts) => Best(Ships(facts).Select(s => s.Best(x => x.TopOrbitSpeed)));

        internal static StatValue? FastestToOrbit(OwnFacts facts) => Best(Ships(facts).Select(s => SinceLaunch(s, s.FirstOrbit(LaunchWorld(s)))), least: true);

        internal static StatValue? FastestDocking(OwnFacts facts) => Best(Ships(facts).Select(FirstDocking), least: true);

        internal static StatValue? FastestOnWheels(OwnFacts facts) => Best(Ships(facts).Select(s => s.FastestOnWheels()));

        internal static StatValue? FarthestFromSun(OwnFacts facts) => Best(Ships(facts).Select(s => s.Best(x => x.FarthestFromSun)));

        internal static StatValue? ClosestToSun(OwnFacts facts) => Best(Ships(facts).Select(s => s.Best(x => x.ClosestToSun, least: true)), least: true);

        internal static StatValue? LongestDrive(OwnFacts facts) => Best(Ships(facts).Select(s => s.LongestDrive()));

        internal static StatValue? LongestGlide(OwnFacts facts) => Best(Ships(facts).Select(s => s.LongestGlide()));

        internal static StatValue? LongestRoverJump(OwnFacts facts) => Best(Ships(facts).Select(s => s.LongestHop(null, (from, hop) => Rolled(from) && !s.Burned(hop.FromUT, hop.UntilUT))));

        internal static StatValue? LongestJetpackHop(OwnFacts facts) => Best(Of(facts, FlightKind.Kerbal).Select(k => k.LongestHop(HopWorld, (from, hop) => true)));

        internal static StatValue? LongestMission(OwnFacts facts) => Best(Ships(facts).SelectMany(s => HomeFromSpace(s).Select(l => SinceLaunch(s, At(l)))));

        internal static StatValue? MostSolidBoosters(OwnFacts facts) => Best(Ships(facts).Select(s => s.Best(x => x.MostSolidBoosters)));

        internal static StatValue? ClosestToPad(OwnFacts facts) => Best(Ships(facts).SelectMany(s => HomeFromSpace(s).Select(l => FromPad(s, l))), least: true);

        internal static StatValue? HighestParachuteJump(OwnFacts facts) => Best(Of(facts, FlightKind.Kerbal).Select(ParachuteJump));

        internal static StatValue? MostKerbalsLanded(OwnFacts facts) => AtLeast(1, Best(Ships(facts).SelectMany(s => s.Landings).Select(l => Of(l.Touchdown.First.Kerbals, l))));

        /// <summary>An orbit round the world it was launched from, with everything it was launched with.</summary>
        private static StatValue? OrbitInOnePiece(OwnFacts facts, ShipFacts ship)
        {
            string world = LaunchWorld(ship);
            StatValue? orbit = world == null ? null : ship.FirstOrbit(world);
            return orbit != null && IsWhole(facts, ship, orbit.Value.UT) ? orbit : null;
        }

        /// <summary>Since its launch nothing was dropped or lost, and no other ship of the launch came off it: an undocking is saved as no drop.</summary>
        private static bool IsWhole(OwnFacts facts, ShipFacts ship, double untilUT)
        {
            return !ship.HasUnread && ship.Flights.All(f => f.Facts.FirstDropUT > untilUT)
                && !Ships(facts).Any(s => s != ship && s.LaunchId != null && s.LaunchId == ship.LaunchId && s.Flights[0].Facts.StartUT <= untilUT);
        }

        private static StatValue? JetpackOrbitOf(ShipFacts kerbal, string world)
        {
            foreach (ShipSpell flight in kerbal.Spells.Where(s => s.IsOff))
            {
                ShipSpell from = kerbal.BeforeIt(flight);
                if (from == null || from.On != Footing.Land || from.Last.World != world)
                    continue;
                foreach (SpellPart part in flight.Parts)
                {
                    foreach (FlightSpan orbit in part.Flight.Facts.Orbits)
                    {
                        if (orbit.World == world && orbit.FromUT >= flight.FromUT && orbit.FromUT < part.UntilUT)
                            return StatValue.Of(orbit.FromUT, orbit.FromUT, part.Flight.Facts.RecordingId);
                    }
                }
            }
            return null;
        }

        /// <summary>From the launch to the first dock off the ground with a ship of another launch.</summary>
        private static StatValue? FirstDocking(ShipFacts ship)
        {
            foreach (ShipDock dock in ship.Docks)
            {
                if (!dock.IsSameLaunch && ship.OwnLaunch?.Facts.StartUT <= dock.UT && ship.Spells.Any(s => s.IsOff && s.FromUT < dock.UT && dock.UT <= s.UntilUT + ShipFacts.SeamSeconds))
                    return SinceLaunch(ship, StatValue.Of(0, dock.UT, dock.RecordingId));
            }
            return null;
        }

        private static StatValue? DeepestInAirOf(ShipFacts ship, string world)
        {
            return Best(ship.Flights.Select(f =>
            {
                StatSteps lowest;
                // A ship that is gone in less than that fell, and did not fly there.
                StatStep? step = f.Facts.LowestInAir.TryGetValue(world, out lowest)
                    ? lowest.Before(Math.Min(f.CountsUntil, ship.Last.Facts.EndUT - ShipFacts.HoldSeconds)) : null;
                return step == null ? null : (StatValue?)StatValue.Of(step.Value.Value, step.Value.UT, f.Facts.RecordingId);
            }), least: true);
        }

        private static bool Rolled(ShipSpell spell)
        {
            List<FlightDrive> drives = spell.Last.Drives;
            return drives != null && drives[drives.Count - 1].RollsOut;
        }

        /// <summary>The landings back on the world it was launched from, each after a time in space since.</summary>
        private static IEnumerable<ShipStay> HomeFromSpace(ShipFacts ship)
        {
            string home = LaunchWorld(ship);
            double since = ship.OwnLaunch?.Facts.StartUT ?? double.NaN;
            return ship.Landings.Where(l => home != null && l.World == home && l.UT > since && ship.WasInSpace(since, l.UT));
        }

        private static StatValue? FromPad(ShipFacts ship, ShipStay landing)
        {
            return Of(FlightPlace.Between(ship.OwnLaunch.Facts.Stretches[0].From, landing.Place, landing.Touchdown.First.WorldRadius), landing);
        }

        /// <summary>How far above the place he came down at he left the ship, in the air.</summary>
        private static StatValue? ParachuteJump(ShipFacts kerbal)
        {
            return Best(kerbal.Landings.Where(l => kerbal.BeforeIt(l.CameFrom) == null
                && l.CameFrom.Parts.Exists(p => p.Flight.Facts.Canopies.Exists(ut => ut >= l.CameFrom.FromUT && ut <= l.UT)))
                .Select(l => Of(l.CameFrom.First.From.Altitude - l.Place.Altitude, l)));
        }
    }
}
