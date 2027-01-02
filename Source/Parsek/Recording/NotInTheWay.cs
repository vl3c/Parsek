using System;
using System.Collections.Generic;

namespace Parsek
{
    /// <summary>
    /// The real ships a place check leaves out while it runs: the ones about to be replaced by the tip that
    /// asks (<see cref="ChainTipStaleVessel.IsLeaving"/>), and the ones that stood beside a held ship in the
    /// world it was taken from and have not moved since. Every check of a place asks here.
    /// </summary>
    internal static class NotInTheWay
    {
        private static ICollection<uint> beside;

        internal static bool Has(uint pid)
            => (beside != null && beside.Contains(pid)) || ChainTipStaleVessel.IsLeaving(pid);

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
