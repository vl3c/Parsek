using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Text.RegularExpressions;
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

        // The runtime's per-thread allocation counter: mono (CI) has it, the Windows .NET
        // Framework test host does not (null there, and the allocation check is skipped).
        private static readonly MethodInfo AllocatedBytesMethod = typeof(GC).GetMethod(
            "GetAllocatedBytesForCurrentThread",
            BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic);
        private static readonly Func<long> AllocatedBytes = AllocatedBytesMethod == null
            ? null
            : (Func<long>)Delegate.CreateDelegate(typeof(Func<long>), AllocatedBytesMethod);

        // One pass of one iteration whose spawn part takes spawnMs, starting at t (1 tick = 1 ms).
        private static long RunPass(PlaybackFlagsPassTimer timer, long t, long spawnMs, int frame)
        {
            timer.BeginPassAt(t, 1);
            timer.MarkLoopStartAt(t, 0);
            long end = RunIteration(timer, t, 0, "rec-slow", 0, spawnMs, 0, 0);
            timer.EndPassAt(end, frame);
            return end;
        }

        // One iteration whose parts take pre / spawn / commnet / flags ms, starting at t; the
        // end-spawn half of spawn takes endSpawn ms (the rest is chain), and the collection count
        // at its end is gcAtEnd.
        private static long RunIteration(PlaybackFlagsPassTimer timer, long t, int index, string id,
            long pre, long spawn, long commNet, long flags, long endSpawn = 0, int gcAtEnd = 0)
        {
            timer.BeginIterationAt(t);
            timer.MarkPreAt(t + pre);
            timer.MarkEndSpawnAt(t + pre + endSpawn);
            timer.MarkSpawnAt(t + pre + spawn);
            timer.MarkCommNetAt(t + pre + spawn + commNet);
            long end = t + pre + spawn + commNet + flags;
            timer.EndIterationAt(end, index, id, gcAtEnd);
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
            timer.MarkLoopStartAt(1004, 0);
            long t = RunIteration(timer, 1004, 0, "rec-a", 1, 1, 1, 1);
            t = RunIteration(timer, t, 1, "rec-slow", 2, 300, 5, 3, endSpawn: 120);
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
            Assert.Equal(120.0, s.SlowestEndSpawnMs, 6);
            Assert.Equal(180.0, s.SlowestChainMs, 6);
            Assert.Equal(5.0, s.SlowestCommNetMs, 6);
            Assert.Equal(3.0, s.SlowestFlagsMs, 6);
        }

        [Fact]
        public void SlowPass_WarnsWithTotalsSlowestIterationAndGcDeltas()
        {
            var timer = MsTimer();
            timer.BeginPassAt(0, 2);
            timer.MarkLoopStartAt(1, 0);
            long t = RunIteration(timer, 1, 0, "rec-a", 1, 1, 1, 1);
            t = RunIteration(timer, t, 1, "7675375cb66d", 0, 23700, 0, 0, endSpawn: 0, gcAtEnd: 1);
            timer.EndPassAt(t + 1, 12345);

            Assert.Contains(logLines, l => l.Contains("[WARN][Diagnostics]")
                && l.Contains("Playback flags pass slow: total=23706.0ms setup=1.0ms recordings=2 ")
                && l.Contains("slowest=23700.0ms index=1 rec=7675375cb66d ")
                && l.Contains("(pre=0.0ms spawn=23700.0ms endSpawn=0.0ms chain=23700.0ms commnet=0.0ms flags=0.0ms gc=+1)")
                && l.Contains(" gc0=+") && l.Contains(" gc2=+")
                && l.Contains("frame=12345"));
        }

        [Fact]
        public void SlowestIteration_KeepsOnlyTheCollectionsThatRanInsideIt()
        {
            var timer = MsTimer();
            timer.BeginPassAt(0, 3);
            timer.MarkLoopStartAt(0, 10);
            // A collection inside the fast first iteration, none inside the slow second one.
            long t = RunIteration(timer, 0, 0, "rec-gc", 1, 1, 1, 1, gcAtEnd: 11);
            t = RunIteration(timer, t, 1, "rec-slow", 0, 0, 900, 0, gcAtEnd: 11);
            t = RunIteration(timer, t, 2, "rec-c", 1, 1, 1, 1, gcAtEnd: 11);
            timer.EndPassAt(t, 4);
            Assert.Equal("rec-slow", timer.LastPass.SlowestRecordingId);
            Assert.Equal(0, timer.LastPass.SlowestGcDelta);

            // Two collections inside the slow iteration.
            timer.BeginPassAt(5000, 2);
            timer.MarkLoopStartAt(5000, 20);
            t = RunIteration(timer, 5000, 0, "rec-a", 1, 1, 1, 1, gcAtEnd: 20);
            t = RunIteration(timer, t, 1, "rec-gc-slow", 0, 23000, 0, 0, endSpawn: 23000, gcAtEnd: 22);
            timer.EndPassAt(t, 5);
            Assert.Equal("rec-gc-slow", timer.LastPass.SlowestRecordingId);
            Assert.Equal(2, timer.LastPass.SlowestGcDelta);
            Assert.Equal(23000.0, timer.LastPass.SlowestEndSpawnMs, 6);
            Assert.Equal(0.0, timer.LastPass.SlowestChainMs, 6);
        }

        [Fact]
        public void IterationThatNeverMarksEndSpawn_CountsItsSpawnPartAsChain()
        {
            var timer = MsTimer();
            timer.BeginPassAt(0, 1);
            timer.MarkLoopStartAt(0, 0);
            timer.BeginIterationAt(0);
            timer.MarkPreAt(5);
            timer.MarkSpawnAt(25);
            timer.MarkCommNetAt(26);
            timer.EndIterationAt(27, 0, "rec", 0);
            timer.EndPassAt(27, 1);
            Assert.Equal(20.0, timer.LastPass.SlowestSpawnMs, 6);
            Assert.Equal(0.0, timer.LastPass.SlowestEndSpawnMs, 6);
            Assert.Equal(20.0, timer.LastPass.SlowestChainMs, 6);
        }

        [Theory]
        [InlineData(0.002, false)]
        [InlineData(0.1, false)]
        [InlineData(0.11, true)]
        [InlineData(0.9855, true)]
        [InlineData(23.67, true)]
        [InlineData(double.NaN, false)]
        public void IsLogWriteStall_ThresholdIsATenthOfASecondExclusive(double seconds, bool expected)
        {
            Assert.Equal(expected, ParsekLog.IsLogWriteStall(seconds));
        }

        [Fact]
        public void FormatLogWriteStall_IsTheWholeWarnLine_CultureInvariant()
        {
            Thread.CurrentThread.CurrentCulture = new CultureInfo("de-DE");
            Assert.Equal(
                "[Parsek][WARN][Diagnostics] Log write stalled: 23.67s writing the line above "
                + "([VERBOSE][ChainWalker]) gc=+1 - the game was blocked inside that write "
                + "(gc=+0: the log file or a log handler; gc=+1 or more: a garbage collection ran in it), "
                + "not in the code that logged it",
                ParsekLog.FormatLogWriteStall(23.671, 1, "VERBOSE", "ChainWalker"));
            Assert.Contains("([?][?]) gc=+0", ParsekLog.FormatLogWriteStall(1.5, 0, null, null));
        }

        [Fact]
        public void FastPass_DoesNotWarn()
        {
            var timer = MsTimer();
            timer.BeginPassAt(0, 1);
            timer.MarkLoopStartAt(0, 0);
            long t = RunIteration(timer, 0, 0, "rec-a", 10, 10, 10, 10);
            timer.EndPassAt(t, 5);

            Assert.True(timer.LastPass.Valid);
            Assert.DoesNotContain(logLines, l => l.Contains("Playback flags pass slow"));
        }

        /// <summary>
        /// A long stall makes every frame's pass slow. Inside the rate-limit interval such a pass
        /// writes nothing and allocates nothing (the slot is claimed before the text is built), and
        /// the next line that falls due counts the passes it held back.
        /// </summary>
        [Fact]
        public void SlowPassInsideTheInterval_AllocatesNothing_AndTheNextLineCountsIt()
        {
            double clock = 100.0;
            ParsekLog.ClockOverrideForTesting = () => clock;
            var timer = MsTimer();
            long t = RunPass(timer, 0, 400, 1);
            Assert.Single(logLines, l => l.Contains("Playback flags pass slow:"));
            Assert.DoesNotContain("suppressed=", logLines.Single());

            // Warm the suppressed path once, then measure it.
            t = RunPass(timer, t, 400, 2);
            long before = AllocatedBytes == null ? 0 : AllocatedBytes();
            for (int f = 3; f < 23; f++)
                t = RunPass(timer, t, 400, f);
            long bytes = AllocatedBytes == null ? 0 : AllocatedBytes() - before;
            Assert.Single(logLines);
            if (AllocatedBytes != null)
                Assert.True(bytes == 0, string.Format(CultureInfo.InvariantCulture,
                    "20 slow passes inside the rate-limit interval allocated {0} bytes", bytes));

            clock += PlaybackFlagsPassTimer.SlowPassWarnIntervalSeconds + 0.5;
            RunPass(timer, t, 400, 23);
            Assert.Equal(2, logLines.Count);
            Assert.Contains("[WARN][Diagnostics] Playback flags pass slow:", logLines[1]);
            Assert.EndsWith(" frame=23 | suppressed=21", logLines[1]);
        }

        [Fact]
        public void EmptyPass_ReportsNoSlowestIteration()
        {
            var timer = MsTimer();
            timer.BeginPassAt(0, 0);
            timer.MarkLoopStartAt(0, 0);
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
            timer.MarkLoopStartAt(0, 0);
            RunIteration(timer, 0, 0, "old-slow", 0, 500, 0, 0);
            // No EndPass (an exception mid-pass): the next pass must not inherit "old-slow".
            timer.BeginPassAt(1000, 1);
            timer.MarkLoopStartAt(1000, 0);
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
                SlowestSpawnMs = 1199.9, SlowestEndSpawnMs = 1199.86, SlowestChainMs = 0.04,
                SlowestGcDelta = 1, Gc2Delta = 1, Frame = 3,
            });
            Assert.Equal(
                "Playback flags pass slow: total=1234.6ms setup=0.3ms recordings=400 slowest=1200.0ms "
                + "index=57 rec=abc (pre=0.0ms spawn=1199.9ms endSpawn=1199.9ms chain=0.0ms "
                + "commnet=0.0ms flags=0.0ms gc=+1) "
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
                SlowestRecordingId = "7675375c", SlowestSpawnMs = 23670.0, SlowestChainMs = 23670.0,
                SlowestGcDelta = 1, RecordingCount = 412, Gc2Delta = 1,
            };
            Assert.True(dog.TickAt(33673, 101, 52, 10, 4, pass));

            Assert.Contains(logLines, l => l.Contains("[INFO][Diagnostics]")
                && l.Contains("Frame gap: 23.67s between flight Updates (frame 100 -> 101, usual 0.000s) gc0=+2 gc1=+0 gc2=+1 managedHeap=")
                && l.Contains("; playbackFlagsPass total=23673.0ms slowest=23670.5ms index=57 rec=7675375c ")
                && l.Contains("spawn=23670.0ms endSpawn=0.0ms chain=23670.0ms")
                && l.Contains("flags=0.0ms gc=+1) recordings=412")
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

        // Frames of a fixed length; returns the clock of the last tick. MsTimer units: 1000 per second.
        private static long RunFrames(FrameGapWatchdog dog, long t, int firstFrame, int count, int frameMs)
        {
            for (int i = 0; i < count; i++)
                dog.TickAt(t += frameMs, firstFrame + i, 0, 0, 0, default(PlaybackFlagsPassSample));
            return t;
        }

        /// <summary>
        /// A hitch of 0.2 s in a smooth flight writes one line that says how much of it was
        /// ParsekFlight's own work, and only the work done since the previous tick.
        /// </summary>
        [Fact]
        public void Watchdog_ShortStall_NamesParsekFlightsWorkInTheGap()
        {
            var dog = new FrameGapWatchdog(1000);
            long t = RunFrames(dog, 0, 1, 50, 20);
            dog.NoteWork(FrameWorkPart.Update, 7);
            t = RunFrames(dog, t, 51, 1, 20);
            Assert.Empty(logLines);

            dog.NoteWork(FrameWorkPart.Update, 150);
            dog.NoteWork(FrameWorkPart.Playback, 140);
            dog.NoteWork(FrameWorkPart.LateUpdate, 3);
            dog.NoteWork(FrameWorkPart.Gui, 1);
            dog.NoteWork(FrameWorkPart.Gui, 1);
            Assert.True(dog.TickAt(t + 200, 52, 1, 0, 0, default(PlaybackFlagsPassSample)));

            string line = Assert.Single(logLines);
            Assert.Contains("[INFO][Diagnostics] Frame gap: 0.20s between flight Updates "
                + "(frame 51 -> 52, usual 0.020s) gc0=+1 gc1=+0 gc2=+0 managedHeap=", line);
            Assert.Contains("; parsekFlight update=150.0ms (playback=140.0ms) lateUpdate=3.0ms gui=2.0ms; ", line);
        }

        /// <summary>Frames that are always slow are not stalls: nothing is written after the change settles.</summary>
        [Fact]
        public void Watchdog_AlwaysSlowFrames_WriteNothingOnceTheyAreUsual()
        {
            double clock = 100.0;
            ParsekLog.ClockOverrideForTesting = () => clock;
            var dog = new FrameGapWatchdog(1000);
            long t = RunFrames(dog, 0, 1, 50, 20);
            t = RunFrames(dog, t, 51, 40, 150);
            Assert.Single(logLines);
            clock += 60.0;
            RunFrames(dog, t, 91, 200, 150);
            Assert.Single(logLines);
        }

        /// <summary>One long freeze does not raise the usual frame so far that the next stalls are missed.</summary>
        [Fact]
        public void Watchdog_ShortStallSoonAfterALongFreeze_IsStillReported()
        {
            double clock = 100.0;
            ParsekLog.ClockOverrideForTesting = () => clock;
            var dog = new FrameGapWatchdog(1000);
            long t = RunFrames(dog, 0, 1, 50, 20);
            t = RunFrames(dog, t, 51, 1, 23000);
            Assert.True(dog.TickAt(t + 200, 52, 0, 0, 0, default(PlaybackFlagsPassSample)));
            Assert.Equal(2, logLines.Count);
            Assert.Contains("Frame gap: 23.00s", logLines[0]);
            Assert.Contains("Frame gap: 0.20s", logLines[1]);
        }

        [Fact]
        public void Watchdog_ShortStallsInsideTheInterval_AreCountedByTheNextLine_AndNeverHideALongGap()
        {
            double clock = 100.0;
            ParsekLog.ClockOverrideForTesting = () => clock;
            var dog = new FrameGapWatchdog(1000);
            long t = RunFrames(dog, 0, 1, 200, 20);
            t = RunFrames(dog, t, 201, 1, 200);
            t = RunFrames(dog, t, 202, 100, 20);
            t = RunFrames(dog, t, 302, 1, 200);
            Assert.Single(logLines);
            t = RunFrames(dog, t, 303, 1, 3000);
            Assert.Equal(2, logLines.Count);
            Assert.Contains("Frame gap: 3.00s", logLines[1]);
            t = RunFrames(dog, t, 304, 200, 20);
            clock += FrameGapWatchdog.GapWarnIntervalSeconds + 0.5;
            RunFrames(dog, t, 504, 1, 200);
            Assert.Equal(3, logLines.Count);
            Assert.EndsWith(" | suppressed=1", logLines[2]);
        }

        /// <summary>
        /// The numbers are only true while every ParsekFlight frame callback is timed from its top
        /// (after the scene-change return) and the watchdog ticks before Update's own scope opens.
        /// </summary>
        [Fact]
        public void ParsekFlightCallbacks_AreTimedFromTheTop()
        {
            string dir = Path.GetFullPath(Path.Combine(AppDomain.CurrentDomain.BaseDirectory,
                "..", "..", "..", "..", "..", "Source", "Parsek", "Controllers"));
            string src = SourceScanText.StripCSharpComments(
                ParsekFlightSourceFiles.ReadText(Path.Combine(dir, "ParsekFlight.cs")));
            string Body(string declaration)
            {
                int at = src.IndexOf(declaration, StringComparison.Ordinal);
                Assert.True(at >= 0, declaration + " not found");
                return Regex.Replace(SourceScanText.BraceMatchedBlock(src, src.IndexOf('{', at)), @"\s+", " ");
            }

            string update = Body("void Update()");
            Assert.Contains("frameGapWatchdog.Tick(FlightRecorder.GetFrameCount(), PlaybackHost.LastPlaybackFlagsPass); "
                + "using var updateWork = frameGapWatchdog.Time(FrameWorkPart.Update);", update);
            Assert.Equal(Regex.Matches(update, @"PlaybackHost\.UpdateTimelinePlaybackViaEngine\(\);").Count,
                Regex.Matches(update, @"using \(frameGapWatchdog\.Time\(FrameWorkPart\.Playback\)\) "
                    + @"PlaybackHost\.UpdateTimelinePlaybackViaEngine\(\);").Count);
            Assert.Contains("if (sceneChangeInProgress) return; "
                + "using var lateUpdateWork = frameGapWatchdog.Time(FrameWorkPart.LateUpdate);", Body("void LateUpdate()"));
            Assert.Matches(@"^\{? ?using var guiWork = frameGapWatchdog\.Time\(FrameWorkPart\.Gui\);", Body("void OnGUI()"));
        }

        [Theory]
        [InlineData(0.1, 0.016, false)]
        [InlineData(0.101, 0.016, true)]
        [InlineData(0.15, 0.05, false)]
        [InlineData(0.16, 0.05, true)]
        [InlineData(0.5, 0.0, false)]
        [InlineData(double.NaN, 0.016, false)]
        public void IsShortFrameGap_NeedsATenthOfASecondAndThreeUsualFrames(double gap, double usual, bool expected)
        {
            Assert.Equal(expected, FrameGapWatchdog.IsShortFrameGap(gap, usual));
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
            string text = FrameGapWatchdog.FormatFrameGap(2.5, 0.0166, 10, 11, 1, 0, 0, 3L * 1024 * 1024 / 2,
                12.34, 10.06, 1.5, 0.25, false, default(PlaybackFlagsPassSample));
            Assert.Equal(
                "Frame gap: 2.50s between flight Updates (frame 10 -> 11, usual 0.017s) gc0=+1 gc1=+0 gc2=+0 "
                + "managedHeap=1.5MiB; parsekFlight update=12.3ms (playback=10.1ms) lateUpdate=1.5ms gui=0.3ms; "
                + "playbackFlagsPass=none-in-gap",
                text);
        }
    }
}
