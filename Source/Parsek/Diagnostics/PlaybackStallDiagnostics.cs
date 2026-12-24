using System;
using System.Diagnostics;
using System.Globalization;

namespace Parsek
{
    /// <summary>
    /// One finished pass of the flight playback flags computation
    /// (<c>ParsekFlightPlaybackHost.ComputePlaybackFlags</c>): the whole pass, the setup before
    /// the per-recording loop, the slowest single iteration split into its parts with the garbage
    /// collections that ran inside it, and the garbage collections that ran during the pass. A
    /// value type kept by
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
        // the end-spawn and chain-suppression decisions (spawn, the sum of endSpawn and chain), the
        // Re-Fly settle, chain end and ghost CommNet inputs with the continuation hold (commnet),
        // and the flags record (flags).
        internal double SlowestPreMs;
        internal double SlowestSpawnMs;
        // The two halves of spawn: the end-spawn decision with its rewind-suppression presence read
        // and its one-shot vessel snapshot read from disk (endSpawn), and the ghost-chain
        // suppression with its rate-limited "Intermediate spawn suppressed" line (chain).
        internal double SlowestEndSpawnMs;
        internal double SlowestChainMs;
        internal double SlowestCommNetMs;
        internal double SlowestFlagsMs;
        // Garbage collections that ran inside the slowest iteration (GC.CollectionCount(0), which
        // counts every collection: Unity's Boehm collector reports one count for all generations).
        // A slow iteration with +1 here was a collection, not the iteration's own work.
        internal int SlowestGcDelta;
        internal int Gc0Delta;
        internal int Gc1Delta;
        internal int Gc2Delta;
    }

    /// <summary>
    /// Times the flight playback flags pass, which runs every frame over every committed
    /// recording before the engine's own frame budget stopwatch starts (todo
    /// PLAYBACK-FLAGS-STALL-UNTIMED). The per-iteration cost is a few
    /// <see cref="Stopwatch.GetTimestamp"/> reads, one <see cref="GC.CollectionCount"/> read and
    /// long subtractions: no allocation, no string, no log. The slowest iteration is kept as values (index, recording id reference,
    /// part times); a string is built only when <see cref="EndPass"/> logs a pass slower than
    /// <see cref="SlowPassThresholdMs"/>, after the rate limiter admitted the line.
    ///
    /// <para>The <c>...At</c> cores take the timestamp (and, where a collection count is read, the
    /// count) so tests can drive them with synthetic values; the plain methods read
    /// <see cref="Stopwatch.GetTimestamp"/> and <see cref="GC.CollectionCount"/>. An iteration
    /// that never marks its end-spawn half counts its whole spawn part as chain. An exception inside
    /// the pass skips <see cref="EndPass"/>; the next <see cref="BeginPass"/> starts clean.</para>
    /// </summary>
    internal sealed class PlaybackFlagsPassTimer
    {
        internal const double SlowPassThresholdMs = 250.0;
        internal const double SlowPassWarnIntervalSeconds = 5.0;
        // The rate-limit slot, composed once: the slot is claimed before the Warn text is built,
        // so a slow pass inside the interval (every frame of a long stall) allocates nothing.
        // TryClaimRateLimitSlot keys carry their own prefix, outside ParsekLog's W| / I| spaces.
        internal const string SlowPassRateLimitKey = "Diagnostics|playback-flags-pass";

        private readonly double ticksPerMs;

        private long passStart;
        private long loopStart;
        private long iterStart;
        private long markPre;
        private long markEndSpawn;
        private long markSpawn;
        private long markCommNet;
        private int gc0AtStart;
        private int gc1AtStart;
        private int gc2AtStart;
        private int iterGcBaseline;
        private int recordingCount;
        private long slowestTicks;
        private int slowestIndex;
        private string slowestRecordingId;
        private long slowestPreTicks;
        private long slowestSpawnTicks;
        private long slowestEndSpawnTicks;
        private long slowestChainTicks;
        private long slowestCommNetTicks;
        private long slowestFlagsTicks;
        private int slowestGcDelta;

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
        internal void MarkLoopStart() => MarkLoopStartAt(Stopwatch.GetTimestamp(), GC.CollectionCount(0));
        internal void BeginIteration() => BeginIterationAt(Stopwatch.GetTimestamp());
        internal void MarkPre() => MarkPreAt(Stopwatch.GetTimestamp());
        internal void MarkEndSpawn() => MarkEndSpawnAt(Stopwatch.GetTimestamp());
        internal void MarkSpawn() => MarkSpawnAt(Stopwatch.GetTimestamp());
        internal void MarkCommNet() => MarkCommNetAt(Stopwatch.GetTimestamp());

        internal void EndIteration(int index, string recordingId) =>
            EndIterationAt(Stopwatch.GetTimestamp(), index, recordingId, GC.CollectionCount(0));

        internal void EndPass(int frame) => EndPassAt(Stopwatch.GetTimestamp(), frame);

        internal void BeginPassAt(long now, int count)
        {
            passStart = now;
            loopStart = now;
            iterStart = now;
            markPre = now;
            markEndSpawn = now;
            markSpawn = now;
            markCommNet = now;
            recordingCount = count;
            slowestTicks = -1;
            slowestIndex = -1;
            slowestRecordingId = null;
            slowestPreTicks = 0;
            slowestSpawnTicks = 0;
            slowestEndSpawnTicks = 0;
            slowestChainTicks = 0;
            slowestCommNetTicks = 0;
            slowestFlagsTicks = 0;
            slowestGcDelta = 0;
            gc0AtStart = GC.CollectionCount(0);
            iterGcBaseline = gc0AtStart;
            gc1AtStart = GC.CollectionCount(1);
            gc2AtStart = GC.CollectionCount(2);
        }

        internal void MarkLoopStartAt(long now, int gcCount)
        {
            loopStart = now;
            iterGcBaseline = gcCount;
        }

        internal void BeginIterationAt(long now) => iterStart = now;

        internal void MarkPreAt(long now)
        {
            markPre = now;
            markEndSpawn = now;
        }

        internal void MarkEndSpawnAt(long now) => markEndSpawn = now;
        internal void MarkSpawnAt(long now) => markSpawn = now;
        internal void MarkCommNetAt(long now) => markCommNet = now;

        /// <summary>
        /// Ends one iteration. <paramref name="gcCount"/> is the collection count now; the
        /// collections since the previous iteration ended (or the loop started) belong to this
        /// iteration, since nothing runs between two iterations but the loop's own increment.
        /// </summary>
        internal void EndIterationAt(long now, int index, string recordingId, int gcCount)
        {
            int gcDelta = gcCount - iterGcBaseline;
            iterGcBaseline = gcCount;
            long elapsed = now - iterStart;
            if (elapsed <= slowestTicks)
                return;
            slowestTicks = elapsed;
            slowestIndex = index;
            slowestRecordingId = recordingId;
            slowestPreTicks = markPre - iterStart;
            slowestSpawnTicks = markSpawn - markPre;
            slowestEndSpawnTicks = markEndSpawn - markPre;
            slowestChainTicks = markSpawn - markEndSpawn;
            slowestCommNetTicks = markCommNet - markSpawn;
            slowestFlagsTicks = now - markCommNet;
            slowestGcDelta = gcDelta;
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
                SlowestEndSpawnMs = ToMs(slowestEndSpawnTicks),
                SlowestChainMs = ToMs(slowestChainTicks),
                SlowestCommNetMs = ToMs(slowestCommNetTicks),
                SlowestFlagsMs = ToMs(slowestFlagsTicks),
                SlowestGcDelta = slowestGcDelta,
                Gc0Delta = GC.CollectionCount(0) - gc0AtStart,
                Gc1Delta = GC.CollectionCount(1) - gc1AtStart,
                Gc2Delta = GC.CollectionCount(2) - gc2AtStart,
            };
            if (IsSlowPass(LastPass.TotalMs)
                && ParsekLog.TryClaimRateLimitSlot(SlowPassRateLimitKey, SlowPassWarnIntervalSeconds, out int suppressed))
            {
                ParsekLog.Warn("Diagnostics", suppressed > 0
                    ? FormatSlowPass(LastPass) + " | suppressed=" + suppressed.ToString(CultureInfo.InvariantCulture)
                    : FormatSlowPass(LastPass));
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
                "slowest={3:F1}ms index={4} rec={5} ({6}) " +
                "gc0=+{7} gc1=+{8} gc2=+{9} frame={10}",
                s.TotalMs, s.SetupMs, s.RecordingCount,
                s.SlowestMs, s.SlowestIndex, s.SlowestRecordingId ?? "(none)",
                FormatSlowestParts(s),
                s.Gc0Delta, s.Gc1Delta, s.Gc2Delta, s.Frame);
        }

        /// <summary>
        /// The slowest iteration's parts as one text, shared by the slow-pass and frame-gap lines:
        /// <c>pre spawn (endSpawn + chain) commnet flags</c> and the collections inside it. Pure;
        /// invariant culture.
        /// </summary>
        internal static string FormatSlowestParts(PlaybackFlagsPassSample s)
        {
            return string.Format(CultureInfo.InvariantCulture,
                "pre={0:F1}ms spawn={1:F1}ms endSpawn={2:F1}ms chain={3:F1}ms commnet={4:F1}ms " +
                "flags={5:F1}ms gc=+{6}",
                s.SlowestPreMs, s.SlowestSpawnMs, s.SlowestEndSpawnMs, s.SlowestChainMs,
                s.SlowestCommNetMs, s.SlowestFlagsMs, s.SlowestGcDelta);
        }
    }

    /// <summary>The timed parts of <c>ParsekFlight</c>'s own frame work.</summary>
    internal enum FrameWorkPart
    {
        /// <summary>The whole of Update after the watchdog's tick, playback included.</summary>
        Update,
        /// <summary>The timeline playback inside Update: the flags pass and the ghost engine.</summary>
        Playback,
        LateUpdate,
        /// <summary>Every OnGUI event of the frame together: map markers and windows.</summary>
        Gui,
    }

    /// <summary>
    /// Watches the real time between two consecutive flight-scene <c>ParsekFlight.Update</c>
    /// calls and logs (Info) when it exceeds <see cref="GapThresholdSeconds"/>, or, as a short
    /// stall under its own rate-limit slot, when it exceeds <see cref="ShortGapThresholdSeconds"/>
    /// and <see cref="ShortGapUsualFactor"/> times the usual frame (a PC whose every frame is slow
    /// has no stall to report). The line carries the garbage collections and managed heap size
    /// across the gap, the time <c>ParsekFlight</c>'s own callbacks took in it and, when the
    /// previous frame ran the playback flags pass, that pass's numbers (todos
    /// PLAYBACK-FLAGS-STALL-UNTIMED, REWATCH-UNEXPLAINED-SHORT-STALLS). It tells a stall inside
    /// Parsek's frame work from a collection or a stall elsewhere.
    /// The per-frame cost is a few <see cref="Stopwatch.GetTimestamp"/> and three
    /// <see cref="GC.CollectionCount"/> reads; the first tick of an instance only sets the
    /// baseline (one instance per flight scene, so a scene load is never measured).
    /// </summary>
    internal sealed class FrameGapWatchdog
    {
        internal const double GapThresholdSeconds = 2.0;
        internal const double GapWarnIntervalSeconds = 5.0;
        internal const string GapRateLimitKey = "Diagnostics|frame-gap";

        internal const double ShortGapThresholdSeconds = 0.1;
        internal const double ShortGapUsualFactor = 3.0;
        internal const string ShortGapRateLimitKey = "Diagnostics|frame-gap-short";

        // The usual frame follows the measured frames slowly, and one long freeze counts as half a
        // second at most, so it does not hide the stalls of the next minute.
        private const double UsualFrameWeight = 0.05;
        private const double UsualFrameSampleCapSeconds = 0.5;

        private readonly long ticksPerSecond;
        private readonly long[] workTicks = new long[4];
        private bool hasBaseline;
        private double usualSeconds;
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

        /// <summary>Times one part of the frame until disposed. A value type: no allocation.</summary>
        internal readonly struct WorkScope : IDisposable
        {
            private readonly FrameGapWatchdog owner;
            private readonly FrameWorkPart part;
            private readonly long start;

            internal WorkScope(FrameGapWatchdog owner, FrameWorkPart part)
            {
                this.owner = owner;
                this.part = part;
                start = Stopwatch.GetTimestamp();
            }

            public void Dispose() => owner?.NoteWork(part, Stopwatch.GetTimestamp() - start);
        }

        internal WorkScope Time(FrameWorkPart part) => new WorkScope(this, part);

        /// <summary>Adds time spent in one part since the last tick.</summary>
        internal void NoteWork(FrameWorkPart part, long ticks) => workTicks[(int)part] += ticks;

        internal void Tick(int frame, PlaybackFlagsPassSample lastPass) =>
            TickAt(Stopwatch.GetTimestamp(), frame, GC.CollectionCount(0), GC.CollectionCount(1),
                GC.CollectionCount(2), lastPass);

        /// <summary>
        /// The testable core: returns true when the gap was one to report (its line may still be
        /// held back by the rate limit).
        /// </summary>
        internal bool TickAt(long now, int frame, int gc0, int gc1, int gc2,
            PlaybackFlagsPassSample lastPass)
        {
            bool reported = false;
            if (hasBaseline)
            {
                double gapSeconds = (now - lastTimestamp) / (double)ticksPerSecond;
                bool longGap = IsFrameGap(gapSeconds);
                if (longGap || IsShortFrameGap(gapSeconds, usualSeconds))
                {
                    reported = true;
                    // The slot is claimed before the text is built: a held-back line allocates nothing.
                    if (ParsekLog.TryClaimRateLimitSlot(
                            longGap ? GapRateLimitKey : ShortGapRateLimitKey,
                            GapWarnIntervalSeconds, out int suppressed))
                    {
                        string text = FormatFrameGap(gapSeconds, usualSeconds, lastFrame, frame,
                            gc0 - lastGc0, gc1 - lastGc1, gc2 - lastGc2, GC.GetTotalMemory(false),
                            WorkMs(FrameWorkPart.Update), WorkMs(FrameWorkPart.Playback),
                            WorkMs(FrameWorkPart.LateUpdate), WorkMs(FrameWorkPart.Gui),
                            PassBelongsToGap(lastPass, lastFrame), lastPass);
                        ParsekLog.Info("Diagnostics", suppressed > 0
                            ? text + " | suppressed=" + suppressed.ToString(CultureInfo.InvariantCulture)
                            : text);
                    }
                }
                double sample = Math.Min(gapSeconds, UsualFrameSampleCapSeconds);
                usualSeconds = usualSeconds <= 0.0
                    ? sample
                    : usualSeconds + (sample - usualSeconds) * UsualFrameWeight;
            }
            hasBaseline = true;
            lastTimestamp = now;
            lastFrame = frame;
            lastGc0 = gc0;
            lastGc1 = gc1;
            lastGc2 = gc2;
            Array.Clear(workTicks, 0, workTicks.Length);
            return reported;
        }

        private double WorkMs(FrameWorkPart part) =>
            workTicks[(int)part] * 1000.0 / ticksPerSecond;

        /// <summary>Whether the real time between two Updates is a gap worth a log line. Pure.</summary>
        internal static bool IsFrameGap(double gapSeconds) =>
            !double.IsNaN(gapSeconds) && gapSeconds > GapThresholdSeconds;

        /// <summary>
        /// Whether a gap is a short stall: a frame a player sees as a hitch that also stands out
        /// from the usual frame. False while the usual frame is unknown (0). Pure.
        /// </summary>
        internal static bool IsShortFrameGap(double gapSeconds, double usualSeconds) =>
            usualSeconds > 0.0
            && gapSeconds > ShortGapThresholdSeconds
            && gapSeconds > usualSeconds * ShortGapUsualFactor;

        /// <summary>
        /// Whether the last playback flags pass ran inside the gap: the watchdog ticks at the
        /// top of <c>ParsekFlight.Update</c> and the pass runs later in the same Update, so the
        /// pass of the previous tick's frame lies between the two ticks. Pure.
        /// </summary>
        internal static bool PassBelongsToGap(PlaybackFlagsPassSample lastPass, int previousTickFrame) =>
            lastPass.Valid && lastPass.Frame == previousTickFrame;

        /// <summary>The frame-gap log text. Pure; invariant culture.</summary>
        internal static string FormatFrameGap(double gapSeconds, double usualSeconds, int fromFrame, int toFrame,
            int gc0Delta, int gc1Delta, int gc2Delta, long totalMemoryBytes,
            double updateMs, double playbackMs, double lateUpdateMs, double guiMs,
            bool passInGap, PlaybackFlagsPassSample pass)
        {
            string head = string.Format(CultureInfo.InvariantCulture,
                "Frame gap: {0:F2}s between flight Updates (frame {1} -> {2}, usual {7:F3}s) " +
                "gc0=+{3} gc1=+{4} gc2=+{5} managedHeap={6:F1}MiB; parsekFlight " +
                "update={8:F1}ms (playback={9:F1}ms) lateUpdate={10:F1}ms gui={11:F1}ms",
                gapSeconds, fromFrame, toFrame, gc0Delta, gc1Delta, gc2Delta,
                totalMemoryBytes / (1024.0 * 1024.0), usualSeconds,
                updateMs, playbackMs, lateUpdateMs, guiMs);
            if (!passInGap)
                return head + "; playbackFlagsPass=none-in-gap";
            return head + string.Format(CultureInfo.InvariantCulture,
                "; playbackFlagsPass total={0:F1}ms slowest={1:F1}ms index={2} rec={3} " +
                "({4}) recordings={5} passGc0=+{6} passGc1=+{7} passGc2=+{8}",
                pass.TotalMs, pass.SlowestMs, pass.SlowestIndex, pass.SlowestRecordingId ?? "(none)",
                PlaybackFlagsPassTimer.FormatSlowestParts(pass),
                pass.RecordingCount, pass.Gc0Delta, pass.Gc1Delta, pass.Gc2Delta);
        }
    }
}
