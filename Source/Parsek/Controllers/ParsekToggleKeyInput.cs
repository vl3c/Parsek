using System;
using System.Collections.Generic;
using System.Reflection;
using System.Runtime.CompilerServices;
using UnityEngine;
using UnityEngine.EventSystems;

namespace Parsek
{
    /// <summary>What one press of the Parsek menus key does.</summary>
    internal enum ToggleKeyOutcome
    {
        /// <summary>The key was not pressed this frame.</summary>
        None,
        /// <summary>The press opens or closes the menus, as a toolbar click does.</summary>
        Toggle,
        /// <summary>The scene has no Parsek toolbar button (an inert game mode).</summary>
        SkipNoToolbar,
        /// <summary>A text field has the keyboard: the key is a typed letter.</summary>
        SkipTextField,
        /// <summary>The stock pause menu is open.</summary>
        SkipPauseMenu,
        /// <summary>The game's UI is hidden with F2, like the toolbar button.</summary>
        SkipUiHidden,
        /// <summary>A kerbal on EVA is flown and the key is also stock's Deploy Parachute
        /// key: stock keeps it (owner ruling 2026-12-14).</summary>
        SkipEvaParachute,
        /// <summary>An installed mod uses the key for the kerbal the player is with: KSP Tethers
        /// on EVA, FreeIva in the cabin view. The mod keeps it there.</summary>
        SkipModKey,
    }

    /// <summary>
    /// The live half of the Parsek menus key (<see cref="ParsekKeyBindings.TOGGLE_MENUS"/>):
    /// read once per frame by the scene hosts that own a Parsek toolbar button (flight and
    /// map view, the Space Center), where a press does what a click on that button does.
    /// The pure decision is <see cref="Decide"/>.
    /// </summary>
    internal static class ParsekToggleKeyInput
    {
        private const string Tag = ParsekKeyBindings.Tag;

        /// <summary>
        /// Pure: the outcome of this frame. A press is ignored while the player types into a
        /// text field (Parsek's own or a stock one), while the pause menu is open, while F2
        /// hides the game's UI, and while a kerbal on EVA is flown and the key is also stock's
        /// "Deploy Parachute" key, or a mod's key for that kerbal
        /// (<paramref name="modUsesKeyHere"/>, <see cref="ModSharedKeys"/>).
        /// </summary>
        internal static ToggleKeyOutcome Decide(bool pressed, bool hasToolbar, bool textFieldFocused,
            bool pauseMenuOpen, bool uiHidden, bool evaKerbalFlown, bool sharesEvaParachuteKey,
            bool modUsesKeyHere = false)
        {
            if (!pressed)
                return ToggleKeyOutcome.None;
            if (!hasToolbar)
                return ToggleKeyOutcome.SkipNoToolbar;
            if (textFieldFocused)
                return ToggleKeyOutcome.SkipTextField;
            if (pauseMenuOpen)
                return ToggleKeyOutcome.SkipPauseMenu;
            if (uiHidden)
                return ToggleKeyOutcome.SkipUiHidden;
            if (evaKerbalFlown && sharesEvaParachuteKey)
                return ToggleKeyOutcome.SkipEvaParachute;
            if (modUsesKeyHere)
                return ToggleKeyOutcome.SkipModKey;
            return ToggleKeyOutcome.Toggle;
        }

        /// <summary>
        /// Reads the key for this frame and decides. Cheap when the key is not pressed (one
        /// binding read). A skipped press is logged here; on <see cref="ToggleKeyOutcome.Toggle"/>
        /// the host opens the menus through its toolbar button (a click's own path) or closes
        /// them with every Parsek window (the main window's Close path), then calls
        /// <see cref="LogToggle"/>.
        /// </summary>
        internal static ToggleKeyOutcome ProcessFrame(string scene, bool hasToolbar, bool uiHidden, bool inFlight)
        {
            KeyBinding binding = ParsekKeyBindings.Current;
            if (!ParsekKeyBindings.IsBound(binding) || !ReadKeyDown(binding))
                return ToggleKeyOutcome.None;

            bool evaKerbalFlown = inFlight && IsEvaKerbalFlown();
            bool sharesParachuteKey = evaKerbalFlown
                && ParsekKeyBindings.SharesKey(binding, GameSettings.EVA_ChuteDeploy);
            bool textFieldFocused = ImguiTextFieldFocus.IsFocused(ReadKeyboardControl(), ReadFrameCount())
                || IsUguiTextFieldFocused();
            bool pauseMenuOpen = inFlight ? PauseMenuGate.IsPauseMenuOpen() : IsKscPauseMenuOpen();

            ToggleKeyOutcome outcome = Decide(true, hasToolbar, textFieldFocused, pauseMenuOpen,
                uiHidden, evaKerbalFlown, sharesParachuteKey,
                inFlight && ModSharedKeys.UsesKeyHere(binding, evaKerbalFlown));
            if (outcome != ToggleKeyOutcome.Toggle)
                ParsekLog.Verbose(Tag, "Parsek menus key ignored: scene=" + (scene ?? "?")
                    + " key=" + ParsekKeyBindings.Describe(binding) + " reason=" + outcome);
            return outcome;
        }

        /// <summary>One line per applied press, after the host opened or closed the menus.</summary>
        internal static void LogToggle(string scene, bool wasShown, bool shownNow)
        {
            ParsekLog.Info(Tag, "Parsek menus key pressed: scene=" + (scene ?? "?")
                + " key=" + ParsekKeyBindings.Describe(ParsekKeyBindings.Current)
                + " menus=" + (wasShown ? "closed" : "opened")
                + (shownNow == !wasShown ? "" : " (window state did not follow)"));
        }

        [MethodImpl(MethodImplOptions.NoInlining)]
        private static int ReadKeyboardControl() => GUIUtility.keyboardControl;

        [MethodImpl(MethodImplOptions.NoInlining)]
        private static int ReadFrameCount() => Time.frameCount;

        [MethodImpl(MethodImplOptions.NoInlining)]
        private static bool ReadKeyDown(KeyBinding binding) => binding.GetKeyDown();

        [MethodImpl(MethodImplOptions.NoInlining)]
        private static bool IsEvaKerbalFlown()
        {
            try
            {
                Vessel active = FlightGlobals.ActiveVessel;
                return active != null && active.isEVA;
            }
            catch (Exception)
            {
                return false;
            }
        }

        [MethodImpl(MethodImplOptions.NoInlining)]
        private static bool IsKscPauseMenuOpen()
        {
            try
            {
                return KSCPauseMenu.Instance != null;
            }
            catch (Exception)
            {
                return false;
            }
        }

        // Per component type: its public bool isFocused property, or null when it has none.
        // Stock's text fields are TextMeshPro TMP_InputField, which Parsek does not reference,
        // so the property is found by name (UnityEngine.UI.InputField has the same one).
        private static readonly Dictionary<Type, PropertyInfo> isFocusedByType = new Dictionary<Type, PropertyInfo>();

        /// <summary>
        /// Whether the selected uGUI object is a text field with the caret in it. A selected
        /// button does not count (a toolbar click leaves its button selected).
        /// </summary>
        [MethodImpl(MethodImplOptions.NoInlining)]
        private static bool IsUguiTextFieldFocused()
        {
            try
            {
                EventSystem system = EventSystem.current;
                GameObject selected = system != null ? system.currentSelectedGameObject : null;
                if (selected == null)
                    return false;
                Component[] components = selected.GetComponents<Component>();
                for (int i = 0; i < components.Length; i++)
                {
                    Component c = components[i];
                    if (c == null)
                        continue;
                    PropertyInfo focused = FocusedProperty(c.GetType());
                    if (focused != null && focused.GetValue(c, null) is bool b && b)
                        return true;
                }
                return false;
            }
            catch (Exception ex)
            {
                ParsekLog.VerboseRateLimited(Tag, "ugui-focus-probe-failure",
                    "uGUI text field probe failed: " + ex.GetType().Name + ": " + ex.Message, 5.0);
                return false;
            }
        }

        private static PropertyInfo FocusedProperty(Type type)
        {
            if (isFocusedByType.TryGetValue(type, out PropertyInfo cached))
                return cached;
            PropertyInfo p = type.GetProperty("isFocused", BindingFlags.Public | BindingFlags.Instance);
            if (p != null && (p.PropertyType != typeof(bool) || p.GetIndexParameters().Length != 0))
                p = null;
            isFocusedByType[type] = p;
            return p;
        }
    }
}
