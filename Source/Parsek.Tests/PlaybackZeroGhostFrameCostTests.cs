using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Reflection;
using System.Text.RegularExpressions;
using UnityEngine;
using Xunit;

namespace Parsek.Tests
{
    /// <summary>
    /// Todo PLAYBACK-ZERO-GHOST-SPIKES-1207: the flight playback loop over a career of ended
    /// recordings with no ghost on screen allocates nothing per frame (so it neither feeds the
    /// garbage collector nor is a likely site for a collection to start inside the timed span),
    /// the rate-limited lines it used to build and throw away every frame still print at their
    /// cadence with the same content, and the budget line carries the per-phase split and the
    /// number of collections that ran inside the span.
    ///
    /// Allocation is read with the runtime's per-thread allocated-bytes counter, which mono (CI)
    /// has and the Windows .NET Framework test host does not; there the allocation cells return
    /// without asserting. The frame tail's Unity clock read goes through
    /// <see cref="GhostPlaybackEngine.RealtimeSinceStartupOverrideForTesting"/> so whole frames run.
    /// </summary>
    [Collection("Sequential")]
    public class PlaybackZeroGhostFrameCostTests : IDisposable
    {
        private readonly List<string> logLines = new List<string>();
        // Binary-exact steps (64 frames per log second) so the rate-limit cadences are exact.
        private const double FrameSeconds = 1.0 / 64.0;
        private double logClock = 1024.0;

        public PlaybackZeroGhostFrameCostTests()
        {
            ParsekLog.ResetTestOverrides();
            ParsekLog.TestSinkForTesting = line => logLines.Add(line);
            ParsekLog.VerboseOverrideForTesting = true;
            ParsekLog.ClockOverrideForTesting = () => logClock;
            GhostPlaybackLogic.ResetForTesting();
            DiagnosticsState.ResetForTesting();
            DiagnosticsComputation.ResetForTesting();
            GhostPlaybackEngine.RealtimeSinceStartupOverrideForTesting = () => 1f;
        }

        public void Dispose()
        {
            GhostPlaybackEngine.RealtimeSinceStartupOverrideForTesting = null;
            GhostPlaybackLogic.ResetForTesting();
            DiagnosticsState.ResetForTesting();
            DiagnosticsComputation.ResetForTesting();
            ParsekLog.ResetTestOverrides();
            ParsekLog.SuppressLogging = true;
        }

        private static readonly MethodInfo AllocatedBytesMethod = typeof(GC).GetMethod(
            "GetAllocatedBytesForCurrentThread",
            BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic);

        // A typed delegate, not MethodInfo.Invoke: Invoke boxes the result inside the measured span.
        private static readonly Func<long> AllocatedBytesReader = AllocatedBytesMethod == null
            ? null
            : (Func<long>)Delegate.CreateDelegate(typeof(Func<long>), AllocatedBytesMethod);

        private static long AllocatedBytes() => AllocatedBytesReader();

        private sealed class InertPositioner : IGhostPositioner
        {
            public void InterpolateAndPosition(int index, IPlaybackTrajectory traj, GhostPlaybackState state, double ut, bool suppressFx) { }
            public void InterpolateAndPositionRelative(int index, IPlaybackTrajectory traj, GhostPlaybackState state, double ut, bool suppressFx, RelativeSectionPlaybackTarget target) { }
            public bool TryPositionFromBodyFixedPrimary(int index, IPlaybackTrajectory traj, GhostPlaybackState state, double playbackUT, RelativeSectionPlaybackTarget target, out double bracketBeforeUT, out double bracketAfterUT)
            {
                bracketBeforeUT = double.NaN;
                bracketAfterUT = double.NaN;
                return false;
            }
            public void PositionAtPoint(int index, IPlaybackTrajectory traj, GhostPlaybackState state, TrajectoryPoint point) { }
            public void PositionAtSurface(int index, IPlaybackTrajectory traj, GhostPlaybackState state) { }
            public void PositionFromOrbit(int index, IPlaybackTrajectory traj, GhostPlaybackState state, double ut) { }
            public void PositionLoop(int index, IPlaybackTrajectory traj, GhostPlaybackState state, double ut, bool suppressFx) { }
            public bool TryResolveExplosionAnchorPosition(int index, IPlaybackTrajectory traj, GhostPlaybackState state, out Vector3 worldPosition)
            {
                worldPosition = default(Vector3);
                return false;
            }
            public ZoneRenderingResult ApplyZoneRendering(int index, GhostPlaybackState state, IPlaybackTrajectory traj, double distance, double playbackUT, int protectedIndex)
                => default(ZoneRenderingResult);
        }

        private const int CareerSize = 199;
        private const double NowUT = 500000.0;

        /// <summary>A committed-recording shape: flat points plus Absolute track sections over them.</summary>
        private static Recording MakeRecording(int n, double startUT, int points, int sections)
        {
            var rec = new Recording
            {
                RecordingId = "rec-" + n.ToString(CultureInfo.InvariantCulture),
                VesselName = "Vessel " + n.ToString(CultureInfo.InvariantCulture),
            };
            for (int k = 0; k < points; k++)
                rec.Points.Add(new TrajectoryPoint { ut = startUT + k, bodyName = "Kerbin", altitude = 100 + k });
            int perSection = Math.Max(2, points / sections);
            for (int s = 0; s < sections; s++)
            {
                var frames = new List<TrajectoryPoint>();
                for (int k = s * perSection; k < Math.Min(points, (s + 1) * perSection); k++)
                    frames.Add(rec.Points[k]);
                if (frames.Count == 0)
                    break;
                rec.TrackSections.Add(new TrackSection
                {
                    referenceFrame = ReferenceFrame.Absolute,
                    environment = SegmentEnvironment.Atmospheric,
                    startUT = frames[0].ut,
                    endUT = frames[frames.Count - 1].ut,
                    frames = frames,
                });
            }
            return rec;
        }

        /// <summary>
        /// A career at a UT past most of its recordings: ended slots (the bulk), slots still in
        /// the future (before their activation start, so the frame summary has a non-zero skip
        /// counter every frame), slots the host skips (ghost hidden), and one with no data.
        /// </summary>
        private static void BuildCareer(out List<IPlaybackTrajectory> trajs, out TrajectoryPlaybackFlags[] flags)
        {
            trajs = new List<IPlaybackTrajectory>();
            var flagList = new List<TrajectoryPlaybackFlags>();
            for (int n = 0; n < CareerSize; n++)
            {
                bool future = n % 20 == 0;
                bool hidden = n % 25 == 3;
                Recording rec = n == 7
                    ? new Recording { RecordingId = "rec-empty", VesselName = "Empty" }
                    : MakeRecording(n, future ? NowUT + 1e6 : 1000.0 + n * 400.0, 300, 12);
                trajs.Add(rec);
                flagList.Add(new TrajectoryPlaybackFlags
                {
                    recordingId = rec.RecordingId,
                    chainEndUT = rec.EndUT,
                    skipGhost = hidden,
                    skipReason = hidden ? GhostPlaybackSkipReason.PlaybackDisabled : GhostPlaybackSkipReason.None,
                });
            }
            flags = flagList.ToArray();
        }

        private static FrameContext Ctx(float warp, ReFlySessionMarker marker) => new FrameContext
        {
            currentUT = NowUT,
            warpRate = warp,
            protectedIndex = -1,
            protectedLoopCycleIndex = -1,
            activeReFlyMarker = marker,
        };

        private void RunFrames(GhostPlaybackEngine engine, List<IPlaybackTrajectory> trajs,
            TrajectoryPlaybackFlags[] flags, ref FrameContext ctx, int frames)
        {
            for (int f = 0; f < frames; f++)
            {
                ctx.currentUT += 0.02;
                logClock += FrameSeconds;
                engine.UpdatePlayback(trajs, flags, ctx);
            }
        }

        private int measuredFirstLine;

        // The lines logged inside the measured window, for a failure message.
        private string MeasuredLines() => string.Join(" || ", logLines.Skip(measuredFirstLine)
            .Select(l => l.Length > 160 ? l.Substring(0, 160) : l));

        private long MeasureSteadyBytes(ReFlySessionMarker marker, float warp, int frames)
        {
            BuildCareer(out List<IPlaybackTrajectory> trajs, out TrajectoryPlaybackFlags[] flags);
            var engine = new GhostPlaybackEngine(new InertPositioner());
            FrameContext ctx = Ctx(warp, marker);
            // Warm-up: the end-crossing completions, first-seen rate-limit entries and JIT.
            RunFrames(engine, trajs, flags, ref ctx, 30);
            measuredFirstLine = logLines.Count;
            // A frame the shared test machine slows past the 8 ms budget formats the budget
            // line (designed, and only on such a frame); those frames are left out of the sum.
            long bytes = 0;
            int counted = 0;
            for (int f = 0; f < frames; f++)
            {
                long before = AllocatedBytes();
                RunFrames(engine, trajs, flags, ref ctx, 1);
                long frameBytes = AllocatedBytes() - before;
                if (DiagnosticsState.playbackBudget.totalMicroseconds / 1000.0
                    > DiagnosticsComputation.PlaybackBudgetThresholdMs)
                    continue;
                bytes += frameBytes;
                counted++;
            }
            Assert.True(counted >= frames / 2, "only " + counted + " of " + frames + " frames stayed under the budget");
            return bytes;
        }

        [UnityEntryFact]
        public void ZeroGhostCareerFrames_AllocateNothing_AtOneX()
        {
            if (AllocatedBytesMethod == null)
                return;
            // 250 measured frames end before the frame summary's next 5 s print. The summary
            // alone used to cost about 4 KB a frame here (formatted every frame a skip counter
            // is non-zero), and each guard-skipped slot 56 bytes (the trace closure, built
            // before its gate).
            long bytes = MeasureSteadyBytes(null, 1f, 250);
            Assert.True(bytes < 1024, "steady zero-ghost frames allocated " + bytes + " bytes over 250 frames; lines: " + MeasuredLines());
        }

        [UnityEntryFact]
        public void ZeroGhostCareerFrames_AllocateNothing_AtHighWarp()
        {
            if (AllocatedBytesMethod == null)
                return;
            long bytes = MeasureSteadyBytes(null, 100000f, 250);
            Assert.True(bytes < 1024, "steady high-warp zero-ghost frames allocated " + bytes + " bytes over 250 frames; lines: " + MeasuredLines());
        }

        [UnityEntryFact]
        public void ZeroGhostCareerFrames_InAReFlySession_BuildTheIterationTraceOnlyWhenItPrints()
        {
            if (AllocatedBytesMethod == null)
                return;
            // 330 frames at 64 frames a log second: the iteration trace (1 s cadence) prints on 6
            // of them (one in the warm-up). It used to be built on every frame (about 170 KB a
            // frame for this career) and thrown away on all but those.
            int before = logLines.Count(l => l.Contains(GhostPlaybackEngine.EngineFrameIterMessagePrefix));
            long bytes = MeasureSteadyBytes(new ReFlySessionMarker(), 1f, 300);
            int printed = logLines.Count(l => l.Contains(GhostPlaybackEngine.EngineFrameIterMessagePrefix)) - before;
            Assert.Equal(6, printed);
            Assert.True(bytes / 300 < 20_000, "Re-Fly frames allocated " + bytes + " bytes over 300 frames");
        }

        [UnityEntryFact]
        public void RateLimitedLines_StillPrintAtTheirCadence_WithTheSameContent()
        {
            BuildCareer(out List<IPlaybackTrajectory> trajs, out TrajectoryPlaybackFlags[] flags);
            var engine = new GhostPlaybackEngine(new InertPositioner());
            FrameContext ctx = Ctx(1f, new ReFlySessionMarker());
            // 150 frames = 2.34 log seconds: the frame summary (5 s) prints once and the
            // iteration trace (1 s) three times (frames 1, 65 and 129), the later two carrying
            // the 63 frames each suppressed.
            RunFrames(engine, trajs, flags, ref ctx, 150);

            List<string> summaries = logLines.Where(l => l.Contains("[Engine]") && l.Contains("Frame: spawned=0")).ToList();
            string summary = Assert.Single(summaries);
            Assert.Contains("beforeActivation=10", summary);
            Assert.Contains("playbackDisabled=8", summary);
            Assert.Contains("noRenderableData=1", summary);

            List<string> traces = logLines.Where(l => l.Contains("[Engine]")
                && l.Contains(GhostPlaybackEngine.EngineFrameIterMessagePrefix)).ToList();
            Assert.Equal(3, traces.Count);
            foreach (string trace in traces)
            {
                Assert.Equal(CareerSize, Regex.Matches(trace, @"\[i=\d+ rec=").Count);
                Assert.Contains("[i=0 rec=rec-0 skip=None", trace);
                Assert.Contains("[i=3 rec=rec-3 skip=" + GhostPlaybackSkipReason.PlaybackDisabled.ToLogToken(), trace);
                Assert.Contains("[out:none]", trace);
            }
            Assert.DoesNotContain("suppressed=", traces[0]);
            Assert.EndsWith("| suppressed=63", traces[1]);
            Assert.EndsWith("| suppressed=63", traces[2]);
        }

        [Fact]
        public void BudgetLine_CarriesThePhaseSplitTrajectoriesAndGcCount()
        {
            var phases = new PlaybackBudgetPhases
            {
                mainLoopMicroseconds = 19_400,
                deferredCreatedEventsMicroseconds = 30,
                deferredCompletedEventsMicroseconds = 20,
                observabilityCaptureMicroseconds = 150,
                trajectoriesIterated = 199,
                gcCollectionsDuringFrame = 1,
            };

            DiagnosticsComputation.CheckPlaybackBudgetThresholdWithBreakdown(19_600, 0, 1f, phases);

            string line = Assert.Single(logLines, l => l.Contains("Playback frame budget exceeded"));
            Assert.Contains("[WARN][Diagnostics] Playback frame budget exceeded: 19.6ms (0 ghosts, warp: 1x)"
                + " phases[mainLoop=19.40ms spawn=0.00ms destroy=0.00ms deferred=0.05ms observability=0.15ms]"
                + " trajectories=199 gcCollections=1", line);
            string breakdown = Assert.Single(logLines, l => l.Contains("Playback mainLoop breakdown"));
            Assert.EndsWith("warp=1x gcCollections=1", breakdown);
        }

        [UnityEntryFact]
        public void CollectionInsideTheTimedSpan_IsCountedOnTheBudgetLine()
        {
            BuildCareer(out List<IPlaybackTrajectory> trajs, out TrajectoryPlaybackFlags[] flags);
            var engine = new GhostPlaybackEngine(new InertPositioner());
            FrameContext ctx = Ctx(1f, null);
            bool stall = false;
            // The pre-start hold query runs inside the loop for each slot before its start; on
            // the stalled frame slot 0's forces a nursery collection and outlasts the 8 ms budget.
            // Mono answers a request made while its concurrent major collection runs by finishing
            // that one, which does not move the nursery count, so the request is repeated until the
            // count moves.
            engine.IsPreStartHeld = idx =>
            {
                if (stall && idx == 0)
                {
                    int before = GC.CollectionCount(0);
                    for (int i = 0; i < 10 && GC.CollectionCount(0) == before; i++) GC.Collect(0);
                    System.Threading.Thread.Sleep(15);
                }
                return false;
            };
            RunFrames(engine, trajs, flags, ref ctx, 5);
            logLines.Clear();
            logClock += 60.0; // past the budget line's 30 s rate limit
            stall = true;
            RunFrames(engine, trajs, flags, ref ctx, 1);

            string line = Assert.Single(logLines, l => l.Contains("Playback frame budget exceeded"));
            Match m = Regex.Match(line, @" trajectories=(\d+) gcCollections=(\d+)");
            Assert.True(m.Success, line);
            Assert.Equal(CareerSize.ToString(CultureInfo.InvariantCulture), m.Groups[1].Value);
            Assert.True(int.Parse(m.Groups[2].Value, CultureInfo.InvariantCulture) >= 1, line);
        }
    }
}
