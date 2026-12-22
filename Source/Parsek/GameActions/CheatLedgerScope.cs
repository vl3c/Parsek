using System.Globalization;

namespace Parsek
{
    /// <summary>
    /// The scope of a cheat that runs a normal stock award path: a contract the debug menu
    /// completes (Alt+F12 Contracts, <c>Contracts.Contract.Complete()</c> called from
    /// <c>ScreenContractExistingItem.OnLeftButtonClicked</c> or the legacy
    /// <c>DebugToolbar.ContractsActive</c>; <c>ContractDebugCompletePatch</c>).
    /// Every untagged ledger row filed while the scope is open (the contract's
    /// <c>ContractComplete</c> row with its rewards, any strategy leg its payment drives) is
    /// stamped live-only under <c>Cheating</c> (<see cref="GameAction.IncomeReason"/>). Owner
    /// ruling 2026-12-11: a Rewind, Warp back, Re-Fly start or Discard Re-fly to before it keeps
    /// the rows, completion and legs together (<c>LiveOnlyIncome.ShouldDropOnLoad</c> reads the
    /// reason only), and the walk re-applies them when the clock reaches them: the loaded save's
    /// Active contract stays Active until then and is filed Completed at that moment, once.
    /// Loading a save made before the click (a quickload, the Load Game menu) or reverting the
    /// flight it was made in undoes it; a save written after it, or a revert target that already
    /// held it, keeps it. The patch opens the
    /// recorder's clock-cause scope with it, so a completion made in flight is filed untagged
    /// at once and never joins the live recording's committed rows. This type names no ledger
    /// or recorder type, so the ledger doors can read it without a cycle.
    /// </summary>
    internal static class CheatLedgerScope
    {
        internal const string Tag = "CheatLedgerScope";

        /// <summary>The live-only reason a stamped row carries (stock's <c>Cheating</c> name,
        /// the same text as <c>LiveOnlyIncome.CheatReason</c>).</summary>
        internal static readonly string Reason = TransactionReasons.Cheating.ToString();

        private static int depth;
        private static string what;

        /// <summary>True while a cheat's stock award path runs.</summary>
        internal static bool Active => depth > 0;

        internal static void Enter(string description)
        {
            depth++;
            what = description;
            ParsekLog.Info(Tag, "Opened: " + (description ?? "(cheat)") +
                " - every untagged row filed inside it is live-only (reason=" + Reason + ")");
        }

        internal static void Exit(string description)
        {
            if (depth > 0)
                depth--;
            if (depth == 0)
                what = null;
            ParsekLog.Verbose(Tag, "Closed: " + (description ?? "(cheat)") +
                " depth=" + depth.ToString(CultureInfo.InvariantCulture));
        }

        /// <summary>
        /// Pure: a row filed inside an open scope is stamped when it is untagged and carries no
        /// live-only reason yet.
        /// </summary>
        internal static bool ShouldStamp(bool active, GameAction action)
        {
            return active && action != null
                && string.IsNullOrEmpty(action.IncomeReason)
                && string.IsNullOrEmpty(action.RecordingId);
        }

        /// <summary>
        /// Called by the ledger doors before a row reaches the ledger: stamps it live-only under
        /// <c>Cheating</c> while the scope is open. Returns true when it stamped.
        /// </summary>
        internal static bool StampIfActive(GameAction action, string door)
        {
            if (!ShouldStamp(Active, action))
                return false;
            action.IncomeReason = Reason;
            ParsekLog.Info(Tag,
                $"Stamped {action.Type} live-only (reason={action.IncomeReason}) at {door ?? "(door)"} " +
                $"inside '{what ?? "(cheat)"}' ut={action.UT.ToString("R", CultureInfo.InvariantCulture)}: " +
                "re-applied after a rewind to before it, undone by loading a save made before it or reverting its flight");
            return true;
        }

        internal static void ResetForTesting()
        {
            depth = 0;
            what = null;
        }
    }
}
