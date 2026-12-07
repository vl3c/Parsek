using HarmonyLib;
using KSP.UI.Screens.DebugToolbar.Screens.Cheats;

namespace Parsek.Patches
{
    /// <summary>
    /// Backstop prefix on the stock debug-screen widget's <c>HackGravity.SetGravityFactor(double)</c>
    /// (protected virtual; every toggle, slider move, Reset and the widget's own re-apply in
    /// <c>Update</c> goes through it). In a Parsek game a factor off 1.0 is written as 1.0
    /// (owner ruling 2026-12-07: the Hack Gravity cheat is refused), with one Info line; the
    /// player-facing refusals are <see cref="HackGravityTogglePatch"/> and
    /// <see cref="HackGravitySliderPatch"/>, so this catches only a caller outside the widget's
    /// controls (another mod). A game Parsek leaves alone keeps stock behaviour.
    /// </summary>
    [HarmonyPatch(typeof(HackGravity), "SetGravityFactor")]
    internal static class HackGravityPatch
    {
        static void Prefix(ref double factor)
        {
            if (!GravityHackDetector.IsHackedFactor(factor)) return;
            if (ParsekGameModeGate.CheckInert("HackGravityPatch.Prefix")) return; // S9 game-mode gate
            ParsekLog.Info(GravityHackDetector.Tag, GravityHackDetector.FormatHeldWriteLine(factor));
            factor = GravityHackDetector.ResolveAppliedFactor(true, factor);
        }
    }

    /// <summary>
    /// Refuses the Hack Gravity toggle in a Parsek game (owner ruling 2026-12-07): stock's
    /// <c>OnToggleChanged(true)</c> would apply the slider's factor and set the hack flag; here
    /// it is skipped, the toggle is set back off without firing again, the slider and Reset
    /// stay disabled, and the player gets one Info line and one screen message. Turning the
    /// toggle off runs stock's own code.
    /// </summary>
    [HarmonyPatch(typeof(HackGravity), "OnToggleChanged")]
    internal static class HackGravityTogglePatch
    {
        static bool Prefix(HackGravity __instance, bool state)
        {
            if (!state) return true;
            if (ParsekGameModeGate.CheckInert("HackGravityTogglePatch.Prefix")) return true; // S9 game-mode gate
            if (!GravityHackDetector.ShouldRefuseToggle(true, state)) return true;
            if (__instance != null)
            {
                if (__instance.toggle != null) __instance.toggle.SetIsOnWithoutNotify(false);
                if (__instance.factorSlider != null) __instance.factorSlider.interactable = false;
                if (__instance.resetButton != null) __instance.resetButton.interactable = false;
            }
            Refuse("toggle", __instance != null && __instance.factorSlider != null
                ? __instance.factorSlider.value : double.NaN);
            return false;
        }

        internal static void Refuse(string control, double requested)
        {
            ParsekLog.Info(GravityHackDetector.Tag, GravityHackDetector.FormatRefusedLine(control, requested));
            ParsekLog.ScreenMessage(GravityHackDetector.RefusedScreenMessage,
                GravityHackDetector.RefusedScreenMessageSeconds);
        }
    }

    /// <summary>
    /// Refuses a Hack Gravity slider move off 1.0 in a Parsek game (owner ruling 2026-12-07):
    /// stock's <c>OnSliderChanged</c> would apply the value at once. The slider is disabled
    /// while the toggle is off, so this answers a move made some other way; the slider is put
    /// back to 1.0 without firing again, with one Info line and one screen message.
    /// </summary>
    [HarmonyPatch(typeof(HackGravity), "OnSliderChanged")]
    internal static class HackGravitySliderPatch
    {
        static bool Prefix(HackGravity __instance, float value)
        {
            if (!GravityHackDetector.IsHackedFactor(value)) return true;
            if (ParsekGameModeGate.CheckInert("HackGravitySliderPatch.Prefix")) return true; // S9 game-mode gate
            if (!GravityHackDetector.ShouldRefuseSlider(true, value)) return true;
            if (__instance != null && __instance.factorSlider != null)
                __instance.factorSlider.SetValueWithoutNotify(1f);
            HackGravityTogglePatch.Refuse("slider", value);
            return false;
        }
    }
}
