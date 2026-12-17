using System;
using System.Collections.Generic;

namespace Parsek
{
    /// <summary>
    /// The linked old tip of split rule version 4 (docs/dev/design-split-rule-v4.md 5.4): a
    /// version-4 recording that has a chain successor (a later piece of its <c>ChainId</c> and
    /// branch). Its kept terminal fields are commit evidence, not an ending, so a reader that
    /// takes "has terminal fields" for "is the chain's last piece" reads it as a chain middle
    /// instead (design "5.4 reader audit"). A version 1 to 3 recording is never one, so those
    /// readers stay as they are for it. Pure over the rows and naming no type beyond
    /// <see cref="Recording"/>, so the pure ending deciders (predicted crash, touchdown, recovery)
    /// can ask it without taking a dependency on the split rule judgment.
    /// </summary>
    internal static class LinkedOldTip
    {
        /// <summary>The split rule version whose append leaves an old tip (the value of
        /// <c>SplitRuleV4.Version</c>, which is defined from it).</summary>
        internal const int SplitRuleVersion = 4;

        internal static bool Is(Recording rec, IEnumerable<Recording> rows)
        {
            if (rec == null || rec.SplitRuleVersion != SplitRuleVersion || string.IsNullOrEmpty(rec.ChainId)
                || rows == null)
                return false;
            foreach (Recording o in rows)
                if (IsLaterPiece(rec, o))
                    return true;
            return false;
        }

        /// <summary>The list form, walked by index: the flight flags pass asks it for every committed
        /// recording every frame, and enumerating the interface allocates.</summary>
        internal static bool Is(Recording rec, IReadOnlyList<Recording> rows)
        {
            if (rec == null || rec.SplitRuleVersion != SplitRuleVersion || string.IsNullOrEmpty(rec.ChainId)
                || rows == null)
                return false;
            for (int i = 0; i < rows.Count; i++)
                if (IsLaterPiece(rec, rows[i]))
                    return true;
            return false;
        }

        private static bool IsLaterPiece(Recording rec, Recording other)
        {
            return other != null && other != rec
                && string.Equals(other.ChainId, rec.ChainId, StringComparison.Ordinal)
                && other.ChainBranch == rec.ChainBranch && other.ChainIndex > rec.ChainIndex;
        }
    }
}
