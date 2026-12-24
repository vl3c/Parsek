using System;
using System.Collections.Generic;
using UnityEngine;
using Xunit;

namespace Parsek.Tests
{
    [Collection("Sequential")]
    public class RecordingFinalizationCacheProducerTests : IDisposable
    {
        private readonly List<string> logLines = new List<string>();

        public RecordingFinalizationCacheProducerTests()
        {
            RecordingFinalizationCacheProducer.ResetForTesting();
            IncompleteBallisticSceneExitFinalizer.ResetForTesting();
            ParsekLog.ResetTestOverrides();
            ParsekLog.SuppressLogging = false;
            ParsekLog.VerboseOverrideForTesting = true;
            ParsekLog.TestSinkForTesting = line => logLines.Add(line);
        }

        public void Dispose()
        {
            RecordingFinalizationCacheProducer.ResetForTesting();
            IncompleteBallisticSceneExitFinalizer.ResetForTesting();
            ParsekLog.ResetTestOverrides();
            ParsekLog.SuppressLogging = true;
        }

        [Fact]
        public void ShouldRefresh_StableCoastDigestUnchanged_DoesNotRefreshAfterCadence()
        {
            bool refresh = RecordingFinalizationCacheProducer.ShouldRefresh(
                lastRefreshUT: 100.0,
                currentUT: 120.0,
                intervalUT: 5.0,
                force: false,
                previousDigest: "Kerbin|sit=ORBITING|atmo=False|thrust=False",
                currentDigest: "Kerbin|sit=ORBITING|atmo=False|thrust=False",
                requiresPeriodicRefresh: false);

            Assert.False(refresh);
        }

        [Fact]
        public void ShouldRefresh_DynamicState_RefreshesAfterCadence()
        {
            bool beforeCadence = RecordingFinalizationCacheProducer.ShouldRefresh(
                100.0, 104.0, 5.0, false, "same", "same", requiresPeriodicRefresh: true);
            bool afterCadence = RecordingFinalizationCacheProducer.ShouldRefresh(
                100.0, 105.0, 5.0, false, "same", "same", requiresPeriodicRefresh: true);

            Assert.False(beforeCadence);
            Assert.True(afterCadence);
        }

        // catches: ten boosters dropped together all paying for their refresh on one frame, a
        // state change being held back, and a step without a refresh holding the first one.
        [Theory]
        [InlineData(105.0, "same", true)]
        [InlineData(105.0, "changed", false)]
        [InlineData(104.98, "same", false)]
        [InlineData(double.NaN, "same", false)]
        public void PeriodicRefresh_WaitsOnlyBehindAnotherOfTheSameStep(
            double lastPeriodicBuildUT, string currentDigest, bool waits)
        {
            Assert.Equal(waits, RecordingFinalizationCacheProducer.PeriodicRefreshWaitsForNextStep(
                lastPeriodicBuildUT, 105.0, "same", currentDigest));
        }

        [Fact]
        public void ShouldRefresh_ForceBypassesDigestAndCadence()
        {
            bool refresh = RecordingFinalizationCacheProducer.ShouldRefresh(
                100.0, 100.5, 5.0, true, "same", "same", requiresPeriodicRefresh: false);

            Assert.True(refresh);
        }

        [Fact]
        public void ShouldRefresh_DigestChangeRefreshesImmediately()
        {
            bool refresh = RecordingFinalizationCacheProducer.ShouldRefresh(
                100.0, 101.0, 5.0, false,
                "Kerbin|sit=ORBITING|atmo=False|thrust=False",
                "Mun|sit=ORBITING|atmo=False|thrust=False",
                requiresPeriodicRefresh: false);

            Assert.True(refresh);
        }

        [Fact]
        public void HasMeaningfulThrust_UsesActiveEngineAndRcsThrottle()
        {
            // RCS-only arm: the engine arm is false here (throttle 0.0 is below
            // the meaningful-throttle threshold), so the RCS call decides.
            var engineKeys = new HashSet<ulong> { 1ul };
            var engineThrottle = new Dictionary<ulong, float> { [1ul] = 0.0f };
            var rcsKeys = new HashSet<ulong> { 2ul };
            var rcsThrottle = new Dictionary<ulong, float> { [2ul] = 0.25f };

            Assert.True(RecordingFinalizationCacheProducer.HasMeaningfulThrust(
                engineKeys,
                engineThrottle,
                rcsKeys,
                rcsThrottle));
        }

        [Fact]
        public void HasMeaningfulThrust_EngineOnlyThrottle_IsTrue()
        {
            // Mirror of the RCS-only cell: with both RCS sets empty the ENGINE
            // arm is the deciding term, so dropping the engine call at
            // RecordingFinalizationCacheProducer.cs:631 reds here.
            var engineKeys = new HashSet<ulong> { 1ul };
            var engineThrottle = new Dictionary<ulong, float> { [1ul] = 0.5f };

            Assert.True(RecordingFinalizationCacheProducer.HasMeaningfulThrust(
                engineKeys,
                engineThrottle,
                new HashSet<ulong>(),
                new Dictionary<ulong, float>()));
        }

        [Fact]
        public void HasMeaningfulThrust_AllThrottlesBelowThreshold_IsFalse()
        {
            // Negative case: an active engine key and an active RCS key that both
            // sit at zero throttle must not read as thrust, so neither arm may be
            // relaxed into a bare key-count check.
            var engineKeys = new HashSet<ulong> { 1ul };
            var engineThrottle = new Dictionary<ulong, float> { [1ul] = 0.0f };
            var rcsKeys = new HashSet<ulong> { 2ul };
            var rcsThrottle = new Dictionary<ulong, float> { [2ul] = 0.0f };

            Assert.False(RecordingFinalizationCacheProducer.HasMeaningfulThrust(
                engineKeys,
                engineThrottle,
                rcsKeys,
                rcsThrottle));
        }

        [Fact]
        public void IsSurfaceTerminalSituation_ClassifiesLandedSplashedAndPrelaunch()
        {
            Assert.True(RecordingFinalizationCacheProducer.IsSurfaceTerminalSituation(Vessel.Situations.LANDED));
            Assert.True(RecordingFinalizationCacheProducer.IsSurfaceTerminalSituation(Vessel.Situations.SPLASHED));
            Assert.True(RecordingFinalizationCacheProducer.IsSurfaceTerminalSituation(Vessel.Situations.PRELAUNCH));
            Assert.False(RecordingFinalizationCacheProducer.IsSurfaceTerminalSituation(Vessel.Situations.ORBITING));
        }

        [Fact]
        public void LogRefreshSummary_ZeroRecordNoClassification_Suppressed()
        {
            RecordingFinalizationCacheProducer.LogRefreshSummary(
                FinalizationCacheOwner.BackgroundOnRails,
                "unit-zero-records",
                recordingsExamined: 0,
                alreadyClassified: 0,
                newlyClassified: 0);

            Assert.Equal(0, CountLogLines(
                "[Parsek][INFO][Extrapolator]",
                "FinalizerCache refresh summary",
                "reason=unit-zero-records"));
        }

        /// <summary>
        /// 2026-04-25 log-hygiene fix: a no-delta refresh pass
        /// (newlyClassified=0) routes through Verbose instead of Info so the
        /// 156× per-session periodic Info spam stops without losing the
        /// diagnostic line entirely. Pinned shape:
        /// <c>recordingsExamined=1 alreadyClassified=0 newlyClassified=0</c>
        /// (matches the playtest's most common spammy form).
        /// </summary>
        [Fact]
        public void LogRefreshSummary_NoDeltaPass_RoutesThroughVerbose()
        {
            RecordingFinalizationCacheProducer.LogRefreshSummary(
                FinalizationCacheOwner.ActiveRecorder,
                "periodic",
                recordingsExamined: 1,
                alreadyClassified: 0,
                newlyClassified: 0);

            Assert.Equal(0, CountLogLines(
                "[Parsek][INFO][Extrapolator]",
                "FinalizerCache refresh summary",
                "reason=periodic",
                "newlyClassified=0"));
            Assert.Equal(1, CountLogLines(
                "[Parsek][VERBOSE][Extrapolator]",
                "FinalizerCache refresh summary",
                "reason=periodic",
                "alreadyClassified=0",
                "newlyClassified=0"));
        }

        /// <summary>
        /// A refresh pass that produces a fresh classification keeps Info,
        /// because crossing from unclassified to classified is the milestone
        /// the diagnostic was originally built to surface.
        /// </summary>
        [Fact]
        public void LogRefreshSummary_FreshClassification_StaysInfo()
        {
            RecordingFinalizationCacheProducer.LogRefreshSummary(
                FinalizationCacheOwner.ActiveRecorder,
                "periodic",
                recordingsExamined: 1,
                alreadyClassified: 0,
                newlyClassified: 1);

            Assert.Equal(1, CountLogLines(
                "[Parsek][INFO][Extrapolator]",
                "FinalizerCache refresh summary",
                "reason=periodic",
                "newlyClassified=1"));
        }

        /// <summary>
        /// Stable no-delta refresh summaries are time-rate-limited by
        /// owner/recording/state. The second emission carries suppressed=N
        /// instead of producing one exact repeat per periodic refresh.
        /// </summary>
        [Fact]
        public void LogRefreshSummary_NoDeltaStablePass_RateLimitsRepeats()
        {
            double clockSeconds = 0.0;
            ParsekLog.ClockOverrideForTesting = () => clockSeconds;

            for (int i = 0; i < 10; i++)
            {
                RecordingFinalizationCacheProducer.LogRefreshSummary(
                    FinalizationCacheOwner.ActiveRecorder,
                    "periodic",
                    recordingsExamined: 1,
                    alreadyClassified: 0,
                    newlyClassified: 0,
                    recordingId: "rec-stable-finalizer",
                    vesselPid: 42u,
                    status: FinalizationCacheStatus.Fresh,
                    terminalState: TerminalState.Orbiting,
                    predictedSegmentCount: 1);
            }

            Assert.Equal(1, CountLogLines(
                "[Parsek][VERBOSE][Extrapolator]",
                "FinalizerCache refresh summary",
                "reason=periodic"));

            clockSeconds += 31.0;
            RecordingFinalizationCacheProducer.LogRefreshSummary(
                FinalizationCacheOwner.ActiveRecorder,
                "periodic",
                recordingsExamined: 1,
                alreadyClassified: 0,
                newlyClassified: 0,
                recordingId: "rec-stable-finalizer",
                vesselPid: 42u,
                status: FinalizationCacheStatus.Fresh,
                terminalState: TerminalState.Orbiting,
                predictedSegmentCount: 1);

            Assert.Contains(logLines, l =>
                l.Contains("[Parsek][VERBOSE][Extrapolator]")
                && l.Contains("FinalizerCache refresh summary")
                && l.Contains("rec=rec-stable-finalizer")
                && l.Contains("suppressed=9"));
            Assert.Equal(0, CountLogLines(
                "[Parsek][INFO][Extrapolator]",
                "FinalizerCache refresh summary",
                "rec-stable-finalizer"));
        }

        [Fact]
        public void LogRefreshSummary_CrossRecordingIdentitiesDoNotShareRateLimitWindow()
        {
            double clockSeconds = 0.0;
            ParsekLog.ClockOverrideForTesting = () => clockSeconds;
            const uint sharedVesselPid = 111u;
            // Intentional: VerboseOnChange identity is keyed by recordingId, not vessel pid.
            var first = new Recording
            {
                RecordingId = "rec-refresh-a",
                VesselPersistentId = sharedVesselPid
            };
            var second = new Recording
            {
                RecordingId = "rec-refresh-b",
                VesselPersistentId = sharedVesselPid
            };

            LogStableRefresh(first);
            LogStableRefresh(second);

            Assert.Equal(1, CountLogLines(
                "[Parsek][VERBOSE][Extrapolator]",
                "FinalizerCache refresh summary",
                "rec=rec-refresh-a"));
            Assert.Equal(1, CountLogLines(
                "[Parsek][VERBOSE][Extrapolator]",
                "FinalizerCache refresh summary",
                "rec=rec-refresh-b"));

            LogStableRefresh(first);
            LogStableRefresh(second);

            Assert.Equal(1, CountLogLines(
                "[Parsek][VERBOSE][Extrapolator]",
                "FinalizerCache refresh summary",
                "rec=rec-refresh-a"));
            Assert.Equal(1, CountLogLines(
                "[Parsek][VERBOSE][Extrapolator]",
                "FinalizerCache refresh summary",
                "rec=rec-refresh-b"));

            clockSeconds += 31.0;
            LogStableRefresh(first);
            LogStableRefresh(second);

            Assert.Contains(logLines, l =>
                l.Contains("[Parsek][VERBOSE][Extrapolator]")
                && l.Contains("FinalizerCache refresh summary")
                && l.Contains("rec=rec-refresh-a")
                && l.Contains("suppressed=1"));
            Assert.Contains(logLines, l =>
                l.Contains("[Parsek][VERBOSE][Extrapolator]")
                && l.Contains("FinalizerCache refresh summary")
                && l.Contains("rec=rec-refresh-b")
                && l.Contains("suppressed=1"));
        }

        [Fact]
        public void LogRefreshSummary_RepeatedClassification_InfoOnceThenVerboseRateLimited()
        {
            double clockSeconds = 0.0;
            ParsekLog.ClockOverrideForTesting = () => clockSeconds;

            for (int i = 0; i < 5; i++)
            {
                RecordingFinalizationCacheProducer.LogRefreshSummary(
                    FinalizationCacheOwner.BackgroundLoaded,
                    "background_periodic",
                    recordingsExamined: 1,
                    alreadyClassified: 0,
                    newlyClassified: 1,
                    recordingId: "rec-destroyed-finalizer",
                    vesselPid: 77u,
                    status: FinalizationCacheStatus.Fresh,
                    terminalState: TerminalState.Destroyed,
                    predictedSegmentCount: 0);
            }

            Assert.Equal(1, CountLogLines(
                "[Parsek][INFO][Extrapolator]",
                "FinalizerCache refresh summary",
                "rec=rec-destroyed-finalizer"));

            clockSeconds += 31.0;
            RecordingFinalizationCacheProducer.LogRefreshSummary(
                FinalizationCacheOwner.BackgroundLoaded,
                "background_periodic",
                recordingsExamined: 1,
                alreadyClassified: 0,
                newlyClassified: 1,
                recordingId: "rec-destroyed-finalizer",
                vesselPid: 77u,
                status: FinalizationCacheStatus.Fresh,
                terminalState: TerminalState.Destroyed,
                predictedSegmentCount: 0);

            Assert.Contains(logLines, l =>
                l.Contains("[Parsek][VERBOSE][Extrapolator]")
                && l.Contains("FinalizerCache refresh summary")
                && l.Contains("rec=rec-destroyed-finalizer")
                && l.Contains("suppressed=3"));
        }

        [Fact]
        public void TryBuildFromLiveVessel_SurfaceTerminal_CachesSurfaceMetadataAndLogs()
        {
            var vessel = new FakeVesselView
            {
                PersistentIdValue = 101u,
                SituationValue = Vessel.Situations.LANDED,
                BodyNameValue = "Kerbin",
                LatitudeValue = 1.25,
                LongitudeValue = -74.5,
                AltitudeValue = 12.0,
                HeightFromTerrainValue = 3.5,
                GroundAltitudeValue = 8.5,
                SurfaceRelativeRotationValue = Quaternion.identity
            };
            var recording = new Recording
            {
                RecordingId = "rec-live-landed",
                VesselPersistentId = 101u
            };

            bool built = RecordingFinalizationCacheProducer.TryBuildFromLiveVessel(
                recording,
                vessel,
                125.0,
                FinalizationCacheOwner.ActiveRecorder,
                "unit-live-surface",
                hasMeaningfulThrust: false,
                out RecordingFinalizationCache cache);

            Assert.True(built);
            Assert.Equal(FinalizationCacheStatus.Fresh, cache.Status);
            Assert.Equal(TerminalState.Landed, cache.TerminalState);
            Assert.Equal(125.0, cache.TerminalUT);
            Assert.True(cache.TerminalPosition.HasValue);
            Assert.Equal(1.25, cache.TerminalPosition.Value.latitude);
            Assert.Equal(8.5, cache.TerrainHeightAtEnd);
            Assert.Contains(logLines, line =>
                line.Contains("[Parsek][VERBOSE][FinalizerCache]") &&
                line.Contains("Refresh accepted") &&
                line.Contains("rec=rec-live-landed") &&
                line.Contains("terminal=Landed"));
        }

        /// <summary>
        /// A surface end caches the ground's height above sea level, never the vessel's height
        /// above the ground (todo TERRAIN-HEIGHT-AT-END-HOLDS-HEIGHT-ABOVE-GROUND). The rows: a
        /// booster on the pad grounds, which stand about 3 m above the bare ground
        /// (mun-orbit-recorded 998cc41e); a booster on the Mun's high ground; a splashed one,
        /// where stock's heightFromTerrain is the height above the sea floor, or the altitude
        /// itself when its ray finds no floor (Vessel.UpdatePosVel); and an unknown ground.
        /// </summary>
        [Theory]
        [InlineData(Vessel.Situations.LANDED, 67.99, 0.215, 64.5, 64.5)]
        [InlineData(Vessel.Situations.LANDED, 4196.77, 4.72, 4192.04, 4192.04)]
        [InlineData(Vessel.Situations.LANDED, 1.2, -1.0, 0.4, 0.4)]
        [InlineData(Vessel.Situations.SPLASHED, 0.3, 500.3, -500.0, -500.0)]
        [InlineData(Vessel.Situations.SPLASHED, 0.3, 0.3, -898.9, -898.9)]
        [InlineData(Vessel.Situations.LANDED, 67.99, 0.215, double.NaN, null)]
        public void TryBuildFromLiveVessel_SurfaceTerminal_CachesTheGroundHeightAboveSeaLevel(
            Vessel.Situations situation, double altitude, double heightFromTerrain, double ground,
            double? expected)
        {
            var vessel = new FakeVesselView
            {
                PersistentIdValue = 102u,
                SituationValue = situation,
                BodyNameValue = "Kerbin",
                AltitudeValue = altitude,
                HeightFromTerrainValue = heightFromTerrain,
                GroundAltitudeValue = ground,
                SurfaceRelativeRotationValue = Quaternion.identity
            };

            bool built = RecordingFinalizationCacheProducer.TryBuildFromLiveVessel(
                new Recording { RecordingId = "rec-ground", VesselPersistentId = 102u },
                vessel,
                125.0,
                FinalizationCacheOwner.BackgroundLoaded,
                "background_debris_end",
                hasMeaningfulThrust: false,
                out RecordingFinalizationCache cache);

            Assert.True(built);
            Assert.Equal(expected, cache.TerrainHeightAtEnd);
        }

        [Fact]
        public void TryBuildFromLiveVessel_DestroyEventReason_OverridesSurfaceTerminal_StampsDestroyed()
        {
            // Repro for the v0.9.2 "auto-seal because landed" Re-Fly dialog
            // bug: when the active vessel impacts the ground, KSP flips
            // Situation to LANDED for a moment before the destroy_event
            // fires. Without this branch the surface-terminal short-circuit
            // would stamp TerminalState.Landed and the merge dialog's reasons
            // list would read "landed" on a recording the player saw as a
            // crash. What makes it fail: a producer that runs
            // TryBuildSurfaceTerminalCache before checking the
            // destroy_event reason would store TerminalState.Landed here.
            var vessel = new FakeVesselView
            {
                PersistentIdValue = 303u,
                SituationValue = Vessel.Situations.LANDED,
                BodyNameValue = "Kerbin",
                LatitudeValue = -0.0972,
                LongitudeValue = -74.5577,
                AltitudeValue = 75.2,
                HeightFromTerrainValue = 1.1,
                SurfaceRelativeRotationValue = Quaternion.identity
            };
            var recording = new Recording
            {
                RecordingId = "rec-live-destroyed",
                VesselPersistentId = 303u
            };

            bool built = RecordingFinalizationCacheProducer.TryBuildFromLiveVessel(
                recording,
                vessel,
                160.0,
                FinalizationCacheOwner.ActiveRecorder,
                "destroy_event",
                hasMeaningfulThrust: false,
                out RecordingFinalizationCache cache);

            Assert.True(built);
            Assert.Equal(FinalizationCacheStatus.Fresh, cache.Status);
            Assert.Equal(TerminalState.Destroyed, cache.TerminalState);
            Assert.Equal(160.0, cache.TerminalUT);
            Assert.Equal("Kerbin", cache.TerminalBodyName);
            // Eager recording mutation is what protects against same-frame
            // follow-up refreshes clobbering the stamp; see
            // TryBuildFromLiveVessel_DestroyEventThenPartDieSameLandedSituation_KeepsDestroyed.
            Assert.Equal(TerminalState.Destroyed, recording.TerminalStateValue);
            Assert.Contains(logLines, line =>
                line.Contains("[Parsek][INFO][FinalizerCache]") &&
                line.Contains("Destroy-reason override") &&
                line.Contains("rec=rec-live-destroyed") &&
                line.Contains("reason=destroy_event") &&
                line.Contains("situation=LANDED") &&
                line.Contains("eagerRecordingStamp=True"));
            Assert.Contains(logLines, line =>
                line.Contains("[Parsek][VERBOSE][FinalizerCache]") &&
                line.Contains("Refresh accepted") &&
                line.Contains("rec=rec-live-destroyed") &&
                line.Contains("terminal=Destroyed"));
        }

        [Fact]
        public void TryBuildFromLiveVessel_BackgroundDestroyReason_OverridesSurfaceTerminal_StampsDestroyed()
        {
            // Same bug class on the background-vessel destroy path: when
            // BackgroundRecorder.OnBackgroundVesselWillDestroy fires for a
            // BG vessel whose last sampled Situation was LANDED, the
            // background_destroy refresh must stamp Destroyed, not Landed.
            var vessel = new FakeVesselView
            {
                PersistentIdValue = 404u,
                SituationValue = Vessel.Situations.LANDED,
                BodyNameValue = "Kerbin",
                LatitudeValue = 1.0,
                LongitudeValue = 2.0,
                AltitudeValue = 30.0,
                SurfaceRelativeRotationValue = Quaternion.identity
            };
            var recording = new Recording
            {
                RecordingId = "rec-bg-destroyed",
                VesselPersistentId = 404u
            };

            bool built = RecordingFinalizationCacheProducer.TryBuildFromLiveVessel(
                recording,
                vessel,
                250.0,
                FinalizationCacheOwner.BackgroundLoaded,
                "background_destroy",
                hasMeaningfulThrust: false,
                out RecordingFinalizationCache cache);

            Assert.True(built);
            Assert.Equal(FinalizationCacheStatus.Fresh, cache.Status);
            Assert.Equal(TerminalState.Destroyed, cache.TerminalState);
            Assert.Equal(250.0, cache.TerminalUT);
            Assert.Equal("Kerbin", cache.TerminalBodyName);
            Assert.Equal(TerminalState.Destroyed, recording.TerminalStateValue);
            Assert.Contains(logLines, line =>
                line.Contains("[Parsek][INFO][FinalizerCache]") &&
                line.Contains("Destroy-reason override") &&
                line.Contains("rec=rec-bg-destroyed") &&
                line.Contains("reason=background_destroy") &&
                line.Contains("situation=LANDED"));
        }

        [Fact]
        public void TryBuildFromLiveVessel_DestroyEventThenPartDieSameLandedSituation_KeepsDestroyed()
        {
            // Sequencing race: KSP can fire onPartDie / onPartJointBreak for
            // residual parts AFTER OnVesselWillDestroy and BEFORE the vessel
            // is GC'd. If the destroy-reason branch only stamps cache state,
            // the follow-up part_die refresh (which is NOT a destroy reason)
            // would skip the new branch, then re-reach TryBuildSurfaceTerminalCache
            // on the still-LANDED situation and re-stamp Landed. The
            // canonical fix is the eager recording.TerminalStateValue mutation
            // in PopulateDestroyEventTerminalCache: the second refresh's
            // TryBuildAlreadyClassifiedDestroyedSkip catches it and the cache
            // preserves Destroyed. What makes it fail: omitting the eager
            // recording mutation would let the second refresh clobber the
            // cache back to Landed.
            var vessel = new FakeVesselView
            {
                PersistentIdValue = 606u,
                SituationValue = Vessel.Situations.LANDED,
                BodyNameValue = "Kerbin",
                LatitudeValue = 1.0,
                LongitudeValue = 2.0,
                AltitudeValue = 12.0,
                SurfaceRelativeRotationValue = Quaternion.identity
            };
            var recording = new Recording
            {
                RecordingId = "rec-destroy-then-part-die",
                VesselPersistentId = 606u
            };

            bool destroyBuilt = RecordingFinalizationCacheProducer.TryBuildFromLiveVessel(
                recording,
                vessel,
                400.0,
                FinalizationCacheOwner.ActiveRecorder,
                "destroy_event",
                hasMeaningfulThrust: false,
                out RecordingFinalizationCache destroyCache);

            Assert.True(destroyBuilt);
            Assert.Equal(TerminalState.Destroyed, destroyCache.TerminalState);
            Assert.Equal(TerminalState.Destroyed, recording.TerminalStateValue);

            bool partDieBuilt = RecordingFinalizationCacheProducer.TryBuildFromLiveVessel(
                recording,
                vessel,
                400.05,
                FinalizationCacheOwner.ActiveRecorder,
                "part_die",
                hasMeaningfulThrust: false,
                out RecordingFinalizationCache partDieCache);

            Assert.False(partDieBuilt);
            Assert.True(RecordingFinalizationCacheProducer.IsAlreadyClassifiedDestroyedSkip(partDieCache));
            Assert.Equal(TerminalState.Destroyed, partDieCache.TerminalState);
            Assert.Equal(TerminalState.Destroyed, recording.TerminalStateValue);

            bool periodicBuilt = RecordingFinalizationCacheProducer.TryBuildFromLiveVessel(
                recording,
                vessel,
                400.10,
                FinalizationCacheOwner.ActiveRecorder,
                "periodic",
                hasMeaningfulThrust: false,
                out RecordingFinalizationCache periodicCache);

            Assert.False(periodicBuilt);
            Assert.True(RecordingFinalizationCacheProducer.IsAlreadyClassifiedDestroyedSkip(periodicCache));
            Assert.Equal(TerminalState.Destroyed, periodicCache.TerminalState);
        }

        [Fact]
        public void TryBuildFromLiveVessel_DestroyEventReason_DoesNotOverwriteExistingTerminalStateValue()
        {
            // Defensive guard: PopulateDestroyEventTerminalCache only stamps
            // recording.TerminalStateValue when it is null. A recording that
            // already has a terminal verdict (e.g. set by the Applier on a
            // prior refresh, or by a separate code path) must not be silently
            // overwritten by an eager Destroyed stamp from this branch. The
            // cache itself still stamps Destroyed - that is the in-flight
            // signal - but the recording's authoritative terminal state is
            // left as-is for the Applier / call site to reconcile.
            var vessel = new FakeVesselView
            {
                PersistentIdValue = 707u,
                SituationValue = Vessel.Situations.LANDED,
                BodyNameValue = "Kerbin",
                SurfaceRelativeRotationValue = Quaternion.identity
            };
            var recording = new Recording
            {
                RecordingId = "rec-preexisting-terminal",
                VesselPersistentId = 707u,
                TerminalStateValue = TerminalState.Landed
            };

            bool built = RecordingFinalizationCacheProducer.TryBuildFromLiveVessel(
                recording,
                vessel,
                500.0,
                FinalizationCacheOwner.ActiveRecorder,
                "destroy_event",
                hasMeaningfulThrust: false,
                out RecordingFinalizationCache cache);

            Assert.True(built);
            Assert.Equal(TerminalState.Destroyed, cache.TerminalState);
            // Recording's pre-existing verdict preserved.
            Assert.Equal(TerminalState.Landed, recording.TerminalStateValue);
            Assert.Contains(logLines, line =>
                line.Contains("[Parsek][INFO][FinalizerCache]") &&
                line.Contains("Destroy-reason override") &&
                line.Contains("eagerRecordingStamp=False"));
        }

        [Fact]
        public void TryBuildFromLiveVessel_NonDestroyReason_LandedSituationStillStampsLanded()
        {
            // Negative pair to the destroy_event override: ordinary refresh
            // reasons (periodic, joint_break, part_die, etc.) must keep the
            // surface-terminal short-circuit so a vessel that genuinely
            // lands without dying still classifies as Landed. What makes it
            // fail: an over-broad IsDestroyRefreshReason that catches every
            // ground-contact reason would regress normal landed-terminal
            // recording.
            var vessel = new FakeVesselView
            {
                PersistentIdValue = 505u,
                SituationValue = Vessel.Situations.LANDED,
                BodyNameValue = "Kerbin",
                SurfaceRelativeRotationValue = Quaternion.identity
            };
            var recording = new Recording
            {
                RecordingId = "rec-live-landed-periodic",
                VesselPersistentId = 505u
            };

            bool built = RecordingFinalizationCacheProducer.TryBuildFromLiveVessel(
                recording,
                vessel,
                300.0,
                FinalizationCacheOwner.ActiveRecorder,
                "periodic",
                hasMeaningfulThrust: false,
                out RecordingFinalizationCache cache);

            Assert.True(built);
            Assert.Equal(TerminalState.Landed, cache.TerminalState);
        }

        private static void OverrideDefaultFinalizer(TerminalState terminal, double terminalUT, bool withSegment)
        {
            RecordingFinalizationCacheProducer.TryBuildDefaultFinalizationResultOverrideForTesting =
                (Recording recording, Vessel vessel, double refreshUT, out IncompleteBallisticFinalizationResult result) =>
                {
                    var segments = new List<OrbitSegment>();
                    if (withSegment)
                    {
                        segments.Add(new OrbitSegment
                        {
                            bodyName = "Kerbin",
                            startUT = refreshUT,
                            endUT = terminalUT,
                            semiMajorAxis = 650000.0,
                            eccentricity = 0.2,
                            inclination = 1.0
                        });
                    }
                    result = new IncompleteBallisticFinalizationResult
                    {
                        terminalState = terminal,
                        terminalUT = terminalUT,
                        extrapolatedSegmentCount = segments.Count,
                        appendedOrbitSegments = segments
                    };
                    return true;
                };
        }

        [Fact]
        public void TryBuildFromLiveVessel_GroundScanEndOrbit_CarriesTheMarkerToTheRecording()
        {
            // Owner ruling Q15: the default finalizer kept a peak-grazing tail Orbiting where its
            // ground scan stopped; the live cache must carry that, or the applied recording is an
            // Orbiting under the floor the spawn check refuses.
            RecordingFinalizationCacheProducer.TryBuildDefaultFinalizationResultOverrideForTesting =
                (Recording rec, Vessel v, double refreshUT, out IncompleteBallisticFinalizationResult result) =>
                {
                    result = new IncompleteBallisticFinalizationResult
                    {
                        terminalState = TerminalState.Orbiting,
                        terminalUT = 5000.0,
                        groundScanEndOrbit = true,
                        appendedOrbitSegments = new List<OrbitSegment>
                        {
                            new OrbitSegment
                            {
                                bodyName = "Mun", startUT = refreshUT, endUT = 5000.0,
                                semiMajorAxis = 212500.0, eccentricity = 0.035, isPredicted = true
                            }
                        }
                    };
                    return true;
                };
            var vessel = MakeFlyingView(909u, packed: false, loaded: true, inAtmosphere: false);
            var recording = new Recording { RecordingId = "rec-scan-end", VesselPersistentId = 909u };
            recording.Points.Add(new TrajectoryPoint { ut = 120.0, bodyName = "Mun", altitude = 20000.0 });

            bool built = RecordingFinalizationCacheProducer.TryBuildFromLiveVessel(
                recording,
                vessel,
                120.0,
                FinalizationCacheOwner.BackgroundLoaded,
                "periodic",
                hasMeaningfulThrust: false,
                out RecordingFinalizationCache cache);

            Assert.True(built);
            Assert.Equal(TerminalState.Orbiting, cache.TerminalState);
            Assert.True(cache.GroundScanEnd);

            bool applied = RecordingFinalizationCacheApplier.TryApply(
                recording,
                cache,
                new RecordingFinalizationCacheApplyOptions { ConsumerPath = "test_scan_end", AllowStale = true },
                out RecordingFinalizationCacheApplyResult applyResult);

            Assert.True(applied, applyResult.Status.ToString());
            Assert.Equal(TerminalState.Orbiting, recording.TerminalStateValue);
            Assert.True(recording.TerminalPredicted);
            Assert.True(recording.GroundScanEndOrbit);
        }

        [Fact]
        public void TryBuildFromLiveVessel_PackedBackgroundDestroy_CachesThePredictedFallWithoutEagerStamp()
        {
            // GS-10 / GS-11: stock deleting a packed stage in the air used to cache
            // "Destroyed now, no segments" and stamp the recording eagerly, so the confirmed
            // apply was RejectedAlreadyFinalized and the stage exploded where last seen.
            OverrideDefaultFinalizer(TerminalState.Destroyed, 190.0, withSegment: true);
            var vessel = MakeFlyingView(808u, packed: true, loaded: true, inAtmosphere: true);
            var recording = new Recording { RecordingId = "rec-stock-deleted", VesselPersistentId = 808u };
            recording.Points.Add(new TrajectoryPoint { ut = 120.0, bodyName = "Kerbin", altitude = 20000.0 });

            bool built = RecordingFinalizationCacheProducer.TryBuildFromLiveVessel(
                recording,
                vessel,
                120.0,
                FinalizationCacheOwner.BackgroundOnRails,
                "background_destroy",
                hasMeaningfulThrust: false,
                out RecordingFinalizationCache cache);

            Assert.True(built);
            Assert.Equal(TerminalState.Destroyed, cache.TerminalState);
            Assert.Equal(190.0, cache.TerminalUT);
            Assert.Single(cache.PredictedSegments);
            Assert.True(RecordingFinalizationCacheProducer.IsPredictedFallCache(cache, 120.0));
            Assert.Null(recording.TerminalStateValue);
            Assert.DoesNotContain(logLines, l => l.Contains("Destroy-reason override"));
            Assert.Contains(logLines, l => l.Contains("[Parsek][INFO][FinalizerCache]")
                && l.Contains("Stock deletion refresh")
                && l.Contains("rec=rec-stock-deleted")
                && l.Contains("outcome=predicted-impact")
                && l.Contains("terminalUT=190.000")
                && l.Contains("eagerRecordingStamp=False"));
        }

        [Fact]
        public void TryBuildFromLiveVessel_PackedBackgroundDestroy_TouchdownBecomesImpact()
        {
            OverrideDefaultFinalizer(TerminalState.Landed, 190.0, withSegment: true);
            var vessel = MakeFlyingView(809u, packed: true, loaded: false, inAtmosphere: true);
            var recording = new Recording { RecordingId = "rec-stock-touchdown", VesselPersistentId = 809u };

            Assert.True(RecordingFinalizationCacheProducer.TryBuildFromLiveVessel(
                recording, vessel, 120.0, FinalizationCacheOwner.BackgroundOnRails,
                "background_destroy", hasMeaningfulThrust: false, out RecordingFinalizationCache cache));

            Assert.Equal(TerminalState.Destroyed, cache.TerminalState);
            Assert.Equal(190.0, cache.TerminalUT);
            Assert.Single(cache.PredictedSegments);
            Assert.Contains(logLines, l => l.Contains("Stock deletion refresh")
                && l.Contains("outcome=touchdown-as-impact")
                && l.Contains("extrapolated=Landed"));
        }

        [Theory]
        [InlineData(TerminalState.Orbiting, true)]
        [InlineData(TerminalState.SubOrbital, true)]
        [InlineData(TerminalState.Destroyed, false)]
        public void TryBuildFromLiveVessel_PackedBackgroundDestroy_NoFall_IsDestroyedNow(
            TerminalState extrapolated, bool withSegment)
        {
            // An orbit (no fall) or a future Destroyed with no tail to reach it.
            OverrideDefaultFinalizer(extrapolated, 190.0, withSegment);
            var vessel = MakeFlyingView(810u, packed: true, loaded: true, inAtmosphere: true);
            var recording = new Recording { RecordingId = "rec-stock-nofall", VesselPersistentId = 810u };

            Assert.True(RecordingFinalizationCacheProducer.TryBuildFromLiveVessel(
                recording, vessel, 120.0, FinalizationCacheOwner.BackgroundOnRails,
                "background_destroy", hasMeaningfulThrust: false, out RecordingFinalizationCache cache));

            Assert.Equal(FinalizationCacheStatus.Fresh, cache.Status);
            Assert.Equal(TerminalState.Destroyed, cache.TerminalState);
            Assert.Equal(120.0, cache.TerminalUT);
            Assert.Empty(cache.PredictedSegments);
            Assert.Null(cache.TerminalOrbit);
            Assert.Null(recording.TerminalStateValue);
            Assert.Contains(logLines, l => l.Contains("Stock deletion refresh") && l.Contains("outcome=destroyed-now"));
        }

        [Fact]
        public void TryBuildFromLiveVessel_LoadedBackgroundDestroy_KeepsTheEagerStamp()
        {
            // A crash Parsek watched in physics keeps today's behavior.
            OverrideDefaultFinalizer(TerminalState.Destroyed, 190.0, withSegment: true);
            var vessel = MakeFlyingView(811u, packed: false, loaded: true, inAtmosphere: true);
            var recording = new Recording { RecordingId = "rec-loaded-crash", VesselPersistentId = 811u };

            Assert.True(RecordingFinalizationCacheProducer.TryBuildFromLiveVessel(
                recording, vessel, 120.0, FinalizationCacheOwner.BackgroundLoaded,
                "background_destroy", hasMeaningfulThrust: false, out RecordingFinalizationCache cache));

            Assert.Equal(120.0, cache.TerminalUT);
            Assert.Empty(cache.PredictedSegments);
            Assert.Equal(TerminalState.Destroyed, recording.TerminalStateValue);
            Assert.Contains(logLines, l => l.Contains("Destroy-reason override") && l.Contains("eagerRecordingStamp=True"));
        }

        [Theory]
        [InlineData("background_destroy", true, true, Vessel.Situations.FLYING, true)]
        [InlineData("background_destroy", false, false, Vessel.Situations.SUB_ORBITAL, true)]
        [InlineData("background_destroy", false, true, Vessel.Situations.FLYING, false)]
        [InlineData("background_destroy", true, true, Vessel.Situations.LANDED, false)]
        [InlineData("background_destroy", true, true, Vessel.Situations.SPLASHED, false)]
        [InlineData("background_destroy", true, true, Vessel.Situations.PRELAUNCH, false)]
        [InlineData("destroy_event", true, true, Vessel.Situations.FLYING, false)]
        [InlineData("periodic", true, true, Vessel.Situations.FLYING, false)]
        public void IsStockOnRailsDeletionRefresh_Table(
            string reason, bool packed, bool loaded, Vessel.Situations situation, bool expected)
        {
            Assert.Equal(expected, RecordingFinalizationCacheProducer.IsStockOnRailsDeletionRefresh(
                reason, packed, loaded, situation));
        }

        private static RecordingFinalizationCache MakeDestroyedCache(double terminalUT, bool withSegment, double startUT)
        {
            var cache = new RecordingFinalizationCache
            {
                RecordingId = "rec-resolve",
                VesselPersistentId = 900u,
                Owner = FinalizationCacheOwner.BackgroundOnRails,
                Status = FinalizationCacheStatus.Fresh,
                RefreshReason = "background_destroy",
                TerminalState = TerminalState.Destroyed,
                TerminalUT = terminalUT,
                TailStartsAtUT = startUT,
                PredictedSegments = new List<OrbitSegment>()
            };
            if (withSegment)
                cache.PredictedSegments.Add(new OrbitSegment
                {
                    bodyName = "Kerbin", startUT = startUT, endUT = terminalUT, semiMajorAxis = 650000.0
                });
            return cache;
        }

        [Fact]
        public void ResolveStockOnRailsDeletionCache_FreshFallWins()
        {
            var previous = MakeDestroyedCache(200.0, withSegment: true, startUT: 110.0);
            previous.RefreshReason = "periodic";
            var fresh = MakeDestroyedCache(190.0, withSegment: true, startUT: 120.0);

            var chosen = RecordingFinalizationCacheProducer.ResolveStockOnRailsDeletionCache(
                previous, fresh, 120.0, out string source);

            Assert.Same(fresh, chosen);
            Assert.Equal("fresh-fall", source);
            Assert.Equal(FinalizationCacheStatus.Fresh, previous.Status);
        }

        [Fact]
        public void ResolveStockOnRailsDeletionCache_FallsBackToThePreviousFall()
        {
            var previous = MakeDestroyedCache(200.0, withSegment: true, startUT: 110.0);
            previous.RefreshReason = "periodic";
            var freshNow = MakeDestroyedCache(120.0, withSegment: false, startUT: 120.0);

            var chosen = RecordingFinalizationCacheProducer.ResolveStockOnRailsDeletionCache(
                previous, freshNow, 120.0, out string source);

            Assert.Same(previous, chosen);
            Assert.Equal("previous-fall", source);
            Assert.Equal(FinalizationCacheStatus.Stale, chosen.Status);
            Assert.Equal(200.0, chosen.TerminalUT);
            Assert.Contains(logLines, l => l.Contains("[Parsek][INFO][FinalizerCache]")
                && l.Contains("Stock deletion cache")
                && l.Contains("source=previous-fall")
                && l.Contains("terminalUT=200.000"));
        }

        [Fact]
        public void ResolveStockOnRailsDeletionCache_NoFallAnywhere_IsDestroyedNow()
        {
            // A previous fall that already ended before the deletion is not a fall ahead.
            var previous = MakeDestroyedCache(115.0, withSegment: true, startUT: 100.0);
            var freshNow = MakeDestroyedCache(120.0, withSegment: false, startUT: 120.0);

            var chosen = RecordingFinalizationCacheProducer.ResolveStockOnRailsDeletionCache(
                previous, freshNow, 120.0, out string source);

            Assert.Same(freshNow, chosen);
            Assert.Equal("destroyed-now", source);

            Assert.Same(freshNow, RecordingFinalizationCacheProducer.ResolveStockOnRailsDeletionCache(
                null, freshNow, 120.0, out string nullSource));
            Assert.Equal("destroyed-now", nullSource);
        }

        [Fact]
        public void PackedBackgroundDestroy_ThenConfirmedDestroyedApply_AppendsThePredictedFall()
        {
            // End to end over the headless seams: the destroy refresh's cache, kept by the
            // background recorder, is what DeferredDestructionCheck applies with
            // requireDestroyedTerminal + confirmedDestroyed at the deletion UT.
            RecordingStore.SuppressLogging = true;
            OverrideDefaultFinalizer(TerminalState.Destroyed, 190.0, withSegment: true);
            var tree = new RecordingTree { Id = "tree-stock-delete", TreeName = "Stock delete" };
            var recording = new Recording
            {
                RecordingId = "rec-stock-e2e",
                VesselPersistentId = 812u,
                TreeId = tree.Id
            };
            recording.Points.Add(new TrajectoryPoint { ut = 100.0, bodyName = "Kerbin", altitude = 30000.0 });
            recording.Points.Add(new TrajectoryPoint { ut = 120.0, bodyName = "Kerbin", altitude = 20000.0 });
            tree.Recordings[recording.RecordingId] = recording;
            tree.BackgroundMap[812u] = recording.RecordingId;
            var bg = new BackgroundRecorder(tree);

            var vessel = MakeFlyingView(812u, packed: true, loaded: true, inAtmosphere: true);
            Assert.True(RecordingFinalizationCacheProducer.TryBuildFromLiveVessel(
                recording, vessel, 120.0, FinalizationCacheOwner.BackgroundOnRails,
                "background_destroy", hasMeaningfulThrust: false, out RecordingFinalizationCache cache));
            bg.AdoptFinalizationCacheForTesting(812u, recording.RecordingId, cache);

            bool applied = bg.TryApplyFinalizationCacheForBackgroundEnd(
                recording,
                812u,
                120.0,
                "DeferredDestructionCheck",
                allowStale: true,
                requireDestroyedTerminal: true,
                confirmedDestroyed: true,
                out RecordingFinalizationCacheApplyResult result);

            Assert.True(applied, result.Status.ToString());
            Assert.Equal(TerminalState.Destroyed, recording.TerminalStateValue);
            Assert.Equal(190.0, recording.ExplicitEndUT);
            Assert.Equal(1, result.AppendedSegmentCount);
            OrbitSegment tail = Assert.Single(recording.OrbitSegments);
            Assert.True(tail.isPredicted);
            Assert.Equal(120.0, tail.startUT);
            Assert.Equal(190.0, tail.endUT);
            Assert.DoesNotContain(logLines, l => l.Contains("RejectedAlreadyFinalized"));
        }

        [Fact]
        public void IsDestroyRefreshReason_MatchesDestroyEventAndBackgroundDestroyOnly()
        {
            Assert.True(RecordingFinalizationCacheProducer.IsDestroyRefreshReason("destroy_event"));
            Assert.True(RecordingFinalizationCacheProducer.IsDestroyRefreshReason("background_destroy"));
            Assert.False(RecordingFinalizationCacheProducer.IsDestroyRefreshReason("periodic"));
            Assert.False(RecordingFinalizationCacheProducer.IsDestroyRefreshReason("joint_break"));
            Assert.False(RecordingFinalizationCacheProducer.IsDestroyRefreshReason("part_die"));
            Assert.False(RecordingFinalizationCacheProducer.IsDestroyRefreshReason(null));
            Assert.False(RecordingFinalizationCacheProducer.IsDestroyRefreshReason(""));
            Assert.False(RecordingFinalizationCacheProducer.IsDestroyRefreshReason("DESTROY_EVENT"));
        }

        [Fact]
        public void TryBuildFromLiveVessel_ExtrapolatorBranch_CachesDefaultFinalizerTailAndLogs()
        {
            RecordingFinalizationCacheProducer.TryBuildDefaultFinalizationResultOverrideForTesting =
                (Recording recording, Vessel vessel, double refreshUT, out IncompleteBallisticFinalizationResult result) =>
                {
                    result = new IncompleteBallisticFinalizationResult
                    {
                        terminalState = TerminalState.Destroyed,
                        terminalUT = 180.0,
                        extrapolatedSegmentCount = 1,
                        appendedOrbitSegments = new List<OrbitSegment>
                        {
                            new OrbitSegment
                            {
                                bodyName = "Kerbin",
                                startUT = refreshUT,
                                endUT = 180.0,
                                semiMajorAxis = 650000.0,
                                eccentricity = 0.2,
                                inclination = 1.0
                            }
                        }
                    };
                    return true;
                };

            var vessel = MakeFlyingView(202u, packed: false, loaded: true, inAtmosphere: false);
            var recording = new Recording
            {
                RecordingId = "rec-live-extrapolate",
                VesselPersistentId = 202u,
                ExplicitEndUT = 100.0
            };

            bool built = RecordingFinalizationCacheProducer.TryBuildFromLiveVessel(
                recording,
                vessel,
                120.0,
                FinalizationCacheOwner.BackgroundLoaded,
                "unit-live-extrapolate",
                hasMeaningfulThrust: true,
                out RecordingFinalizationCache cache);

            Assert.True(built);
            Assert.Equal(FinalizationCacheStatus.Fresh, cache.Status);
            Assert.Equal(TerminalState.Destroyed, cache.TerminalState);
            Assert.Equal(180.0, cache.TerminalUT);
            Assert.Single(cache.PredictedSegments);
            Assert.True(cache.PredictedSegments[0].isPredicted);
            Assert.Equal(120.0, cache.TailStartsAtUT);
            Assert.Contains(logLines, line =>
                line.Contains("[Parsek][VERBOSE][FinalizerCache]") &&
                line.Contains("Refresh accepted") &&
                line.Contains("rec=rec-live-extrapolate") &&
                line.Contains("segments=1"));
        }

        private static TrackSection MakeSection(
            ReferenceFrame frame, double startUT, double endUT, params double[] frameUTs)
        {
            var section = new TrackSection
            {
                environment = SegmentEnvironment.Atmospheric,
                referenceFrame = frame,
                startUT = startUT,
                endUT = endUT,
                frames = new List<TrajectoryPoint>(),
                bodyFixedFrames = frame == ReferenceFrame.Relative ? new List<TrajectoryPoint>() : null,
                checkpoints = new List<OrbitSegment>()
            };
            for (int i = 0; i < frameUTs.Length; i++)
            {
                section.frames.Add(new TrajectoryPoint { ut = frameUTs[i], bodyName = "Kerbin" });
                if (section.bodyFixedFrames != null)
                    section.bodyFixedFrames.Add(new TrajectoryPoint { ut = frameUTs[i], bodyName = "Kerbin" });
            }
            return section;
        }

        [Fact]
        public void CollectUnflushedTrackSections_NothingHeld_ReturnsNull()
        {
            Assert.Null(RecordingFinalizationCacheProducer.CollectUnflushedTrackSections(
                null, false, default(TrackSection)));
            Assert.Null(RecordingFinalizationCacheProducer.CollectUnflushedTrackSections(
                new List<TrackSection>(), false, MakeSection(ReferenceFrame.Relative, 10.0, 0.0, 10.0)));
        }

        [Fact]
        public void CollectUnflushedTrackSections_ClosedThenOpenCopy_OpenEndsAtLastSample()
        {
            var closed = new List<TrackSection> { MakeSection(ReferenceFrame.Absolute, 10.0, 12.0, 10.0, 12.0) };
            TrackSection open = MakeSection(ReferenceFrame.Relative, 12.0, 0.0, 12.0, 12.5, 13.25);

            List<TrackSection> sections = RecordingFinalizationCacheProducer.CollectUnflushedTrackSections(
                closed, true, open);

            Assert.Equal(2, sections.Count);
            Assert.Equal(ReferenceFrame.Absolute, sections[0].referenceFrame);
            Assert.Equal(12.0, sections[0].endUT);
            Assert.Equal(ReferenceFrame.Relative, sections[1].referenceFrame);
            Assert.Equal(13.25, sections[1].endUT);
            Assert.Same(open.bodyFixedFrames, sections[1].bodyFixedFrames);
            // The recorder's open section is a struct the caller still owns: not stamped.
            Assert.Equal(0.0, open.endUT);

            // An open section with no sample yet ends where it starts.
            List<TrackSection> empty = RecordingFinalizationCacheProducer.CollectUnflushedTrackSections(
                null, true, MakeSection(ReferenceFrame.Relative, 20.0, 0.0));
            Assert.Single(empty);
            Assert.Equal(20.0, empty[0].endUT);
        }

        [Fact]
        public void WithUnflushedTrackSections_NothingUnflushed_ReturnsRecordingItself()
        {
            var recording = new Recording { RecordingId = "rec-no-unflushed" };

            Assert.Same(recording, RecordingFinalizationCacheProducer.WithUnflushedTrackSections(recording, null));
            Assert.Same(recording, RecordingFinalizationCacheProducer.WithUnflushedTrackSections(
                recording, new List<TrackSection>()));
            Assert.Null(RecordingFinalizationCacheProducer.WithUnflushedTrackSections(
                null, new List<TrackSection> { MakeSection(ReferenceFrame.Absolute, 1.0, 2.0, 1.0) }));
        }

        [Fact]
        public void WithUnflushedTrackSections_AppendsAfterFlushed_LeavesRecordingUntouched()
        {
            var recording = new Recording
            {
                RecordingId = "rec-unflushed-view",
                ParentAnchorRecordingId = null,
                EvaCrewName = "Jebediah Kerman"
            };
            recording.TrackSections.Add(MakeSection(ReferenceFrame.Absolute, 10.0, 12.0, 10.0, 12.0));
            recording.Points.Add(new TrajectoryPoint { ut = 10.0, bodyName = "Kerbin" });
            recording.Points.Add(new TrajectoryPoint { ut = 12.0, bodyName = "Kerbin" });
            recording.Points.Add(new TrajectoryPoint { ut = 12.5, bodyName = "Kerbin" });
            var unflushed = new List<TrackSection> { MakeSection(ReferenceFrame.Relative, 12.0, 12.5, 12.0, 12.5) };

            Recording view = RecordingFinalizationCacheProducer.WithUnflushedTrackSections(recording, unflushed);

            Assert.NotSame(recording, view);
            Assert.Equal(2, view.TrackSections.Count);
            Assert.Equal(ReferenceFrame.Absolute, view.TrackSections[0].referenceFrame);
            Assert.Equal(ReferenceFrame.Relative, view.TrackSections[1].referenceFrame);
            Assert.Equal("rec-unflushed-view", view.RecordingId);
            Assert.Equal("Jebediah Kerman", view.EvaCrewName);
            Assert.Same(recording.Points, view.Points);
            Assert.Single(recording.TrackSections);
            Assert.Contains(logLines, line =>
                line.Contains("[FinalizerCache]")
                && line.Contains("Refresh reads unflushed recorder sections")
                && line.Contains("rec=rec-unflushed-view")
                && line.Contains("flushed=1 unflushed=1 unflushedRelative=1 flatPoints=3"));
        }

        [Fact]
        public void TryBuildFromLiveVessel_UnflushedSections_DefaultFinalizerReadsView()
        {
            Recording seen = null;
            RecordingFinalizationCacheProducer.TryBuildDefaultFinalizationResultOverrideForTesting =
                (Recording recording, Vessel vessel, double refreshUT, out IncompleteBallisticFinalizationResult result) =>
                {
                    seen = recording;
                    result = default(IncompleteBallisticFinalizationResult);
                    return false;
                };

            var vessel = MakeFlyingView(303u, packed: false, loaded: true, inAtmosphere: true);
            var recording = new Recording
            {
                RecordingId = "rec-live-unflushed",
                VesselPersistentId = 303u,
                ExplicitEndUT = 100.0
            };
            var unflushed = new List<TrackSection> { MakeSection(ReferenceFrame.Relative, 95.0, 100.0, 95.0, 100.0) };

            RecordingFinalizationCacheProducer.TryBuildFromLiveVessel(
                recording,
                vessel,
                120.0,
                FinalizationCacheOwner.BackgroundLoaded,
                "unit-live-unflushed",
                hasMeaningfulThrust: false,
                recordingTree: null,
                unflushedTrackSections: unflushed,
                cache: out RecordingFinalizationCache cache);

            Assert.NotNull(seen);
            Assert.NotSame(recording, seen);
            Assert.Single(seen.TrackSections);
            Assert.Equal(ReferenceFrame.Relative, seen.TrackSections[0].referenceFrame);
            Assert.Empty(recording.TrackSections);
            Assert.Equal("rec-live-unflushed", cache.RecordingId);

            seen = null;
            RecordingFinalizationCacheProducer.TryBuildFromLiveVessel(
                recording,
                vessel,
                125.0,
                FinalizationCacheOwner.BackgroundLoaded,
                "unit-live-no-unflushed",
                hasMeaningfulThrust: false,
                out RecordingFinalizationCache _);
            Assert.Same(recording, seen);
        }

        /// <summary>
        /// AN ORBITAL EVA RECORDS NOTHING (2026-07-30): the degrade path, pinned
        /// independently of the specific throw that exposed it.
        /// <para>
        /// The finalization cache is an OPTIMISATION, but
        /// <c>FlightRecorder.OnPhysicsFrame</c> refreshes it BEFORE it samples, so an
        /// exception escaping the refresh takes that frame's trajectory point, part
        /// events and background pass with it. In flight that meant 501
        /// ArithmeticExceptions - one per physics frame - and a ten-second orbital EVA
        /// that finalized with a single point. Not degraded: empty.
        /// </para>
        /// <para>
        /// So the contract is: whatever the extrapolator does, the refresh RETURNS. It
        /// fails loud (a WARN naming the vessel, the refresh reason and the exception),
        /// and it declines through the ordinary Failed-cache path so the caller keeps
        /// its previous cache and retries next tick.
        /// </para>
        /// </summary>
        [Fact]
        public void TryBuildFromLiveVessel_DefaultFinalizerThrows_DeclinesLoudlyInsteadOfEscaping()
        {
            RecordingFinalizationCacheProducer.TryBuildDefaultFinalizationResultOverrideForTesting =
                (Recording recording, Vessel vessel, double refreshUT, out IncompleteBallisticFinalizationResult result) =>
                {
                    result = default(IncompleteBallisticFinalizationResult);
                    throw new ArithmeticException("Function does not accept floating point Not-a-Number values.");
                };

            var vesselView = MakeFlyingView(707u, packed: false, loaded: true, inAtmosphere: false);
            var recording = new Recording
            {
                RecordingId = "rec-eva-nan-conic",
                VesselPersistentId = 707u,
                ExplicitEndUT = 422.0
            };

            bool built = RecordingFinalizationCacheProducer.TryBuildFromLiveVessel(
                recording,
                vesselView,
                432.0,
                FinalizationCacheOwner.ActiveRecorder,
                "periodic",
                hasMeaningfulThrust: false,
                out RecordingFinalizationCache cache);

            Assert.False(built);
            Assert.Equal(FinalizationCacheStatus.Failed, cache.Status);
            Assert.Equal("default-finalizer-threw", cache.DeclineReason);

            // Fail-loud, and grep-stable: the line has to name the input that broke it.
            Assert.Contains(logLines, line =>
                line.Contains("[Parsek][WARN][FinalizerCache]") &&
                line.Contains("Refresh threw") &&
                line.Contains("rec=rec-eva-nan-conic") &&
                line.Contains("pid=707") &&
                line.Contains("reason=periodic") &&
                line.Contains("exception=ArithmeticException") &&
                line.Contains("recording sampling continues"));
        }

        /// <summary>
        /// The throw must not be able to destroy a cache the recorder already has: a
        /// throwing refresh reports Failed, which is exactly what
        /// <c>TryPreservePreviousCacheAfterFailedRefresh</c> keys off to keep the last
        /// good answer, and the Failed status is what makes the next tick retry.
        /// </summary>
        [Fact]
        public void TryBuildFromLiveVessel_DefaultFinalizerThrows_LeavesThePreviousCachePreservable()
        {
            RecordingFinalizationCacheProducer.TryBuildDefaultFinalizationResultOverrideForTesting =
                (Recording recording, Vessel vessel, double refreshUT, out IncompleteBallisticFinalizationResult result) =>
                {
                    result = default(IncompleteBallisticFinalizationResult);
                    throw new ArithmeticException("Function does not accept floating point Not-a-Number values.");
                };

            var previous = new RecordingFinalizationCache
            {
                RecordingId = "rec-eva-nan-conic",
                VesselPersistentId = 707u,
                Status = FinalizationCacheStatus.Fresh,
                TerminalState = TerminalState.Orbiting,
                TerminalUT = 420.0
            };

            var vesselView = MakeFlyingView(707u, packed: false, loaded: true, inAtmosphere: false);

            bool built = RecordingFinalizationCacheProducer.TryBuildFromLiveVessel(
                new Recording { RecordingId = "rec-eva-nan-conic", VesselPersistentId = 707u },
                vesselView,
                432.0,
                FinalizationCacheOwner.ActiveRecorder,
                "periodic",
                hasMeaningfulThrust: false,
                out RecordingFinalizationCache refreshed);

            Assert.False(built);
            Assert.True(RecordingFinalizationCacheProducer.TryPreservePreviousCacheAfterFailedRefresh(
                previous,
                refreshed,
                432.0,
                "periodic",
                "Kerbin|sit=ORBITING|atmo=False|thrust=False"));

            // Preserved, not discarded: still the same terminal answer, now marked
            // Stale and carrying the throw's decline reason for the next reader.
            Assert.Equal(FinalizationCacheStatus.Stale, previous.Status);
            Assert.Equal(TerminalState.Orbiting, previous.TerminalState);
            Assert.Equal(420.0, previous.TerminalUT);
            Assert.Equal("default-finalizer-threw", previous.DeclineReason);
        }

        /// <summary>
        /// And the guard must not swallow ORDINARY declines: a finalizer that simply
        /// returns false still takes the existing decline branch, not the throw one, so
        /// the two failure modes stay distinguishable in the log.
        /// </summary>
        [Fact]
        public void TryBuildFromLiveVessel_DefaultFinalizerDeclines_KeepsTheOrdinaryDeclineReason()
        {
            RecordingFinalizationCacheProducer.TryBuildDefaultFinalizationResultOverrideForTesting =
                (Recording recording, Vessel vessel, double refreshUT, out IncompleteBallisticFinalizationResult result) =>
                {
                    result = default(IncompleteBallisticFinalizationResult);
                    return false;
                };

            var vesselView = MakeFlyingView(708u, packed: false, loaded: true, inAtmosphere: false);

            bool built = RecordingFinalizationCacheProducer.TryBuildFromLiveVessel(
                new Recording { RecordingId = "rec-ordinary-decline", VesselPersistentId = 708u },
                vesselView,
                432.0,
                FinalizationCacheOwner.ActiveRecorder,
                "periodic",
                hasMeaningfulThrust: false,
                out RecordingFinalizationCache cache);

            Assert.False(built);
            Assert.Equal("default-finalizer-declined", cache.DeclineReason);
            Assert.DoesNotContain(logLines, line => line.Contains("Refresh threw"));
        }

        [Fact]
        public void TryBuildFromLiveVessel_AlreadyDestroyed_SkipsAcrossPeriodicTicksWithoutMutatingTerminal()
        {
            int defaultFinalizerCalls = 0;
            RecordingFinalizationCacheProducer.TryBuildDefaultFinalizationResultOverrideForTesting =
                (Recording recording, Vessel vessel, double refreshUT, out IncompleteBallisticFinalizationResult result) =>
                {
                    defaultFinalizerCalls++;
                    result = new IncompleteBallisticFinalizationResult
                    {
                        terminalState = TerminalState.Destroyed,
                        terminalUT = 999.0
                    };
                    return true;
                };

            var vessel = MakeFlyingView(404u, packed: false, loaded: true, inAtmosphere: false);
            var recording = new Recording
            {
                RecordingId = "rec-already-destroyed",
                VesselPersistentId = 404u,
                TerminalStateValue = TerminalState.Destroyed,
                ExplicitEndUT = 180.0,
                TerminalOrbitBody = "Kerbin",
                TerminalOrbitSemiMajorAxis = 650000.0
            };

            bool firstBuilt = RecordingFinalizationCacheProducer.TryBuildFromLiveVessel(
                recording,
                vessel,
                120.0,
                FinalizationCacheOwner.BackgroundLoaded,
                "background_periodic",
                hasMeaningfulThrust: false,
                out RecordingFinalizationCache firstCache);
            bool secondBuilt = RecordingFinalizationCacheProducer.TryBuildFromLiveVessel(
                recording,
                vessel,
                126.0,
                FinalizationCacheOwner.BackgroundLoaded,
                "background_periodic",
                hasMeaningfulThrust: false,
                out RecordingFinalizationCache secondCache);

            Assert.False(firstBuilt);
            Assert.False(secondBuilt);
            Assert.Equal(0, defaultFinalizerCalls);
            Assert.Equal(180.0, recording.ExplicitEndUT);
            Assert.Equal("Kerbin", recording.TerminalOrbitBody);
            Assert.Equal(FinalizationCacheStatus.Failed, firstCache.Status);
            Assert.Equal(FinalizationCacheStatus.Failed, secondCache.Status);
            Assert.Equal(RecordingFinalizationCacheProducer.AlreadyClassifiedDestroyedDeclineReason, firstCache.DeclineReason);
            Assert.Equal(RecordingFinalizationCacheProducer.AlreadyClassifiedDestroyedDeclineReason, secondCache.DeclineReason);
            Assert.Equal(180.0, firstCache.TerminalUT);
            Assert.Equal(180.0, secondCache.TerminalUT);
            Assert.True(RecordingFinalizationCacheProducer.IsAlreadyClassifiedDestroyedSkip(firstCache));
            Assert.True(RecordingFinalizationCacheProducer.IsAlreadyClassifiedDestroyedSkip(secondCache));
            Assert.Contains(logLines, line =>
                line.Contains("[Parsek][VERBOSE][Extrapolator]") &&
                line.Contains("already classified Destroyed at terminalUT=180.0") &&
                line.Contains("rec-already-destroyed") &&
                line.Contains("skipping re-run"));
            // newlyClassified=0 routes through Verbose now (post-2026-04-25
            // log-hygiene pass) so 156 periodic no-op refreshes per session
            // no longer flood Info. Already-classified-only is still a no-op
            // from the player's perspective; only fresh classifications keep
            // their Info status.
            Assert.Equal(0, CountLogLines(
                "[Parsek][INFO][Extrapolator]",
                "FinalizerCache refresh summary",
                "recordingsExamined=1",
                "alreadyClassified=1",
                "newlyClassified=0"));
            Assert.Equal(1, CountLogLines(
                "[Parsek][VERBOSE][Extrapolator]",
                "FinalizerCache refresh summary",
                "recordingsExamined=1",
                "alreadyClassified=1",
                "newlyClassified=0"));
        }

        [Fact]
        public void TryBuildAlreadyClassifiedDestroyedSkip_NonFiniteTerminalUsesRefreshUt()
        {
            var recording = new Recording
            {
                RecordingId = "rec-destroyed-nonfinite-terminal",
                VesselPersistentId = 406u,
                TerminalStateValue = TerminalState.Destroyed,
                ExplicitEndUT = double.NaN
            };
            recording.Points.Add(new TrajectoryPoint { ut = double.NaN, bodyName = "Kerbin" });

            bool skipped = RecordingFinalizationCacheProducer.TryBuildAlreadyClassifiedDestroyedSkip(
                recording,
                406u,
                FinalizationCacheOwner.BackgroundLoaded,
                refreshUT: 222.0,
                reason: "unit-nonfinite-terminal",
                out RecordingFinalizationCache cache);

            Assert.True(skipped);
            Assert.Equal(FinalizationCacheStatus.Failed, cache.Status);
            Assert.Equal(RecordingFinalizationCacheProducer.AlreadyClassifiedDestroyedDeclineReason, cache.DeclineReason);
            Assert.Equal(222.0, cache.TerminalUT);
            Assert.Equal(222.0, cache.TailStartsAtUT);
        }

        [Fact]
        public void TryBuildFromLiveVessel_SubSurfaceDestroyed_LogsTransitionAndSummary()
        {
            RecordingFinalizationCacheProducer.TryBuildDefaultFinalizationResultOverrideForTesting =
                (Recording recording, Vessel vessel, double refreshUT, out IncompleteBallisticFinalizationResult result) =>
                {
                    result = new IncompleteBallisticFinalizationResult
                    {
                        terminalState = TerminalState.Destroyed,
                        terminalUT = 180.0,
                        extrapolationFailureReason = ExtrapolationFailureReason.SubSurfaceStart,
                        subSurfaceDestroyedBodyName = "Kerbin",
                        subSurfaceDestroyedAltitude = -599979.0,
                        subSurfaceDestroyedThreshold = BallisticExtrapolator.SubSurfaceDestroyedAltitude
                    };
                    return true;
                };

            var vessel = MakeFlyingView(405u, packed: false, loaded: true, inAtmosphere: false);
            var recording = new Recording
            {
                RecordingId = "rec-subsurface-transition",
                VesselPersistentId = 405u,
                ExplicitEndUT = 100.0
            };

            bool built = RecordingFinalizationCacheProducer.TryBuildFromLiveVessel(
                recording,
                vessel,
                120.0,
                FinalizationCacheOwner.BackgroundLoaded,
                "background_periodic",
                hasMeaningfulThrust: false,
                out RecordingFinalizationCache cache);

            Assert.True(built);
            Assert.Equal(TerminalState.Destroyed, cache.TerminalState);
            Assert.Equal(180.0, cache.TerminalUT);
            // Background / periodic-refresh path: the sub-surface Destroyed verdict is
            // a self-correcting transient, so it now logs at VERBOSE rather than WARN
            // (the classification, terminal=Destroyed above, is unchanged). The
            // companion "classified Destroyed" line is likewise Verbose, not INFO.
            Assert.Equal(1, CountLogLines(
                "[Parsek][VERBOSE][Extrapolator]",
                "Start rejected: sub-surface state",
                "rec=rec-subsurface-transition",
                "alt=-599979.0"));
            Assert.Equal(0, CountLogLines(
                "[Parsek][WARN][Extrapolator]",
                "Start rejected: sub-surface state",
                "rec=rec-subsurface-transition"));
            Assert.Equal(1, CountLogLines(
                "[Parsek][VERBOSE][Extrapolator]",
                "classified Destroyed by sub-surface path",
                "rec=rec-subsurface-transition",
                "terminalUT=180.0",
                "body=Kerbin"));
            // The aggregate refresh summary is a separate log, unaffected by the
            // sub-surface log-level change, and stays at INFO.
            Assert.Equal(1, CountLogLines(
                "[Parsek][INFO][Extrapolator]",
                "FinalizerCache refresh summary",
                "recordingsExamined=1",
                "alreadyClassified=0",
                "newlyClassified=1"));
        }

        [Fact]
        public void TryBuildFromLiveVessel_DefaultFinalizerSuppressed_DoesNotAcceptFreshDestroyedCache()
        {
            RecordingFinalizationCacheProducer.TryBuildDefaultFinalizationResultOverrideForTesting =
                (Recording recording, Vessel vessel, double refreshUT, out IncompleteBallisticFinalizationResult result) =>
                {
                    result = new IncompleteBallisticFinalizationResult
                    {
                        terminalState = TerminalState.Destroyed,
                        terminalUT = refreshUT,
                        extrapolationFailureReason = ExtrapolationFailureReason.SubSurfaceStart,
                        subSurfaceDestroyedBodyName = "Kerbin",
                        subSurfaceDestroyedAltitude = -599979.0,
                        subSurfaceDestroyedThreshold = BallisticExtrapolator.SubSurfaceDestroyedAltitude
                    };
                    return false;
                };

            var vessel = MakeFlyingView(407u, packed: false, loaded: true, inAtmosphere: false);
            var recording = new Recording
            {
                RecordingId = "rec-subsurface-suppressed",
                VesselPersistentId = 407u,
                ExplicitEndUT = 100.0
            };

            bool built = RecordingFinalizationCacheProducer.TryBuildFromLiveVessel(
                recording,
                vessel,
                120.0,
                FinalizationCacheOwner.BackgroundLoaded,
                "background_periodic",
                hasMeaningfulThrust: false,
                out RecordingFinalizationCache cache);

            Assert.False(built);
            Assert.Equal(FinalizationCacheStatus.Failed, cache.Status);
            Assert.Equal("subsurface-destroyed-suppressed", cache.DeclineReason);
            Assert.NotEqual(TerminalState.Destroyed, cache.TerminalState);
            Assert.DoesNotContain(logLines, line =>
                line.Contains("Refresh accepted")
                && line.Contains("rec=rec-subsurface-suppressed")
                && line.Contains("terminal=Destroyed"));
            Assert.DoesNotContain(logLines, line =>
                line.Contains("classified Destroyed by sub-surface path")
                && line.Contains("rec=rec-subsurface-suppressed"));
        }

        [Fact]
        public void TryBuildFromLiveVessel_LandedEvaReportingSubOrbital_TakesSurfaceCacheNotFinalizer()
        {
            // CS-7: a background EVA kerbal lying ragdolled on the Mun reports SUB_ORBITAL
            // (stock ground contact has no hysteresis); its live orbit is sub-surface.
            bool finalizerCalled = false;
            RecordingFinalizationCacheProducer.TryBuildDefaultFinalizationResultOverrideForTesting =
                (Recording recording, Vessel vessel, double refreshUT, out IncompleteBallisticFinalizationResult result) =>
                {
                    finalizerCalled = true;
                    result = new IncompleteBallisticFinalizationResult
                    {
                        terminalState = TerminalState.Destroyed,
                        terminalUT = refreshUT,
                        extrapolationFailureReason = ExtrapolationFailureReason.NoSolverStart
                    };
                    return false;
                };

            var vessel = MakeMunEvaView(
                409u, Vessel.Situations.SUB_ORBITAL, isEva: true, heightFromTerrain: 0.04);
            var recording = new Recording
            {
                RecordingId = "rec-mun-eva-ragdoll",
                VesselPersistentId = 409u,
                ExplicitEndUT = 100.0
            };

            bool built = RecordingFinalizationCacheProducer.TryBuildFromLiveVessel(
                recording,
                vessel,
                120.0,
                FinalizationCacheOwner.BackgroundLoaded,
                "background_periodic",
                hasMeaningfulThrust: false,
                out RecordingFinalizationCache cache);

            Assert.True(built);
            Assert.False(finalizerCalled);
            Assert.Equal(FinalizationCacheStatus.Fresh, cache.Status);
            Assert.Equal(TerminalState.Landed, cache.TerminalState);
            Assert.Equal(120.0, cache.TerminalUT);
            Assert.NotNull(cache.TerminalPosition);
            Assert.Equal(SurfaceSituation.Landed, cache.TerminalPosition.Value.situation);
            Assert.Equal("Mun", cache.TerminalPosition.Value.body);
            Assert.Contains(logLines, line =>
                line.Contains("[RecordingTree]")
                && line.Contains("EVA surface jitter: reading pid=409 as LANDED")
                && line.Contains("context=FinalizerCache")
                && line.Contains("situation=SUB_ORBITAL"));
        }

        [Fact]
        public void TryBuildFromLiveVessel_EvaWellAboveTerrain_StillReachesFinalizer()
        {
            bool finalizerCalled = false;
            RecordingFinalizationCacheProducer.TryBuildDefaultFinalizationResultOverrideForTesting =
                (Recording recording, Vessel vessel, double refreshUT, out IncompleteBallisticFinalizationResult result) =>
                {
                    finalizerCalled = true;
                    result = new IncompleteBallisticFinalizationResult
                    {
                        terminalState = TerminalState.Destroyed,
                        terminalUT = refreshUT,
                        extrapolationFailureReason = ExtrapolationFailureReason.SubSurfaceStart,
                        subSurfaceDestroyedBodyName = "Mun",
                        subSurfaceDestroyedAltitude = -199000.0,
                        subSurfaceDestroyedThreshold = BallisticExtrapolator.SubSurfaceDestroyedAltitude
                    };
                    return false;
                };

            // A jetpack hop 40 m up is real flight, so the destroyed-vessel decline keeps it.
            var vessel = MakeMunEvaView(
                410u, Vessel.Situations.SUB_ORBITAL, isEva: true, heightFromTerrain: 40.0);
            var recording = new Recording
            {
                RecordingId = "rec-mun-eva-hop",
                VesselPersistentId = 410u,
                ExplicitEndUT = 100.0
            };

            bool built = RecordingFinalizationCacheProducer.TryBuildFromLiveVessel(
                recording,
                vessel,
                120.0,
                FinalizationCacheOwner.BackgroundLoaded,
                "background_periodic",
                hasMeaningfulThrust: false,
                out RecordingFinalizationCache cache);

            Assert.False(built);
            Assert.True(finalizerCalled);
            Assert.Equal("subsurface-destroyed-suppressed", cache.DeclineReason);
        }

        [Fact]
        public void TryBuildFromLiveVessel_NonEvaNearTerrainSubSurface_KeepsDestroyedDecline()
        {
            bool finalizerCalled = false;
            RecordingFinalizationCacheProducer.TryBuildDefaultFinalizationResultOverrideForTesting =
                (Recording recording, Vessel vessel, double refreshUT, out IncompleteBallisticFinalizationResult result) =>
                {
                    finalizerCalled = true;
                    result = new IncompleteBallisticFinalizationResult
                    {
                        terminalState = TerminalState.Destroyed,
                        terminalUT = refreshUT,
                        extrapolationFailureReason = ExtrapolationFailureReason.SubSurfaceStart,
                        subSurfaceDestroyedBodyName = "Mun",
                        subSurfaceDestroyedAltitude = -199000.0,
                        subSurfaceDestroyedThreshold = BallisticExtrapolator.SubSurfaceDestroyedAltitude
                    };
                    return false;
                };

            // Debris a metre above the ground is not a kerbal: the genuine sub-surface
            // destroyed path stays exactly as it was.
            var vessel = MakeMunEvaView(
                411u, Vessel.Situations.SUB_ORBITAL, isEva: false, heightFromTerrain: 1.0);
            var recording = new Recording
            {
                RecordingId = "rec-mun-debris",
                VesselPersistentId = 411u,
                ExplicitEndUT = 100.0
            };

            bool built = RecordingFinalizationCacheProducer.TryBuildFromLiveVessel(
                recording,
                vessel,
                120.0,
                FinalizationCacheOwner.BackgroundLoaded,
                "background_periodic",
                hasMeaningfulThrust: false,
                out RecordingFinalizationCache cache);

            Assert.False(built);
            Assert.True(finalizerCalled);
            Assert.Equal(FinalizationCacheStatus.Failed, cache.Status);
            Assert.Equal("subsurface-destroyed-suppressed", cache.DeclineReason);
            Assert.DoesNotContain(logLines, line => line.Contains("EVA surface jitter"));
        }

        [Theory]
        [InlineData(true, 16, 0.04, 1)]   // EVA, SUB_ORBITAL, on the ground -> LANDED
        [InlineData(true, 8, 4.9, 1)]     // EVA, FLYING, within the band -> LANDED
        [InlineData(true, 8, 5.0, 1)]     // band edge is inclusive
        [InlineData(true, 16, 5.1, 16)]   // above the band: real flight
        [InlineData(true, 16, -1.0, 16)]  // stock -1: no terrain height (packed)
        [InlineData(true, 16, double.NaN, 16)]
        [InlineData(true, 32, 0.0, 32)]   // ORBITING untouched
        [InlineData(true, 64, 0.0, 64)]   // ESCAPING untouched
        [InlineData(true, 2, 0.0, 2)]     // SPLASHED untouched
        [InlineData(true, 1, 0.0, 1)]     // LANDED untouched
        [InlineData(false, 16, 0.04, 16)] // not a kerbal
        [InlineData(false, 8, 0.04, 8)]
        public void ResolveEvaSurfaceJitterSituation_Table(
            bool isEva, int situation, double heightFromTerrain, int expected)
        {
            Assert.Equal(
                expected,
                RecordingTree.ResolveEvaSurfaceJitterSituation(isEva, situation, heightFromTerrain));
        }

        [Fact]
        public void DetermineTerminalState_LiveEvaOnTheGroundReportingSubOrbital_ReadsLanded()
        {
            // The non-EVA and above-the-band halves are pinned by the pure table above
            // (a Vessel stub cannot reach the orbit-evidence read headless).
            Vessel kerbal = MakeVesselStub(412u, VesselType.EVA, Vessel.Situations.SUB_ORBITAL, 0.1f);

            Assert.Equal(
                TerminalState.Landed,
                RecordingTree.DetermineTerminalState((int)kerbal.situation, kerbal));
            Assert.Contains(logLines, line =>
                line.Contains("EVA surface jitter: reading pid=412 as LANDED")
                && line.Contains("context=DetermineTerminalState"));
        }

        private static Vessel MakeVesselStub(
            uint pid, VesselType type, Vessel.Situations situation, float heightFromTerrain)
        {
            var vessel = (Vessel)System.Runtime.Serialization.FormatterServices
                .GetUninitializedObject(typeof(Vessel));
            vessel.persistentId = pid;
            vessel.vesselType = type;
            vessel.situation = situation;
            vessel.heightFromTerrain = heightFromTerrain;
            return vessel;
        }

        private static FakeVesselView MakeMunEvaView(
            uint vesselPid,
            Vessel.Situations situation,
            bool isEva,
            double heightFromTerrain)
        {
            return new FakeVesselView
            {
                PersistentIdValue = vesselPid,
                SituationValue = situation,
                BodyNameValue = "Mun",
                IsPackedValue = false,
                IsLoadedValue = true,
                IsInAtmosphereValue = false,
                IsEvaValue = isEva,
                LatitudeValue = 0.7,
                LongitudeValue = 22.4,
                AltitudeValue = 1834.2,
                HeightFromTerrainValue = heightFromTerrain,
                SurfaceRelativeRotationValue = Quaternion.identity,
                OrbitValue = new RecordingFinalizationOrbitView
                {
                    ReferenceBodyName = "Mun",
                    ReferenceBodyHasAtmosphere = false,
                    ReferenceBodyAtmosphereDepth = 0.0,
                    Inclination = 0.0,
                    Eccentricity = 0.99,
                    SemiMajorAxis = 101000.0,
                    LongitudeOfAscendingNode = 0.0,
                    ArgumentOfPeriapsis = 0.0,
                    MeanAnomalyAtEpoch = 3.1,
                    Epoch = 100.0,
                    PeriapsisAltitude = -199000.0
                }
            };
        }

        [Fact]
        public void TryBuildFromLiveVessel_SuppressedSubSurfacePackedAtmospheric_DoesNotCacheDestroyedFallback()
        {
            RecordingFinalizationCacheProducer.TryBuildDefaultFinalizationResultOverrideForTesting =
                (Recording recording, Vessel vessel, double refreshUT, out IncompleteBallisticFinalizationResult result) =>
                {
                    result = new IncompleteBallisticFinalizationResult
                    {
                        terminalState = TerminalState.Destroyed,
                        terminalUT = refreshUT,
                        extrapolationFailureReason = ExtrapolationFailureReason.SubSurfaceStart,
                        subSurfaceDestroyedBodyName = "Kerbin",
                        subSurfaceDestroyedAltitude = -599979.0,
                        subSurfaceDestroyedThreshold = BallisticExtrapolator.SubSurfaceDestroyedAltitude
                    };
                    return false;
                };

            var vessel = MakeFlyingView(408u, packed: true, loaded: false, inAtmosphere: true);
            var recording = new Recording
            {
                RecordingId = "rec-subsurface-suppressed-atmo-packed",
                VesselPersistentId = 408u,
                ExplicitEndUT = 100.0
            };

            bool built = RecordingFinalizationCacheProducer.TryBuildFromLiveVessel(
                recording,
                vessel,
                120.0,
                FinalizationCacheOwner.BackgroundOnRails,
                "background_periodic",
                hasMeaningfulThrust: false,
                out RecordingFinalizationCache cache);

            Assert.False(built);
            Assert.Equal(FinalizationCacheStatus.Failed, cache.Status);
            Assert.Equal("subsurface-destroyed-suppressed", cache.DeclineReason);
            Assert.NotEqual(TerminalState.Destroyed, cache.TerminalState);
            Assert.DoesNotContain(logLines, line =>
                line.Contains("Refresh accepted")
                && line.Contains("rec=rec-subsurface-suppressed-atmo-packed")
                && line.Contains("terminal=Destroyed"));
            Assert.DoesNotContain(logLines, line =>
                line.Contains("classified Destroyed by sub-surface path")
                && line.Contains("rec=rec-subsurface-suppressed-atmo-packed"));
        }

        [Fact]
        public void TryBuildFromLiveVessel_AtmosphericPackedDefaultDecline_CachesDestroyedFallbackAndLogs()
        {
            RecordingFinalizationCacheProducer.TryBuildDefaultFinalizationResultOverrideForTesting =
                (Recording recording, Vessel vessel, double refreshUT, out IncompleteBallisticFinalizationResult result) =>
                {
                    result = default(IncompleteBallisticFinalizationResult);
                    return false;
                };

            var vessel = MakeFlyingView(303u, packed: true, loaded: false, inAtmosphere: true);
            var recording = new Recording
            {
                RecordingId = "rec-live-atmo-delete",
                VesselPersistentId = 303u,
                ExplicitEndUT = 100.0
            };

            bool built = RecordingFinalizationCacheProducer.TryBuildFromLiveVessel(
                recording,
                vessel,
                140.0,
                FinalizationCacheOwner.BackgroundOnRails,
                "unit-live-atmo-delete",
                hasMeaningfulThrust: false,
                out RecordingFinalizationCache cache);

            Assert.True(built);
            Assert.Equal(FinalizationCacheStatus.Fresh, cache.Status);
            Assert.Equal(TerminalState.Destroyed, cache.TerminalState);
            Assert.Equal(140.0, cache.TerminalUT);
            Assert.True(cache.LastWasInAtmosphere);
            Assert.Empty(cache.PredictedSegments);
            Assert.Contains(logLines, line =>
                line.Contains("[Parsek][VERBOSE][FinalizerCache]") &&
                line.Contains("Refresh accepted") &&
                line.Contains("rec=rec-live-atmo-delete") &&
                line.Contains("terminal=Destroyed"));
        }

        [Fact]
        public void TryBuildFromLiveVessel_AtmosphericPackedDeclineAboveTheDeletionAltitude_DoesNotCacheDestroyed()
        {
            // Stock deletes a packed vessel only below the 1 kPa line; one in the thin upper
            // atmosphere stays, so a declined refresh must not stamp it Destroyed.
            RecordingFinalizationCacheProducer.TryBuildDefaultFinalizationResultOverrideForTesting =
                (Recording recording, Vessel vessel, double refreshUT, out IncompleteBallisticFinalizationResult result) =>
                {
                    result = default(IncompleteBallisticFinalizationResult);
                    return false;
                };

            var vessel = MakeFlyingView(304u, packed: true, loaded: false, inAtmosphere: true);
            vessel.IsBelowDeletionAltitudeValue = false;
            vessel.AltitudeValue = 45000.0;
            var recording = new Recording
            {
                RecordingId = "rec-live-atmo-above-deletion",
                VesselPersistentId = 304u,
                ExplicitEndUT = 100.0
            };

            bool built = RecordingFinalizationCacheProducer.TryBuildFromLiveVessel(
                recording,
                vessel,
                140.0,
                FinalizationCacheOwner.BackgroundOnRails,
                "unit-live-atmo-above-deletion",
                hasMeaningfulThrust: false,
                out RecordingFinalizationCache cache);

            Assert.False(built);
            Assert.NotEqual(TerminalState.Destroyed, cache.TerminalState);
            Assert.Contains(logLines, line =>
                line.Contains("[FinalizerCache]")
                && line.Contains("Atmospheric deletion fallback skipped: pid=304")
                && line.Contains("context=default-finalizer-declined"));
        }

        [Fact]
        public void TryBuildFromLiveVessel_NullVessel_DeclinesAndLogs()
        {
            bool built = RecordingFinalizationCacheProducer.TryBuildFromLiveVessel(
                new Recording { RecordingId = "rec-live-null" },
                (IRecordingFinalizationVesselView)null,
                150.0,
                FinalizationCacheOwner.ActiveRecorder,
                "unit-live-null",
                hasMeaningfulThrust: false,
                out RecordingFinalizationCache cache);

            Assert.False(built);
            Assert.Equal(FinalizationCacheStatus.Failed, cache.Status);
            Assert.Equal("vessel-null", cache.DeclineReason);
            Assert.Contains(logLines, line =>
                line.Contains("[Parsek][VERBOSE][FinalizerCache]") &&
                line.Contains("Refresh declined") &&
                line.Contains("rec=rec-live-null") &&
                line.Contains("reason=vessel-null"));
        }

        [Fact]
        public void TryBuildFromStableOrbitSegment_CachesOrbitingTerminal()
        {
            var segment = new OrbitSegment
            {
                startUT = 100.0,
                endUT = 200.0,
                bodyName = "Mun",
                semiMajorAxis = 250000.0,
                eccentricity = 0.02,
                inclination = 6.0,
                longitudeOfAscendingNode = 12.0,
                argumentOfPeriapsis = 34.0,
                meanAnomalyAtEpoch = 0.5,
                epoch = 100.0
            };

            bool built = RecordingFinalizationCacheProducer.TryBuildFromStableOrbitSegment(
                "rec-orbit",
                42u,
                segment,
                125.0,
                FinalizationCacheOwner.BackgroundOnRails,
                "unit",
                out RecordingFinalizationCache cache);

            Assert.True(built);
            Assert.Equal(FinalizationCacheStatus.Fresh, cache.Status);
            Assert.Equal(TerminalState.Orbiting, cache.TerminalState);
            Assert.Equal(125.0, cache.TerminalUT);
            Assert.Equal("Mun", cache.TerminalOrbit.Value.bodyName);
            Assert.Empty(cache.PredictedSegments);
        }

        [Fact]
        public void TryBuildFromStableOrbitSegment_InvalidSegment_PreservesDigestForCadence()
        {
            var segment = new OrbitSegment
            {
                startUT = 100.0,
                endUT = 100.0,
                bodyName = "",
                semiMajorAxis = double.NaN,
                eccentricity = 0.02,
                epoch = 100.0
            };

            bool built = RecordingFinalizationCacheProducer.TryBuildFromStableOrbitSegment(
                "rec-invalid-orbit",
                42u,
                segment,
                125.0,
                FinalizationCacheOwner.BackgroundOnRails,
                "unit-invalid-orbit",
                out RecordingFinalizationCache cache);

            Assert.False(built);
            Assert.Equal(FinalizationCacheStatus.Failed, cache.Status);
            Assert.Equal("orbit-segment-invalid", cache.DeclineReason);
            Assert.False(string.IsNullOrEmpty(cache.LastObservedOrbitDigest));
            Assert.Contains("sma=NaN", cache.LastObservedOrbitDigest);
            Assert.Contains(logLines, line =>
                line.Contains("[Parsek][VERBOSE][FinalizerCache]") &&
                line.Contains("Refresh declined") &&
                line.Contains("rec=rec-invalid-orbit") &&
                line.Contains("reason=orbit-segment-invalid"));
        }

        [Fact]
        public void BuildOrbitSegmentDigest_IncludesEpoch()
        {
            var first = new OrbitSegment
            {
                bodyName = "Mun",
                semiMajorAxis = 250000.0,
                eccentricity = 0.02,
                inclination = 6.0,
                longitudeOfAscendingNode = 12.0,
                argumentOfPeriapsis = 34.0,
                meanAnomalyAtEpoch = 0.5,
                epoch = 100.0
            };
            OrbitSegment second = first;
            second.epoch = 140.0;

            string firstDigest = RecordingFinalizationCacheProducer.BuildOrbitSegmentDigest(first);
            string secondDigest = RecordingFinalizationCacheProducer.BuildOrbitSegmentDigest(second);

            Assert.NotEqual(firstDigest, secondDigest);
            Assert.Contains("epoch=100.000", firstDigest);
            Assert.Contains("epoch=140.000", secondDigest);
        }

        [Fact]
        public void TryTouchObservedTerminalCache_AdvancesStableTerminalWithoutRebuild()
        {
            var cache = new RecordingFinalizationCache
            {
                RecordingId = "rec-orbit",
                VesselPersistentId = 42u,
                Owner = FinalizationCacheOwner.BackgroundOnRails,
                Status = FinalizationCacheStatus.Fresh,
                TerminalState = TerminalState.Orbiting,
                TerminalUT = 100.0,
                TailStartsAtUT = 100.0,
                LastObservedUT = 100.0,
                LastObservedOrbitDigest = "old"
            };

            bool touched = RecordingFinalizationCacheProducer.TryTouchObservedTerminalCache(
                cache,
                observedUT: 140.0,
                reason: "unit-touch",
                observedDigest: "new");

            Assert.True(touched);
            Assert.Equal(140.0, cache.TerminalUT);
            Assert.Equal(140.0, cache.TailStartsAtUT);
            Assert.Equal(140.0, cache.LastObservedUT);
            Assert.Equal("unit-touch", cache.RefreshReason);
            Assert.Equal("new", cache.LastObservedOrbitDigest);
        }

        [Fact]
        public void TryTouchObservedTerminalCache_AdvancesDockedTerminalWithoutRebuild()
        {
            var cache = new RecordingFinalizationCache
            {
                RecordingId = "rec-docked",
                VesselPersistentId = 42u,
                Owner = FinalizationCacheOwner.ActiveRecorder,
                Status = FinalizationCacheStatus.Fresh,
                TerminalState = TerminalState.Docked,
                TerminalUT = 100.0,
                TailStartsAtUT = 100.0,
                LastObservedUT = 100.0,
                LastObservedOrbitDigest = "old"
            };

            bool touched = RecordingFinalizationCacheProducer.TryTouchObservedTerminalCache(
                cache,
                observedUT: 140.0,
                reason: "unit-docked-touch",
                observedDigest: "new");

            Assert.True(touched);
            Assert.Equal(140.0, cache.TerminalUT);
            Assert.Equal(140.0, cache.LastObservedUT);
            Assert.Equal("unit-docked-touch", cache.RefreshReason);
        }

        [Fact]
        public void TryTouchObservedTerminalCache_DoesNotAdvancePredictedDestroyedTail()
        {
            var cache = new RecordingFinalizationCache
            {
                RecordingId = "rec-destroyed",
                VesselPersistentId = 42u,
                Owner = FinalizationCacheOwner.ActiveRecorder,
                Status = FinalizationCacheStatus.Fresh,
                TerminalState = TerminalState.Destroyed,
                TerminalUT = 160.0,
                TailStartsAtUT = 120.0,
                PredictedSegments = new List<OrbitSegment> { new OrbitSegment { startUT = 120.0, endUT = 160.0 } }
            };

            bool touched = RecordingFinalizationCacheProducer.TryTouchObservedTerminalCache(
                cache,
                observedUT: 180.0,
                reason: "unit-touch",
                observedDigest: "new");

            Assert.False(touched);
            Assert.Equal(160.0, cache.TerminalUT);
            Assert.Equal(120.0, cache.TailStartsAtUT);
        }

        private static void LogStableRefresh(Recording recording)
        {
            RecordingFinalizationCacheProducer.LogRefreshSummary(
                FinalizationCacheOwner.ActiveRecorder,
                "periodic",
                recordingsExamined: 1,
                alreadyClassified: 0,
                newlyClassified: 0,
                recordingId: recording.RecordingId,
                vesselPid: recording.VesselPersistentId,
                status: FinalizationCacheStatus.Fresh,
                terminalState: TerminalState.Orbiting,
                predictedSegmentCount: 1);
        }

        private int CountLogLines(params string[] requiredFragments)
        {
            int count = 0;
            for (int i = 0; i < logLines.Count; i++)
            {
                bool matches = true;
                for (int j = 0; j < requiredFragments.Length; j++)
                {
                    if (!logLines[i].Contains(requiredFragments[j]))
                    {
                        matches = false;
                        break;
                    }
                }

                if (matches)
                    count++;
            }

            return count;
        }

        private static FakeVesselView MakeFlyingView(
            uint vesselPid,
            bool packed,
            bool loaded,
            bool inAtmosphere)
        {
            return new FakeVesselView
            {
                PersistentIdValue = vesselPid,
                SituationValue = Vessel.Situations.FLYING,
                BodyNameValue = "Kerbin",
                IsPackedValue = packed,
                IsLoadedValue = loaded,
                IsInAtmosphereValue = inAtmosphere,
                OrbitValue = new RecordingFinalizationOrbitView
                {
                    ReferenceBodyName = "Kerbin",
                    ReferenceBodyHasAtmosphere = true,
                    ReferenceBodyAtmosphereDepth = 70000.0,
                    ReferenceBodyPeriapsisFloorAltitude = OrbitClearanceTestValues.KerbinDeletionAltitude,
                    Inclination = 1.0,
                    Eccentricity = 0.2,
                    SemiMajorAxis = 650000.0,
                    LongitudeOfAscendingNode = 2.0,
                    ArgumentOfPeriapsis = 3.0,
                    MeanAnomalyAtEpoch = 0.4,
                    Epoch = 100.0,
                    PeriapsisAltitude = 10000.0
                }
            };
        }

        private sealed class FakeVesselView : IRecordingFinalizationVesselView
        {
            public uint PersistentIdValue;
            public Vessel.Situations SituationValue;
            public string BodyNameValue;
            public bool IsInAtmosphereValue;
            public bool IsPackedValue;
            public bool IsLoadedValue = true;
            public double LatitudeValue;
            public double LongitudeValue;
            public double AltitudeValue;
            public double HeightFromTerrainValue;
            public double GroundAltitudeValue = double.NaN;
            public bool IsEvaValue;
            public Quaternion SurfaceRelativeRotationValue;
            public RecordingFinalizationOrbitView? OrbitValue;

            public uint PersistentId => PersistentIdValue;
            public Vessel.Situations Situation => SituationValue;
            public string BodyName => BodyNameValue;
            public bool IsInAtmosphere => IsInAtmosphereValue;
            // Unset: below the deletion altitude whenever in the atmosphere (the pre-split reading).
            public bool? IsBelowDeletionAltitudeValue;
            public bool IsBelowDeletionAltitude => IsBelowDeletionAltitudeValue ?? IsInAtmosphereValue;
            public bool IsPacked => IsPackedValue;
            public bool IsLoaded => IsLoadedValue;
            public double Latitude => LatitudeValue;
            public double Longitude => LongitudeValue;
            public double Altitude => AltitudeValue;
            public double HeightFromTerrain => HeightFromTerrainValue;
            public double GroundAltitude => GroundAltitudeValue;
            public bool IsEva => IsEvaValue;
            public Quaternion SurfaceRelativeRotation => SurfaceRelativeRotationValue;
            public Vessel RawVessel => null;

            public bool TryGetOrbit(out RecordingFinalizationOrbitView orbit)
            {
                if (OrbitValue.HasValue)
                {
                    orbit = OrbitValue.Value;
                    return true;
                }

                orbit = default(RecordingFinalizationOrbitView);
                return false;
            }
        }
    }
}
