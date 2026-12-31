using System.Collections.Generic;
using HarmonyLib;

namespace Parsek.Patches
{
    /// <summary>
    /// A converter that switches itself does it inside its own step; see <see cref="ConverterOwnSwitch"/>.
    /// Runs for every loaded converter on every physics tick, so it does nothing but compare one flag.
    /// </summary>
    [HarmonyPatch(typeof(BaseConverter), nameof(BaseConverter.FixedUpdate))]
    internal static class ConverterOwnStepPatch
    {
        static void Prefix(BaseConverter __instance, out bool __state)
            => __state = ConverterOwnSwitch.BeforeOwnStep(__instance);

        static void Postfix(BaseConverter __instance, bool __state)
            => ConverterOwnSwitch.AfterOwnStep(__instance, __state);
    }

    /// <summary>
    /// The heat core of a drill or an ISRU stops the part's converters itself when it is over its shutdown
    /// temperature (<c>ModuleCoreHeat.CheckCoreShutdown</c>, the same condition as below).
    /// </summary>
    [HarmonyPatch(typeof(ModuleCoreHeat), "CheckCoreShutdown")]
    internal static class CoreHeatShutdownPatch
    {
        static void Prefix(ModuleCoreHeat __instance, out List<BaseConverter> __state)
        {
            __state = null;
            if (__instance.CoreTemperature <= __instance.CoreShutdownTemp || __instance.part == null) return;
            __state = __instance.part.FindModulesImplementing<BaseConverter>();
            __state.RemoveAll(c => !ConverterOwnSwitch.BeforeOwnStep(c));
        }

        static void Postfix(List<BaseConverter> __state)
        {
            if (__state == null) return;
            for (int i = 0; i < __state.Count; i++)
                ConverterOwnSwitch.AfterOwnStep(__state[i], ranBefore: true);
        }
    }
}
