using System;
using System.Reflection;
using Contracts;
using HarmonyLib;

namespace Parsek.Patches
{
    /// <summary>
    /// The conversion-cause scopes (design 3.15 step 7): a prefix opens a
    /// <see cref="ConversionCauseScope"/> naming the award stock is about to pay, and a
    /// finalizer closes it even when stock throws. A strategy conversion leg captured inside
    /// stock's currency-modifier query while one is open (and for a reason that award pays
    /// with) names that award as its cause, so the replay scales the leg by the award's
    /// counted share. KSP 1.12.5, decompiled: each award method below calls
    /// <c>Funding.AddFunds</c> / <c>ResearchAndDevelopment.AddScience</c> /
    /// <c>Reputation.AddReputation</c> itself with the reason listed, and each of those runs
    /// one <c>CurrencyModifierQuery</c> that fires <c>OnCurrencyModified</c> inside the call.
    /// A contract's advance (<c>AwardAdvance</c>) has no scope: an accept row is always
    /// counted, so its legs have nothing to follow. A part or part upgrade purchase is scoped
    /// around stock's own charge (<c>Funding.onPartPurchased</c> / <c>onUpgradePurchased</c>,
    /// reason <c>RnDPartPurchase</c>), so a strategy discount on it follows the purchase row;
    /// a facility upgrade is scoped around <c>SpaceCenterBuilding.UpgradeFacility</c> (reason
    /// <c>StructureConstruction</c>), so its leg follows the upgrade row; a facility repair's
    /// legs are split per building by the recorder door from the repair scope
    /// (<c>StrategyConversionCapture.SplitRepairLegs</c>), not from a scope here.
    /// </summary>
    internal static class ConversionCauseScopePatchSupport
    {
        internal const string Tag = "ConversionCause";

        /// <summary>Opens a scope unless Parsek is inert in this game mode; returns its token (0: none).</summary>
        internal static int Open(string gateName, GameActionType type, string key, params string[] reasons)
        {
            if (ParsekGameModeGate.CheckInert(gateName))
                return 0;
            try
            {
                return ConversionCauseScope.Open(type, key, reasons);
            }
            catch (Exception ex)
            {
                ParsekLog.Warn(Tag, $"{gateName}: opening the conversion cause scope threw: {ex.Message}");
                return 0;
            }
        }

        internal static Exception Close(Exception exception, int token)
        {
            if (token > 0)
                ConversionCauseScope.Close(token);
            return exception;
        }
    }

    /// <summary>A milestone's reward: <c>ProgressNode.AwardProgress</c>, reason <c>Progression</c>.</summary>
    [HarmonyPatch(typeof(ProgressNode), "AwardProgress",
        typeof(string), typeof(float), typeof(float), typeof(float), typeof(CelestialBody))]
    internal static class MilestoneConversionCauseScopePatch
    {
        static void Prefix(ProgressNode __instance, out int __state)
        {
            string key = null;
            try { key = __instance != null ? GameStateRecorder.QualifyMilestoneId(__instance) : null; }
            catch (Exception) { key = null; }
            __state = ConversionCauseScopePatchSupport.Open("MilestoneConversionCauseScopePatch.Prefix",
                GameActionType.MilestoneAchievement, key, TransactionReasons.Progression.ToString());
        }

        static Exception Finalizer(Exception __exception, int __state)
        {
            return ConversionCauseScopePatchSupport.Close(__exception, __state);
        }
    }

    /// <summary>A contract's completion reward: <c>Contract.AwardCompletion</c>, reason <c>ContractReward</c>.</summary>
    [HarmonyPatch]
    internal static class ContractCompleteConversionCauseScopePatch
    {
        static MethodBase TargetMethod() => ConversionCauseScopeTargets.Contract("AwardCompletion");

        static void Prefix(Contract __instance, out int __state)
        {
            __state = ConversionCauseScopePatchSupport.Open("ContractCompleteConversionCauseScopePatch.Prefix",
                GameActionType.ContractComplete, ConversionCauseScopeTargets.GuidOf(__instance),
                TransactionReasons.ContractReward.ToString());
        }

        static Exception Finalizer(Exception __exception, int __state)
        {
            return ConversionCauseScopePatchSupport.Close(__exception, __state);
        }
    }

    /// <summary>A contract's failure penalty: <c>Contract.PenalizeFailure</c>, reason <c>ContractPenalty</c>.</summary>
    [HarmonyPatch]
    internal static class ContractFailConversionCauseScopePatch
    {
        static MethodBase TargetMethod() => ConversionCauseScopeTargets.Contract("PenalizeFailure");

        static void Prefix(Contract __instance, out int __state)
        {
            __state = ConversionCauseScopePatchSupport.Open("ContractFailConversionCauseScopePatch.Prefix",
                GameActionType.ContractFail, ConversionCauseScopeTargets.GuidOf(__instance),
                TransactionReasons.ContractPenalty.ToString());
        }

        static Exception Finalizer(Exception __exception, int __state)
        {
            return ConversionCauseScopePatchSupport.Close(__exception, __state);
        }
    }

    /// <summary>A contract's cancellation penalty: <c>Contract.PenalizeCancellation</c>, reason <c>ContractPenalty</c>.</summary>
    [HarmonyPatch]
    internal static class ContractCancelConversionCauseScopePatch
    {
        static MethodBase TargetMethod() => ConversionCauseScopeTargets.Contract("PenalizeCancellation");

        static void Prefix(Contract __instance, out int __state)
        {
            __state = ConversionCauseScopePatchSupport.Open("ContractCancelConversionCauseScopePatch.Prefix",
                GameActionType.ContractCancel, ConversionCauseScopeTargets.GuidOf(__instance),
                TransactionReasons.ContractPenalty.ToString());
        }

        static Exception Finalizer(Exception __exception, int __state)
        {
            return ConversionCauseScopePatchSupport.Close(__exception, __state);
        }
    }

    /// <summary>A contract parameter's own reward: <c>ContractParameter.AwardCompletion</c>, reason <c>ContractReward</c>.</summary>
    [HarmonyPatch]
    internal static class ContractParameterConversionCauseScopePatch
    {
        static MethodBase TargetMethod() => ConversionCauseScopeTargets.ParameterAwardCompletion();

        static void Prefix(ContractParameter __instance, out int __state)
        {
            string key = null;
            try
            {
                Contract root = __instance != null ? __instance.Root : null;
                if (root != null)
                    key = ConversionCause.ParameterKey(root.ContractGuid.ToString(),
                        ContractParameterRewardCapturePatch.ResolveParameterId(__instance));
            }
            catch (Exception) { key = null; }
            __state = ConversionCauseScopePatchSupport.Open("ContractParameterConversionCauseScopePatch.Prefix",
                GameActionType.ContractParameterComplete, key, TransactionReasons.ContractReward.ToString());
        }

        static Exception Finalizer(Exception __exception, int __state)
        {
            return ConversionCauseScopePatchSupport.Close(__exception, __state);
        }
    }

    /// <summary>A science subject's payout: <c>ResearchAndDevelopment.SubmitScienceData</c>,
    /// reason <c>ScienceTransmission</c> or <c>VesselRecovery</c>.</summary>
    [HarmonyPatch]
    internal static class ScienceSubjectConversionCauseScopePatch
    {
        static MethodBase TargetMethod() => DeployedScienceSubmitScopePatch.ResolveTargetMethodForTesting();

        static void Prefix(ScienceSubject subject, out int __state)
        {
            __state = ConversionCauseScopePatchSupport.Open("ScienceSubjectConversionCauseScopePatch.Prefix",
                GameActionType.ScienceEarning, subject != null ? subject.id : null,
                TransactionReasons.ScienceTransmission.ToString(), TransactionReasons.VesselRecovery.ToString());
        }

        static Exception Finalizer(Exception __exception, int __state)
        {
            return ConversionCauseScopePatchSupport.Close(__exception, __state);
        }
    }

    /// <summary>An orbital survey's bonus: <c>ModuleOrbitalSurveyor.CompleteSurvey</c>, reason <c>ScienceTransmission</c>.</summary>
    [HarmonyPatch(typeof(ModuleOrbitalSurveyor), "CompleteSurvey")]
    internal static class SurveyConversionCauseScopePatch
    {
        static void Prefix(ModuleOrbitalSurveyor __instance, out int __state)
        {
            string body = null;
            try
            {
                if (__instance != null && __instance.vessel != null && __instance.vessel.mainBody != null)
                    body = __instance.vessel.mainBody.bodyName;
            }
            catch (Exception) { body = null; }
            __state = ConversionCauseScopePatchSupport.Open("SurveyConversionCauseScopePatch.Prefix",
                GameActionType.ScienceLabEarning, body, TransactionReasons.ScienceTransmission.ToString());
        }

        static Exception Finalizer(Exception __exception, int __state)
        {
            return ConversionCauseScopePatchSupport.Close(__exception, __state);
        }
    }

    /// <summary>A part purchase's charge: <c>Funding.onPartPurchased</c> (private, stock's
    /// own <c>OnPartPurchased</c> listener), reason <c>RnDPartPurchase</c>. Keyed like the
    /// purchase row (<see cref="ConversionCause.PartPurchaseKey"/>). An identical part bought
    /// free alongside returns before <c>AddFunds</c>, so its scope sees no query.</summary>
    [HarmonyPatch(typeof(Funding), "onPartPurchased", typeof(AvailablePart))]
    internal static class PartPurchaseConversionCauseScopePatch
    {
        static void Prefix(AvailablePart aP, out int __state)
        {
            string key = null;
            try { key = aP != null ? ConversionCause.PartPurchaseKey(aP.name) : null; }
            catch (Exception) { key = null; }
            __state = ConversionCauseScopePatchSupport.Open("PartPurchaseConversionCauseScopePatch.Prefix",
                GameActionType.FundsSpending, key, TransactionReasons.RnDPartPurchase.ToString());
        }

        static Exception Finalizer(Exception __exception, int __state)
        {
            return ConversionCauseScopePatchSupport.Close(__exception, __state);
        }
    }

    /// <summary>A part upgrade's charge: <c>Funding.onUpgradePurchased</c>, reason
    /// <c>RnDPartPurchase</c>, keyed <see cref="ConversionCause.PartUpgradeKey"/>.</summary>
    [HarmonyPatch(typeof(Funding), "onUpgradePurchased", typeof(PartUpgradeHandler.Upgrade))]
    internal static class PartUpgradeConversionCauseScopePatch
    {
        static void Prefix(PartUpgradeHandler.Upgrade upgrade, out int __state)
        {
            string key = null;
            try { key = upgrade != null ? ConversionCause.PartUpgradeKey(upgrade.name) : null; }
            catch (Exception) { key = null; }
            __state = ConversionCauseScopePatchSupport.Open("PartUpgradeConversionCauseScopePatch.Prefix",
                GameActionType.FundsSpending, key, TransactionReasons.RnDPartPurchase.ToString());
        }

        static Exception Finalizer(Exception __exception, int __state)
        {
            return ConversionCauseScopePatchSupport.Close(__exception, __state);
        }
    }

    /// <summary>
    /// A facility upgrade's charge: <c>SpaceCenterBuilding.UpgradeFacility(bool)</c> (private),
    /// reason <c>StructureConstruction</c>, keyed by the facility id the upgrade row carries
    /// (<c>Facility.id</c>, the id <c>OnKSCFacilityUpgrading</c> hands the recorder). KSP
    /// 1.12.5, decompiled: the method's affordability check is a bare
    /// <c>CurrencyModifierQuery.RunQuery</c>, which fires no <c>OnCurrencyModified</c>, so
    /// the one query a strategy leg is captured from is the
    /// <c>Funding.AddFunds(-cost, StructureConstruction)</c> that follows it. The funds half
    /// of that charge is the row's own observed net cost (no funds leg is written for this
    /// reason); a reputation or science leg rides the same query and names the upgrade as
    /// its cause, so it goes uncounted with an upgrade the walk already owns. A stock Rebuild
    /// (<c>DowngradeFacility</c>) opens no scope: its legs stay as captured.
    /// </summary>
    [HarmonyPatch(typeof(SpaceCenterBuilding), "UpgradeFacility", typeof(bool))]
    internal static class FacilityUpgradeConversionCauseScopePatch
    {
        static void Prefix(SpaceCenterBuilding __instance, out int __state)
        {
            string facilityId = null;
            try { facilityId = __instance != null && __instance.Facility != null ? __instance.Facility.id : null; }
            catch (Exception) { facilityId = null; }
            __state = OpenFor(facilityId);
        }

        /// <summary>Opens the upgrade scope for <paramref name="facilityId"/> (the prefix's
        /// decision over the id it read); returns the token the finalizer closes.</summary>
        internal static int OpenFor(string facilityId)
        {
            return ConversionCauseScopePatchSupport.Open("FacilityUpgradeConversionCauseScopePatch.Prefix",
                GameActionType.FacilityUpgrade, string.IsNullOrEmpty(facilityId) ? null : facilityId,
                TransactionReasons.StructureConstruction.ToString());
        }

        static Exception Finalizer(Exception __exception, int __state)
        {
            return ConversionCauseScopePatchSupport.Close(__exception, __state);
        }
    }

    /// <summary>
    /// A strategy's setup cost: <c>Strategy.Activate</c> charges funds, reputation and science
    /// itself, reason <c>StrategySetup</c> (decompiled), so what another effect takes off it
    /// (Strategia: the price of the level already running) follows the activation row.
    /// </summary>
    [HarmonyPatch(typeof(Strategies.Strategy), nameof(Strategies.Strategy.Activate))]
    internal static class StrategySetupConversionCauseScopePatch
    {
        static void Prefix(Strategies.Strategy __instance, out int __state)
        {
            string key = null;
            try { key = __instance != null && __instance.Config != null ? __instance.Config.Name : null; }
            catch (Exception) { key = null; }
            __state = ConversionCauseScopePatchSupport.Open("StrategySetupConversionCauseScopePatch.Prefix",
                GameActionType.StrategyActivate, key, TransactionReasons.StrategySetup.ToString());
        }

        static Exception Finalizer(Exception __exception, int __state)
        {
            return ConversionCauseScopePatchSupport.Close(__exception, __state);
        }
    }

    /// <summary>A hire's charge: <c>Funding.onCrewHired</c> (private, stock's own listener),
    /// reason <c>CrewRecruited</c>, keyed by the kerbal's name like the hire row.</summary>
    [HarmonyPatch(typeof(Funding), "onCrewHired", typeof(ProtoCrewMember), typeof(int))]
    internal static class CrewHireConversionCauseScopePatch
    {
        static void Prefix(ProtoCrewMember __0, out int __state)
        {
            __state = ConversionCauseScopePatchSupport.Open("CrewHireConversionCauseScopePatch.Prefix",
                GameActionType.KerbalHire, __0 != null ? __0.name : null, TransactionReasons.CrewRecruited.ToString());
        }

        static Exception Finalizer(Exception __exception, int __state)
        {
            return ConversionCauseScopePatchSupport.Close(__exception, __state);
        }
    }

    /// <summary>A tech node's science: <c>RDTech.ResearchTech</c>, reason
    /// <c>RnDTechResearch</c>, keyed by the node id like the research row.</summary>
    [HarmonyPatch(typeof(RDTech), nameof(RDTech.ResearchTech))]
    internal static class TechResearchConversionCauseScopePatch
    {
        static void Prefix(RDTech __instance, out int __state)
        {
            __state = ConversionCauseScopePatchSupport.Open("TechResearchConversionCauseScopePatch.Prefix",
                GameActionType.ScienceSpending, __instance != null ? __instance.techID : null,
                TransactionReasons.RnDTechResearch.ToString());
        }

        static Exception Finalizer(Exception __exception, int __state)
        {
            return ConversionCauseScopePatchSupport.Close(__exception, __state);
        }
    }

    /// <summary>Target resolution shared by the contract scopes (and the tests).</summary>
    internal static class ConversionCauseScopeTargets
    {
        internal static MethodBase Contract(string name)
        {
            var method = AccessTools.Method(typeof(Contract), name, Type.EmptyTypes);
            if (method == null)
                ParsekLog.Warn(ConversionCauseScopePatchSupport.Tag,
                    $"Contracts.Contract.{name}() not found - a strategy leg of this award stays as captured. " +
                    "Harmony will skip this patch (caught by ParsekHarmony try/catch).");
            return method;
        }

        internal static MethodBase ParameterAwardCompletion()
        {
            var method = AccessTools.Method(typeof(ContractParameter), "AwardCompletion", Type.EmptyTypes);
            if (method == null)
                ParsekLog.Warn(ConversionCauseScopePatchSupport.Tag,
                    "Contracts.ContractParameter.AwardCompletion() not found - a strategy leg of a parameter reward " +
                    "stays as captured. Harmony will skip this patch (caught by ParsekHarmony try/catch).");
            return method;
        }

        internal static string GuidOf(Contract contract)
        {
            try { return contract != null ? contract.ContractGuid.ToString() : null; }
            catch (Exception) { return null; }
        }
    }
}
