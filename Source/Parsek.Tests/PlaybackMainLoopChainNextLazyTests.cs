using System;
using System.Collections.Generic;
using System.Globalization;
using System.Reflection;
using System.Runtime.Serialization;
using UnityEngine;
using Xunit;

namespace Parsek.Tests
{
    /// <summary>
    /// The per-frame chain-next lookup in <see cref="GhostPlaybackEngine.UpdatePlaybackEntry"/> is made only
    /// where its answer is read (todo PLAYBACK-MAINLOOP-COST-PER-RECORDING): in range (the chain-seam shadow)
    /// or for a slot that still holds ghost state (the stale past-end cleanup). The host resolver scans the
    /// whole committed list, so an ended slot with no ghost state no longer pays for it every frame. These
    /// cells pin the decisions of a slot before its start, at the end-crossing frame, after its end, looped,
    /// in range and past its end with ghost state, and compare each frame's outputs against an engine with
    /// no resolver at all (the outputs a resolver answer cannot change must not change).
    /// </summary>
    [Collection("Sequential")]
    public class PlaybackMainLoopChainNextLazyTests : IDisposable
    {
        private readonly List<string> logLines = new List<string>();

        public PlaybackMainLoopChainNextLazyTests()
        {
            ParsekLog.ResetTestOverrides();
            ParsekLog.TestSinkForTesting = line => logLines.Add(line);
            ParsekLog.VerboseOverrideForTesting = true;
            GhostPlaybackLogic.ResetForTesting();
        }

        public void Dispose()
        {
            GhostPlaybackLogic.ResetForTesting();
            ParsekLog.ResetTestOverrides();
            ParsekLog.SuppressLogging = true;
        }

        [Theory]
        [InlineData(true, false, true)]
        [InlineData(true, true, true)]
        [InlineData(false, true, true)]
        [InlineData(false, false, false)]
        public void ShouldResolveChainNextForEntry_TruthTable(bool inRange, bool hasGhostState, bool expected)
        {
            Assert.Equal(expected,
                GhostPlaybackEngine.ShouldResolveChainNextForEntry(inRange, hasGhostState));
        }

        private static MockTrajectory Traj(string id, double start, double end)
        {
            var t = new MockTrajectory().WithTimeRange(start, end);
            t.RecordingId = id;
            t.VesselName = "V-" + id;
            return t;
        }

        private static TrajectoryPlaybackFlags Flags(string id, double chainEndUT)
            => new TrajectoryPlaybackFlags { recordingId = id, chainEndUT = chainEndUT, needsSpawn = true };

        private static FrameContext Ctx(double ut, float warp = 1f)
            => new FrameContext { currentUT = ut, warpRate = warp, protectedIndex = -1, protectedLoopCycleIndex = -1 };

        private static GameObject FakeLoadedGhost()
        {
            var ghost = (GameObject)FormatterServices.GetUninitializedObject(typeof(GameObject));
            FieldInfo cachedPtr = typeof(UnityEngine.Object).GetField(
                "m_CachedPtr", BindingFlags.Instance | BindingFlags.NonPublic);
            cachedPtr?.SetValue(ghost, new IntPtr(1));
            return ghost;
        }

        /// <summary>One slot's per-frame outputs: the completions it queued this frame and its completion latch.</summary>
        private static string RunEntry(GhostPlaybackEngine engine, int index,
            List<IPlaybackTrajectory> trajs, TrajectoryPlaybackFlags flags, FrameContext ctx)
        {
            int before = engine.PendingCompletedEventsForTesting.Count;
            int ghostsProcessed = 0;
            engine.UpdatePlaybackEntry(index, trajs[index], flags, trajs, ctx,
                suppressGhosts: ctx.warpRate > 1f, suppressVisualFx: true, ref ghostsProcessed);
            var parts = new List<string>();
            for (int k = before; k < engine.PendingCompletedEventsForTesting.Count; k++)
            {
                PlaybackCompletedEvent e = engine.PendingCompletedEventsForTesting[k];
                parts.Add(string.Format(CultureInfo.InvariantCulture,
                    "completed#{0} active={1} pastEff={2} loopFirstRun={3}",
                    e.Index, e.GhostWasActive, e.PastEffectiveEnd, e.LoopFirstRun));
            }
            parts.Add("fired=" + engine.HasPastEndCompletionFired(index));
            parts.Add("hasGhost=" + engine.HasGhost(index));
            parts.Add("processed=" + ghostsProcessed);
            return string.Join(" ", parts);
        }

        [UnityEntryFact]
        public void EndedSlotWithNoGhostState_SkipsTheLookup_AndKeepsEveryFrameOutput()
        {
            // A chain head [100, 1000] whose continuation (#1) exists but has no ghost. Frames:
            // before its start, inside its window is the in-range case below, the frame that
            // crosses its end (the one completion), and two later frames.
            var trajs = new List<IPlaybackTrajectory> { Traj("h0", 100, 1000), Traj("c1", 1000, 2000) };
            TrajectoryPlaybackFlags f0 = Flags("h0", 1000);

            var withResolver = new GhostPlaybackEngine(null);
            int calls = 0;
            withResolver.ResolveChainNextIndex = idx => { calls++; return idx == 0 ? 1 : -1; };
            var withoutResolver = new GhostPlaybackEngine(null);

            var transcript = new List<string>();
            foreach (double ut in new[] { 50.0, 1000.5, 1500.0, 50.0, 3000.0, 3001.0 })
            {
                string a = RunEntry(withResolver, 0, trajs, f0, Ctx(ut));
                string b = RunEntry(withoutResolver, 0, trajs, f0, Ctx(ut));
                Assert.Equal(b, a);
                transcript.Add("ut=" + ut.ToString("R", CultureInfo.InvariantCulture) + " " + a);
            }

            Assert.Equal(0, calls);
            Assert.Equal(new[]
            {
                "ut=50 fired=False hasGhost=False processed=0",
                "ut=1000.5 completed#0 active=False pastEff=True loopFirstRun=False fired=True hasGhost=False processed=0",
                "ut=1500 fired=True hasGhost=False processed=0",
                // A rewind before the start re-arms the completion; the next end crossing fires it once more.
                "ut=50 fired=False hasGhost=False processed=0",
                "ut=3000 completed#0 active=False pastEff=True loopFirstRun=False fired=True hasGhost=False processed=0",
                "ut=3001 fired=True hasGhost=False processed=0",
            }, transcript);
        }

        /// <summary>Todo SEAM-DOUBLE-GHOST: the loop's own cleanup asks whether the next piece's ghost is
        /// drawn, not whether it is built: one still in its first-frame hide leaves the old ghost up.</summary>
        [UnityEntryFact]
        public void EndedSlot_KeepsItsGhostWhileTheContinuationIsHidden_AndFreesItWhenItIsShown()
        {
            var trajs = new List<IPlaybackTrajectory> { Traj("h0", 100, 1000), Traj("c1", 1000, 2000) };
            var engine = new GhostPlaybackEngine(null) { DestroyGhostResourcesOverrideForTesting = s => { } };
            engine.ResolveChainNextIndex = idx => idx == 0 ? 1 : -1;
            engine.IsGhostHeld = idx => false;
            engine.MarkCompletionFiredForTesting(0);
            engine.ghostStates[0] = new GhostPlaybackState { ghost = FakeLoadedGhost(), vesselName = "V-h0" };
            engine.ghostStates[1] = new GhostPlaybackState
                { ghost = FakeLoadedGhost(), deferVisibilityUntilPlaybackSync = true };

            RunEntry(engine, 0, trajs, Flags("h0", 2000), Ctx(1000.02));
            Assert.True(engine.HasGhost(0));
            RunEntry(engine, 0, trajs, Flags("h0", 2000), Ctx(1000.04));
            Assert.True(engine.HasGhost(0));

            engine.ghostStates[1].deferVisibilityUntilPlaybackSync = false;
            RunEntry(engine, 0, trajs, Flags("h0", 2000), Ctx(1000.06));
            Assert.False(engine.HasGhost(0));
        }

        [UnityEntryFact]
        public void InRangeSlot_StillResolvesTheContinuation_AndIsShadowedByIt()
        {
            var engine = new GhostPlaybackEngine(null);
            int calls = 0;
            engine.ResolveChainNextIndex = idx => { calls++; return idx == 0 ? 1 : -1; };
            engine.ghostStates[1] = new GhostPlaybackState { ghost = FakeLoadedGhost() };
            var trajs = new List<IPlaybackTrajectory> { Traj("h0", 100, 1000), Traj("c1", 900, 2000) };

            string outputs = RunEntry(engine, 0, trajs, Flags("h0", 2000), Ctx(950));

            Assert.Equal(1, calls);
            Assert.Equal("fired=False hasGhost=False processed=0", outputs);
            Assert.Contains(logLines, l => l.Contains("[Engine]")
                && l.Contains("chain-shadowed by continuation slot #1"));
        }

        [UnityEntryFact]
        public void EndedSlotHoldingGhostState_StillResolvesTheContinuationForTheStaleCleanup()
        {
            // The slot ends while it still holds ghost state (no visuals): its completion is queued,
            // and the stale cleanup after delivery must still see continuation #1 (inactive) and
            // bridge-hold the head, exactly as before the lookup became lazy.
            var engine = new GhostPlaybackEngine(null);
            int calls = 0;
            engine.ResolveChainNextIndex = idx => { calls++; return idx == 0 ? 1 : -1; };
            engine.IsGhostHeld = idx => false;
            engine.ghostStates[0] = new GhostPlaybackState { vesselName = "V-h0" };
            var trajs = new List<IPlaybackTrajectory> { Traj("h0", 100, 1000), Traj("c1", 1000, 2000) };

            string outputs = RunEntry(engine, 0, trajs, Flags("h0", 1000), Ctx(1000.5));
            engine.RunStalePastEndCleanupsAfterCompletionDelivery(1000.5);

            Assert.Equal(1, calls);
            Assert.Equal("completed#0 active=False pastEff=True loopFirstRun=False fired=True hasGhost=True processed=0",
                outputs);
            Assert.True(engine.HasGhost(0));
            Assert.Contains(logLines, l => l.Contains("chain-bridge-hold: waiting for continuation slot #1"));
        }

        [UnityEntryFact]
        public void LoopedSlot_TakesTheLoopDispatch_WithoutTheLookup()
        {
            var trajs = new List<IPlaybackTrajectory> { Traj("l0", 100, 200).WithLoop(500) };
            TrajectoryPlaybackFlags f0 = Flags("l0", 200);
            var withResolver = new GhostPlaybackEngine(null);
            int calls = 0;
            withResolver.ResolveChainNextIndex = idx => { calls++; return -1; };
            var withoutResolver = new GhostPlaybackEngine(null);

            // Warp-hidden loop frames: the loop dispatch's headless exit, past the recording's end.
            foreach (double ut in new[] { 450.0, 1450.0 })
                Assert.Equal(
                    RunEntry(withoutResolver, 0, trajs, f0, Ctx(ut, 1000f)),
                    RunEntry(withResolver, 0, trajs, f0, Ctx(ut, 1000f)));

            Assert.Equal(0, calls);
        }
    }
}
