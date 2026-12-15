using System.Collections.Generic;
using System.Reflection;
using System.Runtime.Serialization;
using UnityEngine;
using Xunit;

namespace Parsek.Tests
{
    [Collection("Sequential")]
    public class WatchModeControllerTests
    {
        private static Vector3 OrbitDirectionFromAngles(float pitch, float heading)
        {
            float pitchRad = pitch * Mathf.Deg2Rad;
            float headingRad = heading * Mathf.Deg2Rad;
            return new Vector3(
                Mathf.Sin(headingRad) * Mathf.Cos(pitchRad),
                Mathf.Sin(pitchRad),
                Mathf.Cos(headingRad) * Mathf.Cos(pitchRad));
        }

        private static Recording MakeRecording(
            string id,
            uint vesselPid,
            string treeId = null,
            string childBranchPointId = null,
            bool isDebris = false)
        {
            return new Recording
            {
                RecordingId = id,
                VesselName = id,
                VesselPersistentId = vesselPid,
                TreeId = treeId,
                ChildBranchPointId = childBranchPointId,
                IsDebris = isDebris,
                Points = new List<TrajectoryPoint>
                {
                    new TrajectoryPoint { ut = 100 },
                    new TrajectoryPoint { ut = 101 }
                }
            };
        }

        [Fact]
        public void WatchRangeHysteresis_AllowsNearCutoffEntryAndExitsAfterBand()
        {
            Assert.True(WatchModeController.IsWithinWatchEntryRange(199_700.0));
            Assert.False(WatchModeController.IsWithinWatchEntryRange(200_000.0));

            Assert.True(WatchModeController.IsWithinWatchExitRange(199_700.0));
            Assert.True(WatchModeController.IsWithinWatchExitRange(204_999.0));
            Assert.False(WatchModeController.ShouldExitWatchForDistance(204_999.0));
            Assert.True(WatchModeController.ShouldExitWatchForDistance(205_000.0));
        }

        [Fact]
        public void ShouldExitWatchAfterCutoffDebounce_BelowThreshold_KeepsWatching()
        {
            // 0..N-1 consecutive cutoff frames must not fire the exit so a
            // single-frame frame-seam glitch does not auto-eject the camera.
            for (int frames = 0; frames < WatchModeController.WatchExitCutoffDebounceFrames; frames++)
            {
                Assert.False(WatchModeController.ShouldExitWatchAfterCutoffDebounce(frames));
            }
        }

        [Fact]
        public void ShouldExitWatchAfterCutoffDebounce_AtOrAboveThreshold_ExitsWatch()
        {
            // The debounce fires at exactly the configured frame count and
            // every frame thereafter — once a real cutoff persists past the
            // window, exits must not be delayed indefinitely.
            Assert.True(WatchModeController.ShouldExitWatchAfterCutoffDebounce(
                WatchModeController.WatchExitCutoffDebounceFrames));
            Assert.True(WatchModeController.ShouldExitWatchAfterCutoffDebounce(
                WatchModeController.WatchExitCutoffDebounceFrames + 1));
            Assert.True(WatchModeController.ShouldExitWatchAfterCutoffDebounce(100));
        }

        [Fact]
        public void RegisterWatchCutoffSampleAndShouldExit_WithinRangeFrame_ResetsCounter()
        {
            // logs/2026-04-27_1902/KSP.log line 208360: a single bogus
            // frame-seam frame at cached 786169m must not exit watch mode
            // because the very next frame the cache reports the real
            // ~81 km again, resetting the debounce counter.
            var host = (ParsekFlight)FormatterServices.GetUninitializedObject(typeof(ParsekFlight));
            var ctrl = new WatchModeController(host);
            // First cutoff frame: counter=1, do not exit.
            Assert.False(ctrl.RegisterWatchCutoffSampleAndShouldExit(true));
            Assert.Equal(1, ctrl.WatchCutoffConsecutiveFramesForDiagnostics);
            // Within-range frame: counter resets to 0.
            Assert.False(ctrl.RegisterWatchCutoffSampleAndShouldExit(false));
            Assert.Equal(0, ctrl.WatchCutoffConsecutiveFramesForDiagnostics);
            // Another isolated cutoff frame: counter back to 1, still no exit.
            Assert.False(ctrl.RegisterWatchCutoffSampleAndShouldExit(true));
            Assert.Equal(1, ctrl.WatchCutoffConsecutiveFramesForDiagnostics);
        }

        [Fact]
        public void RegisterWatchCutoffSampleAndShouldExit_ConsecutiveCutoffFrames_ExitsAtThreshold()
        {
            // Real cutoff crossings must exit after the configured debounce
            // window. Drives the counter up to the threshold and asserts
            // the boundary frame triggers the exit.
            var host = (ParsekFlight)FormatterServices.GetUninitializedObject(typeof(ParsekFlight));
            var ctrl = new WatchModeController(host);
            for (int frame = 1; frame < WatchModeController.WatchExitCutoffDebounceFrames; frame++)
            {
                Assert.False(ctrl.RegisterWatchCutoffSampleAndShouldExit(true));
                Assert.Equal(frame, ctrl.WatchCutoffConsecutiveFramesForDiagnostics);
            }
            Assert.True(ctrl.RegisterWatchCutoffSampleAndShouldExit(true));
            Assert.Equal(WatchModeController.WatchExitCutoffDebounceFrames,
                ctrl.WatchCutoffConsecutiveFramesForDiagnostics);
        }

        [Fact]
        public void ResolveWatchCutoffDistance_OrbitTailIncludesRenderDistance()
        {
            double distance = WatchModeController.ResolveWatchCutoffDistance(
                activeVesselDistanceMeters: 120_000.0,
                renderDistanceMeters: 314_600.0,
                includeRenderDistance: true);

            Assert.Equal(314_600.0, distance);
        }

        [Fact]
        public void ResolveWatchCutoffDistance_NonTailUsesActiveVesselDistance()
        {
            double distance = WatchModeController.ResolveWatchCutoffDistance(
                activeVesselDistanceMeters: 120_000.0,
                renderDistanceMeters: 314_600.0,
                includeRenderDistance: false);

            Assert.Equal(120_000.0, distance);
        }

        [Fact]
        public void PrimeLoopWatchResetState_NullGhost_DoesNotThrow_AndResetsState()
        {
            var state = new GhostPlaybackState
            {
                ghost = null,
                currentZone = RenderingZone.Beyond,
                playbackIndex = 42,
                partEventIndex = 7,
                pauseHidden = true,
                explosionFired = true
            };

            WatchModeController.PrimeLoopWatchResetState(state);

            Assert.Equal(RenderingZone.Physics, state.currentZone);
            Assert.Equal(0, state.playbackIndex);
            Assert.Equal(0, state.partEventIndex);
            Assert.False(state.pauseHidden);
            Assert.False(state.explosionFired);
        }

        [Fact]
        public void ResolveOverlapBridgeRetargetState_PendingWithoutPrimary_KeepsBridge()
        {
            OverlapBridgeRetargetState state = WatchModeController.ResolveOverlapBridgeRetargetState(
                hasPendingBridge: true,
                primaryReady: false,
                bridgeWaitFrames: 1,
                maxBridgeWaitFrames: WatchMode.MaxPendingOverlapBridgeFrames);

            Assert.Equal(OverlapBridgeRetargetState.KeepBridge, state);
        }

        [Fact]
        public void ResolveOverlapBridgeRetargetState_PendingWithPrimary_RetargetsToPrimary()
        {
            OverlapBridgeRetargetState state = WatchModeController.ResolveOverlapBridgeRetargetState(
                hasPendingBridge: true,
                primaryReady: true,
                bridgeWaitFrames: WatchMode.MaxPendingOverlapBridgeFrames,
                maxBridgeWaitFrames: WatchMode.MaxPendingOverlapBridgeFrames);

            Assert.Equal(OverlapBridgeRetargetState.RetargetToPrimary, state);
        }

        [Fact]
        public void ResolveOverlapBridgeRetargetState_NoPendingBridge_DoesNothing()
        {
            OverlapBridgeRetargetState state = WatchModeController.ResolveOverlapBridgeRetargetState(
                hasPendingBridge: false,
                primaryReady: true,
                bridgeWaitFrames: WatchMode.MaxPendingOverlapBridgeFrames,
                maxBridgeWaitFrames: WatchMode.MaxPendingOverlapBridgeFrames);

            Assert.Equal(OverlapBridgeRetargetState.None, state);
        }

        [Fact]
        public void ResolveOverlapBridgeRetargetState_PendingWithoutPrimaryPastBudget_ExitsWatch()
        {
            OverlapBridgeRetargetState state = WatchModeController.ResolveOverlapBridgeRetargetState(
                hasPendingBridge: true,
                primaryReady: false,
                bridgeWaitFrames: WatchMode.MaxPendingOverlapBridgeFrames,
                maxBridgeWaitFrames: WatchMode.MaxPendingOverlapBridgeFrames);

            Assert.Equal(OverlapBridgeRetargetState.ExitWatch, state);
        }

        [Fact]
        public void AdvanceOverlapBridgeWaitFrames_SameFrame_DoesNotIncrementTwice()
        {
            int waitFrames = WatchModeController.AdvanceOverlapBridgeWaitFrames(
                currentWaitFrames: 1,
                currentFrame: 42,
                lastRetryFrame: 42);

            Assert.Equal(1, waitFrames);
        }

        [Fact]
        public void AdvanceOverlapBridgeWaitFrames_NewFrame_IncrementsBudget()
        {
            int waitFrames = WatchModeController.AdvanceOverlapBridgeWaitFrames(
                currentWaitFrames: 1,
                currentFrame: 43,
                lastRetryFrame: 42);

            Assert.Equal(2, waitFrames);
        }

        [Fact]
        public void ProcessWatchEndHoldTimer_DebrisOnlyChild_DoesNotAutoFollowDuringHold()
        {
            RecordingStore.ResetForTesting();
            ParsekLog.SuppressLogging = true;
            var previousRealtimeNow = WatchModeController.RealtimeNow;
            var previousCurrentUTNow = WatchModeController.CurrentUTNow;
            var previousCurrentWarpRateNow = WatchModeController.CurrentWarpRateNow;
            WatchModeController.RealtimeNow = () => 0f;
            WatchModeController.CurrentUTNow = () => 0.0;
            WatchModeController.CurrentWarpRateNow = () => 1f;

            try
            {
                var branchPoint = new BranchPoint
                {
                    Id = "bp1",
                    Type = BranchPointType.Breakup,
                    ChildRecordingIds = new List<string> { "child-debris" }
                };
                var tree = new RecordingTree
                {
                    Id = "tree1",
                    TreeName = "TestTree",
                    BranchPoints = new List<BranchPoint> { branchPoint }
                };

                var root = MakeRecording("root", 100, treeId: tree.Id, childBranchPointId: branchPoint.Id);
                var debris = MakeRecording("child-debris", 200, treeId: tree.Id, isDebris: true);
                tree.Recordings[root.RecordingId] = root;
                tree.Recordings[debris.RecordingId] = debris;

                RecordingStore.AddCommittedTreeForTesting(tree);
                RecordingStore.AddCommittedInternal(root);
                RecordingStore.AddCommittedInternal(debris);

                var host = (ParsekFlight)FormatterServices.GetUninitializedObject(typeof(ParsekFlight));
                var engine = new GhostPlaybackEngine(null);
                engine.ghostStates[0] = new GhostPlaybackState();
                engine.ghostStates[1] = new GhostPlaybackState();

                var engineField = typeof(ParsekFlight).GetField("engine",
                    BindingFlags.Instance | BindingFlags.NonPublic);
                engineField.SetValue(host, engine);

                var controller = new WatchModeController(host);

                var watchedRecordingIndexField = typeof(WatchModeController).GetField("watchedRecordingIndex",
                    BindingFlags.Instance | BindingFlags.NonPublic);
                watchedRecordingIndexField.SetValue(controller, 0);

                var watchedRecordingIdField = typeof(WatchModeController).GetField("watchedRecordingId",
                    BindingFlags.Instance | BindingFlags.NonPublic);
                watchedRecordingIdField.SetValue(controller, root.RecordingId);

                var holdUntilField = typeof(WatchModeController).GetField("watchEndHoldUntilRealTime",
                    BindingFlags.Instance | BindingFlags.NonPublic);
                holdUntilField.SetValue(controller, float.MaxValue);

                var processMethod = typeof(WatchModeController).GetMethod("ProcessWatchEndHoldTimer",
                    BindingFlags.Instance | BindingFlags.NonPublic);
                bool handled = (bool)processMethod.Invoke(controller, null);

                Assert.True(handled);
                Assert.Equal(0, watchedRecordingIndexField.GetValue(controller));
                Assert.Equal(float.MaxValue, (float)holdUntilField.GetValue(controller));
                Assert.True(engine.ghostStates.ContainsKey(0));
                Assert.True(engine.ghostStates.ContainsKey(1));

                // The transfer above declines on the ghost==null deferral before the
                // target choice matters, so also assert the choice: this breakup
                // branch offers NO watch target at all (#321 - a different-PID child
                // never inherits the watch after a breakup).
                Assert.Equal(-1, GhostPlaybackLogic.FindNextWatchTarget(
                    root,
                    RecordingStore.CommittedRecordings,
                    RecordingStore.CommittedTrees,
                    _ => true));
            }
            finally
            {
                WatchModeController.RealtimeNow = previousRealtimeNow;
                WatchModeController.CurrentUTNow = previousCurrentUTNow;
                WatchModeController.CurrentWarpRateNow = previousCurrentWarpRateNow;
                RecordingStore.ResetForTesting();
                ParsekLog.SuppressLogging = false;
            }
        }

        // catches: V's Steam rewatch 2026-12-15 (logs/2026-12-15_2151_mun-landing-rewatch-break):
        // the hold's next ghost went away unbuilt and the camera stayed frozen for the rest of the
        // 30 s deferred wait; or a hold that never waited for a ghost cut too.
        [Fact]
        public void ProcessWatchEndHoldTimer_AwaitedGhostGone_CutsTheHoldToThreeSeconds()
        {
            RecordingStore.ResetForTesting();
            var lines = new List<string>();
            ParsekLog.ResetTestOverrides();
            ParsekLog.TestSinkForTesting = line => lines.Add(line);
            var previousRealtimeNow = WatchModeController.RealtimeNow;
            WatchModeController.RealtimeNow = () => 10f;
            try
            {
                var bp = new BranchPoint
                {
                    Id = "bp1", Type = BranchPointType.EVA, ChildRecordingIds = new List<string> { "next" }
                };
                var tree = new RecordingTree { Id = "tree1", TreeName = "T", BranchPoints = new List<BranchPoint> { bp } };
                var root = MakeRecording("root", 100, treeId: tree.Id, childBranchPointId: bp.Id);
                var next = MakeRecording("next", 100, treeId: tree.Id);
                tree.Recordings[root.RecordingId] = root;
                tree.Recordings[next.RecordingId] = next;
                RecordingStore.AddCommittedTreeForTesting(tree);
                RecordingStore.AddCommittedInternal(root);
                RecordingStore.AddCommittedInternal(next);

                var host = (ParsekFlight)FormatterServices.GetUninitializedObject(typeof(ParsekFlight));
                var engine = new GhostPlaybackEngine(null);
                engine.ghostStates[0] = new GhostPlaybackState();
                const BindingFlags Private = BindingFlags.Instance | BindingFlags.NonPublic;
                typeof(ParsekFlight).GetField("engine", Private).SetValue(host, engine);
                var controller = new WatchModeController(host);
                typeof(WatchModeController).GetField("watchedRecordingIndex", Private).SetValue(controller, 0);
                typeof(WatchModeController).GetField("watchedRecordingId", Private).SetValue(controller, root.RecordingId);
                FieldInfo until = typeof(WatchModeController).GetField("watchEndHoldUntilRealTime", Private);
                MethodInfo tick = typeof(WatchModeController).GetMethod("ProcessWatchEndHoldTimer", Private);

                // The failed hand-over sets the flag (TransferWatchToNextSegment is not enterable here).
                FieldInfo waits = typeof(WatchModeController).GetField("watchEndHoldWaitsForTarget", Private);
                controller.StartWatchHold(40f);
                waits.SetValue(controller, true);
                tick.Invoke(controller, null);
                Assert.Equal(10f + WatchModeController.LostTargetHoldSeconds, (float)until.GetValue(controller));
                Assert.Contains(lines, l => l.Contains("[CameraFollow]") && l.Contains("Watch hold cut for #0"));

                controller.StartWatchHold(40f);
                tick.Invoke(controller, null);
                Assert.Equal(40f, (float)until.GetValue(controller));
            }
            finally
            {
                WatchModeController.RealtimeNow = previousRealtimeNow;
                RecordingStore.ResetForTesting();
                ParsekLog.ResetTestOverrides();
            }
        }

        // The debris exclusion on its own, on the branch type that DOES allow a
        // different-PID fallback (a breakup branch is blocked one rule earlier, so it
        // cannot witness this term). Control arm: the same child, not flagged debris,
        // IS chosen - so the -1 above comes from the debris flag and nothing else.
        [Fact]
        public void FindNextWatchTarget_UndockBranchDebrisOnlyChild_ReturnsNoTarget()
        {
            var branchPoint = new BranchPoint
            {
                Id = "bp-undock",
                UT = 101, // the root ends at the undock
                Type = BranchPointType.Undock,
                ChildRecordingIds = new List<string> { "child" }
            };
            var tree = new RecordingTree
            {
                Id = "tree-undock",
                TreeName = "UndockTree",
                BranchPoints = new List<BranchPoint> { branchPoint }
            };
            var trees = new List<RecordingTree> { tree };

            var root = MakeRecording("root", 100, treeId: tree.Id, childBranchPointId: branchPoint.Id);
            var debrisChild = MakeRecording("child", 200, treeId: tree.Id, isDebris: true);
            var committed = new List<Recording> { root, debrisChild };

            Assert.Equal(-1, GhostPlaybackLogic.FindNextWatchTarget(
                root, committed, trees, _ => true));

            var liveChild = MakeRecording("child", 200, treeId: tree.Id, isDebris: false);
            var committedLive = new List<Recording> { root, liveChild };

            Assert.Equal(1, GhostPlaybackLogic.FindNextWatchTarget(
                root, committedLive, trees, _ => true));
        }

        [Fact]
        public void ProcessWatchEndHoldTimer_PendingActivationUT_RecomputesDeadlineBeforeExpiry()
        {
            RecordingStore.ResetForTesting();
            ParsekLog.SuppressLogging = true;
            var previousRealtimeNow = WatchModeController.RealtimeNow;
            var previousCurrentUTNow = WatchModeController.CurrentUTNow;
            var previousCurrentWarpRateNow = WatchModeController.CurrentWarpRateNow;
            WatchModeController.RealtimeNow = () => 5f;
            WatchModeController.CurrentUTNow = () => 120.0;
            WatchModeController.CurrentWarpRateNow = () => 1f;

            try
            {
                var root = MakeRecording("root", 100);
                RecordingStore.AddCommittedInternal(root);

                var host = (ParsekFlight)FormatterServices.GetUninitializedObject(typeof(ParsekFlight));
                var engine = new GhostPlaybackEngine(null);
                engine.ghostStates[0] = new GhostPlaybackState();

                var engineField = typeof(ParsekFlight).GetField("engine",
                    BindingFlags.Instance | BindingFlags.NonPublic);
                engineField.SetValue(host, engine);

                var controller = new WatchModeController(host);

                var watchedRecordingIndexField = typeof(WatchModeController).GetField("watchedRecordingIndex",
                    BindingFlags.Instance | BindingFlags.NonPublic);
                watchedRecordingIndexField.SetValue(controller, 0);

                var watchedRecordingIdField = typeof(WatchModeController).GetField("watchedRecordingId",
                    BindingFlags.Instance | BindingFlags.NonPublic);
                watchedRecordingIdField.SetValue(controller, root.RecordingId);

                var holdUntilField = typeof(WatchModeController).GetField("watchEndHoldUntilRealTime",
                    BindingFlags.Instance | BindingFlags.NonPublic);
                holdUntilField.SetValue(controller, 1f);

                var holdMaxField = typeof(WatchModeController).GetField("watchEndHoldMaxRealTime",
                    BindingFlags.Instance | BindingFlags.NonPublic);
                holdMaxField.SetValue(controller, 45f);

                var pendingActivationField = typeof(WatchModeController).GetField("watchEndHoldPendingActivationUT",
                    BindingFlags.Instance | BindingFlags.NonPublic);
                pendingActivationField.SetValue(controller, 150.0);

                var processMethod = typeof(WatchModeController).GetMethod("ProcessWatchEndHoldTimer",
                    BindingFlags.Instance | BindingFlags.NonPublic);
                bool handled = (bool)processMethod.Invoke(controller, null);

                Assert.True(handled);
                Assert.Equal(0, watchedRecordingIndexField.GetValue(controller));
                Assert.Equal(37f, (float)holdUntilField.GetValue(controller));
                Assert.Equal(150.0, (double)pendingActivationField.GetValue(controller));
                Assert.True(engine.ghostStates.ContainsKey(0));
            }
            finally
            {
                WatchModeController.RealtimeNow = previousRealtimeNow;
                WatchModeController.CurrentUTNow = previousCurrentUTNow;
                WatchModeController.CurrentWarpRateNow = previousCurrentWarpRateNow;
                RecordingStore.ResetForTesting();
                ParsekLog.SuppressLogging = false;
            }
        }

        // The second row: a wait past the hold's 45 s cap (the pause menu) keeps the 2 s margin.
        [Theory]
        [InlineData(5f, 10f, 7f)]
        [InlineData(60f, 45f, 62f)]
        public void ProcessWatchEndHoldTimer_PendingActivationUTReached_AddsPostActivationGrace(
            float now, float holdMax, float expectedUntil)
        {
            RecordingStore.ResetForTesting();
            ParsekLog.SuppressLogging = true;
            var previousRealtimeNow = WatchModeController.RealtimeNow;
            var previousCurrentUTNow = WatchModeController.CurrentUTNow;
            var previousCurrentWarpRateNow = WatchModeController.CurrentWarpRateNow;
            WatchModeController.RealtimeNow = () => now;
            WatchModeController.CurrentUTNow = () => 150.0;
            WatchModeController.CurrentWarpRateNow = () => 1f;

            try
            {
                var root = MakeRecording("root", 100);
                RecordingStore.AddCommittedInternal(root);

                var host = (ParsekFlight)FormatterServices.GetUninitializedObject(typeof(ParsekFlight));
                var engine = new GhostPlaybackEngine(null);
                engine.ghostStates[0] = new GhostPlaybackState();

                var engineField = typeof(ParsekFlight).GetField("engine",
                    BindingFlags.Instance | BindingFlags.NonPublic);
                engineField.SetValue(host, engine);

                var controller = new WatchModeController(host);

                var watchedRecordingIndexField = typeof(WatchModeController).GetField("watchedRecordingIndex",
                    BindingFlags.Instance | BindingFlags.NonPublic);
                watchedRecordingIndexField.SetValue(controller, 0);

                var watchedRecordingIdField = typeof(WatchModeController).GetField("watchedRecordingId",
                    BindingFlags.Instance | BindingFlags.NonPublic);
                watchedRecordingIdField.SetValue(controller, root.RecordingId);

                var holdUntilField = typeof(WatchModeController).GetField("watchEndHoldUntilRealTime",
                    BindingFlags.Instance | BindingFlags.NonPublic);
                holdUntilField.SetValue(controller, 1f);

                var holdMaxField = typeof(WatchModeController).GetField("watchEndHoldMaxRealTime",
                    BindingFlags.Instance | BindingFlags.NonPublic);
                holdMaxField.SetValue(controller, holdMax);

                var pendingActivationField = typeof(WatchModeController).GetField("watchEndHoldPendingActivationUT",
                    BindingFlags.Instance | BindingFlags.NonPublic);
                pendingActivationField.SetValue(controller, 150.0);

                var processMethod = typeof(WatchModeController).GetMethod("ProcessWatchEndHoldTimer",
                    BindingFlags.Instance | BindingFlags.NonPublic);
                bool handled = (bool)processMethod.Invoke(controller, null);

                Assert.True(handled);
                Assert.Equal(expectedUntil, (float)holdUntilField.GetValue(controller));
                Assert.True(double.IsNaN((double)pendingActivationField.GetValue(controller)));
                Assert.Equal(0, watchedRecordingIndexField.GetValue(controller));
                Assert.True(engine.ghostStates.ContainsKey(0));
            }
            finally
            {
                WatchModeController.RealtimeNow = previousRealtimeNow;
                WatchModeController.CurrentUTNow = previousCurrentUTNow;
                WatchModeController.CurrentWarpRateNow = previousCurrentWarpRateNow;
                RecordingStore.ResetForTesting();
                ParsekLog.SuppressLogging = false;
            }
        }

        [Fact]
        public void ProcessWatchEndHoldTimer_PendingActivationUT_RecomputedDeadlineRespectsMaxCap()
        {
            RecordingStore.ResetForTesting();
            ParsekLog.SuppressLogging = true;
            var previousRealtimeNow = WatchModeController.RealtimeNow;
            var previousCurrentUTNow = WatchModeController.CurrentUTNow;
            var previousCurrentWarpRateNow = WatchModeController.CurrentWarpRateNow;
            WatchModeController.RealtimeNow = () => 44f;
            WatchModeController.CurrentUTNow = () => 120.0;
            WatchModeController.CurrentWarpRateNow = () => 0.1f;

            try
            {
                var root = MakeRecording("root", 100);
                RecordingStore.AddCommittedInternal(root);

                var host = (ParsekFlight)FormatterServices.GetUninitializedObject(typeof(ParsekFlight));
                var engine = new GhostPlaybackEngine(null);
                engine.ghostStates[0] = new GhostPlaybackState();

                var engineField = typeof(ParsekFlight).GetField("engine",
                    BindingFlags.Instance | BindingFlags.NonPublic);
                engineField.SetValue(host, engine);

                var controller = new WatchModeController(host);

                var watchedRecordingIndexField = typeof(WatchModeController).GetField("watchedRecordingIndex",
                    BindingFlags.Instance | BindingFlags.NonPublic);
                watchedRecordingIndexField.SetValue(controller, 0);

                var watchedRecordingIdField = typeof(WatchModeController).GetField("watchedRecordingId",
                    BindingFlags.Instance | BindingFlags.NonPublic);
                watchedRecordingIdField.SetValue(controller, root.RecordingId);

                var holdUntilField = typeof(WatchModeController).GetField("watchEndHoldUntilRealTime",
                    BindingFlags.Instance | BindingFlags.NonPublic);
                holdUntilField.SetValue(controller, 1f);

                var holdMaxField = typeof(WatchModeController).GetField("watchEndHoldMaxRealTime",
                    BindingFlags.Instance | BindingFlags.NonPublic);
                holdMaxField.SetValue(controller, 45f);

                var pendingActivationField = typeof(WatchModeController).GetField("watchEndHoldPendingActivationUT",
                    BindingFlags.Instance | BindingFlags.NonPublic);
                pendingActivationField.SetValue(controller, 150.0);

                var processMethod = typeof(WatchModeController).GetMethod("ProcessWatchEndHoldTimer",
                    BindingFlags.Instance | BindingFlags.NonPublic);
                bool handled = (bool)processMethod.Invoke(controller, null);

                Assert.True(handled);
                Assert.Equal(45f, (float)holdUntilField.GetValue(controller));
                Assert.Equal(150.0, (double)pendingActivationField.GetValue(controller));
                Assert.Equal(0, watchedRecordingIndexField.GetValue(controller));
                Assert.True(engine.ghostStates.ContainsKey(0));
            }
            finally
            {
                WatchModeController.RealtimeNow = previousRealtimeNow;
                WatchModeController.CurrentUTNow = previousCurrentUTNow;
                WatchModeController.CurrentWarpRateNow = previousCurrentWarpRateNow;
                RecordingStore.ResetForTesting();
                ParsekLog.SuppressLogging = false;
            }
        }

        [Fact]
        public void ResolveSwitchCameraMode_AutoMode_ChoosesHorizonLock()
        {
            WatchCameraMode result = WatchModeController.ResolveSwitchCameraMode(
                WatchCameraMode.Free,
                userModeOverride: false,
                WatchOrbitClass.Surface);

            Assert.Equal(WatchCameraMode.HorizonLocked, result);
        }

        [Fact]
        public void ResolveSwitchCameraMode_AutoMode_ChoosesFreeOnAnOrbit()
        {
            WatchCameraMode result = WatchModeController.ResolveSwitchCameraMode(
                WatchCameraMode.HorizonLocked,
                userModeOverride: false,
                WatchOrbitClass.Orbital);

            Assert.Equal(WatchCameraMode.Free, result);
        }

        [Fact]
        public void ResolveSwitchCameraMode_UserOverride_KeepsExplicitMode()
        {
            WatchCameraMode result = WatchModeController.ResolveSwitchCameraMode(
                WatchCameraMode.Free,
                userModeOverride: true,
                WatchOrbitClass.Surface);

            Assert.Equal(WatchCameraMode.Free, result);
        }

        [Fact]
        public void ResolveSwitchCameraMode_PreserveMode_KeepsCurrentAcrossAClassChange()
        {
            WatchCameraMode aboveAtmosphere = WatchModeController.ResolveSwitchCameraMode(
                WatchCameraMode.HorizonLocked,
                userModeOverride: false,
                WatchOrbitClass.Orbital,
                preserveMode: true);
            WatchCameraMode belowAtmosphere = WatchModeController.ResolveSwitchCameraMode(
                WatchCameraMode.Free,
                userModeOverride: false,
                WatchOrbitClass.Surface,
                preserveMode: true);

            Assert.Equal(WatchCameraMode.HorizonLocked, aboveAtmosphere);
            Assert.Equal(WatchCameraMode.Free, belowAtmosphere);

            WatchCameraMode normalAutoMode = WatchModeController.ResolveSwitchCameraMode(
                WatchCameraMode.HorizonLocked,
                userModeOverride: false,
                WatchOrbitClass.Orbital,
                preserveMode: false);
            Assert.Equal(WatchCameraMode.Free, normalAutoMode);
        }

        [Fact]
        public void ResolveSwitchCameraMode_UnreadClass_KeepsTheMode_AFreshWatchStartsFree()
        {
            Assert.Equal(WatchCameraMode.HorizonLocked, WatchModeController.ResolveSwitchCameraMode(
                WatchCameraMode.HorizonLocked, userModeOverride: false, WatchOrbitClass.Unknown));
            Assert.Equal(WatchCameraMode.Free, WatchModeController.PrepareFreshWatchCameraState(
                default(WatchCameraTransitionState), WatchOrbitClass.Unknown).Mode);
        }

        [Fact]
        public void PrepareFreshWatchCameraState_AtmosphericGhost_UsesHorizonModeAndCanonicalFraming()
        {
            var currentState = new WatchCameraTransitionState
            {
                Distance = 123f,
                Pitch = -37f,
                Heading = 210f,
                Mode = WatchCameraMode.Free,
                UserModeOverride = true,
                HasTargetRotation = true,
                TargetRotation = new Quaternion(0f, 0.7071068f, 0f, 0.7071068f),
                HasWorldOrbitDirection = true,
                WorldOrbitDirection = new Vector3(1f, 0f, 0f)
            };

            WatchCameraTransitionState result = WatchModeController.PrepareFreshWatchCameraState(
                currentState,
                WatchOrbitClass.Surface);

            Assert.Equal(WatchCameraMode.HorizonLocked, result.Mode);
            Assert.Equal(WatchMode.EntryDistance, result.Distance);
            Assert.Equal(WatchMode.EntryPitchDegrees, result.Pitch);
            Assert.Equal(WatchMode.EntryHeadingDegrees, result.Heading);
            Assert.False(result.UserModeOverride);
            Assert.False(result.HasTargetRotation);
            Assert.False(result.HasWorldOrbitDirection);
        }

        [Fact]
        public void PrepareFreshWatchCameraState_OrbitalGhost_UsesFreeModeAndCanonicalFraming()
        {
            var currentState = new WatchCameraTransitionState
            {
                Distance = 88f,
                Pitch = -5f,
                Heading = 170f,
                Mode = WatchCameraMode.Free,
                UserModeOverride = false
            };

            WatchCameraTransitionState result = WatchModeController.PrepareFreshWatchCameraState(
                currentState,
                WatchOrbitClass.Orbital);

            Assert.Equal(WatchCameraMode.Free, result.Mode);
            Assert.Equal(WatchMode.EntryDistance, result.Distance);
            Assert.Equal(WatchMode.EntryPitchDegrees, result.Pitch);
            Assert.Equal(WatchMode.EntryHeadingDegrees, result.Heading);
            Assert.False(result.HasTargetRotation);
            Assert.False(result.HasWorldOrbitDirection);
        }

        [Fact]
        public void DefaultWatchEntryConstants_AreInDegreeConvention_ProduceExpectedOrbitDirection()
        {
            // Pins the canonical fresh-entry constants to the degree convention that
            // Parsek's OrbitDirectionFromAngles / CompensateCameraAngles expect.
            // KSP's FlightCamera.camPitch / camHdg are in radians; all boundary
            // accesses in WatchModeController.cs convert on read/write. If a future
            // regression drops a Deg2Rad conversion or reinterprets these constants
            // as radians, sin(12 rad) ≈ -0.5366 would break this assertion.
            Vector3 orbit = WatchModeController.OrbitDirectionFromAngles(
                WatchMode.EntryPitchDegrees,
                WatchMode.EntryHeadingDegrees);

            // 12° pitch, 0° heading → (sin(0°)*cos(12°), sin(12°), cos(0°)*cos(12°))
            Assert.InRange(orbit.x, -0.0001f, 0.0001f);
            Assert.InRange(orbit.y, 0.2079f - 0.0001f, 0.2079f + 0.0001f);   // sin(12°)
            Assert.InRange(orbit.z, 0.9781f - 0.0001f, 0.9781f + 0.0001f);   // cos(12°)

            // Extra belt-and-suspenders: the constants must be in degree range,
            // not radian range. A 12-radian pitch constant slipping through would
            // be ~687° — way outside any sane camera angle.
            Assert.InRange(WatchMode.EntryPitchDegrees, -90f, 90f);
            Assert.InRange(WatchMode.EntryHeadingDegrees, -180f, 180f);
        }

        [Fact]
        public void CompensateTransferredWatchAngles_NoRotationOrWorldDirection_ReturnsRawAngles()
        {
            // Canonical fresh-entry state: the remembered V-toggle state should also
            // have no rotation/world-orbit data, so the restore path must fall through
            // to raw (pitch, hdg) without trying to re-project a stale world direction.
            var state = new WatchCameraTransitionState
            {
                Pitch = 12f,
                Heading = 0f,
                HasTargetRotation = false,
                HasWorldOrbitDirection = false
            };

            var (newPitch, newHeading) = WatchModeController.CompensateTransferredWatchAngles(
                state,
                new Quaternion(0f, 0.7071068f, 0f, 0.7071068f));

            Assert.Equal(12f, newPitch);
            Assert.Equal(0f, newHeading);
        }

        [Fact]
        public void CompensateTransferredWatchAngles_WorldOrbitDirection_PreservesDirection()
        {
            Vector3 worldOrbitDirection = new Vector3(0.31f, 0.22f, 0.92f).normalized;
            var state = new WatchCameraTransitionState
            {
                Pitch = -11f,
                Heading = 147f,
                HasTargetRotation = true,
                TargetRotation = new Quaternion(0f, 1f, 0f, 0f),
                HasWorldOrbitDirection = true,
                WorldOrbitDirection = worldOrbitDirection
            };

            Quaternion newTargetRotation = new Quaternion(0f, 0.7071068f, 0f, 0.7071068f);

            var (newPitch, newHeading) = WatchModeController.CompensateTransferredWatchAngles(
                state,
                newTargetRotation);

            Vector3 resolvedWorldDirection = WatchModeController.RotateVectorByQuaternion(
                newTargetRotation,
                OrbitDirectionFromAngles(newPitch, newHeading));

            Assert.True(
                Vector3.Dot(worldOrbitDirection, resolvedWorldDirection) > 0.999f,
                $"Expected preserved orbit direction, got {resolvedWorldDirection} from ({newPitch}, {newHeading})");
        }

        [Fact]
        public void MakeWatchCameraStateTargetRelative_ClearsBasisFields_KeepsPitchHeadingDistanceMode()
        {
            // Bug: explicit user W->W switches let many frames pass between
            // capture and apply (the user clicks Watch on a different ghost
            // while the source ghost has continued rotating). The captured
            // world-orbit-direction would decompose into a visually surprising
            // local angle on the destination ghost's rotated basis. The fix
            // routes W->W switches through this helper so the captured (pitch,
            // hdg) survive intact and re-apply directly relative to the new
            // target's transform. Chain transfers (TransferWatchToNextSegment)
            // intentionally bypass this helper to keep their world-direction
            // path — they auto-handoff in a single frame with no drift window.
            var captured = new WatchCameraTransitionState
            {
                Distance = 142f,
                Pitch = -31.5f,
                Heading = -166.5f,
                Mode = WatchCameraMode.Free,
                UserModeOverride = true,
                HasTargetRotation = true,
                TargetRotation = new Quaternion(0f, 0.7071068f, 0f, 0.7071068f),
                HasWorldOrbitDirection = true,
                WorldOrbitDirection = new Vector3(0.2f, -0.8f, 0.5f).normalized
            };

            WatchCameraTransitionState result =
                WatchModeController.MakeWatchCameraStateTargetRelative(captured);

            Assert.False(result.HasTargetRotation);
            Assert.Equal(Quaternion.identity, result.TargetRotation);
            Assert.False(result.HasWorldOrbitDirection);
            Assert.Equal(Vector3.zero, result.WorldOrbitDirection);
            Assert.Equal(142f, result.Distance);
            Assert.Equal(-31.5f, result.Pitch);
            Assert.Equal(-166.5f, result.Heading);
            Assert.Equal(WatchCameraMode.Free, result.Mode);
            Assert.True(result.UserModeOverride);
        }

        [Fact]
        public void CompensateTransferredWatchAngles_TargetRelativeStateIgnoresNewTargetRotation()
        {
            // After MakeWatchCameraStateTargetRelative strips the basis fields,
            // CompensateTransferredWatchAngles must return the captured (pitch,
            // hdg) verbatim regardless of the destination target's rotation.
            // Simulates the W->W switch apply path: source ghost #10 yawed
            // 90° while the user was watching ghost #0; on return the captured
            // pitch=-31.5, hdg=-166.5 should re-apply to the rotated #10
            // target unchanged.
            var captured = new WatchCameraTransitionState
            {
                Distance = 142f,
                Pitch = -31.5f,
                Heading = -166.5f,
                Mode = WatchCameraMode.Free,
                HasTargetRotation = true,
                TargetRotation = new Quaternion(0f, 1f, 0f, 0f),
                HasWorldOrbitDirection = true,
                WorldOrbitDirection = new Vector3(0.2f, -0.8f, 0.5f).normalized
            };

            WatchCameraTransitionState targetRelative =
                WatchModeController.MakeWatchCameraStateTargetRelative(captured);

            Quaternion driftedDestinationRotation =
                new Quaternion(0f, 0.7071068f, 0f, 0.7071068f);
            var (newPitch, newHeading) = WatchModeController.CompensateTransferredWatchAngles(
                targetRelative,
                driftedDestinationRotation);

            Assert.Equal(-31.5f, newPitch);
            Assert.Equal(-166.5f, newHeading);
        }

        [Fact]
        public void CompensateTransferredWatchAngles_RawWorldDirectionStateProjectsOntoNewTargetBasis()
        {
            // Function-level regression guard for the HasWorldOrbitDirection
            // branch of CompensateTransferredWatchAngles. No production caller
            // currently passes a raw world-direction state through (switch and
            // chain-transfer apply paths both call MakeWatchCameraStateTargetRelative
            // first), but the branch must keep its "decompose world direction
            // onto destination basis" contract so future callers that opt in
            // see preserved-direction-within-0.999-cosine behaviour.
            Vector3 worldOrbitDirection = new Vector3(0.2f, -0.8f, 0.5f).normalized;
            var state = new WatchCameraTransitionState
            {
                Pitch = -31.5f,
                Heading = -166.5f,
                HasTargetRotation = true,
                TargetRotation = new Quaternion(0f, 1f, 0f, 0f),
                HasWorldOrbitDirection = true,
                WorldOrbitDirection = worldOrbitDirection
            };

            Quaternion newTargetRotation = new Quaternion(0f, 0.7071068f, 0f, 0.7071068f);

            var (newPitch, newHeading) = WatchModeController.CompensateTransferredWatchAngles(
                state,
                newTargetRotation);

            Vector3 resolvedWorldDirection = WatchModeController.RotateVectorByQuaternion(
                newTargetRotation,
                OrbitDirectionFromAngles(newPitch, newHeading));

            Assert.True(
                Vector3.Dot(worldOrbitDirection, resolvedWorldDirection) > 0.999f,
                $"World-direction branch should preserve world orbit direction, got {resolvedWorldDirection} from ({newPitch}, {newHeading})");
        }

        [Fact]
        public void CompensateTransferredWatchAngles_ChainTransferBoundary_PreservesCapturedLocalAngles()
        {
            // Regression guard for the chain-transfer apply path
            // (TransferWatchToNextSegment): the captured WorldOrbitDirection
            // is computed from KSP's flightCamera.pivotRotation, which is the
            // body-relative-upright frame, NOT the horizon proxy the camera is
            // composing camPitch/camHdg against. Passing that direction through
            // produces visually surprising local angles even on a same-frame
            // handoff. TransferWatchToNextSegment now strips the world-direction
            // and applies the captured (pitch, hdg) directly relative to the
            // next ghost's horizon proxy.
            //
            // Bug snapshot from logs/2026-05-01_1712_camera-mode-still-broken/:
            // user clicked rec #7 with the camera at (pitch=19.8, hdg=-8.0)
            // on a horizon proxy with basis fwd=(-0.5,0,-0.9) up=(-0.9,0,0.5)
            // right=(0,-1,0); seven seconds later the chain auto-followed to
            // rec #10 with a near-identical horizon proxy basis, but the camera
            // jumped to (pitch=-4.6, hdg=-105.1) because the captured
            // WorldOrbitDirection of (0.2,1.0,0.2) (≈ world up, derived from
            // KSP's pivot frame) decomposed onto the destination basis to
            // (-1.0,-0.1,-0.3) — a left-and-back near-horizontal angle.
            // Use raw Quaternion components rather than Quaternion.LookRotation
            // because the test runner is xUnit-on-net472 (no Unity engine ECalls).
            // Two arbitrary distinct rotations stand in for the source horizon
            // proxy and the next ghost's horizon proxy — the contract being
            // tested is "captured (pitch, hdg) returned verbatim regardless of
            // destination basis", which holds for any rotation pair.
            var captured = new WatchCameraTransitionState
            {
                Distance = 36.6f,
                Pitch = 19.8f,
                Heading = -8.0f,
                Mode = WatchCameraMode.HorizonLocked,
                HasTargetRotation = true,
                TargetRotation = new Quaternion(0.1f, 0.7f, 0.2f, 0.7f),
                HasWorldOrbitDirection = true,
                WorldOrbitDirection = new Vector3(0.2f, 1.0f, 0.2f).normalized
            };

            WatchCameraTransitionState targetRelative =
                WatchModeController.MakeWatchCameraStateTargetRelative(captured);

            Quaternion newGhostHorizonProxyRotation =
                new Quaternion(0.11f, 0.69f, 0.21f, 0.69f);
            var (newPitch, newHeading) = WatchModeController.CompensateTransferredWatchAngles(
                targetRelative,
                newGhostHorizonProxyRotation);

            Assert.Equal(19.8f, newPitch);
            Assert.Equal(-8.0f, newHeading);
        }

        [Fact]
        public void TryResolveRetargetedWatchAngles_WithCapturedState_ReappliesCompensatedAngles()
        {
            Quaternion newTargetRotation = new Quaternion(0f, 0.7071068f, 0f, 0.7071068f);
            Vector3 worldOrbitDirection = new Vector3(0.31f, 0.22f, 0.92f).normalized;
            var state = new WatchCameraTransitionState
            {
                Pitch = -11f,
                Heading = 147f,
                HasTargetRotation = true,
                TargetRotation = new Quaternion(0f, 1f, 0f, 0f),
                HasWorldOrbitDirection = true,
                WorldOrbitDirection = worldOrbitDirection
            };

            bool result = WatchModeController.TryResolveRetargetedWatchAngles(
                hasCapturedState: true,
                cameraState: state,
                newTargetRotation: newTargetRotation,
                out float appliedPitch,
                out float appliedHeading);

            Assert.True(result);

            Vector3 resolvedWorldDirection = WatchModeController.RotateVectorByQuaternion(
                newTargetRotation,
                OrbitDirectionFromAngles(appliedPitch, appliedHeading));

            Assert.True(
                Vector3.Dot(worldOrbitDirection, resolvedWorldDirection) > 0.999f,
                $"Expected preserved orbit direction, got {resolvedWorldDirection} from ({appliedPitch}, {appliedHeading})");
        }

        [Fact]
        public void TryResolveRetargetedWatchAngles_WithoutCapturedState_LeavesRawAngles()
        {
            var state = new WatchCameraTransitionState
            {
                Pitch = 12f,
                Heading = -33f
            };

            bool result = WatchModeController.TryResolveRetargetedWatchAngles(
                hasCapturedState: false,
                cameraState: state,
                newTargetRotation: new Quaternion(0f, 0.7071068f, 0f, 0.7071068f),
                out float appliedPitch,
                out float appliedHeading);

            Assert.False(result);
            Assert.Equal(12f, appliedPitch);
            Assert.Equal(-33f, appliedHeading);
        }

        [Fact]
        public void TryResolveWorldOrbitDirection_PivotFrameRotatesForwardIntoWorldSpace()
        {
            Quaternion pivotRotation = new Quaternion(0f, 0.7071068f, 0f, 0.7071068f);

            bool result = WatchModeController.TryResolveWorldOrbitDirection(
                pivotRotation,
                pitch: 0f,
                heading: 0f,
                out var worldOrbitDirection);

            Assert.True(result);
            Assert.True(
                Vector3.Dot(Vector3.right, worldOrbitDirection) > 0.999f,
                $"Expected +X world orbit, got {worldOrbitDirection}");
        }

        [Fact]
        public void TryResolveWorldOrbitDirection_PivotFramePreservesPitchComponent()
        {
            Quaternion pivotRotation = new Quaternion(0f, 0f, 0f, 1f);

            bool result = WatchModeController.TryResolveWorldOrbitDirection(
                pivotRotation,
                pitch: 30f,
                heading: 0f,
                out var worldOrbitDirection);

            Assert.True(result);
            Assert.True(
                Vector3.Dot(OrbitDirectionFromAngles(30f, 0f), worldOrbitDirection) > 0.999f,
                $"Expected identity-frame orbit, got {worldOrbitDirection}");
        }

        [Fact]
        public void InitializeMapFocusRestoreState_MapAlreadyOpen_PrimesOneShotRestore()
        {
            var (lastMapViewEnabled, pendingMapFocusRestore) =
                WatchModeController.InitializeMapFocusRestoreState(mapViewEnabled: true);

            Assert.True(lastMapViewEnabled);
            Assert.True(pendingMapFocusRestore);
        }

        [Fact]
        public void AdvanceMapFocusRestoreState_ReopeningMap_RearmsRestoreAttempt()
        {
            var (lastMapViewEnabled, pendingMapFocusRestore, shouldAttemptRestore) =
                WatchModeController.AdvanceMapFocusRestoreState(
                    lastMapViewEnabled: false,
                    pendingMapFocusRestore: false,
                    mapViewEnabled: true);

            Assert.True(lastMapViewEnabled);
            Assert.True(pendingMapFocusRestore);
            Assert.True(shouldAttemptRestore);
        }

        [Fact]
        public void AdvanceMapFocusRestoreState_MapStillOpenWithoutPendingRestore_DoesNotRefocusAgain()
        {
            var (lastMapViewEnabled, pendingMapFocusRestore, shouldAttemptRestore) =
                WatchModeController.AdvanceMapFocusRestoreState(
                    lastMapViewEnabled: true,
                    pendingMapFocusRestore: false,
                    mapViewEnabled: true);

            Assert.True(lastMapViewEnabled);
            Assert.False(pendingMapFocusRestore);
            Assert.False(shouldAttemptRestore);
        }

        [Fact]
        public void CanRestoreMapFocus_MissingMapObject_StaysDeferred()
        {
            bool canRestore = WatchModeController.CanRestoreMapFocus(
                ghostPid: 123u,
                hasGhostVessel: true,
                hasMapObject: false,
                hasPlanetariumCamera: true);

            Assert.False(canRestore);
        }

        // The READY arm. Only the negative arm above was pinned and nothing else calls
        // CanRestoreMapFocus, so a body reduced to "return false" kept the suite green while
        // map-focus restore would never fire - the deferral is one-shot per map reopen, so a
        // predicate stuck at false leaves the watched ghost unfocused for the whole session.
        [Fact]
        public void CanRestoreMapFocus_AllInputsSatisfied_True()
        {
            Assert.True(WatchModeController.CanRestoreMapFocus(
                ghostPid: 123u,
                hasGhostVessel: true,
                hasMapObject: true,
                hasPlanetariumCamera: true));
        }

        // ...and the remaining three deferral inputs, so every conjunct decides in at least one
        // direction rather than only the map-object one.
        [Fact]
        public void CanRestoreMapFocus_MissingPidOrVesselOrCamera_StaysDeferred()
        {
            Assert.False(WatchModeController.CanRestoreMapFocus(
                ghostPid: 0u, hasGhostVessel: true, hasMapObject: true, hasPlanetariumCamera: true));
            Assert.False(WatchModeController.CanRestoreMapFocus(
                ghostPid: 123u, hasGhostVessel: false, hasMapObject: true, hasPlanetariumCamera: true));
            Assert.False(WatchModeController.CanRestoreMapFocus(
                ghostPid: 123u, hasGhostVessel: true, hasMapObject: true, hasPlanetariumCamera: false));
        }

        // Steam log 2026-12-03 (Minmus III ascent watch): the restore focused the ghost's map
        // vessel while the polyline owned the leg and its icon was hidden, so map view pointed at
        // empty space. A hidden icon must keep the restore pending.
        [Fact]
        public void ClassifyMapFocusRestore_GhostIconHidden_StaysPending()
        {
            Assert.Equal("ghost-icon-hidden",
                WatchModeController.ClassifyMapFocusRestore(
                    ghostPid: 123u,
                    hasGhostVessel: true,
                    hasMapObject: true,
                    hasPlanetariumCamera: true,
                    ghostIconHidden: true));
            Assert.False(WatchModeController.CanRestoreMapFocus(
                ghostPid: 123u, hasGhostVessel: true, hasMapObject: true,
                hasPlanetariumCamera: true, ghostIconHidden: true));
            Assert.True(WatchModeController.CanRestoreMapFocus(
                ghostPid: 123u, hasGhostVessel: true, hasMapObject: true,
                hasPlanetariumCamera: true, ghostIconHidden: false));
        }

        [Fact]
        public void ClassifyMapFocusRestore_MissingPartsOutrankHiddenIcon()
        {
            Assert.Equal("map-object-missing",
                WatchModeController.ClassifyMapFocusRestore(
                    ghostPid: 123u,
                    hasGhostVessel: true,
                    hasMapObject: false,
                    hasPlanetariumCamera: true,
                    ghostIconHidden: true));
        }

        [Theory]
        [InlineData(true, true, true, true)]
        [InlineData(false, true, true, false)]
        [InlineData(true, false, true, false)]
        [InlineData(true, true, false, false)]
        public void ShouldHandMapFocusOffHiddenGhost_OnlyWhenMapOnGhostAndIconHidden(
            bool mapViewEnabled, bool cameraOnGhost, bool iconHidden, bool expected)
        {
            Assert.Equal(expected, WatchModeController.ShouldHandMapFocusOffHiddenGhost(
                mapViewEnabled, cameraOnGhost, iconHidden));
        }

        [Fact]
        public void ClassifyMapFocusRestore_ReturnsSpecificMissingReason()
        {
            Assert.Equal("no-ghost-pid",
                WatchModeController.ClassifyMapFocusRestore(
                    ghostPid: 0u,
                    hasGhostVessel: false,
                    hasMapObject: false,
                    hasPlanetariumCamera: true));
            Assert.Equal("ghost-vessel-missing",
                WatchModeController.ClassifyMapFocusRestore(
                    ghostPid: 123u,
                    hasGhostVessel: false,
                    hasMapObject: false,
                    hasPlanetariumCamera: true));
            Assert.Equal("map-object-missing",
                WatchModeController.ClassifyMapFocusRestore(
                    ghostPid: 123u,
                    hasGhostVessel: true,
                    hasMapObject: false,
                    hasPlanetariumCamera: true));
            Assert.Equal("planetarium-camera-missing",
                WatchModeController.ClassifyMapFocusRestore(
                    ghostPid: 123u,
                    hasGhostVessel: true,
                    hasMapObject: true,
                    hasPlanetariumCamera: false));
            Assert.Equal("ready",
                WatchModeController.ClassifyMapFocusRestore(
                    ghostPid: 123u,
                    hasGhostVessel: true,
                    hasMapObject: true,
                    hasPlanetariumCamera: true));
        }

        [Fact]
        public void BuildMapFocusRestoreDecisionMessage_IncludesMapIconState()
        {
            string message = WatchModeController.BuildMapFocusRestoreDecisionMessage(
                recordingIndex: 9,
                ghostPid: 123u,
                hasGhostVessel: true,
                hasMapObject: false,
                hasOrbitRenderer: true,
                hasPlanetariumCamera: true,
                reason: "map-object-missing");

            Assert.Contains("rec=#9", message);
            Assert.Contains("ghostPid=123", message);
            Assert.Contains("hasGhostVessel=True", message);
            Assert.Contains("mapObj=False", message);
            Assert.Contains("orbitRenderer=True", message);
            Assert.Contains("planetariumCamera=True", message);
            Assert.Contains("reason=map-object-missing", message);
        }

        [Fact]
        public void ClassifyWatchCameraInfrastructure_ReturnsSpecificMissingReason()
        {
            Assert.Equal("flight-camera-missing",
                WatchModeController.ClassifyWatchCameraInfrastructure(
                    hasFlightCamera: false,
                    hasTransform: false,
                    hasParent: false));
            Assert.Equal("camera-transform-missing",
                WatchModeController.ClassifyWatchCameraInfrastructure(
                    hasFlightCamera: true,
                    hasTransform: false,
                    hasParent: false));
            Assert.Equal("camera-parent-missing",
                WatchModeController.ClassifyWatchCameraInfrastructure(
                    hasFlightCamera: true,
                    hasTransform: true,
                    hasParent: false));
            Assert.Equal("ready",
                WatchModeController.ClassifyWatchCameraInfrastructure(
                    hasFlightCamera: true,
                    hasTransform: true,
                    hasParent: true));
        }

        [Fact]
        public void BuildWatchCameraInfrastructureMessage_IncludesTargetState()
        {
            string message = WatchModeController.BuildWatchCameraInfrastructureMessage(
                recordingIndex: 2,
                recordingId: "rec-watch",
                reason: "camera-parent-missing",
                vesselName: "Watch Vessel",
                cycleIndex: 5,
                scene: "FLIGHT",
                hasState: true,
                hasGhost: true,
                hasCameraPivot: false);

            Assert.Contains("rec=#2", message);
            Assert.Contains("id=rec-watch", message);
            Assert.Contains("vessel=\"Watch Vessel\"", message);
            Assert.Contains("cycle=5", message);
            Assert.Contains("scene=FLIGHT", message);
            Assert.Contains("targetState[state=True ghost=True pivot=False]", message);
            Assert.Contains("reason=camera-parent-missing", message);
        }

        [Fact]
        public void FinalizeAutomaticExit_ClearsEnsureGhostOrbitRenderersLatch()
        {
            // Regression for #377 follow-up review finding: the one-shot
            // EnsureGhostOrbitRenderers latch must clear at watch-session
            // end. Otherwise a fresh watch session that enters while map view
            // is already open inherits a stale `true`, skipping renderer
            // creation and leaving map-focus restore stuck until the player
            // toggles map view.
            var controller = MakeUninitializedWatchModeController();
            controller.ensureGhostOrbitRenderersAttempted = true;

            controller.FinalizeAutomaticExitForTesting();

            Assert.False(controller.ensureGhostOrbitRenderersAttempted);
        }

        [Fact]
        public void TryCommitWatchSessionStart_AfterPriorSessionLeftLatchSet_ClearsLatch()
        {
            // Regression for #377 follow-up review finding: the exit-side
            // reset is not sufficient on its own — a prior session that
            // landed via an alternate teardown path (or a controller state
            // manipulated by some future refactor) could still leave the
            // latch set. TryCommitWatchSessionStart must clear it too so a
            // fresh watch entered while map view is already open still runs
            // one EnsureGhostOrbitRenderers pass.
            var originalRealtimeNow = WatchModeController.RealtimeNow;
            WatchModeController.RealtimeNow = () => 0f;
            try
            {
                var controller = MakeUninitializedWatchModeController();
                controller.ensureGhostOrbitRenderersAttempted = true;

                var rec = new Recording
                {
                    RecordingId = "watchtarget",
                    VesselName = "watchtarget"
                };
                var state = new GhostPlaybackState();

                controller.TryCommitWatchSessionStart(index: 7, rec: rec, loadedState: state);

                Assert.False(controller.ensureGhostOrbitRenderersAttempted);
            }
            finally
            {
                WatchModeController.RealtimeNow = originalRealtimeNow;
            }
        }

        [Fact]
        public void ShouldIgnoreOverlapCycleEvent_NonWatchedCycle_Ignored()
        {
            Assert.True(WatchModeController.ShouldIgnoreOverlapCycleEvent(
                eventCycleIndex: 3, watchedCycleIndex: 5));
        }

        [Fact]
        public void ShouldIgnoreOverlapCycleEvent_WatchedCycle_NotIgnored()
        {
            Assert.False(WatchModeController.ShouldIgnoreOverlapCycleEvent(
                eventCycleIndex: 5, watchedCycleIndex: 5));
        }

        [Fact]
        public void ShouldIgnoreOverlapCycleEvent_ReadyForNextSentinel_IgnoresRealEvent()
        {
            // After a prior ExplosionHoldEnd for the watched cycle, the field sits at
            // -1 (ready-for-next). A subsequent event for a newer real cycle must not
            // re-enter the handler and stomp the bridge/retarget state machine.
            Assert.True(WatchModeController.ShouldIgnoreOverlapCycleEvent(
                eventCycleIndex: 7, watchedCycleIndex: -1));
        }

        [Fact]
        public void ShouldIgnoreOverlapCycleEvent_HoldingSentinel_IgnoresRealEvent()
        {
            // While holding after an explosion on the watched cycle, field is -2.
            // Another overlap cycle expiring must not interrupt the hold.
            Assert.True(WatchModeController.ShouldIgnoreOverlapCycleEvent(
                eventCycleIndex: 4, watchedCycleIndex: -2));
        }

        [Fact]
        public void LogAutoFollowDeferred_RepeatedSameTarget_EmitsVerboseOnceWithinRateLimit()
        {
            var logLines = new List<string>();
            double logClock = 0.0;
            ParsekLog.ResetTestOverrides();
            ParsekLog.TestSinkForTesting = line => logLines.Add(line);
            ParsekLog.ClockOverrideForTesting = () => logClock;
            ParsekLog.VerboseOverrideForTesting = true;
            try
            {
                // Three rapid calls for the same target recording (the in-engine repro:
                // ProcessWatchEndHoldTimer polls every frame while the continuation
                // ghost finishes spawning, calling TransferWatchToNextSegment which
                // funnels the no-active-ghost branch through this helper).
                WatchModeController.LogAutoFollowDeferred(18, "rec-a");
                logClock = 0.008;
                WatchModeController.LogAutoFollowDeferred(18, "rec-a");
                logClock = 0.017;
                WatchModeController.LogAutoFollowDeferred(18, "rec-a");

                var deferredLines = logLines.FindAll(l =>
                    l.Contains("Auto-follow target #18 has no active ghost"));
                Assert.Single(deferredLines);
                Assert.Contains("[VERBOSE]", deferredLines[0]);
                Assert.Contains("[CameraFollow]", deferredLines[0]);
                Assert.DoesNotContain(logLines, l =>
                    l.Contains("[WARN]")
                    && l.Contains("Auto-follow target")
                    && l.Contains("no active ghost"));

                // A different recording id keys a fresh rate-limit slot so a
                // distinct chain transfer is not silenced by an unrelated one,
                // even when the committed-list slot is reused.
                WatchModeController.LogAutoFollowDeferred(18, "rec-b");
                Assert.Equal(2, logLines.FindAll(l =>
                    l.Contains("Auto-follow target #18 has no active ghost")).Count);

                // Past the 5s default rate-limit window, the same recording re-emits.
                logClock = 6.0;
                WatchModeController.LogAutoFollowDeferred(18, "rec-a");
                Assert.Equal(3, logLines.FindAll(l =>
                    l.Contains("Auto-follow target #18 has no active ghost")).Count);
            }
            finally
            {
                ParsekLog.ResetTestOverrides();
            }
        }

        [Fact]
        public void LogAutoFollowDeferred_NullOrEmptyRecordingId_FallsBackToIndexKey()
        {
            var logLines = new List<string>();
            double logClock = 0.0;
            ParsekLog.ResetTestOverrides();
            ParsekLog.TestSinkForTesting = line => logLines.Add(line);
            ParsekLog.ClockOverrideForTesting = () => logClock;
            ParsekLog.VerboseOverrideForTesting = true;
            try
            {
                // Defensive: if a caller ever passes a null or empty id the helper
                // still keys per-target instead of collapsing every fallback call
                // onto a single rate-limit slot.
                WatchModeController.LogAutoFollowDeferred(7, null);
                logClock = 0.005;
                WatchModeController.LogAutoFollowDeferred(7, "");
                Assert.Single(logLines.FindAll(l =>
                    l.Contains("Auto-follow target #7 has no active ghost")));

                WatchModeController.LogAutoFollowDeferred(8, null);
                Assert.Single(logLines.FindAll(l =>
                    l.Contains("Auto-follow target #8 has no active ghost")));
            }
            finally
            {
                ParsekLog.ResetTestOverrides();
            }
        }

        // --- ReadActiveVesselGuarded: the guard behind GetActiveVesselSafe. The NullReferenceException arm is the
        //     measured 2026-08-08 teardown line (MOON-LOOP-FINDINGS finding 2): ParsekFlight.OnDestroy ->
        //     ExitWatchMode -> RestoreCameraAfterWatchExit reads FlightGlobals.ActiveVessel after FlightGlobals is
        //     already destroyed, so every run that ended inside watch mode threw one Parsek NRE into KSP.log. ---

        [Fact]
        public void ReadActiveVesselGuarded_TeardownNullReference_ReturnsNullAndLogsVerbose()
        {
            var logLines = new List<string>();
            ParsekLog.ResetTestOverrides();
            ParsekLog.TestSinkForTesting = line => logLines.Add(line);
            ParsekLog.VerboseOverrideForTesting = true;
            try
            {
                Vessel result = WatchModeController.ReadActiveVesselGuarded(
                    () => throw new System.NullReferenceException(
                        "FlightGlobals.get_ActiveVessel ()"));

                Assert.Null(result);
                Assert.Single(logLines.FindAll(l =>
                    l.Contains("[CameraFollow]")
                    && l.Contains("GetActiveVesselSafe: FlightGlobals unavailable (scene teardown)")));
                // Teardown is normal, so the line must not be a Warn/Error the harness would count.
                Assert.Empty(logLines.FindAll(l => l.Contains("[WARN]") || l.Contains("[ERROR]")));
            }
            finally
            {
                ParsekLog.ResetTestOverrides();
            }
        }

        [Fact]
        public void ReadActiveVesselGuarded_HeadlessHostTriple_ReturnsNullSilently()
        {
            var logLines = new List<string>();
            ParsekLog.ResetTestOverrides();
            ParsekLog.TestSinkForTesting = line => logLines.Add(line);
            ParsekLog.VerboseOverrideForTesting = true;
            try
            {
                // The three non-Unity unit-test-host arms keep their pre-existing silent contract.
                Assert.Null(WatchModeController.ReadActiveVesselGuarded(
                    () => throw new System.Security.SecurityException("no unity")));
                Assert.Null(WatchModeController.ReadActiveVesselGuarded(
                    () => throw new System.MethodAccessException("no unity")));
                Assert.Null(WatchModeController.ReadActiveVesselGuarded(
                    () => throw new System.MissingMethodException("no unity")));

                Assert.Empty(logLines);
            }
            finally
            {
                ParsekLog.ResetTestOverrides();
            }
        }

        [Fact]
        public void ReadActiveVesselGuarded_NullReader_ReturnsNull()
        {
            Assert.Null(WatchModeController.ReadActiveVesselGuarded(null));
        }

        [Fact]
        public void ReadActiveVesselGuarded_UnexpectedException_StillPropagates()
        {
            // The guard is scoped to the teardown / headless-host shapes; anything else stays loud.
            Assert.Throws<System.InvalidOperationException>(() =>
                WatchModeController.ReadActiveVesselGuarded(
                    () => throw new System.InvalidOperationException("boom")));
        }

        private static WatchModeController MakeUninitializedWatchModeController()
        {
            var host = (ParsekFlight)FormatterServices.GetUninitializedObject(typeof(ParsekFlight));
            var engine = new GhostPlaybackEngine(null);
            var engineField = typeof(ParsekFlight).GetField("engine",
                BindingFlags.Instance | BindingFlags.NonPublic);
            engineField.SetValue(host, engine);
            return new WatchModeController(host);
        }
    }
}
