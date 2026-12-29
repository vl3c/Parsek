using System;
using UnityEngine;

namespace Parsek
{
    /// <summary>
    /// The Parsek key bindings a player sets in the stock Settings screen (Settings > Input,
    /// the tab that holds stock's "Show/Hide Flight UI" row). One today: the key that opens
    /// and closes the Parsek menus, the same as a click on Parsek's toolbar button.
    ///
    /// <para>The stock screen reads and writes a binding through a public static field by
    /// reflection (<c>SettingsControlReflection</c> + <c>AccessorBase</c>), which is why
    /// <see cref="TOGGLE_MENUS"/> is a public static field and this class is public. Stock
    /// saves only its own <c>GameSettings</c> fields to <c>settings.cfg</c>, so the Parsek
    /// binding lives in Parsek's own <c>PluginData/settings.cfg</c>
    /// (<see cref="ParsekSettingsPersistence"/>), written when stock saves its settings
    /// (<c>StockInputSettingsPatches</c>).</para>
    /// </summary>
    public static class ParsekKeyBindings
    {
        internal const string Tag = "ToggleKey";

        /// <summary>The setting name the stock row carries; the accessor patch maps it to
        /// <see cref="TOGGLE_MENUS"/>.</summary>
        internal const string ToggleMenusSettingName = "PARSEK_TOGGLE_MENUS";

        /// <summary>The member expression stock's <c>AccessorBase.Create</c> resolves on this type.</summary>
        internal const string ToggleMenusFieldName = nameof(TOGGLE_MENUS);

        /// <summary>The stock row's label.</summary>
        internal const string ToggleMenusRowTitle = "Show/Hide Parsek";

        /// <summary>The stock key group the row sits under.</summary>
        internal const string GroupTitle = "Parsek";

        /// <summary>The default key: Y. Decompiled KSP 1.12.5 binds no <c>GameSettings</c> key to
        /// Y and reads it only as Ctrl+Y / Cmd+Y redo in the VAB / SPH and the mission editor
        /// (<c>EditorLogic</c>, <c>MissionEditorLogic</c>), scenes with no Parsek window. P was
        /// rejected: it is stock's EVA parachute key; Y is the owner's pick (card 2026-12-14).</summary>
        internal const KeyCode DefaultPrimary = KeyCode.Y;

        /// <summary>
        /// Opens and closes the Parsek menus. Public static because stock's Settings screen
        /// binds it by reflection; everything else reads it through <see cref="Current"/>.
        /// </summary>
        public static KeyBinding TOGGLE_MENUS = CreateDefault();

        private static bool loaded;

        internal static KeyBinding CreateDefault() => new KeyBinding(DefaultPrimary);

        /// <summary>The binding in force, after the stored one is read once.</summary>
        internal static KeyBinding Current
        {
            get
            {
                EnsureLoaded();
                return TOGGLE_MENUS;
            }
        }

        /// <summary>Reads the stored binding once per process; no stored binding keeps the default.</summary>
        internal static void EnsureLoaded()
        {
            if (loaded)
                return;
            loaded = true;
            if (!ParsekSettingsPersistence.TryGetStoredToggleMenusKey(out string primary, out string secondary))
            {
                ParsekLog.Verbose(Tag, "No stored Parsek menus key: using the default " + DefaultPrimary);
                return;
            }
            KeyBinding binding = CreateDefault();
            binding.primary = new KeyCodeExtended(primary);
            binding.secondary = new KeyCodeExtended(secondary);
            TOGGLE_MENUS = binding;
            ParsekLog.Info(Tag, "Parsek menus key loaded: " + Describe(binding));
        }

        /// <summary>
        /// Writes the binding in force to the store. Runs whenever stock saves its own
        /// settings; a never-bound default stays unstored, so a player who only opened the
        /// Settings screen leaves no Parsek key behind.
        /// </summary>
        internal static void Persist(string reason)
        {
            EnsureLoaded();
            KeyBinding binding = TOGGLE_MENUS ?? CreateDefault();
            string primary = KeyText(binding.primary);
            string secondary = KeyText(binding.secondary);
            bool stored = ParsekSettingsPersistence.TryGetStoredToggleMenusKey(
                out string storedPrimary, out string storedSecondary);
            if (!ShouldStore(stored, storedPrimary, storedSecondary, primary, secondary))
                return;
            ParsekSettingsPersistence.RecordToggleMenusKey(primary, secondary);
            ParsekLog.Info(Tag, "Parsek menus key saved: " + primary + "/" + secondary
                + " reason=" + (reason ?? "unknown"));
        }

        /// <summary>
        /// Pure: whether the binding needs writing. A stored binding is rewritten only when it
        /// changed; with none stored, only a binding other than the default is written.
        /// </summary>
        internal static bool ShouldStore(bool stored, string storedPrimary, string storedSecondary,
            string primary, string secondary)
        {
            if (stored)
                return primary != storedPrimary || secondary != storedSecondary;
            return primary != DefaultPrimary.ToString() || secondary != KeyCode.None.ToString();
        }

        /// <summary>Back to the default key (stock's Settings "Reset" runs it before its save).</summary>
        internal static void ResetToDefault(string reason)
        {
            EnsureLoaded();
            TOGGLE_MENUS = CreateDefault();
            ParsekLog.Info(Tag, "Parsek menus key reset to the default " + DefaultPrimary
                + " reason=" + (reason ?? "unknown"));
        }

        internal static string KeyText(KeyCodeExtended key)
            => key == null ? KeyCode.None.ToString() : ParsekSettingsPersistence.NormalizeKeyText(key.ToString());

        internal static string Describe(KeyBinding binding)
            => binding == null ? "<null>" : KeyText(binding.primary) + "/" + KeyText(binding.secondary);

        /// <summary>Pure: whether the binding has any key at all.</summary>
        internal static bool IsBound(KeyBinding binding)
            => binding != null
                && ((binding.primary != null && !binding.primary.isNone)
                    || (binding.secondary != null && !binding.secondary.isNone));

        /// <summary>
        /// Pure: whether <paramref name="binding"/> shares a key with <paramref name="other"/>
        /// (either side against either side; an unbound side never matches).
        /// </summary>
        internal static bool SharesKey(KeyBinding binding, KeyBinding other)
        {
            if (binding == null || other == null)
                return false;
            return SameKey(binding.primary, other.primary)
                || SameKey(binding.primary, other.secondary)
                || SameKey(binding.secondary, other.primary)
                || SameKey(binding.secondary, other.secondary);
        }

        /// <summary>Pure: whether either side of <paramref name="binding"/> is <paramref name="key"/>.</summary>
        internal static bool HasKey(KeyBinding binding, KeyCode key)
            => binding != null && key != KeyCode.None
                && ((binding.primary != null && binding.primary.code == key)
                    || (binding.secondary != null && binding.secondary.code == key));

        private static bool SameKey(KeyCodeExtended a, KeyCodeExtended b)
        {
            if (a == null || b == null || a.isNone || b.isNone)
                return false;
            return string.Equals(a.ToString(), b.ToString(), StringComparison.Ordinal);
        }

        internal static void ResetForTesting()
        {
            TOGGLE_MENUS = CreateDefault();
            loaded = false;
        }
    }
}
