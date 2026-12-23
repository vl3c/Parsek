using System.Globalization;
using System.Reflection;
using Contracts;
using FinePrint.Contracts.Parameters;
using HarmonyLib;

namespace Parsek.Patches
{
    /// <summary>
    /// Prefix on the static <c>Contract.Load(Contract, ConfigNode)</c>, the one place every saved
    /// contract is read (stock's <c>ContractSystem.LoadContract</c> and the ledger's restore):
    /// ids of a vessel Parsek re-spawned are replaced before stock looks for it
    /// (<see cref="ContractVesselIdentity"/>).
    /// </summary>
    [HarmonyPatch]
    internal static class ContractLoadVesselIdentityPatch
    {
        static MethodBase TargetMethod()
        {
            MethodBase method = AccessTools.Method(typeof(Contract), nameof(Contract.Load),
                new[] { typeof(Contract), typeof(ConfigNode) });
            if (method == null)
                ParsekLog.Warn(ContractVesselIdentity.Tag,
                    "Contract.Load(Contract, ConfigNode) not found - a contract will not follow a re-spawned vessel.");
            return method;
        }

        static void Prefix(Contract contract, ref ConfigNode node)
        {
            if (ParsekGameModeGate.CheckInert("ContractLoadVesselIdentityPatch")) return;
            node = ContractVesselIdentity.ForLoad(node, contract?.GetType().Name);
        }
    }

    /// <summary>
    /// Prefix on <c>SpecificVesselParameter.TargetVesselSearch(bool)</c>: with the target neither
    /// in the world by guid nor by any part, stock starts <c>KillContract</c>, which fails an
    /// active contract with its penalty and withdraws an offered one. While the timeline still
    /// brings the vessel back (<see cref="ContractTargetHold"/>) the search is skipped with no
    /// target, a state stock handles everywhere (the target is null before every search); it runs
    /// again when the vessel spawns (<see cref="ContractVesselIdentity.OnVesselSpawned"/>) and at
    /// the next load.
    /// </summary>
    [HarmonyPatch]
    internal static class SpecificVesselTargetSearchPatch
    {
        static MethodBase TargetMethod()
        {
            MethodBase method = AccessTools.Method(typeof(SpecificVesselParameter),
                nameof(SpecificVesselParameter.TargetVesselSearch), new[] { typeof(bool) });
            if (method == null)
                ParsekLog.Warn(ContractVesselIdentity.Tag,
                    "SpecificVesselParameter.TargetVesselSearch(bool) not found - a contract may fail while its "
                    + "vessel is still a ghost.");
            return method;
        }

        static bool Prefix(SpecificVesselParameter __instance)
        {
            if (__instance == null) return true;
            if (ParsekGameModeGate.CheckInert("SpecificVesselTargetSearchPatch")) return true;
            string guid = __instance.targetVesselID.ToString("N", CultureInfo.InvariantCulture);
            if (ContractVesselIdentity.TargetInWorld(guid, __instance.partIDs, ContractVesselIdentity.ReadWorld()))
                return true;
            string hold = ContractTargetHold.DecideLive(guid);
            if (hold == null)
                return true;
            __instance.targetVessel = null;
            ParsekLog.InfoRateLimited(ContractVesselIdentity.Tag, "contract-target-hold-" + guid + "-" + hold,
                "Contract target held, not failed: contract=" + (__instance.Root != null
                    ? __instance.Root.ContractGuid.ToString() : "(none)")
                + " vessel='" + (__instance.targetVesselName ?? "") + "' guid=" + guid + " reason=" + hold, 30.0);
            return false;
        }
    }
}
