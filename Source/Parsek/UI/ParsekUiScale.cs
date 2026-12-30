using System;
using System.Collections.Generic;
using System.Globalization;
using System.Runtime.CompilerServices;
using ClickThroughFix;
using UnityEngine;

namespace Parsek
{
    /// <summary>
    /// Makes every Parsek IMGUI window, popup and tooltip follow KSP's UI Scale slider
    /// (<c>GameSettings.UI_SCALE</c>), with no Parsek setting of its own (owner ruling
    /// 2026-11-04, todo S10).
    ///
    /// <para><b>How.</b> A draw host (the Flight and Space Center controllers, the
    /// global test runner, the watch-mode readout, the currency hover) opens a
    /// <see cref="BeginHost"/> scope around its window draws. The scope sets
    /// <c>GUI.matrix</c> to a uniform scale, so every rect, font and texture drawn inside
    /// it grows by the same factor and Unity maps the IMGUI mouse back through the
    /// matrix. Rects inside a scope therefore live in SCALED-ROOT units: the screen is
    /// <c>Screen.width / scale</c> wide (<see cref="ScaledScreenWidth"/>). At scale 1 the
    /// scope leaves <c>GUI.matrix</c> untouched, so 100% draws exactly as before.</para>
    ///
    /// <para><b>The three reads a matrix does not fix.</b> (1) <c>Screen.width</c> /
    /// <c>Screen.height</c> are physical pixels; a clamp inside a scope reads
    /// <see cref="ScaledScreenWidth"/> / <see cref="ScaledScreenHeight"/>. (2)
    /// <c>Input.mousePosition</c> is physical pixels (y up); <see cref="InputMouseToScaledRoot"/>
    /// brings it into scaled-root units. (3) ClickThroughBlocker's hit test compares
    /// the raw <c>Input.mousePosition</c> with the rect the window call returns, which is
    /// in scaled-root units, so under a scale it would block clicks over the wrong part
    /// of the screen. <see cref="Window"/> therefore keeps ClickThroughBlocker at scale 1
    /// and, under any other scale, draws through <c>GUILayout.Window</c> and holds the
    /// same <c>ALLBUTCAMERAS</c> lock itself, hit-tested in scaled-root units.
    /// <c>GUIUtility.GUIToScreenPoint</c> needs no conversion: measured in KSP 1.12.5
    /// (UIS-1, 2026-11-04) it ignores <c>GUI.matrix</c> and returns the window-space
    /// point in scaled-root units, which is what a popup drawn back inside the scope
    /// wants; popup anchors still go through <see cref="GuiPointToScaledRoot"/> so the
    /// contract has one home.</para>
    ///
    /// <para>Not scaled, by the ruling: map markers and ghost name labels, which are
    /// projected from world positions in physical pixels.</para>
    /// </summary>
    internal static class ParsekUiScale
    {
        private const string Tag = "UIScale";

        /// <summary>Floor and ceiling for the applied scale. The stock slider spans a
        /// narrower range; these only stop a hand-edited settings.cfg value from drawing
        /// windows too small to read or larger than the screen.</summary>
        internal const float MinScale = 0.5f;
        internal const float MaxScale = 3f;

        /// <summary>A setting within this of 1 counts as 1, so float noise from
        /// settings.cfg never turns the matrix on.</summary>
        internal const float UnitySnap = 0.001f;

        internal const string ScaledLockPrefix = "ParsekScaledWindow_";

        /// <summary>Automation and in-game test override; null in every player build.</summary>
        internal static float? OverrideForTesting;

        /// <summary>The scale of the innermost open host scope; 1 outside any scope.</summary>
        internal static float ActiveScale { get; private set; } = 1f;

        // Per host, so two hosts drawing at different scales (an in-game probe at a
        // fixed scale beside the live windows) never flap one shared line every frame.
        private static readonly Dictionary<string, float> lastLoggedScaleByHost =
            new Dictionary<string, float>();

        private sealed class ScaledLockState
        {
            internal bool Held;
            internal int LastDrawFrame;
            internal string Title;

            // The title the window last drew with through ClickThruBlocker (scale 1), whose
            // per-draw lock ClickThroughBlocker names after the title and frees only from a
            // later draw of the same window (or from its Space Center monitor). Null once
            // released; a scaled draw after a scale-1 one leaves it set, so the record is
            // released when the window stops drawing.
            internal string ClickThroughTitle;

            // The name ClickThroughBlocker gave that lock: the title of the window's FIRST draw
            // since its record was made (CTBWin's constructor), which a window whose title
            // follows its content keeps while ClickThroughTitle moves on.
            internal string ClickThroughLockName;
        }

        private static readonly Dictionary<int, ScaledLockState> scaledLocks =
            new Dictionary<int, ScaledLockState>();

        private static readonly Dictionary<int, float> lastDrawScaleByWindow =
            new Dictionary<int, float>();

        private struct DrawnWindowRect
        {
            internal Rect PhysicalRect;
            internal int Frame;
        }

        // The rect each window drew at its last Repaint, in physical GUI pixels (top-left
        // origin), so an unscaled pass drawn BEFORE the windows (the flight map markers) can
        // tell a press meant for a window: IMGUI runs a window's function at the end of the
        // OnGUI pass, after the code drawn ahead of it has already seen (and could Use) the
        // event. An entry older than DrawnWindowRectMaxFrameAge frames reads as absent.
        private static readonly Dictionary<int, DrawnWindowRect> drawnWindowRects =
            new Dictionary<int, DrawnWindowRect>();

        /// <summary>
        /// Frames a window's last Repaint rect stays valid: a mouse event of frame N is read
        /// before frame N's Repaint, so the rect it meets is frame N-1's; one frame of slack.
        /// </summary>
        internal const int DrawnWindowRectMaxFrameAge = 2;

        // ----- pure -----

        /// <summary>The scale to apply for a raw <c>UI_SCALE</c> value: 1 for a missing,
        /// non-finite or non-positive value, otherwise clamped to
        /// [<see cref="MinScale"/>, <see cref="MaxScale"/>], with values within
        /// <see cref="UnitySnap"/> of 1 snapped to exactly 1.</summary>
        internal static float ResolveScale(float raw)
        {
            if (float.IsNaN(raw) || float.IsInfinity(raw) || raw <= 0f) return 1f;
            if (Math.Abs(raw - 1f) < UnitySnap) return 1f;
            if (raw < MinScale) return MinScale;
            if (raw > MaxScale) return MaxScale;
            return raw;
        }

        /// <summary>
        /// The rect a content-sized window (the main window) hands to <see cref="Window"/>:
        /// height zero on the Layout pass alone, so Unity fits the window to its content, and
        /// the stored rect on every other pass.
        ///
        /// <para>Zero on every pass would blink the window. Unity (UnityPlayer.dll of KSP
        /// 1.12.5, GUIWindows.cpp) takes the rect a window call passes unless the window is
        /// marked as moved, and that call clears the mark; the fit after a Layout pass sets it
        /// only when it changes the rect. An input event that a window uses (the wheel over a
        /// scroll view, a click on a button) is handed to the windows before the scripts, and
        /// then no script gets it, so that event's Layout has no window call after it. The next
        /// Layout meets the mark, keeps the fitted height, changes nothing and leaves no mark,
        /// and the Repaint after it takes the passed rect as it is.</para>
        /// </summary>
        internal static Rect ContentSizedRequest(Rect stored, EventType eventType)
        {
            if (eventType == EventType.Layout)
                stored.height = 0f;
            return stored;
        }

        /// <summary>A physical screen length in scaled-root units.</summary>
        internal static float ToScaled(float physical, float scale)
        {
            return scale > 0f ? physical / scale : physical;
        }

        /// <summary>A physical GUI-space point (top-left origin) in scaled-root units.</summary>
        internal static Vector2 UnscalePoint(Vector2 physical, float scale)
        {
            return scale > 0f ? physical / scale : physical;
        }

        /// <summary>
        /// Moves a window fully onto a screen of the given size when it fits there, or to
        /// the left / top edge when it is wider / taller than the screen. A window already
        /// on screen is returned unchanged. Used once per window after the scale changes,
        /// because a larger scale shrinks the screen in scaled-root units and can leave a
        /// window the player parked near the right or bottom edge out of reach.
        /// </summary>
        internal static Rect PullOntoScreen(Rect rect, float screenWidth, float screenHeight)
        {
            if (screenWidth <= 0f || screenHeight <= 0f) return rect;
            float maxX = screenWidth - rect.width;
            float x = rect.x;
            if (x > maxX) x = maxX;
            if (x < 0f) x = 0f;
            float maxY = screenHeight - rect.height;
            float y = rect.y;
            if (y > maxY) y = maxY;
            if (y < 0f) y = 0f;
            return new Rect(x, y, rect.width, rect.height);
        }

        /// <summary>A scaled-root rect in physical GUI pixels (top-left origin).</summary>
        internal static Rect ScaledRectToPhysical(Rect scaledRect, float scale)
        {
            if (!(scale > 0f)) return scaledRect;
            return new Rect(scaledRect.x * scale, scaledRect.y * scale,
                scaledRect.width * scale, scaledRect.height * scale);
        }

        /// <summary>
        /// Pure: does a window drawn at <paramref name="drawFrame"/> with this physical rect
        /// cover <paramref name="physicalPoint"/> now? Only a window drawn within
        /// <see cref="DrawnWindowRectMaxFrameAge"/> frames (a closed window, or a host that
        /// stopped drawing, ages out) and only a rect with a positive size.
        /// </summary>
        internal static bool IsPointOverRecentlyDrawnWindow(
            Rect physicalRect, int drawFrame, int currentFrame, Vector2 physicalPoint)
        {
            int age = currentFrame - drawFrame;
            return age >= 0
                && age <= DrawnWindowRectMaxFrameAge
                && physicalRect.width > 0f
                && physicalRect.height > 0f
                && physicalRect.Contains(physicalPoint);
        }

        /// <summary>Records the rect a window drew at <paramref name="frame"/> (Repaint only).</summary>
        internal static void NoteDrawnWindowRect(int id, Rect scaledRect, float scale, int frame)
        {
            drawnWindowRects[id] = new DrawnWindowRect
            {
                PhysicalRect = ScaledRectToPhysical(scaledRect, scale),
                Frame = frame,
            };
        }

        /// <summary>
        /// Every recently drawn Parsek window under a physical GUI point at
        /// <paramref name="currentFrame"/>, appended to <paramref name="into"/>.
        /// </summary>
        internal static void CollectDrawnWindowIdsAt(Vector2 physicalPoint, int currentFrame,
            List<int> into)
        {
            foreach (var kv in drawnWindowRects)
            {
                if (IsPointOverRecentlyDrawnWindow(
                        kv.Value.PhysicalRect, kv.Value.Frame, currentFrame, physicalPoint))
                    into.Add(kv.Key);
            }
        }

        /// <summary>
        /// The id of a recently drawn Parsek window under a physical GUI point at
        /// <paramref name="currentFrame"/>, or -1 when none covers it.
        /// </summary>
        internal static int DrawnWindowIdAt(Vector2 physicalPoint, int currentFrame)
        {
            foreach (var kv in drawnWindowRects)
            {
                if (IsPointOverRecentlyDrawnWindow(
                        kv.Value.PhysicalRect, kv.Value.Frame, currentFrame, physicalPoint))
                    return kv.Key;
            }
            return -1;
        }

        /// <summary>
        /// The id of the Parsek window under a physical GUI point this frame, or -1. Read
        /// outside every host scope (identity <c>GUI.matrix</c>), where
        /// <c>Event.current.mousePosition</c> is in physical GUI pixels.
        /// </summary>
        internal static int DrawnWindowIdAt(Vector2 physicalPoint)
        {
            if (drawnWindowRects.Count == 0) return -1;
            return DrawnWindowIdAt(physicalPoint, ReadFrameCountCore());
        }

        [MethodImpl(MethodImplOptions.NoInlining)]
        private static int ReadFrameCountCore()
        {
            return Time.frameCount;
        }

        internal enum LockAction { Keep, Set, Release }

        /// <summary>
        /// The scaled-window lock decision, mirroring ClickThroughBlocker's default
        /// focus-follows-mouse rule: take the lock when the pointer is over the window and
        /// the right button (camera drag) is not held, free it when the pointer is
        /// elsewhere, and leave it as it is while the right button is held over the window.
        /// </summary>
        internal static LockAction DecideLock(bool held, bool mouseOver, bool rightButtonHeld)
        {
            if (mouseOver)
            {
                if (rightButtonHeld) return LockAction.Keep;
                return held ? LockAction.Keep : LockAction.Set;
            }
            return held ? LockAction.Release : LockAction.Keep;
        }

        /// <summary>A held scaled-window lock is stale once its window has not been drawn
        /// for more than one whole frame (the window closed, or its host stopped drawing).</summary>
        internal static bool IsLockStale(int lastDrawFrame, int currentFrame)
        {
            return lastDrawFrame < currentFrame - 1;
        }

        /// <summary>The lock hit test runs on Repaint only, when the returned rect is the
        /// resolved one; any other event (Layout above all) is skipped.</summary>
        internal static bool ShouldEvaluateLock(bool hasEvent, bool isRepaint)
        {
            return hasEvent && isRepaint;
        }

        /// <summary>Set / pointer-left release transitions taken by the scaled path, for the
        /// in-game no-flap check.</summary>
        internal static int LockTransitionCount { get; private set; }

        internal static string ScaledLockId(int windowId)
        {
            return ScaledLockPrefix + windowId.ToString(CultureInfo.InvariantCulture);
        }

        internal static string FormatScaleChangeLog(float previous, float current, float raw,
            string host)
        {
            return string.Format(CultureInfo.InvariantCulture,
                "UI scale changed {0:0.###} -> {1:0.###}: Parsek windows, popups and tooltips"
                + " now drawn at {1:0.###}x (GameSettings.UI_SCALE={2:0.###}{3}, host={4})",
                previous, current, raw, OverrideForTesting.HasValue ? ", test override" : "",
                host ?? "?");
        }

        // ----- live -----

        /// <summary>The scale Parsek should draw at right now.</summary>
        internal static float CurrentSettingScale()
        {
            if (OverrideForTesting.HasValue) return ResolveScale(OverrideForTesting.Value);
            return ResolveScale(ReadRawSetting());
        }

        /// <summary>The raw stock setting, or 1 when it cannot be read (headless tests).</summary>
        internal static float ReadRawSetting()
        {
            if (OverrideForTesting.HasValue) return OverrideForTesting.Value;
            try
            {
                return ReadGameSettingsUiScaleCore();
            }
            catch (Exception)
            {
                return 1f;
            }
        }

        [MethodImpl(MethodImplOptions.NoInlining)]
        private static float ReadGameSettingsUiScaleCore()
        {
            return GameSettings.UI_SCALE;
        }

        /// <summary>The screen width in the units of the innermost scope.</summary>
        internal static float ScaledScreenWidth => ToScaled(Screen.width, ActiveScale);

        /// <summary>The screen height in the units of the innermost scope.</summary>
        internal static float ScaledScreenHeight => ToScaled(Screen.height, ActiveScale);

        /// <summary>
        /// A point in the current GUI space (window-local inside a window callback) in the
        /// scaled-root units the host scope draws popups in. This is exactly
        /// <c>GUIUtility.GUIToScreenPoint</c>: Unity's conversion unclips to window space,
        /// which is the space window rects live in BEFORE <c>GUI.matrix</c> is applied, so
        /// it is already in scaled-root units at any scale (measured live by the
        /// <c>UiScale</c> geometry cell: a window at rect x=200 drawn at 1.5x reports 200,
        /// not 300). Dividing by the matrix scale here would open every popup at 1/scale of
        /// its button's position.
        /// </summary>
        internal static Vector2 GuiPointToScaledRoot(Vector2 guiPoint)
        {
            return GUIUtility.GUIToScreenPoint(guiPoint);
        }

        /// <summary>
        /// <c>Input.mousePosition</c> (physical pixels, origin bottom-left) as a point in
        /// scaled-root units (origin top-left). The scaled-window lock hit-tests this
        /// rather than <c>Event.current.mousePosition</c>: the OS pointer is polled every
        /// frame, while the IMGUI event's position only moves on a delivered mouse event
        /// (it read (0,0) on every Repaint in an unfocused KSP window, UIS-1 2026-11-04),
        /// and it is the same source ClickThroughBlocker's own hit test reads.
        /// </summary>
        internal static Vector2 InputMouseToScaledRoot(Vector2 inputMouse, float screenHeight, float scale)
        {
            return UnscalePoint(new Vector2(inputMouse.x, screenHeight - inputMouse.y), scale);
        }

        /// <summary>
        /// Opens a host scope at the current setting. Dispose restores the previous
        /// <c>GUI.matrix</c> and <see cref="ActiveScale"/>. Logs once per host each time
        /// that host's scale changes (the first draw at a scale other than 1 included).
        /// </summary>
        internal static HostScope BeginHost(string host)
        {
            return BeginHost(host, CurrentSettingScale());
        }

        internal static HostScope BeginHost(string host, float scale)
        {
            float s = ResolveScale(scale);
            string key = host ?? "?";
            float last;
            if (!lastLoggedScaleByHost.TryGetValue(key, out last)) last = 1f;
            if (Math.Abs(s - last) > UnitySnap)
            {
                ParsekLog.Info(Tag, FormatScaleChangeLog(last, s, ReadRawSetting(), key));
                lastLoggedScaleByHost[key] = s;
            }
            return new HostScope(s);
        }

        internal struct HostScope : IDisposable
        {
            private readonly bool applied;
            private readonly Matrix4x4 previousMatrix;
            private readonly float previousScale;

            internal HostScope(float scale)
            {
                previousScale = ActiveScale;
                previousMatrix = default(Matrix4x4);
                applied = false;
                if (scale != 1f)
                {
                    previousMatrix = GUI.matrix;
                    GUI.matrix = Matrix4x4.Scale(new Vector3(scale, scale, 1f));
                    applied = true;
                }
                ActiveScale = scale;
            }

            public void Dispose()
            {
                if (applied)
                    GUI.matrix = previousMatrix;
                ActiveScale = previousScale;
            }
        }

        /// <summary>
        /// The one window call every Parsek window uses. At scale 1 it is exactly
        /// <c>ClickThruBlocker.GUILayoutWindow</c>. Under any other scale it draws with
        /// <c>GUILayout.Window</c> and holds a Parsek-owned <c>ALLBUTCAMERAS</c> lock while
        /// the pointer is over the window (see the class summary for why). Either way, the
        /// first draw after the scale changed pulls the window back onto the screen.
        /// </summary>
        internal static Rect Window(int id, Rect rect, GUI.WindowFunction func, string title,
            GUIStyle style, params GUILayoutOption[] options)
        {
            float scale = ActiveScale;
            Rect drawn;
            if (scale == 1f)
            {
                ReleaseScaledLock(id, "scale-1");
                // Noted first: ClickThroughBlocker sets its lock inside the call, and the
                // Space Center clock check runs on that very lock change.
                NoteClickThroughDraw(id, title);
                drawn = ClickThruBlocker.GUILayoutWindow(id, rect, func, title, style, options);
            }
            else
            {
                drawn = GUILayout.Window(id, rect, func, title, style, options);
                UpdateScaledLock(id, title, drawn);
            }
            Rect placed = PullOnScreenAfterScaleChange(id, title, drawn, scale);
            int frame = ReadFrameCountCore();
            // Repaint only: a Layout pass returns the rect it was handed (zero height for a
            // content-sized window).
            if (Event.current != null && Event.current.type == EventType.Repaint)
                NoteDrawnWindowRect(id, placed, scale, frame);
            // The Esc key's window order (ParsekWindowFocus): a window that appears, or that
            // a press lands on, moves to the front.
            ParsekWindowFocus.NoteDrawn(id, frame);
            if (Event.current != null && Event.current.type == EventType.MouseDown)
                NoteMouseDownOverWindows(frame);
            return placed;
        }

        // A press over the Parsek windows, read from the raw mouse (physical pixels, y up)
        // so it compares with the physical rects of the drawn-rect table whatever matrix
        // the calling host set.
        private static void NoteMouseDownOverWindows(int frame)
        {
            Vector3 im = Input.mousePosition;
            var point = new Vector2(im.x, Screen.height - im.y);
            var ids = new List<int>();
            CollectDrawnWindowIdsAt(point, frame, ids);
            int? raised = ParsekWindowFocus.NoteMouseDown(point, frame, ids);
            if (raised.HasValue)
                ParsekLog.Verbose(Tag, string.Format(CultureInfo.InvariantCulture,
                    "Window raised by press: id={0} under={1}", raised.Value, ids.Count));
        }

        private static Rect PullOnScreenAfterScaleChange(int id, string title, Rect drawn,
            float scale)
        {
            float last;
            if (!lastDrawScaleByWindow.TryGetValue(id, out last)) last = 1f;
            if (last == scale) return drawn;
            if (Event.current != null && Event.current.type != EventType.Repaint)
                return drawn; // the resolved size is final on Repaint
            lastDrawScaleByWindow[id] = scale;
            Rect pulled = PullOntoScreen(drawn, ScaledScreenWidth, ScaledScreenHeight);
            if (pulled.x != drawn.x || pulled.y != drawn.y)
            {
                ParsekLog.Verbose(Tag, string.Format(CultureInfo.InvariantCulture,
                    "Window '{0}' pulled onto screen after UI scale change {1:0.###} -> {2:0.###}:"
                    + " ({3:0},{4:0}) -> ({5:0},{6:0}) size {7:0}x{8:0} screen {9:0}x{10:0}",
                    title, last, scale, drawn.x, drawn.y, pulled.x, pulled.y,
                    drawn.width, drawn.height, ScaledScreenWidth, ScaledScreenHeight));
            }
            return pulled;
        }

        private static void UpdateScaledLock(int id, string title, Rect drawn)
        {
            ScaledLockState state;
            if (!scaledLocks.TryGetValue(id, out state))
            {
                state = new ScaledLockState();
                scaledLocks[id] = state;
            }
            state.LastDrawFrame = Time.frameCount;
            state.Title = title;
            Event e = Event.current;
            // Repaint only: a Layout pass returns the rect it was handed, and a
            // content-sized window (the main window zeroes its height before every draw)
            // hands a zero-height rect, so a Layout hit test would release the lock and the
            // next Repaint would set it again, every frame.
            if (!ShouldEvaluateLock(e != null, e != null && e.type == EventType.Repaint)) return;
            Vector3 im = Input.mousePosition;
            bool over = drawn.Contains(InputMouseToScaledRoot(new Vector2(im.x, im.y), Screen.height, ActiveScale));
            bool rightHeld = Input.GetMouseButton(1);
            switch (DecideLock(state.Held, over, rightHeld))
            {
                case LockAction.Set:
                    InputLockManager.SetControlLock(ControlTypes.ALLBUTCAMERAS, ScaledLockId(id));
                    state.Held = true;
                    LockTransitionCount++;
                    ParsekLog.Verbose(Tag, string.Format(CultureInfo.InvariantCulture,
                        "Scaled window lock set: '{0}' id={1} scale={2:0.###}", title, id, ActiveScale));
                    break;
                case LockAction.Release:
                    InputLockManager.RemoveControlLock(ScaledLockId(id));
                    state.Held = false;
                    LockTransitionCount++;
                    ParsekLog.Verbose(Tag, string.Format(CultureInfo.InvariantCulture,
                        "Scaled window lock released: '{0}' id={1} reason=pointer-left", title, id));
                    break;
            }
        }

        private static void NoteClickThroughDraw(int id, string title)
        {
            NoteClickThroughDrawAt(id, title, ReadFrameCountCore());
        }

        private static void NoteClickThroughDrawAt(int id, string title, int frame)
        {
            ScaledLockState state;
            if (!scaledLocks.TryGetValue(id, out state))
            {
                state = new ScaledLockState();
                scaledLocks[id] = state;
            }
            state.LastDrawFrame = frame;
            if (state.ClickThroughTitle == null) state.ClickThroughLockName = title;
            state.ClickThroughTitle = title;
        }

        internal static void NoteClickThroughDrawForTesting(int id, string title, int frame)
            => NoteClickThroughDrawAt(id, title, frame);

        /// <summary>The title a scale-1 window last drew with, until its lock is released.</summary>
        internal static string ClickThroughTitleForTesting(int id)
        {
            ScaledLockState state;
            return scaledLocks.TryGetValue(id, out state) ? state.ClickThroughTitle : null;
        }

        /// <summary>Whether a lock id is the click block of a Parsek window: Parsek's own under a
        /// UI scale, or the one ClickThroughBlocker named at scale 1.</summary>
        internal static bool IsWindowLockId(string lockId)
        {
            if (string.IsNullOrEmpty(lockId)) return false;
            if (lockId.StartsWith(ScaledLockPrefix, StringComparison.Ordinal)) return true;
            foreach (KeyValuePair<int, ScaledLockState> kv in scaledLocks)
                if (kv.Value.ClickThroughTitle != null && kv.Value.ClickThroughLockName == lockId) return true;
            return false;
        }

        /// <summary>
        /// Frees ClickThroughBlocker's input lock for a window that stopped drawing at
        /// scale 1. ClickThroughBlocker sets that lock (every control but the cameras,
        /// time warp included) while the pointer is over the window and frees it only on a
        /// later draw of the same window or from its Space Center monitor, so a window
        /// closed under the pointer in a flight reached without a Space Center visit kept
        /// time warp locked. The release does what that monitor does for a window not
        /// drawn for a few ticks: it destroys ClickThroughBlocker's record of the window
        /// (`CTBWin.OnDestroy`, which drops the record, frees the lock under the name the
        /// record was made with and clears its "we locked" flags), so a later draw of the
        /// window builds a fresh record and locks again while the pointer is over it.
        /// Removing only the lock would leave the record believing it still holds it, and a
        /// window shown again under the pointer would then let clicks through. Returns
        /// whether a record was destroyed.
        /// </summary>
        internal static bool ReleaseClickThroughLock(int id, string reason)
        {
            ScaledLockState state;
            if (!scaledLocks.TryGetValue(id, out state) || string.IsNullOrEmpty(state.ClickThroughTitle))
                return false;
            string title = state.ClickThroughTitle;
            state.ClickThroughTitle = null;
            string failure;
            bool destroyed = DestroyClickThroughWindowCore(id, out failure);
            if (failure != null)
            {
                ParsekLog.WarnRateLimited(Tag, "ctb-window-destroy-unavailable", string.Format(
                    CultureInfo.InvariantCulture,
                    "ClickThroughBlocker window record not released: '{0}' id={1} reason={2} ({3})",
                    title, id, reason, failure));
                return false;
            }
            if (!destroyed) return false;
            ParsekLog.Verbose(Tag, string.Format(CultureInfo.InvariantCulture,
                "ClickThroughBlocker window lock released: '{0}' id={1} reason={2}", title, id, reason));
            return true;
        }

        private static System.Reflection.FieldInfo ctbWinListField;
        private static System.Reflection.MethodInfo ctbWinDestroyMethod;
        private static bool ctbReflectionResolved;

        /// <summary>
        /// Calls ClickThroughBlocker's internal `CTBWin.OnDestroy` for the window id, if
        /// ClickThroughBlocker holds a record of it (`ClickThruBlocker.winList`, internal
        /// static, keyed by the id passed to `GUILayoutWindow`). Reflection because both
        /// members are internal to ClickThroughBlocker 2.1.10.
        /// </summary>
        [MethodImpl(MethodImplOptions.NoInlining)]
        private static bool DestroyClickThroughWindowCore(int id, out string failure)
        {
            failure = null;
            const System.Reflection.BindingFlags Any =
                System.Reflection.BindingFlags.Public | System.Reflection.BindingFlags.NonPublic;
            if (!ctbReflectionResolved)
            {
                ctbReflectionResolved = true;
                ctbWinListField = typeof(ClickThruBlocker).GetField(
                    "winList", Any | System.Reflection.BindingFlags.Static);
                ctbWinDestroyMethod = typeof(ClickThruBlocker.CTBWin).GetMethod(
                    "OnDestroy", Any | System.Reflection.BindingFlags.Instance,
                    null, Type.EmptyTypes, null);
            }
            if (ctbWinListField == null || ctbWinDestroyMethod == null)
            {
                failure = "ClickThruBlocker.winList or CTBWin.OnDestroy not found";
                return false;
            }
            var winList = ctbWinListField.GetValue(null) as System.Collections.IDictionary;
            if (winList == null)
            {
                failure = "ClickThruBlocker.winList is not a dictionary";
                return false;
            }
            object win = winList.Contains(id) ? winList[id] : null;
            if (win == null) return false;
            ctbWinDestroyMethod.Invoke(win, null);
            return true;
        }

        private static void ReleaseScaledLock(int id, string reason)
        {
            ScaledLockState state;
            if (!scaledLocks.TryGetValue(id, out state) || !state.Held) return;
            InputLockManager.RemoveControlLock(ScaledLockId(id));
            state.Held = false;
            ParsekLog.Verbose(Tag, string.Format(CultureInfo.InvariantCulture,
                "Scaled window lock released: '{0}' id={1} reason={2}", state.Title, id, reason));
        }

        /// <summary>Whether Parsek holds the scaled-window lock for this window id.</summary>
        internal static bool IsScaledLockHeld(int id)
        {
            ScaledLockState state;
            return scaledLocks.TryGetValue(id, out state) && state.Held;
        }

        /// <summary>
        /// Frees every scaled-window lock, and ClickThroughBlocker's lock of every scale-1
        /// window, whose window was not drawn last frame. Each draw
        /// host calls it at the top of its OnGUI, before any early return, so a window that
        /// closed (or a host that stopped drawing) never leaves the game input locked.
        /// </summary>
        internal static void SweepStaleLocks()
        {
            if (scaledLocks.Count == 0) return;
            int frame = Time.frameCount;
            List<int> stale = null;
            foreach (var kv in scaledLocks)
            {
                if ((kv.Value.Held || kv.Value.ClickThroughTitle != null)
                    && IsLockStale(kv.Value.LastDrawFrame, frame))
                {
                    if (stale == null) stale = new List<int>();
                    stale.Add(kv.Key);
                }
            }
            if (stale == null) return;
            for (int i = 0; i < stale.Count; i++)
            {
                ReleaseScaledLock(stale[i], "window-not-drawn");
                ReleaseClickThroughLock(stale[i], "window-not-drawn");
            }
        }

        /// <summary>Frees every scaled-window lock; called when a draw host is destroyed.</summary>
        internal static void ReleaseAllScaledLocks(string reason)
        {
            if (scaledLocks.Count == 0) return;
            var ids = new List<int>(scaledLocks.Keys);
            int released = 0;
            for (int i = 0; i < ids.Count; i++)
            {
                if (IsScaledLockHeld(ids[i])) released++;
                ReleaseScaledLock(ids[i], reason);
            }
            if (released > 0)
                ParsekLog.Verbose(Tag, "Released " + released.ToString(CultureInfo.InvariantCulture)
                    + " scaled window lock(s): " + reason);
        }

        internal static void ResetForTesting()
        {
            OverrideForTesting = null;
            ActiveScale = 1f;
            lastLoggedScaleByHost.Clear();
            scaledLocks.Clear();
            lastDrawScaleByWindow.Clear();
            drawnWindowRects.Clear();
            LockTransitionCount = 0;
        }
    }
}
