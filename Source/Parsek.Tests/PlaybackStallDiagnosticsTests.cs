using System;
using System.Collections.Generic;
using System.Globalization;
using System.Threading;
using Xunit;

namespace Parsek.Tests
{
    /// <summary>
    /// The playback flags pass timer and the flight frame-gap watchdog (todo
    /// PLAYBACK-FLAGS-STALL-UNTIMED): threshold decisions, the slowest-iteration bookkeeping, the
    /// gap-to-pass attribution and the two Warn formats, driven with synthetic ticks (1 tick = 1 ms).
    /// </summary>
    [Collection("Sequential")]
    public class PlaybackStallDiagnosticsTests : IDisposable
    {
        private readonly List<string> logLines = new List<string>();
        private readonly CultureInfo savedCulture;

        public PlaybackStallDiagnosticsTests()
        {
            savedCulture = Thread.CurrentThread.CurrentCulture;
            ParsekLog.ResetTestOverrides();
            ParsekLog.TestSinkForTesting = line => logLines.Add(line);
        }

        public void Dispose()
        {
            Thread.CurrentThread.CurrentCulture = savedCulture;
            ParsekLog.ResetTestOverrides();
            ParsekLog.SuppressLogging = true;
        }

        private static PlaybackFlagsPassTimer MsTimer() => new PlaybackFlagsPassTimer(1000);

        // One iteration whose parts take pre / spawn / commnet / flags ms, starting at t.
        private static long RunIteration(PlaybackFlagsPassTimer timer, long t, int index, string id,
            long pre, long spawn, long commNet, long flags)
        {
            timer.BeginIterationAt(t);
            timer.MarkPreAt(t + pre);
            timer.MarkSpawnAt(t + pre + spawn);
            timer.MarkCommNetAt(t + pre + spawn + commNet);
            long end = t + pre + spawn + commNet + flags;
            timer.EndIterationAt(end, index, id);
            return end;
        }

        [Theory]
        [InlineData(0.0, false)]
        [InlineData(250.0, false)]
        [InlineData(250.1, true)]
        [InlineData(23712.0, true)]
        [InlineData(double.NaN, false)]
        public void IsSlowPass_ThresholdIs250MsExclusive(double totalMs, bool expected)
        {
            Assert.Equal(expected, PlaybackFlagsPassTimer.IsSlowPass(totalMs));
        }

        [Theory]
        [InlineData(0.016, false)]
        [InlineData(2.0, false)]
        [InlineData(2.01, true)]
        [InlineData(23.7, true)]
        [InlineData(double.NaN, false)]
        public void IsFrameGap_ThresholdIs2SecondsExclusive(double gapSeconds, bool expected)
        {
            Assert.Equal(expected, FrameGapWatchdog.IsFrameGap(gapSeconds));
        }

        [Fact]
        public void Pass_KeepsTheSlowestIterationAndItsParts()
        {
            var timer = MsTimer();
            timer.BeginPassAt(1000, 3);
            timer.MarkLoopStartAt(1004);
            long t = RunIteration(timer, 1004, 0, "rec-a", 1, 1, 1, 1);
            t = RunIteration(timer, t, 1, "rec-slow", 2, 300, 5, 3);
            t = RunIteration(timer, t, 2, "rec-c", 1, 2, 1, 1);
            timer.EndPassAt(t + 6, 77);

            PlaybackFlagsPassSample s = timer.LastPass;
            Assert.True(s.Valid);
            Assert.Equal(77, s.Frame);
            Assert.Equal(3, s.RecordingCount);
            Assert.Equal(4.0, s.SetupMs, 6);
            Assert.Equal(t + 6 - 1000, (long)s.TotalMs);
            Assert.Equal(310.0, s.SlowestMs, 6);
            Assert.Equal(1, s.SlowestIndex);
            Assert.Equal("rec-slow", s.SlowestRecordingId);
            Assert.Equal(2.0, s.SlowestPreMs, 6);
            Assert.Equal(300.0, s.SlowestSpawnMs, 6);
            Assert.Equal(5.0, s.SlowestCommNetMs, 6);
            Assert.Equal(3.0, s.SlowestFlagsMs, 6);
        }

        [Fact]
        public void SlowPass_WarnsWithTotalsSlowestIterationAndGcDeltas()
        {
            var timer = MsTimer();
            timer.BeginPassAt(0, 2);
            timer.MarkLoopStartAt(1);
            long t = RunIteration(timer, 1, 0, "rec-a", 1, 1, 1, 1);
            t = RunIteration(timer, t, 1, "7675375cb66d", 0, 23700, 0, 0);
            timer.EndPassAt(t + 1, 12345);

            Assert.Contains(logLines, l => l.Contains("[WARN][Diagnostics]")
                && l.Contains("Playback flags pass slow: total=23706.0ms setup=1.0ms recordings=2 ")
                && l.Contains("slowest=23700.0ms index=1 rec=7675375cb66d ")
                && l.Contains("(pre=0.0ms spawn=23700.0ms commnet=0.0ms flags=0.0ms)")
                && l.Contains(" gc0=+") && l.Contains(" gc2=+")
                && l.Contains("frame=12345"));
        }

        [Fact]
        public void FastPass_DoesNotWarn()
        {
            var timer = MsTimer();
            timer.BeginPassAt(0, 1);
            timer.MarkLoopStartAt(0);
            long t = RunIteration(timer, 0, 0, "rec-a", 10, 10, 10, 10);
            timer.EndPassAt(t, 5);

            Assert.True(timer.LastPass.Valid);
            Assert.DoesNotContain(logLines, l => l.Contains("Playback flags pass slow"));
        }

        [Fact]
        public void EmptyPass_ReportsNoSlowestIteration()
        {
            var timer = MsTimer();
            timer.BeginPassAt(0, 0);
            timer.MarkLoopStartAt(0);
            timer.EndPassAt(300, 9);

            Assert.Equal(-1, timer.LastPass.SlowestIndex);
            Assert.Equal(0.0, timer.LastPass.SlowestMs);
            Assert.Contains(logLines, l => l.Contains("Playback flags pass slow:")
                && l.Contains("index=-1 rec=(none)"));
        }

        [Fact]
        public void BeginPass_ClearsThePreviousSlowest()
        {
            var timer = MsTimer();
            timer.BeginPassAt(0, 1);
            timer.MarkLoopStartAt(0);
            RunIteration(timer, 0, 0, "old-slow", 0, 500, 0, 0);
            // No EndPass (an exception mid-pass): the next pass must not inherit "old-slow".
            timer.BeginPassAt(1000, 1);
            timer.MarkLoopStartAt(1000);
            long t = RunIteration(timer, 1000, 0, "new", 1, 1, 1, 1);
            timer.EndPassAt(t, 2);

            Assert.Equal("new", timer.LastPass.SlowestRecordingId);
            Assert.Equal(4.0, timer.LastPass.SlowestMs, 6);
        }

        [Fact]
        public void FormatSlowPass_IsCultureInvariant()
        {
            Thread.CurrentThread.CurrentCulture = new CultureInfo("de-DE");
            string text = PlaybackFlagsPassTimer.FormatSlowPass(new PlaybackFlagsPassSample
            {
                Valid = true, TotalMs = 1234.56, SetupMs = 0.26, RecordingCount = 400,
                SlowestMs = 1200.04, SlowestIndex = 57, SlowestRecordingId = "abc",
                SlowestSpawnMs = 1199.9, Gc2Delta = 1, Frame = 3,
            });
            Assert.Equal(
                "Playback flags pass slow: total=1234.6ms setup=0.3ms recordings=400 slowest=1200.0ms "
                + "index=57 rec=abc (pre=0.0ms spawn=1199.9ms commnet=0.0ms flags=0.0ms) "
                + "gc0=+0 gc1=+0 gc2=+1 frame=3",
                text);
        }

        [Fact]
        public void Watchdog_FirstTickOnlySetsTheBaseline()
        {
            var dog = new FrameGapWatchdog(1000);
            Assert.False(dog.TickAt(50000, 1, 0, 0, 0, default(PlaybackFlagsPassSample)));
            Assert.DoesNotContain(logLines, l => l.Contains("Frame gap"));
        }

        [Fact]
        public void Watchdog_ShortGap_DoesNotWarn()
        {
            var dog = new FrameGapWatchdog(1000);
            dog.TickAt(0, 1, 0, 0, 0, default(PlaybackFlagsPassSample));
            Assert.False(dog.TickAt(2000, 2, 0, 0, 0, default(PlaybackFlagsPassSample)));
            Assert.DoesNotContain(logLines, l => l.Contains("Frame gap"));
        }

        [Fact]
        public void Watchdog_LongGap_WarnsWithGcDeltasAndThePassOfThatFrame()
        {
            var dog = new FrameGapWatchdog(1000);
            dog.TickAt(10000, 100, 50, 10, 3, default(PlaybackFlagsPassSample));
            var pass = new PlaybackFlagsPassSample
            {
                Valid = true, Frame = 100, TotalMs = 23673.0, SlowestMs = 23670.5, SlowestIndex = 57,
                SlowestRecordingId = "7675375c", SlowestSpawnMs = 23670.0, RecordingCount = 412,
                Gc2Delta = 1,
            };
            Assert.True(dog.TickAt(33673, 101, 52, 10, 4, pass));

            Assert.Contains(logLines, l => l.Contains("[INFO][Diagnostics]")
                && l.Contains("Frame gap: 23.67s between flight Updates (frame 100 -> 101) gc0=+2 gc1=+0 gc2=+1 managedHeap=")
                && l.Contains("; playbackFlagsPass total=23673.0ms slowest=23670.5ms index=57 rec=7675375c ")
                && l.Contains("spawn=23670.0ms")
                && l.Contains("recordings=412 passGc0=+0 passGc1=+0 passGc2=+1"));
        }

        [Fact]
        public void Watchdog_LongGap_WithAPassOfAnotherFrame_SaysNoneInGap()
        {
            var dog = new FrameGapWatchdog(1000);
            dog.TickAt(0, 100, 0, 0, 0, default(PlaybackFlagsPassSample));
            var stale = new PlaybackFlagsPassSample { Valid = true, Frame = 98, TotalMs = 5.0 };
            Assert.True(dog.TickAt(3000, 101, 0, 0, 0, stale));

            Assert.Contains(logLines, l => l.Contains("Frame gap: 3.00s")
                && l.Contains("; playbackFlagsPass=none-in-gap"));
            Assert.DoesNotContain(logLines, l => l.Contains("playbackFlagsPass total="));
        }

        [Fact]
        public void PassBelongsToGap_NeedsAValidPassOfThePreviousTickFrame()
        {
            var pass = new PlaybackFlagsPassSample { Valid = true, Frame = 7 };
            Assert.True(FrameGapWatchdog.PassBelongsToGap(pass, 7));
            Assert.False(FrameGapWatchdog.PassBelongsToGap(pass, 8));
            Assert.False(FrameGapWatchdog.PassBelongsToGap(default(PlaybackFlagsPassSample), 0));
        }

        [Fact]
        public void FormatFrameGap_IsCultureInvariant()
        {
            Thread.CurrentThread.CurrentCulture = new CultureInfo("de-DE");
            string text = FrameGapWatchdog.FormatFrameGap(2.5, 10, 11, 1, 0, 0, 3L * 1024 * 1024 / 2,
                false, default(PlaybackFlagsPassSample));
            Assert.Equal(
                "Frame gap: 2.50s between flight Updates (frame 10 -> 11) gc0=+1 gc1=+0 gc2=+0 "
                + "managedHeap=1.5MiB; playbackFlagsPass=none-in-gap",
                text);
        }
    }
}
