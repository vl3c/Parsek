using System;
using System.Collections.Generic;
using System.Globalization;
using Parsek.Patches;
using UnityEngine;

namespace Parsek
{
    /// <summary>
    /// The flight map's ghost marker menu (owner ruling 2026-11-29, an exception to the
    /// no-new-UI rule listed in .claude/CLAUDE.md): a left click on a Parsek-drawn ghost marker
    /// (a ghost with no map ProtoVessel) opens a small cursor-anchored popup titled with the
    /// ghost's name and holding one Watch entry. The entry is the ProtoVessel ghost menu's own:
    /// label, enabled state and greyed reason come from
    /// <see cref="GhostMapWatchHelper.ResolveLiveWatchAction"/>, and the press goes through
    /// <see cref="GhostMapWatchHelper.HandleWatchRequest"/>, so near and far watch both work.
    /// Focus and Set As Target are left out: both need the ghost's map vessel. The popup
    /// itself is the Tracking Station ghost popup's (<see cref="GhostMarkerPopup"/>).
    /// </summary>
    internal partial class ParsekFlightMapMarkers
    {
        private const string GhostMenuTag = "MapMarker";
        private const float GhostMarkerMenuWidth = 160f;

        /// <summary>
        /// Frames the menu's marker may go undrawn before the menu closes as "ghost-gone" (the
        /// ghost retired, spawned, handed its icon to a map ProtoVessel or left its window).
        /// </summary>
        internal const int GhostMarkerMenuLostFrames = 10;

        internal enum GhostMarkerMenuDismissReason
        {
            None,
            PauseMenu,
            MapClosed,
            Escape,
            RecordingMoved,
            GhostGone,
            OutsideClick,
        }

        private readonly GhostMarkerPopup ghostMarkerMenu =
            new GhostMarkerPopup(GhostMenuTag, "Ghost marker menu");
        private MapMarkerRenderer.MarkerClickHandler ghostMarkerClickHandler;

        // The recording of the marker DrawMarkerAtScreen is drawing right now: the click
        // handler runs synchronously inside that call, so one cached delegate serves every
        // marker with no per-frame closure.
        private int drawingMarkerRecordingIndex = -1;
        private string drawingMarkerRecordingId;

        private int menuRecordingIndex = -1;
        private string menuRecordingId;
        private string menuMarkerKey;
        private string menuGhostName;
        private int menuMarkerLastDrawnFrame;

        // The automation seam's left click (FarWatch op=markermenu, armed only through the
        // PARSEK_TEST_COMMANDS seam): the committed index whose next drawn marker takes one
        // left click through the marker's own click handler, or -1.
        private int seamMarkerClickRecordingIndex = -1;

        // The marker's screen point while the seam click runs its handler, else null: the
        // menu then opens at the marker instead of at the real cursor, which an unattended
        // run does not move (a leased copy's cursor can sit off the game window).
        private Vector2? seamMarkerClickScreenAnchor;

        /// <summary>True while a seam click waits for its marker to draw.</summary>
        internal bool IsSeamGhostMarkerClickArmed => seamMarkerClickRecordingIndex >= 0;

        /// <summary>The open menu's committed index, or -1 when no menu is open.</summary>
        internal int GhostMarkerMenuRecordingIndex => ghostMarkerMenu.IsOpen ? menuRecordingIndex : -1;

        internal string GhostMarkerMenuRecordingId => ghostMarkerMenu.IsOpen ? menuRecordingId : null;

        internal string GhostMarkerMenuGhostName => ghostMarkerMenu.IsOpen ? menuGhostName : null;

        /// <summary>The open menu's popup, or null: the seam reads and presses its Watch button.</summary>
        internal PopupDialog GhostMarkerMenuDialog => ghostMarkerMenu.Dialog;

        /// <summary>
        /// Arms one seam left click on the next on-screen draw of the marker for
        /// <paramref name="recordingIndex"/>. The click runs the marker's own click handler
        /// (<see cref="OnGhostMarkerClicked"/>: the <see cref="ShouldOpenGhostMarkerMenu"/>
        /// decision, then <see cref="OpenGhostMarkerMenu"/>); only the pointer hit test is
        /// left out, as the seam has no pointer.
        /// </summary>
        internal void ArmSeamGhostMarkerClick(int recordingIndex)
        {
            seamMarkerClickRecordingIndex = recordingIndex;
            ParsekLog.Info(GhostMenuTag, string.Format(CultureInfo.InvariantCulture,
                "Ghost marker seam click armed: rec={0}", recordingIndex));
        }

        /// <summary>Drops an armed seam click that never ran; a no-op when none is armed.</summary>
        internal void DisarmSeamGhostMarkerClick(string reason)
        {
            if (seamMarkerClickRecordingIndex < 0)
                return;
            ParsekLog.Info(GhostMenuTag, string.Format(CultureInfo.InvariantCulture,
                "Ghost marker seam click disarmed: rec={0} reason={1}",
                seamMarkerClickRecordingIndex, reason ?? "(none)"));
            seamMarkerClickRecordingIndex = -1;
        }

        /// <summary>
        /// Pure: does this marker draw take the armed seam click? The marker of the armed
        /// index, on the Repaint pass only (one click per arm, never on the Layout or mouse
        /// passes a real press would also reach).
        /// </summary>
        internal static bool ShouldRunSeamGhostMarkerClick(int armedRecordingIndex, int recordingIndex, EventType type)
        {
            return armedRecordingIndex >= 0
                && recordingIndex == armedRecordingIndex
                && type == EventType.Repaint;
        }

        internal static string FormatSeamGhostMarkerClickLine(
            int recordingIndex, string markerKey, string label, float screenX, float screenY, bool handled)
        {
            return string.Format(CultureInfo.InvariantCulture,
                "Ghost marker seam click: rec={0} key={1} label='{2}' screen=({3:F0},{4:F0}) handled={5}",
                recordingIndex, markerKey ?? "(null)", label ?? "(null)", screenX, screenY, handled);
        }

        /// <summary>
        /// Called by <c>DrawMapMarkerAt</c> while it draws a marker on screen, inside the
        /// drawing-marker scope the click handler reads: runs an armed seam click through the
        /// same cached handler the renderer hands a real left press.
        /// </summary>
        private void TryRunSeamGhostMarkerClick(string markerKey, string label, Vector2 screenPos, int recordingIndex)
        {
            Event current = Event.current;
            if (current == null
                || !ShouldRunSeamGhostMarkerClick(seamMarkerClickRecordingIndex, recordingIndex, current.type))
                return;
            seamMarkerClickRecordingIndex = -1;
            MapMarkerRenderer.MarkerClickHandler handler = GhostMarkerClickHandlerFor(recordingIndex);
            bool handled;
            seamMarkerClickScreenAnchor = screenPos;
            try
            {
                handled = handler != null
                    && handler(new MapMarkerRenderer.MarkerClickContext(markerKey, label, 0, screenPos));
            }
            finally
            {
                seamMarkerClickScreenAnchor = null;
            }
            ParsekLog.Info(GhostMenuTag, FormatSeamGhostMarkerClickLine(
                recordingIndex, markerKey, label, screenPos.x, screenPos.y, handled));
        }

        /// <summary>
        /// Pure: does a click on this marker open the ghost marker menu? Only a left click on a
        /// marker that stands for a committed recording (the preview ghost passes no index).
        /// </summary>
        internal static bool ShouldOpenGhostMarkerMenu(
            int recordingIndex, string recordingId, string markerKey, int button)
        {
            return button == 0
                && recordingIndex >= 0
                && !string.IsNullOrEmpty(recordingId)
                && !string.IsNullOrEmpty(markerKey);
        }

        /// <summary>
        /// Pure: does the committed slot the menu was opened on still hold its recording? A
        /// mid-list insert or removal shifts every index after it, and the Watch press is
        /// index-keyed, so a shifted menu closes rather than watch a different ghost.
        /// </summary>
        internal static bool IsGhostMarkerMenuRecordingStillAt(
            IReadOnlyList<Recording> committed, int recordingIndex, string recordingId)
        {
            if (committed == null || recordingIndex < 0 || recordingIndex >= committed.Count)
                return false;
            Recording rec = committed[recordingIndex];
            return rec != null
                && !string.IsNullOrEmpty(recordingId)
                && string.Equals(rec.RecordingId, recordingId, StringComparison.Ordinal);
        }

        /// <summary>
        /// Pure: should the open menu close this frame, and why. The Tracking Station popup's
        /// rules (pause menu, a fresh outside press once armed) plus the flight map's own: the
        /// map closing, Escape, the recording slot shifting, and the marker no longer drawn.
        /// </summary>
        internal static GhostMarkerMenuDismissReason DecideGhostMarkerMenuDismiss(
            bool pauseMenuOpen,
            bool mapOpen,
            bool escapePressed,
            bool recordingStillThere,
            int framesSinceMarkerDrawn,
            GhostMarkerPopup.OutsideClickResult outsideClick)
        {
            if (pauseMenuOpen)
                return GhostMarkerMenuDismissReason.PauseMenu;
            if (!mapOpen)
                return GhostMarkerMenuDismissReason.MapClosed;
            if (escapePressed)
                return GhostMarkerMenuDismissReason.Escape;
            if (!recordingStillThere)
                return GhostMarkerMenuDismissReason.RecordingMoved;
            if (framesSinceMarkerDrawn > GhostMarkerMenuLostFrames)
                return GhostMarkerMenuDismissReason.GhostGone;
            if (outsideClick == GhostMarkerPopup.OutsideClickResult.Dismiss)
                return GhostMarkerMenuDismissReason.OutsideClick;
            return GhostMarkerMenuDismissReason.None;
        }

        internal static string FormatGhostMarkerMenuDismissReason(GhostMarkerMenuDismissReason reason)
        {
            switch (reason)
            {
                case GhostMarkerMenuDismissReason.PauseMenu: return "pause-menu-open";
                case GhostMarkerMenuDismissReason.MapClosed: return "map-closed";
                case GhostMarkerMenuDismissReason.Escape: return "escape";
                case GhostMarkerMenuDismissReason.RecordingMoved: return "recording-moved";
                case GhostMarkerMenuDismissReason.GhostGone: return "ghost-gone";
                case GhostMarkerMenuDismissReason.OutsideClick: return "outside-click";
                default: return "none";
            }
        }

        internal static string FormatGhostMarkerMenuOpenedLine(
            string ghostName, int recordingIndex, string recordingId, string markerKey,
            GhostMapWatchAction action)
        {
            return string.Format(CultureInfo.InvariantCulture,
                "Ghost marker menu opened: ghost='{0}' rec={1} recId={2} key={3} watch={4} label='{5}'",
                ghostName ?? "(null)", recordingIndex, recordingId ?? "(null)", markerKey ?? "(null)",
                action, GhostMapWatchHelper.GetWatchButtonLabel(action));
        }

        internal static string FormatGhostMarkerMenuWatchPressedLine(
            string ghostName, int recordingIndex, string recordingId, GhostMapWatchAction action)
        {
            return string.Format(CultureInfo.InvariantCulture,
                "Ghost marker menu Watch pressed: ghost='{0}' rec={1} recId={2} action={3}",
                ghostName ?? "(null)", recordingIndex, recordingId ?? "(null)", action);
        }

        internal static string FormatGhostMarkerMenuWatchRefusedLine(
            string ghostName, int recordingIndex, string recordingId)
        {
            return string.Format(CultureInfo.InvariantCulture,
                "Ghost marker menu closed: reason=recording-moved-at-press ghost='{0}' rec={1} recId={2}"
                + " (the committed slot no longer holds the recording; nothing watched)",
                ghostName ?? "(null)", recordingIndex, recordingId ?? "(null)");
        }

        /// <summary>The one cached click delegate, or null for a marker that opens no menu.</summary>
        private MapMarkerRenderer.MarkerClickHandler GhostMarkerClickHandlerFor(int recordingIndex)
        {
            if (recordingIndex < 0)
                return null;
            if (ghostMarkerClickHandler == null)
                ghostMarkerClickHandler = OnGhostMarkerClicked;
            return ghostMarkerClickHandler;
        }

        private bool OnGhostMarkerClicked(MapMarkerRenderer.MarkerClickContext context)
        {
            if (!ShouldOpenGhostMarkerMenu(
                    drawingMarkerRecordingIndex, drawingMarkerRecordingId,
                    context.MarkerKey, context.Button))
                return false;
            OpenGhostMarkerMenu(
                drawingMarkerRecordingIndex, drawingMarkerRecordingId,
                context.MarkerKey, context.Label);
            return true;
        }

        private void NoteGhostMarkerDrawnForMenu(string markerKey)
        {
            if (menuMarkerKey != null && string.Equals(markerKey, menuMarkerKey, StringComparison.Ordinal))
                menuMarkerLastDrawnFrame = Time.frameCount;
        }

        private void OpenGhostMarkerMenu(int recIndex, string recId, string markerKey, string label)
        {
            DismissGhostMarkerMenu("reopen");
            // One ghost menu at a time: the ProtoVessel ghost menu closes too.
            GhostIconClickPatch.DismissCurrentMenu();

            string ghostName = GhostMarkerPopup.FormatVesselName(label);
            menuRecordingIndex = recIndex;
            menuRecordingId = recId;
            menuMarkerKey = markerKey;
            menuGhostName = ghostName;
            menuMarkerLastDrawnFrame = Time.frameCount;

            string currentWatchReason = string.Empty;
            Func<GhostMapWatchAction> resolveWatchAction = () =>
            {
                string farRefusal;
                GhostMapWatchAction a = GhostMapWatchHelper.ResolveLiveWatchAction(
                    flight, recIndex, toggleIfAlreadyWatching: true, out farRefusal);
                currentWatchReason = GhostMapWatchHelper.GetWatchButtonReason(a, farRefusal);
                return a;
            };
            DialogGUIButton watchButton = null;
            watchButton = new DialogGUIButton(() =>
            {
                string buttonLabel = GhostMapWatchHelper.GetWatchButtonLabel(resolveWatchAction());
                // The greyed entry's reason as its stock tooltip, refreshed with the label, the
                // same as the ProtoVessel ghost menu's Watch entry.
                if (watchButton != null)
                    watchButton.tooltipText = currentWatchReason;
                return buttonLabel;
            }, () =>
            {
                ghostMarkerMenu.ForgetDismissedByButton();
                MapMenuPairPatch.CloseStockMapMenu("Watch");
                // The press is keyed by the index the menu was opened on: a committed-list
                // shift between the last dismissal tick and this press would watch another
                // ghost, so the menu closes instead.
                // [ERS-exempt] reason: the same PlaybackRows index-space check as the tick.
                if (!IsGhostMarkerMenuRecordingStillAt(PlaybackRows.All, recIndex, recId))
                {
                    ParsekLog.Info(GhostMenuTag, FormatGhostMarkerMenuWatchRefusedLine(
                        ghostName, recIndex, recId));
                    ClearGhostMarkerMenuState();
                    return;
                }
                ParsekLog.Info(GhostMenuTag, FormatGhostMarkerMenuWatchPressedLine(
                    ghostName, recIndex, recId, resolveWatchAction()));
                ClearGhostMarkerMenuState();
                GhostMapWatchHelper.HandleWatchRequest(
                    null, recIndex, source: "marker menu", toggleIfAlreadyWatching: true,
                    ghostName: ghostName);
            }, () => GhostMapWatchHelper.IsWatchActionEnabled(resolveWatchAction()),
            GhostMapWatchHelper.StockMenuButtonFitSize, GhostMapWatchHelper.StockMenuButtonFitSize,
            true, (DialogGUIBase[])null);

            // The name carries the "Parsek" prefix by contract: UiAction op=dialog finds a live
            // Parsek popup by that prefix (ParsekDialogNamePrefixSourceGateTests).
            ghostMarkerMenu.Show(new MultiOptionDialog(
                "ParsekFlightGhostMarkerMenu", "", ghostName,
                HighLogic.UISkin, GhostMarkerMenuWidth, new DialogGUIBase[] { watchButton }),
                seamMarkerClickScreenAnchor);

            ParsekLog.Info(GhostMenuTag, FormatGhostMarkerMenuOpenedLine(
                ghostName, recIndex, recId, markerKey, resolveWatchAction()));
            LogGhostMarkerMenuLayout(ghostMarkerMenu.Dialog, watchButton);
        }

        /// <summary>
        /// Pure: does the Watch button sit inside the menu frame? A button as wide as the
        /// frame or wider sticks out past the frame's padding (the fixed-160 bug).
        /// </summary>
        internal static bool GhostMarkerMenuButtonFits(float menuWidth, float buttonWidth)
        {
            return buttonWidth > 0f && buttonWidth < menuWidth;
        }

        internal static string FormatGhostMarkerMenuLayoutLine(float menuWidth, float buttonWidth)
        {
            return string.Format(CultureInfo.InvariantCulture,
                "Ghost marker menu layout: menuWidth={0:F0} watchWidth={1:F0} fits={2}",
                menuWidth, buttonWidth, GhostMarkerMenuButtonFits(menuWidth, buttonWidth));
        }

        /// <summary>
        /// One line with the laid-out widths of the menu frame and its Watch button (the
        /// popup's placement already forced the layout rebuild), so a lane can read the fit.
        /// </summary>
        [System.Runtime.CompilerServices.MethodImpl(System.Runtime.CompilerServices.MethodImplOptions.NoInlining)]
        private static void LogGhostMarkerMenuLayout(PopupDialog dialog, DialogGUIButton watchButton)
        {
            RectTransform menuRect = dialog != null ? dialog.GetComponent<RectTransform>() : null;
            RectTransform buttonRect = watchButton != null && watchButton.uiItem != null
                ? watchButton.uiItem.GetComponent<RectTransform>()
                : null;
            if (menuRect == null || buttonRect == null)
            {
                ParsekLog.Verbose(GhostMenuTag, "Ghost marker menu layout: unreadable (menu="
                    + (menuRect != null) + " button=" + (buttonRect != null) + ")");
                return;
            }
            ParsekLog.Info(GhostMenuTag, FormatGhostMarkerMenuLayoutLine(
                menuRect.rect.width, buttonRect.rect.width));
        }

        /// <summary>Closes the menu with <paramref name="reason"/>; a no-op when none is open.</summary>
        internal void DismissGhostMarkerMenu(string reason)
        {
            if (ghostMarkerMenu.Dismiss())
            {
                ParsekLog.Info(GhostMenuTag, string.Format(CultureInfo.InvariantCulture,
                    "Ghost marker menu closed: reason={0} ghost='{1}' rec={2} recId={3}",
                    reason ?? "(none)", menuGhostName ?? "(null)", menuRecordingIndex,
                    menuRecordingId ?? "(null)"));
            }
            ClearGhostMarkerMenuState();
        }

        private void ClearGhostMarkerMenuState()
        {
            menuRecordingIndex = -1;
            menuRecordingId = null;
            menuMarkerKey = null;
            menuGhostName = null;
        }

        /// <summary>
        /// Per-frame dismissal check, from ParsekFlight.LateUpdate (after the UI event pass, next
        /// to the ProtoVessel ghost menu's own outside-click check).
        /// </summary>
        internal void TickGhostMarkerMenu()
        {
            if (!ghostMarkerMenu.IsOpen)
            {
                if (menuMarkerKey != null)
                    ClearGhostMarkerMenuState(); // the dialog went away under us (scene teardown)
                return;
            }

            // [ERS-exempt] reason: the menu's Watch press is keyed by the PlaybackRows
            // index the marker pass drew it from; the check is that the same slot still holds it.
            bool recordingStillThere = IsGhostMarkerMenuRecordingStillAt(
                PlaybackRows.All, menuRecordingIndex, menuRecordingId);
            GhostMarkerMenuDismissReason reason = DecideGhostMarkerMenuDismiss(
                PauseMenuGate.IsPauseMenuOpen(),
                MapView.MapIsEnabled,
                Input.GetKeyDown(KeyCode.Escape),
                recordingStillThere,
                Time.frameCount - menuMarkerLastDrawnFrame,
                ghostMarkerMenu.PollOutsideClick());
            if (reason != GhostMarkerMenuDismissReason.None)
                DismissGhostMarkerMenu(FormatGhostMarkerMenuDismissReason(reason));
        }

        /// <summary>
        /// Pure: does the marker pass leave this event alone because it is a press over a
        /// Parsek window? IMGUI hands a mouse event to the code drawn before the windows first
        /// and runs the window functions at the end of the pass, so a marker under a window
        /// would otherwise take (and Use) the press meant for the window's control: the left
        /// click that opens this menu and the right click that toggles a sticky label alike.
        /// </summary>
        internal static bool ShouldSkipMarkerClickOverParsekWindow(EventType type, int parsekWindowId)
        {
            return type == EventType.MouseDown && parsekWindowId >= 0;
        }

        private bool IsMarkerClickBlockedByParsekWindow(int parsekWindowId)
        {
            Event current = Event.current;
            if (current == null || !ShouldSkipMarkerClickOverParsekWindow(current.type, parsekWindowId))
                return false;
            ParsekLog.VerboseRateLimited(GhostMenuTag,
                "marker-click-over-parsek-window",
                string.Format(CultureInfo.InvariantCulture,
                    "Marker click ignored: pointer over Parsek window id={0} button={1}",
                    parsekWindowId, current.button),
                1.0);
            return true;
        }

        /// <summary>
        /// True when this IMGUI event is a click over the open menu: the marker pass then skips
        /// it, so a marker drawn under the popup never takes the press meant for its button.
        /// Repaint is never blocked, and a click anywhere else reaches the markers and stock.
        /// </summary>
        private bool IsMarkerClickBlockedByGhostMarkerMenu()
        {
            Event current = Event.current;
            if (current == null || !ghostMarkerMenu.IsOpen)
                return false;
            bool pointerOverMenu = GhostMarkerPopup.IsMarkerClickEvent(current.type)
                && ghostMarkerMenu.IsMouseOver();
            if (!GhostMarkerPopup.ShouldBlockMarkerClick(current.type, pointerOverMenu))
                return false;
            ParsekLog.VerboseRateLimited(GhostMenuTag,
                "ghost-marker-menu-click-blocked",
                "Marker click ignored: pointer over ghost marker menu event=" + current.type,
                1.0);
            return true;
        }
    }
}
