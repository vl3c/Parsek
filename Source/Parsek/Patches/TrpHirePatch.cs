using System;
using System.Collections.Generic;
using System.Globalization;
using System.Reflection;
using HarmonyLib;

namespace Parsek.Patches
{
    /// <summary>
    /// The Hire button of the mod TRP-Hire (todo CREW-MODS-SKIP-THE-KERBAL-RULES), which replaces the
    /// applicant list of the Astronaut Complex. <c>CustomAstronautComplexUI.kHire</c> takes one price
    /// for up to 20 kerbals under <c>CrewRecruited</c> and makes them with <c>GetNewKerbal</c>, so
    /// stock's <c>HireApplicant</c>, and with it the hire row and the check for reserved money, never
    /// runs. Shape read from version 0.6.11.1.
    ///
    /// <para>The price becomes one cost row under the mod's name (<see cref="ModMoneyScope"/>); each
    /// kerbal gets a hire row without a price from <see cref="CrewModScopePatch"/>, so that he is there
    /// again after a rewind. Two hires never count as one: the reason carries the moment.</para>
    /// </summary>
    [HarmonyPatch]
    internal static class TrpHirePatch
    {
        private const string CostMethod = "costMath";

        static bool Prepare() => CrewModCompat.IsTrpHireLoaded;

        static IEnumerable<MethodBase> TargetMethods() => CrewModCompat.ResolveLoaded(CrewModCompat.TrpHire,
            "its price has no name on the timeline, and it can spend reserved money", CrewModCompat.TrpHireScopes);

        [HarmonyPriority(Priority.First)]
        static bool Prefix(object __instance, out int __state)
        {
            __state = -1;
            if (ParsekGameModeGate.CheckInert("TrpHirePatch.Prefix")) return true; // S9 game-mode gate
            if (Funding.Instance != null
                && ClickReservationGate.TryRefusePurchase(StockPool.Funds, CostOf(__instance), "kerbal hire", "Cannot hire"))
            {
                ParsekLog.Info(CrewModCompat.Tag, "Blocked a hire by " + CrewModCompat.TrpHire + ": reserved for later costs");
                return false;
            }
            __state = ModMoneyScope.Open(BuildReason(Planetarium.GetUniversalTime()));
            return true;
        }

        static void Finalizer(int __state)
        {
            if (__state >= 0) ModMoneyScope.CloseTo(__state);
        }

        /// <summary>Pure: the reason the price of the hire at <paramref name="ut"/> is filed under.</summary>
        internal static string BuildReason(double ut)
        {
            return ModMoneyScope.WithSubject(ModMoneyScope.BuildReason(CrewModCompat.TrpHire, "hiring", false),
                ut.ToString("R", CultureInfo.InvariantCulture));
        }

        /// <summary>The price the mod is about to take, from its own calculation; 0 when it is not
        /// there (the hire goes ahead unchecked, as without Parsek).</summary>
        internal static double CostOf(object screen)
        {
            MethodInfo cost = AccessTools.DeclaredMethod(screen.GetType(), CostMethod, new Type[0]);
            if (cost != null && cost.ReturnType == typeof(int)) return (int)cost.Invoke(screen, null);
            ParsekLog.Warn(CrewModCompat.Tag, CrewModCompat.TrpHire + " has another shape than the version read, not found: "
                + CrewModCompat.TrpHireTypeName + "." + CostMethod + " - it can spend reserved money");
            return 0.0;
        }
    }
}
