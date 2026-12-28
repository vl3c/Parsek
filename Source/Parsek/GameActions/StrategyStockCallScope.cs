namespace Parsek
{
    /// <summary>
    /// Open while stock runs <c>Strategy.Activate()</c> or <c>Strategy.Deactivate()</c>.
    /// Inside such a call stock's active set and the ledger disagree by design: <c>Activate()</c>
    /// sets the flag first, and the ledger row follows after the call. Strategia switches the
    /// replaced level off from inside the new level's <c>Activate()</c>, and that files a row and
    /// recalculates; a strategy patch then would switch the new level off as one the ledger does
    /// not have, stock would register its effects all the same, and the next patch would register
    /// them again (every price it changes changed twice). So <see cref="StrategyStatePatcher"/>
    /// writes nothing while the scope is open; the row of the outer call recalculates after it.
    /// </summary>
    internal static class StrategyStockCallScope
    {
        private static int depth;

        internal static bool IsOpen => depth > 0;

        /// <summary>Opens a scope; returns the depth to hand to <see cref="Restore"/>.</summary>
        internal static int Enter()
        {
            return depth++;
        }

        /// <summary>Back to the depth before <see cref="Enter"/>. Safe to call twice.</summary>
        internal static void Restore(int before)
        {
            depth = before;
        }

        internal static void ResetForTesting()
        {
            depth = 0;
        }
    }
}
