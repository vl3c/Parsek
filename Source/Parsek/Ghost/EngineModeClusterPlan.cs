using System;
using System.Collections.Generic;

namespace Parsek
{
    /// <summary>
    /// Pure reading of the KIU Pack's <c>ModuleTQEngineModeSwitch_v3</c> (source read, commit 7466cc9), the
    /// nine-engine cluster of the Zhuque-3 that burns with 1, 3, 5 or 9 of its nozzles. Each choice is a stock
    /// engine module of its own with a Waterfall module beside it, whose custom controller the switch sets
    /// every frame: the throttle for the choice that is on, 0 for the others. Only the engine of the choice
    /// that is on is ever lit, so each plume may read its own engine's recorded throttle.
    /// With RealFuels the cluster is one engine whose choice the engine events do not tell: no plume then.
    /// </summary>
    internal static class EngineModeClusterPlan
    {
        internal const string ModuleName = "ModuleTQEngineModeSwitch_v3";
        private const string ControllerName = "throttle";
        private const string PlumePrefix = "TQ12A_V3_Mode";
        private const string EnginePrefix = "TQ12A_V3_Stock_Mode";

        internal static bool IsOn(ConfigNode partConfig) => FindModule(partConfig, ModuleName, null, null) != null;

        /// <summary>The controller of one Waterfall module the switch sets, with the id of the engine whose
        /// throttle it is; null for a module it does not set.</summary>
        internal static Dictionary<string, string> Throttles(ConfigNode partConfig, string waterfallModuleId)
        {
            if (waterfallModuleId == null || !waterfallModuleId.StartsWith(PlumePrefix, StringComparison.Ordinal))
                return null;
            string engineId = EnginePrefix + waterfallModuleId.Substring(PlumePrefix.Length);
            if (FindModule(partConfig, null, "engineID", engineId) == null) return null;
            return new Dictionary<string, string>(StringComparer.Ordinal) { { ControllerName, engineId } };
        }

        private static ConfigNode FindModule(ConfigNode part, string name, string key, string value)
        {
            if (part == null) return null;
            foreach (ConfigNode module in part.GetNodes("MODULE"))
                if ((name == null || module.GetValue("name") == name)
                    && (key == null || module.GetValue(key) == value)) return module;
            return null;
        }
    }
}
