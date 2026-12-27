using System;
using HarmonyLib;

namespace Parsek.TestCommands
{
    /// <summary>
    /// Automation only: the input half of <c>CycleVessel key=true</c> (contract on
    /// <see cref="TestCommandCycleVessel"/>). A Postfix on stock's
    /// <c>KeyBinding.GetKeyDown(bool)</c> that, while a press is armed, answers true for that
    /// ONE binding (<c>GameSettings.FOCUS_PREV_VESSEL</c> or <c>FOCUS_NEXT_VESSEL</c>).
    ///
    /// <para>Decompiled (KSP 1.12.5): <c>GetKeyDown</c> answers false for an input-locked
    /// binding unless the caller ignores locks, before it reads the keyboard, so the Postfix
    /// answers nothing for a locked binding either: a press the player could not make is not
    /// made here.</para>
    ///
    /// <para>Inert in a player build: <see cref="Prepare"/> answers false unless the seam env
    /// var is the literal <c>1</c>, so Harmony patches nothing; armed, it is one static read per
    /// key read outside a press.</para>
    /// </summary>
    [HarmonyPatch(typeof(KeyBinding), nameof(KeyBinding.GetKeyDown))]
    internal static class CycleKeyInputPatch
    {
        // The one armed press: set and cleared inside one CycleVessel call.
        private static KeyBinding pressed;
        private static int readsAnswered;

        /// <summary>Key reads answered "down" since the arm.</summary>
        internal static int ReadsAnswered => readsAnswered;

        internal static void Arm(KeyBinding key)
        {
            pressed = key;
            readsAnswered = 0;
        }

        internal static void Disarm()
        {
            pressed = null;
        }

        static bool Prepare()
        {
            return ParsekTestCommandAddon.IsArmed(
                Environment.GetEnvironmentVariable(ParsekTestCommandAddon.EnvVarName));
        }

        static void Postfix(KeyBinding __instance, bool ignoreInputLock, ref bool __result)
        {
            if (pressed == null || !ReferenceEquals(__instance, pressed)) return;
            if (!ignoreInputLock && __instance.IsLocked()) return;
            __result = true;
            readsAnswered++;
        }
    }
}
