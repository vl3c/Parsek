using System;
using System.Collections.Generic;
using System.Linq;

namespace Parsek
{
    // What was handed over at a dock.
    internal static partial class FlightRules
    {
        internal static StatValue? SupplyFlight(OwnFacts facts) => Earliest(Supplies(facts).Select(s => StatValue.Of(s.What.UndockedUT, s.What.UndockedUT, s.RecordingId)));

        internal static StatValue? SupplyFlights(OwnFacts facts) => StatValue.Total(Ships(facts).Count(s => SuppliesOf(s).Any()));

        internal static StatValue? MostStops(OwnFacts facts) => Best(Ships(facts).Select(MostStopsOf));

        /// <summary>The resources that were given at least once, and <see cref="FlightHandover.StoredParts"/>.</summary>
        internal static IEnumerable<string> Given(OwnFacts facts) => Supplies(facts).SelectMany(s => s.What.Given.Keys)
            .Distinct(StringComparer.Ordinal).OrderBy(n => n, StringComparer.Ordinal);

        /// <summary>Given to a ship of another launch, by one that was launched and flown by hand: a loop or a route makes no recording.</summary>
        private static IEnumerable<ShipHandover> SuppliesOf(ShipFacts ship)
        {
            return ship.Handovers.Where(h => ship.LaunchId != null && h.TakerKey != null && !h.IsSameLaunch);
        }

        private static IEnumerable<ShipHandover> Supplies(OwnFacts facts) => Ships(facts).SelectMany(SuppliesOf);

        internal static StatValue? MostGiven(OwnFacts facts, string what)
        {
            return Best(Supplies(facts).Where(h => h.What.Given.ContainsKey(what)).Select(h => (StatValue?)StatValue.Of(h.What.Given[what], h.What.UndockedUT, h.RecordingId)));
        }

        private static StatValue? MostStopsOf(ShipFacts ship)
        {
            StatValue? last = null;
            var takers = new HashSet<string>(StringComparer.Ordinal);
            foreach (ShipHandover handover in SuppliesOf(ship))
            {
                if (takers.Add(handover.TakerKey))
                    last = StatValue.Of(takers.Count, handover.What.UndockedUT, handover.RecordingId);
            }
            return last;
        }
    }
}
