using System;
using System.Collections.Generic;
using System.IO;
using UnityEngine;
using Xunit;

namespace Parsek.Tests
{
    /// <summary>
    /// The draggable Watching box: the pure drag step, the whole-box clamp, the default
    /// spot, the settings.cfg position and the lock-release wiring.
    /// </summary>
    [Collection("Sequential")]
    public class WatchOverlayBoxTests : IDisposable
    {
        private readonly List<string> logLines = new List<string>();
        private readonly List<string> tempDirs = new List<string>();

        // Box heights the overlay draws: 22 per title line + 28, +18 with the far clause.
        private const float OneLine = 50f;
        private const float TwoLines = 72f;
        private const float OneLineClause = 68f;
        private const float TwoLinesClause = 90f;

        public WatchOverlayBoxTests()
        {
            ParsekLog.ResetTestOverrides();
            ParsekLog.SuppressLogging = false;
            ParsekLog.TestSinkForTesting = line => logLines.Add(line);
            ParsekLog.VerboseOverrideForTesting = true;
            ParsekSettingsPersistence.ResetForTesting();
        }

        public void Dispose()
        {
            ParsekSettingsPersistence.ResetForTesting();
            ParsekLog.ResetTestOverrides();
            ParsekLog.SuppressLogging = true;
            foreach (string dir in tempDirs)
            {
                try { Directory.Delete(dir, true); } catch (Exception) { }
            }
        }

        private string NewTempSettingsPath()
        {
            string dir = Path.Combine(Path.GetTempPath(), "parsek-watchbox-" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(dir);
            tempDirs.Add(dir);
            return Path.Combine(dir, "settings.cfg");
        }

        private static void AssertFullyOnScreen(Rect r, float sw, float sh)
        {
            Assert.True(r.x >= 0f, "x=" + r.x);
            Assert.True(r.y >= 0f, "y=" + r.y);
            Assert.True(r.xMax <= sw + 0.001f, "xMax=" + r.xMax + " sw=" + sw);
            Assert.True(r.yMax <= sh + 0.001f, "yMax=" + r.yMax + " sh=" + sh);
        }

        // ----- default spot -----

        // catches: the default sitting over the stock time-warp / date widget at 1280 wide,
        // where the old centred-left-half formula gave x=170 inside the widget.
        [Fact]
        public void DefaultLeft_ClearsTheStockTimeWidgetOnNarrowScreens()
        {
            Assert.Equal(270f, WatchOverlayBox.DefaultLeft(1280f, 1f));
            Assert.Equal(270f, WatchOverlayBox.DefaultLeft(640f, 1f));
            float edge = WatchOverlayBox.StockTimeWidgetRightEdge;
            Assert.True(WatchOverlayBox.DefaultLeft(1280f, 1f) >= edge + WatchOverlayBox.StockTimeWidgetGap);
        }

        [Fact]
        public void DefaultLeft_KeepsTheLeftHalfCentreOnWideScreens()
        {
            // (2560 / 2 - 300) / 2 = 490, already clear of the widget.
            Assert.Equal(490f, WatchOverlayBox.DefaultLeft(2560f, 1f));
            // At 1640 the two rules meet: (820 - 300) / 2 = 260 < 270.
            Assert.Equal(270f, WatchOverlayBox.DefaultLeft(1640f, 1f));
            Assert.Equal(275f, WatchOverlayBox.DefaultLeft(1700f, 1f));
        }

        // catches: the stock time widget's own element scale ignored, so a larger
        // UI_SCALE_TIME puts the widget back under the box.
        [Fact]
        public void DefaultLeft_FollowsTheStockTimeWidgetScale()
        {
            Assert.Equal(250f * 1.5f + 20f, WatchOverlayBox.DefaultLeft(1280f, 1.5f));
            // A bad stock value reads as 1, like ParsekUiScale.ResolveScale.
            Assert.Equal(270f, WatchOverlayBox.DefaultLeft(1280f, float.NaN));
            Assert.Equal(270f, WatchOverlayBox.DefaultLeft(1280f, 0f));
        }

        [Fact]
        public void ResolveRect_NoStoredPosition_IsTheDefaultSpot()
        {
            Rect r = WatchOverlayBox.ResolveRect(false, new Vector2(900f, 500f), 300f, OneLine,
                1280f, 720f, 1f);
            Assert.Equal(270f, r.x);
            Assert.Equal(WatchOverlayBox.DefaultTop, r.y);
            Assert.Equal(300f, r.width);
            Assert.Equal(OneLine, r.height);
        }

        // ----- clamp -----

        // catches: a box that grew a second line or the far clause, at a UI scale that
        // shrinks the screen, hanging partly off the bottom or right edge.
        [Theory]
        [InlineData(1f, OneLine)]
        [InlineData(1f, TwoLines)]
        [InlineData(1f, OneLineClause)]
        [InlineData(1f, TwoLinesClause)]
        [InlineData(1.5f, OneLine)]
        [InlineData(1.5f, TwoLines)]
        [InlineData(1.5f, OneLineClause)]
        [InlineData(1.5f, TwoLinesClause)]
        [InlineData(2f, OneLine)]
        [InlineData(2f, TwoLines)]
        [InlineData(2f, OneLineClause)]
        [InlineData(2f, TwoLinesClause)]
        public void ResolveRect_KeepsTheWholeBoxOnScreen_AtEveryScaleAndHeight(float scale, float height)
        {
            float sw = ParsekUiScale.ToScaled(1280f, scale);
            float sh = ParsekUiScale.ToScaled(720f, scale);

            Rect def = WatchOverlayBox.ResolveRect(false, Vector2.zero, 300f, height, sw, sh, 1f);
            AssertFullyOnScreen(def, sw, sh);

            // Parked in the bottom-right corner on a 1280x720 screen at scale 1.
            Rect corner = WatchOverlayBox.ResolveRect(true, new Vector2(980f, 720f - OneLine),
                300f, height, sw, sh, 1f);
            AssertFullyOnScreen(corner, sw, sh);
            Assert.Equal(300f, corner.width);
            Assert.Equal(height, corner.height);
        }

        // catches: a position saved on a big screen restoring off the edge of a smaller one.
        [Fact]
        public void ResolveRect_SavedPositionOutsideASmallerScreen_IsPulledFullyOn()
        {
            Rect r = WatchOverlayBox.ResolveRect(true, new Vector2(1700f, 1000f), 300f, TwoLinesClause,
                1280f, 720f, 1f);
            Assert.Equal(980f, r.x);
            Assert.Equal(720f - TwoLinesClause, r.y);

            Rect neg = WatchOverlayBox.ResolveRect(true, new Vector2(-400f, -90f), 300f, OneLine,
                1280f, 720f, 1f);
            Assert.Equal(0f, neg.x);
            Assert.Equal(0f, neg.y);
        }

        // ----- drag step -----

        private static WatchOverlayDragStep Step(EventType type, int button, Vector2 mouse, Rect rect,
            WatchOverlayDragState state, bool leftHeld = true, int clickCount = 1,
            float sw = 1280f, float sh = 720f)
        {
            return WatchOverlayBox.StepDrag(type, button, clickCount, leftHeld, mouse, rect, state, sw, sh);
        }

        private static readonly Rect Box = new Rect(270f, 10f, 300f, OneLine);

        [Fact]
        public void StepDrag_LeftDownInside_StartsAndConsumes()
        {
            var s = Step(EventType.MouseDown, 0, new Vector2(300f, 20f), Box, default(WatchOverlayDragState));
            Assert.Equal(WatchOverlayDragOutcome.Started, s.Outcome);
            Assert.True(s.Consumed);
            Assert.True(s.State.Dragging);
            Assert.Equal(new Vector2(30f, 10f), s.State.GrabOffset);
            Assert.Equal(new Vector2(270f, 10f), s.State.StartPosition);
            Assert.Equal(Box, s.Rect);
        }

        // catches: the right button (camera drag) or a click outside the box being eaten.
        [Fact]
        public void StepDrag_RightDownOrOutside_IsNotConsumed()
        {
            var right = Step(EventType.MouseDown, 1, new Vector2(300f, 20f), Box, default(WatchOverlayDragState));
            Assert.Equal(WatchOverlayDragOutcome.None, right.Outcome);
            Assert.False(right.Consumed);
            Assert.False(right.State.Dragging);

            var outside = Step(EventType.MouseDown, 0, new Vector2(100f, 300f), Box, default(WatchOverlayDragState));
            Assert.Equal(WatchOverlayDragOutcome.None, outside.Outcome);
            Assert.False(outside.Consumed);

            var rightDrag = Step(EventType.MouseDrag, 1, new Vector2(320f, 40f), Box, default(WatchOverlayDragState));
            Assert.False(rightDrag.Consumed);
            Assert.Equal(Box, rightDrag.Rect);
        }

        [Fact]
        public void StepDrag_MouseDrag_MovesByTheGrabOffset()
        {
            var start = Step(EventType.MouseDown, 0, new Vector2(300f, 20f), Box, default(WatchOverlayDragState));
            var moved = Step(EventType.MouseDrag, 0, new Vector2(500f, 220f), start.Rect, start.State);
            Assert.Equal(WatchOverlayDragOutcome.Moved, moved.Outcome);
            Assert.True(moved.Consumed);
            Assert.Equal(470f, moved.Rect.x);
            Assert.Equal(210f, moved.Rect.y);
            Assert.Equal(300f, moved.Rect.width);
            Assert.Equal(OneLine, moved.Rect.height);
        }

        // catches: a drag that can carry the box partly or fully off any edge and lose it.
        [Theory]
        [InlineData(-5000f, 200f)]   // far past the left edge
        [InlineData(9000f, 200f)]    // far past the right edge
        [InlineData(600f, -5000f)]   // far past the top edge
        [InlineData(600f, 9000f)]    // far past the bottom edge
        [InlineData(-5000f, -5000f)] // past the top-left corner
        [InlineData(9000f, 9000f)]   // past the bottom-right corner
        public void StepDrag_FarPastAnEdge_KeepsTheWholeBoxOnScreen(float mx, float my)
        {
            foreach (float scale in new[] { 1f, 1.5f, 2f })
            {
                float sw = ParsekUiScale.ToScaled(1280f, scale);
                float sh = ParsekUiScale.ToScaled(720f, scale);
                Rect box = new Rect(100f, 10f, 300f, TwoLinesClause);
                var start = Step(EventType.MouseDown, 0, new Vector2(150f, 30f), box,
                    default(WatchOverlayDragState), sw: sw, sh: sh);
                var drag = Step(EventType.MouseDrag, 0, new Vector2(mx, my), start.Rect, start.State,
                    sw: sw, sh: sh);
                AssertFullyOnScreen(drag.Rect, sw, sh);
                var paint = Step(EventType.Repaint, 0, new Vector2(mx, my), drag.Rect, drag.State,
                    sw: sw, sh: sh);
                AssertFullyOnScreen(paint.Rect, sw, sh);
                Assert.True(paint.State.Dragging);
            }
        }

        [Fact]
        public void StepDrag_LeftUp_EndsAndReportsAMove()
        {
            var start = Step(EventType.MouseDown, 0, new Vector2(300f, 20f), Box, default(WatchOverlayDragState));
            var moved = Step(EventType.MouseDrag, 0, new Vector2(500f, 220f), start.Rect, start.State);
            var up = Step(EventType.MouseUp, 0, new Vector2(500f, 220f), moved.Rect, moved.State, leftHeld: false);
            Assert.Equal(WatchOverlayDragOutcome.Ended, up.Outcome);
            Assert.True(up.Consumed);
            Assert.False(up.State.Dragging);
            Assert.True(up.EndedAway);
            Assert.Equal(470f, up.Rect.x);
        }

        // catches: a missed MouseUp (released outside the game window) leaving the box
        // glued to the pointer.
        [Fact]
        public void StepDrag_LeftNoLongerHeld_EndsWithoutAMouseUp()
        {
            var start = Step(EventType.MouseDown, 0, new Vector2(300f, 20f), Box, default(WatchOverlayDragState));
            var paint = Step(EventType.Repaint, 0, new Vector2(700f, 400f), start.Rect, start.State, leftHeld: false);
            Assert.Equal(WatchOverlayDragOutcome.Ended, paint.Outcome);
            Assert.False(paint.Consumed);
            Assert.False(paint.State.Dragging);
            Assert.False(paint.EndedAway);
            Assert.Equal(Box, paint.Rect);
        }

        [Fact]
        public void StepDrag_ClickWithoutMoving_EndsInPlace()
        {
            var start = Step(EventType.MouseDown, 0, new Vector2(300f, 20f), Box, default(WatchOverlayDragState));
            var up = Step(EventType.MouseUp, 0, new Vector2(300f, 20f), start.Rect, start.State, leftHeld: false);
            Assert.Equal(WatchOverlayDragOutcome.Ended, up.Outcome);
            Assert.False(up.EndedAway);
        }

        [Fact]
        public void StepDrag_DoubleClickInside_AsksForAReset()
        {
            var s = Step(EventType.MouseDown, 0, new Vector2(300f, 20f), Box, default(WatchOverlayDragState),
                clickCount: 2);
            Assert.Equal(WatchOverlayDragOutcome.Reset, s.Outcome);
            Assert.True(s.Consumed);
            Assert.False(s.State.Dragging);

            var outside = Step(EventType.MouseDown, 0, new Vector2(10f, 400f), Box, default(WatchOverlayDragState),
                clickCount: 2);
            Assert.Equal(WatchOverlayDragOutcome.None, outside.Outcome);
        }

        [Fact]
        public void ReleaseInput_WithNothingHeld_IsANoOp()
        {
            var box = new WatchOverlayBox();
            box.ReleaseInput("watch-exit");
            Assert.False(box.IsLockHeld);
            Assert.DoesNotContain(logLines, l => l.Contains("Watching box"));
        }

        // ----- persistence -----

        [Fact]
        public void StoredPosition_RoundTripsThroughTheSettingsFile_Invariantly()
        {
            var prior = System.Threading.Thread.CurrentThread.CurrentCulture;
            try
            {
                System.Threading.Thread.CurrentThread.CurrentCulture =
                    new System.Globalization.CultureInfo("de-DE");
                string path = NewTempSettingsPath();
                ParsekSettingsPersistence.SetFilePathOverrideForTesting(path);
                // Another key keeps the file non-empty after the clear below (every real
                // install stores uiComplexityMode on its first run).
                ParsekSettingsPersistence.RecordSamplingDensity(1);

                ParsekSettingsPersistence.RecordWatchOverlayPosition(412.5f, 37.25f);
                string text = File.ReadAllText(path);
                Assert.Contains("watchOverlayX = 412.5", text);
                Assert.Contains("watchOverlayY = 37.25", text);
                Assert.DoesNotContain("412,5", text);

                ParsekSettingsPersistence.ForgetLoadedStateForTesting();
                Assert.True(ParsekSettingsPersistence.TryGetStoredWatchOverlayPosition(out float x, out float y));
                Assert.Equal(412.5f, x);
                Assert.Equal(37.25f, y);
                Assert.True(ParsekSettingsPersistence.HasAnyStoredValue());

                ParsekSettingsPersistence.ClearWatchOverlayPosition();
                Assert.DoesNotContain("watchOverlay", File.ReadAllText(path));
                ParsekSettingsPersistence.ForgetLoadedStateForTesting();
                Assert.False(ParsekSettingsPersistence.TryGetStoredWatchOverlayPosition(out _, out _));
            }
            finally
            {
                System.Threading.Thread.CurrentThread.CurrentCulture = prior;
            }
        }

        [Fact]
        public void StoredPosition_AbsentFile_FallsBackToTheDefault()
        {
            ParsekSettingsPersistence.SetFilePathOverrideForTesting(NewTempSettingsPath());
            Assert.False(ParsekSettingsPersistence.TryGetStoredWatchOverlayPosition(out _, out _));
        }

        // catches: a corrupt or half-written settings.cfg value placing the box at a guess.
        [Theory]
        [InlineData("watchOverlayX = abc\nwatchOverlayY = 10\n")]
        [InlineData("watchOverlayX = 400\n")]
        [InlineData("watchOverlayY = 10\n")]
        [InlineData("watchOverlayX = NaN\nwatchOverlayY = 10\n")]
        [InlineData("watchOverlayX = Infinity\nwatchOverlayY = 10\n")]
        [InlineData("watchOverlayX = 1e30\nwatchOverlayY = 10\n")]
        [InlineData("watchOverlayX = 400,5\nwatchOverlayY = 10\n")]
        public void StoredPosition_GarbageValue_FallsBackToTheDefault(string fileText)
        {
            string path = NewTempSettingsPath();
            File.WriteAllText(path, fileText);
            ParsekSettingsPersistence.SetFilePathOverrideForTesting(path);

            Assert.False(ParsekSettingsPersistence.TryGetStoredWatchOverlayPosition(out _, out _));
            Assert.Contains(logLines, l => l.Contains("[SettingsStore]")
                && l.Contains("unusable Watching box position"));
        }

        [Fact]
        public void TryParseWatchOverlayPosition_AcceptsFiniteInvariantPairs()
        {
            Assert.True(ParsekSettingsPersistence.TryParseWatchOverlayPosition("-12.5", "800", out float x, out float y));
            Assert.Equal(-12.5f, x);
            Assert.Equal(800f, y);
            Assert.False(ParsekSettingsPersistence.TryParseWatchOverlayPosition(null, "800", out _, out _));
            Assert.False(ParsekSettingsPersistence.TryParseWatchOverlayPosition("1", "", out _, out _));
        }

        [Fact]
        public void RecordWatchOverlayPosition_RefusesNonFinite()
        {
            ParsekSettingsPersistence.SetStoredWatchOverlayPositionForTesting(null, null);
            ParsekSettingsPersistence.RecordWatchOverlayPosition(float.NaN, 10f);
            Assert.False(ParsekSettingsPersistence.TryGetStoredWatchOverlayPosition(out _, out _));
            Assert.Contains(logLines, l => l.Contains("RecordWatchOverlayPosition: refusing unusable position"));
        }

        // ----- wiring gates -----

        private static string ReadParsekSource(string relPath)
        {
            string root = Path.GetFullPath(Path.Combine(
                AppDomain.CurrentDomain.BaseDirectory, "..", "..", "..", "..", ".."));
            string path = Path.Combine(root, "Source", "Parsek", relPath.Replace('/', Path.DirectorySeparatorChar));
            Assert.True(File.Exists(path), "Source file not found at " + path);
            return SourceScanText.StripCSharpComments(SourceTextCache.ReadAllText(path));
        }

        private static string MethodBody(string text, string signature)
        {
            int at = text.IndexOf(signature, StringComparison.Ordinal);
            Assert.True(at >= 0, "signature not found: " + signature);
            int open = text.IndexOf('{', at);
            int depth = 0;
            for (int i = open; i < text.Length; i++)
            {
                if (text[i] == '{') depth++;
                else if (text[i] == '}' && --depth == 0) return text.Substring(open, i - open + 1);
            }
            Assert.True(false, "unbalanced braces after " + signature);
            return null;
        }

        // catches: the Watching box's click-block lock or a live drag surviving a watch exit
        // (including the early return when nothing is watched).
        [Fact]
        public void WatchExit_ReleasesTheBoxInput_BeforeItsEarlyReturn()
        {
            string body = MethodBody(ReadParsekSource("Controllers/WatchModeController.cs"),
                "internal void ExitWatchMode(bool skipCameraRestore = false, bool preserveLineageProtection = false,");
            int release = body.IndexOf("ReleaseWatchOverlayInput(\"watch-exit\")", StringComparison.Ordinal);
            int early = body.IndexOf("if (watchedRecordingIndex < 0) return;", StringComparison.Ordinal);
            Assert.True(release >= 0, "ExitWatchMode does not release the Watching box input");
            Assert.True(early > release, "the release must run before the early return");
        }

        // catches: the lock left held while the pause menu hides the box, or when the box
        // stops drawing, or across a scene change / teardown.
        [Fact]
        public void FlightOnGui_ReleasesTheBoxInput_OnPauseAndWhenNotDrawn()
        {
            string flight = ReadParsekSource("Controllers/ParsekFlight.cs");
            string onGui = MethodBody(flight, "void OnGUI()");
            int pause = onGui.IndexOf("if (PauseMenuGate.IsPauseMenuOpen())", StringComparison.Ordinal);
            int pauseRelease = onGui.IndexOf("ReleaseWatchOverlayInput(\"pause-menu\")", StringComparison.Ordinal);
            int pauseReturn = onGui.IndexOf("return;", pause, StringComparison.Ordinal);
            Assert.True(pause >= 0 && pauseRelease > pause && pauseRelease < pauseReturn,
                "the pause branch must release the Watching box input before it returns");
            Assert.Contains("ReleaseWatchOverlayInput(\"not-drawn\")", onGui);

            Assert.Contains("WatchOverlayBox.RemoveLockSafe()", MethodBody(flight, "void OnDestroy()"));
            Assert.Contains("WatchOverlayBox.RemoveLockSafe()",
                MethodBody(flight, "void OnSceneChangeRequested(GameScenes scene)"));
        }

        // catches: the box taking a lock with a rule of its own instead of the scaled-window one.
        [Fact]
        public void TheBoxLock_UsesTheSharedDecisionAndItsOwnId()
        {
            string src = ReadParsekSource("Controllers/WatchOverlayBox.cs");
            Assert.Contains("ParsekUiScale.DecideLock(", src);
            Assert.Contains("ParsekUiScale.ShouldEvaluateLock(", src);
            Assert.Contains("ParsekUiScale.InputMouseToScaledRoot(", src);
            Assert.NotEqual(WatchModeController.WatchModeLockId, WatchOverlayBox.LockId);
            Assert.False(WatchOverlayBox.LockId.StartsWith(ParsekUiScale.ScaledLockPrefix, StringComparison.Ordinal));
        }
    }
}
