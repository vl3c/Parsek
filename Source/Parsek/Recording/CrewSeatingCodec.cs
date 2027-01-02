using System.Collections.Generic;
using System.Globalization;

namespace Parsek
{
    /// <summary>
    /// The optional <c>CREW_SEATS</c> child node of a recording's metadata node: one <c>LAYOUT</c>
    /// per <see cref="CrewSeating"/>, with a <c>ut</c> and one <c>seat = part,seat,kerbal</c> per
    /// kerbal aboard, in which a stand-in's seat has the name of the kerbal it is held for, as in the ship
    /// snapshots. Beside them <c>standIns</c>, how many of the seats stand-ins hold, and for each of those
    /// <c>standIn = n,name</c>, the stand-in's own name in the n-th seat line from 0. A layout without
    /// <c>standIns</c> was written before they were named and does not say who sat there.
    /// Additive under design-save-format-policy.md (no format bump): no list, no node.
    /// </summary>
    internal static class CrewSeatingCodec
    {
        internal const string NodeName = "CREW_SEATS";
        internal const string LayoutNodeName = "LAYOUT";

        internal static void Serialize(ConfigNode recNode, List<CrewSeating> list)
        {
            if (recNode == null || list == null || list.Count == 0) return;
            ConfigNode node = null;
            for (int i = 0; i < list.Count; i++)
            {
                if (list[i] == null) continue;
                if (node == null) node = recNode.AddNode(NodeName);
                if (list[i].IsRaw) node.AddNode(list[i].Raw.CreateCopy());
                else WriteLayout(node.AddNode(LayoutNodeName), list[i]);
            }
        }

        private static void WriteLayout(ConfigNode n, CrewSeating layout)
        {
            var ic = CultureInfo.InvariantCulture;
            n.AddValue("ut", layout.UT.ToString("R", ic));
            for (int i = 0; i < layout.Seats.Count; i++)
                n.AddValue("seat", layout.Seats[i].PartPid.ToString(ic) + "," + layout.Seats[i].Seat.ToString(ic)
                    + "," + layout.Seats[i].SnapshotName);
            if (!layout.NamesStandIns) return;
            n.AddValue("standIns", layout.Seats.FindAll(s => s.StandsInFor != null).Count.ToString(ic));
            for (int i = 0; i < layout.Seats.Count; i++)
                if (layout.Seats[i].StandsInFor != null)
                    n.AddValue("standIn", i.ToString(ic) + "," + layout.Seats[i].Kerbal);
        }

        /// <summary>Reads the list back, null when there is none. A layout this build cannot read is
        /// held as it is and written back; one Warn per recording names the count.</summary>
        internal static List<CrewSeating> Deserialize(ConfigNode recNode, string recordingId)
        {
            ConfigNode node = recNode?.GetNode(NodeName);
            ConfigNode[] layouts = node?.GetNodes(LayoutNodeName);
            if (layouts == null || layouts.Length == 0) return null;
            var list = new List<CrewSeating>(layouts.Length);
            int held = 0;
            for (int i = 0; i < layouts.Length; i++)
            {
                if (!TryReadLayout(layouts[i], out CrewSeating layout))
                    held++;
                list.Add(layout);
            }
            if (held > 0)
                ParsekLog.Warn("CrewSeats", string.Format(CultureInfo.InvariantCulture,
                    "Recording {0}: holding {1} unreadable {2} node(s) of {3} in {4} verbatim",
                    recordingId ?? "(no id)", held, LayoutNodeName, layouts.Length, NodeName));
            return list;
        }

        // False: the layout holds the node verbatim, at its ut when that parses, else before everything.
        private static bool TryReadLayout(ConfigNode n, out CrewSeating layout)
        {
            bool dated = double.TryParse(n.GetValue("ut"), NumberStyles.Float, CultureInfo.InvariantCulture, out double ut)
                && !double.IsNaN(ut) && !double.IsInfinity(ut);
            layout = new CrewSeating { UT = dated ? ut : double.NegativeInfinity };
            string[] seats = n.GetValues("seat");
            bool readable = dated;
            for (int i = 0; readable && i < seats.Length; i++)
            {
                readable = TryReadSeat(seats[i], out CabinSeat seat);
                if (readable) layout.Seats.Add(seat);
            }
            readable = readable && TryReadStandIns(n, layout);
            if (readable) return true;
            layout.Seats.Clear();
            layout.NamesStandIns = false;
            layout.Raw = n.CreateCopy();
            return false;
        }

        private static bool TryReadStandIns(ConfigNode n, CrewSeating layout)
        {
            string count = n.GetValue("standIns");
            string[] standIns = n.GetValues("standIn");
            layout.NamesStandIns = count != null;
            if (count == null) return standIns.Length == 0;
            if (count != standIns.Length.ToString(CultureInfo.InvariantCulture)) return false;
            for (int i = 0; i < standIns.Length; i++)
            {
                int comma = standIns[i].IndexOf(',');
                if (comma < 0 || comma == standIns[i].Length - 1
                    || !int.TryParse(standIns[i].Substring(0, comma), NumberStyles.None, CultureInfo.InvariantCulture, out int at)
                    || at >= layout.Seats.Count || layout.Seats[at].StandsInFor != null)
                    return false;
                layout.Seats[at].StandsInFor = layout.Seats[at].Kerbal;
                layout.Seats[at].Kerbal = standIns[i].Substring(comma + 1);
            }
            return true;
        }

        // The name is last, so a comma in it does no harm.
        private static bool TryReadSeat(string text, out CabinSeat seat)
        {
            seat = null;
            string[] parts = (text ?? "").Split(new[] { ',' }, 3);
            if (parts.Length < 3 || parts[2].Length == 0
                || !uint.TryParse(parts[0], NumberStyles.Integer, CultureInfo.InvariantCulture, out uint pid)
                || !int.TryParse(parts[1], NumberStyles.Integer, CultureInfo.InvariantCulture, out int number))
                return false;
            seat = new CabinSeat { PartPid = pid, Seat = number, Kerbal = parts[2] };
            return true;
        }
    }
}
