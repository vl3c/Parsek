using System;
using System.Globalization;

namespace Parsek
{
    /// <summary>
    /// The visit's stamp (docs/dev/design-mission-rewatch.md 6.4): one optional key in the PARSEK
    /// node of every save written while a rewatch is in its rewound world, holding the visit's
    /// start (the marker's <c>startedUtcTicks</c>). So after a crash the career file itself says
    /// that it is that visit's leftover, whatever its date, name or folder. No other save carries
    /// it: the entry save is written before the visit, a put-back brings the unstamped file back,
    /// and a later save writes a fresh node.
    /// </summary>
    internal static class RewatchVisitStamp
    {
        internal const string Key = "rewatchVisit";

        /// <summary>Writes the stamp into a PARSEK node, or removes it when no visit runs (0).</summary>
        internal static void Write(ConfigNode parsekNode, long visitStartedUtcTicks)
        {
            if (parsekNode == null)
                return;
            parsekNode.RemoveValues(Key);
            if (visitStartedUtcTicks != 0)
                parsekNode.AddValue(Key, visitStartedUtcTicks.ToString(CultureInfo.InvariantCulture));
        }

        /// <summary>The stamp of a PARSEK node, or 0.</summary>
        internal static long Read(ConfigNode parsekNode)
        {
            long ticks;
            return parsekNode != null && long.TryParse(parsekNode.GetValue(Key), NumberStyles.Integer,
                CultureInfo.InvariantCulture, out ticks) ? ticks : 0L;
        }
    }
}
