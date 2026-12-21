using System.Globalization;
using KSP.UI.Screens.Mapview;
using UnityEngine;
using UnityEngine.UI;

namespace Parsek
{
    /// <summary>
    /// The small cursor-anchored ghost popup shared by the Tracking Station ghost popup and
    /// the flight map's ghost marker menu (owner ruling 2026-11-29): one stock
    /// <see cref="PopupDialog"/> on <c>HighLogic.UISkin</c>, opened below the cursor, not
    /// draggable, dismissed by a fresh press outside it once an arm window has passed. The
    /// owner builds its own <see cref="MultiOptionDialog"/> (so the dialog name stays a
    /// literal at the owner's site for the dialog-name prefix gate) and decides its own
    /// dismiss reasons; this class holds the popup, its open frame, the cursor placement,
    /// the pointer hit test and the pure click rules.
    /// </summary>
    internal sealed class GhostMarkerPopup
    {
        /// <summary>
        /// Frames to ignore after the popup opens before an outside press can dismiss it. The
        /// opening click's press fires the frame before the popup exists, so this is
        /// belt-and-suspenders against event-order edge cases.
        /// </summary>
        internal const int OutsideClickArmFrames = 5;

        internal enum OutsideClickResult
        {
            None,
            InsideIgnored,
            Dismiss,
        }

        private readonly string tag;
        private readonly string logLabel;
        private PopupDialog popup;
        private int openFrame;

        internal GhostMarkerPopup(string tag, string logLabel)
        {
            this.tag = tag;
            this.logLabel = logLabel;
        }

        internal bool IsOpen => popup != null;

        /// <summary>The standing popup, or null: the seam reads and presses its own buttons.</summary>
        internal PopupDialog Dialog => popup;

        /// <summary>
        /// Spawns <paramref name="dialog"/> at the cursor and arms the outside-click window.
        /// <paramref name="screenAnchor"/> (Unity screen space, y up, the cursor's space)
        /// replaces the cursor as the anchor: the automation seam's marker click passes the
        /// clicked marker's screen point, as it moves no pointer.
        /// </summary>
        internal void Show(MultiOptionDialog dialog, Vector2? screenAnchor = null)
        {
            popup = PopupDialog.SpawnPopupDialog(
                Vector2.zero,
                Vector2.zero,
                dialog,
                persistAcrossScenes: false,
                skin: HighLogic.UISkin);
            openFrame = Time.frameCount;
            if (screenAnchor.HasValue)
                PositionAtScreenPoint(popup, tag, logLabel, screenAnchor.Value, "marker");
            else
                PositionAtCursor(popup, tag, logLabel);
        }

        /// <summary>
        /// Forget the popup without dismissing it: a <c>DialogGUIButton</c> with
        /// dismissOnSelect closes the dialog itself after its handler returns, so the handler
        /// clears the reference first and lifecycle code never touches a stale dialog.
        /// </summary>
        internal void ForgetDismissedByButton()
        {
            popup = null;
        }

        /// <summary>Dismisses the popup. Returns true when one was open.</summary>
        internal bool Dismiss()
        {
            if (popup == null)
                return false;
            popup.Dismiss();
            popup = null;
            return true;
        }

        internal bool IsMouseOver()
        {
            if (popup == null)
                return false;

            RectTransform rt = popup.GetComponent<RectTransform>();
            Vector3 mouse = Input.mousePosition;
            return IsScreenPointInsideRect(rt, new Vector2(mouse.x, mouse.y));
        }

        /// <summary>
        /// Reads this frame's mouse press against the open popup. Dismiss on a fresh outside
        /// PRESS, not a release: the popup anchors just below the cursor, so the release of
        /// the click that opened it lands outside the rect and would close it at once.
        /// </summary>
        internal OutsideClickResult PollOutsideClick()
        {
            if (popup == null)
                return OutsideClickResult.None;

            int framesSinceOpen = Time.frameCount - openFrame;
            bool freshClick = Input.GetMouseButtonDown(0) || Input.GetMouseButtonDown(1);
            return ClassifyOutsideClick(framesSinceOpen, freshClick, IsMouseOver());
        }

        /// <summary>
        /// Pure: what this frame's press means for an open popup. A fresh press over the popup
        /// once armed is its own button's business (InsideIgnored); a fresh outside press once
        /// armed dismisses it; anything else does nothing.
        /// </summary>
        internal static OutsideClickResult ClassifyOutsideClick(
            int framesSinceOpen, bool freshClickThisFrame, bool mouseOverPopup)
        {
            if (framesSinceOpen >= OutsideClickArmFrames && freshClickThisFrame && mouseOverPopup)
                return OutsideClickResult.InsideIgnored;
            return ShouldDismissOnOutsideClick(framesSinceOpen, freshClickThisFrame, mouseOverPopup)
                ? OutsideClickResult.Dismiss
                : OutsideClickResult.None;
        }

        /// <summary>
        /// Pure: should an open ghost popup be dismissed this frame? Only on a fresh outside
        /// press once the arm window has elapsed, so neither the press nor the release of the
        /// click that opened the popup can close it.
        /// </summary>
        internal static bool ShouldDismissOnOutsideClick(
            int framesSinceOpen, bool freshClickThisFrame, bool mouseOverPopup)
        {
            if (framesSinceOpen < OutsideClickArmFrames)
                return false;
            if (!freshClickThisFrame)
                return false;
            if (mouseOverPopup)
                return false;
            return true;
        }

        /// <summary>Pure: is this IMGUI event a marker click (press or release)?</summary>
        internal static bool IsMarkerClickEvent(EventType eventType)
        {
            return eventType == EventType.MouseDown
                || eventType == EventType.MouseUp;
        }

        /// <summary>
        /// Pure: should the IMGUI marker pass skip this event because the pointer is over the
        /// open popup? Blocks the click only, so a marker drawn under the popup never takes a
        /// press meant for the popup's button, while Repaint still draws every marker.
        /// </summary>
        internal static bool ShouldBlockMarkerClick(EventType eventType, bool pointerOverPopup)
        {
            return pointerOverPopup && IsMarkerClickEvent(eventType);
        }

        /// <summary>Pure: the popup's vessel name, with stock's "Ghost:" prefixes stripped.</summary>
        internal static string FormatVesselName(string vesselName)
        {
            string name = string.IsNullOrEmpty(vesselName)
                ? "(ghost)"
                : vesselName.Trim();
            const string stockGhostPrefix = "Ghost:";

            while (name.StartsWith(stockGhostPrefix, System.StringComparison.OrdinalIgnoreCase))
                name = name.Substring(stockGhostPrefix.Length).TrimStart();

            return string.IsNullOrEmpty(name) ? "(ghost)" : name;
        }

        /// <summary>
        /// Moves <paramref name="dialog"/> to just below the cursor, the way stock's
        /// MapContextMenu.SetupTransform does: rebuild the layout first so the popup has its
        /// final size, then convert the cursor to canvas space and offset downward.
        /// SpawnPopupDialog forces localPosition to zero after setting the anchors (#196).
        /// </summary>
        internal static void PositionAtCursor(PopupDialog dialog, string tag, string logLabel)
        {
            PositionAtScreenPoint(dialog, tag, logLabel, Input.mousePosition, "cursor");
        }

        /// <summary>
        /// <see cref="PositionAtCursor"/> with an explicit anchor in Unity screen space (y up).
        /// <paramref name="anchorName"/> names it in the log line.
        /// </summary>
        internal static void PositionAtScreenPoint(
            PopupDialog dialog, string tag, string logLabel, Vector3 screenPoint, string anchorName)
        {
            if (dialog == null)
                return;

            dialog.SetDraggable(false);
            RectTransform rt = dialog.GetComponent<RectTransform>();
            if (rt == null)
                return;

            LayoutRebuilder.ForceRebuildLayoutImmediate(rt);
            RectTransform canvasRect = MapViewCanvasUtil.MapViewCanvasRect;
            if (canvasRect == null)
                return;

            Vector3 uiPos = CanvasUtil.ScreenToUISpacePos(
                screenPoint,
                canvasRect,
                out bool _);
            uiPos = CanvasUtil.AnchorOffset(uiPos, rt, Vector2.down);
            rt.localPosition = uiPos;
            ParsekLog.Verbose(tag,
                string.Format(
                    CultureInfo.InvariantCulture,
                    "{0} positioned: screen=({1:F0},{2:F0}) canvas=({3:F0},{4:F0}) anchor={5}",
                    logLabel,
                    screenPoint.x,
                    screenPoint.y,
                    uiPos.x,
                    uiPos.y,
                    anchorName ?? "(none)"));
        }

        private static bool IsScreenPointInsideRect(
            RectTransform rectTransform,
            Vector2 screenPoint)
        {
            if ((object)rectTransform == null)
                return false;

            Canvas canvas = rectTransform.GetComponentInParent<Canvas>();
            Camera camera = null;
            if ((object)canvas != null && canvas.renderMode != RenderMode.ScreenSpaceOverlay)
                camera = canvas.worldCamera;

            return RectTransformUtility.RectangleContainsScreenPoint(
                rectTransform,
                screenPoint,
                camera);
        }
    }
}
