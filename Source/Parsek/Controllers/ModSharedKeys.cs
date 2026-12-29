using System;
using System.Reflection;
using System.Runtime.CompilerServices;
using UnityEngine;

namespace Parsek
{
    /// <summary>
    /// The keys two mods read for the kerbal the player is with, and that are Y by default, as the
    /// Parsek menus key is: KSP Tethers clips a line on EVA, FreeIva leaves the seat in the cabin view.
    /// There the press is theirs (<see cref="ToggleKeyOutcome.SkipModKey"/>); the toolbar button still
    /// opens the menus, and a rebind on either side ends the clash. Both keys are the player's own
    /// settings, read by name at the press.
    /// </summary>
    internal static class ModSharedKeys
    {
        private const string Tag = ParsekKeyBindings.Tag;
        private const BindingFlags Members = BindingFlags.Public | BindingFlags.NonPublic
            | BindingFlags.Instance | BindingFlags.Static;

        /// <summary>Whether an installed mod acts on this press, for the kerbal on EVA or in the cabin view.</summary>
        internal static bool UsesKeyHere(KeyBinding binding, bool evaKerbalFlown)
        {
            try
            {
                if (evaKerbalFlown)
                    return !MapView.MapIsEnabled && ParsekKeyBindings.HasKey(binding, TethersKey());
                return IsCabinView() && ParsekKeyBindings.HasKey(binding, FreeIvaKey());
            }
            catch (Exception ex)
            {
                ParsekLog.VerboseRateLimited(Tag, "mod-key-read-failure",
                    "A mod's key could not be read: " + ex.GetType().Name + ": " + ex.Message, 30.0);
                return false;
            }
        }

        [MethodImpl(MethodImplOptions.NoInlining)]
        private static bool IsCabinView()
        {
            CameraManager cameras = CameraManager.Instance;
            return cameras != null && cameras.currentCameraMode == CameraManager.CameraMode.IVA;
        }

        private static KeyCode TethersKey()
        {
            Type settings = LoadedMods.Find("KSPTethers")?.assembly?.GetType("KSPTethers.TetherUserSettings");
            object mine = settings?.GetProperty("Instance", Members)?.GetValue(null, null);
            return mine != null && settings.GetField("toggleKey", Members)?.GetValue(mine) is KeyCode key ? key : KeyCode.None;
        }

        private static KeyCode FreeIvaKey()
        {
            Type settings = LoadedMods.Find("FreeIva")?.assembly?.GetType("FreeIva.Settings");
            return settings?.GetField("UnbuckleKey", Members)?.GetValue(null) is KeyCode key ? key : KeyCode.None;
        }
    }
}
