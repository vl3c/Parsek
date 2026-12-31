using System.Collections;
using System.Collections.Generic;
using System.Globalization;
using HarmonyLib;
using KSP.UI;
using Parsek.Patches;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.UI;

namespace Parsek.InGameTests
{
    /// <summary>
    /// The live check of todo GHOST-MENU-DEAD-UNDER-ADD-MANEUVER: a replayed ship on the player's own orbit line, its
    /// menu and stock's "Add Maneuver" menu open at once. The ship is a <see cref="MadeUpStation"/> 300 m ahead on the
    /// active vessel's orbit; the stock menu is opened by stock's own <c>OrbitTargeter</c>. An entry counts as
    /// pressable when Unity's own pointer raycast at its middle, the one a mouse press uses, lands on its button.
    /// </summary>
    public class MapMenuPairInGameTest
    {
        private const float WaitSeconds = 30f;
        /// <summary>How near the orbit line stock takes a click for it (<c>OrbitTargeter.LateUpdate</c>).</summary>
        private const float StockClickPixels = 10f;

        [InGameTest(Category = "MapMenus", Scene = GameScenes.FLIGHT,
            Description = "With a ghost's map menu and stock's Add Maneuver menu both open, every entry of both takes a press, and Set As Target targets the ghost")]
        public IEnumerator GhostMenuAndAddManeuver_BothTakePresses()
        {
            ParsekFlight flight = ParsekFlight.Instance;
            Vessel active = FlightGlobals.ActiveVessel;
            if (flight == null || flight.Engine == null || active == null)
                InGameAssert.Skip("needs a FLIGHT scene with a ParsekFlight instance and an active vessel");
            OrbitTargeter targeter = active.orbitTargeter;
            if (MapView.fetch == null || PlanetariumCamera.fetch == null || targeter == null || EventSystem.current == null)
                InGameAssert.Skip("needs the flight map and a vessel with an orbit targeter");

            ITargetable targetBefore = FlightGlobals.fetch.VesselTarget;
            bool enteredMap = false;
            float? pitchBefore = null;
            PopupDialog question = null;
            MadeUpStation station = MadeUpStation.Commit(active, "menus");
            try
            {
                Vessel ghost = null;
                float started = Time.realtimeSinceStartup;
                while (ghost == null && Time.realtimeSinceStartup - started < WaitSeconds)
                {
                    station.Drawn(flight, out ghost);
                    yield return null;
                }
                InGameAssert.IsTrue(ghost != null, "the station has no map vessel");
                FlightGlobals.fetch.SetVesselTarget(null, true);

                if (!MapView.MapIsEnabled)
                {
                    MapView.EnterMapView();
                    enteredMap = true;
                }
                for (int i = 0; i < 30; i++)
                    yield return null;
                PlanetariumCamera.fetch.SetTarget(ghost.mapObject);
                // Look down on the orbit: stock finds the orbit point by a ray through its plane.
                pitchBefore = PlanetariumCamera.fetch.camPitch;
                PlanetariumCamera.fetch.camPitch = 0.8f;
                for (int i = 0; i < 30; i++)
                    yield return null;

                // The reported order: the ghost menu first, stock's menu a moment later.
                OpenGhostMenu(ghost);
                OpenStockMenu(targeter, ghost);
                yield return null;
                yield return null;
                PopupDialog ghostMenu = GhostIconClickPatch.CurrentGhostMenuDialog;
                PopupDialog stockMenu = StockMenu();
                InGameAssert.IsTrue(ghostMenu != null && stockMenu != null, "the two menus do not stand together");
                int ghostFirst = CountPressable("ghost first", ghostMenu, stockMenu);

                // Negative control: what stock alone leaves of the ghost menu.
                CanvasGroup group = ghostMenu.GetComponent<CanvasGroup>();
                Button target = ButtonOf(ghostMenu, GhostIconClickPatch.SetAsTargetLabel);
                group.blocksRaycasts = false;
                bool deadWithoutFix = PressableAt(target) == null;
                group.blocksRaycasts = true;

                // A dialog that asks something still keeps the presses to itself, and gives them back.
                question = PopupDialog.SpawnPopupDialog(new Vector2(0.1f, 0.9f), new Vector2(0.1f, 0.9f),
                    new MultiOptionDialog("ParsekMapMenusTestQuestion", "", "Test", HighLogic.UISkin,
                        new DialogGUIBase[] { new DialogGUIButton("OK", () => { }, true) }),
                    persistAcrossScenes: false, skin: HighLogic.UISkin);
                yield return null;
                yield return null;
                bool questionBlocks = PressableAt(target) == null;
                question.Dismiss();
                question = null;
                yield return null;
                yield return null;

                GameObject pressed = PressableAt(target);
                InGameAssert.IsTrue(pressed != null, "Set As Target took no press after the dialog on top closed");
                Press(pressed);
                for (int i = 0; i < 5; i++)
                    yield return null;
                Vessel targeted = FlightGlobals.fetch.VesselTarget?.GetVessel();
                bool bothClosed = GhostIconClickPatch.CurrentGhostMenuDialog == null && StockMenu() == null;

                // The other order: stock's menu stands when the ghost menu opens.
                OpenStockMenu(targeter, ghost);
                yield return null;
                yield return null;
                OpenGhostMenu(ghost);
                yield return null;
                yield return null;
                int stockFirst = CountPressable("stock first", GhostIconClickPatch.CurrentGhostMenuDialog, StockMenu());

                ParsekLog.Info("TestRunner", string.Format(CultureInfo.InvariantCulture,
                    "MapMenuPair: ghost='{0}' pressableGhostFirst={1} pressableStockFirst={2} deadWithoutFix={3} questionBlocks={4} targeted={5} bothClosed={6}",
                    ghost.vesselName, ghostFirst, stockFirst, deadWithoutFix, questionBlocks, targeted == ghost, bothClosed));
                InGameAssert.IsTrue(deadWithoutFix, "the ghost menu took a press without the fix: the check proves nothing");
                InGameAssert.IsTrue(questionBlocks, "a dialog on top did not keep the presses to itself");
                InGameAssert.IsTrue(targeted == ghost, "Set As Target was pressed and the ghost is not the target");
                InGameAssert.IsTrue(bothClosed, "a menu stayed open after Set As Target was pressed");
            }
            finally
            {
                question?.Dismiss();
                GhostIconClickPatch.DismissCurrentMenu();
                MapMenuPairPatch.CloseStockMapMenu("test cleanup");
                FlightGlobals.fetch.SetVesselTarget(targetBefore, true);
                if (pitchBefore.HasValue)
                    PlanetariumCamera.fetch.camPitch = pitchBefore.Value;
                if (enteredMap && MapView.MapIsEnabled)
                    MapView.ExitMapView();
                station.Dispose();
            }
        }

        /// <summary>Every entry of both menus must be pressable; returns how many there are.</summary>
        private static int CountPressable(string order, PopupDialog ghostMenu, PopupDialog stockMenu)
        {
            InGameAssert.IsTrue(ghostMenu != null && stockMenu != null, order + ": the two menus do not stand together");
            int count = 0;
            foreach (PopupDialog menu in new[] { ghostMenu, stockMenu })
            {
                string name = menu.dialogToDisplay.name;
                ParsekLog.Info("TestRunner", string.Format(CultureInfo.InvariantCulture, "MapMenuPair {0}: {1} at {2}",
                    order, name, MapMenuPairPatch.InParent(menu.GetComponent<RectTransform>())));
                foreach (Button button in menu.GetComponentsInChildren<Button>())
                {
                    InGameAssert.IsTrue(PressableAt(button) != null,
                        order + ": entry " + count + " of the menus, in " + name + ", takes no press");
                    count++;
                }
            }
            return count;
        }

        /// <summary>The button when a press at its middle reaches it, else null.</summary>
        private static GameObject PressableAt(Button button)
        {
            List<RaycastResult> hits = new List<RaycastResult>();
            EventSystem.current.RaycastAll(PointerOn(button.gameObject), hits);
            if (hits.Count == 0)
                return null;
            GameObject handler = ExecuteEvents.GetEventHandler<IPointerClickHandler>(hits[0].gameObject);
            return handler == button.gameObject ? handler : null;
        }

        private static void Press(GameObject button)
        {
            PointerEventData data = PointerOn(button);
            ExecuteEvents.Execute(button, data, ExecuteEvents.pointerDownHandler);
            ExecuteEvents.Execute(button, data, ExecuteEvents.pointerUpHandler);
            ExecuteEvents.Execute(button, data, ExecuteEvents.pointerClickHandler);
        }

        private static PointerEventData PointerOn(GameObject item)
        {
            RectTransform rt = item.GetComponent<RectTransform>();
            Canvas canvas = item.GetComponentInParent<Canvas>().rootCanvas;
            Camera camera = canvas.renderMode == RenderMode.ScreenSpaceOverlay ? null : canvas.worldCamera;
            return new PointerEventData(EventSystem.current)
            {
                position = RectTransformUtility.WorldToScreenPoint(camera, rt.TransformPoint(rt.rect.center)),
                button = PointerEventData.InputButton.Left,
            };
        }

        private static Button ButtonOf(PopupDialog menu, string label)
        {
            foreach (DialogGUIBase option in menu.dialogToDisplay.Options)
                if (option.OptionText == label)
                    return option.uiItem.GetComponent<Button>();
            InGameAssert.Fail("the ghost menu has no entry " + label);
            return null;
        }

        private static Vector3 IconPoint(Vessel ghost)
        {
            return PlanetariumCamera.Camera.WorldToScreenPoint(ScaledSpace.LocalToScaledSpace(ghost.GetWorldPos3D()));
        }

        private static void OpenGhostMenu(Vessel ghost)
        {
            GhostIconClickPatch.OpenGhostIconMenu(ghost, "in-game test");
            // An unattended copy's cursor can be anywhere: the menu opens at the icon instead.
            GhostMarkerPopup.PositionAtScreenPoint(GhostIconClickPatch.CurrentGhostMenuDialog, "GhostMap",
                "Ghost icon menu", IconPoint(ghost), "icon");
        }

        /// <summary>Stock's menu for a click on the active vessel's orbit line where the ghost's icon is.</summary>
        private static void OpenStockMenu(OrbitTargeter targeter, Vessel ghost)
        {
            List<PatchRendering> patches = FlightGlobals.ActiveVessel.patchedConicRenderer.patchRenders;
            // Stock finds the orbit point for the point it is given, but accepts it by the distance of the real cursor,
            // which an unattended copy does not move: take any distance here and ask stock's question of the icon.
            Vector3 icon = IconPoint(ghost);
            bool found = PatchedConics.ScreenCast(icon, patches, out PatchedConics.PatchCastHit hit, float.MaxValue, -1.0, true);
            float pixelsOff = found ? Vector2.Distance(hit.orbitScreenPoint, icon) : float.PositiveInfinity;
            InGameAssert.IsTrue(pixelsOff < StockClickPixels,
                "the ghost's icon does not lie on the active vessel's orbit line: " + pixelsOff.ToString("F1", CultureInfo.InvariantCulture) + " px");
            AccessTools.Field(typeof(OrbitTargeter), "screenCastHit").SetValue(targeter, hit);
            var open = AccessTools.Method(typeof(OrbitTargeter), "SetMenuMode");
            object patchMode = System.Enum.Parse(open.GetParameters()[0].ParameterType, "PATCH");
            open.Invoke(targeter, new[] { patchMode, null });
        }

        private static PopupDialog StockMenu()
        {
            GameObject menu = GameObject.Find(MapMenuPairPatch.StockMapMenuName + " dialog handler");
            return menu != null ? menu.GetComponent<PopupDialog>() : null;
        }
    }
}
