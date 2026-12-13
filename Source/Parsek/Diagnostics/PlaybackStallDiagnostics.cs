using System;
using System.Diagnostics;
using System.Globalization;

namespace Parsek
{
    /// <summary>
    /// One finished pass of the flight playback flags computation
    /// (<c>ParsekFlightPlaybackHost.ComputePlaybackFlags</c>): the whole pass, the setup before
    /// the per-recording loop, the slowest single iteration split into its four parts, and the
    /// garbage collections that ran during the pass. A value type kept by
    /// <see cref="PlaybackFlagsPassTimer"/>; <see cref="Valid"/> is false until a pass ends.
    /// </summary>
    internal struct PlaybackFlagsPassSample
    {
        internal bool Valid;
        internal int Frame;
        internal int RecordingCount;
        internal double TotalMs;
        internal double SetupMs;
        internal double SlowestMs;
        internal int SlowestIndex;
        internal string SlowestRecordingId;
        // The slowest iteration's parts: the suppression, scope and skip-reason decisions (pre),
        // the end-spawn and chain-suppression decisions (spawn), the Re-Fly settle, chain end and
        // ghost CommNet inputs with the continuation hold (commnet), and the flags record (flags).
        internal double SlowestPreMs;
        internal double SlowestSpawnMs;
        internal double SlowestCommNetMs;
        internal double SlowestFlagsMs;
        internal int Gc0Delta;
        internal int Gc1Delta;
        internal int Gc2Delta;
    }

    /// <summary>
    /// Times the flight playback flags pass, which runs every frame over every committed
    /// recording before the engine's own frame budget stopwatch starts (todo
    /// PLAYBACK-FLAGS-STALL-UNTIMED). The per-iteration cost is a few
    /// <see cref="Stopwatch.GetTimestamp"/> reads and long subtractions: no allocation, no
    /// string, no log. The slowest iteration is kept as values (index, recording id reference,
    /// part times); a string is built only when <see cref="EndPass"/> logs a pass slower than
    /// <see cref="SlowPassThresholdMs"/>.
    ///
    /// <para>The <c>...At</c> cores take the timestamp so tests can drive them with synthetic
    /// ticks; the plain methods read <see cref="Stopwatch.GetTimestamp"/>. An exception inside
    /// the pass skips <see cref="EndPass"/>; the next <see cref="BeginPass"/> starts clean.</para>
    /// </summary>
    internal sealed class PlaybackFlagsPassTimer
    {
        internal const double SlowPassThresholdMs = 250.0;
        internal const double SlowPassWarnIntervalSeconds = 5.0;
        internal const string SlowPassRateLimitKey = "playback-flags-pass";

        private readonly double ticksPerMs;

        private long passStart;
        private long loopStart;
        private long iterStart;
        private long markPre;
        private long markSpawn;
        private long markCommNet;
        private int gc0AtStart;
        private int gc1AtStart;
        private int gc2AtStart;
        private int recordingCount;
        private long slowestTicks;
        private int slowestIndex;
        private string slowestRecordingId;
        private long slowestPreTicks;
        private long slowestSpawnTicks;
        private long slowestCommNetTicks;
        private long slowestFlagsTicks;

        /// <summary>The last pass that reached <see cref="EndPass"/>.</summary>
        internal PlaybackFlagsPassSample LastPass;

        internal PlaybackFlagsPassTimer()
            : this(Stopwatch.Frequency)
        {
        }

        internal PlaybackFlagsPassTimer(long ticksPerSecond)
        {
            ticksPerMs = ticksPerSecond / 1000.0;
        }

        internal void BeginPass(int count) => BeginPassAt(Stopwatch.GetTimestamp(), count);
        internal void MarkLoopStart() => MarkLoopStartAt(Stopwatch.GetTimestamp());
        internal void BeginIteration() => BeginIterationAt(Stopwatch.GetTimestamp());
        internal void MarkPre() => MarkPreAt(Stopwatch.GetTimestamp());
        internal void MarkSpawn() => MarkSpawnAt(Stopwatch.GetTimestamp());
        internal void MarkCommNet() => MarkCommNetAt(Stopwatch.GetTimestamp());

        internal void EndIteration(int index, string recordingId) =>
            EndIterationAt(Stopwatch.GetTimestamp(), index, recordingId);

        internal void EndPass(int frame) => EndPassAt(Stopwatch.GetTimestamp(), frame);

        internal void BeginPassAt(long now, int count)
        {
            passStart = now;
            loopStart = now;
            iterStart = now;
            markPre = now;
            markSpawn = now;
            markCommNet = now;
            recordingCount = count;
            slowestTicks = -1;
            slowestIndex = -1;
            slowestRecordingId = null;
            slowestPreTicks = 0;
            slowestSpawnTicks = 0;
            slowestCommNetTicks = 0;
            slowestFlagsTicks = 0;
            gc0AtStart = GC.CollectionCount(0);
            gc1AtStart = GC.CollectionCount(1);
            gc2AtStart = GC.CollectionCount(2);
        }

        internal void MarkLoopStartAt(long now) => loopStart = now;
        internal void BeginIterationAt(long now) => iterStart = now;
        internal void MarkPreAt(long now) => markPre = now;
        internal void MarkSpawnAt(long now) => markSpawn = now;
        internal void MarkCommNetAt(long now) => markCommNet = now;

        internal void EndIterationAt(long now, int index, string recordingId)
        {
            long elapsed = now - iterStart;
            if (elapsed <= slowestTicks)
                return;
            slowestTicks = elapsed;
            slowestIndex = index;
            slowestRecordingId = recordingId;
            slowestPreTicks = markPre - iterStart;
            slowestSpawnTicks = markSpawn - markPre;
            slowestCommNetTicks = markCommNet - markSpawn;
            slowestFlagsTicks = now - markCommNet;
        }

        internal void EndPassAt(long now, int frame)
        {
            LastPass = new PlaybackFlagsPassSample
            {
                Valid = true,
                Frame = frame,
                RecordingCount = recordingCount,
                TotalMs = ToMs(now - passStart),
                SetupMs = ToMs(loopStart - passStart),
                SlowestMs = slowestTicks < 0 ? 0.0 : ToMs(slowestTicks),
                SlowestIndex = slowestIndex,
                SlowestRecordingId = slowestRecordingId,
                SlowestPreMs = ToMs(slowestPreTicks),
                SlowestSpawnMs = ToMs(slowestSpawnTicks),
                SlowestCommNetMs = ToMs(slowestCommNetTicks),
                SlowestFlagsMs = ToMs(slowestFlagsTicks),
                Gc0Delta = GC.CollectionCount(0) - gc0AtStart,
                Gc1Delta = GC.CollectionCount(1) - gc1AtStart,
                Gc2Delta = GC.CollectionCount(2) - gc2AtStart,
            };
            if (IsSlowPass(LastPass.TotalMs))
            {
                ParsekLog.WarnRateLimited("Diagnostics", SlowPassRateLimitKey,
                    FormatSlowPass(LastPass), SlowPassWarnIntervalSeconds);
            }
        }

        private double ToMs(long ticks) => ticks / ticksPerMs;

        /// <summary>Whether a playback flags pass is slow enough to warn about. Pure.</summary>
        internal static bool IsSlowPass(double totalMs) =>
            !double.IsNaN(totalMs) && totalMs > SlowPassThresholdMs;

        /// <summary>The slow-pass Warn text. Pure; invariant culture.</summary>
        internal static string FormatSlowPass(PlaybackFlagsPassSample s)
        {
            return string.Format(CultureInfo.InvariantCulture,
                "Playback flags pass slow: total={0:F1}ms setup={1:F1}ms recordings={2} " +
                "slowest={3:F1}ms index={4} rec={5} (pre={6:F1}ms spawn={7:F1}ms commnet={8:F1}ms flags={9:F1}ms) " +
                "gc0=+{10} gc1=+{11} gc2=+{12} frame={13}",
                s.TotalMs, s.SetupMs, s.RecordingCount,
                s.SlowestMs, s.SlowestIndex, s.SlowestRecordingId ?? "(none)",
                s.SlowestPreMs, s.SlowestSpawnMs, s.SlowestCommNetMs, s.SlowestFlagsMs,
                s.Gc0Delta, s.Gc1Delta, s.Gc2Delta, s.Frame);
        }
    }

    /// <summary>
    /// Watches the real time between two consecutive flight-scene <c>ParsekFlight.Update</c>
    /// calls and logs (Info) when it exceeds <see cref="GapThresholdSeconds"/>, with the garbage
    /// collections and managed heap size across the gap and, when the previous frame ran the
    /// playback flags pass, that pass's numbers (todo PLAYBACK-FLAGS-STALL-UNTIMED). It tells a
    /// stall inside Parsek's flags pass from a stop-the-world collection or a stall elsewhere.
    /// The per-frame cost is one <see cref="Stopwatch.GetTimestamp"/> and three
    /// <see cref="GC.CollectionCount"/> reads; the first tick of an instance only sets the
    /// baseline (one instance per flight scene, so a scene load is never measured).
    /// </summary>
    internal sealed class FrameGapWatchdog
    {
        internal const double GapThresholdSeconds = 2.0;
        internal const double GapWarnIntervalSeconds = 5.0;
        internal const string GapRateLimitKey = "frame-gap";

        private readonly long ticksPerSecond;
        private bool hasBaseline;
        private long lastTimestamp;
        private int lastFrame;
        private int lastGc0;
        private int lastGc1;
        private int lastGc2;

        internal FrameGapWatchdog()
            : this(Stopwatch.Frequency)
        {
        }

        internal FrameGapWatchdog(long ticksPerSecond)
        {
            this.ticksPerSecond = ticksPerSecond;
        }

        internal void Tick(int frame, PlaybackFlagsPassSample lastPass) =>
            TickAt(Stopwatch.GetTimestamp(), frame, GC.CollectionCount(0), GC.CollectionCount(1),
                GC.CollectionCount(2), lastPass);

        /// <summary>The testable core: returns true when it warned.</summary>
        internal bool TickAt(long now, int frame, int gc0, int gc1, int gc2,
            PlaybackFlagsPassSample lastPass)
        {
            bool warned = false;
            if (hasBaseline)
            {
                double gapSeconds = (now - lastTimestamp) / (double)ticksPerSecond;
                if (IsFrameGap(gapSeconds))
                {
                    bool passInGap = PassBelongsToGap(lastPass, lastFrame);
                    ParsekLog.InfoRateLimited("Diagnostics", GapRateLimitKey,
                        FormatFrameGap(gapSeconds, lastFrame, frame,
                            gc0 - lastGc0, gc1 - lastGc1, gc2 - lastGc2,
                            GC.GetTotalMemory(false), passInGap, lastPass),
                        GapWarnIntervalSeconds);
                    warned = true;
                }
            }
            hasBaseline = true;
            lastTimestamp = now;
            lastFrame = frame;
            lastGc0 = gc0;
            lastGc1 = gc1;
            lastGc2 = gc2;
            return warned;
        }

        /// <summary>Whether the real time between two Updates is a gap worth a log line. Pure.</summary>
        internal static bool IsFrameGap(double gapSeconds) =>
            !double.IsNaN(gapSeconds) && gapSeconds > GapThresholdSeconds;

        /// <summary>
        /// Whether the last playback flags pass ran inside the gap: the watchdog ticks at the
        /// top of <c>ParsekFlight.Update</c> and the pass runs later in the same Update, so the
        /// pass of the previous tick's frame lies between the two ticks. Pure.
        /// </summary>
        internal static bool PassBelongsToGap(PlaybackFlagsPassSample lastPass, int previousTickFrame) =>
            lastPass.Valid && lastPass.Frame == previousTickFrame;

        /// <summary>The frame-gap log text. Pure; invariant culture.</summary>
        internal static string FormatFrameGap(double gapSeconds, int fromFrame, int toFrame,
            int gc0Delta, int gc1Delta, int gc2Delta, long totalMemoryBytes,
            bool passInGap, PlaybackFlagsPassSample pass)
        {
            string head = string.Format(CultureInfo.InvariantCulture,
                "Frame gap: {0:F2}s between flight Updates (frame {1} -> {2}) " +
                "gc0=+{3} gc1=+{4} gc2=+{5} managedHeap={6:F1}MiB",
                gapSeconds, fromFrame, toFrame, gc0Delta, gc1Delta, gc2Delta,
                totalMemoryBytes / (1024.0 * 1024.0));
            if (!passInGap)
                return head + "; playbackFlagsPass=none-in-gap";
            return head + string.Format(CultureInfo.InvariantCulture,
                "; playbackFlagsPass total={0:F1}ms slowest={1:F1}ms index={2} rec={3} " +
                "(pre={4:F1}ms spawn={5:F1}ms commnet={6:F1}ms flags={7:F1}ms) recordings={8} " +
                "passGc0=+{9} passGc1=+{10} passGc2=+{11}",
                pass.TotalMs, pass.SlowestMs, pass.SlowestIndex, pass.SlowestRecordingId ?? "(none)",
                pass.SlowestPreMs, pass.SlowestSpawnMs, pass.SlowestCommNetMs, pass.SlowestFlagsMs,
                pass.RecordingCount, pass.Gc0Delta, pass.Gc1Delta, pass.Gc2Delta);
        }
    }
}
