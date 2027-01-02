using System;
using System.Collections.Generic;

namespace Parsek
{
    /// <summary>
    /// The real ships a place check leaves out while it runs: the ones about to be replaced by the tip that
    /// asks (<c>ChainTipStaleVessel</c>), and the ones that stood beside a held ship in the
    /// world it was taken from and have not moved since. Every check of a place asks here.
    /// </summary>
    internal static class NotInTheWay
    {
        private static ICollection<uint> beside;
        private static ICollection<uint> leaving;

        internal static bool Has(uint pid) => (beside != null && beside.Contains(pid)) || IsLeaving(pid);

        /// <summary>Is this live vessel about to make room for the tip that is being placed?</summary>
        internal static bool IsLeaving(uint pid) => leaving != null && leaving.Contains(pid);

        /// <summary>The vessels a chain tip is about to replace, until its replacement ends (null).</summary>
        internal static void SetLeaving(ICollection<uint> pids) => leaving = pids;

        /// <summary>Runs <paramref name="ask"/> with <paramref name="stoodBeside"/> left out. Only for the
        /// question about the ship's own place: at any other place they are obstacles.</summary>
        internal static T Without<T>(ICollection<uint> stoodBeside, Func<T> ask)
        {
            ICollection<uint> before = beside;
            beside = stoodBeside;
            try
            {
                return ask();
            }
            finally
            {
                beside = before;
            }
        }
    }
}
