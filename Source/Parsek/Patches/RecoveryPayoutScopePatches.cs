using System;
using HarmonyLib;
using KSP.UI.Screens;

namespace Parsek.Patches
{
    /// <summary>
    /// Opens <see cref="RecoveryPayoutScope"/>'s payout scope around stock's recovery payout,
    /// <c>Funding.onVesselRecoveryProcessing</c> (private; KSP 1.12.5 decompiled: sums the
    /// parts' recovery value and calls <c>AddFunds(value, VesselRecovery)</c> once). A
    /// finalizer closes it even when stock throws.
    /// </summary>
    [HarmonyPatch(typeof(Funding), "onVesselRecoveryProcessing",
        typeof(ProtoVessel), typeof(MissionRecoveryDialog), typeof(float))]
    internal static class RecoveryPayoutScopePatch
    {
        static void Prefix(out bool __state)
        {
            RecoveryPayoutScope.EnterPayout();
            __state = true;
        }

        static Exception Finalizer(Exception __exception, bool __state)
        {
            if (__state)
                RecoveryPayoutScope.ExitPayout();
            return __exception;
        }
    }

    /// <summary>
    /// Opens <see cref="RecoveryPayoutScope"/>'s funds-effect scope around
    /// <c>Funding.OnCurrenciesModified</c> (private; KSP 1.12.5 decompiled: adds the query's
    /// funds effect delta and fires <c>OnFundsChanged</c> under the query's reason when it is
    /// nonzero). Outside a payout scope that event is a strategy effect, never a payout. Only a
    /// query with no funds input opens it (<see cref="RecoveryPayoutScope.OpensFundsEffectScope"/>):
    /// a funds-input query is an <c>AddFunds</c>, such as a mod paying its own recovery.
    /// </summary>
    [HarmonyPatch(typeof(Funding), "OnCurrenciesModified", typeof(CurrencyModifierQuery))]
    internal static class RecoveryFundsEffectScopePatch
    {
        static void Prefix(CurrencyModifierQuery query, out bool __state)
        {
            __state = query == null
                || RecoveryPayoutScope.OpensFundsEffectScope(query.GetInput(Currency.Funds));
            if (__state)
                RecoveryPayoutScope.EnterFundsEffect();
        }

        static Exception Finalizer(Exception __exception, bool __state)
        {
            if (__state)
                RecoveryPayoutScope.ExitFundsEffect();
            return __exception;
        }
    }

    /// <summary>
    /// Names the reputation stock pays for each kerbal of a recovered ship,
    /// <c>Reputation.onvesselRecoveryProcessing</c> (private; KSP 1.12.5 decompiled: one
    /// <c>AddReputation(GameVariables.reputationKerbalRecovery, VesselRecovery)</c> per kerbal
    /// aboard, and nothing else). The stock game's amount is 0, so no ledger channel reads it; a mod's
    /// CustomBarnKit settings can raise it (Strategia: 2.5). The <see cref="ModMoneyScope"/>
    /// files it at its own date under the ship, so a rewind keeps it and the same ship
    /// recovered again counts once.
    /// </summary>
    [HarmonyPatch(typeof(Reputation), "onvesselRecoveryProcessing",
        typeof(ProtoVessel), typeof(MissionRecoveryDialog), typeof(float))]
    internal static class RecoveryReputationScopePatch
    {
        /// <summary>What the player reads on the timeline.</summary>
        internal const string Reason = "Crew recovered";

        /// <summary>Pure: the ledger reason, or null (no scope) when stock pays nothing.</summary>
        internal static string ReasonFor(float perKerbal, Guid shipId)
        {
            return perKerbal == 0f ? null : ModMoneyScope.WithSubject(Reason, "ship " + shipId.ToString("N"));
        }

        static void Prefix(ProtoVessel __0, out int __state)
        {
            __state = -1;
            GameVariables settings = GameVariables.Instance;
            if (__0 == null || ReferenceEquals(settings, null))
                return;
            __state = ModMoneyScope.Open(ReasonFor(settings.reputationKerbalRecovery, __0.vesselID));
        }

        static Exception Finalizer(Exception __exception, int __state)
        {
            if (__state >= 0)
                ModMoneyScope.CloseTo(__state);
            return __exception;
        }
    }
}
