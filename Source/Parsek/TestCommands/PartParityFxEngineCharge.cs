using System;
using System.Collections.Generic;
using System.Globalization;

namespace Parsek.TestCommands
{
    /// <summary>
    /// The saved state that lets a lone engine case of Far Future Technologies light
    /// (design-part-ghost-parity.md E.2). Both of the mod's engine modules shut the engine down in
    /// the tick it ignites unless the player prepared it first (decompiled): a
    /// <c>ModuleChargeableEngine</c> wants a full capacitor, a <c>ModuleFusionEngine</c> a running
    /// reactor, which in turn burns a trace of its own fuel every tick and stops without it. Pure:
    /// it writes the authored MODULE node and names the fuels the part must carry. A part of
    /// Universal Storage 2 with a choice of engines, and the KIU Pack's engine cluster, are saved with the
    /// case's engine chosen.
    /// </summary>
    internal static class PartParityFxEngineCharge
    {
        internal const string ChargeableEngine = "ModuleChargeableEngine";
        internal const string FusionEngine = "ModuleFusionEngine";
        internal const string HeatEngine = "ModuleSystemHeatEngine";

        /// <summary>Units of each reactor fuel a case carries. A reactor burns under 1e-3 a second.</summary>
        internal const double FuelAmount = 10.0;

        /// <summary>The part has no radiators, so its heat loop only warms. KSP reads a KSPField
        /// from a saved MODULE node whether or not it is persistent
        /// (<c>BaseFieldList.Load</c>, decompiled), so the limits can be lifted here.</summary>
        internal const string NoHeatLimit = "1000000";

        /// <summary>True for a part whose engine needs the player's preparation.</summary>
        internal static bool Applies(ConfigNode partConfig)
            => ModuleConfig(partConfig, ChargeableEngine) != null || ModuleConfig(partConfig, FusionEngine) != null;

        /// <summary>Writes the prepared state of one module of such a part; false for any other
        /// module, whose node stays as it was.</summary>
        internal static bool AuthorModule(ConfigNode partConfig, string moduleName, ConfigNode moduleNode)
        {
            if (moduleNode == null || !Applies(partConfig)) return false;
            switch (moduleName)
            {
                case ChargeableEngine:
                    // Start reads "charged" off CurrentCharge >= ChargeGoal. The low-throttle cut
                    // would read a throttle the independent throttle has not written yet.
                    moduleNode.SetValue("Charged", "True", true);
                    moduleNode.SetValue("CurrentCharge",
                        ChargeGoal(ModuleConfig(partConfig, ChargeableEngine)).ToString("R", CultureInfo.InvariantCulture), true);
                    moduleNode.SetValue("ShutdownEngineOnLowThrottle", "False", true);
                    return true;
                case FusionEngine:
                    moduleNode.SetValue("Enabled", "True", true);
                    moduleNode.SetValue("ShutdownTemperature", NoHeatLimit, true);
                    return true;
                case HeatEngine:
                    moduleNode.SetValue("shutdownTemperature", NoHeatLimit, true);
                    return true;
                default:
                    return false;
            }
        }

        internal const string EngineSwitch = "USEngineSwitch";

        internal const string ClusterModeKey = "currentMode";
        private const string ClusterEngineName = "_Mode";

        /// <summary>Saves the KIU Pack's nine-engine cluster in the mode of engine <paramref name="engineId"/>
        /// (<see cref="EngineModeClusterPlan"/>): the mod shuts every engine down but its mode's own, nine
        /// nozzles on a bare part. False for any other part.</summary>
        internal static bool AuthorClusterMode(ConfigNode partConfig, ConfigNode savedPart, string engineId)
        {
            if (savedPart == null || !EngineModeClusterPlan.IsOn(partConfig)) return false;
            int at = engineId == null ? -1 : engineId.LastIndexOf(ClusterEngineName, StringComparison.Ordinal);
            if (at < 0 || !int.TryParse(engineId.Substring(at + ClusterEngineName.Length), NumberStyles.None,
                CultureInfo.InvariantCulture, out int mode)) return false;
            ConfigNode saved = ModuleConfig(savedPart, EngineModeClusterPlan.ModuleName);
            if (saved == null) return false;
            saved.SetValue(ClusterModeKey, mode.ToString(CultureInfo.InvariantCulture), true);
            return true;
        }

        /// <summary>Chooses engine <paramref name="engine"/> (its place among the part's engine modules)
        /// on a part with a <c>USEngineSwitch</c>, the way the editor's switch saves it: the mod keeps
        /// every engine off but the chosen one, and none is chosen on a bare part (decompiled:
        /// <c>selectedEngine = -1</c>). The meshes and tanks of the same <c>SwitchID</c> follow, or the
        /// chosen engine has no nozzle. False for any other part.</summary>
        internal static bool AuthorEngineChoice(ConfigNode partConfig, ConfigNode savedPart, int engine)
        {
            string id = ModuleConfig(partConfig, EngineSwitch)?.GetValue("SwitchID");
            if (string.IsNullOrEmpty(id) || savedPart == null || engine < 0) return false;
            string choice = engine.ToString(CultureInfo.InvariantCulture);
            var seen = new Dictionary<string, int>();
            foreach (ConfigNode saved in savedPart.GetNodes("MODULE"))
            {
                string name = saved.GetValue("name") ?? string.Empty;
                seen.TryGetValue(name, out int ordinal);
                seen[name] = ordinal + 1;
                if (ModuleConfig(partConfig, name, ordinal)?.GetValue("SwitchID") != id) continue;
                switch (name)
                {
                    case EngineSwitch:
                        saved.SetValue("selectedEngine", choice, true);
                        break;
                    case "USFuelSwitch":
                        // Both, or its start puts the choice back to the first.
                        saved.SetValue("selectedTankModeOne", choice, true);
                        saved.SetValue("selectedTankModeTwo", "0", true);
                        break;
                    case "USSwitchControl":
                    case "USMeshSwitch":
                    case "USDragSwitch":
                        saved.SetValue("CurrentSelection", choice, true);
                        break;
                }
            }
            return true;
        }

        /// <summary>Units of a pulse engine's charges a case carries: a quarter unit a charge and at most 40
        /// charges a second (USITools' <c>FuelRate</c>, <c>minPulseTime</c>), for a case of about 30 s.</summary>
        internal const double ChargeAmount = 1000.0;

        /// <summary>The charge a pulse engine of USITools is loaded with, the first of its list (its
        /// <c>OnAwake</c> chooses that one); null for any other part. Without charges aboard its engine
        /// burns and nothing goes off.</summary>
        internal static string PulseCharge(ConfigNode partConfig)
        {
            string first = (ModuleConfig(partConfig, PulseChargePlan.ModuleName)?.GetValue("fuelList") ?? string.Empty)
                .Split(';')[0].Trim();
            return first.Length > 0 ? first : null;
        }

        /// <summary>The fuels of every mode of the part's reactor, each once, in config order.</summary>
        internal static List<string> ReactorFuels(ConfigNode partConfig)
        {
            var fuels = new List<string>();
            ConfigNode reactor = ModuleConfig(partConfig, FusionEngine);
            if (reactor == null) return fuels;
            foreach (ConfigNode mode in reactor.GetNodes("FUSIONMODE"))
            {
                foreach (ConfigNode input in mode.GetNodes("INPUT_RESOURCE"))
                {
                    string name = (input.GetValue("ResourceName") ?? string.Empty).Trim();
                    if (name.Length > 0 && !fuels.Contains(name)) fuels.Add(name);
                }
            }
            return fuels;
        }

        /// <summary>The module's own default when the config names no goal.</summary>
        private static float ChargeGoal(ConfigNode module)
            => module != null && float.TryParse(module.GetValue("ChargeGoal"), NumberStyles.Float,
                CultureInfo.InvariantCulture, out float goal) ? goal : 500000f;

        private static ConfigNode ModuleConfig(ConfigNode partConfig, string moduleName, int ordinal = 0)
        {
            if (partConfig == null) return null;
            foreach (ConfigNode module in partConfig.GetNodes("MODULE"))
                if (string.Equals(module.GetValue("name"), moduleName, StringComparison.Ordinal)
                    && ordinal-- == 0) return module;
            return null;
        }
    }
}
