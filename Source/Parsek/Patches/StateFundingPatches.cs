using System.Collections.Generic;
using System.Reflection;
using HarmonyLib;

namespace Parsek.Patches
{
    /// <summary>
    /// Names the budget period of a State Funding review. <c>ReviewManager.CompleteReview</c> closes
    /// the review with <c>Review.touch</c>, which sets its <c>year</c> (the number of the budget
    /// period), and pays right after, so the scope <see cref="PayingModMoneyScopePatch"/> opened is
    /// refined here: another period is another payment. The review counts the ships of the game, and
    /// no replayed one can be among them: the mod runs at the Space Center only, where a replay has
    /// no map vessel (<see cref="GhostMapPresence"/>: flight and Tracking Station).
    /// </summary>
    [HarmonyPatch]
    internal static class StateFundingReviewPeriodPatch
    {
        internal const string TypeName = "StateFunding.Review";
        internal const string TouchMethod = "touch";
        internal const string PeriodField = "year";

        static bool Prepare()
        {
            return PayingMods.Prepare(nameof(StateFundingReviewPeriodPatch), PayingMods.StateFundingMod,
                PayingMods.StateFundingAssemblies);
        }

        static IEnumerable<MethodBase> TargetMethods()
        {
            return PayingMods.Resolve(TypeName, new[] { TouchMethod },
                "the reviews of two periods count as one running total");
        }

        static void Postfix(object __instance)
        {
            NamePeriod(__instance);
        }

        /// <summary>Opens the period's scope inside an open review; a review that is only looked at
        /// opens nothing. <see cref="PayingMods.Close"/> of the review closes both.</summary>
        internal static void NamePeriod(object review)
        {
            if (ModMoneyScope.CurrentReason != PayingMods.ReviewReason(null))
                return;
            object period = PayingMods.ReadMember(review, PeriodField);
            if (!(period is int))
            {
                ParsekLog.Warn(PayingMods.Tag, "State Funding's review has no period number - its money is filed without one");
                return;
            }
            ModMoneyScope.Open(PayingMods.ReviewReason(period));
        }
    }
}
