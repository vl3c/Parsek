using System.Collections.Generic;
using System.Reflection;
using HarmonyLib;

namespace Parsek.Patches
{
    /// <summary>
    /// Prefix on <c>FinePrint.ScenarioContractEvents.VesselWillDestroyEvent(Vessel)</c>, the
    /// <c>onVesselWillDestroy</c> listener that queues stock's specific-vessel contract scan:
    /// skipped for a vessel Parsek removes for the timeline
    /// (<see cref="ParsekRemovalContractGuard"/>).
    /// </summary>
    [HarmonyPatch]
    internal static class ParsekRemovalScenarioContractEventsPatch
    {
        static MethodBase TargetMethod()
        {
            System.Type type = AccessTools.TypeByName("FinePrint.ScenarioContractEvents");
            MethodBase method = type != null ? AccessTools.Method(type, "VesselWillDestroyEvent", new[] { typeof(Vessel) }) : null;
            if (method == null)
                ParsekLog.Warn(ParsekRemovalContractGuard.Tag,
                    "FinePrint.ScenarioContractEvents.VesselWillDestroyEvent(Vessel) not found - a Parsek vessel removal " +
                    "may queue stock's specific-vessel contract scan. Harmony will skip this patch.");
            return method;
        }

        static bool Prefix(Vessel v)
        {
            if (v == null) return true;
            if (ParsekGameModeGate.CheckInert("ParsekRemovalScenarioContractEventsPatch")) return true;
            return !ParsekRemovalContractGuard.ShouldSkip(v, v.id, v.persistentId, v.vesselName,
                "ScenarioContractEvents.VesselWillDestroyEvent");
        }
    }

    /// <summary>
    /// Prefixes on the private <c>OnVesselDestroy(Vessel)</c> of stock's three prebuilt-vessel
    /// contracts (<c>OrbitalConstructionContract</c>, <c>RoverConstructionContract</c>,
    /// <c>VesselRepairContract</c>), which <c>Fail()</c> the contract when its vessel dies:
    /// skipped for a vessel Parsek removes for the timeline.
    /// </summary>
    [HarmonyPatch]
    internal static class ParsekRemovalPrebuiltVesselContractPatch
    {
        internal static readonly string[] TargetTypeNames =
        {
            "Contracts.Templates.OrbitalConstructionContract",
            "Contracts.Templates.RoverConstructionContract",
            "Contracts.Templates.VesselRepairContract",
        };

        static IEnumerable<MethodBase> TargetMethods()
        {
            for (int i = 0; i < TargetTypeNames.Length; i++)
            {
                System.Type type = AccessTools.TypeByName(TargetTypeNames[i]);
                MethodBase method = type != null ? AccessTools.Method(type, "OnVesselDestroy", new[] { typeof(Vessel) }) : null;
                if (method == null)
                {
                    ParsekLog.Warn(ParsekRemovalContractGuard.Tag,
                        TargetTypeNames[i] + ".OnVesselDestroy(Vessel) not found - a Parsek vessel removal may fail that " +
                        "contract. Harmony will skip it.");
                    continue;
                }
                yield return method;
            }
        }

        static bool Prefix(Contracts.Contract __instance, Vessel vsl)
        {
            if (vsl == null) return true;
            if (ParsekGameModeGate.CheckInert("ParsekRemovalPrebuiltVesselContractPatch")) return true;
            return !ParsekRemovalContractGuard.ShouldSkip(vsl, vsl.id, vsl.persistentId, vsl.vesselName,
                (__instance != null ? __instance.GetType().Name : "contract") + ".OnVesselDestroy '"
                + (__instance?.Title ?? "(untitled)") + "'");
        }
    }
}
