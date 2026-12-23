using System;
using System.Collections.Generic;

namespace Parsek
{
    /// <summary>
    /// The part sets a race can count beside the base game's parts, which always count (design 7.2).
    /// The race file and the race mark name them by these tokens.
    /// </summary>
    internal static class RacePartSets
    {
        internal const string MakingHistory = "making-history";
        internal const string BreakingGround = "breaking-ground";
        internal const string RestockPlus = "restock-plus";

        /// <summary>Every set this build knows, in the order files list them.</summary>
        internal static readonly string[] All = { MakingHistory, BreakingGround, RestockPlus };

        /// <summary>The sets among <paramref name="wanted"/> in <see cref="All"/>'s order, once each; false when one is not known.</summary>
        internal static bool TryOrder(ICollection<string> wanted, out string[] sets)
        {
            foreach (string set in wanted)
            {
                if (Array.IndexOf(All, set) < 0)
                {
                    sets = null;
                    return false;
                }
            }
            sets = Array.FindAll(All, wanted.Contains);
            return true;
        }
    }
}
