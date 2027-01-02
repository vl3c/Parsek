using System;
using System.Collections.Generic;
using System.Linq;

namespace Parsek
{
    /// <summary>
    /// Puts the flights of each ship together (plan R9, section 2). A flight is cut in many places that mean nothing for the ship, one of
    /// them the touch of the ground, so a stretch that reaches the end of a flight goes on in the next. Reads no sample.
    /// </summary>
    internal static class ShipJoin
    {
        /// <param name="factsOf">By recording; null for one that could not be read, which is as if nobody had seen it.</param>
        /// <param name="countsUntil"><see cref="ScoresUntil.Of"/>.</param>
        internal static List<ShipFacts> Make(FlightLinks links, Func<string, FlightFacts> factsOf, Func<string, double> countsUntil)
        {
            var ships = new List<ShipFacts>();
            var byKey = new Dictionary<string, ShipFacts>(StringComparer.Ordinal);
            int allUnread = 0;
            foreach (IGrouping<string, FlightLink> flights in links.Flights.GroupBy(f => f.CraftKey, StringComparer.Ordinal))
            {
                var pieces = new List<ShipFlight>();
                int unread = 0;
                foreach (FlightLink link in flights)
                {
                    FlightFacts facts = factsOf(link.RecordingId);
                    if (facts == null)
                        unread++;
                    else
                        pieces.Add(new ShipFlight(facts, link, countsUntil(link.RecordingId)));
                }
                allUnread += unread;
                if (pieces.Count == 0)
                    continue;
                FlightLink any = flights.OrderBy(f => f.RecordingId, StringComparer.Ordinal).First();
                ShipFacts ship = Join(any, pieces);
                ship.HasUnread = unread > 0;
                ships.Add(ship);
                byKey[ship.Key] = ship;
            }
            ships.Sort((a, b) => Order(a.Flights[0].Facts, b.Flights[0].Facts));
            AddDocks(links, byKey, countsUntil);
            AddHandovers(links, ships, byKey);
            ShipArrivals.Add(links, ships, byKey);
            foreach (FlightExit exit in links.Exits.OrderBy(e => e.UT).ThenBy(e => e.RecordingId, StringComparer.Ordinal))
            {
                ShipFacts left;
                if (exit.CraftKey != null && byKey.TryGetValue(exit.CraftKey, out left) && exit.UT < countsUntil(exit.RecordingId))
                    left.Exits.Add(exit);
            }
            var ic = System.Globalization.CultureInfo.InvariantCulture;
            ParsekLog.VerboseRateLimited("RaceStats", "join", "flights joined: flights=" + links.Flights.Count.ToString(ic) + " unread=" + allUnread.ToString(ic)
                + " ships=" + ships.Count(s => s.IsShip).ToString(ic) + " kerbals=" + ships.Count(s => s.CraftKind == FlightKind.Kerbal).ToString(ic)
                + " debris=" + ships.Count(s => s.CraftKind == FlightKind.Debris).ToString(ic) + " docks=" + links.Docks.Count.ToString(ic)
                + " landings=" + ships.Sum(s => s.Landings.Count()).ToString(ic));
            return ships;
        }

        private static int Order(FlightFacts a, FlightFacts b)
        {
            int order = a.StartUT.CompareTo(b.StartUT);
            order = order != 0 ? order : a.EndUT.CompareTo(b.EndUT);
            return order != 0 ? order : string.CompareOrdinal(a.RecordingId, b.RecordingId);
        }

        private static ShipFacts Join(FlightLink link, List<ShipFlight> flights)
        {
            flights.Sort((a, b) => Order(a.Facts, b.Facts));
            List<ShipSpell> spells = SpellsOf(flights);
            return new ShipFacts
            {
                Key = link.CraftKey, CraftKind = link.CraftKind, LaunchId = link.LaunchId, Flights = flights, Spells = spells, Stays = StaysOf(spells, flights[flights.Count - 1]),
            };
        }

        private static List<ShipSpell> SpellsOf(List<ShipFlight> flights)
        {
            var spells = new List<ShipSpell>();
            foreach (ShipFlight flight in flights)
            {
                foreach (FlightStretch stretch in flight.Facts.Stretches)
                {
                    ShipSpell last = spells.Count > 0 ? spells[spells.Count - 1] : null;
                    if (!flight.Counts(stretch.FromUT))
                    {
                        if (last != null)
                            last.IsCut = true;
                        break;
                    }
                    var part = new SpellPart { Flight = flight, Stretch = stretch, UntilUT = Math.Min(stretch.UntilUT, flight.CountsUntil) };
                    bool follows = last != null && !last.IsCut && stretch.FromUT - last.UntilUT <= ShipFacts.SeamSeconds;
                    // A ship that was left on the ground is still there when it is flown on.
                    bool goesOn = stretch.On != Footing.Off ? last?.Last.World == stretch.World : stretch.FromUT - last?.UntilUT <= ShipFacts.FlightSeamSeconds;
                    if (last != null && !last.IsCut && last.On == stretch.On && (follows || goesOn))
                        last.Parts.Add(part);
                    else
                    {
                        last = new ShipSpell { AfterGap = !follows };
                        last.Parts.Add(part);
                        spells.Add(last);
                    }
                    last.IsCut = part.UntilUT < stretch.UntilUT;
                }
            }
            return spells;
        }

        private static List<ShipStay> StaysOf(List<ShipSpell> spells, ShipFlight lastFlight)
        {
            var stays = new List<ShipStay>();
            for (int i = 0; i < spells.Count; i++)
            {
                if (spells[i].IsOff)
                    continue;
                var stay = new ShipStay();
                if (i > 0 && !spells[i].AfterGap && spells[i - 1].Seconds >= ShipFacts.HoldSeconds)
                    stay.CameFrom = spells[i - 1];
                stay.Spells.Add(spells[i]);
                while (i + 1 < spells.Count && !spells[i + 1].AfterGap)
                {
                    // A hop or a bounce ends no stay: two spells off the ground never follow each other without a gap.
                    bool isHop = spells[i + 1].IsOff;
                    if (isHop && (spells[i + 1].Seconds >= ShipFacts.HoldSeconds || i + 2 >= spells.Count || spells[i + 2].AfterGap))
                        break;
                    i += isHop ? 2 : 1;
                    stay.Spells.Add(spells[i]);
                }
                stay.Holds = spells[i].UntilUT - stay.UT >= ShipFacts.HoldSeconds || i == spells.Count - 1 && !spells[i].IsCut && WasLeftThere(lastFlight.Facts.Ending);
                stays.Add(stay);
            }
            return stays;
        }

        private static bool WasLeftThere(FlightEnding ending)
        {
            return ending == FlightEnding.Landed || ending == FlightEnding.Splashed || ending == FlightEnding.Recovered;
        }

        private static void AddDocks(FlightLinks links, Dictionary<string, ShipFacts> byKey, Func<string, double> countsUntil)
        {
            foreach (FlightDock dock in links.Docks.OrderBy(d => d.UT).ThenBy(d => d.RecordingId, StringComparer.Ordinal))
            {
                if (!(dock.UT < countsUntil(dock.RecordingId)))
                    continue;
                AddDock(byKey, dock, dock.CraftKey, dock.OtherKey, true);
                if (dock.OtherKey != dock.CraftKey)
                    AddDock(byKey, dock, dock.OtherKey, dock.CraftKey, dock.CraftKey == null || !byKey.ContainsKey(dock.CraftKey));
            }
        }

        private static void AddDock(Dictionary<string, ShipFacts> byKey, FlightDock dock, string key, string otherKey, bool isMine)
        {
            ShipFacts ship;
            if (key != null && byKey.TryGetValue(key, out ship))
                ship.Docks.Add(new ShipDock { UT = dock.UT, RecordingId = dock.RecordingId, OtherKey = otherKey, IsSameLaunch = dock.IsSameLaunch, IsMine = isMine });
        }

        private static void AddHandovers(FlightLinks links, List<ShipFacts> ships, Dictionary<string, ShipFacts> byKey)
        {
            var givers = new Dictionary<string, FlightGiver>(StringComparer.Ordinal);
            foreach (FlightGiver giver in links.Givers)
                givers[giver.WindowId] = giver;
            // A cut can leave one window on two flights.
            var seen = new HashSet<string>(StringComparer.Ordinal);
            foreach (ShipFlight flight in ships.SelectMany(s => s.Flights).OrderByDescending(f => f.Facts.StartUT).ThenBy(f => f.Facts.RecordingId, StringComparer.Ordinal).ToList())
            {
                foreach (FlightHandover handover in flight.Facts.Handovers)
                {
                    FlightGiver giver;
                    ShipFacts ship;
                    if (handover.UndockedUT < flight.Facts.StartUT || !givers.TryGetValue(handover.WindowId, out giver) || giver.CraftKey == null
                        || !byKey.TryGetValue(giver.CraftKey, out ship) || !seen.Add(handover.WindowId) || !flight.Counts(handover.UndockedUT))
                        continue;
                    ship.Handovers.Add(new ShipHandover { What = handover, RecordingId = flight.Facts.RecordingId, TakerKey = giver.TakerKey, IsSameLaunch = giver.IsSameLaunch });
                }
            }
            foreach (ShipFacts ship in ships)
                ship.Handovers.Sort((a, b) => a.What.UndockedUT.CompareTo(b.What.UndockedUT));
        }
    }
}
