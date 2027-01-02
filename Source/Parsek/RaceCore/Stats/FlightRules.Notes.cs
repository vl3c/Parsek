using System;
using System.Collections.Generic;
using System.Linq;

namespace Parsek
{
    // What only the running game knew of the flown ship and noted (plan R9, section 2, layer 1). A flight without notes has no number here.
    internal static partial class FlightRules
    {
        /// <summary>Between the touch as the game saw it and as the samples have it.</summary>
        private const double TouchSeconds = 5;

        internal static StatValue? HeaviestInOrbit(OwnFacts facts) => BestInOrbit(facts, w => w.Weight);

        internal static StatValue? DearestInOrbit(OwnFacts facts) => BestInOrbit(facts, w => w.Value);

        internal static StatValue? MostPartsInOrbit(OwnFacts facts) => BestInOrbit(facts, w => w.Parts);

        internal static StatValue? HeaviestToOrbit(OwnFacts facts) => Best(Ships(facts).Select(s => WeightToOrbit(facts, s)));

        internal static StatValue? HeaviestLanded(OwnFacts facts) => Best(Ships(facts).SelectMany(s => s.Landings.Select(l => WeightLanded(facts, s, l))));

        internal static StatValue? MostThrust(OwnFacts facts) => Best(Ships(facts).Where(s => s.FirstSpan(x => x.InSpace, null) != null).Select(s => s.Best(x => x.TopThrust)));

        internal static StatValue? MostAntennas(OwnFacts facts) => Best(Ships(facts).Select(s => s.Best(x => x.MostAntennas)));

        internal static StatValue? FarthestSignal(OwnFacts facts) => Best(Ships(facts).Select(s => s.Best(x => x.FarthestSignal)));

        internal static StatValue? RichestOre(OwnFacts facts)
        {
            StatValue? share = facts.HasSharedOre ? Best(Ships(facts).Select(s => s.Best(x => x.RichestOre))) : null;
            return share == null ? null : (StatValue?)StatValue.Of(share.Value.Value * 100, share.Value.UT, share.Value.RecordingId);
        }

        internal static StatValue? LeanestTanker(OwnFacts facts) => Best(Ships(facts).SelectMany(SuppliesOf, ShareGiven));

        internal static StatValue? HardestLanding(OwnFacts facts) => Best(Ships(facts).SelectMany(s => s.Landings.Select(l => SpeedSurvived(s, l))));

        internal static StatValue? Hottest(OwnFacts facts) => Best(Ships(facts).Select(s => s.Best(x => x.HottestReading)));

        internal static StatValue? Coldest(OwnFacts facts) => Best(Ships(facts).Select(s => s.Best(x => x.ColdestReading, least: true)), least: true);

        internal static StatValue? HighestPressure(OwnFacts facts) => Best(Ships(facts).Select(s => s.Best(x => x.TopPressure)));

        internal static StatValue? StrongestGravity(OwnFacts facts) => Best(Ships(facts).Select(s => s.Best(x => x.TopGravity)));

        internal static StatValue? HardestGForce(OwnFacts facts) => Best(Ships(facts).SelectMany(s => s.Flights, GForceSurvived));

        internal static StatValue? MostScienceSent(OwnFacts facts) => Best(Ships(facts).Select(s => s.Best(x => x.MostScienceSent)));

        private static StatValue? BestInOrbit(OwnFacts facts, Func<FlightWeighing, double> number)
        {
            return Best(from ship in Ships(facts) from flight in ship.Flights from weighing in flight.Facts.OrbitWeighings
                where flight.Counts(weighing.UT) && number(weighing) > 0
                select (StatValue?)StatValue.Of(number(weighing), weighing.UT, flight.Facts.RecordingId));
        }

        /// <summary>As it came into its first orbit round the world of its launch.</summary>
        private static StatValue? WeightToOrbit(OwnFacts facts, ShipFacts ship)
        {
            string world = LaunchWorld(ship);
            if (world == null)
                return null;
            foreach (ShipFlight flight in ship.Flights)
            {
                foreach (FlightWeighing first in flight.Facts.OrbitWeighings.Where(w => w.World == world && w.Weight > 0))
                    return flight.Counts(first.UT) && IsWholeFromLaunch(facts, ship, first.UT) ? (StatValue?)StatValue.Of(first.Weight, first.UT, flight.Facts.RecordingId) : null;
            }
            return null;
        }

        private static StatValue? WeightLanded(OwnFacts facts, ShipFacts ship, ShipStay landing)
        {
            if (LaunchWorld(ship) == null || !ship.WasInSpace(ship.OwnLaunch.Facts.StartUT, landing.UT))
                return null;
            StatValue? weight = NotedIn(ship, x => x.LandedWeights, landing.UT - TouchSeconds, landing.Spells[landing.Spells.Count - 1].UntilUT + ShipFacts.SeamSeconds);
            return weight != null && IsWholeFromLaunch(facts, ship, weight.Value.UT) ? weight : null;
        }

        private static bool IsWholeFromLaunch(OwnFacts facts, ShipFacts ship, double untilUT) => IsWhole(facts, ship, untilUT) && !ship.Docks.Any(d => d.UT <= untilUT);

        private static StatValue? SpeedSurvived(ShipFacts ship, ShipStay landing)
        {
            bool isBroken = ship.Flights.Any(f => f.Facts.Losses.Exists(l => l.UT >= landing.UT - TouchSeconds && l.UT <= landing.UT + ShipFacts.HoldSeconds));
            return isBroken ? null : NotedIn(ship, x => x.Touches, landing.UT - TouchSeconds, landing.UT + TouchSeconds);
        }

        /// <summary>The first note between two dates.</summary>
        private static StatValue? NotedIn(ShipFacts ship, Func<FlightFacts, List<StatStep>> notes, double fromUT, double untilUT)
        {
            foreach (ShipFlight flight in ship.Flights)
            {
                foreach (StatStep note in notes(flight.Facts))
                {
                    if (note.UT >= fromUT && note.UT <= untilUT && flight.Counts(note.UT))
                        return StatValue.Of(note.Value, note.UT, flight.Facts.RecordingId);
                }
            }
            return null;
        }

        /// <summary>Where the ship is destroyed, the last seconds are its crash.</summary>
        private static StatValue? GForceSurvived(ShipFacts ship, ShipFlight flight)
        {
            double until = ship.Last.Facts.Ending == FlightEnding.Destroyed ? ship.Last.Facts.EndUT - ShipFacts.HoldSeconds : double.PositiveInfinity;
            StatStep? step = flight.Facts.TopGForce.Before(Math.Min(flight.CountsUntil, until));
            return step == null ? null : (StatValue?)StatValue.Of(step.Value.Value, step.Value.UT, flight.Facts.RecordingId);
        }

        /// <summary>
        /// In hundredths of what it weighed at its launch. Only at its first dock, and only before it drilled: fuel from another ship or out of the
        /// ground was not in that weight. Not on the ground it was launched from, where a fuel truck would win.
        /// </summary>
        private static StatValue? ShareGiven(ShipFacts ship, ShipHandover supply)
        {
            double weight = ship.OwnLaunch?.Facts.WeightAtLaunch ?? double.NaN, docked = supply.What.DockedUT;
            string home = LaunchWorld(ship);
            bool isFirst = !ship.Docks.Any(d => d.UT < docked - ShipFacts.SeamSeconds);
            bool isAtHome = ship.Stays.Any(s => s.World == home && s.UT <= docked && docked <= s.Spells[s.Spells.Count - 1].UntilUT + ShipFacts.SeamSeconds);
            bool drilled = ship.Flights.Any(f => f.Facts.RichestOre.Before(supply.What.UndockedUT) != null);
            return home != null && weight > 0 && supply.What.Tonnes > 0 && isFirst && !isAtHome && !drilled
                ? (StatValue?)StatValue.Of(supply.What.Tonnes / weight * 100, supply.What.UndockedUT, supply.RecordingId) : null;
        }
    }
}
