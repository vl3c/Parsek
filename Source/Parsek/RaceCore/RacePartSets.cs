using System;
using System.Collections.Generic;

namespace Parsek
{
    /// <summary>
    /// Which parts count in a race (design 7.2). Since 2026-12-30 every part does (owner), and a new race says so with
    /// <see cref="AllParts"/>. A race made before names the sets its creator ticked beside the base game's parts, and keeps
    /// that rule. The race file and the race mark hold these tokens.
    /// </summary>
    internal static class RacePartSets
    {
        internal const string MakingHistory = "making-history";
        internal const string BreakingGround = "breaking-ground";
        internal const string RestockPlus = "restock-plus";

        /// <summary>In a race that has it, it stands alone. A build from before it refuses the race as one of a newer build.</summary>
        internal const string AllParts = "all-parts";

        /// <summary>What a race made now names.</summary>
        internal static readonly string[] OfNewRace = { AllParts };

        internal static bool CountsAll(ICollection<string> partSets) => partSets.Contains(AllParts);

        /// <summary>The sets that count and are not <paramref name="installed"/>; none where all parts count.</summary>
        internal static string[] Missing(string[] counted, string[] installed)
        {
            return CountsAll(counted) ? new string[0] : Array.FindAll(counted, set => Array.IndexOf(installed, set) < 0);
        }

        /// <summary>The sets a table can hold parts of, in the order files list them.</summary>
        internal static readonly string[] All = { MakingHistory, BreakingGround, RestockPlus };

        /// <summary>
        /// <see cref="AllParts"/> alone where it is among <paramref name="wanted"/>, else the sets there in <see cref="All"/>'s
        /// order, once each; false when one is not known.
        /// </summary>
        internal static bool TryOrder(ICollection<string> wanted, out string[] sets)
        {
            foreach (string set in wanted)
            {
                if (set != AllParts && Array.IndexOf(All, set) < 0)
                {
                    sets = null;
                    return false;
                }
            }
            sets = CountsAll(wanted) ? OfNewRace : Array.FindAll(All, wanted.Contains);
            return true;
        }
    }
}
