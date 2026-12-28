using System.Collections.Generic;
using System.Globalization;

namespace Parsek
{
    /// <summary>
    /// The optional <c>CREW_TAKEN_OUT</c> child node of a recording's metadata node: one <c>KERBAL</c>
    /// per <see cref="CrewTakenOut"/>, with <c>ut</c>, <c>name</c> and, for a stand-in, <c>standIn</c>.
    /// Additive under design-save-format-policy.md (no format bump): no list, no node.
    /// </summary>
    internal static class CrewTakenOutCodec
    {
        internal const string NodeName = "CREW_TAKEN_OUT";
        internal const string KerbalNodeName = "KERBAL";

        internal static void Serialize(ConfigNode recNode, List<CrewTakenOut> list)
        {
            if (recNode == null || list == null || list.Count == 0) return;
            ConfigNode node = null;
            for (int i = 0; i < list.Count; i++)
            {
                CrewTakenOut entry = list[i];
                if (entry == null) continue;
                if (node == null) node = recNode.AddNode(NodeName);
                if (entry.IsRaw)
                {
                    node.AddNode(entry.Raw.CreateCopy());
                    continue;
                }
                ConfigNode n = node.AddNode(KerbalNodeName);
                n.AddValue("ut", entry.UT.ToString("R", CultureInfo.InvariantCulture));
                n.AddValue("name", entry.Kerbal);
                if (!string.IsNullOrEmpty(entry.StandIn)) n.AddValue("standIn", entry.StandIn);
            }
        }

        /// <summary>Reads the list back, null when there is none. An entry this build cannot read is
        /// held as it is and written back; one Warn per recording names the count.</summary>
        internal static List<CrewTakenOut> Deserialize(ConfigNode recNode, string recordingId)
        {
            ConfigNode[] nodes = recNode?.GetNode(NodeName)?.GetNodes(KerbalNodeName);
            if (nodes == null || nodes.Length == 0) return null;
            var list = new List<CrewTakenOut>(nodes.Length);
            int held = 0;
            for (int i = 0; i < nodes.Length; i++)
            {
                CrewTakenOut entry = Read(nodes[i]);
                if (entry.IsRaw) held++;
                list.Add(entry);
            }
            if (held > 0)
                ParsekLog.Warn("CrewTakenOut", string.Format(CultureInfo.InvariantCulture,
                    "Recording {0}: holding {1} unreadable {2} node(s) of {3} in {4} verbatim",
                    recordingId ?? "(no id)", held, KerbalNodeName, nodes.Length, NodeName));
            return list;
        }

        private static CrewTakenOut Read(ConfigNode n)
        {
            bool dated = double.TryParse(n.GetValue("ut"), NumberStyles.Float, CultureInfo.InvariantCulture, out double ut)
                && !double.IsNaN(ut) && !double.IsInfinity(ut);
            string name = n.GetValue("name");
            if (!dated || string.IsNullOrEmpty(name))
                return new CrewTakenOut { UT = dated ? ut : double.NegativeInfinity, Raw = n.CreateCopy() };
            string standIn = n.GetValue("standIn");
            return new CrewTakenOut { UT = ut, Kerbal = name, StandIn = string.IsNullOrEmpty(standIn) ? null : standIn };
        }
    }
}
