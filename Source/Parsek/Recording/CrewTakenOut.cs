using System;
using System.Collections.Generic;

namespace Parsek
{
    /// <summary>
    /// One kerbal who was taken out of a recorded ship alive and put nowhere else: a crew mod sent
    /// him back to the Astronaut Complex. Never changed once it is in a list. Saved as a KERBAL child
    /// of the optional CREW_TAKEN_OUT node of the recording metadata (<see cref="CrewTakenOutCodec"/>).
    /// </summary>
    internal sealed class CrewTakenOut
    {
        internal double UT;
        /// <summary>The kerbal as the crew end states name him: a stand-in is written as the kerbal
        /// whose place it held.</summary>
        internal string Kerbal;
        /// <summary>The stand-in's own name; null when the kerbal sat there himself.</summary>
        internal string StandIn;
        /// <summary>A KERBAL node this build cannot read, written back unchanged; nobody reads it.</summary>
        internal ConfigNode Raw;

        internal bool IsRaw => Raw != null;

        /// <summary>The name he has on the roster.</summary>
        internal string RosterName => StandIn ?? Kerbal;

        internal CrewTakenOut At(double ut) =>
            new CrewTakenOut { UT = ut, Kerbal = Kerbal, StandIn = StandIn, Raw = Raw };
    }

    /// <summary>
    /// Pure operations on <see cref="Recording.CrewTakenOutAlive"/>, in UT order with one entry per
    /// kerbal; a null list means none. An entry holds until the end of the recording: a kerbal who
    /// comes back aboard is taken off the list (<see cref="Remove"/>).
    /// </summary>
    internal static class CrewTakenOutList
    {
        /// <summary>The place of <paramref name="kerbal"/>'s entry, by either of his names; -1 for none.</summary>
        internal static int IndexOf(List<CrewTakenOut> list, string kerbal)
        {
            if (string.IsNullOrEmpty(kerbal)) return -1;
            for (int i = 0; i < (list?.Count ?? 0); i++)
                if (list[i] != null && !list[i].IsRaw
                    && (string.Equals(list[i].Kerbal, kerbal, StringComparison.Ordinal)
                        || string.Equals(list[i].StandIn, kerbal, StringComparison.Ordinal)))
                    return i;
            return -1;
        }

        internal static bool Contains(List<CrewTakenOut> list, string kerbal) => IndexOf(list, kerbal) >= 0;

        /// <summary>Adds an entry unless the kerbal has one already.</summary>
        internal static bool Add(ref List<CrewTakenOut> list, CrewTakenOut entry)
        {
            if (entry == null || (!entry.IsRaw && Contains(list, entry.Kerbal))) return false;
            if (list == null) list = new List<CrewTakenOut>();
            int at = list.Count;
            while (at > 0 && list[at - 1].UT > entry.UT) at--;
            list.Insert(at, entry);
            return true;
        }

        /// <summary>Drops the entry of a kerbal who is aboard again.</summary>
        internal static bool Remove(ref List<CrewTakenOut> list, string kerbal)
        {
            int at = IndexOf(list, kerbal);
            if (at < 0) return false;
            list.RemoveAt(at);
            if (list.Count == 0) list = null;
            return true;
        }

        /// <summary>A copy of the list; its entries never change, so they are shared. Null for none.</summary>
        internal static List<CrewTakenOut> Copy(List<CrewTakenOut> source)
        {
            return source != null && source.Count > 0 ? new List<CrewTakenOut>(source) : null;
        }

        /// <summary>
        /// Split carry: the entries from <paramref name="splitUT"/> on go to the returned list. The
        /// later half also repeats the earlier ones, at the cut: its start crew is copied from the
        /// whole recording and still names the kerbals who were out by then.
        /// </summary>
        internal static List<CrewTakenOut> SplitAtUT(ref List<CrewTakenOut> first, double splitUT)
        {
            List<CrewTakenOut> kept = null, moved = null;
            for (int i = 0; i < (first?.Count ?? 0); i++)
            {
                CrewTakenOut entry = first[i];
                if (entry == null) continue;
                if (entry.UT >= splitUT)
                {
                    (moved ?? (moved = new List<CrewTakenOut>())).Add(entry);
                    continue;
                }
                (kept ?? (kept = new List<CrewTakenOut>())).Add(entry);
                if (!entry.IsRaw)
                    (moved ?? (moved = new List<CrewTakenOut>())).Add(entry.At(splitUT));
            }
            first = kept;
            return moved;
        }

        /// <summary>Merge carry: both lists in UT order; the earlier row's entry stands for a kerbal
        /// in both.</summary>
        internal static List<CrewTakenOut> Concat(List<CrewTakenOut> target, List<CrewTakenOut> absorbed)
        {
            List<CrewTakenOut> merged = null;
            for (int i = 0; i < (target?.Count ?? 0); i++) Add(ref merged, target[i]);
            for (int i = 0; i < (absorbed?.Count ?? 0); i++) Add(ref merged, absorbed[i]);
            return merged;
        }

        /// <summary>Drops every entry later than <paramref name="cutoffUT"/>: the clock went back, so
        /// the kerbal is aboard again.</summary>
        internal static bool TrimPastUT(List<CrewTakenOut> list, double cutoffUT)
        {
            return list != null && !double.IsNaN(cutoffUT) && list.RemoveAll(e => e == null || e.UT > cutoffUT) > 0;
        }

        /// <summary>Moves every entry later than <paramref name="endUT"/> onto it: the recording lost
        /// a quiet tail, but what happened to the kerbal stands.</summary>
        internal static void ClampPastUT(List<CrewTakenOut> list, double endUT)
        {
            if (list == null || double.IsNaN(endUT)) return;
            for (int i = 0; i < list.Count; i++)
                if (list[i] != null && list[i].UT > endUT)
                    list[i] = list[i].At(endUT);
        }
    }
}
