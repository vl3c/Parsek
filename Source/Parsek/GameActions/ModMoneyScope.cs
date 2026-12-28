using System.Globalization;

namespace Parsek
{
    /// <summary>
    /// Names the money a supported mod moves (todo RESEARCHBODIES-SUPPORT). Some mods pay and
    /// charge under a stock reason that says nothing about them: ResearchBodies pays its science
    /// under <c>None</c> and takes its research bills under <c>Progression</c>. The ledger cannot
    /// file either by its reason, so a Harmony prefix opens this scope around the mod's own
    /// method and the recorder files every currency query inside it as live-only rows under the
    /// scope's reason (<c>LiveOnlyIncome.CaptureModQuery</c>), and every reputation change at the
    /// amount stock applied (<c>LiveOnlyIncome.CaptureModReputation</c>).
    ///
    /// <para>The reason names the mod and what the money is for ("ResearchBodies: Duna"), so a
    /// repeat after a rewind meets the row it repeats: income and costs are each counted once
    /// per reason (<c>LiveOnlyIncome.DecideAbsorb</c>). A refund carries the same
    /// reason with <see cref="RefundSuffix"/> and ends what the reason has cost so far.</para>
    ///
    /// <para>Scopes nest (the mod's plan method calls its research method); the innermost names
    /// the change. This type names no ledger or recorder type.</para>
    /// </summary>
    internal static class ModMoneyScope
    {
        internal const string Tag = "ModMoney";

        /// <summary>Ends the reason of a refund of earlier costs under the same reason.</summary>
        internal const string RefundSuffix = " (refund)";

        // Between a reason and its subject: what the money was for, when only the ledger needs it.
        private const string SubjectOpen = " [";
        private const string SubjectClose = "]";

        private const int MaxDepth = 8;
        private static readonly string[] reasons = new string[MaxDepth];
        private static int depth;

        /// <summary>The innermost open scope's reason, or null when none is open.</summary>
        internal static string CurrentReason => depth > 0 ? reasons[depth - 1] : null;

        /// <summary>Pure: the live-only reason of <paramref name="mod"/>'s money for
        /// <paramref name="subject"/>.</summary>
        internal static string BuildReason(string mod, string subject, bool refund)
        {
            return mod + ": " + subject + (refund ? RefundSuffix : "");
        }

        /// <summary>Pure: <paramref name="reason"/> with the subject that keeps two payments
        /// apart (a ship's id, a biome). The player is shown the reason without it
        /// (<see cref="DisplayReason"/>). An empty subject changes nothing.</summary>
        internal static string WithSubject(string reason, string subject)
        {
            return string.IsNullOrEmpty(reason) || string.IsNullOrEmpty(subject)
                ? reason : reason + SubjectOpen + subject + SubjectClose;
        }

        /// <summary>Pure: a filed reason as the player reads it, without its subject.</summary>
        internal static string DisplayReason(string reason)
        {
            if (reason == null || !reason.EndsWith(SubjectClose, System.StringComparison.Ordinal))
                return reason;
            int open = reason.IndexOf(SubjectOpen, System.StringComparison.Ordinal);
            return open > 0 ? reason.Substring(0, open) : reason;
        }

        /// <summary>
        /// Opens a scope and returns the depth to hand back to <see cref="CloseTo"/>. A null or
        /// empty reason, or a nesting deeper than any mod method makes, opens nothing.
        /// </summary>
        internal static int Open(string reason)
        {
            int before = depth;
            if (string.IsNullOrEmpty(reason))
                return before;
            if (depth >= MaxDepth)
            {
                ParsekLog.WarnRateLimited(Tag, "depth", "Scope '" + reason + "' not opened: "
                    + depth.ToString(CultureInfo.InvariantCulture) + " scopes are already open");
                return before;
            }
            reasons[depth++] = reason;
            return before;
        }

        /// <summary>Closes every scope opened since <see cref="Open"/> returned
        /// <paramref name="before"/>, also after the mod's method threw.</summary>
        internal static void CloseTo(int before)
        {
            if (before < 0)
                before = 0;
            while (depth > before)
                reasons[--depth] = null;
        }

        /// <summary>Pure: a refund reason, and the cost reason it refunds.</summary>
        internal static bool IsRefundReason(string reason, out string costReason)
        {
            costReason = null;
            if (string.IsNullOrEmpty(reason)
                || !reason.EndsWith(RefundSuffix, System.StringComparison.Ordinal))
                return false;
            costReason = reason.Substring(0, reason.Length - RefundSuffix.Length);
            return costReason.Length > 0;
        }

        internal static void ResetForTesting()
        {
            CloseTo(0);
        }
    }
}
