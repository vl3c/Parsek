using System;
using System.Collections.Generic;
using System.Globalization;

namespace Parsek
{
    /// <summary>
    /// The optional <c>SCIENCE_DATA</c> child node of a recording's metadata node: one
    /// <c>MOVE</c> child per <see cref="ScienceDataMove"/>. Additive under
    /// design-save-format-policy.md (no format bump): an absent node means no moves and an
    /// empty list writes no node, so every recording without moves stays byte-identical.
    /// Optional text keys are written only when set; UT round-trips "R" invariant.
    /// </summary>
    internal static class ScienceDataMoveCodec
    {
        internal const string NodeName = "SCIENCE_DATA";
        internal const string MoveNodeName = "MOVE";

        internal static void Serialize(ConfigNode recNode, List<ScienceDataMove> moves)
        {
            if (recNode == null || moves == null || moves.Count == 0)
                return;
            ConfigNode node = null;
            for (int i = 0; i < moves.Count; i++)
            {
                ScienceDataMove m = moves[i];
                if (m == null)
                    continue;
                if (node == null)
                    node = recNode.AddNode(NodeName);
                if (m.IsRaw)
                    node.AddNode(m.Raw.CreateCopy());
                else
                    WriteMove(node.AddNode(MoveNodeName), m);
            }
        }

        internal static void WriteMove(ConfigNode n, ScienceDataMove m)
        {
            var ic = CultureInfo.InvariantCulture;
            n.AddValue("ut", m.UT.ToString("R", ic));
            n.AddValue("side", m.Side.ToString());
            n.AddValue("cause", m.Cause.ToString());
            n.AddValue("pid", m.PartPersistentId.ToString(ic));
            AddIfSet(n, "part", m.PartName);
            n.AddValue("midx", m.ModuleIndex.ToString(ic));
            AddIfSet(n, "kerbal", m.HolderKerbal);
            AddIfSet(n, "subject", m.SubjectId);
            AddIfSet(n, "otherPart", m.CounterpartPartName);
            AddIfSet(n, "otherKerbal", m.CounterpartKerbal);
            AddIfSet(n, "otherVessel", m.CounterpartVesselName);
            AddIfSet(n, "otherRec", m.CounterpartRecordingId);
            if (m.CounterpartPartPersistentId != 0)
                n.AddValue("otherPid", m.CounterpartPartPersistentId.ToString(ic));
        }

        private static void AddIfSet(ConfigNode n, string key, string value)
        {
            if (!string.IsNullOrEmpty(value))
                n.AddValue(key, value);
        }

        /// <summary>
        /// Reads the moves back, or null when the node is absent or holds no MOVE. A move this
        /// build cannot read (an unknown side or cause a later build wrote, no finite UT, no
        /// subject) is held verbatim as a raw move and written back unchanged; one Warn per
        /// recording names the count.
        /// </summary>
        internal static List<ScienceDataMove> Deserialize(ConfigNode recNode, string recordingId)
        {
            ConfigNode node = recNode?.GetNode(NodeName);
            if (node == null)
                return null;
            ConfigNode[] moveNodes = node.GetNodes(MoveNodeName);
            List<ScienceDataMove> result = null;
            int held = 0;
            for (int i = 0; i < moveNodes.Length; i++)
            {
                if (!TryReadMove(moveNodes[i], out ScienceDataMove m))
                {
                    m = HoldRaw(moveNodes[i]);
                    held++;
                }
                (result ?? (result = new List<ScienceDataMove>(moveNodes.Length))).Add(m);
            }
            if (held > 0)
                ParsekLog.Warn("ScienceData",
                    string.Format(CultureInfo.InvariantCulture,
                        "Recording {0}: holding {1} unreadable {2} node(s) of {3} in {4} verbatim",
                        recordingId ?? "(no id)", held, MoveNodeName, moveNodes.Length, NodeName));
            return result;
        }

        /// <summary>A raw move holding <paramref name="n"/> verbatim; its UT is the node's ut when
        /// that parses finite, else negative infinity.</summary>
        internal static ScienceDataMove HoldRaw(ConfigNode n)
        {
            double ut = double.NegativeInfinity;
            if (double.TryParse(n?.GetValue("ut"), NumberStyles.Float, CultureInfo.InvariantCulture, out double parsed)
                && !double.IsNaN(parsed) && !double.IsInfinity(parsed))
                ut = parsed;
            return new ScienceDataMove { UT = ut, Raw = (n ?? new ConfigNode(MoveNodeName)).CreateCopy() };
        }

        internal static bool TryReadMove(ConfigNode n, out ScienceDataMove move)
        {
            move = null;
            if (n == null)
                return false;
            var ic = CultureInfo.InvariantCulture;
            if (!double.TryParse(n.GetValue("ut"), NumberStyles.Float, ic, out double ut)
                || double.IsNaN(ut) || double.IsInfinity(ut))
                return false;
            if (!TryParseName(n.GetValue("side"), out ScienceDataMoveSide side))
                return false;
            if (!TryParseName(n.GetValue("cause"), out ScienceDataMoveCause cause))
                return false;
            string subject = n.GetValue("subject");
            if (string.IsNullOrEmpty(subject))
                return false;
            uint.TryParse(n.GetValue("pid"), NumberStyles.Integer, ic, out uint pid);
            uint.TryParse(n.GetValue("otherPid"), NumberStyles.Integer, ic, out uint otherPid);
            if (!int.TryParse(n.GetValue("midx"), NumberStyles.Integer, ic, out int midx))
                midx = -1;
            move = new ScienceDataMove
            {
                UT = ut,
                Side = side,
                Cause = cause,
                PartPersistentId = pid,
                PartName = n.GetValue("part"),
                ModuleIndex = midx,
                HolderKerbal = n.GetValue("kerbal"),
                SubjectId = subject,
                CounterpartPartName = n.GetValue("otherPart"),
                CounterpartKerbal = n.GetValue("otherKerbal"),
                CounterpartVesselName = n.GetValue("otherVessel"),
                CounterpartRecordingId = n.GetValue("otherRec"),
                CounterpartPartPersistentId = otherPid,
            };
            return true;
        }

        // Names only: a bare number would read as a defined-or-not enum value.
        private static bool TryParseName<T>(string text, out T value) where T : struct
        {
            value = default(T);
            if (string.IsNullOrEmpty(text))
                return false;
            string name = text.Trim();
            if (name.Length == 0 || char.IsDigit(name[0]) || name[0] == '-')
                return false;
            return Enum.TryParse(name, false, out value) && Enum.IsDefined(typeof(T), value);
        }
    }
}
