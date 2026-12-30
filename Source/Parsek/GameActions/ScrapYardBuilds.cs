using System;
using System.Collections.Generic;
using System.Globalization;
using System.Text;

namespace Parsek
{
    /// <summary>
    /// How often each part type was built and used, as ScrapYard counts it, kept as dated
    /// builds: a build made after a rewind and one that returns on its date both count, and the
    /// same build read twice counts once. A count found with no build to explain it (made before
    /// the timeline kept them) is a dated "at least". Pure.
    /// </summary>
    internal sealed class ScrapYardBuilds
    {
        private static readonly CultureInfo IC = CultureInfo.InvariantCulture;
        private const string Format = "builds 1";

        /// <summary>ScrapYard's counters of one part type, in the order of a row's text.</summary>
        internal static readonly string[] CounterNames =
            { "buildsTotal", "buildsNew", "buildsInventoried", "usesTotal", "usesNew", "usesInventoried" };

        internal sealed class Entry
        {
            internal string Id;
            internal double UT;

            /// <summary>True: the counts were at least this. False: this much was added.</summary>
            internal bool AtLeast;

            /// <summary>Part type name to its counters (<see cref="CounterNames"/>).</summary>
            internal Dictionary<string, int[]> Counts;
        }

        /// <summary>By <see cref="Entry.Id"/>. An entry is never changed.</summary>
        internal readonly Dictionary<string, Entry> Entries = new Dictionary<string, Entry>(StringComparer.Ordinal);

        internal static ScrapYardBuilds Merge(ScrapYardBuilds a, ScrapYardBuilds b)
        {
            var merged = new ScrapYardBuilds();
            foreach (ScrapYardBuilds one in new[] { a, b })
                if (one != null)
                    foreach (KeyValuePair<string, Entry> kv in one.Entries)
                        merged.Entries[kv.Key] = kv.Value;
            return merged;
        }

        /// <summary>The counts after every entry, added to <paramref name="start"/> in date order.</summary>
        internal Dictionary<string, int[]> Total(Dictionary<string, int[]> start = null)
        {
            var total = new Dictionary<string, int[]>(StringComparer.Ordinal);
            if (start != null)
                foreach (KeyValuePair<string, int[]> kv in start)
                    total[kv.Key] = (int[])kv.Value.Clone();
            var order = new List<Entry>(Entries.Values);
            order.Sort((x, y) =>
            {
                int c = x.UT.CompareTo(y.UT);
                // An "at least" was read before a build of the same moment was made.
                if (c == 0) c = y.AtLeast.CompareTo(x.AtLeast);
                return c != 0 ? c : string.CompareOrdinal(x.Id, y.Id);
            });
            for (int i = 0; i < order.Count; i++)
                foreach (KeyValuePair<string, int[]> kv in order[i].Counts)
                {
                    int[] have;
                    if (!total.TryGetValue(kv.Key, out have))
                        total[kv.Key] = have = new int[CounterNames.Length];
                    for (int n = 0; n < have.Length; n++)
                        have[n] = order[i].AtLeast ? Math.Max(have[n], kv.Value[n]) : have[n] + kv.Value[n];
                }
            return total;
        }

        /// <summary>
        /// What <paramref name="live"/> counts beyond <paramref name="known"/>, as one new entry
        /// dated <paramref name="ut"/>; null for nothing.
        /// </summary>
        internal static ScrapYardBuilds Diff(
            ScrapYardBuilds known, Dictionary<string, int[]> live, double ut, bool atLeast, string id)
        {
            Dictionary<string, int[]> total = known != null ? known.Total() : null;
            Dictionary<string, int[]> more = null;
            foreach (KeyValuePair<string, int[]> kv in live)
            {
                int[] have = null;
                total?.TryGetValue(kv.Key, out have);
                bool any = false;
                var counts = new int[CounterNames.Length];
                for (int n = 0; n < counts.Length; n++)
                {
                    int over = kv.Value[n] - (have != null ? have[n] : 0);
                    if (over > 0) any = true;
                    counts[n] = atLeast ? kv.Value[n] : Math.Max(over, 0);
                }
                if (!any)
                    continue;
                if (more == null) more = new Dictionary<string, int[]>(StringComparer.Ordinal);
                more[kv.Key] = counts;
            }
            if (more == null)
                return null;
            var diff = new ScrapYardBuilds();
            diff.Entries[id] = new Entry { Id = id, UT = ut, AtLeast = atLeast, Counts = more };
            return diff;
        }

        internal string Encode()
        {
            var ids = new List<string>(Entries.Keys);
            ids.Sort(StringComparer.Ordinal);
            var text = new StringBuilder(Format).Append('\n');
            for (int i = 0; i < ids.Count; i++)
            {
                Entry e = Entries[ids[i]];
                text.Append(e.AtLeast ? '=' : '+').Append(e.Id).Append(' ').Append(e.UT.ToString("R", IC)).Append('\n');
                var names = new List<string>(e.Counts.Keys);
                names.Sort(StringComparer.Ordinal);
                for (int k = 0; k < names.Count; k++)
                {
                    text.Append('\t');
                    int[] counts = e.Counts[names[k]];
                    for (int n = 0; n < counts.Length; n++)
                        text.Append(counts[n].ToString(IC)).Append(' ');
                    text.Append(names[k]).Append('\n');
                }
            }
            return ModProgressRows.PackBytes(Encoding.UTF8.GetBytes(text.ToString()));
        }

        internal static bool TryDecode(string packed, out ScrapYardBuilds builds)
        {
            builds = null;
            byte[] bytes;
            if (!ModProgressRows.TryUnpackBytes(packed, out bytes))
                return false;
            string[] lines = Encoding.UTF8.GetString(bytes).Split('\n');
            if (lines[0] != Format)
                return false;
            var read = new ScrapYardBuilds();
            Entry entry = null;
            for (int i = 1; i < lines.Length; i++)
            {
                string line = lines[i];
                if (line.Length == 0)
                    continue;
                string[] words;
                if (line[0] == '\t')
                {
                    words = line.Substring(1).Split(new[] { ' ' }, CounterNames.Length + 1);
                    if (entry == null || words.Length != CounterNames.Length + 1 || words[CounterNames.Length].Length == 0)
                        return false;
                    var counts = new int[CounterNames.Length];
                    for (int n = 0; n < counts.Length; n++)
                        if (!int.TryParse(words[n], NumberStyles.None, IC, out counts[n]))
                            return false;
                    entry.Counts[words[CounterNames.Length]] = counts;
                    continue;
                }
                words = line.Substring(1).Split(' ');
                double ut;
                if ((line[0] != '+' && line[0] != '=') || words.Length != 2 || words[0].Length == 0
                    || !double.TryParse(words[1], NumberStyles.Float, IC, out ut))
                    return false;
                entry = new Entry
                {
                    Id = words[0], UT = ut, AtLeast = line[0] == '=',
                    Counts = new Dictionary<string, int[]>(StringComparer.Ordinal)
                };
                read.Entries[entry.Id] = entry;
            }
            builds = read;
            return true;
        }
    }
}
