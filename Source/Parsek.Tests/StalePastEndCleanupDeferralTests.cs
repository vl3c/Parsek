using System;
using System.Collections.Generic;
using System.Runtime.Serialization;
using Xunit;

namespace Parsek.Tests
{
    /// <summary>
    /// D18-HELD-GHOST-DESTROYED-BY-STALE-PAST-END-CLEANUP-SAME-FRAME: the engine's stale
    /// past-end cleanup must not destroy a ghost whose completion event has not reached the
    /// policy yet, because the policy may hold that ghost for a blocked spawn (design 13.5).
    /// The engine cells drive the real frame-tail sequence (queue completion, loop stale step,
    /// event delivery, post-delivery pass) with a fake policy subscribed to the completion.
    /// </summary>
    [Collection("Sequential")]
    public class StalePastEndCleanupDeferralTests : IDisposable
    {
        private readonly List<string> logLines = new List<string>();

        public StalePastEndCleanupDeferralTests()
        {
            ParsekLog.ResetTestOverrides();
            RecordingStore.ResetForTesting();
            GhostPlaybackLogic.ResetForTesting();
            ParsekScenario.SetInstanceForTesting(null);
            ParsekLog.VerboseOverrideForTesting = true;
            ParsekLog.TestSinkForTesting = line => logLines.Add(line);
        }

        public void Dispose()
        {
            ParsekLog.ResetTestOverrides();
            RecordingStore.ResetForTesting();
            GhostPlaybackLogic.ResetForTesting();
            ParsekScenario.SetInstanceForTesting(null);
        }

        private static Recording MakeRecording(string id = "rec-held-ghost")
        {
            return new Recording
            {
                RecordingId = id,
                VesselName = "Logi Cargo Rig",
            };
        }

        private static TrajectoryPlaybackFlags MakeFlags(Recording rec)
        {
            return new TrajectoryPlaybackFlags
            {
                recordingId = rec.RecordingId,
                needsSpawn = true,
                chainEndUT = 100.0,
            };
        }

        private static GhostPlaybackEngine MakeEngine()
        {
            return new GhostPlaybackEngine(null)
            {
                DestroyGhostResourcesOverrideForTesting = state => { },
            };
        }

        // ---- pure decision ----

        [Fact]
        public void Decide_PendingCompletionNotHeld_Defers()
        {
            Assert.Equal(GhostPlaybackEngine.StalePastEndCleanupDecision.DeferUntilCompletionDelivered,
                GhostPlaybackEngine.DecideStalePastEndCleanup(
                    hasState: true, completionFired: true, ghostHeld: false,
                    completionPendingDelivery: true));
        }

        [Fact]
        public void Decide_DeliveredNotHeld_Destroys()
        {
            Assert.Equal(GhostPlaybackEngine.StalePastEndCleanupDecision.Destroy,
                GhostPlaybackEngine.DecideStalePastEndCleanup(
                    hasState: true, completionFired: true, ghostHeld: false,
                    completionPendingDelivery: false));
        }

        [Theory]
        [InlineData(true)]
        [InlineData(false)]
        public void Decide_Held_Keeps(bool pending)
        {
            Assert.Equal(GhostPlaybackEngine.StalePastEndCleanupDecision.KeepHeld,
                GhostPlaybackEngine.DecideStalePastEndCleanup(
                    hasState: true, completionFired: true, ghostHeld: true,
                    completionPendingDelivery: pending));
        }

        [Theory]
        [InlineData(false, true)]
        [InlineData(true, false)]
        [InlineData(false, false)]
        public void Decide_NoStateOrNotCompleted_NotApplicable(bool hasState, bool completionFired)
        {
            Assert.Equal(GhostPlaybackEngine.StalePastEndCleanupDecision.NotApplicable,
                GhostPlaybackEngine.DecideStalePastEndCleanup(
                    hasState, completionFired, ghostHeld: false, completionPendingDelivery: true));
        }

        // ---- engine frame tail with a fake policy ----

        [Fact]
        public void FrameTail_PolicyHoldsOnDelivery_GhostSurvivesTheFrame()
        {
            var rec = MakeRecording();
            var engine = MakeEngine();
            engine.ghostStates[0] = new GhostPlaybackState { vesselName = rec.VesselName };
            var held = new HashSet<int>();
            bool ghostPresentAtDelivery = false;
            engine.IsGhostHeld = idx => held.Contains(idx);
            engine.OnPlaybackCompleted += evt =>
            {
                ghostPresentAtDelivery = engine.HasGhost(evt.Index);
                held.Add(evt.Index); // spawn blocked: hold the ghost
            };

            engine.RunPastEndFrameTailForTesting(0, rec, MakeFlags(rec), 101.0, queueCompletion: true);

            Assert.True(ghostPresentAtDelivery);
            Assert.True(engine.HasGhost(0));
            Assert.DoesNotContain(logLines, l => l.Contains("stale past-end ghost (no longer held)"));
            Assert.Contains(logLines, l => l.Contains("[Engine]")
                && l.Contains("Stale past-end cleanup after completion delivery: ghost #0")
                && l.Contains("kept (held by the policy)"));

            // Next frame: completion already delivered, still held -> kept.
            engine.RunPastEndFrameTailForTesting(0, rec, MakeFlags(rec), 102.0, queueCompletion: false);
            Assert.True(engine.HasGhost(0));
        }

        [Fact]
        public void FrameTail_DeliveredAndNotHeld_GhostCleanedUpSameFrame()
        {
            var rec = MakeRecording();
            var engine = MakeEngine();
            engine.ghostStates[0] = new GhostPlaybackState { vesselName = rec.VesselName };
            bool ghostPresentAtDelivery = false;
            engine.IsGhostHeld = idx => false;
            engine.OnPlaybackCompleted += evt =>
                ghostPresentAtDelivery = engine.HasGhost(evt.Index); // policy leaves it alone

            engine.RunPastEndFrameTailForTesting(0, rec, MakeFlags(rec), 101.0, queueCompletion: true);

            Assert.True(ghostPresentAtDelivery);
            Assert.False(engine.HasGhost(0));
            Assert.Contains(logLines, l => l.Contains("[Engine]")
                && l.Contains("destroyed (stale past-end ghost (no longer held))"));
            Assert.Contains(logLines, l => l.Contains("[Engine]")
                && l.Contains("Stale past-end cleanups after completion delivery: deferred=1")
                && l.Contains("destroyed=1"));
        }

        [Fact]
        public void FrameTail_PolicyDestroysOnDelivery_PostPassSeesItGone()
        {
            var rec = MakeRecording();
            var engine = MakeEngine();
            engine.ghostStates[0] = new GhostPlaybackState { vesselName = rec.VesselName };
            engine.IsGhostHeld = idx => false;
            engine.OnPlaybackCompleted += evt =>
                engine.DestroyGhost(evt.Index, evt.Trajectory, evt.Flags, reason: "playback completed");

            engine.RunPastEndFrameTailForTesting(0, rec, MakeFlags(rec), 101.0, queueCompletion: true);

            Assert.False(engine.HasGhost(0));
            Assert.Contains(logLines, l => l.Contains("destroyed (playback completed)"));
            Assert.DoesNotContain(logLines, l => l.Contains("stale past-end ghost (no longer held)"));
            Assert.Contains(logLines, l => l.Contains("alreadyGone=1"));
        }

        [Fact]
        public void FrameTail_CompletionAlreadyDeliveredAndNotHeld_DestroyedInTheLoopStep()
        {
            // The mirror direction: a genuinely stale ghost (completion delivered on an
            // earlier frame, policy chose not to hold) is still cleaned up without deferral.
            var rec = MakeRecording();
            var engine = MakeEngine();
            engine.ghostStates[0] = new GhostPlaybackState { vesselName = rec.VesselName };
            var held = new HashSet<int> { 0 };
            engine.IsGhostHeld = idx => held.Contains(idx);
            engine.RunPastEndFrameTailForTesting(0, rec, MakeFlags(rec), 101.0, queueCompletion: true);
            Assert.True(engine.HasGhost(0));

            held.Clear(); // e.g. watch hold ended
            logLines.Clear();
            engine.RunPastEndFrameTailForTesting(0, rec, MakeFlags(rec), 102.0, queueCompletion: false);

            Assert.False(engine.HasGhost(0));
            Assert.Contains(logLines, l => l.Contains("destroyed (stale past-end ghost (no longer held))"));
            Assert.DoesNotContain(logLines, l => l.Contains("after completion delivery"));
        }

        // ---- real policy: held until the timeout, then destroyed ----

        [Fact]
        public void RealPolicyHold_KeptUntilTimeout_ThenDestroyed()
        {
            var rec = MakeRecording("rec-held-timeout");
            RecordingStore.AddRecordingWithTreeForTesting(rec);
            int index = -1;
            for (int k = 0; k < RecordingStore.CommittedRecordings.Count; k++)
                if (ReferenceEquals(RecordingStore.CommittedRecordings[k], rec)) index = k;
            Assert.True(index >= 0);

            float now = 10f;
            var host = (ParsekFlight)FormatterServices.GetUninitializedObject(typeof(ParsekFlight));
            var engine = MakeEngine();
            var policy = new ParsekPlaybackPolicy(engine, host)
            {
                CurrentRealTimeOverrideForTesting = () => now,
                CurrentUTOverrideForTesting = () => 500.0,
                TimelineInactiveIdsOverrideForTesting = committed =>
                    new Dictionary<string, TimelineInactiveReason>(),
                SpawnVesselOrChainTipOverrideForTesting = (recording, i) => { /* still blocked */ },
            };
            engine.ghostStates[index] = new GhostPlaybackState { vesselName = rec.VesselName };
            policy.heldGhosts[index] = new HeldGhostInfo
            {
                holdStartTime = now,
                recordingId = rec.RecordingId,
                vesselName = rec.VesselName,
            };

            // Completion already delivered (the hold exists): the loop step keeps the ghost.
            engine.RunPastEndFrameTailForTesting(index, rec, MakeFlags(rec), 101.0, queueCompletion: false);
            Assert.True(engine.HasGhost(index));

            now = 12f; // retry, still blocked, inside the timeout
            policy.RetryHeldGhostSpawns();
            engine.RunPastEndFrameTailForTesting(index, rec, MakeFlags(rec), 102.0, queueCompletion: false);
            Assert.True(engine.HasGhost(index));
            Assert.True(policy.heldGhosts.ContainsKey(index));

            now = 10f + ParsekPlaybackPolicy.HeldGhostTimeoutSeconds + 0.1f;
            policy.RetryHeldGhostSpawns();

            Assert.False(engine.HasGhost(index));
            Assert.False(policy.heldGhosts.ContainsKey(index));
            Assert.Contains(logLines, l => l.Contains("[Policy]") && l.Contains("Held ghost timed out"));
            Assert.Contains(logLines, l => l.Contains("destroyed (held-spawn-timeout)"));
        }

        [Fact]
        public void RealPolicy_BlockedSpawnOnDelivery_HoldsTheLiveGhost()
        {
            // The regression itself, end to end headless: the completion reaches the REAL
            // HandlePlaybackCompleted, the spawn is refused, the policy holds, and the ghost
            // is still there (and the hold line says so).
            var rec = MakeRecording("rec-held-delivery");
            RecordingStore.AddRecordingWithTreeForTesting(rec);
            int index = -1;
            for (int k = 0; k < RecordingStore.CommittedRecordings.Count; k++)
                if (ReferenceEquals(RecordingStore.CommittedRecordings[k], rec)) index = k;
            Assert.True(index >= 0);

            var host = (ParsekFlight)FormatterServices.GetUninitializedObject(typeof(ParsekFlight));
            typeof(ParsekFlight).GetField("watchMode",
                    System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic)
                .SetValue(host, new WatchModeController(host));
            var engine = MakeEngine();
            int spawnAttempts = 0;
            var policy = new ParsekPlaybackPolicy(engine, host)
            {
                IsWarpActiveOverrideForTesting = () => false,
                CurrentRealTimeOverrideForTesting = () => 30f,
                SpawnVesselOrChainTipOverrideForTesting = (recording, i) => spawnAttempts++, // refused
            };
            engine.ghostStates[index] = new GhostPlaybackState { vesselName = rec.VesselName };

            engine.RunPastEndFrameTailForTesting(index, rec, MakeFlags(rec), 101.0, queueCompletion: true);

            Assert.Equal(1, spawnAttempts);
            Assert.True(policy.heldGhosts.ContainsKey(index));
            Assert.Equal(30f, policy.heldGhosts[index].holdStartTime);
            Assert.True(engine.HasGhost(index));
            Assert.Contains(logLines, l => l.Contains("[Policy]")
                && l.Contains("Ghost held pending spawn retry")
                && l.Contains("ghost stays visible"));
            Assert.DoesNotContain(logLines, l => l.Contains("no ghost to keep visible"));
            Assert.DoesNotContain(logLines, l => l.Contains("stale past-end ghost (no longer held)"));
        }

        [Fact]
        public void RealPolicy_RefusedSpawnOnDelivery_EndsTheGhostAtEndUT()
        {
            // Operator ruling 2026-09-27: a spawn refused as CannotSpawnSafely on completion is
            // not a blocked spawn to retry. The ghost is not held; it ends with the recording.
            var rec = MakeRecording("rec-refused-delivery");
            RecordingStore.AddRecordingWithTreeForTesting(rec);
            int index = -1;
            for (int k = 0; k < RecordingStore.CommittedRecordings.Count; k++)
                if (ReferenceEquals(RecordingStore.CommittedRecordings[k], rec)) index = k;
            Assert.True(index >= 0);

            var host = (ParsekFlight)FormatterServices.GetUninitializedObject(typeof(ParsekFlight));
            typeof(ParsekFlight).GetField("watchMode",
                    System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic)
                .SetValue(host, new WatchModeController(host));
            var engine = MakeEngine();
            var policy = new ParsekPlaybackPolicy(engine, host)
            {
                IsWarpActiveOverrideForTesting = () => false,
                CurrentRealTimeOverrideForTesting = () => 30f,
                SpawnVesselOrChainTipOverrideForTesting = (recording, i) =>
                {
                    recording.TerminalSpawnCannotSpawnSafely = true;
                    recording.TerminalSpawnSafetyReasonCode =
                        TerminalOrbitSpawnSafety.ReasonTerminalOrbitResolutionFailed;
                },
            };
            engine.ghostStates[index] = new GhostPlaybackState { vesselName = rec.VesselName };

            engine.RunPastEndFrameTailForTesting(index, rec, MakeFlags(rec), 101.0, queueCompletion: true);

            Assert.False(policy.heldGhosts.ContainsKey(index));
            Assert.False(engine.HasGhost(index));
            Assert.Contains(logLines, l => l.Contains("[Policy]")
                && l.Contains("Ghost not held")
                && l.Contains("reason=" + TerminalOrbitSpawnSafety.ReasonTerminalOrbitResolutionFailed));
            Assert.DoesNotContain(logLines, l => l.Contains("Ghost held pending spawn retry"));
        }

        [Fact]
        public void RealPolicyHold_RetryResolvesCannotSpawnSafely_ReleasesTheGhost()
        {
            // A held ghost (warp-deferred or blocked) whose retry resolves as a permanent refusal
            // is released on the next tick instead of staying for the rest of the scene.
            var rec = MakeRecording("rec-held-refused");
            RecordingStore.AddRecordingWithTreeForTesting(rec);
            int index = -1;
            for (int k = 0; k < RecordingStore.CommittedRecordings.Count; k++)
                if (ReferenceEquals(RecordingStore.CommittedRecordings[k], rec)) index = k;
            Assert.True(index >= 0);

            float now = 10f;
            var host = (ParsekFlight)FormatterServices.GetUninitializedObject(typeof(ParsekFlight));
            var engine = MakeEngine();
            var policy = new ParsekPlaybackPolicy(engine, host)
            {
                CurrentRealTimeOverrideForTesting = () => now,
                CurrentUTOverrideForTesting = () => 971.24,
                TimelineInactiveIdsOverrideForTesting = committed =>
                    new Dictionary<string, TimelineInactiveReason>(),
                SpawnVesselOrChainTipOverrideForTesting = (recording, i) =>
                {
                    recording.TerminalSpawnCannotSpawnSafely = true;
                    recording.TerminalSpawnSafetyReasonCode =
                        TerminalOrbitSpawnSafety.ReasonPeriapsisBelowSafeAltitude;
                },
            };
            engine.ghostStates[index] = new GhostPlaybackState { vesselName = rec.VesselName };
            policy.heldGhosts[index] = new HeldGhostInfo
            {
                holdStartTime = now,
                recordingId = rec.RecordingId,
                vesselName = rec.VesselName,
            };

            now = 11.5f; // first retry: the spawn attempt resolves as a refusal
            policy.RetryHeldGhostSpawns();
            Assert.True(rec.TerminalSpawnCannotSpawnSafely);

            now = 11.6f; // next tick, well inside the timeout
            policy.RetryHeldGhostSpawns();

            Assert.False(policy.heldGhosts.ContainsKey(index));
            Assert.False(engine.HasGhost(index));
            Assert.Contains(logLines, l => l.Contains("[Policy]")
                && l.Contains("Held ghost released (cannot spawn safely)")
                && l.Contains("reason=" + TerminalOrbitSpawnSafety.ReasonPeriapsisBelowSafeAltitude));
            Assert.Contains(logLines, l => l.Contains("destroyed (held-cannot-spawn-safely)"));
            Assert.DoesNotContain(logLines, l => l.Contains("Held ghost timed out"));
        }

        [Fact]
        public void FrameTail_GhostDestroyedBeforeCompletionQueued_PostPassLeavesTheSlotAlone()
        {
            // Parent-anchored debris shape: the ghost is destroyed before its completion is
            // queued, so the loop's state is stale. The post-pass must count it gone and
            // must not open a chain bridge or destroy anything.
            var rec = MakeRecording();
            var engine = MakeEngine();
            engine.IsGhostHeld = idx => false;
            engine.ResolveChainNextIndex = idx => 1; // a continuation exists, not active
            var staleState = new GhostPlaybackState { vesselName = rec.VesselName };

            engine.RunPastEndFrameTailForTesting(0, rec, MakeFlags(rec), 101.0,
                queueCompletion: true, staleLoopStateOverride: staleState);

            Assert.False(engine.HasGhost(0));
            Assert.Contains(logLines, l => l.Contains("alreadyGone=1") && l.Contains("destroyed=0"));
            Assert.DoesNotContain(logLines, l => l.Contains("chain-bridge-hold"));
            Assert.DoesNotContain(logLines, l => l.Contains(" destroyed ("));
        }

        [Fact]
        public void FrameTail_ChainHead_BridgeDecisionUsesTheLoopTimeContinuationSlot()
        {
            // The continuation SLOT is the one the loop resolved (a subscriber may commit or
            // remove recordings); whether that slot has a ghost is read after delivery. The
            // resolver answers differently after delivery; only the loop's slot #1 bridge-holds.
            var rec = MakeRecording();
            var engine = MakeEngine();
            engine.ghostStates[0] = new GhostPlaybackState { vesselName = rec.VesselName };
            engine.IsGhostHeld = idx => false;
            bool delivered = false;
            engine.ResolveChainNextIndex = idx => (idx == 0 && !delivered) ? 1 : -1;
            engine.OnPlaybackCompleted += evt => delivered = true;

            engine.RunPastEndFrameTailForTesting(0, rec, MakeFlags(rec), 101.0, queueCompletion: true);

            Assert.True(engine.HasGhost(0));
            Assert.Contains(logLines, l => l.Contains("chain-bridge-hold: waiting for continuation slot #1"));
        }

        private static UnityEngine.GameObject FakeLoadedGhost()
        {
            var ghost = (UnityEngine.GameObject)FormatterServices.GetUninitializedObject(
                typeof(UnityEngine.GameObject));
            typeof(UnityEngine.Object).GetField("m_CachedPtr",
                    System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic)
                ?.SetValue(ghost, new IntPtr(1));
            return ghost;
        }

        [Fact]
        public void FrameTail_ContinuationSpawnsLaterInTheSeamFrame_OldGhostFreedThatFrame()
        {
            // Todo SEAM-DOUBLE-GHOST: the old piece's slot runs before the new piece's, so the loop
            // sees a continuation with no ghost. The new ghost is built later in the same frame; the
            // postponed cleanup must see it and free the old one, not open a bridge for it.
            var rec = MakeRecording();
            var engine = MakeEngine();
            engine.ghostStates[0] = new GhostPlaybackState { vesselName = rec.VesselName };
            engine.IsGhostHeld = idx => false;
            engine.ResolveChainNextIndex = idx => idx == 0 ? 1 : -1;
            engine.OnPlaybackCompleted += evt =>
                engine.ghostStates[1] = new GhostPlaybackState { ghost = FakeLoadedGhost() };

            engine.RunPastEndFrameTailForTesting(0, rec, MakeFlags(rec), 101.0, queueCompletion: true);

            Assert.False(engine.HasGhost(0));
            Assert.True(engine.HasGhost(1));
            Assert.DoesNotContain(logLines, l => l.Contains("chain-bridge-hold"));
        }

        [Fact]
        public void FrameTail_WatchLeavesTheHeadInTheSeamFrame_OldGhostFreedThatFrame()
        {
            // The case of the played career (#304 -> #305, 18.8 s): the watch holds the old piece while
            // its slot runs, and follows the new piece when that ghost is created, later in the frame.
            var rec = MakeRecording();
            var engine = MakeEngine();
            engine.ghostStates[0] = new GhostPlaybackState { vesselName = rec.VesselName };
            int watched = 0;
            engine.IsGhostHeld = idx => idx == watched;
            engine.ResolveChainNextIndex = idx => idx == 0 ? 1 : -1;
            engine.OnPlaybackCompleted += evt =>
            {
                engine.ghostStates[1] = new GhostPlaybackState { ghost = FakeLoadedGhost() };
                watched = 1;
            };

            engine.RunPastEndFrameTailForTesting(0, rec, MakeFlags(rec), 101.0, queueCompletion: true);

            Assert.False(engine.HasGhost(0));
            Assert.True(engine.HasGhost(1));
        }

        [Fact]
        public void FrameTail_WatchStaysOnTheHead_OldGhostKept()
        {
            var rec = MakeRecording();
            var engine = MakeEngine();
            engine.ghostStates[0] = new GhostPlaybackState { vesselName = rec.VesselName };
            engine.IsGhostHeld = idx => idx == 0;
            engine.ResolveChainNextIndex = idx => idx == 0 ? 1 : -1;
            engine.OnPlaybackCompleted += evt =>
                engine.ghostStates[1] = new GhostPlaybackState { ghost = FakeLoadedGhost() };

            engine.RunPastEndFrameTailForTesting(0, rec, MakeFlags(rec), 101.0, queueCompletion: true);

            Assert.True(engine.HasGhost(0));
        }

        [Fact]
        public void FrameTail_ContinuationBuiltButStillHidden_BridgeHoldsUntilItIsShown()
        {
            // A new piece that starts in a relative section stays hidden for at least two frames;
            // freeing the old ghost in any of them would leave a frame with no ghost at all.
            var rec = MakeRecording();
            var engine = MakeEngine();
            engine.ghostStates[0] = new GhostPlaybackState { vesselName = rec.VesselName };
            engine.IsGhostHeld = idx => false;
            engine.ResolveChainNextIndex = idx => idx == 0 ? 1 : -1;
            engine.OnPlaybackCompleted += evt => engine.ghostStates[1] = new GhostPlaybackState
                { ghost = FakeLoadedGhost(), deferVisibilityUntilPlaybackSync = true };

            engine.RunPastEndFrameTailForTesting(0, rec, MakeFlags(rec), 101.0, queueCompletion: true);

            Assert.True(engine.HasGhost(0));
            Assert.Contains(logLines, l => l.Contains("chain-bridge-hold"));

            engine.RunPastEndFrameTailForTesting(0, rec, MakeFlags(rec), 101.02, queueCompletion: false);
            Assert.True(engine.HasGhost(0)); // the new ghost is still hidden in the second frame

            engine.ghostStates[1].deferVisibilityUntilPlaybackSync = false;
            engine.RunPastEndFrameTailForTesting(0, rec, MakeFlags(rec), 101.04, queueCompletion: false);
            Assert.False(engine.HasGhost(0));
        }

        [Fact]
        public void FrameTail_ContinuationStaysHidden_BridgeEndsAfterItsSecond()
        {
            var rec = MakeRecording();
            var engine = MakeEngine();
            engine.ghostStates[0] = new GhostPlaybackState { vesselName = rec.VesselName };
            engine.ghostStates[1] = new GhostPlaybackState
                { ghost = FakeLoadedGhost(), deferVisibilityUntilPlaybackSync = true };
            engine.IsGhostHeld = idx => false;
            engine.ResolveChainNextIndex = idx => idx == 0 ? 1 : -1;

            engine.RunPastEndFrameTailForTesting(0, rec, MakeFlags(rec), 101.0, queueCompletion: true);
            engine.RunPastEndFrameTailForTesting(0, rec, MakeFlags(rec), 101.9, queueCompletion: false);
            Assert.True(engine.HasGhost(0));
            engine.RunPastEndFrameTailForTesting(0, rec, MakeFlags(rec), 102.1, queueCompletion: false);

            Assert.False(engine.HasGhost(0));
            Assert.Contains(logLines, l => l.Contains("chain-bridge-expired"));
        }

        [Fact]
        public void FrameTail_ContinuationGoneByDelivery_BridgeStillHolds()
        {
            // The mirror: a continuation the loop saw drawn but a subscriber destroyed before the
            // postponed cleanup leaves no ghost on screen, so the old one is bridged.
            var rec = MakeRecording();
            var engine = MakeEngine();
            engine.ghostStates[0] = new GhostPlaybackState { vesselName = rec.VesselName };
            engine.ghostStates[1] = new GhostPlaybackState { ghost = FakeLoadedGhost() };
            engine.IsGhostHeld = idx => false;
            engine.ResolveChainNextIndex = idx => idx == 0 ? 1 : -1;
            engine.OnPlaybackCompleted += evt => engine.ghostStates.Remove(1);

            engine.RunPastEndFrameTailForTesting(0, rec, MakeFlags(rec), 101.0, queueCompletion: true);

            Assert.True(engine.HasGhost(0));
            Assert.Contains(logLines, l => l.Contains("chain-bridge-hold: waiting for continuation slot #1"));
        }

        // ---- the warp hide: a hidden slot still cleans up its ended ghost ----

        private static FrameContext WarpCtx(double ut) => new FrameContext
        {
            currentUT = ut, warpRate = 100f, protectedIndex = -1, protectedLoopCycleIndex = -1
        };

        // The next frame starts with empty event lists, as UpdatePlayback's does.
        private static void StartNextFrame(GhostPlaybackEngine engine, IPlaybackTrajectory traj,
            TrajectoryPlaybackFlags flags)
            => engine.RunPastEndFrameTailForTesting(99, traj, flags, 0.0, queueCompletion: false);

        private GhostPlaybackEngine EngineWithBridgedGhost(out MockTrajectory traj, out TrajectoryPlaybackFlags flags)
        {
            traj = new MockTrajectory().WithTimeRange(0, 100);
            traj.RecordingId = "rec-bridged";
            traj.VesselName = "Bridged";
            flags = new TrajectoryPlaybackFlags { recordingId = traj.RecordingId, chainEndUT = 500.0 };
            var engine = MakeEngine();
            engine.IsGhostHeld = idx => false;
            engine.ResolveChainNextIndex = idx => idx == 0 ? 1 : -1;
            engine.ghostStates[0] = new GhostPlaybackState { vesselName = "Bridged", ghost = FakeLoadedGhost() };
            engine.RunPastEndFrameTailForTesting(0, traj, flags, 100.5, queueCompletion: true);
            Assert.True(engine.HasGhost(0)); // bridged: the continuation has no ghost yet
            StartNextFrame(engine, traj, flags);
            logLines.Clear();
            return engine;
        }

        [Fact]
        public void WarpHide_BridgedGhostPastItsEnd_IsFreedWhenTheBridgeRunsOut()
        {
            GhostPlaybackEngine engine = EngineWithBridgedGhost(out var traj, out var flags);

            engine.HideEntryAtWarp(0, traj, flags, WarpCtx(102.5), engine.ghostStates[0], ghostActive: false);

            Assert.False(engine.HasGhost(0));
            Assert.Contains(logLines, l => l.Contains("chain-bridge-expired"));
            Assert.Contains(logLines, l => l.Contains("destroyed (stale past-end ghost (no longer held))"));
        }

        [Fact]
        public void WarpHide_BridgedGhostPastItsEnd_IsFreedWhenTheContinuationIsDrawn()
        {
            GhostPlaybackEngine engine = EngineWithBridgedGhost(out var traj, out var flags);
            engine.ghostStates[1] = new GhostPlaybackState { ghost = FakeLoadedGhost() };

            engine.HideEntryAtWarp(0, traj, flags, WarpCtx(100.6), engine.ghostStates[0], ghostActive: false);

            Assert.False(engine.HasGhost(0));
            Assert.True(engine.HasGhost(1));
        }

        [Fact]
        public void WarpHide_BridgedGhost_IsKeptWhileTheContinuationIsBuiltButHidden()
        {
            GhostPlaybackEngine engine = EngineWithBridgedGhost(out var traj, out var flags);
            engine.ghostStates[1] = new GhostPlaybackState
                { ghost = FakeLoadedGhost(), deferVisibilityUntilPlaybackSync = true };

            engine.HideEntryAtWarp(0, traj, flags, WarpCtx(100.6), engine.ghostStates[0], ghostActive: false);
            Assert.True(engine.HasGhost(0));

            engine.HideEntryAtWarp(0, traj, flags, WarpCtx(102.5), engine.ghostStates[0], ghostActive: false);
            Assert.False(engine.HasGhost(0)); // the bridge's second is over
        }

        [Theory]
        [InlineData(true, true, 102.5)]   // the policy holds it (blocked spawn, watch)
        [InlineData(false, false, 102.5)] // its completion has not been sent: the past-end step runs when the hide lifts
        [InlineData(false, true, 99.0)]   // debris that died early, still inside its recording
        public void WarpHide_KeepsAGhostThatIsNotDue(bool held, bool completed, double ut)
        {
            var traj = new MockTrajectory().WithTimeRange(0, 100);
            traj.RecordingId = "rec-kept";
            var flags = new TrajectoryPlaybackFlags { recordingId = "rec-kept", chainEndUT = 100.0 };
            var engine = MakeEngine();
            var held0 = new HashSet<int> { 0 };
            engine.IsGhostHeld = idx => held0.Contains(idx);
            engine.ghostStates[0] = new GhostPlaybackState { ghost = FakeLoadedGhost() };
            if (completed)
                engine.RunPastEndFrameTailForTesting(0, traj, flags, 100.5, queueCompletion: true);
            StartNextFrame(engine, traj, flags);
            if (!held) held0.Clear();

            engine.HideEntryAtWarp(0, traj, flags, WarpCtx(ut), engine.ghostStates[0], ghostActive: false);

            Assert.True(engine.HasGhost(0));
        }

        // ---- policy log honesty ----

        [Fact]
        public void DescribeHeldGhostVisibility_OnlyClaimsVisibleWhenGhostExists()
        {
            Assert.Equal("ghost stays visible",
                ParsekPlaybackPolicy.DescribeHeldGhostVisibility(engineHasGhost: true));
            string none = ParsekPlaybackPolicy.DescribeHeldGhostVisibility(engineHasGhost: false);
            Assert.DoesNotContain("stays visible", none);
            Assert.Contains("no ghost", none);
        }
    }
}
