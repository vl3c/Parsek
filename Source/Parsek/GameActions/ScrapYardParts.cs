using System;
using System.Collections.Generic;
using System.Globalization;
using System.Text;

namespace Parsek
{
    /// <summary>
    /// Where one used part of ScrapYard's store is in its life: put in, taken out, put in again
    /// after the next recovery. The steps have one order (<see cref="Rank"/>), so the later of
    /// two states is the true one whatever order the rows are read in, and a part is never in
    /// the store and in a ship at once.
    /// </summary>
    internal sealed class ScrapYardPart
    {
        /// <summary>How often the part was recovered, by ScrapYard's own count.</summary>
        internal int Times;

        /// <summary>How often it came back into the store without a new recovery (another mod
        /// that cancels a build puts its parts back).</summary>
        internal int Returned;

        /// <summary>True: taken by a launch or sold. False: in the store.</summary>
        internal bool Out;

        /// <summary>ScrapYard's own node of the part, as text; null for a taken part and for one
        /// just read from the mod (<see cref="Source"/>).</summary>
        internal string Node;

        /// <summary>The mod's live part, for the adapter to read <see cref="Node"/> from only
        /// when a row is written.</summary>
        internal object Source;

        internal static int Compare(ScrapYardPart a, ScrapYardPart b)
        {
            int c = a.Times.CompareTo(b.Times);
            if (c == 0) c = a.Returned.CompareTo(b.Returned);
            return c != 0 ? c : a.Out.CompareTo(b.Out);
        }

        internal bool IsAfter(ScrapYardPart other) => other == null || Compare(this, other) > 0;

        internal ScrapYardPart Taken() => new ScrapYardPart { Times = Times, Returned = Returned, Out = true };
    }

    /// <summary>The used parts by part id, and their row text. Pure.</summary>
    internal static class ScrapYardParts
    {
        private static readonly CultureInfo IC = CultureInfo.InvariantCulture;
        private const string Format = "parts 1";

        internal static Dictionary<uint, ScrapYardPart> Of(object state) => (Dictionary<uint, ScrapYardPart>)state;

        /// <summary>The later state of every part in either.</summary>
        internal static Dictionary<uint, ScrapYardPart> Merge(
            Dictionary<uint, ScrapYardPart> a, Dictionary<uint, ScrapYardPart> b)
        {
            var merged = a != null ? new Dictionary<uint, ScrapYardPart>(a) : new Dictionary<uint, ScrapYardPart>();
            if (b == null)
                return merged;
            foreach (KeyValuePair<uint, ScrapYardPart> kv in b)
            {
                ScrapYardPart have;
                if (!merged.TryGetValue(kv.Key, out have) || kv.Value.IsAfter(have))
                    merged[kv.Key] = kv.Value;
            }
            return merged;
        }

        /// <summary>The parts <paramref name="live"/> knows a later state of; null for none.</summary>
        internal static Dictionary<uint, ScrapYardPart> Diff(
            Dictionary<uint, ScrapYardPart> known, Dictionary<uint, ScrapYardPart> live)
        {
            Dictionary<uint, ScrapYardPart> diff = null;
            foreach (KeyValuePair<uint, ScrapYardPart> kv in live)
            {
                ScrapYardPart have = null;
                known?.TryGetValue(kv.Key, out have);
                if (!kv.Value.IsAfter(have))
                    continue;
                if (diff == null) diff = new Dictionary<uint, ScrapYardPart>();
                diff[kv.Key] = kv.Value;
            }
            return diff;
        }

        /// <summary>
        /// What the store shows now, over what it showed before: a part that is gone was taken,
        /// and one that is back with no new recovery was returned. <paramref name="present"/>
        /// holds the parts in the store by id, with <see cref="ScrapYardPart.Times"/> set.
        /// </summary>
        internal static Dictionary<uint, ScrapYardPart> Observe(
            Dictionary<uint, ScrapYardPart> before, Dictionary<uint, ScrapYardPart> present)
        {
            var now = new Dictionary<uint, ScrapYardPart>(before);
            foreach (KeyValuePair<uint, ScrapYardPart> kv in before)
                if (!kv.Value.Out && !present.ContainsKey(kv.Key))
                    now[kv.Key] = kv.Value.Taken();
            foreach (KeyValuePair<uint, ScrapYardPart> kv in present)
            {
                ScrapYardPart had;
                before.TryGetValue(kv.Key, out had);
                if (had != null && !had.Out && had.Times == kv.Value.Times)
                    continue;
                bool returned = had != null && kv.Value.Times <= had.Times;
                now[kv.Key] = new ScrapYardPart
                {
                    Times = returned ? had.Times : kv.Value.Times,
                    Returned = returned ? had.Returned + 1 : 0,
                    Source = kv.Value.Source,
                    Node = kv.Value.Node
                };
            }
            return now;
        }

        internal static string Encode(Dictionary<uint, ScrapYardPart> parts)
        {
            var ids = new List<uint>(parts.Keys);
            ids.Sort();
            var text = new StringBuilder(Format).Append('\n');
            for (int i = 0; i < ids.Count; i++)
            {
                ScrapYardPart p = parts[ids[i]];
                text.Append(p.Out ? '-' : '+').Append(ids[i].ToString(IC)).Append(' ')
                    .Append(p.Times.ToString(IC)).Append(' ').Append(p.Returned.ToString(IC)).Append('\n');
                if (p.Out || string.IsNullOrEmpty(p.Node))
                    continue;
                // A tab marks the node's own lines, so none is read as the next part's.
                foreach (string line in p.Node.Split('\n'))
                    if (line.Trim().Length > 0)
                        text.Append('\t').Append(line.TrimEnd('\r')).Append('\n');
            }
            return ModProgressRows.PackBytes(Encoding.UTF8.GetBytes(text.ToString()));
        }

        internal static bool TryDecode(string packed, out Dictionary<uint, ScrapYardPart> parts)
        {
            parts = null;
            byte[] bytes;
            if (!ModProgressRows.TryUnpackBytes(packed, out bytes))
                return false;
            string[] lines = Encoding.UTF8.GetString(bytes).Split('\n');
            if (lines[0] != Format)
                return false;
            var read = new Dictionary<uint, ScrapYardPart>();
            StringBuilder node = null;
            ScrapYardPart part = null;
            for (int i = 1; i < lines.Length; i++)
            {
                string line = lines[i];
                if (line.Length == 0)
                    continue;
                if (line[0] == '\t')
                {
                    if (part == null || part.Out)
                        return false;
                    node.Append(line, 1, line.Length - 1).Append('\n');
                    part.Node = node.ToString();
                    continue;
                }
                string[] words = line.Substring(1).Split(' ');
                uint id;
                int times, returned;
                if ((line[0] != '+' && line[0] != '-') || words.Length != 3
                    || !uint.TryParse(words[0], NumberStyles.None, IC, out id)
                    || !int.TryParse(words[1], NumberStyles.AllowLeadingSign, IC, out times)
                    || !int.TryParse(words[2], NumberStyles.None, IC, out returned))
                    return false;
                read[id] = part = new ScrapYardPart { Times = times, Returned = returned, Out = line[0] == '-' };
                node = new StringBuilder();
            }
            parts = read;
            return true;
        }
    }
}
