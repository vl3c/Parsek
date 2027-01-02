using System;
using System.Collections.Generic;
using System.Globalization;
using HarmonyLib;
using KSP.UI;
using UnityEngine;

namespace Parsek.Patches
{
    /// <summary>
    /// One click on the flight map can open two menus: a ghost's own menu and stock's "Add
    /// Maneuver" menu, when the ghost's icon lies on the player's orbit line. Every entry of both
    /// takes a press (owner, 2026-12-31: "it should just register the button presses").
    /// <para>Decompiled <c>UIMasterController.FocusModalDialog</c> (KSP 1.12.5) lets only the
    /// newest modal popup take presses: it clears <c>CanvasGroup.blocksRaycasts</c> on all the
    /// others, so the ghost menu, opened first, stayed on screen dead. This postfix gives the
    /// presses back to the other menu of the pair and moves the ghost menu off the stock one. It
    /// acts only when the newest popup is itself one of the pair, so a real dialog on top still
    /// blocks both.</para>
    /// </summary>
    [HarmonyPatch(typeof(UIMasterController), "FocusModalDialog")]
    internal static class MapMenuPairPatch
    {
        private const string Tag = "GhostMap";

        /// <summary>The name stock's <c>MapContextMenu</c> gives its popup.</summary>
        internal const string StockMapMenuName = "MapContextMenu";

        /// <summary>Canvas units left between the two menus.</summary>
        internal const float GapUnits = 4f;

        /// <summary>The ghost menus of the flight map (literals at their spawn sites, pinned by
        /// <c>MapMenuPairPatchTests</c>).</summary>
        internal static bool IsGhostMapMenu(string dialogName)
        {
            return string.Equals(dialogName, "ParsekGhostIconMenu", StringComparison.Ordinal)
                || string.Equals(dialogName, "ParsekFlightGhostMarkerMenu", StringComparison.Ordinal);
        }

        /// <summary>Pure: is one a ghost menu of the flight map and the other stock's map menu?</summary>
        internal static bool IsPair(string dialogName, string otherDialogName)
        {
            return IsGhostMapMenu(dialogName)
                    && string.Equals(otherDialogName, StockMapMenuName, StringComparison.Ordinal)
                || IsGhostMapMenu(otherDialogName)
                    && string.Equals(dialogName, StockMapMenuName, StringComparison.Ordinal);
        }

        /// <summary>
        /// Pure: how far the ghost menu moves so that it covers no entry of the stock menu and the
        /// other way round. Below the stock menu, or beside it where the canvas ends; not at all
        /// when the two do not touch.
        /// </summary>
        internal static Vector2 MoveOffStockMenu(Rect ghostMenu, Rect stockMenu, Rect canvas)
        {
            if (!ghostMenu.Overlaps(stockMenu))
                return Vector2.zero;
            float down = stockMenu.yMin - GapUnits - ghostMenu.yMax;
            if (ghostMenu.yMin + down >= canvas.yMin)
                return new Vector2(0f, down);
            float right = stockMenu.xMax + GapUnits - ghostMenu.xMin;
            if (ghostMenu.xMax + right <= canvas.xMax)
                return new Vector2(right, 0f);
            return new Vector2(stockMenu.xMin - GapUnits - ghostMenu.xMax, 0f);
        }

        static void Postfix(CanvasGroup c, List<CanvasGroup> ___modalDialogs)
        {
            PopupDialog focused = DialogOf(c);
            if (focused == null || ___modalDialogs == null)
                return;
            string focusedName = NameOf(focused);
            for (int i = 0; i < ___modalDialogs.Count; i++)
            {
                CanvasGroup group = ___modalDialogs[i];
                PopupDialog other = group == c ? null : DialogOf(group);
                if (other == null || !IsPair(focusedName, NameOf(other)))
                    continue;
                group.blocksRaycasts = true;
                PopupDialog ghostMenu = IsGhostMapMenu(focusedName) ? focused : other;
                Vector2 move = PlaceOffStockMenu(ghostMenu, ghostMenu == focused ? other : focused);
                ParsekLog.Info(Tag, string.Format(CultureInfo.InvariantCulture,
                    "Ghost menu and stock map menu both open: both take presses (newest={0} kept={1} ghostMenuMoved=({2:F0},{3:F0}))",
                    focusedName, NameOf(other), move.x, move.y));
            }
        }

        /// <summary>
        /// Closes stock's map menu with the ghost menu whose entry was pressed: the one click that
        /// opened both is answered. A no-op when it is not open.
        /// </summary>
        internal static void CloseStockMapMenu(string pressedEntry)
        {
            // Stock's own lookup (PopupDialog.DismissPopup), asked first so that only a real close is logged.
            if (GameObject.Find(StockMapMenuName + " dialog handler") == null)
                return;
            PopupDialog.DismissPopup(StockMapMenuName);
            ParsekLog.Info(Tag, "Stock map menu closed with the ghost menu: pressed=" + pressedEntry);
        }

        private static Vector2 PlaceOffStockMenu(PopupDialog ghostMenu, PopupDialog stockMenu)
        {
            RectTransform ghostRect = ghostMenu.GetComponent<RectTransform>();
            RectTransform stockRect = stockMenu.GetComponent<RectTransform>();
            var canvas = ghostRect != null ? ghostRect.parent as RectTransform : null;
            if (canvas == null || stockRect == null || stockRect.parent != ghostRect.parent)
                return Vector2.zero;
            Vector2 move = MoveOffStockMenu(InParent(ghostRect), InParent(stockRect), canvas.rect);
            ghostRect.localPosition += (Vector3)move;
            return move;
        }

        internal static Rect InParent(RectTransform rt)
        {
            Rect rect = rt.rect;
            rect.position += (Vector2)rt.localPosition;
            return rect;
        }

        private static PopupDialog DialogOf(CanvasGroup group)
        {
            return group != null ? group.GetComponent<PopupDialog>() : null;
        }

        private static string NameOf(PopupDialog dialog)
        {
            return dialog.dialogToDisplay != null ? dialog.dialogToDisplay.name : null;
        }
    }
}
