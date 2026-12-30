using System.Collections.Generic;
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
    /// <para>One call may pay for several things at once: MKS pays all colonies of a planet in one
    /// sum. The scope then names its <see cref="Payer"/>s, and each gets a row of its own
    /// (<c>LiveOnlyIncome.AddChangeRows</c>).</para>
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

        // Starts the part id that ends a vessel's reason (BuildVesselReason).
        private const string KeyStart = " #part";

        /// <summary>One of the things a scope's money is for, and what the mod owes it.</summary>
        internal struct Payer
        {
            /// <summary>Its subject in the reason (<see cref="WithSubject"/>); null for none.</summary>
            internal string Subject;
            /// <summary>The launch id of a part of the ship that earned it, 0 when no ship did.</summary>
            internal uint PartId;
            /// <summary>The UT the mod earned it by; NaN when it is earned at the payment.</summary>
            internal double EarnedUT;
            internal double Funds, Science, Reputation;
        }

        private const int MaxDepth = 8;
        private static readonly string[] reasons = new string[MaxDepth];
        private static readonly bool[] takesCheats = new bool[MaxDepth];
        private static readonly bool[] costsOnly = new bool[MaxDepth];
        private static readonly IList<Payer>[] payers = new IList<Payer>[MaxDepth];
        private static int depth;

        /// <summary>The innermost open scope's reason, or null when none is open.</summary>
        internal static string CurrentReason => depth > 0 ? reasons[depth - 1] : null;

        /// <summary>What the innermost open scope pays for, or null when it names nothing.</summary>
        internal static IList<Payer> CurrentPayers => depth > 0 ? payers[depth - 1] : null;

        /// <summary>
        /// The scope's reason for a change under <paramref name="stockReason"/>, or null when it is
        /// not the mod's. A change under stock's <c>Cheating</c> reason is the mod's only when the
        /// scope was opened for it: Kerbal Konstructs charges for a launch site that way. A change
        /// that is no loss (<paramref name="delta"/>) is not the mod's in a scope opened for
        /// costs alone.
        /// </summary>
        internal static string ReasonFor(TransactionReasons stockReason, double delta)
        {
            if (depth == 0 || (costsOnly[depth - 1] && !(delta < 0.0)))
                return null;
            return stockReason != TransactionReasons.Cheating || takesCheats[depth - 1]
                ? reasons[depth - 1]
                : null;
        }

        /// <summary>
        /// Pure: <see cref="BuildReason"/> for a payment that belongs to one vessel, told apart from
        /// another vessel's of the same name by its root part's id
        /// (<c>RecoveryDispatchScope.ReadRootFlightId</c>), so two recoveries never count as one. The
        /// vessel's own id would not do: a ship that splits off again in a Re-Fly gets a new one,
        /// and its second payment would count beside the first. 0 (unknown) adds nothing.
        /// </summary>
        internal static string BuildVesselReason(string mod, string subject, uint rootFlightId)
        {
            return BuildReason(mod, subject, false) + (rootFlightId == 0u
                ? "" : KeyStart + rootFlightId.ToString(CultureInfo.InvariantCulture));
        }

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

        /// <summary>Pure: a filed reason as the player reads it, without its subject or part id.</summary>
        internal static string DisplayReason(string reason)
        {
            if (string.IsNullOrEmpty(reason))
                return reason;
            int key = reason.LastIndexOf(KeyStart, System.StringComparison.Ordinal);
            if (key > 0 && uint.TryParse(reason.Substring(key + KeyStart.Length), NumberStyles.None,
                    CultureInfo.InvariantCulture, out _))
                return reason.Substring(0, key);
            if (!reason.EndsWith(SubjectClose, System.StringComparison.Ordinal))
                return reason;
            int open = reason.IndexOf(SubjectOpen, System.StringComparison.Ordinal);
            return open > 0 ? reason.Substring(0, open) : reason;
        }

        /// <summary>
        /// Opens a scope and returns the depth to hand back to <see cref="CloseTo"/>. A null or
        /// empty reason, or a nesting deeper than any mod method makes, opens nothing.
        /// <paramref name="takesCheatReason"/>: the mod books this money under stock's
        /// <c>Cheating</c> reason (<see cref="ReasonFor"/>). <paramref name="costsAlone"/>: what the
        /// mod pays here is stock's own kind of money and keeps its stock channel (Mission
        /// Controller 3 pays for a recovered stage as a vessel recovery). <paramref name="paidFor"/>:
        /// what the money is for, when the reason alone does not say (<see cref="Payer"/>).
        /// </summary>
        internal static int Open(string reason, bool takesCheatReason = false, bool costsAlone = false,
            IList<Payer> paidFor = null)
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
            takesCheats[depth] = takesCheatReason;
            costsOnly[depth] = costsAlone;
            payers[depth] = paidFor;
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
            {
                reasons[--depth] = null;
                payers[depth] = null;
            }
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
