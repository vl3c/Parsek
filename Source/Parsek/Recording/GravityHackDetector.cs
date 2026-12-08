using System;
using System.Globalization;
using System.Reflection;
using System.Runtime.CompilerServices;
using HarmonyLib;
using KSP.UI.Screens.DebugToolbar.Screens.Cheats;

namespace Parsek
{
    /// <summary>
    /// The stock Alt+F12 "Hack Gravity" cheat is refused in a Parsek game (owner ruling
    /// 2026-12-07). Stock keeps the cheat's state on the debug-screen widget
    /// <c>KSP.UI.Screens.DebugToolbar.Screens.Cheats.HackGravity</c> (decompiled KSP 1.12.5):
    /// <c>SetGravityFactor(f)</c> writes <c>GeeASL = original * f</c> on every body and stores
    /// <c>f</c> in the public <c>gravityFactor</c>; the toggle's <c>OnToggleChanged(true)</c>
    /// applies the slider's factor and sets the protected <c>hacked</c> flag, the slider's
    /// <c>OnSliderChanged</c> applies its value, and Reset / toggle off call
    /// <c>SetGravityFactor(1.0)</c>. The state is session-only (never saved).
    ///
    /// <para>Why: an <c>OrbitSegment</c> stores elements, not mu, so an orbit recorded under
    /// factor k replays with its mean motion off by sqrt(k) once gravity is normal again, and
    /// every ghost, spawn and committed flight assumes stock gravity. So in a Parsek game the
    /// toggle and the slider do nothing (<c>HackGravityTogglePatch</c>,
    /// <c>HackGravitySliderPatch</c>: the factor stays 1.0, the toggle is set
    /// back off, one Info line and one screen message per refused attempt), every other
    /// factor write is held at 1.0 (<c>HackGravityPatch</c>), and a hack still
    /// active when Parsek loads (made in a game Parsek leaves alone) is put back to 1.0
    /// through the widget's own Reset and toggle (<see cref="RestoreActiveHack"/>). A mission
    /// or scenario game, where Parsek is inert (<c>ParsekGameModeGate</c>), keeps stock
    /// behaviour.</para>
    /// </summary>
    internal static class GravityHackDetector
    {
        internal const string Tag = "GravityHack";

        /// <summary>Factors within this of 1.0 read as "not hacked" (slider float round-trip).</summary>
        internal const double FactorEpsilon = 1e-6;

        /// <summary>The screen message of a refused toggle or slider move.</summary>
        internal const string RefusedScreenMessage =
            "Hack Gravity is not available in a Parsek game: gravity stays normal";

        internal const float RefusedScreenMessageSeconds = 5f;

        /// <summary>Test seam: replaces the live widget restore; returns how many it restored.</summary>
        internal static Func<string, int> RestoreOverrideForTesting;

        internal static bool IsHackedFactor(double factor)
        {
            if (double.IsNaN(factor) || double.IsInfinity(factor))
                return false;
            return Math.Abs(factor - 1.0) > FactorEpsilon;
        }

        /// <summary>Pure: a toggle change is refused when it turns the cheat on in a Parsek game.</summary>
        internal static bool ShouldRefuseToggle(bool parsekGame, bool state)
        {
            return parsekGame && state;
        }

        /// <summary>Pure: a slider move is refused when it would leave 1.0 in a Parsek game.</summary>
        internal static bool ShouldRefuseSlider(bool parsekGame, double value)
        {
            return parsekGame && IsHackedFactor(value);
        }

        /// <summary>Pure: the factor a gravity write applies (1.0 for a hacked one in a Parsek game).</summary>
        internal static double ResolveAppliedFactor(bool parsekGame, double factor)
        {
            return parsekGame && IsHackedFactor(factor) ? 1.0 : factor;
        }

        /// <summary>Pure: a widget is restored when its factor is off 1.0 or its hack flag is set.</summary>
        internal static bool ShouldRestore(double factor, bool hacked)
        {
            return hacked || IsHackedFactor(factor);
        }

        internal static string FormatRefusedLine(string control, double requested)
        {
            return "Refused the Alt+F12 Hack Gravity " + (control ?? "?")
                + " (requested factor=" + requested.ToString("R", CultureInfo.InvariantCulture)
                + "): the hack is not available in a Parsek game, gravity stays at factor 1"
                + " - recorded orbits store elements, not mu, and replay at stock gravity";
        }

        internal static string FormatHeldWriteLine(double requested)
        {
            return "Held a Hack Gravity factor write at 1 (requested factor="
                + requested.ToString("R", CultureInfo.InvariantCulture)
                + "): the hack is not available in a Parsek game";
        }

        internal static string FormatRestoredLine(string site, double factorBefore, bool hackedBefore)
        {
            return "Gravity hack was active when Parsek loaded (" + (site ?? "?") + "): factor="
                + factorBefore.ToString("R", CultureInfo.InvariantCulture)
                + " hacked=" + (hackedBefore ? "true" : "false")
                + " - restored to factor 1 through the widget's Reset and toggle"
                + " (the hack is not available in a Parsek game)";
        }

        /// <summary>
        /// Called once a Parsek game loads (<c>ParsekScenario.OnAwake</c>, after the game-mode
        /// gate): puts every hacked Hack Gravity widget back to factor 1 through its own
        /// <c>OnResetClick</c> and toggle off, one Info line per widget. Returns how many it
        /// restored (0 when none is hacked or the widget cannot be read, e.g. headless).
        /// </summary>
        internal static int RestoreActiveHack(string site)
        {
            if (RestoreOverrideForTesting != null)
                return RestoreOverrideForTesting(site);
            try
            {
                return RestoreActiveHackCore(site);
            }
            catch (Exception ex)
            {
                ParsekLog.Verbose(Tag, "Gravity hack check at " + (site ?? "?") + " skipped: "
                    + ex.GetType().Name + " (no widget to read)");
                return 0;
            }
        }

        [MethodImpl(MethodImplOptions.NoInlining)]
        private static int RestoreActiveHackCore(string site)
        {
            // Includes the inactive widget of a closed debug screen; the widget prefab
            // itself reads factor 1 and not hacked.
            HackGravity[] widgets = UnityEngine.Resources.FindObjectsOfTypeAll<HackGravity>();
            if (widgets == null)
                return 0;
            int restored = 0;
            for (int i = 0; i < widgets.Length; i++)
            {
                HackGravity w = widgets[i];
                if (w == null)
                    continue;
                bool hacked = ReadHackedFlag(w);
                double factor = w.gravityFactor;
                if (!ShouldRestore(factor, hacked))
                    continue;
                try
                {
                    w.OnResetClick();
                    if (w.toggle != null && w.toggle.isOn)
                        w.toggle.isOn = false; // stock OnToggleChanged(false): SetHack(false), controls off
                    else if (ReadHackedFlag(w))
                        InvokeSetHack(w, false);
                    restored++;
                    ParsekLog.Info(Tag, FormatRestoredLine(site, factor, hacked));
                }
                catch (Exception ex)
                {
                    ParsekLog.Warn(Tag, "Gravity hack restore at " + (site ?? "?") + " failed: factor="
                        + factor.ToString("R", CultureInfo.InvariantCulture) + " "
                        + ex.GetType().Name + ": " + ex.Message);
                }
            }
            return restored;
        }

        // Stock's own members, read by name: the hack flag and the toggle-off path are protected.
        private static bool ReadHackedFlag(HackGravity w)
        {
            FieldInfo hacked = AccessTools.Field(typeof(HackGravity), "hacked");
            return hacked != null && w != null && (bool)hacked.GetValue(w);
        }

        private static void InvokeSetHack(HackGravity w, bool hack)
        {
            MethodInfo setHack = AccessTools.Method(typeof(HackGravity), "SetHack", new[] { typeof(bool) });
            if (setHack != null)
                setHack.Invoke(w, new object[] { hack });
        }

        internal static void ResetForTesting()
        {
            RestoreOverrideForTesting = null;
        }
    }
}
