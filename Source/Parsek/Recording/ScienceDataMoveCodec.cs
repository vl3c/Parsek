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
        }

        private static void AddIfSet(ConfigNode n, string key, string value)
        {
            if (!string.IsNullOrEmpty(value))
                n.AddValue(key, value);
        }

        /// <summary>
        /// Reads the moves back, or null when the node is absent or holds no readable move. A
        /// malformed move (no finite UT, an unknown side or cause, no subject) is skipped; one
        /// Warn per recording names the count.
        /// </summary>
        internal static List<ScienceDataMove> Deserialize(ConfigNode recNode, string recordingId)
        {
            ConfigNode node = recNode?.GetNode(NodeName);
            if (node == null)
                return null;
            ConfigNode[] moveNodes = node.GetNodes(MoveNodeName);
            List<ScienceDataMove> result = null;
            int skipped = 0;
            for (int i = 0; i < moveNodes.Length; i++)
            {
                if (TryReadMove(moveNodes[i], out ScienceDataMove m))
                    (result ?? (result = new List<ScienceDataMove>(moveNodes.Length))).Add(m);
                else
                    skipped++;
            }
            if (skipped > 0)
                ParsekLog.Warn("ScienceData",
                    string.Format(CultureInfo.InvariantCulture,
                        "Recording {0}: skipped {1} malformed {2} node(s) of {3} in {4}",
                        recordingId ?? "(no id)", skipped, MoveNodeName, moveNodes.Length, NodeName));
            return result;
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
