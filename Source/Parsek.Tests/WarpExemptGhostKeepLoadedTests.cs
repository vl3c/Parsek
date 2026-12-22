using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Threading;
using Xunit;

namespace Parsek.Tests
{
    /// <summary>
    /// Todo FAR-GHOST-REBUILT-ON-EACH-WARP: a far orbital ghost whose model the #171 warp
    /// exemption kept loaded past the visual range keeps it (hidden) for a while at 1x
    /// instead of unloading it and rebuilding it at the next warp.
    /// </summary>
    [Collection("Sequential")]
    public class WarpExemptGhostKeepLoadedTests : IDisposable
    {
        private readonly List<string> logLines = new List<string>();
        private static readonly float Window = (float)GhostPlayback.WarpExemptGhostKeepLoadedSeconds;

        public WarpExemptGhostKeepLoadedTests()
        {
            ParsekLog.TestSinkForTesting = line => logLines.Add(line);
        }

        public void Dispose()
        {
            GhostPlaybackEngine.RealtimeSinceStartupOverrideForTesting = null;
            ParsekLog.ResetTestOverrides();
        }

        [Fact]
        public void NeverWarpExempt_Unloads()
        {
            Assert.False(GhostPlaybackLogic.ShouldKeepWarpExemptGhostLoaded(
                overlapGhost: false, hasLoadedVisuals: true,
                lastWarpExemptRealtime: float.NaN, nowRealtime: 100f));
        }

        [Fact]
        public void NoLoadedModel_NothingToKeep()
        {
            Assert.False(GhostPlaybackLogic.ShouldKeepWarpExemptGhostLoaded(
                overlapGhost: false, hasLoadedVisuals: false,
                lastWarpExemptRealtime: 100f, nowRealtime: 101f));
        }

        [Fact]
        public void OverlapGhost_LeftToItsOwnUnload()
        {
            Assert.False(GhostPlaybackLogic.ShouldKeepWarpExemptGhostLoaded(
                overlapGhost: true, hasLoadedVisuals: true,
                lastWarpExemptRealtime: 100f, nowRealtime: 101f));
        }

        [Theory]
        [InlineData(0f)]
        [InlineData(1f)]
        [InlineData(60f)]
        public void InsideWindow_KeepsModel(float secondsSinceExempt)
        {
            Assert.True(GhostPlaybackLogic.ShouldKeepWarpExemptGhostLoaded(
                overlapGhost: false, hasLoadedVisuals: true,
                lastWarpExemptRealtime: 1000f, nowRealtime: 1000f + secondsSinceExempt));
        }

        [Fact]
        public void AtWindowEdge_KeepsModel()
        {
            Assert.True(GhostPlaybackLogic.ShouldKeepWarpExemptGhostLoaded(
                false, true, 1000f, 1000f + Window));
        }

        [Fact]
        public void PastWindow_Unloads()
        {
            Assert.False(GhostPlaybackLogic.ShouldKeepWarpExemptGhostLoaded(
                false, true, 1000f, 1000f + Window + 1f));
        }

        [Fact]
        public void ClockBeforeStamp_Unloads()
        {
            Assert.False(GhostPlaybackLogic.ShouldKeepWarpExemptGhostLoaded(
                false, true, 1000f, 999f));
        }

        [Fact]
        public void NanClock_Unloads()
        {
            Assert.False(GhostPlaybackLogic.ShouldKeepWarpExemptGhostLoaded(
                false, true, 1000f, float.NaN));
        }

        [Fact]
        public void Window_IsLongerThanTheMeasuredWarpCadence()
        {
            // The Dres log rebuilt the ghost 16 times in 15 minutes: about one warp start a
            // minute. A window shorter than that would keep nothing.
            Assert.True(GhostPlayback.WarpExemptGhostKeepLoadedSeconds >= 120.0);
        }

        [Fact]
        public void NoteWarpZoneExemption_StampsTheRealtimeClock()
        {
            GhostPlaybackEngine.RealtimeSinceStartupOverrideForTesting = () => 42.5f;
            var state = new GhostPlaybackState();
            Assert.True(float.IsNaN(state.warpZoneExemptLastRealtime));

            GhostPlaybackEngine.NoteWarpZoneExemption(state);

            Assert.Equal(42.5f, state.warpZoneExemptLastRealtime);
        }

        [Fact]
        public void NoteWarpZoneExemption_NullState_DoesNotThrow()
        {
            GhostPlaybackEngine.RealtimeSinceStartupOverrideForTesting = () => 1f;
            GhostPlaybackEngine.NoteWarpZoneExemption(null);
        }

        [Fact]
        public void StampThenClock_DrivesTheDecision()
        {
            float now = 10f;
            GhostPlaybackEngine.RealtimeSinceStartupOverrideForTesting = () => now;
            var state = new GhostPlaybackState();
            GhostPlaybackEngine.NoteWarpZoneExemption(state);

            now = 10f + Window - 1f;
            Assert.True(GhostPlaybackLogic.ShouldKeepWarpExemptGhostLoaded(
                false, true, state.warpZoneExemptLastRealtime, now));

            now = 10f + Window + 1f;
            Assert.False(GhostPlaybackLogic.ShouldKeepWarpExemptGhostLoaded(
                false, true, state.warpZoneExemptLastRealtime, now));

            // A new exempt frame (warp again) re-opens the window.
            GhostPlaybackEngine.NoteWarpZoneExemption(state);
            Assert.True(GhostPlaybackLogic.ShouldKeepWarpExemptGhostLoaded(
                false, true, state.warpZoneExemptLastRealtime, now));
        }

        [Fact]
        public void LogLine_IsInvariantAndNamesTheNumbers()
        {
            CultureInfo saved = Thread.CurrentThread.CurrentCulture;
            try
            {
                Thread.CurrentThread.CurrentCulture = new CultureInfo("de-DE");
                string kept = GhostPlaybackLogic.FormatWarpExemptKeepLoadedLine(
                    7, "Moho 1 - Fly-by", true, 100f, 112.5f, 10983207995.0);
                Assert.Contains("Ghost #7 \"Moho 1 - Fly-by\" model kept loaded (hidden) after warp", kept);
                Assert.Contains("sinceWarpExempt=12.5s", kept);
                Assert.Contains("window=300s", kept);
                Assert.Contains("dist=10983207995m", kept);

                string over = GhostPlaybackLogic.FormatWarpExemptKeepLoadedLine(
                    7, null, false, 100f, 500f, 5.0);
                Assert.Contains("\"?\" model unloaded: warp keep-loaded window over", over);
                Assert.Contains("sinceWarpExempt=400.0s", over);
            }
            finally
            {
                Thread.CurrentThread.CurrentCulture = saved;
            }
        }

        [Fact]
        public void Wiring_ExemptionStampsAndHiddenPathAsksBeforeTheUnload()
        {
            string root = OptimizerRepeatPassSweepTests.RepoRoot();
            string positioner = SourceScanText.StripCSharpComments(SourceTextCache.ReadAllText(Path.Combine(
                root, "Source", "Parsek", "Controllers", "ParsekFlight.GhostPositioner.cs")));
            int exempt = positioner.IndexOf(
                "GhostPlaybackLogic.ShouldApplyWarpZoneHideExemption(", StringComparison.Ordinal);
            int clear = positioner.IndexOf("shouldHideMesh = false;", exempt, StringComparison.Ordinal);
            int stamp = positioner.IndexOf(
                "GhostPlaybackEngine.NoteWarpZoneExemption(state);", exempt, StringComparison.Ordinal);
            Assert.True(exempt >= 0 && clear > exempt && stamp > clear,
                "the warp exemption branch must stamp the state");
            Assert.True(stamp < positioner.IndexOf("if (shouldHideMesh)", exempt, StringComparison.Ordinal),
                "the stamp belongs inside the exemption branch");

            string visuals = SourceScanText.StripCSharpComments(SourceTextCache.ReadAllText(Path.Combine(
                root, "Source", "Parsek", "Ghost", "GhostPlaybackEngine.GhostVisuals.cs")));
            int handler = visuals.IndexOf("private bool HandleHiddenGhostVisualState(", StringComparison.Ordinal);
            int keep = visuals.IndexOf(
                "GhostPlaybackLogic.ShouldKeepWarpExemptGhostLoaded(", handler, StringComparison.Ordinal);
            int unload = visuals.IndexOf("UnloadGhostVisuals(index, state, hiddenReason);", handler, StringComparison.Ordinal);
            Assert.True(handler >= 0 && keep > handler && unload > keep,
                "the hidden-ghost path must ask the keep decision before it unloads");
        }
    }
}
