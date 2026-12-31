using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;

namespace Parsek
{
    // The docked waits of the ships under way of flights to stations round several moons (MoonsArrivalAim.KeepShipsUnderWay),
    // from one build to the next and over a save and a load.
    internal static partial class StationLaunchCommitment
    {
        private const string DockedNode = "DOCKED_SHIPS", DockedShipNode = "SHIP";

        private const double ClockSlackSeconds = 60.0;

        internal sealed class DockedShips
        {
            /// <summary>What the units of each ship of the flight were built with last, that of a run it finishes first.</summary>
            public readonly Dictionary<int, List<MoonsArrivalAim>> Aims = new Dictionary<int, List<MoonsArrivalAim>>();
            /// <summary>Those of builds before, and of the save.</summary>
            public List<MoonsArrivalAim.DockedFlight> Known = new List<MoonsArrivalAim.DockedFlight>();
            public double RoomSeconds;
            /// <summary>When these were saved, until the first build since the load; not a number after it.</summary>
            public double SavedUT = double.NaN;

            internal List<MoonsArrivalAim.DockedFlight> At(double nowUT)
            {
                var found = new List<MoonsArrivalAim.DockedFlight>();
                // Loaded with the clock further back, they are another timeline's.
                if (nowUT < SavedUT - ClockSlackSeconds)
                    return found;
                List<MoonsArrivalAim> aims = Aims.Values.SelectMany(a => a).ToList();
                List<MoonsArrivalAim.DockedFlight> before = Known.FindAll(f => !aims.Exists(a => a.Knows(f)));
                foreach (MoonsArrivalAim.DockedFlight flight in aims.SelectMany(a => a.ShipsUnderWay(nowUT)).Concat(before.Where(f => f.IsUnderWay(nowUT))))
                    if (!found.Exists(f => f.Is(flight.ArrivesSeconds)))
                        found.Add(flight);
                List<MoonsArrivalAim.DockedFlight> sent = found.FindAll(f => f.Overtaken == false);
                if (sent.Count == 0)
                    return found;
                double first = sent.Min(f => f.ArrivesSeconds);
                foreach (MoonsArrivalAim.DockedFlight flight in aims.SelectMany(a => a.ShipsStillOwed(nowUT, first)).Concat(before.Where(f => f.MayBeOwed(nowUT, first))))
                    if (!found.Exists(f => f.Is(flight.ArrivesSeconds)))
                        found.Add(flight);
                return found;
            }
        }

        // By the id of the mission, all its ships together: with another number of ships the launches change rows.
        private static readonly Dictionary<string, DockedShips> dockedShips = new Dictionary<string, DockedShips>(StringComparer.Ordinal);

        /// <summary>The ships of <paramref name="missionId"/> that are under way or whose cargo may still be owed, by their waits, and
        /// the room that was asked for (<see cref="MoonsArrivalAim.RoomAskedForSeconds"/>). None for a flight that did not wait docked.</summary>
        internal static List<MoonsArrivalAim.DockedFlight> DockedShipsOf(string missionId, double nowUT, out double roomSeconds)
        {
            roomSeconds = 0.0;
            if (string.IsNullOrEmpty(missionId) || !dockedShips.TryGetValue(FlightOf(missionId), out DockedShips ships))
                return new List<MoonsArrivalAim.DockedFlight>();
            roomSeconds = ships.RoomSeconds;
            return ships.At(nowUT);
        }

        /// <summary>Keeps what <paramref name="unit"/>, the last build of one ship of that mission, flies by.</summary>
        internal static void KeepDockedShips(string missionId, in GhostPlaybackLogic.LoopUnit unit, double nowUT)
        {
            if (string.IsNullOrEmpty(missionId))
                return;
            var aims = new List<MoonsArrivalAim>();
            foreach (GhostPlaybackLogic.LoopUnit? of in new[] { unit.EarlierRun?.Unit, unit.ShipOnItsWay?.Unit, unit })
                if (of?.ReaimPlan?.MoonAim is MoonsArrivalAim aim && aim.DockedStays != null)
                    aims.Add(aim);
            string flight = FlightOf(missionId);
            if (!dockedShips.TryGetValue(flight, out DockedShips ships))
            {
                if (aims.Count == 0)
                    return;
                dockedShips[flight] = ships = new DockedShips();
            }
            ships.Known = ships.At(nowUT);
            ships.SavedUT = double.NaN;
            ships.Aims[ShipRowId.ShipOf(missionId)] = aims;
            if (aims.Count > 0)
                ships.RoomSeconds = aims[aims.Count - 1].RoomAskedForSeconds;
        }

        private static string FlightOf(string missionId) => ShipRowId.Recorded(missionId);

        internal static void SaveDockedShips(ConfigNode parent, double nowUT)
        {
            foreach (KeyValuePair<string, DockedShips> of in dockedShips)
            {
                List<MoonsArrivalAim.DockedFlight> flights = of.Value.At(nowUT);
                if (flights.Count == 0)
                    continue;
                ConfigNode node = WriteDockedShips(parent, flights, of.Value.RoomSeconds);
                node.AddValue("mission", of.Key);
                node.AddValue("savedUT", (double.IsNaN(of.Value.SavedUT) ? nowUT : of.Value.SavedUT).ToString("R", CultureInfo.InvariantCulture));
            }
        }

        /// <summary>What <paramref name="unit"/> was built with, beside what its stations answered. Nothing for a unit that does not
        /// wait docked.</summary>
        internal static void SaveDockedShipsOf(ConfigNode run, in GhostPlaybackLogic.LoopUnit unit)
        {
            if (unit.ReaimPlan?.MoonAim is MoonsArrivalAim aim && aim.DockedStays != null)
                WriteDockedShips(run, aim.GivenShips, aim.RoomAskedForSeconds);
        }

        /// <summary>Asks <paramref name="build"/> as if the ships of that mission were those of <paramref name="run"/>
        /// (<see cref="SaveDockedShipsOf"/>). It is given the room they had.</summary>
        internal static bool BuildWithDockedShipsOf(ConfigNode run, string missionId, Func<double, bool> build)
        {
            string flight = FlightOf(missionId);
            dockedShips.TryGetValue(flight, out DockedShips now);
            DockedShips then = ReadDockedShips(run.GetNode(DockedNode)) ?? new DockedShips();
            dockedShips[flight] = then;
            try
            {
                return build(then.RoomSeconds);
            }
            finally
            {
                if (now == null)
                    dockedShips.Remove(flight);
                else
                    dockedShips[flight] = now;
            }
        }

        internal static ConfigNode WriteDockedShips(ConfigNode parent, IEnumerable<MoonsArrivalAim.DockedFlight> flights, double roomSeconds)
        {
            var ic = CultureInfo.InvariantCulture;
            string List(IEnumerable<double> numbers) => string.Join(",", numbers.Select(n => n.ToString("R", ic)));
            ConfigNode node = parent.AddNode(DockedNode);
            node.AddValue("room", roomSeconds.ToString("R", ic));
            foreach (MoonsArrivalAim.DockedFlight flight in flights)
            {
                ConfigNode n = node.AddNode(DockedShipNode);
                n.AddValue("arrives", flight.ArrivesSeconds.ToString("R", ic));
                n.AddValue("window", flight.WindowSeconds.ToString("R", ic));
                n.AddValue("fromUT", flight.FromUT.ToString("R", ic));
                n.AddValue("untilUT", flight.UntilUT.ToString("R", ic));
                n.AddValue("offsets", List(flight.OffsetSeconds));
                n.AddValue("turns", List(flight.PathDeg));
                n.AddValue("laps", string.Join(",", flight.Laps.Select(l => l.ToString(ic))));
                if (flight.Overtaken.HasValue)
                    n.AddValue("overtaken", flight.Overtaken.Value ? "True" : "False");
            }
            return node;
        }

        internal static void LoadDockedShips(ConfigNode parent)
        {
            dockedShips.Clear();
            foreach (ConfigNode node in parent?.GetNodes(DockedNode) ?? new ConfigNode[0])
            {
                string mission = node.GetValue("mission");
                if (string.IsNullOrEmpty(mission))
                    continue;
                DockedShips ships = ReadDockedShips(node);
                if (Number(node.GetValue("savedUT"), out ships.SavedUT) && ships.Known.Count > 0)
                    dockedShips[mission] = ships;
            }
        }

        internal static DockedShips ReadDockedShips(ConfigNode node)
        {
            if (node == null)
                return null;
            var ships = new DockedShips();
            Number(node.GetValue("room"), out ships.RoomSeconds);
            foreach (ConfigNode n in node.GetNodes(DockedShipNode))
                if (TryRead(n, out MoonsArrivalAim.DockedFlight flight))
                    ships.Known.Add(flight);
            return ships;
        }

        private static bool TryRead(ConfigNode node, out MoonsArrivalAim.DockedFlight flight)
        {
            flight = new MoonsArrivalAim.DockedFlight();
            string over = node.GetValue("overtaken");
            flight.Overtaken = over == null ? (bool?)null : over == "True";
            if (!Number(node.GetValue("arrives"), out flight.ArrivesSeconds) || !Number(node.GetValue("window"), out flight.WindowSeconds)
                || !Number(node.GetValue("fromUT"), out flight.FromUT) || !Number(node.GetValue("untilUT"), out flight.UntilUT)
                || !Numbers(node.GetValue("offsets"), out flight.OffsetSeconds) || !Numbers(node.GetValue("turns"), out flight.PathDeg)
                || !Numbers(node.GetValue("laps"), out double[] laps))
                return false;
            flight.Laps = Array.ConvertAll(laps, l => (long)l);
            return flight.OffsetSeconds.Length > 0;
        }

        private static bool Numbers(string text, out double[] values)
        {
            string[] each = text?.Split(',') ?? new string[0];
            values = new double[each.Length];
            for (int i = 0; i < each.Length; i++)
                if (!Number(each[i], out values[i]))
                    return false;
            return each.Length > 0;
        }
    }
}
