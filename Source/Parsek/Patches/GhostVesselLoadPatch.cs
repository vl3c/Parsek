using System.Reflection;
using CommNet;
using HarmonyLib;
using KSP.UI.Screens.Mapview;
using UnityEngine;
using UnityEngine.UI;

namespace Parsek.Patches
{
    internal enum GhostMapWatchAction
    {
        Unavailable,
        NoActiveGhost,
        /// <summary>No body reading of the ghost, or a ghost at another body with no far watch in this scene.</summary>
        DifferentBody,
        /// <summary>Past the near watch and the far watch refuses (the ship's safety, design-far-watch.md 12.2).</summary>
        OutOfRange,
        Start,
        Stop,
        Refresh,
    }

    internal static class GhostMapWatchHelper
    {
        /// <summary>
        /// The map ghost menu's Watch action (design-far-watch.md 12.2, step 4).
        /// <paramref name="bodyWatchable"/> is the body half every Watch button reads
        /// (<c>ParsekFlight.IsGhostOnWatchableBody</c>: the ship's body, or any body while a far
        /// watch can run); <paramref name="inRange"/> is the range and safety half
        /// (<c>ParsekFlight.IsGhostWatchableAtRange</c>: today's near watch, or a far start the
        /// ship's safety allows). A ghost at another body or past 200 km is a plain Watch.
        /// </summary>
        internal static GhostMapWatchAction ResolveWatchAction(
            int recordingIndex,
            int watchedRecordingIndex,
            bool hasActiveGhost,
            bool bodyWatchable,
            bool inRange,
            bool toggleIfAlreadyWatching,
            bool rewatching = false)
        {
            if (recordingIndex < 0)
                return GhostMapWatchAction.Unavailable;
            // In a Mission Rewatch only the pause menu leaves (owner rulings 2026-12-01 15:34Z,
            // 2026-12-09 22:50Z): the
            // watched ghost's entry refreshes the focus instead of stopping the watch.
            if (watchedRecordingIndex == recordingIndex)
                return toggleIfAlreadyWatching && !rewatching
                    ? GhostMapWatchAction.Stop
                    : GhostMapWatchAction.Refresh;
            if (!hasActiveGhost)
                return GhostMapWatchAction.NoActiveGhost;
            if (!bodyWatchable)
                return GhostMapWatchAction.DifferentBody;
            if (!inRange)
                return GhostMapWatchAction.OutOfRange;
            return GhostMapWatchAction.Start;
        }

        internal static string GetWatchButtonLabel(GhostMapWatchAction action)
        {
            switch (action)
            {
                case GhostMapWatchAction.Stop:
                    return "Stop Watching";
                case GhostMapWatchAction.Refresh:
                    return "Refresh Watch";
                case GhostMapWatchAction.NoActiveGhost:
                    return "Watch (Inactive)";
                default:
                    // Step 4: the old Too Far and Other SOI labels are a plain Watch,
                    // greyed with its reason as the hover when the far watch refuses.
                    return "Watch";
            }
        }

        /// <summary>
        /// Size passed for each side of a ghost menu's Watch button: stock's "fit the menu"
        /// value. <c>DialogGUIBase.SetupTransformAndLayout</c> (decompiled, KSP 1.12.5) gives a
        /// side of -1 a flexible LayoutElement, so the button spans the dialog's content area
        /// and takes the skin's button height, the same as the string-only Focus and Set As
        /// Target buttons beside it. A fixed width equal to the dialog width instead sets the
        /// button's min / preferred width past the dialog's padding, and it sticks out of the
        /// menu on both sides.
        /// </summary>
        internal const float StockMenuButtonFitSize = -1f;

        internal const string OtherBodyReasonText = "The ghost is in another SOI";
        internal const string TooFarReasonText = "The ghost is out of watch range";

        /// <summary>
        /// The greyed Watch entry's reason (its stock tooltip text, D1): the far watch's own
        /// refusal (the ship's safety) when it gave one, else the body or range line. Empty for
        /// an enabled action.
        /// </summary>
        internal static string GetWatchButtonReason(GhostMapWatchAction action, string farRefusal)
        {
            switch (action)
            {
                case GhostMapWatchAction.OutOfRange:
                    return string.IsNullOrEmpty(farRefusal) ? TooFarReasonText : farRefusal;
                case GhostMapWatchAction.DifferentBody:
                    return OtherBodyReasonText;
                default:
                    return string.Empty;
            }
        }

        /// <summary>The live inputs of <see cref="ResolveWatchAction"/> for one ghost.</summary>
        internal static GhostMapWatchAction ResolveLiveWatchAction(ParsekFlight flight, int recIndex,
            bool toggleIfAlreadyWatching, out string farRefusal)
        {
            farRefusal = null;
            bool hasActiveGhost = flight != null && recIndex >= 0 && flight.HasActiveGhost(recIndex);
            bool bodyWatchable = flight != null && recIndex >= 0 && flight.IsGhostOnWatchableBody(recIndex);
            bool inRange = flight != null && recIndex >= 0 && flight.IsGhostWatchableAtRange(recIndex, out farRefusal);
            return ResolveWatchAction(
                recIndex,
                flight != null ? flight.WatchedRecordingIndex : -1,
                hasActiveGhost,
                bodyWatchable,
                inRange,
                toggleIfAlreadyWatching,
                flight != null && flight.IsRewatchForWatch);
        }

        internal static bool IsWatchActionEnabled(GhostMapWatchAction action)
        {
            return action == GhostMapWatchAction.Start
                || action == GhostMapWatchAction.Stop
                || action == GhostMapWatchAction.Refresh;
        }

        internal static bool TryFocusGhostInMapView(Vessel vessel, string source)
        {
            if (vessel == null
                || PlanetariumCamera.fetch == null
                || !MapView.MapIsEnabled
                || vessel.mapObject == null)
            {
                ParsekLog.Warn("GhostMap",
                    $"Focus failed via {source}: vessel={vessel != null} " +
                    $"camera={PlanetariumCamera.fetch != null} map={MapView.MapIsEnabled} " +
                    $"mapObj={vessel?.mapObject != null}");
                return false;
            }

            PlanetariumCamera.fetch.SetTarget(vessel.mapObject);
            ParsekLog.Info("GhostMap",
                $"Focused map camera on ghost '{vessel.vesselName}' via {source}");
            return true;
        }

        private static void FocusGhostVesselIfAny(Vessel vessel, string source)
        {
            if (vessel == null)
            {
                ParsekLog.Verbose("GhostMap",
                    $"Map focus skipped via {source}: the ghost has no map vessel (marker-only ghost)");
                return;
            }
            TryFocusGhostInMapView(vessel, source);
        }

        /// <summary>
        /// The map Watch entry's click. <paramref name="vessel"/> is the ghost's map ProtoVessel,
        /// or null for a ghost drawn only as a Parsek marker (the flight map marker menu), which
        /// passes its own <paramref name="ghostName"/>; with no vessel there is no map object to
        /// focus, so the refresh and the started watch leave the map camera to the watch itself.
        /// </summary>
        internal static void HandleWatchRequest(
            Vessel vessel,
            int recIndex,
            string source,
            bool toggleIfAlreadyWatching,
            string ghostName = null)
        {
            string vesselName = vessel?.vesselName ?? ghostName ?? "Ghost";
            var flight = ParsekFlight.Instance;
            if (flight == null)
            {
                ScreenMessages.PostScreenMessage(
                    $"<b>{vesselName}</b> is a ghost — it will materialize when its timeline reaches the spawn point.",
                    5f, ScreenMessageStyle.UPPER_CENTER);
                ParsekLog.Info("GhostMap",
                    $"Ghost '{vesselName}' watch unavailable via {source} (flight controller missing, recIndex={recIndex})");
                return;
            }

            string farRefusal;
            GhostMapWatchAction action = ResolveLiveWatchAction(flight, recIndex, toggleIfAlreadyWatching, out farRefusal);

            switch (action)
            {
                case GhostMapWatchAction.Unavailable:
                    ScreenMessages.PostScreenMessage(
                        $"<b>{vesselName}</b> is a ghost — it will materialize when its timeline reaches the spawn point.",
                        5f, ScreenMessageStyle.UPPER_CENTER);
                    ParsekLog.Info("GhostMap",
                        $"Ghost '{vesselName}' watch unavailable via {source} (recIndex={recIndex})");
                    return;

                case GhostMapWatchAction.NoActiveGhost:
                    ScreenMessages.PostScreenMessage(
                        $"<b>{vesselName}</b> — ghost not active yet (recording may be in the future).",
                        5f, ScreenMessageStyle.UPPER_CENTER);
                    ParsekLog.Info("GhostMap",
                        $"Ghost '{vesselName}' watch refused via {source} — no active ghost (recIndex={recIndex})");
                    return;

                case GhostMapWatchAction.DifferentBody:
                    ScreenMessages.PostScreenMessage(
                        $"<b>{vesselName}</b> — ghost is in a different SOI.",
                        5f, ScreenMessageStyle.UPPER_CENTER);
                    ParsekLog.Info("GhostMap",
                        $"Ghost '{vesselName}' watch refused via {source} — different SOI (recIndex={recIndex})");
                    return;

                case GhostMapWatchAction.OutOfRange:
                    ScreenMessages.PostScreenMessage(
                        $"<b>{vesselName}</b> — {GetWatchButtonReason(action, farRefusal)}.",
                        5f, ScreenMessageStyle.UPPER_CENTER);
                    ParsekLog.Info("GhostMap",
                        $"Ghost '{vesselName}' watch refused via {source} — out of range or far watch refused " +
                        $"reason={farRefusal ?? "(none)"} (recIndex={recIndex}) {flight.DescribeWatchEligibilityForLogs(recIndex)}");
                    return;

                case GhostMapWatchAction.Stop:
                    flight.ExitWatchMode(endReason: WatchEndWarp.ReasonPlayerStop);
                    ParsekLog.Info("GhostMap",
                        $"Ghost '{vesselName}' watch stopped via {source} (recIndex={recIndex})");
                    return;

                case GhostMapWatchAction.Refresh:
                    FocusGhostVesselIfAny(vessel, source + " refresh");
                    ParsekLog.Info("GhostMap",
                        $"Ghost '{vesselName}' watch refreshed via {source} (recIndex={recIndex})");
                    return;

                case GhostMapWatchAction.Start:
                    break;
            }

            string beforeFocus = flight.DescribeWatchFocusForLogs();
            flight.EnterWatchMode(recIndex);
            if (flight.WatchedRecordingIndex != recIndex && flight.IsFarWatchStartingFor(recIndex))
            {
                // A far start (design-far-watch.md 12.2): the drone is built and moved to the
                // ghost first, and watch mode is entered after its first write; the map camera
                // redirect (12.1) then puts the map camera on the watched ghost.
                ParsekLog.Info("GhostMap",
                    $"Ghost '{vesselName}' far watch starting via {source} (recIndex={recIndex} state={flight.FarWatch.State})");
                return;
            }
            if (flight.WatchedRecordingIndex != recIndex)
            {
                ParsekLog.Warn("GhostMap",
                    $"Ghost '{vesselName}' watch request via {source} did not enter watch mode " +
                    $"(recIndex={recIndex}) beforeFocus={beforeFocus} afterFocus={flight.DescribeWatchFocusForLogs()}");
                return;
            }

            FocusGhostVesselIfAny(vessel, source + " watch");
            ParsekLog.Info("GhostMap",
                $"Ghost '{vesselName}' watch started via {source} (recIndex={recIndex})");
        }
    }

    /// <summary>
    /// Prevents ghost vessel orbit lines from being clickable in map view (#172).
    /// Ghost orbit lines are visual-only — clicking them should not open the target
    /// popup, because a real vessel might share the same orbit and the click would
    /// be ambiguous. The ghost vessel ICON remains clickable via the
    /// objectNode_OnClick patch below, but only left-click opens the Parsek menu;
    /// right-click (and any other non-left button) is passed through to KSP's
    /// default handler so stock label-pinning still works.
    /// </summary>
    [HarmonyPatch(typeof(OrbitRenderer), nameof(OrbitRenderer.OrbitCast))]
    internal static class GhostOrbitCastPatch
    {
        static bool Prefix(OrbitRenderer __instance, ref bool __result)
        {
            long frameCostT0 = FrameCostProbe.Begin();
            try
            {
                if (__instance.vessel != null
                    && GhostMapPresence.IsGhostOrDroneVessel(__instance.vessel.persistentId))
                {
                    __result = false;
                    return false; // skip original - ghost orbit line not clickable
                }
                return true;
            }
            finally
            {
                FrameCostProbe.End(FrameCostSection.VesselPatches, frameCostT0);
            }
        }
    }


    /// <summary>
    /// The neutral "whose ghost is this" branch of the ghost click patch sites
    /// (<see cref="GhostVesselSwitchPatch"/>, <see cref="GhostTrackingStationSelection.SelectGhost"/>).
    /// A ghost map vessel a foreign lane owns has no entry in the own timeline's stores, so each
    /// site refuses it before its own-store resolution and logs one line naming the site and the
    /// owner. Never taken in single player, where every ghost map vessel is the own timeline's.
    /// Pure: a dictionary lookup and a log line, so the Harmony Prefixes stay free of Unity calls
    /// here.
    /// </summary>
    internal static class ForeignLaneGhostRefusal
    {
        internal const string SiteVesselSwitch = "vessel-switch";
        internal const string SiteTrackingStationSelect = "ts-select";

        /// <summary>
        /// True when a foreign lane owns <paramref name="pid"/>: the caller returns without its
        /// own-timeline path. False for an own-timeline ghost and for a pid that is no ghost.
        /// </summary>
        internal static bool TryRefuse(uint pid, string site)
        {
            if (!GhostMapVessels.TryGetForeignOwner(pid, out GhostMapVesselOwner owner))
                return false;

            ParsekLog.Verbose("GhostMap",
                string.Format(System.Globalization.CultureInfo.InvariantCulture,
                    "foreign-lane ghost {0} pid={1} lane={2} recording={3}",
                    site ?? "(unknown)",
                    pid,
                    owner.LaneId ?? "(none)",
                    owner.RecordingId ?? "(none)"));
            return true;
        }

        /// <summary>
        /// What the screen says when a stock action on a ghost is refused. The own timeline's text
        /// promises that the ghost will materialize or go with its chain; a rival's does neither.
        /// Its name begins with the rival's, so the text need not.
        /// </summary>
        /// <param name="action">What it cannot be: "flown", "deleted", "recovered", "renamed".</param>
        internal static string RefusedText(uint pid, string ghostName, string action, string ownText)
        {
            return GhostMapVessels.TryGetForeignOwner(pid, out _)
                ? "<b>" + GhostMarkerPopup.FormatVesselName(ghostName) + "</b> is a rival's ghost and cannot be " + action + "."
                : ownText;
        }
    }

    /// <summary>
    /// Ghost vessel icon click handling in map view.
    /// Left-click opens the custom ghost menu (Focus / Set Target / Watch; no Set Target in a
    /// Mission Rewatch flight, no Watch on a ghost a foreign lane owns).
    /// Right-click (and any non-left click) is passed through to KSP's default
    /// handler so stock label-pinning still works. Changed from Postfix to Prefix
    /// so we can return false for ghost vessels, preventing KSP's default context
    /// menu from appearing alongside ours on the left-click path (#192).
    /// </summary>
    [HarmonyPatch(typeof(OrbitRendererBase), "objectNode_OnClick")]
    internal static class GhostIconClickPatch
    {
        // Track current popup so we can dismiss on re-click
        private static PopupDialog currentGhostMenu;
        // The committed index and the Watch entry of the menu that stands (read by the seam's
        // FarWatch op=iconmenu / op=iconwatch through the accessors below).
        private static int currentGhostMenuRecordingIndex = -1;
        private static DialogGUIButton currentGhostMenuWatchButton;

        /// <summary>The committed index the standing ghost icon menu was opened for, or -1.</summary>
        internal static int CurrentGhostMenuRecordingIndex =>
            currentGhostMenu != null ? currentGhostMenuRecordingIndex : -1;

        /// <summary>The standing ghost icon menu's Watch entry (the live button), or null.</summary>
        internal static DialogGUIButton CurrentGhostMenuWatchButton =>
            currentGhostMenu != null ? currentGhostMenuWatchButton : null;

        /// <summary>The standing ghost icon menu, or null (read by the in-game cell of the two map menus).</summary>
        internal static PopupDialog CurrentGhostMenuDialog => currentGhostMenu;

        /// <summary>
        /// Returns true when the click-up bitmask represents a left click (either
        /// exactly Left, or a combination that includes Left). Returns true for
        /// None as a defensive default — if the caller can't determine the button,
        /// we preserve the pre-filter behavior of opening our menu. Pure/static
        /// so it can be exercised without a live Unity EventSystem.
        /// </summary>
        internal static bool IsLeftClickFromButtons(Mouse.Buttons btns)
        {
            // Defensive default: no button reported -> preserve current UX.
            if (btns == Mouse.Buttons.None) return true;
            return (btns & Mouse.Buttons.Left) != 0;
        }

        internal static bool TryPassThroughNonLeftClick(Mouse.Buttons btns)
        {
            if (IsLeftClickFromButtons(btns))
                return false;

            ParsekLog.Verbose("GhostMap",
                $"Ghost icon non-left click (button={btns}) — passing through to stock handler for default pin-text");
            return true;
        }

        // Bind by original-argument index so the patch does not depend on KSP's
        // external parameter-name metadata staying exactly "btns".
        static bool Prefix(OrbitRendererBase __instance, [HarmonyArgument(1)] Mouse.Buttons btns)
        {
            if (__instance.vessel == null) return true;
            if (!GhostMapPresence.IsGhostMapVessel(__instance.vessel.persistentId)) return true;
            if (!HighLogic.LoadedSceneIsFlight || !MapView.MapIsEnabled) return true;

            // Button filter: only left-click opens the Parsek menu. Right/middle/etc.
            // fall through to KSP's own objectNode_OnClick so the stock pin-text
            // behavior (toggles MapNode.pinned in the MapNode.OnPointerUp path) fires.
            if (TryPassThroughNonLeftClick(btns))
                return true;

            OpenGhostIconMenu(__instance.vessel, "icon click");
            return false; // skip original — prevent KSP's default context menu
        }

        internal const string FocusLabel = "Focus";
        internal const string SetAsTargetLabel = "Set As Target";

        /// <summary>
        /// Whether the menu offers Set As Target. Not in a Mission Rewatch flight
        /// (docs/dev/design-mission-rewatch.md 12 item 6) and not while a far watch's camera drone
        /// flies: the active vessel is the drone then, stock's <c>SetVesselTarget</c> gives the
        /// target to it, and the hand-back brings the ship back with the target it had.
        /// </summary>
        internal static bool ShowsSetAsTarget(bool rewatchFlight, bool cameraDroneFlies)
        {
            return !rewatchFlight && !cameraDroneFlies;
        }

        /// <summary>
        /// Opens the ghost icon menu for a ghost map vessel (the left click's body, also driven by
        /// the seam's <c>Rewatch op=probe check=ghostmenu</c>). Returns the entries it built.
        /// </summary>
        internal static DialogGUIBase[] OpenGhostIconMenu(Vessel v, string source)
        {
            int recIndex = GhostMapPresence.FindRecordingIndexByVesselPid(v.persistentId);
            string vesselName = v.vesselName ?? "Ghost";
            bool showSetAsTarget = ShowsSetAsTarget(CameraDroneIdentity.RewatchNoShip, CameraDroneIdentity.Exists);
            string currentWatchReason = string.Empty;
            System.Func<GhostMapWatchAction> resolveCurrentWatchAction = () =>
            {
                string farRefusal;
                GhostMapWatchAction a = GhostMapWatchHelper.ResolveLiveWatchAction(
                    ParsekFlight.Instance, recIndex, toggleIfAlreadyWatching: true, out farRefusal);
                currentWatchReason = GhostMapWatchHelper.GetWatchButtonReason(a, farRefusal);
                return a;
            };
            DialogGUIButton watchButton = null;
            DialogGUIButton focusButton = null;

            // Dismiss any existing ghost menu before opening a new one
            DismissCurrentMenu();

            var options = new System.Collections.Generic.List<DialogGUIBase>(3);
            options.Add(
                focusButton = new DialogGUIButton(FocusLabel, () =>
                {
                    currentGhostMenu = null;
                    MapMenuPairPatch.CloseStockMapMenu(FocusLabel);
                    if (PlanetariumCamera.fetch != null && MapView.MapIsEnabled && v.mapObject != null)
                    {
                        PlanetariumCamera.fetch.SetTarget(v.mapObject);
                        ParsekLog.Info("GhostMap", $"Ghost '{vesselName}' focused via menu (recIndex={recIndex})");
                    }
                    else
                    {
                        ParsekLog.Warn("GhostMap", $"Focus failed: camera={PlanetariumCamera.fetch != null} map={MapView.MapIsEnabled} mapObj={v.mapObject != null}");
                    }
                }, () =>
                {
                    // Mission Rewatch (design-mission-rewatch.md 2): a ghost of another mission
                    // is greyed, its reason on the entry's own tooltip (the camera rule refuses it).
                    bool refused = RewatchMapFocusGate.RefusesGhostFocus(recIndex);
                    if (focusButton != null)
                        focusButton.tooltipText = refused ? CameraDroneIdentity.NotWhileRewatchingText : string.Empty;
                    return !refused;
                }, dismissOnSelect: true));
            if (showSetAsTarget)
            {
                options.Add(new DialogGUIButton(SetAsTargetLabel, () =>
                {
                    currentGhostMenu = null;
                    MapMenuPairPatch.CloseStockMapMenu(SetAsTargetLabel);
                    GhostMapPresence.SetGhostMapNavigationTarget(v, recIndex, "icon click");
                }, dismissOnSelect: true));
            }
            // The watch reads the own timeline's flights.
            if (!GhostMapVessels.TryGetForeignOwner(v.persistentId, out _))
                options.Add(
                    watchButton = new DialogGUIButton(() =>
                    {
                        string label = GhostMapWatchHelper.GetWatchButtonLabel(resolveCurrentWatchAction());
                        // The greyed entry's reason as its stock tooltip (D1), refreshed with the
                        // label: DialogGUIBase.Update copies tooltipText to the tooltip each frame.
                        if (watchButton != null)
                            watchButton.tooltipText = currentWatchReason;
                        return label;
                    }, () =>
                    {
                        currentGhostMenu = null;
                        MapMenuPairPatch.CloseStockMapMenu("Watch");
                        GhostMapWatchHelper.HandleWatchRequest(
                            v,
                            recIndex,
                            source: "icon menu",
                            toggleIfAlreadyWatching: true);
                    }, () => GhostMapWatchHelper.IsWatchActionEnabled(resolveCurrentWatchAction()),
                    GhostMapWatchHelper.StockMenuButtonFitSize, GhostMapWatchHelper.StockMenuButtonFitSize,
                    true, (DialogGUIBase[])null));
            DialogGUIBase[] entries = options.ToArray();
            currentGhostMenuRecordingIndex = recIndex;
            currentGhostMenuWatchButton = watchButton;

            // Anchors at (0,0) — matches KSP's MapContextMenu pattern (#196).
            // SpawnPopupDialog forces localPosition=zero after setting anchors;
            // we reposition immediately after using the same approach as stock.
            currentGhostMenu = PopupDialog.SpawnPopupDialog(
                Vector2.zero, Vector2.zero,
                // The name carries the "Parsek" prefix BY CONTRACT, not by convention:
                // TestCommandUiDialog.IsParsekDialogName is how UiAction op=dialog finds
                // the live Parsek popup, and it scans by that prefix rather than by a
                // hand-kept list of spawn sites. Under the old bare "GhostIconMenu" this
                // modal was invisible to the census - op=dialog answered open=false over
                // a popup standing on screen. Guarded by
                // ParsekDialogNamePrefixSourceGateTests.
                new MultiOptionDialog("ParsekGhostIconMenu", "", vesselName,
                    HighLogic.UISkin, 160f, entries),
                persistAcrossScenes: false, skin: HighLogic.UISkin);

            // Reposition to mouse cursor (#196): the shared placement mirrors stock's
            // MapContextMenu.SetupTransform (the flight marker menu and the Tracking Station
            // ghost popup use the same one).
            GhostMarkerPopup.PositionAtCursor(currentGhostMenu, "GhostMap", "Ghost icon menu");

            // Track when the menu was opened so outside-click check can skip a few frames
            menuOpenFrame = Time.frameCount;

            ParsekLog.Verbose("GhostMap",
                $"Ghost icon clicked: '{vesselName}' pid={v.persistentId} recIndex={recIndex} via={source}");
            if (!showSetAsTarget)
                ParsekLog.Verbose("GhostMap",
                    $"Ghost icon menu: Set As Target hidden for '{vesselName}' recIndex={recIndex}: " +
                    (CameraDroneIdentity.RewatchNoShip
                        ? "a Mission Rewatch flight has no ship to target from"
                        : "the far watch's camera drone is the active vessel"));

            return entries;
        }

        /// <summary>
        /// Dismisses the current ghost popup menu if one is open.
        /// Called before opening a new menu and on scene changes.
        /// </summary>
        internal static void DismissCurrentMenu()
        {
            if (currentGhostMenu != null)
            {
                currentGhostMenu.Dismiss();
                currentGhostMenu = null;
            }
        }

        /// <summary>
        /// Frame count when menu was last opened. Outside-click dismissal is delayed
        /// by a few frames to avoid eating the same click that opened the menu or
        /// a button click inside the menu.
        /// </summary>
        private static int menuOpenFrame;

        /// <summary>
        /// Called from ParsekFlight.LateUpdate() to check for outside clicks. Any release closes
        /// the menu, so it must run after the menu's own entries: a stock popup button runs on the
        /// release too (<c>Button.onClick</c>), in the EventSystem's Update, and clears
        /// currentGhostMenu before this LateUpdate reads it.
        /// </summary>
        internal static void CheckOutsideClick()
        {
            if (currentGhostMenu == null) return;

            // Grace period: skip the first 5 frames after opening
            if (Time.frameCount - menuOpenFrame < 5) return;

            if (Input.GetMouseButtonUp(0) || Input.GetMouseButtonUp(1))
            {
                ParsekLog.Verbose("GhostMap",
                    $"Ghost icon menu closed: a click pressed none of its entries (recIndex={currentGhostMenuRecordingIndex})");
                DismissCurrentMenu();
            }
        }
    }

    /// <summary>
    /// Prevents ghost map ProtoVessels from going off rails (unpacking into physics vessels).
    /// Ghost vessels exist only for map presence (orbit lines, tracking station, targeting).
    /// KSP still LOADS their parts inside load distance (made inert by
    /// <see cref="GhostVesselLoadedInertPatch"/>); they must never unpack; the ghost mesh provides the visual representation.
    /// </summary>
    [HarmonyPatch(typeof(Vessel), nameof(Vessel.GoOffRails))]
    internal static class GhostVesselLoadPatch
    {
        static bool Prefix(Vessel __instance)
        {
            if (GhostMapPresence.IsGhostMapVessel(__instance.persistentId))
            {
                LogBlockedOffRails(__instance.persistentId, __instance.vesselName);
                return false; // skip original — keep ghost on rails
            }
            // Belt for the far-watch drone (design-far-watch.md 6.4): one missed hold renewal
            // must not drop the active drone into physics at orbital speed. Keyed on a LIVE
            // drone, so a dead, still-active drone is not refused every frame.
            if (ShouldRefuseDroneOffRails(CameraDrone.Is(__instance), __instance.state == Vessel.State.DEAD))
            {
                ParsekLog.InfoRateLimited("CameraDrone", "drone-offrails-belt",
                    $"Blocked GoOffRails for the far-watch camera drone pid={__instance.persistentId} (hold belt)", 5.0);
                return false;
            }
            return true;
        }

        /// <summary>The drone GoOffRails belt: refuse for a live drone only.</summary>
        internal static bool ShouldRefuseDroneOffRails(bool isDrone, bool isDead)
        {
            return isDrone && !isDead;
        }

        // Extracted so the spam-coalescing contract is testable without a live
        // Unity Vessel. KSP retries GoOffRails on every FixedUpdate while a ghost
        // is in physics range; a raw Verbose here floods at ~117 Hz per ghost
        // (logs/2026-04-26_2357_newest/KSP.log: 2941 lines in 25 s for one PID).
        // VerboseOnChange keyed by pid emits once per ghost, then stays silent.
        internal static void LogBlockedOffRails(uint pid, string vesselName)
        {
            ParsekLog.VerboseOnChange("GhostMap",
                identity: $"block-offrails|{pid}",
                stateKey: vesselName ?? "(null)",
                message: $"Blocked GoOffRails for ghost vessel '{vesselName}' pid={pid}");
        }
    }

    /// <summary>
    /// The belt behind the zeroed load ranges (<see cref="GhostMapLoadPolicy"/>): refuses
    /// <c>Vessel.Load</c> for a ghost map vessel, so a caller that ignores the vessel's own
    /// ranges (a mod that rewrites every vessel's ranges, a direct call) still cannot load
    /// it. The camera drone is not a ghost map vessel and keeps its load path. No game-mode
    /// gate: the ghost pid set is empty when Parsek is inert, so the check is a no-op there.
    /// </summary>
    [HarmonyPatch(typeof(Vessel), nameof(Vessel.Load))]
    internal static class GhostVesselNeverLoadPatch
    {
        static bool Prefix(Vessel __instance)
        {
            if ((object)__instance == null)
                return true;
            uint pid = __instance.persistentId;
            if (!ShouldRefuse(pid))
                return true;
            GhostMapLoadPolicy.LogRefusedLoad(pid, __instance.vesselName);
            // A range mod gave the ghost load ranges again: without zeroing them stock would ask
            // for this load every frame.
            GhostMapLoadPolicy.RestoreNeverLoadRanges(__instance.vesselRanges);
            return false;
        }

        internal static bool ShouldRefuse(uint persistentId)
        {
            return GhostMapLoadPolicy.ShouldRefuseLoad(GhostMapPresence.IsGhostMapVessel(persistentId));
        }
    }

    /// <summary>
    /// Makes a ghost map ProtoVessel physics-inert if KSP ever does instantiate its parts.
    /// A ghost map vessel is never loaded (<see cref="GhostVesselNeverLoadPatch"/> and its
    /// zeroed load ranges), so this is the second belt: if a load gets past both,
    /// <c>protoVessel.LoadObjects()</c> builds the placeholder part with stock tolerances and
    /// live colliders, and a packed part still collides (EX-2 reading 2026-09-23_2103: a
    /// probe broke into 7 debris). The part's renderers are disabled too (todo
    /// GHOST-MARKER-PART-DRAWN). Harmony runs a postfix even when a prefix skipped the
    /// original, so the ghost branch runs only when the vessel really is loaded.
    /// </summary>
    [HarmonyPatch(typeof(Vessel), nameof(Vessel.Load))]
    internal static class GhostVesselLoadedInertPatch
    {
        static void Postfix(Vessel __instance)
        {
            if (__instance == null)
                return;
            if (CameraDrone.Is(__instance))
            {
                // The drone's inert twin: colliders AND renderers off, parts hardened (6.2).
                CameraDrone.MakeInert(__instance, "Vessel.Load");
                return;
            }
            if (!ShouldMakeInert(__instance.persistentId, __instance.loaded))
                return;
            GhostMapPresence.MakeLoadedGhostVesselPhysicsInert(__instance, "Vessel.Load");
        }

        internal static bool ShouldMakeInert(uint persistentId, bool loaded)
        {
            return GhostMapLoadPolicy.ShouldMakeInertAfterLoad(
                GhostMapPresence.IsGhostMapVessel(persistentId), loaded);
        }
    }

    /// <summary>
    /// Prevents ghost map ProtoVessels from registering their own CommNet node.
    /// A ghost's CommNet presence is GhostCommNetManager's free node (antennas derived
    /// from the recorded vessel snapshot, design section 15.6). The map marker is a single
    /// barometer part, so without this patch its CommNetVessel would register a second,
    /// zero-power node for the same ghost.
    /// </summary>
    [HarmonyPatch(typeof(CommNetVessel), "OnStart")]
    internal static class GhostCommNetVesselPatch
    {
        static bool Prefix(CommNetVessel __instance)
        {
            Vessel v = __instance.Vessel;
            if (v != null && GhostMapPresence.IsGhostOrDroneVessel(v.persistentId))
            {
                // Remove self from vessel modules and destroy, same as KSP does
                // for Flag/Debris/Unknown vessels in the original OnStart
                v.vesselModules.Remove(__instance);
                v.connection = null;
                Object.Destroy(__instance);

                ParsekLog.Verbose("GhostMap",
                    $"Suppressed CommNetVessel for ghost '{v.vesselName}' " +
                    $"pid={v.persistentId} — GhostCommNetManager owns the ghost's CommNet node");
                return false;
            }
            return true;
        }
    }

    /// <summary>
    /// Intercepts vessel switching to ghost map ProtoVessels (double-click in map view).
    /// Instead of switching to the ghost (a single barometer part), enters watch mode
    /// for the ghost's recording and focuses the map camera on the ghost vessel.
    /// Uses explicit method targeting because FlightGlobals.SetActiveVessel has two
    /// overloads (Vessel) and (Vessel, bool); the Type[] attribute constructor doesn't
    /// reliably disambiguate with Harmony's CreateClassProcessor.
    /// </summary>
    [HarmonyPatch]
    internal static class GhostVesselSwitchPatch
    {
        static System.Reflection.MethodBase TargetMethod()
        {
            return typeof(FlightGlobals).GetMethod(
                nameof(FlightGlobals.SetActiveVessel),
                new[] { typeof(Vessel) });
        }

        /// <summary>
        /// The site's foreign-lane decision: true for a ghost a foreign lane owns, whose switch
        /// is blocked with a text of its own and no watch request.
        /// </summary>
        internal static bool ShouldRefuseForeignLaneGhost(uint pid)
        {
            return ForeignLaneGhostRefusal.TryRefuse(pid, ForeignLaneGhostRefusal.SiteVesselSwitch);
        }

        static bool Prefix(Vessel v)
        {
            if (v == null || !GhostMapPresence.IsGhostMapVessel(v.persistentId))
                return true;

            if (ShouldRefuseForeignLaneGhost(v.persistentId))
            {
                ScreenMessages.PostScreenMessage(
                    ForeignLaneGhostRefusal.RefusedText(v.persistentId, v.vesselName, "flown", null),
                    5f, ScreenMessageStyle.UPPER_CENTER);
                return false;
            }

            int recIndex = GhostMapPresence.FindRecordingIndexByVesselPid(v.persistentId);
            if (recIndex < 0)
            {
                // Chain ghost — not in the recording-index dict. Show message instead of silently blocking.
                ScreenMessages.PostScreenMessage(
                    $"<b>{v.vesselName}</b> is a ghost vessel — it will materialize when its timeline reaches the spawn point.",
                    5f, ScreenMessageStyle.UPPER_CENTER);
                ParsekLog.Info("GhostMap",
                    $"Blocked SetActiveVessel for chain ghost '{v.vesselName}' pid={v.persistentId}");
                return false;
            }

            var flight = ParsekFlight.Instance;
            if (flight != null || recIndex >= 0)
            {
                GhostMapWatchHelper.HandleWatchRequest(
                    v,
                    recIndex,
                    source: "map double-click",
                    toggleIfAlreadyWatching: false);
            }

            return false;
        }
    }

    /// <summary>
    /// GC-4: refuses <c>FlightGlobals.ForceSetActiveVessel</c> for a ghost map ProtoVessel.
    /// Inside physics range a ghost's map marker is a LOADED vessel, and decompiled stock
    /// <c>VesselSwitching.Update</c> (KSP 1.12.5) collects every loaded vessel that is not the
    /// active one, not a <c>DeployedSciencePart</c> and not a <c>vesselType &lt;= SpaceObject</c>
    /// for the <c>[</c> / <c>]</c> cycle keys, then switches with <c>ForceSetActiveVessel</c>, the
    /// overload <see cref="GhostVesselSwitchPatch"/> does not cover. A ghost marker (a single
    /// barometer part of the recorded vessel type) made active would let stock evaluate
    /// progress nodes and contract parameters on a vessel that does not exist. The refused
    /// switch leaves the active vessel unchanged; stock's cycle then does nothing this press.
    /// </summary>
    [HarmonyPatch]
    internal static class GhostVesselForceSwitchPatch
    {
        static System.Reflection.MethodBase TargetMethod()
        {
            return typeof(FlightGlobals).GetMethod(
                nameof(FlightGlobals.ForceSetActiveVessel),
                new[] { typeof(Vessel) });
        }

        static bool Prefix(Vessel v, ref bool __result)
        {
            if (v == null || !ShouldRefuse(v.persistentId))
                return true;
            __result = false;
            ParsekLog.InfoRateLimited("GhostMap",
                "force-switch-refused-" + v.persistentId.ToString(System.Globalization.CultureInfo.InvariantCulture),
                $"Refused ForceSetActiveVessel to ghost map vessel '{v.vesselName}' pid={v.persistentId} " +
                "(stock vessel cycle or another caller) - a ghost marker is never the active vessel",
                5.0);
            return false;
        }

        /// <summary>The decision: a ghost map ProtoVessel is never made the active vessel.</summary>
        internal static bool ShouldRefuse(uint persistentId)
        {
            return GhostMapPresence.IsGhostMapVessel(persistentId);
        }
    }

    /// <summary>
    /// Prevents ghost vessels from appearing in OrbitTargeter's "Set as Target"
    /// popup (the second click path in map view). OrbitTargeter.TargetCastNodes
    /// is a private method (returns OrbitDriver, out OrbitCastHit parameter) that
    /// checks MapNode hover state for all orbits and creates a MapContextMenu
    /// when it detects a hovered vessel. This postfix nulls the result for ghost
    /// vessels so OrbitTargeter never creates the default KSP target popup for them.
    /// Fixes: KSP's default popup appearing alongside Parsek's ghost menu when
    /// the ghost is in a different SOI from the camera's reference body (#192).
    /// </summary>
    [HarmonyPatch]
    internal static class GhostTargetCastNodesPatch
    {
        static MethodBase TargetMethod()
        {
            // TargetCastNodes has signature: OrbitDriver TargetCastNodes(out OrbitCastHit)
            // Must search all methods since GetMethod with out params is fragile
            var methods = typeof(OrbitTargeter).GetMethods(
                BindingFlags.NonPublic | BindingFlags.Instance);
            for (int i = 0; i < methods.Length; i++)
            {
                if (methods[i].Name == "TargetCastNodes")
                {
                    ParsekLog.Info("GhostMap",
                        $"GhostTargetCastNodesPatch: found TargetCastNodes with {methods[i].GetParameters().Length} params");
                    return methods[i];
                }
            }
            ParsekLog.Warn("GhostMap", "GhostTargetCastNodesPatch: TargetCastNodes not found — patch will not apply");
            return null;
        }

        static void Postfix(ref OrbitDriver __result)
        {
            if (__result != null && __result.vessel != null
                && GhostMapPresence.IsGhostOrDroneVessel(__result.vessel.persistentId))
            {
                ParsekLog.Verbose("GhostMap",
                    $"Suppressed OrbitTargeter.TargetCastNodes for ghost '{__result.vessel.vesselName}'");
                __result = null;
            }
        }
    }
}
