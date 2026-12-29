using System;
using System.Collections.Generic;

namespace Parsek
{
    /// <summary>
    /// Who sets the custom controllers of a part's Waterfall modules, for a part whose own modules Parsek
    /// knows to be the only ones (Starship Expansion Project's boosters). A custom controller nobody sets
    /// stays at 0 in the game, so there it reads 0 too; on any other part it stays unmodelled.
    /// </summary>
    internal sealed class WaterfallCustomInputs
    {
        /// <summary>Counts from the first ignition of any engine of the part and sets the count on every
        /// Waterfall module; it never counts again.</summary>
        internal const string StartupTimerModuleName = "ModuleEngineStartupTimer";
        /// <summary>Sets half the number of the running engine mode on the part's first Waterfall module. In
        /// mode n the engines from the n-th of its list on may run.</summary>
        internal const string EngineSwitchModuleName = "ModuleSEPEngineSwitch";
        internal const string StartupControllerName = "engineStartup";

        private bool timer;
        private string switchController;
        private string[] switchEngineIds;

        /// <summary>Pure: null for a part with neither module.</summary>
        internal static WaterfallCustomInputs Read(ConfigNode partConfig)
        {
            WaterfallCustomInputs inputs = null;
            for (int i = 0; partConfig != null && i < partConfig.nodes.Count; i++)
            {
                ConfigNode module = partConfig.nodes[i];
                string name = module.name == "MODULE" ? module.GetValue("name") : null;
                if (name != StartupTimerModuleName && name != EngineSwitchModuleName) continue;
                if (inputs == null) inputs = new WaterfallCustomInputs();
                if (name == StartupTimerModuleName)
                {
                    inputs.timer = true;
                    continue;
                }
                inputs.switchController = module.GetValue("WaterfallControllerName") ?? "EngineMode";
                inputs.switchEngineIds = module.GetValues("EngineID");
            }
            return inputs;
        }

        /// <summary>Whether the controller node is one other modules set.</summary>
        internal static bool IsCustom(ConfigNode controller)
            => controller.name == "CUSTOMPUSHCONTROLLER"
               || (controller.name == "CONTROLLER" && controller.GetValue("linkedTo") == "custom");

        /// <summary>Gives a custom controller its input. <paramref name="firstModule"/>: it belongs to the
        /// part's first Waterfall module.</summary>
        internal void Resolve(WaterfallControllerPlan controller, bool firstModule)
        {
            if (timer && string.Equals(controller.name, StartupControllerName, StringComparison.Ordinal))
            {
                controller.input = WaterfallPlumeInput.RunTime;
            }
            else if (firstModule && switchController != null && controller.name == switchController)
            {
                controller.input = WaterfallPlumeInput.EngineMode;
                controller.engineIds = switchEngineIds;
            }
            else
            {
                controller.input = WaterfallPlumeInput.Rest;
            }
        }
    }
}
