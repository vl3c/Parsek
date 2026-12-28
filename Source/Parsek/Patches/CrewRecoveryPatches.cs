using System;
using System.Collections.Generic;
using HarmonyLib;
using KSP.UI.Screens;

namespace Parsek.Patches
{
    /// <summary>
    /// Tells <see cref="CrewRecoveryScope"/> who is aboard while stock recovers a ship,
    /// <c>VesselRecovery.OnVesselRecovered</c> (private; KSP 1.12.5 decompiled: sets each kerbal
    /// Available, which a mod may pay for, then fires <c>onVesselRecoveryProcessing</c>).
    /// </summary>
    [HarmonyPatch(typeof(VesselRecovery), "OnVesselRecovered", typeof(ProtoVessel), typeof(bool))]
    internal static class CrewRecoveryScopePatch
    {
        static void Prefix(ProtoVessel __0, out IList<CrewRecoveryScope.Member> __state)
        {
            __state = CrewRecoveryScope.Open(CrewOf(__0));
        }

        static Exception Finalizer(Exception __exception, IList<CrewRecoveryScope.Member> __state)
        {
            CrewRecoveryScope.Close(__state);
            return __exception;
        }

        /// <summary>The kerbals aboard, each with his seat's launch.</summary>
        internal static List<CrewRecoveryScope.Member> CrewOf(ProtoVessel ship)
        {
            var crew = new List<CrewRecoveryScope.Member>();
            if (ship == null || ship.protoPartSnapshots == null)
                return crew;
            foreach (ProtoPartSnapshot part in ship.protoPartSnapshots)
            {
                if (part == null || part.protoModuleCrew == null)
                    continue;
                foreach (ProtoCrewMember kerbal in part.protoModuleCrew)
                    if (kerbal != null)
                        crew.Add(new CrewRecoveryScope.Member { Name = kerbal.name, Launch = part.missionID });
            }
            return crew;
        }
    }

    /// <summary>
    /// The reputation stock pays for the crew of a recovered ship,
    /// <c>Reputation.onvesselRecoveryProcessing</c> (private; KSP 1.12.5 decompiled: one
    /// <c>AddReputation(GameVariables.reputationKerbalRecovery, VesselRecovery)</c> per kerbal
    /// aboard, and nothing else). The stock game's amount is 0, so no ledger channel reads it; a
    /// mod's CustomBarnKit settings can raise it (Strategia: 2.5).
    /// </summary>
    [HarmonyPatch(typeof(Reputation), "onvesselRecoveryProcessing",
        typeof(ProtoVessel), typeof(MissionRecoveryDialog), typeof(float))]
    internal static class CrewRecoveryReputationPatch
    {
        static void Prefix(ProtoVessel __0, out bool __state)
        {
            GameVariables settings = GameVariables.Instance;
            __state = !ReferenceEquals(settings, null) && CrewRecoveryScope.BeginPayments(
                settings.reputationKerbalRecovery, CrewRecoveryScopePatch.CrewOf(__0));
        }

        static Exception Finalizer(Exception __exception, bool __state)
        {
            if (__state)
                CrewRecoveryScope.EndPayments();
            return __exception;
        }
    }

    /// <summary>Each of those payments names the next kerbal; outside them this does nothing.</summary>
    [HarmonyPatch(typeof(Reputation), nameof(Reputation.AddReputation), typeof(float), typeof(TransactionReasons))]
    internal static class CrewRecoveryPaymentPatch
    {
        static void Prefix()
        {
            CrewRecoveryScope.NextPayment();
        }
    }
}
