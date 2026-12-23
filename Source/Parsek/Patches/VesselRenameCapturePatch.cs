using System;
using System.Reflection;
using HarmonyLib;
using KSP.UI.Screens;

namespace Parsek.Patches
{
    /// <summary>
    /// Captures a stock player rename (design-vessel-and-mission-names.md 7.1): the stock rename
    /// dialog's accept callback. Decompiled (KSP 1.12.5 Assembly-CSharp.dll):
    /// <code>
    /// private void onVesselRenameAccept(string newVesselName, VesselType newVesselType) {
    ///   if (!IsValidVesselName(newVesselName)) return;
    ///   string from = vesselName;
    ///   vesselName = newVesselName; vesselType = newVesselType;
    ///   if (vesselNamedBy != null) { vesselNamedBy.vesselNaming.vesselName = newVesselName; ... }
    ///   GameEvents.onVesselRename.Fire(new HostedFromToAction&lt;Vessel, string&gt;(this, from, vesselName));
    ///   onVesselRenameDismiss();
    /// }
    /// </code>
    /// Reached from the PAW "Rename Vessel" (ModuleCommand, KerbalEVA) and the map / Tracking
    /// Station vessel info header. Stock fires <c>onVesselRename</c> INSIDE the body (and also
    /// from part-naming automation and as a from == to UI ping), so Parsek never listens to that
    /// event: the Prefix keeps the name the vessel had and the Postfix compares it with the name
    /// after the body ran. The type the Prefix keeps is the one stock's dialog opened with
    /// (<c>VesselRenameDialog.Spawn</c> copies <c>v.vesselType</c>), so a type is recorded only
    /// when the accept moved it off that (ruling 11); a name-only accept records no type.
    /// </summary>
    [HarmonyPatch]
    internal static class VesselRenameAcceptCapturePatch
    {
        private static bool missLogged;

        /// <summary>What the Prefix saw: the name and type before the body, and whether the
        /// accept was a ghost's (routed, body skipped).</summary>
        internal sealed class AcceptState
        {
            internal string Name;
            internal VesselType Type;
            internal bool GhostRouted;
        }

        internal static MethodBase ResolveTargetMethodForTesting()
            => AccessTools.Method(typeof(Vessel), "onVesselRenameAccept", new[] { typeof(string), typeof(VesselType) });

        static bool Prepare()
        {
            if (ResolveTargetMethodForTesting() != null) return true;
            if (!missLogged)
            {
                missLogged = true;
                ParsekLog.Warn("VesselNames",
                    "Vessel.onVesselRenameAccept(string, VesselType) not found - stock rename dialog renames will not be captured; Parsek renames and the load re-apply still work");
            }
            return false;
        }

        static MethodBase TargetMethod() => ResolveTargetMethodForTesting();

        /// <summary>
        /// Keeps the name and type the vessel had. For a ghost map vessel (design 7.12, ruling
        /// 11) the accept is a rename of the SHIP the ghost replays: the body is skipped (it
        /// would rename and retype the ghost ProtoVessel itself), the accept is recorded through
        /// <see cref="VesselNameGhostRename.OnGhostRenameAccepted"/>, which refreshes the ghost
        /// protos in place (<see cref="GhostMapPresence.RefreshGhostProtoNamesAndTypes"/>) and then
        /// removes the <c>vesselRenameDialog</c> control lock the skipped body would have removed.
        /// </summary>
        static bool Prefix(Vessel __instance, string newVesselName, VesselType newVesselType, out AcceptState __state)
        {
            __state = new AcceptState();
            if (__instance == null) return true;
            __state.Name = __instance.vesselName;
            __state.Type = __instance.vesselType;
            bool ghost = GhostMapPresence.IsGhostMapVessel(__instance.persistentId);
            if (!ghost) return true;
            bool inert = ParsekGameModeGate.CheckInert("VesselRenameAcceptCapturePatch.Prefix");
            if (!VesselNameGhostRename.ShouldRouteAccept(ghost, inert)) return true;
            __state.GhostRouted = true;
            VesselNameGhostRename.OnGhostRenameAccepted(__instance.persistentId, __instance.vesselName,
                __instance.vesselType, newVesselName, newVesselType,
                () => GhostMapPresence.RefreshGhostProtoNamesAndTypes("ghost-rename"), out _);
            // A rival's ghost replays no recording of this game, so the accept recorded nothing.
            string refused = ForeignLaneGhostRefusal.RefusedText(__instance.persistentId, __instance.vesselName, "renamed", null);
            if (refused != null)
                ScreenMessages.PostScreenMessage(refused, 5f, ScreenMessageStyle.UPPER_CENTER);
            return false;
        }

        static void Postfix(Vessel __instance, AcceptState __state)
        {
            if (__state != null && __state.GhostRouted) return;
            if (ParsekGameModeGate.CheckInert("VesselRenameAcceptCapturePatch.Postfix")) return;
            VesselNameLiveSync.OnStockRenameAccepted(__instance, __state?.Name, VesselNameSource.StockDialog,
                __state != null ? (VesselType?)__state.Type : null);
        }
    }

    /// <summary>
    /// Opens the stock rename dialog on a ghost's SHIP (design 7.12, ruling 11): the bare name
    /// (no "Ghost: " prefix) and the ship's current type, instead of the ghost ProtoVessel's own
    /// name. Decompiled (KSP 1.12.5 Assembly-CSharp.dll):
    /// <code>
    /// public static VesselRenameDialog Spawn(Vessel v, Callback&lt;string, VesselType&gt; onAccept,
    ///     Callback onDismiss, bool allowTypeChange, VesselType lowestType) {
    ///   ... component.vesselName = v.vesselName; component.vesselType = v.vesselType;
    ///   component.allowTypeChange = allowTypeChange; ... return component; }
    /// protected void Start() { if (allowTypeChange) { ToggleSetup(...) per type ...; debris or
    ///   space object toggle } else typeIconsGroup hidden; nameField.text = vesselName; ... }
    /// </code>
    /// Spawn only stores the fields; <c>Start</c> (next frame) builds the controls from them, so
    /// the Postfix sets the private <c>vesselName</c> / <c>vesselType</c> / <c>allowTypeChange</c>,
    /// and the <c>Start</c> Postfix hides the debris, space object and deployed science buttons on
    /// a ghost's dialog: a ghost never offers a kind a chosen type never lands on.
    /// </summary>
    [HarmonyPatch]
    internal static class VesselRenameDialogGhostSeedPatch
    {
        private static bool missLogged;
        private static bool fieldMissLogged;

        // The dialog this patch seeded for a ghost, so its Start hides the refused type buttons.
        private static VesselRenameDialog seededGhostDialog;

        internal static MethodBase ResolveTargetMethodForTesting()
            => AccessTools.Method(typeof(VesselRenameDialog), "Spawn",
                new[] { typeof(Vessel), typeof(Callback<string, VesselType>), typeof(Callback), typeof(bool), typeof(VesselType) });

        internal static MethodBase ResolveStartMethodForTesting()
            => AccessTools.Method(typeof(VesselRenameDialog), "Start");

        /// <summary>The private fields the Postfixes write, by their decompiled names.</summary>
        internal static readonly string[] SeedFieldNames = { "vesselName", "vesselType", "allowTypeChange" };

        /// <summary>The type buttons hidden on a ghost's dialog (refused kinds), by their decompiled names.</summary>
        internal static readonly string[] HiddenToggleFieldNames = { "toggleDebris", "toggleSpaceObj", "toggleDeployedScience" };

        static bool Prepare()
        {
            if (ResolveTargetMethodForTesting() != null && ResolveStartMethodForTesting() != null) return true;
            if (!missLogged)
            {
                missLogged = true;
                ParsekLog.Warn("VesselNames",
                    "VesselRenameDialog.Spawn / Start not found - a ghost's rename dialog opens on the ghost's own name; the accept still renames the ship");
            }
            return false;
        }

        static MethodBase TargetMethod() => ResolveTargetMethodForTesting();

        static void Postfix(VesselRenameDialog __result, Vessel v)
        {
            try
            {
                SeedGhostDialog(__result, v);
            }
            catch (Exception ex)
            {
                ParsekLog.Warn("VesselNames", "Ghost rename dialog seed threw: " + ex.GetType().Name + ": " + ex.Message);
            }
        }

        /// <summary>Called by <see cref="VesselRenameDialogGhostStartPatch"/> once the dialog built its controls.</summary>
        internal static void OnDialogStarted(VesselRenameDialog dialog)
        {
            try
            {
                HideRefusedTypeButtons(dialog);
            }
            catch (Exception ex)
            {
                ParsekLog.Warn("VesselNames", "Ghost rename dialog start threw: " + ex.GetType().Name + ": " + ex.Message);
            }
        }

        private static void SeedGhostDialog(VesselRenameDialog dialog, Vessel v)
        {
            if (dialog == null || v == null) return;
            if (!GhostMapPresence.IsGhostMapVessel(v.persistentId)) return;
            if (ParsekGameModeGate.CheckInert("VesselRenameDialogGhostSeedPatch.Postfix")) return;
            FieldInfo nameField = AccessTools.Field(typeof(VesselRenameDialog), SeedFieldNames[0]);
            FieldInfo typeField = AccessTools.Field(typeof(VesselRenameDialog), SeedFieldNames[1]);
            FieldInfo allowField = AccessTools.Field(typeof(VesselRenameDialog), SeedFieldNames[2]);
            if (nameField == null || typeField == null || allowField == null)
            {
                if (!fieldMissLogged)
                {
                    fieldMissLogged = true;
                    ParsekLog.Warn("VesselNames", "VesselRenameDialog fields not found - a ghost's rename dialog opens on the ghost's own name");
                }
                return;
            }
            // Built only once the dialog can take it: the seed is remembered as what the dialog
            // opened with, and the accept records a type only when the player moved off it.
            GhostRenameDialogSeed seed = VesselNameGhostRename.BuildDialogSeedForGhost(v.persistentId, v.vesselName, v.vesselType);
            nameField.SetValue(dialog, seed.Name);
            typeField.SetValue(dialog, seed.Type);
            if (!seed.AllowTypeChange) allowField.SetValue(dialog, false);
            seededGhostDialog = dialog;
            ParsekLog.Info("VesselNames", "Ghost rename dialog seeded: pid=" + v.persistentId +
                " ghost='" + (v.vesselName ?? "") + "' -> '" + seed.Name + "' type=" + seed.Type +
                (seed.TypeKnown ? "" : " (type unknown)") +
                " typeButtons=" + (seed.AllowTypeChange ? "shown" : "hidden"));
        }

        private static void HideRefusedTypeButtons(VesselRenameDialog dialog)
        {
            if (dialog == null || !ReferenceEquals(dialog, seededGhostDialog)) return;
            seededGhostDialog = null;
            int hidden = 0;
            foreach (string fieldName in HiddenToggleFieldNames)
            {
                FieldInfo f = AccessTools.Field(typeof(VesselRenameDialog), fieldName);
                // TypeButton is a plain [Serializable] class whose gameObject is its toggle's.
                if (f?.GetValue(dialog) is TypeButton button && button.toggle != null
                    && button.gameObject.activeSelf)
                {
                    button.gameObject.SetActive(false);
                    hidden++;
                }
            }
            ParsekLog.Verbose("VesselNames", "Ghost rename dialog: refused-kind type buttons hidden=" + hidden);
        }
    }

    /// <summary>
    /// The <c>Start</c> half of <see cref="VesselRenameDialogGhostSeedPatch"/>: stock's
    /// <c>protected void Start()</c> builds the type buttons from the seeded fields, then this
    /// Postfix hides the refused kinds on the one dialog the seed patch seeded for a ghost.
    /// </summary>
    [HarmonyPatch]
    internal static class VesselRenameDialogGhostStartPatch
    {
        static bool Prepare() => VesselRenameDialogGhostSeedPatch.ResolveStartMethodForTesting() != null;

        static MethodBase TargetMethod() => VesselRenameDialogGhostSeedPatch.ResolveStartMethodForTesting();

        static void Postfix(VesselRenameDialog __instance)
        {
            VesselRenameDialogGhostSeedPatch.OnDialogStarted(__instance);
        }
    }

    /// <summary>
    /// Captures a stock part naming accept that renames the vessel (design 7.1). Decompiled
    /// (KSP 1.12.5):
    /// <code>
    /// private void onVesselNamingAccept(string newVesselName, VesselType newVesselType, int newPriority) {
    ///   if (!Vessel.IsValidVesselName(newVesselName)) return;
    ///   if (vesselNaming == null) vesselNaming = new VesselNaming();
    ///   vesselNaming.vesselName = newVesselName; ...type...; vesselNaming.namingPriority = newPriority;
    ///   RefreshVesselNamingPAWDisplay();
    ///   GameEvents.onPartVesselNamingChanged.Fire(this);   // Vessel.UpdateVesselNaming, synchronous
    ///   onVesselNamingDismiss();
    /// }
    /// </code>
    /// The vessel is renamed (synchronously, inside the body) only when this part became the
    /// priority naming part; a naming that only pre-sets a future split name leaves the vessel
    /// name alone and records nothing (the child captures it when it separates). No vessel in
    /// the editor.
    /// </summary>
    [HarmonyPatch]
    internal static class PartVesselNamingAcceptCapturePatch
    {
        private static bool missLogged;

        internal static MethodBase ResolveTargetMethodForTesting()
            => AccessTools.Method(typeof(Part), "onVesselNamingAccept",
                new[] { typeof(string), typeof(VesselType), typeof(int) });

        static bool Prepare()
        {
            if (ResolveTargetMethodForTesting() != null) return true;
            if (!missLogged)
            {
                missLogged = true;
                ParsekLog.Warn("VesselNames",
                    "Part.onVesselNamingAccept(string, VesselType, int) not found - stock part namings will not be captured; Parsek renames and the load re-apply still work");
            }
            return false;
        }

        static MethodBase TargetMethod() => ResolveTargetMethodForTesting();

        static void Prefix(Part __instance, out VesselRenameAcceptCapturePatch.AcceptState __state)
        {
            Vessel v = __instance != null ? __instance.vessel : null;
            __state = new VesselRenameAcceptCapturePatch.AcceptState
            {
                Name = v != null ? v.vesselName : null,
                Type = v != null ? v.vesselType : VesselType.Unknown,
            };
        }

        static void Postfix(Part __instance, VesselRenameAcceptCapturePatch.AcceptState __state)
        {
            if (ParsekGameModeGate.CheckInert("PartVesselNamingAcceptCapturePatch.Postfix")) return;
            Vessel v = __instance != null ? __instance.vessel : null;
            if (v == null) return;
            VesselNameLiveSync.OnStockRenameAccepted(v, __state?.Name, VesselNameSource.StockPartNaming,
                __state != null && __state.Name != null ? (VesselType?)__state.Type : null);
        }
    }
}
