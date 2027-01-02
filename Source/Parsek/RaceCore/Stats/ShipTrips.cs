using System;
using System.Collections.Generic;
using System.Linq;

namespace Parsek
{
    /// <summary>A landing of a ship of the trip's launch.</summary>
    internal sealed class TripLanding
    {
        internal ShipStay Down;
        /// <summary>Back on the world it was launched from, out of space: for this ship the trip is over.</summary>
        internal bool IsHome;
        /// <summary>Of the first launch of all the ships that were joined up to here; NaN when one of them was launched nobody knows when.</summary>
        internal double FirstLaunchUT;
        /// <summary>The flights that those launches began with.</summary>
        internal IReadOnlyCollection<string> Launches;
        /// <summary>The landings on the trip that it came from: its own before, and those of each lander that came back to it. In order of date.</summary>
        internal IReadOnlyList<ShipStay> Before;
    }

    /// <summary>
    /// What one launch did until it was home again (plan R9, section 4a): the ships, stages and kerbals that came up with it, and of the
    /// ships that they docked with what a ship of the launch got back before one of its own landings.
    /// </summary>
    internal sealed class ShipTrip
    {
        /// <summary>The flight that the launch began with.</summary>
        internal string LaunchId;
        /// <summary>In order of date.</summary>
        internal readonly List<TripLanding> Landings = new List<TripLanding>();
        /// <summary>Of every ship on it, joined ones too; each once, in order of date.</summary>
        internal IReadOnlyList<ShipStay> AllLandings = new ShipStay[0];

        private readonly Dictionary<string, double> flights = new Dictionary<string, double>(StringComparer.Ordinal);

        /// <summary>Whether what a flight did at a date belongs to it.</summary>
        internal bool Has(string recordingId, double ut)
        {
            double until;
            return recordingId != null && flights.TryGetValue(recordingId, out until) && ut <= until;
        }

        internal void Add(string recordingId, double untilUT)
        {
            double until;
            if (!flights.TryGetValue(recordingId, out until) || until < untilUT)
                flights[recordingId] = untilUT;
        }
    }

    /// <summary>
    /// Follows each launch through its docks, stages and kerbals, forward to where it came and back to what led there. Every entry that
    /// needs several flights asks this and nothing else.
    /// </summary>
    internal sealed class ShipTrips
    {
        private sealed class TripNode
        {
            internal ShipFacts Craft;
            internal ShipFlight Flight;
            internal readonly List<TripEdge> In = new List<TripEdge>(), Out = new List<TripEdge>();
            internal readonly List<ShipStay> Landings = new List<ShipStay>();
            /// <summary>When it was home again; +Infinity for never.</summary>
            internal double HomeUT = double.PositiveInfinity;
            /// <summary>Numbers of the last launch and the last landing that came by, so that nothing has to be wiped between two.</summary>
            internal int ReachedBy, SeenBy;
            /// <summary>With <see cref="SeenBy"/>: up to when what it did led there.</summary>
            internal double UntilUT;
        }

        private struct TripEdge
        {
            internal TripNode Other;
            internal double UT;
        }

        private readonly string startWorld;
        private readonly Dictionary<ShipFlight, TripNode> nodeOf = new Dictionary<ShipFlight, TripNode>();
        private readonly Dictionary<string, List<TripNode>> shipsOfLaunch = new Dictionary<string, List<TripNode>>(StringComparer.Ordinal);
        private readonly Dictionary<string, TripNode> byId = new Dictionary<string, TripNode>(StringComparer.Ordinal);
        private int launches, landings;

        /// <param name="startWorld">A launch from another world is no start of a trip.</param>
        internal static IReadOnlyList<ShipTrip> Of(IReadOnlyList<ShipFacts> ships, string startWorld)
        {
            IEnumerator<IReadOnlyList<ShipTrip>> steps = Steps(ships, startWorld);
            while (steps.MoveNext() && steps.Current == null)
            {
            }
            return steps.Current;
        }

        /// <summary><see cref="Of"/>, a launch a step: null until the last one, which has the trips.</summary>
        internal static IEnumerator<IReadOnlyList<ShipTrip>> Steps(IReadOnlyList<ShipFacts> ships, string startWorld)
        {
            var maker = new ShipTrips(ships, startWorld);
            yield return null;
            var trips = new List<ShipTrip>();
            foreach (KeyValuePair<string, List<TripNode>> launch in maker.shipsOfLaunch.OrderBy(l => l.Key, StringComparer.Ordinal))
            {
                TripNode start;
                if (!maker.byId.TryGetValue(launch.Key, out start) || !maker.IsStart(start))
                    continue;
                trips.Add(maker.Follow(start, launch.Value));
                yield return null;
            }
            yield return trips.AsReadOnly();
        }

        private ShipTrips(IReadOnlyList<ShipFacts> ships, string startWorld)
        {
            this.startWorld = startWorld;
            foreach (ShipFacts ship in ships)
            {
                foreach (ShipFlight flight in ship.Flights)
                    nodeOf[flight] = byId[flight.Facts.RecordingId] = new TripNode { Craft = ship, Flight = flight };
            }
            foreach (TripNode node in nodeOf.Values)
            {
                foreach (ShipArrival arrival in node.Flight.Arrivals)
                {
                    TripNode from = nodeOf[arrival.From];
                    node.In.Add(new TripEdge { Other = from, UT = arrival.UT });
                    from.Out.Add(new TripEdge { Other = node, UT = arrival.UT });
                }
            }
            foreach (ShipFacts ship in ships)
                AddShip(ship);
        }

        private void AddShip(ShipFacts ship)
        {
            if (ship.CraftKind != FlightKind.Debris && ship.LaunchId != null)
            {
                List<TripNode> flights;
                if (!shipsOfLaunch.TryGetValue(ship.LaunchId, out flights))
                    shipsOfLaunch[ship.LaunchId] = flights = new List<TripNode>();
                flights.AddRange(ship.Flights.Select(f => nodeOf[f]));
            }
            foreach (ShipStay landing in ship.Landings)
            {
                TripNode node = nodeOf[landing.Touchdown.Parts[0].Flight];
                if (ship.IsShip)
                    node.Landings.Add(landing);
                if (IsHome(ship, landing))
                    node.HomeUT = Math.Min(node.HomeUT, landing.UT);
            }
        }

        private bool IsHome(ShipFacts ship, ShipStay landing) => landing.World == startWorld && ship.WasInSpace(landing.CameFrom.FromUT, landing.UT);

        private bool IsStart(TripNode node)
        {
            List<FlightStretch> stretches = node.Flight.Facts.Stretches;
            return node.Flight.IsLaunch && node.Flight.Counts(node.Flight.Facts.StartUT) && stretches.Count > 0 && stretches[0].On != Footing.Off && stretches[0].World == startWorld;
        }

        private ShipTrip Follow(TripNode start, List<TripNode> ofLaunch)
        {
            var trip = new ShipTrip { LaunchId = start.Flight.Facts.RecordingId };
            launches++;
            Reach(start);
            var all = new HashSet<ShipStay>();
            foreach (TripNode node in ofLaunch)
            {
                if (node.ReachedBy != launches)
                    continue;
                trip.Add(node.Flight.Facts.RecordingId, node.HomeUT);
                foreach (ShipStay landing in node.Landings)
                {
                    if (landing.UT > node.HomeUT)
                        continue;
                    TripLanding made = LookBack(node, landing, trip);
                    trip.Landings.Add(made);
                    all.Add(landing);
                    all.UnionWith(made.Before);
                }
            }
            trip.Landings.Sort((a, b) => Order(a.Down, b.Down));
            List<ShipStay> sorted = all.ToList();
            sorted.Sort(Order);
            trip.AllLandings = sorted;
            return trip;
        }

        private static int Order(ShipStay a, ShipStay b)
        {
            int order = a.UT.CompareTo(b.UT);
            return order != 0 ? order : string.CompareOrdinal(a.RecordingId, b.RecordingId);
        }

        /// <summary>Marks every flight that something of the launch came to before it was home.</summary>
        private void Reach(TripNode start)
        {
            var open = new Stack<TripNode>();
            start.ReachedBy = launches;
            open.Push(start);
            while (open.Count > 0)
            {
                TripNode node = open.Pop();
                foreach (TripEdge next in node.Out)
                {
                    if (next.UT > node.HomeUT || next.Other.ReachedBy == launches)
                        continue;
                    next.Other.ReachedBy = launches;
                    open.Push(next.Other);
                }
            }
        }

        private TripLanding LookBack(TripNode node, ShipStay landing, ShipTrip trip)
        {
            landings++;
            var seen = new List<TripNode>();
            var began = new List<string>();
            double first = double.PositiveInfinity;
            bool isKnown = true;
            See(node, landing.UT, seen);
            for (int i = 0; i < seen.Count; i++)
            {
                TripNode at = seen[i];
                bool isBegin = true;
                foreach (TripEdge before in at.In)
                {
                    // What was home before is another trip, and a kerbal who came from elsewhere brings no ship.
                    if (before.UT > before.Other.HomeUT || before.Other.Craft.CraftKind == FlightKind.Kerbal && before.Other.ReachedBy != launches)
                        continue;
                    isBegin = false;
                    See(before.Other, before.UT, seen);
                }
                if (at.Flight.IsLaunch)
                {
                    began.Add(at.Flight.Facts.RecordingId);
                    first = Math.Min(first, at.Flight.Facts.StartUT);
                }
                else if (isBegin)
                    isKnown = false;
                isKnown &= !at.Flight.HasUnknownArrival && !at.Craft.HasUnread;
            }
            began.Sort(StringComparer.Ordinal);
            return new TripLanding
            {
                Down = landing, IsHome = IsHome(node.Craft, landing), FirstLaunchUT = isKnown ? first : double.NaN, Launches = began, Before = LandingsOn(seen, landing, trip),
            };
        }

        private void See(TripNode node, double untilUT, List<TripNode> seen)
        {
            if (node.SeenBy != landings)
            {
                node.SeenBy = landings;
                node.UntilUT = untilUT;
                seen.Add(node);
            }
            else
                node.UntilUT = Math.Max(node.UntilUT, untilUT);
        }

        private List<ShipStay> LandingsOn(List<TripNode> seen, ShipStay landing, ShipTrip trip)
        {
            var before = new List<ShipStay>();
            foreach (TripNode node in seen)
            {
                if (node.ReachedBy != launches)
                    continue;
                double until = Math.Min(node.UntilUT, node.HomeUT);
                trip.Add(node.Flight.Facts.RecordingId, until);
                before.AddRange(node.Landings.Where(l => l != landing && l.UT <= until));
            }
            before.Sort(Order);
            return before;
        }
    }
}
