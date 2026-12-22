using System;
using System.Collections.Generic;
using HarmonyLib;
using KSP.UI.Screens.Settings.Controls;

namespace Parsek.Patches
{
    /// <summary>
    /// The Parsek row in the stock Settings screen (Settings > Input, owner request
    /// 2026-12-14): a "Parsek" key group holding "Show/Hide Parsek", the key that opens and
    /// closes the Parsek menus (<see cref="ParsekKeyBindings.TOGGLE_MENUS"/>). The row is a
    /// stock key row: stock's own prefab, its own Primary / Secondary buttons and its own
    /// key-capture window, Apply, Accept, Cancel and Revert. Three hooks make it so, all
    /// verified against the decompiled KSP 1.12.5 code:
    /// <list type="bullet">
    /// <item><c>SettingsInput.Start</c> builds each tab's rows from the serialized
    /// <c>inputSettings</c> tree; a prefix appends the Parsek group to the tab that holds
    /// stock's "Show/Hide Flight UI" row (setting <c>TOGGLE_UI</c>).</item>
    /// <item><c>SettingsControlReflection.GetAccessor</c> resolves a row's setting name on
    /// <c>GameSettings</c>; a prefix resolves the Parsek name on
    /// <see cref="ParsekKeyBindings"/> instead, with stock's own <c>AccessorBase.Create</c>.</item>
    /// <item><c>GameSettings.SaveSettings</c> (Apply, Accept, Reset) writes only stock's
    /// fields; a postfix stores the Parsek key in Parsek's own settings file, and a prefix on
    /// <c>GameSettings.ResetSettings</c> puts the Parsek key back to its default first.</item>
    /// </list>
    /// Install-wide like stock's own bindings, so not gated on the game mode.
    /// </summary>
    internal static class StockInputSettingsPatches
    {
        private const string Tag = ParsekKeyBindings.Tag;

        /// <summary>The stock row the Parsek group is placed beside.</summary>
        internal const string AnchorSettingName = "TOGGLE_UI";

        /// <summary>
        /// Pure: appends the Parsek key group to the tab whose key groups hold
        /// <see cref="AnchorSettingName"/>. Returns the tab's name, or null when no tab holds
        /// it or the Parsek row is already there (a second window over the same tree).
        /// </summary>
        internal static string TryAddParsekGroup(SettingsInput.InputSettings settings)
        {
            if (settings?.tabs == null)
                return null;
            SettingsInput.InputTab target = null;
            for (int i = 0; i < settings.tabs.Length; i++)
            {
                SettingsInput.InputTab tab = settings.tabs[i];
                if (tab?.keyBindings == null)
                    continue;
                if (HasSetting(tab, ParsekKeyBindings.ToggleMenusSettingName))
                    return null;
                if (target == null && HasSetting(tab, AnchorSettingName))
                    target = tab;
            }
            if (target == null)
                return null;

            var group = new SettingsInput.InputGroup
            {
                name = ParsekKeyBindings.GroupTitle,
                useModes = false,
                settings = new[]
                {
                    new SettingsInput.InputSetting
                    {
                        name = ParsekKeyBindings.ToggleMenusRowTitle,
                        settingName = ParsekKeyBindings.ToggleMenusSettingName,
                    },
                },
            };
            var groups = new List<SettingsInput.InputGroup>(target.keyBindings) { group };
            target.keyBindings = groups.ToArray();
            return target.name ?? "";
        }

        private static bool HasSetting(SettingsInput.InputTab tab, string settingName)
        {
            for (int g = 0; g < tab.keyBindings.Length; g++)
            {
                SettingsInput.InputSetting[] rows = tab.keyBindings[g]?.settings;
                if (rows == null)
                    continue;
                for (int r = 0; r < rows.Length; r++)
                {
                    if (rows[r] != null && rows[r].settingName == settingName)
                        return true;
                }
            }
            return false;
        }

        [HarmonyPatch(typeof(SettingsInput), "Start")]
        internal static class AddParsekRowPatch
        {
            static void Prefix(SettingsInput __instance)
            {
                try
                {
                    if (__instance == null)
                        return;
                    ParsekKeyBindings.EnsureLoaded();
                    string tab = TryAddParsekGroup(__instance.inputSettings);
                    if (tab != null)
                        ParsekLog.Info(Tag, "Parsek key row added to the stock Settings input tab '" + tab
                            + "' (window tab '" + (__instance.settingsTab ?? "") + "')");
                }
                catch (Exception ex)
                {
                    ParsekLog.Warn(Tag, "Adding the Parsek key row to the stock Settings failed: "
                        + ex.GetType().Name + ": " + ex.Message);
                }
            }
        }

        [HarmonyPatch(typeof(SettingsControlReflection), "GetAccessor")]
        internal static class ParsekRowAccessorPatch
        {
            static bool Prefix(string settingName, ref AccessorBase __result)
            {
                if (settingName != ParsekKeyBindings.ToggleMenusSettingName)
                    return true;
                ParsekKeyBindings.EnsureLoaded();
                __result = AccessorBase.Create(typeof(ParsekKeyBindings), null, ParsekKeyBindings.ToggleMenusFieldName);
                if (__result == null)
                    ParsekLog.Warn(Tag, "Stock accessor for the Parsek key row resolved nothing");
                return false;
            }
        }

        [HarmonyPatch(typeof(GameSettings), nameof(GameSettings.SaveSettings))]
        internal static class SaveParsekKeyPatch
        {
            static void Postfix()
            {
                try
                {
                    ParsekKeyBindings.Persist("stock-settings-save");
                }
                catch (Exception ex)
                {
                    ParsekLog.Warn(Tag, "Saving the Parsek key failed: " + ex.GetType().Name + ": " + ex.Message);
                }
            }
        }

        [HarmonyPatch(typeof(GameSettings), nameof(GameSettings.ResetSettings))]
        internal static class ResetParsekKeyPatch
        {
            static void Prefix()
            {
                try
                {
                    ParsekKeyBindings.ResetToDefault("stock-settings-reset");
                }
                catch (Exception ex)
                {
                    ParsekLog.Warn(Tag, "Resetting the Parsek key failed: " + ex.GetType().Name + ": " + ex.Message);
                }
            }
        }
    }
}
