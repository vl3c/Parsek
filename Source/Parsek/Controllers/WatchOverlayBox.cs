using System;
using System.Globalization;
using System.Runtime.CompilerServices;
using UnityEngine;

namespace Parsek
{
    /// <summary>What one drag step did, for the caller's save and log.</summary>
    internal enum WatchOverlayDragOutcome
    {
        None,
        Started,
        Moved,
        Ended,
        Reset
    }

    /// <summary>The Watching box's drag state between IMGUI events.</summary>
    internal struct WatchOverlayDragState
    {
        internal bool Dragging;
        /// <summary>The pointer minus the box's top-left corner at the grab.</summary>
        internal Vector2 GrabOffset;
        /// <summary>The box's top-left corner when the drag started.</summary>
        internal Vector2 StartPosition;
    }

    /// <summary>The result of <see cref="WatchOverlayBox.StepDrag"/>.</summary>
    internal struct WatchOverlayDragStep
    {
        internal Rect Rect;
        internal WatchOverlayDragState State;
        /// <summary>True when the caller must <c>Event.Use()</c> the event.</summary>
        internal bool Consumed;
        internal WatchOverlayDragOutcome Outcome;
        /// <summary>On <see cref="WatchOverlayDragOutcome.Ended"/>: the box left its start spot.</summary>
        internal bool EndedAway;
    }

    /// <summary>
    /// The position, left-button drag and click block of the "Watching: ..." box that
    /// <see cref="WatchModeController.DrawWatchModeOverlay"/> draws. Everything is in the
    /// scaled-root units of the <c>WatchOverlay</c> UI-scale host scope.
    ///
    /// <para>The player drags the box with the left button (the right button stays free for
    /// the camera); a double-click puts it back at its default spot. The spot it is dropped
    /// at is stored in the per-player settings.cfg (<see cref="ParsekSettingsPersistence"/>)
    /// when the drag ends, never per frame and never in the save. The whole box is kept on
    /// screen at every draw and every drag step (<see cref="ParsekUiScale.PullOntoScreen"/>
    /// clamps the full rect, not a strip of it), so a stored spot from a larger screen or a
    /// smaller UI scale, or a box that grew a second line or the far-watch clause, never
    /// leaves any part of it off screen.</para>
    ///
    /// <para>While the pointer is over the box (or a drag is live) the box holds its own
    /// <c>ALLBUTCAMERAS</c> control lock, decided by <see cref="ParsekUiScale.DecideLock"/>
    /// on Repaint and hit-tested with <c>Input.mousePosition</c> like the scaled-window lock
    /// (the IMGUI event's position reads (0,0) on Repaint in an unfocused KSP window).
    /// <see cref="ReleaseInput"/> frees the lock and cancels a drag; the flight controller
    /// calls it whenever the box is not drawn (watch mode off, pause menu open) and the
    /// watch exit calls it too.</para>
    /// </summary>
    internal sealed class WatchOverlayBox
    {
        private const string Tag = "CameraFollow";

        internal const string LockId = "ParsekWatchOverlay";
        internal const float BoxWidth = 300f;
        internal const float DefaultTop = 10f;

        /// <summary>
        /// Right edge of stock's top-left time-warp / date widget at <c>UI_SCALE_TIME</c> = 1,
        /// in scaled-root units. Stock scales that widget by <c>GameSettings.UI_SCALE</c> (the
        /// master canvas, which our host scope matches) times its own element scale
        /// <c>UI_SCALE_TIME</c> (decompiled <c>FlightUIModeController</c> /
        /// <c>GameplaySettingsScreen.ApplyUIScalingAndAdjustments</c>:
        /// <c>SetUIElementScale(FlightUIElements.Time, GameSettings.UI_SCALE_TIME)</c>), so in
        /// our units its edge is this constant times <c>UI_SCALE_TIME</c>. The 250 is measured:
        /// the old default (centred in the left half, x = (width / 2 - 300) / 2) overlapped the
        /// widget's right part for every scaled width under about 1600, where that x is 250.
        /// </summary>
        internal const float StockTimeWidgetRightEdge = 250f;

        /// <summary>Clearance kept to the right of the stock time widget.</summary>
        internal const float StockTimeWidgetGap = 20f;

        private bool positionLoaded;
        private bool hasPosition;
        private Vector2 position;
        private bool startHadPosition;
        private WatchOverlayDragState drag;
        private bool lockHeld;

        internal bool IsDragging => drag.Dragging;
        internal bool IsLockHeld => lockHeld;

        // ----- pure -----

        /// <summary>
        /// The default left edge: centred in the left half of the screen as before, but
        /// never left of the stock time widget's right edge plus a gap.
        /// </summary>
        internal static float DefaultLeft(float scaledScreenWidth, float timeWidgetScale)
        {
            float centred = (scaledScreenWidth * 0.5f - BoxWidth) / 2f;
            float clear = StockTimeWidgetRightEdge * ParsekUiScale.ResolveScale(timeWidgetScale)
                + StockTimeWidgetGap;
            return Math.Max(centred, clear);
        }

        /// <summary>The rect to draw: the stored spot when there is one, else the default,
        /// with the whole box pulled onto the screen.</summary>
        internal static Rect ResolveRect(bool hasStoredPosition, Vector2 storedPosition,
            float width, float height, float scaledScreenWidth, float scaledScreenHeight,
            float timeWidgetScale)
        {
            Rect r = hasStoredPosition
                ? new Rect(storedPosition.x, storedPosition.y, width, height)
                : new Rect(DefaultLeft(scaledScreenWidth, timeWidgetScale), DefaultTop, width, height);
            return ParsekUiScale.PullOntoScreen(r, scaledScreenWidth, scaledScreenHeight);
        }

        /// <summary>
        /// One IMGUI event of the drag. A left MouseDown inside the box starts a drag (or,
        /// as the second click of a double-click, asks for a reset); MouseDrag and Repaint
        /// while the left button is held move the box, clamped fully onto the screen; a left
        /// MouseUp, or any event that finds the left button no longer held (a MouseUp can be
        /// missed when it lands outside the game window), ends it. Other buttons are never
        /// consumed. <paramref name="mouse"/> is in scaled-root units.
        /// </summary>
        internal static WatchOverlayDragStep StepDrag(EventType type, int button, int clickCount,
            bool leftHeld, Vector2 mouse, Rect rect, WatchOverlayDragState state,
            float scaledScreenWidth, float scaledScreenHeight)
        {
            var step = new WatchOverlayDragStep
            {
                Rect = rect,
                State = state,
                Consumed = false,
                Outcome = WatchOverlayDragOutcome.None
            };

            if (state.Dragging)
            {
                bool leftUp = type == EventType.MouseUp && button == 0;
                if (leftUp || !leftHeld)
                {
                    step.State.Dragging = false;
                    step.Consumed = leftUp;
                    step.Outcome = WatchOverlayDragOutcome.Ended;
                    step.EndedAway = rect.x != state.StartPosition.x || rect.y != state.StartPosition.y;
                    return step;
                }
                if (type == EventType.MouseDrag || type == EventType.Repaint)
                {
                    Vector2 p = mouse - state.GrabOffset;
                    Rect moved = ParsekUiScale.PullOntoScreen(
                        new Rect(p.x, p.y, rect.width, rect.height),
                        scaledScreenWidth, scaledScreenHeight);
                    step.Rect = moved;
                    step.Consumed = type == EventType.MouseDrag;
                    if (moved.x != rect.x || moved.y != rect.y)
                        step.Outcome = WatchOverlayDragOutcome.Moved;
                }
                return step;
            }

            if (type == EventType.MouseDown && button == 0 && rect.Contains(mouse))
            {
                step.Consumed = true;
                if (clickCount >= 2)
                {
                    step.Outcome = WatchOverlayDragOutcome.Reset;
                    return step;
                }
                step.State.Dragging = true;
                step.State.GrabOffset = mouse - new Vector2(rect.x, rect.y);
                step.State.StartPosition = new Vector2(rect.x, rect.y);
                step.Outcome = WatchOverlayDragOutcome.Started;
            }
            return step;
        }

        // ----- live -----

        /// <summary>
        /// Resolves where the box draws this event for a box of the given size, runs the
        /// drag on the current IMGUI event and updates the click-block lock. Called once per
        /// OnGUI event from inside the <c>WatchOverlay</c> host scope, after the box's height
        /// is known.
        /// </summary>
        internal Rect Resolve(float width, float height)
        {
            if (!positionLoaded)
            {
                positionLoaded = true;
                hasPosition = ParsekSettingsPersistence.TryGetStoredWatchOverlayPosition(
                    out float sx, out float sy);
                position = new Vector2(sx, sy);
            }

            float sw = ParsekUiScale.ScaledScreenWidth;
            float sh = ParsekUiScale.ScaledScreenHeight;
            float timeScale = ReadTimeWidgetScale();
            Rect rect = ResolveRect(hasPosition, position, width, height, sw, sh, timeScale);

            Event e = Event.current;
            if (e == null) return rect;

            Vector2 mouse = ReadMouseScaledRoot();
            WatchOverlayDragStep step = StepDrag(e.type, e.button, e.clickCount,
                Input.GetMouseButton(0), mouse, rect, drag, sw, sh);
            WatchOverlayDragState before = drag;
            drag = step.State;
            switch (step.Outcome)
            {
                case WatchOverlayDragOutcome.Started:
                    startHadPosition = hasPosition;
                    break;
                case WatchOverlayDragOutcome.Moved:
                    hasPosition = true;
                    position = new Vector2(step.Rect.x, step.Rect.y);
                    break;
                case WatchOverlayDragOutcome.Ended:
                    OnDragEnded(step, before);
                    break;
                case WatchOverlayDragOutcome.Reset:
                    ResetToDefault();
                    break;
            }
            rect = ResolveRect(hasPosition, position, width, height, sw, sh, timeScale);
            if (step.Consumed)
                e.Use();

            if (ParsekUiScale.ShouldEvaluateLock(true, e.type == EventType.Repaint))
                UpdateLock(rect.Contains(mouse) || drag.Dragging, Input.GetMouseButton(1));
            return rect;
        }

        private void OnDragEnded(WatchOverlayDragStep step, WatchOverlayDragState before)
        {
            if (!step.EndedAway)
            {
                hasPosition = startHadPosition;
                position = before.StartPosition;
                ParsekLog.Verbose(Tag, string.Format(CultureInfo.InvariantCulture,
                    "Watching box drag ended where it started ({0:0},{1:0}): nothing saved",
                    step.Rect.x, step.Rect.y));
                return;
            }
            hasPosition = true;
            position = new Vector2(step.Rect.x, step.Rect.y);
            ParsekSettingsPersistence.RecordWatchOverlayPosition(position.x, position.y);
            ParsekLog.Verbose(Tag, string.Format(CultureInfo.InvariantCulture,
                "Watching box moved to ({0:0},{1:0}) from ({2:0},{3:0}), saved to settings.cfg"
                + " (scaled-root units, screen {4:0}x{5:0}, scale {6:0.###})",
                position.x, position.y, before.StartPosition.x, before.StartPosition.y,
                ParsekUiScale.ScaledScreenWidth, ParsekUiScale.ScaledScreenHeight,
                ParsekUiScale.ActiveScale));
        }

        private void ResetToDefault()
        {
            bool had = hasPosition;
            hasPosition = false;
            position = Vector2.zero;
            ParsekSettingsPersistence.ClearWatchOverlayPosition();
            ParsekLog.Info(Tag, "Watching box reset to its default spot by double-click"
                + (had ? " (saved position cleared)" : " (it was already there)"));
        }

        private void UpdateLock(bool over, bool rightHeld)
        {
            switch (ParsekUiScale.DecideLock(lockHeld, over, rightHeld))
            {
                case ParsekUiScale.LockAction.Set:
                    InputLockManager.SetControlLock(ControlTypes.ALLBUTCAMERAS, LockId);
                    lockHeld = true;
                    ParsekLog.Verbose(Tag, "Watching box lock set: pointer over the box");
                    break;
                case ParsekUiScale.LockAction.Release:
                    RemoveLockSafe();
                    lockHeld = false;
                    ParsekLog.Verbose(Tag, "Watching box lock released: reason=pointer-left");
                    break;
            }
        }

        /// <summary>
        /// Frees the click-block lock and cancels a live drag (the box goes back to where
        /// the drag started; nothing is saved). Cheap when neither is held, so callers run
        /// it on every event the box is not drawn.
        /// </summary>
        internal void ReleaseInput(string reason)
        {
            if (drag.Dragging)
            {
                Vector2 start = drag.StartPosition;
                drag = default(WatchOverlayDragState);
                hasPosition = startHadPosition;
                position = start;
                ParsekLog.Verbose(Tag, "Watching box drag cancelled: reason=" + (reason ?? "?"));
            }
            if (!lockHeld) return;
            RemoveLockSafe();
            lockHeld = false;
            ParsekLog.Verbose(Tag, "Watching box lock released: reason=" + (reason ?? "?"));
        }

        /// <summary>Removes the box's lock id without any state check (scene-teardown
        /// safety net); tolerates the headless test host.</summary>
        internal static void RemoveLockSafe()
        {
            try
            {
                RemoveLockCore();
            }
            catch (System.Security.SecurityException) { }
            catch (MethodAccessException) { }
            catch (MissingMethodException) { }
        }

        [MethodImpl(MethodImplOptions.NoInlining)]
        private static void RemoveLockCore()
        {
            InputLockManager.RemoveControlLock(LockId);
        }

        [MethodImpl(MethodImplOptions.NoInlining)]
        private static Vector2 ReadMouseScaledRoot()
        {
            Vector3 im = Input.mousePosition;
            return ParsekUiScale.InputMouseToScaledRoot(new Vector2(im.x, im.y), Screen.height,
                ParsekUiScale.ActiveScale);
        }

        /// <summary>Stock's time-widget element scale, or 1 when it cannot be read.</summary>
        private static float ReadTimeWidgetScale()
        {
            try
            {
                return ReadTimeWidgetScaleCore();
            }
            catch (Exception)
            {
                return 1f;
            }
        }

        [MethodImpl(MethodImplOptions.NoInlining)]
        private static float ReadTimeWidgetScaleCore()
        {
            return GameSettings.UI_SCALE_TIME;
        }
    }
}
