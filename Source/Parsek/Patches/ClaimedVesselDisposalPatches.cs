using System;
using HarmonyLib;
using KSP.UI.Screens;
using UnityEngine.UI;

namespace Parsek.Patches
{
    /// <summary>
    /// GC-2 hooks of <see cref="ClaimedVesselDisposalGate"/> outside flight.
    ///
    /// <para>Tracking Station: decompiled <c>SpaceTracking.SetVessel(Vessel, bool)</c> and
    /// <c>unlockUI()</c> (KSP 1.12.5) are where stock unlocks the Fly / Recover / Delete
    /// buttons, so both postfixes re-grey them for a held vessel; the click-blocks are the
    /// <c>OnRecoverConfirm</c> / <c>OnVesselDeleteConfirm</c> prefixes in
    /// <see cref="GhostTrackingRecoverPatch"/> / <see cref="GhostTrackingDeletePatch"/>, which call
    /// <see cref="RefuseTrackingStationDisposal"/>, and the <c>FlyVessel</c> prefix in
    /// <see cref="GhostTrackingFlyPatch"/>, which calls <see cref="RefuseFly"/>.</para>
    ///
    /// <para>Fly (owner ruling 2026-11-30, todo FLY-GATE-CLAIMED-VESSEL): a held vessel's fate
    /// is sealed on the timeline, so it is not flown before its chain tip spawns either. A
    /// flight load ghosts it, which would leave the player in an empty scene, and flying it
    /// any other way would let them change or recover it while the tip spawns it again.
    /// Every stock save-and-index Fly is gated by the same predicate as Recover: the Tracking
    /// Station's Fly (button and map-icon double click, both <c>SpaceTracking.FlyVessel</c>),
    /// the Space Center vessel marker's Fly (<c>KSCVesselMarkers.FlyVessel</c>, prefix in
    /// <see cref="KscVesselMarkerFlyPatch"/>), the launch-site dialog's "go to" button
    /// (<c>LaunchSiteFacility.ResumeFlightOnSite</c>,
    /// <see cref="ClaimedVesselLaunchSiteResumePatch"/>) and the alarm dialog's Jump outside
    /// flight (<see cref="AlarmJumpSwitchPatch"/>).</para>
    ///
    /// <para>Space Center: decompiled <c>KSCVesselMarkers.SpawnVesselMarkers</c> builds one
    /// <c>KSCVesselMarker.Create(Vessel, Callback)</c> for every landed or splashed vessel on the
    /// home body (not only those at the KSC), whose Recover button ends in the private
    /// <c>KSCVesselMarkers.RecoverVessel(Vessel)</c>
    /// (<c>ShipConstruction.RecoverVesselFromFlight</c>). The marker greys its own Recover button
    /// with a tooltip reason in a mission that forbids recovery; the postfix does the same for a
    /// held vessel, and the prefix refuses the recovery.</para>
    /// </summary>
    internal static class ClaimedVesselDisposalPatches
    {
        private const string Surface = "Claimed vessel";

        /// <summary>
        /// Greys the Tracking Station's Recover / Delete for the selected vessel when a
        /// committed future flight holds it, with the reason on their tooltips; takes the reason
        /// off again otherwise (stock's own enable logic is left alone). Fly alone is also greyed
        /// for a ship the live Re-Fly refuses to switch to (<see cref="ReFlyFlyReason"/>).
        /// </summary>
        internal static void ApplyTrackingStationButtons(SpaceTracking tracking, string site)
        {
            if (tracking == null) return;
            if (ParsekGameModeGate.CheckInert("ClaimedVesselDisposalPatches." + site)) return;
            Vessel selected = null;
            try
            {
                selected = Traverse.Create(tracking).Field("selectedVessel").GetValue<Vessel>();
            }
            catch (Exception ex)
            {
                ParsekLog.WarnRateLimited(ClaimedVesselDisposalGate.Tag, "ts-selected-read-failed",
                    "Tracking Station selectedVessel read failed: " + ex.GetType().Name + ": " + ex.Message);
            }

            GhostChain claiming = null;
            bool held = selected != null
                && ClaimedVesselDisposalGate.IsHeldLive(selected, site, out claiming);
            string why = held ? ClaimedVesselDisposalGate.HoldSentence(claiming) : null;
            if (held)
            {
                bool changed = Grey(tracking.RecoverButton) | Grey(tracking.DeleteButton);
                if (changed)
                    ClaimedVesselDisposalGate.LogBlocked("Tracking Station Recover/Delete (greyed)",
                        selected.persistentId, selected.vesselName, claiming);
                if (Grey(tracking.FlyButton))
                    ClaimedVesselDisposalGate.LogBlocked("Tracking Station Fly (greyed)",
                        selected.persistentId, selected.vesselName, claiming);
            }
            string flyWhy = held ? why : ReFlyFlyReason(selected, ReFlySwitchGate.PathTrackingStationFly);
            if (flyWhy != null) Grey(tracking.FlyButton);
            StockUiReasonTooltip.Sync(tracking.FlyButton, flyWhy != null, flyWhy, tracking, Surface + " Fly");
            StockUiReasonTooltip.Sync(tracking.RecoverButton, held, why, tracking, Surface + " Recover");
            StockUiReasonTooltip.Sync(tracking.DeleteButton, held, why, tracking, Surface + " Delete");
        }

        /// <summary>
        /// Why a stock Fly outside flight is greyed during a Re-Fly (rewind design 6.11,
        /// "Switching during a session"), null when it stays live. A session is met outside
        /// flight when a save written during it is loaded cold: the load keeps a valid marker.
        /// The click-blocks are the <c>FlyVessel</c> prefixes in <see cref="GhostTrackingFlyPatch"/>
        /// and <see cref="KscVesselMarkerFlyPatch"/>, on the same gate and path. A ghost map
        /// vessel's Fly has its own block.
        /// </summary>
        private static string ReFlyFlyReason(Vessel v, string path)
        {
            if (v == null || GhostMapPresence.IsGhostMapVessel(v.persistentId)) return null;
            return ReFlySwitchGate.GreyReason(v.persistentId, path);
        }

        /// <summary>
        /// The Fly click-block every stock Fly path calls: true when the vessel the Fly would
        /// load is held (the same predicate that greys Recover). Logs the refusal when
        /// <paramref name="log"/>; a sibling prefix that only mirrors the refusal passes false.
        /// </summary>
        internal static bool RefuseFly(Vessel v, string action, bool log)
        {
            if (v == null) return false;
            return RefuseFly(v.persistentId, ClaimedVesselDisposalGate.LiveGuidOf(v), v.vesselName, action, log);
        }

        /// <summary><see cref="RefuseFly(Vessel, string, bool)"/> for the vessel's pid, launch
        /// guid (null when unknown) and name.</summary>
        internal static bool RefuseFly(uint pid, string liveGuid, string vesselName, string action, bool log)
        {
            if (ParsekGameModeGate.CheckInert("ClaimedVesselDisposalPatches." + action)) return false;
            if (!ClaimedVesselDisposalGate.IsHeldLive(pid, liveGuid, action, out GhostChain claiming))
                return false;
            if (log)
                ClaimedVesselDisposalGate.LogBlocked(action, pid, vesselName, claiming);
            return true;
        }

        /// <summary>
        /// The Tracking Station click-block: true (and the confirm dialog dismissed by the caller)
        /// when the vessel the confirm acts on is held.
        /// </summary>
        internal static bool RefuseTrackingStationDisposal(Vessel selected, string action)
        {
            if (selected == null) return false;
            if (ParsekGameModeGate.CheckInert("ClaimedVesselDisposalPatches." + action)) return false;
            if (!ClaimedVesselDisposalGate.IsHeldLive(selected, action, out GhostChain claiming))
                return false;
            ClaimedVesselDisposalGate.LogBlocked("Tracking Station " + action,
                selected.persistentId, selected.vesselName, claiming);
            return true;
        }

        private static bool Grey(Button button)
        {
            if (button == null || !button.interactable) return false;
            button.interactable = false;
            return true;
        }

        [HarmonyPatch(typeof(SpaceTracking), "SetVessel")]
        internal static class TrackingStationSetVesselPostfix
        {
            static void Postfix(SpaceTracking __instance)
            {
                ApplyTrackingStationButtons(__instance, "SetVessel");
            }
        }

        [HarmonyPatch(typeof(SpaceTracking), "unlockUI")]
        internal static class TrackingStationUnlockUiPostfix
        {
            static void Postfix(SpaceTracking __instance)
            {
                ApplyTrackingStationButtons(__instance, "unlockUI");
            }
        }

        [HarmonyPatch(typeof(KSCVesselMarker), nameof(KSCVesselMarker.Create))]
        internal static class KscMarkerCreatePostfix
        {
            static void Postfix(KSCVesselMarker __result, Vessel v)
            {
                if (__result == null || v == null) return;
                if (ParsekGameModeGate.CheckInert("KscMarkerCreatePostfix")) return;
                if (!ClaimedVesselDisposalGate.IsHeldLive(v, "KSC marker", out GhostChain claiming))
                {
                    string reFly = ReFlyFlyReason(v, ReFlySwitchGate.PathKscMarkerFly);
                    Button refused = reFly != null ? ReadMarkerButton(__result, "FlyButton") : null;
                    if (refused == null) return;
                    refused.interactable = false;
                    StockUiReasonTooltip.Sync(refused, true, reFly, __result, Surface + " KSC Fly");
                    return;
                }
                string why = ClaimedVesselDisposalGate.HoldSentence(claiming);
                // Stock greys neither in Create for a held vessel; it greys Recover only in a
                // mission that forbids recovery, and never touches Fly.
                Button recover = ReadMarkerButton(__result, "RecoverButton");
                if (recover != null)
                {
                    recover.interactable = false;
                    StockUiReasonTooltip.Sync(recover, true, why, __result, Surface + " KSC Recover");
                    ClaimedVesselDisposalGate.LogBlocked("KSC marker Recover (greyed)",
                        v.persistentId, v.vesselName, claiming);
                }
                Button fly = ReadMarkerButton(__result, "FlyButton");
                if (fly != null)
                {
                    fly.interactable = false;
                    StockUiReasonTooltip.Sync(fly, true, why, __result, Surface + " KSC Fly");
                    ClaimedVesselDisposalGate.LogBlocked("KSC marker Fly (greyed)",
                        v.persistentId, v.vesselName, claiming);
                }
            }

            private static Button ReadMarkerButton(KSCVesselMarker marker, string field)
            {
                try
                {
                    return Traverse.Create(marker).Field(field).GetValue<Button>();
                }
                catch (Exception ex)
                {
                    ParsekLog.WarnRateLimited(ClaimedVesselDisposalGate.Tag, "ksc-button-read-failed-" + field,
                        "KSC marker " + field + " read failed: " + ex.GetType().Name + ": " + ex.Message);
                    return null;
                }
            }
        }

        [HarmonyPatch(typeof(KSCVesselMarkers), "RecoverVessel", new Type[] { typeof(Vessel) })]
        internal static class KscMarkersRecoverVesselPrefix
        {
            static bool Prefix(Vessel v)
            {
                if (v == null) return true;
                if (ParsekGameModeGate.CheckInert("KscMarkersRecoverVesselPrefix")) return true;
                if (!ClaimedVesselDisposalGate.IsHeldLive(v, "KSC Recover", out GhostChain claiming))
                    return true;
                ClaimedVesselDisposalGate.LogBlocked("KSC marker Recover", v.persistentId, v.vesselName, claiming);
                return false;
            }
        }
    }
}
