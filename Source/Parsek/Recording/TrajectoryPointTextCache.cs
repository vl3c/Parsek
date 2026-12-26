using System;
using System.Collections.Generic;
using System.Globalization;

namespace Parsek
{
    /// <summary>
    /// The text of the points last written to a recording's readable <c>.prec.txt</c> copy (todo
    /// SAVE-FREEZE-MANY-RECORDINGS). A flight in progress writes its whole copy again on every
    /// save, and only its newest points are new; turning a point's 15 numbers into text is most of
    /// the cost. Points are compared by value, all their fields and bit for bit: the kept text is
    /// used up to the first point that differs, and every later one is written afresh. So nothing
    /// has to tell this cache about a change.
    /// </summary>
    internal static class TrajectoryPointTextCache
    {
        /// <summary>What all entries may hold together; the longest unused ones go first.</summary>
        internal const long MaxBytes = 32L * 1024 * 1024;

        // Per point: the copy of the struct and the end of its text.
        private const int PointOverheadBytes = 136 + 4;

        private static readonly Dictionary<string, Entry> entries =
            new Dictionary<string, Entry>(StringComparer.Ordinal);
        private static long uses;

        /// <summary>Points formatted since the last <see cref="Clear"/>; a test reads the difference.</summary>
        internal static long PointsFormatted { get; private set; }

        internal static Entry For(string recordingId)
        {
            if (string.IsNullOrEmpty(recordingId))
                return null;
            if (!entries.TryGetValue(recordingId, out Entry entry))
                entries[recordingId] = entry = new Entry();
            entry.LastUse = ++uses;
            return entry;
        }

        /// <summary>Drops the longest unused entries until the rest fit in
        /// <paramref name="maxBytes"/>; returns how many stay.</summary>
        internal static int Trim(long maxBytes = MaxBytes)
        {
            long total = 0;
            foreach (Entry entry in entries.Values)
                total += entry.Bytes;
            while (total > maxBytes && entries.Count > 0)
            {
                string oldest = null;
                foreach (KeyValuePair<string, Entry> pair in entries)
                {
                    if (oldest == null || pair.Value.LastUse < entries[oldest].LastUse)
                        oldest = pair.Key;
                }
                total -= entries[oldest].Bytes;
                entries.Remove(oldest);
            }
            return entries.Count;
        }

        internal static void Clear()
        {
            entries.Clear();
            uses = 0;
            PointsFormatted = 0;
        }

        internal sealed class Entry
        {
            internal long LastUse;
            private readonly List<PointList> lists = new List<PointList>();

            internal long Bytes
            {
                get
                {
                    long total = 0;
                    for (int i = 0; i < lists.Count; i++)
                        total += lists[i].Text.Bytes.Length + (long)lists[i].Points.Capacity * PointOverheadBytes;
                    return total;
                }
            }

            /// <summary>The text of the recording's point list number <paramref name="index"/>,
            /// counted in the order the copy writes them.</summary>
            internal ConfigNodeFileText TextOf(
                int index, string nodeName, int depth, List<TrajectoryPoint> points, CultureInfo ic)
            {
                while (lists.Count <= index)
                    lists.Add(new PointList());
                PointList list = lists[index];
                if (list.NodeName != nodeName || list.Text.Depth != depth)
                {
                    list.Keep(0);
                    list.NodeName = nodeName;
                    list.Text.Depth = depth;
                }

                int same = 0;
                int limit = Math.Min(points.Count, list.Points.Count);
                while (same < limit && SameText(points[same], list.Points[same]))
                    same++;
                list.Keep(same);

                var sink = new TextTrajectorySink(list.Text, null);
                for (int i = same; i < points.Count; i++)
                {
                    sink.Point(nodeName, points[i], ic);
                    list.Points.Add(points[i]);
                    list.Ends.Add(list.Text.Length);
                }
                PointsFormatted += points.Count - same;
                return list.Text;
            }
        }

        private sealed class PointList
        {
            internal string NodeName;
            internal readonly ConfigNodeFileText Text = new ConfigNodeFileText();
            internal readonly List<TrajectoryPoint> Points = new List<TrajectoryPoint>();
            internal readonly List<int> Ends = new List<int>();

            // Also drops the text of a point that an exception left half written.
            internal void Keep(int count)
            {
                Text.Truncate(count == 0 ? 0 : Ends[count - 1]);
                Points.RemoveRange(count, Points.Count - count);
                Ends.RemoveRange(count, Ends.Count - count);
            }
        }

        /// <summary>True when both points have the same text: every field that
        /// <see cref="TrajectoryNodeSink.Point"/> writes is the same bit for bit, so a
        /// zero that changed its sign counts as a change.</summary>
        internal static bool SameText(in TrajectoryPoint a, in TrajectoryPoint b)
        {
            return Same(a.ut, b.ut)
                && Same(a.latitude, b.latitude)
                && Same(a.longitude, b.longitude)
                && Same(a.altitude, b.altitude)
                && Same(a.rotation.x, b.rotation.x)
                && Same(a.rotation.y, b.rotation.y)
                && Same(a.rotation.z, b.rotation.z)
                && Same(a.rotation.w, b.rotation.w)
                && string.Equals(a.bodyName, b.bodyName)
                && Same(a.velocity.x, b.velocity.x)
                && Same(a.velocity.y, b.velocity.y)
                && Same(a.velocity.z, b.velocity.z)
                && Same(a.funds, b.funds)
                && Same(a.science, b.science)
                && Same(a.reputation, b.reputation)
                && Same(a.recordedGroundClearance, b.recordedGroundClearance)
                && a.flags == b.flags;
        }

        // A float widens to a double without losing its sign or any bit of its value.
        private static bool Same(double a, double b)
        {
            return BitConverter.DoubleToInt64Bits(a) == BitConverter.DoubleToInt64Bits(b);
        }
    }
}
