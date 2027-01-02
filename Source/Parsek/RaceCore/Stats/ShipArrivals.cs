using System;
using System.Collections.Generic;

namespace Parsek
{
    /// <summary>Tells each flight what goes on in it (<see cref="ShipFlight.Arrivals"/>), which <see cref="ShipTrips"/> follows.</summary>
    internal static class ShipArrivals
    {
        internal static void Add(FlightLinks links, List<ShipFacts> ships, Dictionary<string, ShipFacts> byKey)
        {
            var flightOf = new Dictionary<string, ShipFlight>(StringComparer.Ordinal);
            foreach (ShipFacts ship in ships)
            {
                for (int i = 0; i < ship.Flights.Count; i++)
                {
                    flightOf[ship.Flights[i].Facts.RecordingId] = ship.Flights[i];
                    if (i > 0)
                        ship.Flights[i].Arrivals.Add(new ShipArrival { UT = ship.Flights[i].Facts.StartUT, From = ship.Flights[i - 1] });
                }
            }
            foreach (FlightDock dock in links.Docks)
            {
                AddOne(flightOf, byKey, dock.RecordingId, dock.CraftKey, dock.UT);
                if (dock.OtherKey != dock.CraftKey)
                    AddOne(flightOf, byKey, dock.RecordingId, dock.OtherKey, dock.UT);
            }
            foreach (FlightPassage passage in links.Passages)
                AddOne(flightOf, byKey, passage.RecordingId, passage.FromKey, passage.UT);
        }

        private static void AddOne(Dictionary<string, ShipFlight> flightOf, Dictionary<string, ShipFacts> byKey, string recordingId, string fromKey, double ut)
        {
            ShipFlight flight;
            // Its ship is marked as one that was not read whole.
            if (!flightOf.TryGetValue(recordingId, out flight))
                return;
            ShipFacts ship;
            ShipFlight from = fromKey != null && byKey.TryGetValue(fromKey, out ship) ? Before(ship, flight, ut) : null;
            if (from == null)
                flight.HasUnknownArrival = true;
            else if (!flight.Arrivals.Exists(a => a.From == from))
                flight.Arrivals.Add(new ShipArrival { UT = ut, From = from });
        }

        /// <summary>The ship's flight that was under way then, or that ended last before. One that begins at the date itself comes after it.</summary>
        private static ShipFlight Before(ShipFacts ship, ShipFlight flight, double ut)
        {
            ShipFlight before = null;
            foreach (ShipFlight one in ship.Flights)
            {
                if (one != flight && (one.Facts.StartUT < ut || before == null && one.Facts.StartUT <= ut))
                    before = one;
            }
            return before;
        }
    }
}
