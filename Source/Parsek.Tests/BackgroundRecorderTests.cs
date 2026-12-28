using System;
using System.Collections.Generic;
using System.Linq;
using UnityEngine;
using Xunit;

namespace Parsek.Tests
{
    [Collection("Sequential")]
    public class BackgroundRecorderTests : IDisposable
    {
        public BackgroundRecorderTests()
        {
            RecordingStore.SuppressLogging = true;
            MilestoneStore.ResetForTesting();
            GameStateStore.SuppressLogging = true;
            ParsekLog.SuppressLogging = true;
            RecordingStore.ResetForTesting();
        }

        public void Dispose()
        {
            ParsekLog.ResetTestOverrides();
            RecordingStore.ResetForTesting();
        }

        /// <summary>
        /// Helper: creates a minimal RecordingTree with the given background vessel PIDs.
        /// Each background vessel gets a Recording in tree.Recordings with matching VesselPersistentId.
        /// </summary>
        private RecordingTree MakeTree(params (uint pid, string recId)[] backgroundVessels)
        {
            var tree = new RecordingTree
            {
                Id = "tree_bg_test",
                TreeName = "BG Test Tree",
                RootRecordingId = "rec_root",
                ActiveRecordingId = "rec_active"
            };

            // Active recording (not in background)
            tree.Recordings["rec_active"] = new Recording
            {
                RecordingId = "rec_active",
                VesselName = "Active Vessel",
                ExplicitStartUT = 100.0,
                ExplicitEndUT = 200.0
            };

            for (int i = 0; i < backgroundVessels.Length; i++)
            {
                var (pid, recId) = backgroundVessels[i];
                tree.Recordings[recId] = new Recording
                {
                    RecordingId = recId,
                    VesselName = $"Background Vessel {i}",
                    VesselPersistentId = pid,
                    ExplicitStartUT = 100.0,
                    ExplicitEndUT = 200.0
                };
                tree.BackgroundMap[pid] = recId;
            }

            return tree;
        }

        [Fact]
        public void ShouldPreferRootPartSurfacePoseForBackgroundSample_ReturnsFalseForNullRecording()
        {
            Assert.False(BackgroundRecorder.ShouldPreferRootPartSurfacePoseForBackgroundSample(null));
        }

        [Theory]
        [InlineData(null)]
        [InlineData("")]
        public void ShouldPreferRootPartSurfacePoseForBackgroundSample_ReturnsFalseWithoutParentAnchor(string parentRecordingId)
        {
            var rec = new Recording
            {
                IsDebris = true,
                ParentAnchorRecordingId = parentRecordingId
            };

            Assert.False(BackgroundRecorder.ShouldPreferRootPartSurfacePoseForBackgroundSample(rec));
        }

        [Fact]
        public void ShouldPreferRootPartSurfacePoseForBackgroundSample_ReturnsTrueForParentAnchoredDebrisContract()
        {
            var rec = new Recording
            {
                IsDebris = true,
                ParentAnchorRecordingId = "parent-rec"
            };

            Assert.True(BackgroundRecorder.ShouldPreferRootPartSurfacePoseForBackgroundSample(rec));
        }

        [Fact]
        public void ShouldPreferRootPartSurfacePoseForBackgroundSample_FollowsParentAnchorContractField()
        {
            var rec = new Recording
            {
                IsDebris = false,
                ParentAnchorRecordingId = "parent-rec"
            };

            Assert.True(BackgroundRecorder.ShouldPreferRootPartSurfacePoseForBackgroundSample(rec));
        }

        [Fact]
        public void ClassifyBackgroundRelativeFrameContract_RecordedActiveSnapshot_IsFrozenReFly()
        {
            string frameContract = BackgroundRecorder.ClassifyBackgroundRelativeFrameContract(
                "recorded",
                AnchorCandidateSource.Ghost,
                hasCurrentAnchorCandidate: false,
                activeReFlyParentMatch: true,
                hasPreReFlyAnchorSnapshot: true);

            Assert.Equal("frozen-refly", frameContract);
        }

        [Fact]
        public void ClassifyBackgroundRelativeFrameContract_RecordedWithoutSnapshot_IsRecorded()
        {
            string frameContract = BackgroundRecorder.ClassifyBackgroundRelativeFrameContract(
                "recorded",
                AnchorCandidateSource.Ghost,
                hasCurrentAnchorCandidate: false,
                activeReFlyParentMatch: true,
                hasPreReFlyAnchorSnapshot: false);

            Assert.Equal("recorded", frameContract);
        }

        [Fact]
        public void ClassifyBackgroundRelativeFrameContract_LiveWarnFallback_IsLive()
        {
            string frameContract = BackgroundRecorder.ClassifyBackgroundRelativeFrameContract(
                "live-warn-fallback",
                AnchorCandidateSource.Live,
                hasCurrentAnchorCandidate: true,
                activeReFlyParentMatch: true,
                hasPreReFlyAnchorSnapshot: true);

            Assert.Equal("live", frameContract);
        }

        [Fact]
        public void ClassifyBackgroundRelativeFrameContract_QueuedParentSeed_IsRecorded()
        {
            string frameContract = BackgroundRecorder.ClassifyBackgroundRelativeFrameContract(
                "queued-parent-seed",
                AnchorCandidateSource.Live,
                hasCurrentAnchorCandidate: true,
                activeReFlyParentMatch: true,
                hasPreReFlyAnchorSnapshot: true);

            Assert.Equal("recorded", frameContract);
        }

        [Fact]
        public void ClassifyBackgroundRelativeFrameContract_QueuedParentSeedWithoutCurrentCandidate_IsRecorded()
        {
            string frameContract = BackgroundRecorder.ClassifyBackgroundRelativeFrameContract(
                "queued-parent-seed",
                AnchorCandidateSource.Live,
                hasCurrentAnchorCandidate: false,
                activeReFlyParentMatch: true,
                hasPreReFlyAnchorSnapshot: true);

            Assert.Equal("recorded", frameContract);
        }

        [Fact]
        public void ClassifyBackgroundRelativeFrameContract_GhostCandidateWithCurrentCandidate_IsRecorded()
        {
            // The trailing source dispatch: an unrecognized label with a current
            // candidate falls through to the AnchorCandidateSource, and only a Live
            // source may label the frame live. Every other cell here either uses a
            // recognized label or hasCurrentAnchorCandidate:false, so the Ghost arm
            // is otherwise unreached and the ternary can be inverted suite-green.
            string ghostContract = BackgroundRecorder.ClassifyBackgroundRelativeFrameContract(
                "ghost-candidate",
                AnchorCandidateSource.Ghost,
                hasCurrentAnchorCandidate: true,
                activeReFlyParentMatch: false,
                hasPreReFlyAnchorSnapshot: false);

            Assert.Equal("recorded", ghostContract);

            // Mirror direction: the same shape with a Live source labels live.
            string liveContract = BackgroundRecorder.ClassifyBackgroundRelativeFrameContract(
                "ghost-candidate",
                AnchorCandidateSource.Live,
                hasCurrentAnchorCandidate: true,
                activeReFlyParentMatch: false,
                hasPreReFlyAnchorSnapshot: false);

            Assert.Equal("live", liveContract);
        }

        [Fact]
        public void IsActiveReFlyParentMatch_RequiresActiveIdAndParentMatch()
        {
            Assert.True(BackgroundRecorder.IsActiveReFlyParentMatch("active-refly", "active-refly"));
            Assert.False(BackgroundRecorder.IsActiveReFlyParentMatch("active-refly", "other"));
            Assert.False(BackgroundRecorder.IsActiveReFlyParentMatch(null, "active-refly"));
            Assert.False(BackgroundRecorder.IsActiveReFlyParentMatch("active-refly", null));
        }

        [Fact]
        public void FormatActiveReFlyParentDriftFromRecorded_ReturnsNullOutsideActiveParentMatch()
        {
            string drift = BackgroundRecorder.FormatActiveReFlyParentDriftFromRecorded(
                activeReFlyParentMatch: false,
                liveResolved: true,
                liveWorldPos: new Vector3d(3.0, 4.0, 0.0),
                recordedResolved: true,
                recordedWorldPos: Vector3d.zero);

            Assert.Null(drift);
        }

        [Fact]
        public void FormatActiveReFlyParentDriftFromRecorded_ReturnsUnresolvedWhenLiveParentMissing()
        {
            string drift = BackgroundRecorder.FormatActiveReFlyParentDriftFromRecorded(
                activeReFlyParentMatch: true,
                liveResolved: false,
                liveWorldPos: Vector3d.zero,
                recordedResolved: true,
                recordedWorldPos: Vector3d.zero);

            Assert.Equal("(unresolved)", drift);
        }

        [Fact]
        public void FormatActiveReFlyParentDriftFromRecorded_ComputesMeterDelta()
        {
            string drift = BackgroundRecorder.FormatActiveReFlyParentDriftFromRecorded(
                activeReFlyParentMatch: true,
                liveResolved: true,
                liveWorldPos: new Vector3d(3.0, 4.0, 0.0),
                recordedResolved: true,
                recordedWorldPos: Vector3d.zero);

            Assert.Equal("5.000", drift);
        }

        [Fact]
        public void FormatParentDriftLogField_OmitsKeyWhenGuardSkipped()
        {
            Assert.Equal(string.Empty, BackgroundRecorder.FormatParentDriftLogField(null));
            Assert.Equal(
                "parentDriftFromRecorded=(unresolved) ",
                BackgroundRecorder.FormatParentDriftLogField("(unresolved)"));
        }

        [Fact]
        public void IsPendingDebrisSeedParentAnchorUsable_AcceptsMatchingParentAndUT()
        {
            Assert.True(BackgroundRecorder.IsPendingDebrisSeedParentAnchorUsable(
                "parent-rec",
                "parent-rec",
                queuedUT: 42.0000004,
                seedUT: 42.0,
                out string reason,
                toleranceSeconds: 1e-6));
            Assert.Null(reason);
        }

        [Fact]
        public void IsPendingDebrisSeedParentAnchorUsable_RejectsParentMismatch()
        {
            Assert.False(BackgroundRecorder.IsPendingDebrisSeedParentAnchorUsable(
                "other-parent",
                "parent-rec",
                queuedUT: 42.0,
                seedUT: 42.0,
                out string reason));
            Assert.Equal("queued-parent-recording-id-mismatch", reason);
        }

        [Fact]
        public void IsPendingDebrisSeedParentAnchorUsable_RejectsUTMismatch()
        {
            Assert.False(BackgroundRecorder.IsPendingDebrisSeedParentAnchorUsable(
                "parent-rec",
                "parent-rec",
                queuedUT: 42.01,
                seedUT: 42.0,
                out string reason,
                toleranceSeconds: 1e-6));
            Assert.Equal("queued-parent-anchor-ut-mismatch", reason);
        }

        [Fact]
        public void IsPendingDebrisSeedParentAnchorUsable_RejectsInvalidTolerance()
        {
            Assert.False(BackgroundRecorder.IsPendingDebrisSeedParentAnchorUsable(
                "parent-rec",
                "parent-rec",
                queuedUT: 42.0,
                seedUT: 42.0,
                out string reason,
                toleranceSeconds: double.NaN));
            Assert.Equal("queued-parent-anchor-tolerance-invalid", reason);
        }

        #region 9.1 On-Rails State Management

        [Fact]
        public void Constructor_InitializesOnRailsState_ForEachBackgroundVessel()
        {
            // Arrange: tree with two background vessels
            var tree = MakeTree((100, "rec_bg1"), (200, "rec_bg2"));

            // Act
            var bgRecorder = new BackgroundRecorder(tree);

            // Assert: both vessels have on-rails state
            Assert.Equal(2, bgRecorder.OnRailsStateCount);
            Assert.True(bgRecorder.HasOnRailsState(100));
            Assert.True(bgRecorder.HasOnRailsState(200));
            Assert.Equal(0, bgRecorder.LoadedStateCount);
        }

        [Fact]
        public void DiscardWithoutPersist_ClearsTrackingStateWithoutFlushing()
        {
            var logLines = new List<string>();
            bool priorSuppressLogging = ParsekLog.SuppressLogging;
            ParsekLog.SuppressLogging = false;
            ParsekLog.TestSinkForTesting = line => logLines.Add(line);

            try
            {
                var tree = MakeTree((100, "rec_bg1"), (200, "rec_bg2"));
                var bgRecorder = new BackgroundRecorder(tree);
                bgRecorder.InjectOpenOrbitSegmentForTesting(100, new OrbitSegment
                {
                    startUT = 50.0,
                    endUT = 100.0,
                    bodyName = "Mun",
                    semiMajorAxis = 250000.0,
                    eccentricity = 0.01,
                    inclination = 2.0,
                    longitudeOfAscendingNode = 3.0,
                    argumentOfPeriapsis = 4.0,
                    meanAnomalyAtEpoch = 0.5,
                    epoch = 50.0
                });
                bgRecorder.AdoptFinalizationCacheForTesting(100, "rec_bg1", new RecordingFinalizationCache
                {
                    RecordingId = "rec_bg1",
                    VesselPersistentId = 100u,
                    Owner = FinalizationCacheOwner.BackgroundOnRails,
                    Status = FinalizationCacheStatus.Fresh,
                    TerminalState = TerminalState.Orbiting,
                    TerminalUT = 200.0
                });

                bgRecorder.DiscardWithoutPersist("discard-test");

                Assert.Equal(0, bgRecorder.OnRailsStateCount);
                Assert.Equal(0, bgRecorder.LoadedStateCount);
                Assert.False(bgRecorder.HasFinalizationCache(100));
                Assert.Empty(tree.Recordings["rec_bg1"].OrbitSegments);
                Assert.True(tree.BackgroundMap.ContainsKey(100));
                Assert.True(tree.Recordings.ContainsKey("rec_bg1"));
                Assert.DoesNotContain(logLines, l => l.Contains("FinalizeAllForCommit"));
                Assert.DoesNotContain(logLines, l => l.Contains("PersistFinalizedRecording"));
                Assert.Contains(logLines, l =>
                    l.Contains("[BgRecorder]")
                    && l.Contains("DiscardWithoutPersist")
                    && l.Contains("onRails=2")
                    && l.Contains("loaded=0")
                    && l.Contains("caches=1")
                    && l.Contains("discard-test"));
            }
            finally
            {
                ParsekLog.ResetTestOverrides();
                ParsekLog.SuppressLogging = priorSuppressLogging;
            }
        }

        [Fact]
        public void Constructor_OnRailsState_HasNoOpenOrbitSegment()
        {
            // Constructor creates minimal on-rails state (no vessel available)
            var tree = MakeTree((100, "rec_bg1"));
            var bgRecorder = new BackgroundRecorder(tree);

            // Minimal state has no open orbit segment and is not landed
            Assert.False(bgRecorder.GetOnRailsHasOpenSegment(100));
            Assert.False(bgRecorder.GetOnRailsIsLanded(100));
        }

        [Fact]
        public void RefreshOnRailsFinalizationCacheForTesting_CachesStableOrbit()
        {
            var tree = MakeTree((100, "rec_bg1"));
            var bgRecorder = new BackgroundRecorder(tree);
            bgRecorder.InjectOpenOrbitSegmentForTesting(100, new OrbitSegment
            {
                startUT = 50.0,
                endUT = 100.0,
                bodyName = "Mun",
                semiMajorAxis = 250000.0,
                eccentricity = 0.01,
                inclination = 2.0,
                longitudeOfAscendingNode = 3.0,
                argumentOfPeriapsis = 4.0,
                meanAnomalyAtEpoch = 0.5,
                epoch = 50.0
            });

            bool refreshed = bgRecorder.RefreshOnRailsFinalizationCacheForTesting(
                100,
                currentUT: 120.0,
                force: true);

            Assert.True(refreshed);
            Assert.True(bgRecorder.HasFinalizationCache(100));
            RecordingFinalizationCache cache = bgRecorder.GetFinalizationCacheForTesting(100);
            Assert.Equal("rec_bg1", cache.RecordingId);
            Assert.Equal(FinalizationCacheOwner.BackgroundOnRails, cache.Owner);
            Assert.Equal(TerminalState.Orbiting, cache.TerminalState);
            Assert.Equal("Mun", cache.TerminalOrbit.Value.bodyName);
        }

        [Fact]
        public void RefreshOnRailsFinalizationCacheForTesting_TouchesStableCacheWhenDigestUnchanged()
        {
            var tree = MakeTree((100, "rec_bg1"));
            var bgRecorder = new BackgroundRecorder(tree);
            bgRecorder.InjectOpenOrbitSegmentForTesting(100, new OrbitSegment
            {
                startUT = 50.0,
                endUT = 100.0,
                bodyName = "Mun",
                semiMajorAxis = 250000.0,
                eccentricity = 0.01,
                inclination = 2.0,
                longitudeOfAscendingNode = 3.0,
                argumentOfPeriapsis = 4.0,
                meanAnomalyAtEpoch = 0.5,
                epoch = 50.0
            });

            bool firstRefresh = bgRecorder.RefreshOnRailsFinalizationCacheForTesting(
                100,
                currentUT: 120.0,
                force: true);
            bool rebuilt = bgRecorder.RefreshOnRailsFinalizationCacheForTesting(
                100,
                currentUT: 140.0,
                force: false);

            RecordingFinalizationCache cache = bgRecorder.GetFinalizationCacheForTesting(100);
            Assert.True(firstRefresh);
            Assert.False(rebuilt);
            Assert.Equal(140.0, cache.TerminalUT);
            Assert.Equal(140.0, cache.LastObservedUT);
            Assert.Equal("test_on_rails", cache.RefreshReason);
        }

        [Fact]
        public void RefreshOnRailsFinalizationCache_AlreadyDestroyedSkipRefreshesOnCadence()
        {
            var logLines = new List<string>();
            double logClock = 0.0;
            ParsekLog.ResetTestOverrides();
            ParsekLog.SuppressLogging = false;
            ParsekLog.VerboseOverrideForTesting = true;
            ParsekLog.ClockOverrideForTesting = () => logClock;
            ParsekLog.TestSinkForTesting = line => logLines.Add(line);
            IncompleteBallisticSceneExitFinalizer.ResetForTesting();

            var tree = MakeTree((100, "rec_bg1"));
            Recording recording = tree.Recordings["rec_bg1"];
            recording.TerminalStateValue = TerminalState.Destroyed;
            recording.ExplicitEndUT = 180.0;
            recording.TerminalOrbitBody = "Kerbin";

            var bgRecorder = new BackgroundRecorder(tree);
            bgRecorder.InjectOpenOrbitSegmentForTesting(100, new OrbitSegment
            {
                startUT = 50.0,
                endUT = 100.0,
                bodyName = "Mun",
                semiMajorAxis = 250000.0,
                eccentricity = 0.01,
                inclination = 2.0,
                longitudeOfAscendingNode = 3.0,
                argumentOfPeriapsis = 4.0,
                meanAnomalyAtEpoch = 0.5,
                epoch = 50.0
            });

            bool firstRefresh = bgRecorder.RefreshOnRailsFinalizationCacheForTesting(
                100,
                currentUT: 120.0,
                force: true);
            logClock = 10.0;
            bool secondRefresh = bgRecorder.RefreshOnRailsFinalizationCacheForTesting(
                100,
                currentUT: 130.0,
                force: false);

            RecordingFinalizationCache cache = bgRecorder.GetFinalizationCacheForTesting(100);
            Assert.False(firstRefresh);
            Assert.False(secondRefresh);
            Assert.NotNull(cache);
            Assert.Equal(FinalizationCacheStatus.Failed, cache.Status);
            Assert.Equal(
                RecordingFinalizationCacheProducer.AlreadyClassifiedDestroyedDeclineReason,
                cache.DeclineReason);
            Assert.Equal(130.0, cache.CachedAtUT);
            Assert.Equal(180.0, cache.TerminalUT);
            Assert.Equal(TerminalState.Destroyed, recording.TerminalStateValue);
            Assert.Equal(180.0, recording.ExplicitEndUT);

            Assert.Equal(2, logLines.FindAll(line =>
                line.Contains("[VERBOSE][Extrapolator]")
                && line.Contains("already classified Destroyed at terminalUT=180.0; skipping re-run")).Count);
            // Demoted to Verbose because newlyClassified=0; see
            // RecordingFinalizationCacheProducer.LogRefreshSummary's
            // log-hygiene gate (no real classification work happened, just a
            // "still already destroyed" reaffirmation).
            Assert.Single(logLines.FindAll(line =>
                line.Contains("[VERBOSE][Extrapolator] FinalizerCache refresh summary: owner=BackgroundOnRails reason=test_on_rails recordingsExamined=1 alreadyClassified=1 newlyClassified=0")));
        }

        [Fact]
        public void TryTouchSkippedFinalizationCache_PeriodicRequired_DoesNotAdvanceCacheCadence()
        {
            var cache = new RecordingFinalizationCache
            {
                RecordingId = "rec_bg1",
                VesselPersistentId = 100u,
                Owner = FinalizationCacheOwner.BackgroundLoaded,
                Status = FinalizationCacheStatus.Fresh,
                TerminalState = TerminalState.Landed,
                CachedAtUT = 120.0,
                TerminalUT = 120.0,
                LastObservedUT = 120.0,
                TailStartsAtUT = 120.0
            };

            bool touched = BackgroundRecorder.TryTouchSkippedFinalizationCache(
                cache,
                currentUT: 124.0,
                reason: "background_periodic",
                currentDigest: "Kerbin|sit=LANDED|atmo=False|thrust=False",
                requiresPeriodicRefresh: true);

            Assert.False(touched);
            Assert.Equal(120.0, cache.CachedAtUT);
            Assert.Equal(120.0, cache.TerminalUT);
            Assert.Equal(120.0, cache.LastObservedUT);
        }

        [Fact]
        public void TryTouchSkippedFinalizationCache_StableBackgroundOrbit_AdvancesObservedTerminal()
        {
            var cache = new RecordingFinalizationCache
            {
                RecordingId = "rec_bg1",
                VesselPersistentId = 100u,
                Owner = FinalizationCacheOwner.BackgroundLoaded,
                Status = FinalizationCacheStatus.Fresh,
                TerminalState = TerminalState.Orbiting,
                CachedAtUT = 120.0,
                TerminalUT = 120.0,
                LastObservedUT = 120.0,
                TailStartsAtUT = 120.0
            };

            bool touched = BackgroundRecorder.TryTouchSkippedFinalizationCache(
                cache,
                currentUT: 140.0,
                reason: "background_periodic",
                currentDigest: "Kerbin|sit=ORBITING|atmo=False|thrust=False",
                requiresPeriodicRefresh: false);

            Assert.True(touched);
            Assert.Equal(140.0, cache.CachedAtUT);
            Assert.Equal(140.0, cache.TerminalUT);
            Assert.Equal(140.0, cache.LastObservedUT);
        }

        [Fact]
        public void AdoptFinalizationCacheForTesting_PreservesOwnerUntilRefresh()
        {
            var tree = MakeTree((100, "rec_bg1"));
            var bgRecorder = new BackgroundRecorder(tree);
            var inherited = new RecordingFinalizationCache
            {
                RecordingId = "pending-active",
                VesselPersistentId = 999u,
                Owner = FinalizationCacheOwner.ActiveRecorder,
                Status = FinalizationCacheStatus.Fresh,
                TerminalState = TerminalState.Destroyed,
                TerminalUT = 250.0
            };

            bgRecorder.AdoptFinalizationCacheForTesting(100, "rec_bg1", inherited);

            RecordingFinalizationCache cache = bgRecorder.GetFinalizationCacheForTesting(100);
            Assert.NotNull(cache);
            Assert.Equal("rec_bg1", cache.RecordingId);
            Assert.Equal(100u, cache.VesselPersistentId);
            Assert.Equal(FinalizationCacheOwner.ActiveRecorder, cache.Owner);
            Assert.Equal(TerminalState.Destroyed, cache.TerminalState);
            Assert.Null(tree.Recordings["rec_bg1"].TerminalStateValue);
        }

        [Fact]
        public void OnVesselRemovedFromBackground_ClearsFinalizationCache()
        {
            var tree = MakeTree((100, "rec_bg1"));
            var bgRecorder = new BackgroundRecorder(tree);
            bgRecorder.AdoptFinalizationCacheForTesting(100, "rec_bg1", new RecordingFinalizationCache
            {
                RecordingId = "rec_bg1",
                VesselPersistentId = 100u,
                Owner = FinalizationCacheOwner.BackgroundOnRails,
                Status = FinalizationCacheStatus.Fresh,
                TerminalState = TerminalState.Orbiting,
                TerminalUT = 200.0
            });

            Assert.True(bgRecorder.HasFinalizationCache(100));

            bgRecorder.OnVesselRemovedFromBackground(100);

            Assert.False(bgRecorder.HasFinalizationCache(100));
        }

        [Fact]
        public void OnVesselRemovedFromBackground_CancelsDebrisTTL_AndLogsIt()
        {
            // D5-PROMOTED-DEBRIS-TTL-NOT-CANCELLED: a booster promoted to the foreground
            // recorder kept its debris TTL, so CheckDebrisTTL later printed a TTL close
            // for a recording the background recorder no longer owned.
            var logLines = new List<string>();
            ParsekLog.SuppressLogging = false;
            ParsekLog.TestSinkForTesting = line => logLines.Add(line);

            var tree = MakeTree((100, "rec_bg1"), (200, "rec_bg2"));
            var bgRecorder = new BackgroundRecorder(tree);
            bgRecorder.InjectDebrisTTLForTesting(100u, 125.4);
            bgRecorder.InjectDebrisTTLForTesting(200u, 160.0);

            bgRecorder.OnVesselRemovedFromBackground(100);

            Assert.True(double.IsNaN(bgRecorder.GetDebrisTTLExpiryForTesting(100u)));
            Assert.Equal(160.0, bgRecorder.GetDebrisTTLExpiryForTesting(200u));
            Assert.Equal(1, bgRecorder.DebrisTTLCount);
            Assert.Contains(logLines, l =>
                l.Contains("[Parsek][INFO][BgRecorder]")
                && l.Contains("Debris TTL cancelled: pid=100 expiryUT=125.4 reason=removed-from-background"));

            // Past the removed vessel's expiry: no TTL close is reported for it.
            logLines.Clear();
            bgRecorder.CheckDebrisTTL(130.0);
            Assert.DoesNotContain(logLines, l => l.Contains("vesselPid=100"));
        }

        [Fact]
        public void OnVesselRemovedFromBackground_WithoutDebrisTTL_LogsNoCancellation()
        {
            var logLines = new List<string>();
            ParsekLog.SuppressLogging = false;
            ParsekLog.TestSinkForTesting = line => logLines.Add(line);

            var tree = MakeTree((100, "rec_bg1"));
            var bgRecorder = new BackgroundRecorder(tree);

            bgRecorder.OnVesselRemovedFromBackground(100);

            Assert.Equal(0, bgRecorder.DebrisTTLCount);
            Assert.DoesNotContain(logLines, l => l.Contains("Debris TTL cancelled"));
            Assert.Contains(logLines, l => l.Contains("Vessel removed from background: pid=100"));
        }

        [Fact]
        public void CheckDebrisTTL_EndDebrisRecording_DoesNotLogCancellation()
        {
            // EndDebrisRecording removes the TTL entry before it routes through
            // OnVesselRemovedFromBackground, so a real TTL close is not also a cancel.
            var logLines = new List<string>();
            ParsekLog.SuppressLogging = false;
            ParsekLog.TestSinkForTesting = line => logLines.Add(line);

            var tree = MakeTree((100, "rec_bg1"));
            var bgRecorder = new BackgroundRecorder(tree);
            bgRecorder.InjectDebrisTTLForTesting(100u, 120.0);

            bgRecorder.CheckDebrisTTL(130.0);

            Assert.Equal(0, bgRecorder.DebrisTTLCount);
            Assert.False(tree.BackgroundMap.ContainsKey(100u));
            Assert.DoesNotContain(logLines, l => l.Contains("Debris TTL cancelled"));
        }

        [Fact]
        public void CheckDebrisTTL_EnginesStillBurning_EmitsTerminalShutdownsAtTheEndUT()
        {
            // DEBRIS-END-LEAVES-ENGINES-LIT: a debris recording closed by its TTL while an
            // engine still burned (an SRB) kept the ghost's plume lit to the end.
            var logLines = new List<string>();
            ParsekLog.SuppressLogging = false;
            ParsekLog.VerboseOverrideForTesting = true;
            ParsekLog.TestSinkForTesting = line => logLines.Add(line);

            var tree = MakeTree((100, "rec_bg1"));
            var bgRecorder = new BackgroundRecorder(tree);
            bgRecorder.InjectLoadedStateForTesting(100u, "rec_bg1");
            bgRecorder.InjectActiveEngineKeysForTesting(100u,
                FlightRecorder.EncodeEngineKey(4242u, 0),
                FlightRecorder.EncodeEngineKey(5353u, 1));
            bgRecorder.InjectDebrisTTLForTesting(100u, 120.0);

            bgRecorder.CheckDebrisTTL(130.0);

            Recording rec = tree.Recordings["rec_bg1"];
            Assert.Contains(rec.PartEvents, e => e.eventType == PartEventType.EngineShutdown
                && e.partPersistentId == 4242u && e.ut == 130.0);
            Assert.Contains(rec.PartEvents, e => e.eventType == PartEventType.RCSStopped
                && e.partPersistentId == 5353u && e.moduleIndex == 1 && e.ut == 130.0);
            Assert.Contains(logLines, l => l.Contains("[BgRecorder]")
                && l.Contains("EndDebrisRecording: emitted 2 terminal event(s) pid=100"));
        }

        [Fact]
        public void CheckDebrisTTL_DestroyedSealedDebris_EmitsNoTerminalEvents()
        {
            var logLines = new List<string>();
            ParsekLog.SuppressLogging = false;
            ParsekLog.VerboseOverrideForTesting = true;
            ParsekLog.TestSinkForTesting = line => logLines.Add(line);

            var tree = MakeTree((100, "rec_bg1"));
            var bgRecorder = new BackgroundRecorder(tree);
            tree.Recordings["rec_bg1"].VesselDestroyed = true;
            bgRecorder.InjectLoadedStateForTesting(100u, "rec_bg1");
            bgRecorder.InjectActiveEngineKeysForTesting(100u,
                FlightRecorder.EncodeEngineKey(4242u, 0),
                FlightRecorder.EncodeEngineKey(5353u, 1));
            bgRecorder.InjectDebrisTTLForTesting(100u, 120.0);

            bgRecorder.CheckDebrisTTL(130.0);

            Assert.DoesNotContain(tree.Recordings["rec_bg1"].PartEvents,
                e => e.eventType == PartEventType.EngineShutdown);
            Assert.Contains(logLines, l => l.Contains("[BgRecorder]")
                && l.Contains("terminal events skipped pid=100 rec=rec_bg1 reason=destroyed-sealed"));
        }

        [Fact]
        public void ForgetFinalizationCache_RemovesDeferredDestructionCache()
        {
            var tree = MakeTree((100, "rec_bg1"));
            var bgRecorder = new BackgroundRecorder(tree);
            bgRecorder.AdoptFinalizationCacheForTesting(100, "rec_bg1", new RecordingFinalizationCache
            {
                RecordingId = "rec_bg1",
                VesselPersistentId = 100u,
                Owner = FinalizationCacheOwner.BackgroundOnRails,
                Status = FinalizationCacheStatus.Fresh,
                TerminalState = TerminalState.Destroyed,
                TerminalUT = 200.0
            });

            Assert.True(bgRecorder.HasFinalizationCache(100));

            bgRecorder.ForgetFinalizationCache(100);

            Assert.False(bgRecorder.HasFinalizationCache(100));
        }

        [Fact]
        public void GetFinalizationCacheForRecording_ResolvesByRecordingIdWhenPidUnknown()
        {
            var tree = MakeTree((100, "rec_bg1"));
            var bgRecorder = new BackgroundRecorder(tree);
            bgRecorder.AdoptFinalizationCacheForTesting(100, "rec_bg1", new RecordingFinalizationCache
            {
                RecordingId = "old-active",
                VesselPersistentId = 999u,
                Owner = FinalizationCacheOwner.ActiveRecorder,
                Status = FinalizationCacheStatus.Fresh,
                TerminalState = TerminalState.Orbiting,
                TerminalUT = 250.0
            });

            var recording = new Recording
            {
                RecordingId = "rec_bg1",
                VesselPersistentId = 0
            };

            RecordingFinalizationCache stored =
                bgRecorder.GetFinalizationCacheForTesting(100);
            RecordingFinalizationCache cache =
                bgRecorder.GetFinalizationCacheForRecording(recording);

            Assert.NotNull(cache);
            Assert.NotSame(stored, cache);
            Assert.Equal("rec_bg1", cache.RecordingId);
            Assert.Equal(100u, cache.VesselPersistentId);
            Assert.Equal(TerminalState.Orbiting, cache.TerminalState);

            cache.RecordingId = "mutated-returned-copy";
            Assert.Equal("rec_bg1", stored.RecordingId);
        }

        [Fact]
        public void FinalizeAllForCommit_MissingLoadedVessel_KeepsCacheApplicableFromLastSample()
        {
            var tree = MakeTree((100, "rec_bg1"));
            var bgRecorder = new BackgroundRecorder(tree);
            bgRecorder.InjectLoadedStateWithEnvironmentForTesting(
                100,
                "rec_bg1",
                SegmentEnvironment.Atmospheric,
                ut: 100.0,
                initialPoint: new TrajectoryPoint
                {
                    ut = 100.0,
                    altitude = 5000.0,
                    bodyName = "Kerbin"
                });
            var cache = new RecordingFinalizationCache
            {
                RecordingId = "rec_bg1",
                VesselPersistentId = 100u,
                Owner = FinalizationCacheOwner.BackgroundLoaded,
                Status = FinalizationCacheStatus.Fresh,
                TerminalState = TerminalState.Destroyed,
                TerminalUT = 180.0,
                TailStartsAtUT = 100.0
            };
            cache.PredictedSegments.Add(new OrbitSegment
            {
                bodyName = "Kerbin",
                startUT = 100.0,
                endUT = 180.0,
                semiMajorAxis = 700000.0,
                isPredicted = true
            });
            bgRecorder.AdoptFinalizationCacheForTesting(100, "rec_bg1", cache);

            bgRecorder.FinalizeAllForCommit(commitUT: 200.0);

            Recording rec = tree.Recordings["rec_bg1"];
            Assert.Single(rec.TrackSections);
            Assert.Equal(100.0, rec.TrackSections[0].endUT);
            RecordingFinalizationCache resolved =
                bgRecorder.GetFinalizationCacheForRecording(rec);

            bool applied = RecordingFinalizationCacheApplier.TryApply(
                rec,
                resolved,
                new RecordingFinalizationCacheApplyOptions
                {
                    ConsumerPath = "test_missing_loaded_commit",
                    AllowStale = true
                },
                out RecordingFinalizationCacheApplyResult result);

            Assert.True(applied, result.Status.ToString());
            Assert.Equal(180.0, rec.ExplicitEndUT);
            Assert.Equal(TerminalState.Destroyed, rec.TerminalStateValue);
            Assert.True(rec.OrbitSegments.Exists(s => s.isPredicted && s.endUT == 180.0));
        }

        [Fact]
        public void ScopeFinalizationCacheToBackgroundEnd_DestroyedAfterEnd_KeepsPredictedImpactUT()
        {
            // Owner rulings Q1a / Q1b: a fall Parsek stopped watching (debris time limit,
            // unload, parent close, stock deletion in the air) keeps falling to where it hits.
            // The old contract cut the terminal to the close time (GS-7: a 20 ms tail).
            RecordingFinalizationCache cache = MakeFinalizationCache(
                "rec_bg1",
                100u,
                TerminalState.Destroyed,
                terminalUT: 180.0,
                Segment(100.0, 180.0));

            RecordingFinalizationCache scoped =
                BackgroundRecorder.ScopeFinalizationCacheToBackgroundEndForTesting(
                    cache,
                    endUT: 130.0);

            Assert.Equal(180.0, scoped.TerminalUT);
            Assert.Equal(100.0, scoped.TailStartsAtUT);
            Assert.Equal(180.0, cache.TerminalUT);
            Assert.Single(scoped.PredictedSegments);
            Assert.Equal(180.0, scoped.PredictedSegments[0].endUT);
            Assert.Single(cache.PredictedSegments);
            Assert.NotSame(cache.PredictedSegments, scoped.PredictedSegments);
        }

        [Theory]
        [InlineData(TerminalState.Landed)]
        [InlineData(TerminalState.Splashed)]
        public void ScopeFinalizationCacheToBackgroundEnd_TouchdownAfterEnd_KeepsPredictedUT(
            TerminalState terminal)
        {
            RecordingFinalizationCache cache = MakeFinalizationCache(
                "rec_bg1", 100u, terminal, terminalUT: 180.0, Segment(100.0, 180.0));

            RecordingFinalizationCache scoped =
                BackgroundRecorder.ScopeFinalizationCacheToBackgroundEndForTesting(cache, endUT: 130.0);

            Assert.Equal(180.0, scoped.TerminalUT);
            Assert.Equal(terminal, scoped.TerminalState);
        }

        [Theory]
        [InlineData(TerminalState.Orbiting, 180.0)]
        [InlineData(TerminalState.Orbiting, 120.0)]
        [InlineData(TerminalState.SubOrbital, 180.0)]
        public void ScopeFinalizationCacheToBackgroundEnd_ObservedEndings_EndAtCloseTime(
            TerminalState terminal, double terminalUT)
        {
            RecordingFinalizationCache cache = MakeFinalizationCache(
                "rec_bg1", 100u, terminal, terminalUT: terminalUT);

            RecordingFinalizationCache scoped =
                BackgroundRecorder.ScopeFinalizationCacheToBackgroundEndForTesting(cache, endUT: 130.0);

            Assert.Equal(130.0, scoped.TerminalUT);
        }

        [Fact]
        public void ScopeFinalizationCacheToBackgroundEnd_DestroyedBeforeEnd_KeepsEarlierUT()
        {
            RecordingFinalizationCache cache = MakeFinalizationCache(
                "rec_bg1", 100u, TerminalState.Destroyed, terminalUT: 120.0, Segment(100.0, 120.0));

            RecordingFinalizationCache scoped =
                BackgroundRecorder.ScopeFinalizationCacheToBackgroundEndForTesting(cache, endUT: 130.0);

            Assert.Equal(120.0, scoped.TerminalUT);
        }

        [Theory]
        [InlineData(TerminalState.Destroyed)]
        [InlineData(TerminalState.Landed)]
        public void ScopeFinalizationCacheToBackgroundEnd_NoRetain_PullsFutureEndingBackToClose(
            TerminalState terminal)
        {
            // The switch-close stamp: the vessel goes on in the continuation segment, so a
            // predicted tail past the switch would overlap it.
            RecordingFinalizationCache cache = MakeFinalizationCache(
                "rec_bg1", 100u, terminal, terminalUT: 180.0, Segment(100.0, 180.0));

            RecordingFinalizationCache scoped =
                BackgroundRecorder.ScopeFinalizationCacheToBackgroundEndForTesting(
                    cache, endUT: 130.0, retainPredictedTailPastEnd: false);

            Assert.Equal(130.0, scoped.TerminalUT);
        }

        private static RecordingFinalizationCache MakeFinalConicEscapeCache(TerminalState terminal)
        {
            // Q8: an escape tail followed to its final orbit. Kerbin hyperbola to the SOI exit
            // at 150, then the Sun conic the extrapolator ends on (terminal UT = entry + settle).
            OrbitSegment kerbin = Segment(100.0, 150.0);
            OrbitSegment sun = Segment(150.0, 180.0);
            sun.bodyName = "Sun";
            sun.semiMajorAxis = 14000000000.0;
            RecordingFinalizationCache cache = MakeFinalizationCache(
                "rec_bg1", 100u, terminal, terminalUT: 180.0, kerbin, sun);
            cache.TerminalBodyName = "Sun";
            cache.TerminalOrbit = RecordingFinalizationTerminalOrbit.FromSegment(sun);
            return cache;
        }

        [Theory]
        [InlineData(TerminalState.Orbiting)]
        [InlineData(TerminalState.SubOrbital)]
        public void ScopeFinalizationCacheToBackgroundEnd_FinalConicPastEnd_KeepsPredictedEnding(
            TerminalState terminal)
        {
            RecordingFinalizationCache scoped =
                BackgroundRecorder.ScopeFinalizationCacheToBackgroundEndForTesting(
                    MakeFinalConicEscapeCache(terminal), endUT: 130.0);

            Assert.Equal(180.0, scoped.TerminalUT);
            Assert.True(scoped.TerminalOrbit.HasValue);
            Assert.Equal("Sun", scoped.TerminalOrbit.Value.bodyName);
        }

        [Fact]
        public void ScopeFinalizationCacheToBackgroundEnd_FinalConicPulledBack_DropsTheFarTerminalOrbit()
        {
            RecordingFinalizationCache scoped =
                BackgroundRecorder.ScopeFinalizationCacheToBackgroundEndForTesting(
                    MakeFinalConicEscapeCache(TerminalState.Orbiting),
                    endUT: 130.0,
                    retainPredictedTailPastEnd: false);

            Assert.Equal(130.0, scoped.TerminalUT);
            Assert.False(scoped.TerminalOrbit.HasValue);
        }

        [Fact]
        public void TryApplyFinalizationCacheForBackgroundEnd_FinalConicPastEnd_EndsOnTheSunOrbit()
        {
            var tree = MakeTree((100, "rec_bg1"));
            var bgRecorder = new BackgroundRecorder(tree);
            Recording rec = tree.Recordings["rec_bg1"];
            rec.Points.Add(new TrajectoryPoint { ut = 100.0, bodyName = "Kerbin", altitude = 90000.0 });
            bgRecorder.AdoptFinalizationCacheForTesting(
                100, "rec_bg1", MakeFinalConicEscapeCache(TerminalState.Orbiting));

            bool applied = bgRecorder.TryApplyFinalizationCacheForBackgroundEnd(
                rec,
                100u,
                endUT: 130.0,
                consumerPath: "unit-ttl-end",
                allowStale: true,
                requireDestroyedTerminal: false,
                confirmedDestroyed: false,
                out RecordingFinalizationCacheApplyResult result);

            Assert.True(applied, result.Status.ToString());
            Assert.Equal(TerminalState.Orbiting, rec.TerminalStateValue);
            Assert.Equal(180.0, rec.ExplicitEndUT);
            Assert.Equal("Sun", rec.OrbitSegments[rec.OrbitSegments.Count - 1].bodyName);
            Assert.Equal("Sun", rec.TerminalOrbitBody);
        }

        [Fact]
        public void TryApplyFinalizationCacheForBackgroundEnd_FinalConicPulledBack_TerminalOrbitMatchesLastSegment()
        {
            var tree = MakeTree((100, "rec_bg1"));
            var bgRecorder = new BackgroundRecorder(tree);
            Recording rec = tree.Recordings["rec_bg1"];
            rec.Points.Add(new TrajectoryPoint { ut = 100.0, bodyName = "Kerbin", altitude = 90000.0 });
            RecordingFinalizationCache scoped =
                BackgroundRecorder.ScopeFinalizationCacheToBackgroundEndForTesting(
                    MakeFinalConicEscapeCache(TerminalState.Orbiting),
                    endUT: 130.0,
                    retainPredictedTailPastEnd: false);

            bool applied = RecordingFinalizationCacheApplier.TryApply(
                rec,
                scoped,
                new RecordingFinalizationCacheApplyOptions { ConsumerPath = "unit-switch-close", AllowStale = true },
                out RecordingFinalizationCacheApplyResult result);

            Assert.True(applied, result.Status.ToString());
            Assert.Equal(130.0, rec.ExplicitEndUT);
            Assert.Equal(
                rec.OrbitSegments[rec.OrbitSegments.Count - 1].bodyName,
                rec.TerminalOrbitBody);
        }

        [Fact]
        public void TryApplyFinalizationCacheForBackgroundEnd_DestroyedFallPastEnd_AppendsTheWholeTail()
        {
            var logLines = new List<string>();
            ParsekLog.SuppressLogging = false;
            ParsekLog.VerboseOverrideForTesting = true;
            ParsekLog.TestSinkForTesting = line => logLines.Add(line);

            var tree = MakeTree((100, "rec_bg1"));
            var bgRecorder = new BackgroundRecorder(tree);
            Recording rec = tree.Recordings["rec_bg1"];
            rec.Points.Add(new TrajectoryPoint { ut = 100.0, bodyName = "Kerbin", altitude = 5000.0 });
            bgRecorder.AdoptFinalizationCacheForTesting(
                100,
                "rec_bg1",
                MakeFinalizationCache("rec_bg1", 100u, TerminalState.Destroyed, terminalUT: 180.0,
                    Segment(100.0, 180.0)));

            bool applied = bgRecorder.TryApplyFinalizationCacheForBackgroundEnd(
                rec,
                100u,
                endUT: 130.0,
                consumerPath: "unit-ttl-end",
                allowStale: true,
                requireDestroyedTerminal: false,
                confirmedDestroyed: false,
                out RecordingFinalizationCacheApplyResult result);

            Assert.True(applied, result.Status.ToString());
            Assert.Equal(TerminalState.Destroyed, rec.TerminalStateValue);
            Assert.Equal(180.0, rec.ExplicitEndUT);
            Assert.Single(rec.OrbitSegments);
            Assert.True(rec.OrbitSegments[0].isPredicted);
            Assert.Equal(180.0, rec.OrbitSegments[0].endUT);
            Assert.Contains(logLines, l => l.Contains("[FinalizerCache]")
                && l.Contains("Background end scope")
                && l.Contains("decision=kept-predicted-ending-past-end")
                && l.Contains("scopedTerminalUT=180.000")
                && l.Contains("endUT=130.000"));
        }

        [Fact]
        public void EndDebrisRecording_TimeLimitWithPredictedFall_KeepsTheTailPastTheEnd()
        {
            // GS-7 (2026-11-15): a debris recording that hit its 60 s time limit was cut to
            // terminalUT=endUT. The applied tail must win over the ExplicitEndUT the close
            // stamps before the apply.
            var tree = MakeTree((100, "rec_bg1"));
            var bgRecorder = new BackgroundRecorder(tree);
            Recording rec = tree.Recordings["rec_bg1"];
            rec.ExplicitEndUT = double.NaN;
            rec.Points.Add(new TrajectoryPoint { ut = 100.0, bodyName = "Kerbin", altitude = 8000.0 });
            rec.Points.Add(new TrajectoryPoint { ut = 112.5, bodyName = "Kerbin", altitude = 6000.0 });
            bgRecorder.AdoptFinalizationCacheForTesting(
                100,
                "rec_bg1",
                MakeFinalizationCache("rec_bg1", 100u, TerminalState.Destroyed, terminalUT: 175.0,
                    Segment(112.5, 175.0)));

            Assert.True(bgRecorder.EndDebrisRecordingForLifetime(100u, 112.5, 112.54, "unit-ttl"));

            Assert.False(tree.BackgroundMap.ContainsKey(100u));
            Assert.Equal(TerminalState.Destroyed, rec.TerminalStateValue);
            Assert.Equal(175.0, rec.ExplicitEndUT);
            OrbitSegment tail = rec.OrbitSegments.Single(s => s.isPredicted);
            Assert.Equal(112.5, tail.startUT);
            Assert.Equal(175.0, tail.endUT);
        }

        [Fact]
        public void ClearEagerDestroyStampAfterFalseDestroy_ClearsTheRefreshStampAndItsCache()
        {
            var logLines = new List<string>();
            ParsekLog.SuppressLogging = false;
            ParsekLog.TestSinkForTesting = line => logLines.Add(line);

            var tree = MakeTree((100, "rec_bg1"));
            var bgRecorder = new BackgroundRecorder(tree);
            Recording rec = tree.Recordings["rec_bg1"];
            RecordingFinalizationCache destroyCache =
                MakeFinalizationCache("rec_bg1", 100u, TerminalState.Destroyed, terminalUT: 150.0);
            destroyCache.RefreshReason = RecordingFinalizationCacheProducer.BackgroundDestroyRefreshReason;
            bgRecorder.AdoptFinalizationCacheForTesting(100, "rec_bg1", destroyCache);
            rec.StampTerminalState(TerminalState.Destroyed, "unit-eager");
            bgRecorder.NoteEagerDestroyStampForTesting(100u, rec, hadTerminalBeforeRefresh: false);

            Assert.True(bgRecorder.ClearEagerDestroyStampAfterFalseDestroy(100u, "rec_bg1"));

            Assert.Null(rec.TerminalStateValue);
            Assert.Equal(200.0, rec.ExplicitEndUT);
            Assert.False(bgRecorder.HasFinalizationCache(100u));
            Assert.Contains(logLines, l => l.Contains("[BgRecorder]")
                && l.Contains("False destroy: cleared the eager Destroyed stamp")
                && l.Contains("pid=100 rec=rec_bg1")
                && l.Contains("droppedDestroyRefreshCache=True"));

            // One-shot: the note is consumed.
            rec.StampTerminalState(TerminalState.Destroyed, "unit-other");
            Assert.False(bgRecorder.ClearEagerDestroyStampAfterFalseDestroy(100u, "rec_bg1"));
            Assert.Equal(TerminalState.Destroyed, rec.TerminalStateValue);
        }

        [Fact]
        public void ClearEagerDestroyStampAfterFalseDestroy_LeavesAStampTheRefreshDidNotWrite()
        {
            var tree = MakeTree((100, "rec_bg1"));
            var bgRecorder = new BackgroundRecorder(tree);
            Recording rec = tree.Recordings["rec_bg1"];
            rec.StampTerminalState(TerminalState.Destroyed, "unit-prior");
            // The terminal was already set before the destroy refresh: not an eager stamp.
            bgRecorder.NoteEagerDestroyStampForTesting(100u, rec, hadTerminalBeforeRefresh: true);

            Assert.False(bgRecorder.ClearEagerDestroyStampAfterFalseDestroy(100u, "rec_bg1"));
            Assert.Equal(TerminalState.Destroyed, rec.TerminalStateValue);
        }

        [Theory]
        [InlineData(true, "rec_a", "rec_a", TerminalState.Destroyed, true)]
        [InlineData(false, null, "rec_a", TerminalState.Destroyed, false)]
        [InlineData(true, "rec_b", "rec_a", TerminalState.Destroyed, false)]
        [InlineData(true, "rec_a", "rec_a", TerminalState.Landed, false)]
        [InlineData(true, "rec_a", "rec_a", null, false)]
        public void ShouldClearEagerDestroyStampAfterFalseDestroy_Table(
            bool stamped, string stampedId, string recId, TerminalState? terminal, bool expected)
        {
            Assert.Equal(expected, BackgroundRecorder.ShouldClearEagerDestroyStampAfterFalseDestroy(
                stamped, stampedId, recId, terminal));
        }

        [Theory]
        [InlineData(false, TerminalState.Destroyed, true)]
        [InlineData(true, TerminalState.Destroyed, false)]
        [InlineData(false, TerminalState.Landed, false)]
        [InlineData(false, null, false)]
        public void ShouldTrackEagerDestroyStamp_Table(bool hadTerminal, TerminalState? after, bool expected)
        {
            Assert.Equal(expected, BackgroundRecorder.ShouldTrackEagerDestroyStamp(hadTerminal, after));
        }

        [Fact]
        public void MarkConfirmedDestroyedAfterCacheApply_SetsTheFlagOnlyForAnAppliedDestroyed()
        {
            var applied = new Recording { RecordingId = "a" };
            applied.StampTerminalState(TerminalState.Destroyed, "unit");
            Assert.True(ParsekFlight.MarkConfirmedDestroyedAfterCacheApply(true, applied));
            Assert.True(applied.VesselDestroyed);

            var notApplied = new Recording { RecordingId = "b" };
            notApplied.StampTerminalState(TerminalState.Destroyed, "unit");
            Assert.False(ParsekFlight.MarkConfirmedDestroyedAfterCacheApply(false, notApplied));
            Assert.False(notApplied.VesselDestroyed);

            var landed = new Recording { RecordingId = "c" };
            landed.StampTerminalState(TerminalState.Landed, "unit");
            Assert.False(ParsekFlight.MarkConfirmedDestroyedAfterCacheApply(true, landed));
            Assert.False(landed.VesselDestroyed);
        }

        [Fact]
        public void TryApplyFinalizationCacheForBackgroundEnd_NoRetain_EndsAtCloseWithNoTail()
        {
            var tree = MakeTree((100, "rec_bg1"));
            var bgRecorder = new BackgroundRecorder(tree);
            Recording rec = tree.Recordings["rec_bg1"];
            rec.Points.Add(new TrajectoryPoint { ut = 130.0, bodyName = "Kerbin", altitude = 5000.0 });
            bgRecorder.AdoptFinalizationCacheForTesting(
                100,
                "rec_bg1",
                MakeFinalizationCache("rec_bg1", 100u, TerminalState.Landed, terminalUT: 180.0,
                    Segment(100.0, 180.0)));

            bool applied = bgRecorder.TryApplyFinalizationCacheForBackgroundEnd(
                rec,
                100u,
                endUT: 130.0,
                consumerPath: "unit-switch-close",
                allowStale: true,
                requireDestroyedTerminal: false,
                confirmedDestroyed: false,
                retainPredictedTailPastEnd: false,
                out RecordingFinalizationCacheApplyResult result);

            Assert.True(applied, result.Status.ToString());
            Assert.Equal(130.0, rec.ExplicitEndUT);
            Assert.Empty(rec.OrbitSegments);
        }

        [Fact]
        public void PeekFinalizationCacheTerminal_ReportsThePredictedDestroyedTheClampWouldHide()
        {
            // PR #1427 review F1, the fact the veto exists for: the scoping clamp
            // pulls a PREDICTED Destroyed back to the end UT, so nothing
            // downstream of the apply can tell it apart from a real one. The peek
            // reports that verdict BEFORE it lands, which is the only place the
            // caller can still refuse it.
            RecordingFinalizationCache cache = MakeFinalizationCache(
                "rec_bg1",
                100u,
                TerminalState.Destroyed,
                terminalUT: 180.0,
                Segment(100.0, 180.0));

            TerminalState? peeked =
                BackgroundRecorder.PeekFinalizationCacheTerminalForBackgroundEnd(
                    cache, endUT: 130.0);

            Assert.Equal(TerminalState.Destroyed, peeked);
            // The peek mutates nothing.
            Assert.Equal(180.0, cache.TerminalUT);
            Assert.Equal(TerminalState.Destroyed, cache.TerminalState);
        }

        [Fact]
        public void PeekFinalizationCacheTerminal_NullCache_ReturnsNull()
        {
            Assert.Null(BackgroundRecorder.PeekFinalizationCacheTerminalForBackgroundEnd(
                null, endUT: 130.0));
        }

        [Fact]
        public void TryPeekFinalizationCacheTerminal_ResolvesTheSameCacheTheApplyWould()
        {
            var tree = MakeTree((100, "rec_bg1"));
            var bgRecorder = new BackgroundRecorder(tree);
            Recording rec = tree.Recordings["rec_bg1"];
            bgRecorder.AdoptFinalizationCacheForTesting(
                100,
                "rec_bg1",
                MakeFinalizationCache("rec_bg1", 100u, TerminalState.Orbiting, terminalUT: 120.0));

            Assert.True(bgRecorder.TryPeekFinalizationCacheTerminalForBackgroundEnd(
                rec, 100u, endUT: 130.0, out TerminalState? terminal));
            Assert.Equal(TerminalState.Orbiting, terminal);

            // Still unapplied — the peek is read-only.
            Assert.Null(rec.TerminalStateValue);
        }

        [Fact]
        public void TryPeekFinalizationCacheTerminal_NoCache_ReturnsFalse()
        {
            var tree = MakeTree((100, "rec_bg1"));
            var bgRecorder = new BackgroundRecorder(tree);

            Assert.False(bgRecorder.TryPeekFinalizationCacheTerminalForBackgroundEnd(
                tree.Recordings["rec_bg1"], 100u, endUT: 130.0, out TerminalState? terminal));
            Assert.Null(terminal);

            Assert.False(bgRecorder.TryPeekFinalizationCacheTerminalForBackgroundEnd(
                null, 100u, endUT: 130.0, out TerminalState? nullRecTerminal));
            Assert.Null(nullRecTerminal);
        }

        [Fact]
        public void TryApplyFinalizationCacheForBackgroundEnd_RejectsNonDestroyedCacheForConfirmedDestroy()
        {
            var tree = MakeTree((100, "rec_bg1"));
            var bgRecorder = new BackgroundRecorder(tree);
            Recording rec = tree.Recordings["rec_bg1"];
            rec.Points.Add(new TrajectoryPoint { ut = 100.0, bodyName = "Kerbin" });
            bgRecorder.AdoptFinalizationCacheForTesting(
                100,
                "rec_bg1",
                MakeFinalizationCache("rec_bg1", 100u, TerminalState.Orbiting, terminalUT: 120.0));

            bool applied = bgRecorder.TryApplyFinalizationCacheForBackgroundEnd(
                rec,
                100u,
                endUT: 130.0,
                consumerPath: "unit-confirmed-destroy",
                allowStale: true,
                requireDestroyedTerminal: true,
                confirmedDestroyed: true,
                out RecordingFinalizationCacheApplyResult result);

            Assert.False(applied);
            Assert.Null(rec.TerminalStateValue);
            Assert.Equal(200.0, rec.ExplicitEndUT);
        }

        [Fact]
        public void TryApplyFinalizationCacheForBackgroundEnd_ConfirmedDestroyed_ClampsRetrogradeDestroyedTerminal()
        {
            var logLines = new List<string>();
            ParsekLog.SuppressLogging = false;
            ParsekLog.TestSinkForTesting = line => logLines.Add(line);

            var tree = MakeTree((100, "rec_bg1"));
            var bgRecorder = new BackgroundRecorder(tree);
            Recording rec = tree.Recordings["rec_bg1"];
            rec.Points.Add(new TrajectoryPoint
            {
                ut = 348.57190452577487,
                bodyName = "Kerbin",
                altitude = 240.0
            });
            RecordingFinalizationCache cache = MakeFinalizationCache(
                "rec_bg1",
                100u,
                TerminalState.Destroyed,
                terminalUT: 348.53190452577485);
            cache.Status = FinalizationCacheStatus.Stale;

            bool applied = bgRecorder.TryApplyFinalizationCacheForBackgroundEnd(
                rec,
                cache,
                100u,
                endUT: 348.57190452577487,
                consumerPath: "DeferredDestructionCheck",
                allowStale: true,
                requireDestroyedTerminal: true,
                confirmedDestroyed: true,
                out RecordingFinalizationCacheApplyResult result);

            Assert.True(applied, result.Status.ToString());
            Assert.Equal(RecordingFinalizationCacheApplyStatus.Applied, result.Status);
            Assert.Equal(TerminalState.Destroyed, rec.TerminalStateValue);
            Assert.Equal(348.57190452577487, rec.ExplicitEndUT);
            Assert.Equal(348.57190452577487, result.TerminalUT);
            Assert.DoesNotContain(logLines, line => line.Contains("RejectedTerminalBeforeLastSample"));
            Assert.Contains(logLines, line =>
                line.Contains("[Parsek][INFO][FinalizerCache]")
                && line.Contains("Background terminal clamped")
                && line.Contains("consumer=DeferredDestructionCheck")
                && line.Contains("oldTerminalUT=348.532")
                && line.Contains("newTerminalUT=348.572"));
        }

        [Fact]
        public void TryApplyFinalizationCacheForBackgroundEnd_UnconfirmedDestroy_DoesNotClampRetrogradeDestroyedTerminal()
        {
            var logLines = new List<string>();
            ParsekLog.SuppressLogging = false;
            ParsekLog.TestSinkForTesting = line => logLines.Add(line);

            var tree = MakeTree((100, "rec_bg1"));
            var bgRecorder = new BackgroundRecorder(tree);
            Recording rec = tree.Recordings["rec_bg1"];
            rec.Points.Add(new TrajectoryPoint
            {
                ut = 348.57190452577487,
                bodyName = "Kerbin",
                altitude = 240.0
            });
            RecordingFinalizationCache cache = MakeFinalizationCache(
                "rec_bg1",
                100u,
                TerminalState.Destroyed,
                terminalUT: 348.53190452577485);
            cache.Status = FinalizationCacheStatus.Stale;

            bool applied = bgRecorder.TryApplyFinalizationCacheForBackgroundEnd(
                rec,
                cache,
                100u,
                endUT: 348.57190452577487,
                consumerPath: "EndDebrisRecording",
                allowStale: true,
                requireDestroyedTerminal: false,
                confirmedDestroyed: false,
                out RecordingFinalizationCacheApplyResult result);

            Assert.False(applied);
            Assert.Equal(
                RecordingFinalizationCacheApplyStatus.RejectedTerminalBeforeLastSample,
                result.Status);
            Assert.False(rec.TerminalStateValue.HasValue);
            Assert.Equal(200.0, rec.ExplicitEndUT);
            Assert.Contains(logLines, line =>
                line.Contains("[Parsek][VERBOSE][FinalizerCache]")
                && line.Contains("Background terminal clamp skipped")
                && line.Contains("reason=not-confirmed-destroyed")
                && line.Contains("consumer=EndDebrisRecording"));
        }

        [Fact]
        public void TryApplyFinalizationCacheForBackgroundEnd_ConfirmedDestroyed_DoesNotClampPastEndUT()
        {
            var tree = MakeTree((100, "rec_bg1"));
            var bgRecorder = new BackgroundRecorder(tree);
            Recording rec = tree.Recordings["rec_bg1"];
            rec.Points.Add(new TrajectoryPoint
            {
                ut = 110.0,
                bodyName = "Kerbin",
                altitude = 240.0
            });
            RecordingFinalizationCache cache = MakeFinalizationCache(
                "rec_bg1",
                100u,
                TerminalState.Destroyed,
                terminalUT: 100.0);
            cache.Status = FinalizationCacheStatus.Stale;

            bool applied = bgRecorder.TryApplyFinalizationCacheForBackgroundEnd(
                rec,
                cache,
                100u,
                endUT: 105.0,
                consumerPath: "DeferredDestructionCheck",
                allowStale: true,
                requireDestroyedTerminal: true,
                confirmedDestroyed: true,
                out RecordingFinalizationCacheApplyResult result);

            Assert.False(applied);
            Assert.Equal(
                RecordingFinalizationCacheApplyStatus.RejectedTerminalBeforeLastSample,
                result.Status);
            Assert.False(rec.TerminalStateValue.HasValue);
            Assert.Equal(200.0, rec.ExplicitEndUT);
        }

        // KSP-SETTINGS-AUDIT S5: a background member stock dropped from the save (vessel
        // budget / KSC declutter) has no vessel when the recorder is rebuilt from the
        // restored tree. The load check names it once and does not seal it.
        [Fact]
        public void FindMissingBackgroundMembers_SelectsOnlyLiveRecordingsWithoutAVessel()
        {
            var tree = MakeTree((300, "rec_c"), (100, "rec_a"), (200, "rec_b"), (400, "rec_d"));
            tree.Recordings["rec_a"].IsDebris = true;
            tree.Recordings["rec_d"].VesselDestroyed = true;
            tree.BackgroundMap[500] = "rec_absent"; // map drift, owned by the drift check
            var live = new HashSet<uint> { 200 };

            var missing = BackgroundRecorder.FindMissingBackgroundMembers(tree, live.Contains);

            Assert.Equal(new uint[] { 100, 300 }, missing.Select(m => m.VesselPid).ToArray());
            Assert.True(missing[0].IsDebris);
            Assert.Equal("rec_a", missing[0].RecordingId);
            Assert.False(missing[1].IsDebris);
        }

        private static Recording OrbitalDebris(string recId, uint pid)
        {
            var rec = new Recording
            {
                RecordingId = recId,
                VesselName = "Orbital Debris",
                VesselPersistentId = pid,
                IsDebris = true,
                ExplicitEndUT = 1300.0
            };
            rec.Points.Add(new TrajectoryPoint { ut = 1000.0, altitude = 90000.0, bodyName = "Kerbin" });
            rec.OrbitSegments.Add(new OrbitSegment
            {
                startUT = 1010.0,
                endUT = 1290.0,
                bodyName = "Kerbin",
                semiMajorAxis = 700000.0,
                eccentricity = 0.01,
                inclination = 1.0
            });
            return rec;
        }

        private static Recording LandedDebris(string recId, uint pid, SurfaceSituation situation)
        {
            var rec = new Recording
            {
                RecordingId = recId,
                VesselName = "Landed Debris",
                VesselPersistentId = pid,
                IsDebris = true,
                ExplicitEndUT = 1250.0
            };
            rec.Points.Add(new TrajectoryPoint { ut = 1100.0, altitude = 2000.0, bodyName = "Kerbin" });
            rec.Points.Add(new TrajectoryPoint { ut = 1200.0, altitude = 1500.0, bodyName = "Kerbin" });
            rec.SurfacePos = new SurfacePosition
            {
                body = "Kerbin",
                latitude = -0.1,
                longitude = -74.5,
                altitude = 1500.0,
                situation = situation
            };
            return rec;
        }

        [Fact]
        public void DecideMissingMemberClose_OrbitalDebris_OrbitingAtLastKnownUT()
        {
            ParsekFlight.TerminalInferenceBodyRadiusResolverForTesting =
                name => name == "Kerbin" ? 600000.0 : (double?)null;
            try
            {
                var plan = BackgroundRecorder.DecideMissingMemberClose(OrbitalDebris("rec_o", 100));

                Assert.Equal(BackgroundRecorder.MissingMemberCloseOutcome.ClosedAtLastKnownUT, plan.Outcome);
                Assert.Equal(TerminalState.Orbiting, plan.Terminal);
                Assert.Equal(1300.0, plan.EndUT);
                Assert.Equal("last-orbit-segment", plan.Evidence);
            }
            finally
            {
                ParsekFlight.TerminalInferenceBodyRadiusResolverForTesting = null;
            }
        }

        [Fact]
        public void DecideMissingMemberClose_OrbitOnlyNoPoints_StillOrbiting()
        {
            // The scene-exit inference returns SubOrbital for an empty Points list before it
            // looks at orbit segments; a restored on-rails debris is often orbit-only.
            ParsekFlight.TerminalInferenceBodyRadiusResolverForTesting =
                name => name == "Kerbin" ? 600000.0 : (double?)null;
            try
            {
                var rec = OrbitalDebris("rec_o", 100);
                rec.Points.Clear();

                var plan = BackgroundRecorder.DecideMissingMemberClose(rec);

                Assert.Equal(TerminalState.Orbiting, plan.Terminal);
            }
            finally
            {
                ParsekFlight.TerminalInferenceBodyRadiusResolverForTesting = null;
            }
        }

        [Fact]
        public void DecideMissingMemberClose_UnstableLastOrbit_SubOrbitalNeverDestroyed()
        {
            ParsekFlight.TerminalInferenceBodyRadiusResolverForTesting =
                name => name == "Kerbin" ? 600000.0 : (double?)null;
            try
            {
                var rec = OrbitalDebris("rec_o", 100);
                var seg = rec.OrbitSegments[0];
                seg.semiMajorAxis = 400000.0; // periapsis inside the body
                rec.OrbitSegments[0] = seg;

                var plan = BackgroundRecorder.DecideMissingMemberClose(rec);

                Assert.Equal(TerminalState.SubOrbital, plan.Terminal);
                Assert.Equal("last-orbit-segment-unstable", plan.Evidence);
            }
            finally
            {
                ParsekFlight.TerminalInferenceBodyRadiusResolverForTesting = null;
            }
        }

        [Theory]
        [InlineData(SurfaceSituation.Landed, TerminalState.Landed)]
        [InlineData(SurfaceSituation.Splashed, TerminalState.Splashed)]
        public void DecideMissingMemberClose_SurfaceDebris_TakesTheSurfaceSituation(
            SurfaceSituation situation, TerminalState expected)
        {
            // Last point is 1500 m ASL (a highland landing), which the altitude rule alone
            // reads as in flight; the on-rails surface capture settles it.
            var plan = BackgroundRecorder.DecideMissingMemberClose(
                LandedDebris("rec_l", 200, situation));

            Assert.Equal(BackgroundRecorder.MissingMemberCloseOutcome.ClosedAtLastKnownUT, plan.Outcome);
            Assert.Equal(expected, plan.Terminal);
            Assert.Equal(1250.0, plan.EndUT);
        }

        [Fact]
        public void DecideMissingMemberClose_AlreadyRecovered_LeftToTheRecoveryPath()
        {
            // A KSC declutter autoclean fires onVesselRecovered, and the pending-tree terminal
            // update stamps Recovered and the recovery UT; the load check must not re-stamp it.
            var rec = LandedDebris("rec_r", 300, SurfaceSituation.Landed);
            rec.TerminalStateValue = TerminalState.Recovered;
            rec.ExplicitEndUT = 1400.0;

            var plan = BackgroundRecorder.DecideMissingMemberClose(rec);

            Assert.Equal(BackgroundRecorder.MissingMemberCloseOutcome.LeftToTerminalEvent, plan.Outcome);
            Assert.Equal(TerminalState.Recovered, plan.Terminal);
            Assert.Equal(1400.0, plan.EndUT);
        }

        [Fact]
        public void FindMissingBackgroundMembers_SpawnedPidAlive_NotMissing()
        {
            var tree = MakeTree((100, "rec_a"));
            tree.Recordings["rec_a"].SpawnedVesselPersistentId = 9001;
            var live = new HashSet<uint> { 9001 };

            Assert.Empty(BackgroundRecorder.FindMissingBackgroundMembers(tree, live.Contains));
        }

        [Fact]
        public void CloseMissingBackgroundMembersAtLoad_ClosesEachAndLogsOneSummary()
        {
            var logLines = new List<string>();
            ParsekLog.SuppressLogging = false;
            ParsekLog.TestSinkForTesting = line => logLines.Add(line);
            ParsekFlight.TerminalInferenceBodyRadiusResolverForTesting =
                name => name == "Kerbin" ? 600000.0 : (double?)null;
            try
            {
                var tree = MakeTree((200, "rec_b"));
                tree.Recordings["rec_o"] = OrbitalDebris("rec_o", 100);
                tree.BackgroundMap[100] = "rec_o";
                tree.Recordings["rec_l"] = LandedDebris("rec_l", 300, SurfaceSituation.Landed);
                tree.BackgroundMap[300] = "rec_l";
                var recovered = LandedDebris("rec_r", 400, SurfaceSituation.Landed);
                recovered.TerminalStateValue = TerminalState.Recovered;
                recovered.ExplicitEndUT = 1400.0;
                tree.Recordings["rec_r"] = recovered;
                tree.BackgroundMap[400] = "rec_r";
                var bgRecorder = new BackgroundRecorder(tree);
                Assert.Equal(4, bgRecorder.OnRailsStateCount);
                var live = new HashSet<uint> { 200 };

                int count = bgRecorder.CloseMissingBackgroundMembersAtLoad(
                    live.Contains, "RestoreActiveTreeFromPending");

                Assert.Equal(3, count);
                Recording orbital = tree.Recordings["rec_o"];
                Assert.Equal(TerminalState.Orbiting, orbital.TerminalStateValue);
                Assert.False(orbital.VesselDestroyed);
                Assert.Equal(1300.0, orbital.ExplicitEndUT);
                Assert.Equal("Kerbin", orbital.TerminalOrbitBody);
                Recording landed = tree.Recordings["rec_l"];
                Assert.Equal(TerminalState.Landed, landed.TerminalStateValue);
                Assert.True(landed.TerminalPosition.HasValue);
                Assert.Equal(1500.0, landed.TerminalPosition.Value.altitude);
                Assert.Equal(1250.0, landed.ExplicitEndUT);
                Assert.Equal(TerminalState.Recovered, recovered.TerminalStateValue);
                Assert.Equal(1400.0, recovered.ExplicitEndUT);
                // Only the member with a vessel stays tracked.
                Assert.Equal(new uint[] { 200 }, tree.BackgroundMap.Keys.ToArray());
                Assert.Equal(1, bgRecorder.OnRailsStateCount);

                var summaries = logLines.Where(l => l.Contains("Load check:")).ToList();
                Assert.Single(summaries);
                Assert.Contains("[Parsek][INFO][BgRecorder]", summaries[0]);
                Assert.Contains("3 of 4 background member(s)", summaries[0]);
                Assert.Contains("debris=3", summaries[0]);
                Assert.Contains("reason=RestoreActiveTreeFromPending", summaries[0]);
                Assert.Contains("pids=[100,300,400]", summaries[0]);
                Assert.Contains("recIds=[rec_o,rec_l,rec_r]", summaries[0]);
                Assert.Contains("closed=2", summaries[0]);
                Assert.Contains("keptTerminal=1", summaries[0]);
                Assert.Contains("100:Orbiting@1300.0(last-orbit-segment)", summaries[0]);
                Assert.Contains("300:Landed@1250.0(last-point+surface-position)", summaries[0]);
                Assert.Contains("400:kept-Recovered@1400.0", summaries[0]);
                Assert.DoesNotContain(logLines, l => l.Contains("Destroyed@") || l.Contains("Debris recording ended"));
            }
            finally
            {
                ParsekFlight.TerminalInferenceBodyRadiusResolverForTesting = null;
            }
        }

        [Fact]
        public void CloseMissingBackgroundMembersAtLoad_UpdateOnRailsNoLongerExtendsTheClosedMember()
        {
            var tree = MakeTree((100, "rec_gone"), (200, "rec_live"));
            var bgRecorder = new BackgroundRecorder(tree);
            var live = new HashSet<uint> { 200 };

            bgRecorder.CloseMissingBackgroundMembersAtLoad(live.Contains, "unit");
            bgRecorder.UpdateOnRails(5000.0);
            bgRecorder.FinalizeAllForCommit(6000.0);

            // The closed member keeps its last known end; the live one keeps advancing.
            Assert.Equal(200.0, tree.Recordings["rec_gone"].ExplicitEndUT);
            Assert.True(tree.Recordings["rec_gone"].TerminalStateValue.HasValue);
            Assert.Equal(6000.0, tree.Recordings["rec_live"].ExplicitEndUT);
            Assert.False(tree.BackgroundMap.ContainsKey(100));
        }

        [Fact]
        public void CloseMissingBackgroundMembersAtLoad_AllPresent_NoInfoLine()
        {
            var logLines = new List<string>();
            ParsekLog.SuppressLogging = false;
            ParsekLog.VerboseOverrideForTesting = true;
            ParsekLog.TestSinkForTesting = line => logLines.Add(line);
            var tree = MakeTree((100, "rec_a"));
            var bgRecorder = new BackgroundRecorder(tree);

            int count = bgRecorder.CloseMissingBackgroundMembersAtLoad(pid => true, "unit");

            Assert.Equal(0, count);
            Assert.DoesNotContain(logLines, l => l.Contains("[INFO]") && l.Contains("Load check:"));
            Assert.Contains(logLines, l => l.Contains("Load check: all 1 background member(s)"));
            Assert.True(tree.BackgroundMap.ContainsKey(100));
            Assert.False(tree.Recordings["rec_a"].TerminalStateValue.HasValue);
        }

        [Fact]
        public void CheckDebrisTTL_MissingVessel_AppliesCacheBeforeDestroyedFallback()
        {
            var tree = MakeTree((100, "rec_bg1"));
            var bgRecorder = new BackgroundRecorder(tree);
            Recording rec = tree.Recordings["rec_bg1"];
            rec.Points.Add(new TrajectoryPoint
            {
                ut = 100.0,
                altitude = 5000.0,
                bodyName = "Kerbin"
            });
            bgRecorder.AdoptFinalizationCacheForTesting(
                100,
                "rec_bg1",
                MakeFinalizationCache(
                    "rec_bg1",
                    100u,
                    TerminalState.Destroyed,
                    terminalUT: 180.0,
                    Segment(100.0, 180.0)));
            bgRecorder.InjectDebrisTTLForTesting(100, 500.0);

            bgRecorder.CheckDebrisTTL(130.0);

            Assert.False(tree.BackgroundMap.ContainsKey(100));
            Assert.False(bgRecorder.HasFinalizationCache(100));
            Assert.Equal(0, bgRecorder.DebrisTTLCount);
            Assert.Equal(TerminalState.Destroyed, rec.TerminalStateValue);
            // Owner ruling Q1a: the vanished debris keeps falling to its predicted impact
            // (the old contract cut the tail to the TTL check UT, 130).
            Assert.Equal(180.0, rec.ExplicitEndUT);
            Assert.Single(rec.OrbitSegments);
            Assert.True(rec.OrbitSegments[0].isPredicted);
            Assert.Equal(100.0, rec.OrbitSegments[0].startUT);
            Assert.Equal(180.0, rec.OrbitSegments[0].endUT);
        }

        [Fact]
        public void CheckDebrisTTL_MissingVessel_ClampsDestroyedCacheAfterTrackSectionFlush()
        {
            var logLines = new List<string>();
            ParsekLog.SuppressLogging = false;
            ParsekLog.TestSinkForTesting = line => logLines.Add(line);

            var tree = MakeTree((100, "rec_bg1"));
            var bgRecorder = new BackgroundRecorder(tree);
            Recording rec = tree.Recordings["rec_bg1"];
            bgRecorder.InjectLoadedStateWithEnvironmentForTesting(
                100u,
                "rec_bg1",
                SegmentEnvironment.Atmospheric,
                317.45190452575895);
            bgRecorder.InjectCurrentTrackSectionFrameForTesting(
                100u,
                new TrajectoryPoint
                {
                    ut = 348.57190452577487,
                    bodyName = "Kerbin",
                    altitude = 240.59315490722656
                });
            RecordingFinalizationCache cache = MakeFinalizationCache(
                "rec_bg1",
                100u,
                TerminalState.Destroyed,
                terminalUT: 348.53190452577485);
            cache.Status = FinalizationCacheStatus.Stale;
            bgRecorder.AdoptFinalizationCacheForTesting(100u, "rec_bg1", cache);
            bgRecorder.InjectDebrisTTLForTesting(100u, 500.0);

            bgRecorder.CheckDebrisTTL(348.57190452577487);

            Assert.False(tree.BackgroundMap.ContainsKey(100u));
            Assert.False(bgRecorder.HasFinalizationCache(100u));
            Assert.Equal(TerminalState.Destroyed, rec.TerminalStateValue);
            Assert.Equal(348.57190452577487, rec.ExplicitEndUT);
            Assert.Single(rec.TrackSections);
            Assert.Equal(348.57190452577487, rec.TrackSections[0].endUT);
            Assert.Contains(rec.Points, point => point.ut == 348.57190452577487);
            Assert.DoesNotContain(logLines, line => line.Contains("Apply rejected"));
            Assert.DoesNotContain(logLines, line => line.Contains("RejectedTerminalBeforeLastSample"));
            Assert.Contains(logLines, line =>
                line.Contains("[Parsek][INFO][FinalizerCache]")
                && line.Contains("Background terminal clamped")
                && line.Contains("consumer=EndDebrisRecording")
                && line.Contains("oldTerminalUT=348.532")
                && line.Contains("newTerminalUT=348.572"));
            Assert.Contains(logLines, line =>
                line.Contains("[Parsek][INFO][BgRecorder]")
                && line.Contains("Finalization source=cache")
                && line.Contains("consumer=EndDebrisRecording"));
        }

        [Fact]
        public void CheckDebrisTTL_MissingVessel_UsesStableCacheInsteadOfDestroyedFallback()
        {
            var tree = MakeTree((100, "rec_bg1"));
            var bgRecorder = new BackgroundRecorder(tree);
            Recording rec = tree.Recordings["rec_bg1"];
            rec.Points.Add(new TrajectoryPoint
            {
                ut = 100.0,
                altitude = 90000.0,
                bodyName = "Kerbin"
            });
            RecordingFinalizationCache cache = MakeFinalizationCache(
                "rec_bg1",
                100u,
                TerminalState.Orbiting,
                terminalUT: 120.0);
            cache.TerminalOrbit = new RecordingFinalizationTerminalOrbit
            {
                bodyName = "Kerbin",
                semiMajorAxis = 700000.0,
                eccentricity = 0.01,
                inclination = 2.0,
                longitudeOfAscendingNode = 3.0,
                argumentOfPeriapsis = 4.0,
                meanAnomalyAtEpoch = 0.5,
                epoch = 120.0
            };
            bgRecorder.AdoptFinalizationCacheForTesting(100, "rec_bg1", cache);
            bgRecorder.InjectDebrisTTLForTesting(100, 500.0);

            bgRecorder.CheckDebrisTTL(130.0);

            Assert.False(bgRecorder.HasFinalizationCache(100));
            Assert.Equal(TerminalState.Orbiting, rec.TerminalStateValue);
            Assert.Equal(130.0, rec.ExplicitEndUT);
            Assert.Empty(rec.OrbitSegments);
            Assert.Equal("Kerbin", rec.TerminalOrbitBody);
        }

        [Fact]
        public void Constructor_EmptyBackgroundMap_CreatesNoStates()
        {
            var tree = MakeTree(); // no background vessels
            var bgRecorder = new BackgroundRecorder(tree);

            Assert.Equal(0, bgRecorder.OnRailsStateCount);
            Assert.Equal(0, bgRecorder.LoadedStateCount);
        }

        [Fact]
        public void UpdateOnRails_UpdatesExplicitEndUT_AfterInterval()
        {
            // Arrange
            var tree = MakeTree((100, "rec_bg1"));
            var bgRecorder = new BackgroundRecorder(tree);

            // Act: call UpdateOnRails at UT that exceeds interval (lastExplicitEndUpdate is -1)
            bgRecorder.UpdateOnRails(50.0);

            // Assert: ExplicitEndUT is updated on the tree recording
            Assert.Equal(50.0, tree.Recordings["rec_bg1"].ExplicitEndUT);
            Assert.Equal(50.0, bgRecorder.GetOnRailsLastExplicitEndUpdate(100));
        }

        [Fact]
        public void UpdateOnRails_DoesNotUpdate_WhenIntervalNotElapsed()
        {
            // Arrange
            var tree = MakeTree((100, "rec_bg1"));
            var bgRecorder = new BackgroundRecorder(tree);

            // First update to set the baseline
            bgRecorder.UpdateOnRails(50.0);
            Assert.Equal(50.0, tree.Recordings["rec_bg1"].ExplicitEndUT);

            // Act: call again at UT only 10s later (interval is 30s)
            bgRecorder.UpdateOnRails(60.0);

            // Assert: ExplicitEndUT should NOT be updated (still 50.0)
            Assert.Equal(50.0, tree.Recordings["rec_bg1"].ExplicitEndUT);
            Assert.Equal(50.0, bgRecorder.GetOnRailsLastExplicitEndUpdate(100));
        }

        [Fact]
        public void UpdateOnRails_Updates_WhenIntervalElapsed()
        {
            // Arrange
            var tree = MakeTree((100, "rec_bg1"));
            var bgRecorder = new BackgroundRecorder(tree);

            // First update
            bgRecorder.UpdateOnRails(50.0);

            // Act: call again at UT 30+ seconds later
            bgRecorder.UpdateOnRails(81.0);

            // Assert: ExplicitEndUT is updated
            Assert.Equal(81.0, tree.Recordings["rec_bg1"].ExplicitEndUT);
            Assert.Equal(81.0, bgRecorder.GetOnRailsLastExplicitEndUpdate(100));
        }

        [Fact]
        public void UpdateOnRails_MultipleVessels_UpdatesIndependently()
        {
            // Arrange
            var tree = MakeTree((100, "rec_bg1"), (200, "rec_bg2"));
            var bgRecorder = new BackgroundRecorder(tree);

            // First update for both
            bgRecorder.UpdateOnRails(50.0);
            Assert.Equal(50.0, tree.Recordings["rec_bg1"].ExplicitEndUT);
            Assert.Equal(50.0, tree.Recordings["rec_bg2"].ExplicitEndUT);

            // Act: second update at 81.0 (30+ seconds later)
            bgRecorder.UpdateOnRails(81.0);

            // Assert: both updated
            Assert.Equal(81.0, tree.Recordings["rec_bg1"].ExplicitEndUT);
            Assert.Equal(81.0, tree.Recordings["rec_bg2"].ExplicitEndUT);
        }

        [Fact]
        public void UpdateOnRails_NullTree_DoesNotThrow()
        {
            // Construct with a valid tree, but if tree were set to null internally...
            // Actually the constructor requires a non-null tree. Test that calling with
            // an empty background map doesn't throw.
            var tree = MakeTree();
            var bgRecorder = new BackgroundRecorder(tree);

            // Should not throw
            bgRecorder.UpdateOnRails(100.0);
        }

        #endregion

        #region 9.5 Vessel Lifecycle

        [Fact]
        public void Constructor_CreatesMinimalOnRailsState_ForBackgroundVessels()
        {
            // The constructor creates a minimal on-rails state for each vessel in
            // the BackgroundMap (equivalent to the "vessel not found" path in
            // OnVesselBackgrounded, since no actual Vessel objects exist).
            var tree = MakeTree((100, "rec_bg1"), (200, "rec_bg2"));
            var bgRecorder = new BackgroundRecorder(tree);

            // Verify both vessels have on-rails state with minimal defaults
            Assert.True(bgRecorder.HasOnRailsState(100));
            Assert.False(bgRecorder.HasLoadedState(100));
            Assert.False(bgRecorder.GetOnRailsHasOpenSegment(100));
            Assert.Equal(-1.0, bgRecorder.GetOnRailsLastExplicitEndUpdate(100));

            Assert.True(bgRecorder.HasOnRailsState(200));
            Assert.False(bgRecorder.HasLoadedState(200));
            Assert.False(bgRecorder.GetOnRailsHasOpenSegment(200));
            Assert.Equal(-1.0, bgRecorder.GetOnRailsLastExplicitEndUpdate(200));
        }

        [Fact]
        public void Constructor_VesselNotInBackgroundMap_HasNoState()
        {
            var tree = MakeTree((100, "rec_bg1"));
            var bgRecorder = new BackgroundRecorder(tree);

            // PID 999 is not in the BackgroundMap
            Assert.False(bgRecorder.HasOnRailsState(999));
            Assert.False(bgRecorder.HasLoadedState(999));
        }

        #endregion

        #region 9.3 Part Event Polling (Static Method Integration)

        [Fact]
        public void CheckLightTransition_WorksWithBackgroundStateCollections()
        {
            var lightsOn = new HashSet<uint>();

            // Light off -> on
            var evt = FlightRecorder.CheckLightTransition(
                42, "spotLight1", true, lightsOn, 100.0);

            Assert.NotNull(evt);
            Assert.Equal(PartEventType.LightOn, evt.Value.eventType);
        }

        [Fact]
        public void CheckGearTransition_WorksWithBackgroundStateCollections()
        {
            var deployedGear = new HashSet<uint>();

            // Gear retracted -> deployed
            var evt = FlightRecorder.CheckGearTransition(
                42, "gear1", true, deployedGear, 100.0);

            Assert.NotNull(evt);
            Assert.Equal(PartEventType.GearDeployed, evt.Value.eventType);
        }

        [Fact]
        public void CheckCargoBayTransition_WorksWithBackgroundStateCollections()
        {
            var openCargoBays = new HashSet<uint>();

            // Cargo bay closed -> opened
            var evt = FlightRecorder.CheckCargoBayTransition(
                42, "cargoBay", true, openCargoBays, 100.0);

            Assert.NotNull(evt);
            Assert.Equal(PartEventType.CargoBayOpened, evt.Value.eventType);
        }

        [Fact]
        public void CheckFairingTransition_WorksWithBackgroundStateCollections()
        {
            var deployedFairings = new HashSet<uint>();

            // Fairing intact -> deployed
            var evt = FlightRecorder.CheckFairingTransition(
                42, "fairingSize1", true, deployedFairings, 100.0);

            Assert.NotNull(evt);
            Assert.Equal(PartEventType.FairingJettisoned, evt.Value.eventType);
        }

        [Fact]
        public void CheckRcsTransition_WorksWithBackgroundStateCollections()
        {
            var activeRcsKeys = new HashSet<ulong>();
            var lastRcsThrottle = new Dictionary<ulong, float>();

            ulong key = FlightRecorder.EncodeEngineKey(42, 0);

            // RCS off -> on
            var events = new List<PartEvent>();
            FlightRecorder.CheckRcsTransition(
                key, 42, 0, "RCSBlock",
                true, 0.5f,
                activeRcsKeys, lastRcsThrottle, 100.0, events);

            Assert.NotNull(events);
            Assert.True(events.Count > 0);
            Assert.Equal(PartEventType.RCSActivated, events[0].eventType);
        }

        #endregion

        #region 9.6 Data Flow

        [Fact]
        public void UpdateOnRails_WritesExplicitEndUT_ToTreeRecording()
        {
            // Verify that UpdateOnRails directly modifies the tree Recording object
            var tree = MakeTree((100, "rec_bg1"));
            var bgRecorder = new BackgroundRecorder(tree);

            double originalEndUT = tree.Recordings["rec_bg1"].ExplicitEndUT;

            // Act: update at a time that exceeds the interval threshold
            bgRecorder.UpdateOnRails(1000.0);

            // Assert: ExplicitEndUT was updated to the new time
            Assert.Equal(1000.0, tree.Recordings["rec_bg1"].ExplicitEndUT);
            Assert.NotEqual(originalEndUT, tree.Recordings["rec_bg1"].ExplicitEndUT);
        }

        [Fact]
        public void Constructor_PreservesTreeRecordingReferences()
        {
            // The BackgroundRecorder should work with the same Recording objects
            // that are in the tree (not copies). This ensures writes are visible
            // to the tree immediately.
            var tree = MakeTree((100, "rec_bg1"));

            // Get reference to the recording before constructing BackgroundRecorder
            var recBefore = tree.Recordings["rec_bg1"];

            var bgRecorder = new BackgroundRecorder(tree);

            // Update via BackgroundRecorder
            bgRecorder.UpdateOnRails(500.0);

            // The same object should be updated
            Assert.Equal(500.0, recBefore.ExplicitEndUT);
            Assert.Same(recBefore, tree.Recordings["rec_bg1"]);
        }

        #endregion

        #region 9.1 cont: On-Rails SurfacePosition (integration paths)

        [Fact]
        public void OnVesselBackgrounded_NotInTree_DoesNotCreateState()
        {
            // Vessel PID 999 is not in BackgroundMap
            var tree = MakeTree((100, "rec_bg1"));
            var bgRecorder = new BackgroundRecorder(tree);

            bgRecorder.OnVesselBackgrounded(999);

            // Should still only have PID 100
            Assert.Equal(1, bgRecorder.OnRailsStateCount);
            Assert.False(bgRecorder.HasOnRailsState(999));
        }

        [Fact]
        public void OnVesselBackgrounded_WithInitialEnvironmentOverride_QueuesPendingOverride()
        {
            var tree = MakeTree((100, "rec_bg1"));
            var bgRecorder = new BackgroundRecorder(tree);

            bgRecorder.OnVesselBackgrounded(100,
                initialEnvironmentOverride: SegmentEnvironment.SurfaceStationary);

            Assert.Equal(1, bgRecorder.PendingInitialEnvironmentOverrideCount);
            Assert.Equal(SegmentEnvironment.SurfaceStationary,
                bgRecorder.PeekPendingInitialEnvironmentOverrideForTesting(100));
        }

        [Fact]
        public void ConsumePendingInitialEnvironmentOverrideForTesting_RemovesQueuedOverride()
        {
            var tree = MakeTree((100, "rec_bg1"));
            var bgRecorder = new BackgroundRecorder(tree);

            bgRecorder.OnVesselBackgrounded(100,
                initialEnvironmentOverride: SegmentEnvironment.SurfaceStationary);

            Assert.Equal(SegmentEnvironment.SurfaceStationary,
                bgRecorder.ConsumePendingInitialEnvironmentOverrideForTesting(100));
            Assert.Equal(0, bgRecorder.PendingInitialEnvironmentOverrideCount);
        }

        [Fact]
        public void OnVesselRemovedFromBackground_ClearsPendingInitialEnvironmentOverride()
        {
            var tree = MakeTree((100, "rec_bg1"));
            var bgRecorder = new BackgroundRecorder(tree);

            bgRecorder.OnVesselBackgrounded(100,
                initialEnvironmentOverride: SegmentEnvironment.SurfaceStationary);
            bgRecorder.OnVesselRemovedFromBackground(100);

            Assert.Equal(0, bgRecorder.PendingInitialEnvironmentOverrideCount);
            Assert.Null(bgRecorder.PeekPendingInitialEnvironmentOverrideForTesting(100));
        }

        [Fact]
        public void OnVesselBackgrounded_WithInitialTrajectoryPoint_QueuesPendingPoint()
        {
            var tree = MakeTree((100, "rec_bg1"));
            var bgRecorder = new BackgroundRecorder(tree);
            var point = new TrajectoryPoint
            {
                ut = 123.45,
                latitude = 1.0,
                longitude = 2.0,
                altitude = 345.0,
                rotation = Quaternion.identity,
                velocity = new Vector3(1f, 2f, 3f),
                bodyName = "Kerbin"
            };

            bgRecorder.OnVesselBackgrounded(100, initialTrajectoryPoint: point);

            Assert.Equal(1, bgRecorder.PendingInitialTrajectoryPointCount);
            TrajectoryPoint? queued = bgRecorder.PeekPendingInitialTrajectoryPointForTesting(100);
            Assert.True(queued.HasValue);
            Assert.Equal(point.ut, queued.Value.ut, 6);
            Assert.Equal(point.altitude, queued.Value.altitude, 6);
            Assert.Equal(point.bodyName, queued.Value.bodyName);
        }

        [Fact]
        public void ConsumePendingInitialTrajectoryPointForTesting_RemovesQueuedPoint()
        {
            var tree = MakeTree((100, "rec_bg1"));
            var bgRecorder = new BackgroundRecorder(tree);
            var point = new TrajectoryPoint
            {
                ut = 123.45,
                latitude = 1.0,
                longitude = 2.0,
                altitude = 345.0,
                rotation = Quaternion.identity,
                velocity = new Vector3(1f, 2f, 3f),
                bodyName = "Kerbin"
            };

            bgRecorder.OnVesselBackgrounded(100, initialTrajectoryPoint: point);

            TrajectoryPoint? consumed = bgRecorder.ConsumePendingInitialTrajectoryPointForTesting(100);

            Assert.True(consumed.HasValue);
            Assert.Equal(point.ut, consumed.Value.ut, 6);
            Assert.Equal(0, bgRecorder.PendingInitialTrajectoryPointCount);
        }

        [Fact]
        public void OnVesselRemovedFromBackground_ClearsPendingInitialTrajectoryPoint()
        {
            var tree = MakeTree((100, "rec_bg1"));
            var bgRecorder = new BackgroundRecorder(tree);
            var point = new TrajectoryPoint
            {
                ut = 123.45,
                latitude = 1.0,
                longitude = 2.0,
                altitude = 345.0,
                rotation = Quaternion.identity,
                velocity = new Vector3(1f, 2f, 3f),
                bodyName = "Kerbin"
            };

            bgRecorder.OnVesselBackgrounded(100, initialTrajectoryPoint: point);
            bgRecorder.OnVesselRemovedFromBackground(100);

            Assert.Equal(0, bgRecorder.PendingInitialTrajectoryPointCount);
            Assert.Null(bgRecorder.PeekPendingInitialTrajectoryPointForTesting(100));
        }

        [Fact]
        public void InjectOnRailsStateForTesting_ConsumesQueuedInitialPoint_AndWritesSeedToRecording()
        {
            var tree = MakeTree((100, "rec_bg1"));
            tree.Recordings["rec_bg1"].Points.Clear();
            tree.Recordings["rec_bg1"].ExplicitEndUT = double.NaN;

            var bgRecorder = new BackgroundRecorder(tree);
            var point = new TrajectoryPoint
            {
                ut = 123.45,
                latitude = 1.0,
                longitude = 2.0,
                altitude = 345.0,
                rotation = Quaternion.identity,
                velocity = new Vector3(1f, 2f, 3f),
                bodyName = "Kerbin"
            };

            bgRecorder.OnVesselBackgrounded(100, initialTrajectoryPoint: point);
            bgRecorder.InjectOnRailsStateForTesting(100, "rec_bg1", 130.0);

            Assert.Equal(0, bgRecorder.PendingInitialTrajectoryPointCount);
            Assert.Single(tree.Recordings["rec_bg1"].Points);
            Assert.Equal(point.ut, tree.Recordings["rec_bg1"].Points[0].ut, 6);
            Assert.Equal(point.ut, tree.Recordings["rec_bg1"].ExplicitEndUT, 6);
        }

        #endregion

        #region EncodeEngineKey consistency

        [Fact]
        public void EncodeEngineKey_SameEncodingForBackgroundAndActive()
        {
            // BackgroundRecorder uses FlightRecorder.EncodeEngineKey for engine/RCS/robotic keys.
            // Verify the encoding is deterministic.
            ulong key1 = FlightRecorder.EncodeEngineKey(42, 0);
            ulong key2 = FlightRecorder.EncodeEngineKey(42, 0);
            Assert.Equal(key1, key2);

            // Different module index -> different key
            ulong key3 = FlightRecorder.EncodeEngineKey(42, 1);
            Assert.NotEqual(key1, key3);

            // Different PID -> different key
            ulong key4 = FlightRecorder.EncodeEngineKey(43, 0);
            Assert.NotEqual(key1, key4);
        }

        [Fact]
        public void ComputeRcsPower_WorksForBackgroundRecording()
        {
            // BackgroundRecorder calls FlightRecorder.ComputeRcsPower
            // with thrust forces from background RCS modules.
            float power = FlightRecorder.ComputeRcsPower(
                new float[] { 1.0f, 1.0f, 1.0f, 1.0f }, 1.0f);

            // 4 thrusters at 1.0f each, thrusterPower = 1.0f
            // sum(forces) / (thrusterPower * numForces) = 4.0 / 4.0 = 1.0
            Assert.Equal(1.0f, power);
        }

        [Fact]
        public void ComputeRcsPower_GuardsZeroThrusterPower()
        {
            // thrusterPower = 0 should return 0 (not throw)
            float power = FlightRecorder.ComputeRcsPower(
                new float[] { 1.0f }, 0f);

            Assert.Equal(0f, power);
        }

        [Fact]
        public void ComputeRcsPower_GuardsEmptyForces()
        {
            float power = FlightRecorder.ComputeRcsPower(
                new float[] { }, 1.0f);

            Assert.Equal(0f, power);
        }

        #endregion

        #region 13.1 Orbital Checkpoint Capture

        [Fact]
        public void ShouldPersistNoPayloadOnRailsBoundaryTrackSection_AtmoToSurfaceWithoutPayload_ReturnsTrue()
        {
            Assert.True(BackgroundRecorder.ShouldPersistNoPayloadOnRailsBoundaryTrackSection(
                SegmentEnvironment.Atmospheric,
                SegmentEnvironment.SurfaceStationary,
                willHavePlayableOnRailsPayload: false));
        }

        [Fact]
        public void ShouldPersistNoPayloadOnRailsBoundaryTrackSection_SameCoarseClass_ReturnsFalse()
        {
            Assert.False(BackgroundRecorder.ShouldPersistNoPayloadOnRailsBoundaryTrackSection(
                SegmentEnvironment.SurfaceMobile,
                SegmentEnvironment.SurfaceStationary,
                willHavePlayableOnRailsPayload: false));
        }

        [Fact]
        public void ShouldPersistNoPayloadOnRailsBoundaryTrackSection_WithPlayablePayload_ReturnsFalse()
        {
            Assert.False(BackgroundRecorder.ShouldPersistNoPayloadOnRailsBoundaryTrackSection(
                SegmentEnvironment.Atmospheric,
                SegmentEnvironment.SurfaceStationary,
                willHavePlayableOnRailsPayload: true));
        }

        [Fact]
        public void CheckpointAllVessels_NoOpenSegments_SkipsAll()
        {
            // Arrange: tree with two background vessels, neither has open orbit segments
            // (constructor creates minimal state with hasOpenOrbitSegment=false)
            var tree = MakeTree((100, "rec_bg1"), (200, "rec_bg2"));
            var bgRecorder = new BackgroundRecorder(tree);
            bgRecorder.SetVesselFinderForTesting(pid => null); // no KSP runtime

            // Sanity: neither has open orbit segment
            Assert.False(bgRecorder.GetOnRailsHasOpenSegment(100));
            Assert.False(bgRecorder.GetOnRailsHasOpenSegment(200));

            // Act: checkpoint at UT=500
            bgRecorder.CheckpointAllVessels(500.0);

            // Assert: no orbit segments added (nothing to close/reopen)
            Assert.Empty(tree.Recordings["rec_bg1"].OrbitSegments);
            Assert.Empty(tree.Recordings["rec_bg2"].OrbitSegments);
        }

        [Fact]
        public void CheckpointAllVessels_WithOpenSegment_ClosesSegmentAndSkipsReopenWhenVesselNotFound()
        {
            // Arrange: tree with one background vessel with an open orbit segment
            var tree = MakeTree((100, "rec_bg1"));
            var bgRecorder = new BackgroundRecorder(tree);
            bgRecorder.SetVesselFinderForTesting(pid => null); // no KSP runtime

            // Inject an open orbit segment (simulating a vessel that went on rails)
            var segment = new OrbitSegment
            {
                startUT = 300.0,
                inclination = 45.0,
                eccentricity = 0.01,
                semiMajorAxis = 700000.0,
                longitudeOfAscendingNode = 90.0,
                argumentOfPeriapsis = 0.0,
                meanAnomalyAtEpoch = 0.5,
                epoch = 300.0,
                bodyName = "Kerbin"
            };
            bgRecorder.InjectOpenOrbitSegmentForTesting(100, segment);
            Assert.True(bgRecorder.GetOnRailsHasOpenSegment(100));

            // Act: checkpoint at UT=500
            bgRecorder.CheckpointAllVessels(500.0);

            // Assert: the segment was closed (endUT set to checkpoint UT)
            Assert.Single(tree.Recordings["rec_bg1"].OrbitSegments);
            var closedSegment = tree.Recordings["rec_bg1"].OrbitSegments[0];
            Assert.Equal(300.0, closedSegment.startUT);
            Assert.Equal(500.0, closedSegment.endUT);
            Assert.Equal("Kerbin", closedSegment.bodyName);
            Assert.Single(tree.Recordings["rec_bg1"].TrackSections);
            var checkpoint = tree.Recordings["rec_bg1"].TrackSections[0];
            Assert.Equal(SegmentEnvironment.ExoBallistic, checkpoint.environment);
            Assert.Equal(ReferenceFrame.OrbitalCheckpoint, checkpoint.referenceFrame);
            Assert.Equal(TrackSectionSource.Checkpoint, checkpoint.source);
            Assert.Empty(checkpoint.frames);
            Assert.Single(checkpoint.checkpoints);
            Assert.Equal(300.0, checkpoint.checkpoints[0].startUT);
            Assert.Equal(500.0, checkpoint.checkpoints[0].endUT);

            // Segment is closed but NOT reopened (vessel not found)
            Assert.False(bgRecorder.GetOnRailsHasOpenSegment(100));
        }

        private static OrbitSegment OpenBgSegment(double startUT)
        {
            return new OrbitSegment
            {
                startUT = startUT,
                inclination = 0.1,
                eccentricity = 0.001,
                semiMajorAxis = 701000.0,
                longitudeOfAscendingNode = 10.0,
                argumentOfPeriapsis = 0.0,
                meanAnomalyAtEpoch = 0.5,
                epoch = startUT,
                bodyName = "Kerbin"
            };
        }

        // catches: a time-jump re-capture that drops the pre-jump coast or leaves the
        // segment open past the jump (the CheckpointAllVessels close, for one vessel).
        [Fact]
        public void RecaptureOnRailsOrbit_ClosesTheOpenSegmentAtTheJumpUT()
        {
            var logLines = new List<string>();
            ParsekLog.ResetTestOverrides();
            ParsekLog.VerboseOverrideForTesting = true;
            ParsekLog.TestSinkForTesting = line => logLines.Add(line);
            var tree = MakeTree((100, "rec_bg1"), (200, "rec_bg2"));
            var bgRecorder = new BackgroundRecorder(tree);
            bgRecorder.InjectOpenOrbitSegmentForTesting(100, OpenBgSegment(428.0));

            BackgroundRecaptureOutcome outcome = bgRecorder.RecaptureOnRailsOrbit(100, 706.21, pid => null);

            // No live vessel in xUnit: the coast up to the jump is kept, no new segment opens.
            Assert.Equal(BackgroundRecaptureOutcome.NoVessel, outcome);
            Assert.Single(tree.Recordings["rec_bg1"].OrbitSegments);
            Assert.Equal(428.0, tree.Recordings["rec_bg1"].OrbitSegments[0].startUT);
            Assert.Equal(706.21, tree.Recordings["rec_bg1"].OrbitSegments[0].endUT);
            Assert.False(bgRecorder.GetOnRailsHasOpenSegment(100));
            Assert.Contains(logLines, l => l.Contains("[BgRecorder]")
                && l.Contains("Time jump: no background re-capture: pid=100 rec=rec_bg1 UT=706.21 outcome=NoVessel"));

            Assert.Equal(BackgroundRecaptureOutcome.NoOpenSegment,
                bgRecorder.RecaptureOnRailsOrbit(200, 706.21, pid => null));
            Assert.Equal(BackgroundRecaptureOutcome.NotTracked,
                bgRecorder.RecaptureOnRailsOrbit(999, 706.21, pid => null));
            Assert.Empty(tree.Recordings["rec_bg2"].OrbitSegments);
        }

        [Fact]
        public void RecaptureOnRailsOrbit_SegmentOpenedAtTheSameUT_IsNotClosedZeroLength()
        {
            var tree = MakeTree((100, "rec_bg1"));
            var bgRecorder = new BackgroundRecorder(tree);
            bgRecorder.InjectOpenOrbitSegmentForTesting(100, OpenBgSegment(706.21));

            Assert.Equal(BackgroundRecaptureOutcome.NoVessel,
                bgRecorder.RecaptureOnRailsOrbit(100, 706.21, pid => null));
            Assert.Empty(tree.Recordings["rec_bg1"].OrbitSegments);
            Assert.True(bgRecorder.GetOnRailsHasOpenSegment(100));
        }

        // catches: UNFOCUSED-SHIP-MOVED-KEEPS-ITS-OLD-ORBIT, a coasting background ship that a mod
        // moves to another orbit; and a cut written for an orbit that only looks different.
        [Fact]
        public void OrbitWasMoved_AnotherPlaceOrSpeedOnly()
        {
            const double kerbinMu = 3.5316e12;
            OrbitSegment recorded = OpenBgSegment(428.0);
            Func<OrbitSegment, bool> moved = live =>
                BackgroundRecorder.OrbitWasMoved(recorded, live, kerbinMu, 900.0, out double _);

            Assert.False(moved(recorded));
            OrbitSegment live2 = recorded;
            live2.startUT = 900.0;
            Assert.False(moved(live2));

            // The probe of lane PRB-1, 20 km higher.
            OrbitSegment higher = recorded;
            higher.semiMajorAxis += 20000.0;
            Assert.True(moved(higher));
            // The same orbit, 7 km further along it.
            OrbitSegment further = recorded;
            further.meanAnomalyAtEpoch += 0.01;
            Assert.True(moved(further));
            // The same place at UT 900, another speed there: seen a quarter turn on.
            OrbitSegment atPeriapsis = recorded, faster = recorded;
            atPeriapsis.epoch = faster.epoch = 900.0;
            atPeriapsis.meanAnomalyAtEpoch = faster.meanAnomalyAtEpoch = 0.0;
            faster.eccentricity = 0.01;
            faster.semiMajorAxis = recorded.semiMajorAxis * (1.0 - recorded.eccentricity) / (1.0 - 0.01);
            Assert.True(BackgroundRecorder.OrbitWasMoved(atPeriapsis, faster, kerbinMu, 900.0, out double _));
            OrbitSegment mun = recorded;
            mun.bodyName = "Mun";
            Assert.True(moved(mun));

            // A little lower: below the tolerance until the steps have added up.
            OrbitSegment decayed = recorded;
            decayed.semiMajorAxis -= 10.0;
            Assert.False(moved(decayed));
            // The same circle told with its periapsis elsewhere.
            recorded.eccentricity = 0.0;
            OrbitSegment turned = recorded;
            turned.argumentOfPeriapsis = 90.0;
            turned.meanAnomalyAtEpoch = recorded.meanAnomalyAtEpoch - Math.PI / 2.0;
            Assert.False(moved(turned));
            // Elements nobody can propagate cut nothing.
            OrbitSegment broken = recorded;
            broken.semiMajorAxis = double.NaN;
            Assert.False(moved(broken));
        }

        [Fact]
        public void CheckpointAllVessels_EmptyBackgroundMap_LogsAllZeroSummary()
        {
            var logLines = new List<string>();
            ParsekLog.ResetTestOverrides();
            ParsekLog.VerboseOverrideForTesting = true;
            ParsekLog.TestSinkForTesting = line => logLines.Add(line);

            var tree = MakeTree(); // no background vessels
            var bgRecorder = new BackgroundRecorder(tree);
            bgRecorder.SetVesselFinderForTesting(pid => null);

            bgRecorder.CheckpointAllVessels(100.0);

            // The pass ran to its summary with nothing to visit: every counter is zero.
            Assert.Contains(logLines, l =>
                l.Contains("[BgRecorder]")
                && l.Contains("CheckpointAllVessels at UT=")
                && l.Contains("checkpointed=0, skippedNotOrbital=0, skippedNoVessel=0, " +
                              "skippedDuplicateBoundary=0"));
        }

        [Fact]
        public void CheckpointAllVessels_MixedStates_OnlyClosesOpenSegments()
        {
            // Arrange: two background vessels — one with open segment, one without
            var tree = MakeTree((100, "rec_bg1"), (200, "rec_bg2"));
            var bgRecorder = new BackgroundRecorder(tree);
            bgRecorder.SetVesselFinderForTesting(pid => null); // no KSP runtime

            // Only vessel 100 has an open orbit segment
            var segment = new OrbitSegment
            {
                startUT = 300.0,
                inclination = 30.0,
                eccentricity = 0.0,
                semiMajorAxis = 600000.0,
                longitudeOfAscendingNode = 0.0,
                argumentOfPeriapsis = 0.0,
                meanAnomalyAtEpoch = 0.0,
                epoch = 300.0,
                bodyName = "Mun"
            };
            bgRecorder.InjectOpenOrbitSegmentForTesting(100, segment);

            // Act
            bgRecorder.CheckpointAllVessels(400.0);

            // Assert: vessel 100 had its segment closed
            Assert.Single(tree.Recordings["rec_bg1"].OrbitSegments);
            Assert.Equal(400.0, tree.Recordings["rec_bg1"].OrbitSegments[0].endUT);
            Assert.Equal("Mun", tree.Recordings["rec_bg1"].OrbitSegments[0].bodyName);
            Assert.Single(tree.Recordings["rec_bg1"].TrackSections);
            Assert.Equal(ReferenceFrame.OrbitalCheckpoint,
                tree.Recordings["rec_bg1"].TrackSections[0].referenceFrame);

            // Vessel 200 had no open segment, so no orbit segments were added
            Assert.Empty(tree.Recordings["rec_bg2"].OrbitSegments);
            Assert.Empty(tree.Recordings["rec_bg2"].TrackSections);
        }

        [Fact]
        public void TryAppendClosedOnRailsCheckpointSection_DoesNotAttachAcrossLaterSection()
        {
            var rec = new Recording
            {
                RecordingId = "rec_bg_bridge_guard"
            };
            var segment = new OrbitSegment
            {
                startUT = 300.0,
                endUT = 500.0,
                inclination = 30.0,
                eccentricity = 0.01,
                semiMajorAxis = 700000.0,
                longitudeOfAscendingNode = 90.0,
                argumentOfPeriapsis = 0.0,
                meanAnomalyAtEpoch = 0.5,
                epoch = 300.0,
                bodyName = "Kerbin"
            };
            var historicalEmptyCheckpoint = OrbitSegmentCheckpointBridge.BuildOpenCheckpointSection(300.0);
            historicalEmptyCheckpoint.endUT = 500.0;
            rec.TrackSections.Add(historicalEmptyCheckpoint);
            rec.TrackSections.Add(new TrackSection
            {
                environment = SegmentEnvironment.ExoBallistic,
                referenceFrame = ReferenceFrame.Absolute,
                source = TrackSectionSource.Background,
                startUT = 600.0,
                endUT = 610.0,
                frames = new List<TrajectoryPoint>
                {
                    new TrajectoryPoint { ut = 600.0, bodyName = "Kerbin" },
                    new TrajectoryPoint { ut = 610.0, bodyName = "Kerbin" }
                },
                checkpoints = new List<OrbitSegment>()
            });

            bool appended = OrbitSegmentCheckpointBridge.TryAppendClosedCheckpointSection(
                rec,
                segment,
                markDirty: false,
                out string skipReason);

            Assert.True(appended);
            Assert.Null(skipReason);
            Assert.Equal(2, rec.TrackSections.Count);
            Assert.Equal(ReferenceFrame.OrbitalCheckpoint, rec.TrackSections[0].referenceFrame);
            Assert.Single(rec.TrackSections[0].checkpoints);
            Assert.Equal(ReferenceFrame.Absolute, rec.TrackSections[1].referenceFrame);
            Assert.Single(rec.OrbitSegments);
        }

        [Fact]
        public void CheckpointAllVessels_LogsCheckpointCounts()
        {
            // Arrange: capture log output
            var logLines = new List<string>();
            ParsekLog.SuppressLogging = false;
            ParsekLog.TestSinkForTesting = line => logLines.Add(line);

            try
            {
                var tree = MakeTree((100, "rec_bg1"), (200, "rec_bg2"));
                var bgRecorder = new BackgroundRecorder(tree);
                bgRecorder.SetVesselFinderForTesting(pid => null); // no KSP runtime

                // One vessel with open segment, one without
                bgRecorder.InjectOpenOrbitSegmentForTesting(100, new OrbitSegment
                {
                    startUT = 100.0, bodyName = "Kerbin"
                });

                // Act
                bgRecorder.CheckpointAllVessels(200.0);

                // Assert: log should contain the summary with correct counts
                // vessel 100 has open segment but no vessel found -> skippedNoVessel=1
                // vessel 200 has no open segment -> skippedNotOrbital=1
                Assert.Contains(logLines, l =>
                    l.Contains("[BgRecorder]") &&
                    l.Contains("CheckpointAllVessels") &&
                    l.Contains("skippedNotOrbital=1") &&
                    l.Contains("skippedNoVessel=1"));
            }
            finally
            {
                ParsekLog.ResetTestOverrides();
                ParsekLog.SuppressLogging = true;
            }
        }

        [Fact]
        public void CheckpointAllVessels_RepeatedCallsSameShape_RateLimitedToOneLine()
        {
            // Bug #592: KSP's onTimeWarpRateChanged GameEvent fires very
            // chattily — a single 30-min playtest produced 1122 identical
            // "CheckpointAllVessels at UT=N: checkpointed=0, ..." lines from
            // ~1090 redundant 1.0x->1.0x event re-fires. The summary now
            // routes through VerboseRateLimited keyed by the (checkpointed,
            // skippedNotOrbital, skippedNoVessel) shape so a burst of
            // identical no-op summaries collapses into one line per window
            // while a real change in counts still surfaces immediately on the
            // first call.
            var logLines = new List<string>();
            ParsekLog.SuppressLogging = false;
            ParsekLog.TestSinkForTesting = line => logLines.Add(line);

            try
            {
                var tree = MakeTree((100, "rec_bg1"));
                var bgRecorder = new BackgroundRecorder(tree);
                bgRecorder.SetVesselFinderForTesting(pid => null);

                // Call CheckpointAllVessels 50 times back-to-back with the
                // same UT and the same recording-tree shape — every call
                // produces the exact same (0, 1, 0) summary tuple.
                for (int i = 0; i < 50; i++)
                {
                    bgRecorder.CheckpointAllVessels(100.0);
                }

                int summaryLines = logLines.Count(l =>
                    l.Contains("[BgRecorder]") &&
                    l.Contains("CheckpointAllVessels at UT=") &&
                    l.Contains("checkpointed=0") &&
                    l.Contains("skippedNotOrbital=1") &&
                    l.Contains("skippedNoVessel=0"));
                Assert.Equal(1, summaryLines);
            }
            finally
            {
                ParsekLog.ResetTestOverrides();
                ParsekLog.SuppressLogging = true;
            }
        }

        [Fact]
        public void CheckpointAllVessels_DuplicateBoundary_DoesNotAppendZeroLengthSegment()
        {
            var logLines = new List<string>();
            ParsekLog.SuppressLogging = false;
            ParsekLog.VerboseOverrideForTesting = true;
            ParsekLog.TestSinkForTesting = line => logLines.Add(line);

            try
            {
                var tree = MakeTree((100, "rec_bg1"));
                var bgRecorder = new BackgroundRecorder(tree);
                bgRecorder.SetVesselFinderForTesting(_ =>
                    throw new InvalidOperationException("duplicate boundary should not resolve vessel"));
                bgRecorder.InjectOpenOrbitSegmentForTesting(100, new OrbitSegment
                {
                    startUT = 200.0,
                    semiMajorAxis = 750000.0,
                    bodyName = "Kerbin"
                });

                bgRecorder.CheckpointAllVessels(200.0);

                Assert.Empty(tree.Recordings["rec_bg1"].OrbitSegments);
                Assert.Empty(tree.Recordings["rec_bg1"].TrackSections);
                Assert.True(bgRecorder.GetOnRailsHasOpenSegment(100));
                Assert.Contains(logLines, l =>
                    l.Contains("[BgRecorder]") &&
                    l.Contains("CheckpointAllVessels") &&
                    l.Contains("skippedDuplicateBoundary=1"));
            }
            finally
            {
                ParsekLog.ResetTestOverrides();
                ParsekLog.SuppressLogging = true;
            }
        }

        [Fact]
        public void CheckpointAllVessels_UpdatesExplicitEndUT()
        {
            // Closing an orbit segment also updates ExplicitEndUT via CloseOrbitSegment
            var tree = MakeTree((100, "rec_bg1"));
            var bgRecorder = new BackgroundRecorder(tree);
            bgRecorder.SetVesselFinderForTesting(pid => null);

            bgRecorder.InjectOpenOrbitSegmentForTesting(100, new OrbitSegment
            {
                startUT = 100.0, bodyName = "Kerbin"
            });

            bgRecorder.CheckpointAllVessels(500.0);

            Assert.Equal(500.0, tree.Recordings["rec_bg1"].ExplicitEndUT);
        }

        [Fact]
        public void InjectOpenOrbitSegmentForTesting_SetsOpenSegmentState()
        {
            var tree = MakeTree((100, "rec_bg1"));
            var bgRecorder = new BackgroundRecorder(tree);

            // Initially no open segment
            Assert.False(bgRecorder.GetOnRailsHasOpenSegment(100));

            // Inject
            bgRecorder.InjectOpenOrbitSegmentForTesting(100, new OrbitSegment
            {
                startUT = 100.0,
                semiMajorAxis = 700000.0,
                bodyName = "Kerbin"
            });

            // Now has open segment
            Assert.True(bgRecorder.GetOnRailsHasOpenSegment(100));
        }

        [Fact]
        public void InjectOpenOrbitSegmentForTesting_NoState_DoesNotThrow()
        {
            var tree = MakeTree((100, "rec_bg1"));
            var bgRecorder = new BackgroundRecorder(tree);

            // PID 999 is not in the on-rails state — should not throw
            bgRecorder.InjectOpenOrbitSegmentForTesting(999, new OrbitSegment());

            // No state was created (only modifies existing state)
            Assert.False(bgRecorder.HasOnRailsState(999));
        }

        #endregion

        #region MergeInheritedEngineState (Bug #298)

        [Fact]
        public void MergeInheritedEngineState_NullInherited_ReturnsZero()
        {
            var activeEngineKeys = new HashSet<ulong>();
            var lastThrottle = new Dictionary<ulong, float>();
            var activeRcsKeys = new HashSet<ulong>();
            var lastRcsThrottle = new Dictionary<ulong, float>();
            var childPartPids = new HashSet<uint> { 100 };

            int merged = BackgroundRecorder.MergeInheritedEngineState(
                null, activeEngineKeys, lastThrottle,
                activeRcsKeys, lastRcsThrottle, childPartPids);

            Assert.Equal(0, merged);
            Assert.Empty(activeEngineKeys);
            Assert.Empty(activeRcsKeys);
        }

        [Fact]
        public void MergeInheritedEngineState_EngineOnChild_Merged()
        {
            // Parent had engine active on part pid=500, moduleIndex=0
            ulong key = FlightRecorder.EncodeEngineKey(500, 0);
            var inherited = new InheritedEngineState
            {
                activeEngineKeys = new HashSet<ulong> { key },
                engineThrottles = new Dictionary<ulong, float> { { key, 0.85f } },
                activeRcsKeys = null,
                rcsThrottles = null
            };

            var activeEngineKeys = new HashSet<ulong>();
            var lastThrottle = new Dictionary<ulong, float>();
            var activeRcsKeys = new HashSet<ulong>();
            var lastRcsThrottle = new Dictionary<ulong, float>();
            // Child vessel has part pid=500
            var childPartPids = new HashSet<uint> { 500, 600 };

            int merged = BackgroundRecorder.MergeInheritedEngineState(
                inherited, activeEngineKeys, lastThrottle,
                activeRcsKeys, lastRcsThrottle, childPartPids);

            Assert.Equal(1, merged);
            Assert.Contains(key, activeEngineKeys);
            Assert.Equal(0.85f, lastThrottle[key]);
        }

        [Fact]
        public void MergeInheritedEngineState_EngineNotOnChild_Skipped()
        {
            // Parent had engine active on part pid=500
            ulong key = FlightRecorder.EncodeEngineKey(500, 0);
            var inherited = new InheritedEngineState
            {
                activeEngineKeys = new HashSet<ulong> { key },
                engineThrottles = new Dictionary<ulong, float> { { key, 1.0f } },
                activeRcsKeys = null,
                rcsThrottles = null
            };

            var activeEngineKeys = new HashSet<ulong>();
            var lastThrottle = new Dictionary<ulong, float>();
            var activeRcsKeys = new HashSet<ulong>();
            var lastRcsThrottle = new Dictionary<ulong, float>();
            // Child vessel does NOT have part pid=500
            var childPartPids = new HashSet<uint> { 600, 700 };

            int merged = BackgroundRecorder.MergeInheritedEngineState(
                inherited, activeEngineKeys, lastThrottle,
                activeRcsKeys, lastRcsThrottle, childPartPids);

            Assert.Equal(0, merged);
            Assert.Empty(activeEngineKeys);
        }

        [Fact]
        public void MergeInheritedEngineState_AlreadySeeded_UpgradesThrottle()
        {
            // Parent had engine at throttle 0.85, child seeded at 0.0 (KSP timing lag).
            // Inherited throttle should upgrade the zero to the parent's value.
            ulong key = FlightRecorder.EncodeEngineKey(500, 0);
            var inherited = new InheritedEngineState
            {
                activeEngineKeys = new HashSet<ulong> { key },
                engineThrottles = new Dictionary<ulong, float> { { key, 0.85f } },
                activeRcsKeys = null,
                rcsThrottles = null
            };

            var activeEngineKeys = new HashSet<ulong> { key }; // already seeded
            var lastThrottle = new Dictionary<ulong, float> { { key, 0.0f } }; // zero from SeedEngines
            var activeRcsKeys = new HashSet<ulong>();
            var lastRcsThrottle = new Dictionary<ulong, float>();
            var childPartPids = new HashSet<uint> { 500 };

            int merged = BackgroundRecorder.MergeInheritedEngineState(
                inherited, activeEngineKeys, lastThrottle,
                activeRcsKeys, lastRcsThrottle, childPartPids);

            Assert.Equal(1, merged); // throttle upgraded
            Assert.Equal(0.85f, lastThrottle[key]); // inherited value replaces zero
        }

        [Fact]
        public void MergeInheritedEngineState_AlreadySeeded_HigherThrottlePreserved()
        {
            // Parent had engine at throttle 0.5, child already seeded at 0.8 (live state is better).
            // Inherited throttle should NOT downgrade.
            ulong key = FlightRecorder.EncodeEngineKey(500, 0);
            var inherited = new InheritedEngineState
            {
                activeEngineKeys = new HashSet<ulong> { key },
                engineThrottles = new Dictionary<ulong, float> { { key, 0.5f } },
                activeRcsKeys = null,
                rcsThrottles = null
            };

            var activeEngineKeys = new HashSet<ulong> { key };
            var lastThrottle = new Dictionary<ulong, float> { { key, 0.8f } };
            var activeRcsKeys = new HashSet<ulong>();
            var lastRcsThrottle = new Dictionary<ulong, float>();
            var childPartPids = new HashSet<uint> { 500 };

            int merged = BackgroundRecorder.MergeInheritedEngineState(
                inherited, activeEngineKeys, lastThrottle,
                activeRcsKeys, lastRcsThrottle, childPartPids);

            Assert.Equal(0, merged); // not upgraded — existing is higher
            Assert.Equal(0.8f, lastThrottle[key]); // original preserved
        }

        [Fact]
        public void MergeInheritedEngineState_RcsOnChild_Merged()
        {
            // Parent had RCS active on part pid=300, moduleIndex=1
            ulong key = FlightRecorder.EncodeEngineKey(300, 1);
            var inherited = new InheritedEngineState
            {
                activeEngineKeys = null,
                engineThrottles = null,
                activeRcsKeys = new HashSet<ulong> { key },
                rcsThrottles = new Dictionary<ulong, float> { { key, 0.6f } }
            };

            var activeEngineKeys = new HashSet<ulong>();
            var lastThrottle = new Dictionary<ulong, float>();
            var activeRcsKeys = new HashSet<ulong>();
            var lastRcsThrottle = new Dictionary<ulong, float>();
            var childPartPids = new HashSet<uint> { 300 };

            int merged = BackgroundRecorder.MergeInheritedEngineState(
                inherited, activeEngineKeys, lastThrottle,
                activeRcsKeys, lastRcsThrottle, childPartPids);

            Assert.Equal(1, merged);
            Assert.Contains(key, activeRcsKeys);
            Assert.Equal(0.6f, lastRcsThrottle[key]);
        }

        [Fact]
        public void MergeInheritedEngineState_MixedEngineAndRcs_BothMerged()
        {
            // Parent had one engine and one RCS, both on child vessel
            ulong engineKey = FlightRecorder.EncodeEngineKey(500, 0);
            ulong rcsKey = FlightRecorder.EncodeEngineKey(600, 0);
            var inherited = new InheritedEngineState
            {
                activeEngineKeys = new HashSet<ulong> { engineKey },
                engineThrottles = new Dictionary<ulong, float> { { engineKey, 1.0f } },
                activeRcsKeys = new HashSet<ulong> { rcsKey },
                rcsThrottles = new Dictionary<ulong, float> { { rcsKey, 0.3f } }
            };

            var activeEngineKeys = new HashSet<ulong>();
            var lastThrottle = new Dictionary<ulong, float>();
            var activeRcsKeys = new HashSet<ulong>();
            var lastRcsThrottle = new Dictionary<ulong, float>();
            var childPartPids = new HashSet<uint> { 500, 600 };

            int merged = BackgroundRecorder.MergeInheritedEngineState(
                inherited, activeEngineKeys, lastThrottle,
                activeRcsKeys, lastRcsThrottle, childPartPids);

            Assert.Equal(2, merged);
            Assert.Contains(engineKey, activeEngineKeys);
            Assert.Contains(rcsKey, activeRcsKeys);
            Assert.Equal(1.0f, lastThrottle[engineKey]);
            Assert.Equal(0.3f, lastRcsThrottle[rcsKey]);
        }

        [Fact]
        public void MergeInheritedEngineState_MissingThrottleDict_DefaultsToOne()
        {
            // Parent had engine active but no throttle dictionary
            ulong key = FlightRecorder.EncodeEngineKey(500, 0);
            var inherited = new InheritedEngineState
            {
                activeEngineKeys = new HashSet<ulong> { key },
                engineThrottles = null, // no throttle data
                activeRcsKeys = null,
                rcsThrottles = null
            };

            var activeEngineKeys = new HashSet<ulong>();
            var lastThrottle = new Dictionary<ulong, float>();
            var activeRcsKeys = new HashSet<ulong>();
            var lastRcsThrottle = new Dictionary<ulong, float>();
            var childPartPids = new HashSet<uint> { 500 };

            int merged = BackgroundRecorder.MergeInheritedEngineState(
                inherited, activeEngineKeys, lastThrottle,
                activeRcsKeys, lastRcsThrottle, childPartPids);

            Assert.Equal(1, merged);
            Assert.Equal(1f, lastThrottle[key]); // throttle defaults to 1f when dict is null
        }

        [Fact]
        public void MergeInheritedEngineState_ThrottleDictPresentButKeyMissing_DefaultsToOne()
        {
            // Parent had engine active but throttle dict doesn't contain this key
            // (edge case: activeEngineKeys and engineThrottles out of sync)
            ulong key = FlightRecorder.EncodeEngineKey(500, 0);
            ulong otherKey = FlightRecorder.EncodeEngineKey(600, 0);
            var inherited = new InheritedEngineState
            {
                activeEngineKeys = new HashSet<ulong> { key },
                engineThrottles = new Dictionary<ulong, float> { { otherKey, 0.5f } }, // has entries, but NOT for 'key'
                activeRcsKeys = null,
                rcsThrottles = null
            };

            var activeEngineKeys = new HashSet<ulong>();
            var lastThrottle = new Dictionary<ulong, float>();
            var activeRcsKeys = new HashSet<ulong>();
            var lastRcsThrottle = new Dictionary<ulong, float>();
            var childPartPids = new HashSet<uint> { 500 };

            int merged = BackgroundRecorder.MergeInheritedEngineState(
                inherited, activeEngineKeys, lastThrottle,
                activeRcsKeys, lastRcsThrottle, childPartPids);

            Assert.Equal(1, merged);
            Assert.Equal(1f, lastThrottle[key]); // throttle defaults to 1f when key missing from dict
        }

        [Fact]
        public void MergeInheritedEngineState_MultipleEngines_OnlyChildPidsMerged()
        {
            // Parent had 3 engines, child vessel only has 2 of those parts
            ulong key1 = FlightRecorder.EncodeEngineKey(100, 0); // on child
            ulong key2 = FlightRecorder.EncodeEngineKey(200, 0); // NOT on child
            ulong key3 = FlightRecorder.EncodeEngineKey(300, 0); // on child
            var inherited = new InheritedEngineState
            {
                activeEngineKeys = new HashSet<ulong> { key1, key2, key3 },
                engineThrottles = new Dictionary<ulong, float>
                {
                    { key1, 0.9f }, { key2, 0.8f }, { key3, 0.7f }
                },
                activeRcsKeys = null,
                rcsThrottles = null
            };

            var activeEngineKeys = new HashSet<ulong>();
            var lastThrottle = new Dictionary<ulong, float>();
            var activeRcsKeys = new HashSet<ulong>();
            var lastRcsThrottle = new Dictionary<ulong, float>();
            var childPartPids = new HashSet<uint> { 100, 300 }; // no 200

            int merged = BackgroundRecorder.MergeInheritedEngineState(
                inherited, activeEngineKeys, lastThrottle,
                activeRcsKeys, lastRcsThrottle, childPartPids);

            Assert.Equal(2, merged);
            Assert.Contains(key1, activeEngineKeys);
            Assert.DoesNotContain(key2, activeEngineKeys);
            Assert.Contains(key3, activeEngineKeys);
            Assert.Equal(0.9f, lastThrottle[key1]);
            Assert.Equal(0.7f, lastThrottle[key3]);
        }

        [Fact]
        public void MergeInheritedEngineState_LogsPerItemAndSummary()
        {
            var logLines = new List<string>();
            ParsekLog.SuppressLogging = false;
            ParsekLog.TestSinkForTesting = line => logLines.Add(line);

            try
            {
                ulong key = FlightRecorder.EncodeEngineKey(500, 2);
                var inherited = new InheritedEngineState
                {
                    activeEngineKeys = new HashSet<ulong> { key },
                    engineThrottles = new Dictionary<ulong, float> { { key, 0.75f } },
                    activeRcsKeys = null,
                    rcsThrottles = null
                };

                var activeEngineKeys = new HashSet<ulong>();
                var lastThrottle = new Dictionary<ulong, float>();
                var activeRcsKeys = new HashSet<ulong>();
                var lastRcsThrottle = new Dictionary<ulong, float>();
                var childPartPids = new HashSet<uint> { 500 };

                BackgroundRecorder.MergeInheritedEngineState(
                    inherited, activeEngineKeys, lastThrottle,
                    activeRcsKeys, lastRcsThrottle, childPartPids);

                // Per-item verbose log
                Assert.Contains(logLines, l =>
                    l.Contains("[BgRecorder]") &&
                    l.Contains("Inherited engine key merged") &&
                    l.Contains("pid=500") &&
                    l.Contains("midx=2") &&
                    l.Contains("#298"));
            }
            finally
            {
                ParsekLog.ResetTestOverrides();
                ParsekLog.SuppressLogging = true;
            }
        }

        [Fact]
        public void MergeInheritedEngineState_NonOperationalOnChild_SkippedT58()
        {
            // T58: Parent had engine running at 0.8, child has the engine part (in allEngineKeys)
            // but SeedEngines determined it's non-operational (not in activeEngineKeys).
            // This happens after staging when fuel is severed. Should NOT inherit.
            ulong key = FlightRecorder.EncodeEngineKey(500, 0);
            var inherited = new InheritedEngineState
            {
                activeEngineKeys = new HashSet<ulong> { key },
                engineThrottles = new Dictionary<ulong, float> { { key, 0.8f } }
            };
            var activeEngineKeys = new HashSet<ulong>(); // NOT seeded (non-operational)
            var lastThrottle = new Dictionary<ulong, float>();
            var activeRcsKeys = new HashSet<ulong>();
            var lastRcsThrottle = new Dictionary<ulong, float>();
            var childPartPids = new HashSet<uint> { 500 };
            var allEngineKeys = new HashSet<ulong> { key }; // SeedEngines found it, but not operational

            int merged = BackgroundRecorder.MergeInheritedEngineState(
                inherited, activeEngineKeys, lastThrottle,
                activeRcsKeys, lastRcsThrottle, childPartPids, allEngineKeys);

            Assert.Equal(0, merged);
            Assert.DoesNotContain(key, activeEngineKeys);
            Assert.False(lastThrottle.ContainsKey(key));
        }

        [Fact]
        public void MergeInheritedEngineState_NotInAllEngineKeys_StillMergedT58()
        {
            // Engine not found by SeedEngines at all (KSP timing) — should still inherit.
            ulong key = FlightRecorder.EncodeEngineKey(500, 0);
            var inherited = new InheritedEngineState
            {
                activeEngineKeys = new HashSet<ulong> { key },
                engineThrottles = new Dictionary<ulong, float> { { key, 0.8f } }
            };
            var activeEngineKeys = new HashSet<ulong>();
            var lastThrottle = new Dictionary<ulong, float>();
            var activeRcsKeys = new HashSet<ulong>();
            var lastRcsThrottle = new Dictionary<ulong, float>();
            var childPartPids = new HashSet<uint> { 500 };
            var allEngineKeys = new HashSet<ulong>(); // SeedEngines didn't find this engine at all

            int merged = BackgroundRecorder.MergeInheritedEngineState(
                inherited, activeEngineKeys, lastThrottle,
                activeRcsKeys, lastRcsThrottle, childPartPids, allEngineKeys);

            Assert.Equal(1, merged);
            Assert.Contains(key, activeEngineKeys);
            Assert.Equal(0.8f, lastThrottle[key]);
        }

        [Fact]
        public void MergeInheritedEngineState_NullAllEngineKeys_BackwardCompatT58()
        {
            // allEngineKeys=null (backward compat) — should merge like before.
            ulong key = FlightRecorder.EncodeEngineKey(500, 0);
            var inherited = new InheritedEngineState
            {
                activeEngineKeys = new HashSet<ulong> { key },
                engineThrottles = new Dictionary<ulong, float> { { key, 0.7f } }
            };
            var activeEngineKeys = new HashSet<ulong>();
            var lastThrottle = new Dictionary<ulong, float>();
            var activeRcsKeys = new HashSet<ulong>();
            var lastRcsThrottle = new Dictionary<ulong, float>();
            var childPartPids = new HashSet<uint> { 500 };

            int merged = BackgroundRecorder.MergeInheritedEngineState(
                inherited, activeEngineKeys, lastThrottle,
                activeRcsKeys, lastRcsThrottle, childPartPids, allEngineKeys: null);

            Assert.Equal(1, merged);
            Assert.Contains(key, activeEngineKeys);
        }

        [Fact]
        public void MergeInheritedEngineState_NonOperationalLogs_T58()
        {
            var logLines = new List<string>();
            ParsekLog.SuppressLogging = false;
            ParsekLog.TestSinkForTesting = line => logLines.Add(line);
            try
            {
                ulong key = FlightRecorder.EncodeEngineKey(500, 0);
                var inherited = new InheritedEngineState
                {
                    activeEngineKeys = new HashSet<ulong> { key },
                    engineThrottles = new Dictionary<ulong, float> { { key, 0.8f } }
                };
                var activeEngineKeys = new HashSet<ulong>();
                var lastThrottle = new Dictionary<ulong, float>();
                var activeRcsKeys = new HashSet<ulong>();
                var lastRcsThrottle = new Dictionary<ulong, float>();
                var childPartPids = new HashSet<uint> { 500 };
                var allEngineKeys = new HashSet<ulong> { key };

                BackgroundRecorder.MergeInheritedEngineState(
                    inherited, activeEngineKeys, lastThrottle,
                    activeRcsKeys, lastRcsThrottle, childPartPids, allEngineKeys);

                Assert.Contains(logLines, l =>
                    l.Contains("[BgRecorder]") &&
                    l.Contains("non-operational on child") &&
                    l.Contains("T58"));
            }
            finally
            {
                ParsekLog.ResetTestOverrides();
                ParsekLog.SuppressLogging = true;
            }
        }

        private static RecordingFinalizationCache MakeFinalizationCache(
            string recordingId,
            uint vesselPid,
            TerminalState terminalState,
            double terminalUT,
            params OrbitSegment[] predictedSegments)
        {
            var cache = new RecordingFinalizationCache
            {
                RecordingId = recordingId,
                VesselPersistentId = vesselPid,
                Owner = FinalizationCacheOwner.BackgroundLoaded,
                Status = FinalizationCacheStatus.Fresh,
                CachedAtUT = terminalUT - 5.0,
                RefreshReason = "unit-test",
                LastObservedUT = terminalUT - 5.0,
                LastObservedBodyName = "Kerbin",
                LastSituation = terminalState == TerminalState.Orbiting
                    ? Vessel.Situations.ORBITING
                    : Vessel.Situations.FLYING,
                LastWasInAtmosphere = terminalState == TerminalState.Destroyed,
                TailStartsAtUT = predictedSegments != null && predictedSegments.Length > 0
                    ? predictedSegments[0].startUT
                    : terminalUT,
                TerminalUT = terminalUT,
                TerminalState = terminalState,
                TerminalBodyName = "Kerbin",
                PredictedSegments = new List<OrbitSegment>()
            };

            if (predictedSegments != null)
            {
                for (int i = 0; i < predictedSegments.Length; i++)
                    cache.PredictedSegments.Add(predictedSegments[i]);
            }

            return cache;
        }

        private static OrbitSegment Segment(double startUT, double endUT)
        {
            return new OrbitSegment
            {
                bodyName = "Kerbin",
                startUT = startUT,
                endUT = endUT,
                semiMajorAxis = 700000.0,
                eccentricity = 0.1,
                inclination = 2.0,
                longitudeOfAscendingNode = 3.0,
                argumentOfPeriapsis = 4.0,
                meanAnomalyAtEpoch = 0.5,
                epoch = startUT,
                isPredicted = true
            };
        }

        #endregion
    }
}
