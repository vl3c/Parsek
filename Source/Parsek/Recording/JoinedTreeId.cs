using System;

namespace Parsek
{
    /// <summary>
    /// The id of a flight: its tree's, or for a flight saved as several missions
    /// (<see cref="JoinedFlight"/>) the ids of its trees in flight order. String rules alone, so a pure
    /// rule can ask whether a recording belongs to a flight.
    /// </summary>
    internal static class JoinedTreeId
    {
        internal const char Separator = '+';

        internal static bool IsJoinedId(string treeId)
            => treeId != null && treeId.IndexOf(Separator) >= 0;

        /// <summary>The tree the flight's launch is in; a plain id is its own.</summary>
        internal static string FirstTreeId(string treeId)
            => IsJoinedId(treeId) ? treeId.Substring(0, treeId.IndexOf(Separator)) : treeId;

        /// <summary>The tree the flight ends in; a plain id is its own.</summary>
        internal static string LastTreeId(string treeId)
            => IsJoinedId(treeId) ? treeId.Substring(treeId.LastIndexOf(Separator) + 1) : treeId;

        /// <summary>The place of <paramref name="partId"/> among the trees <paramref name="treeId"/>
        /// names, -1 when it is none of them.</summary>
        internal static int PartIndex(string treeId, string partId)
        {
            if (string.IsNullOrEmpty(treeId) || string.IsNullOrEmpty(partId))
                return -1;
            if (!IsJoinedId(treeId))
                return string.Equals(treeId, partId, StringComparison.Ordinal) ? 0 : -1;
            // Asked per recording per frame: no string is made.
            for (int start = 0, index = 0; ; index++)
            {
                int end = treeId.IndexOf(Separator, start);
                int length = (end < 0 ? treeId.Length : end) - start;
                if (length == partId.Length && string.CompareOrdinal(treeId, start, partId, 0, length) == 0)
                    return index;
                if (end < 0)
                    return -1;
                start = end + 1;
            }
        }

        /// <summary>Whether a recording or dock of tree <paramref name="partId"/> belongs to the
        /// flight <paramref name="treeId"/>.</summary>
        internal static bool HasPart(string treeId, string partId) => PartIndex(treeId, partId) >= 0;
    }
}
