using System;
using System.Collections.Generic;
using UnityEngine;
using Xunit;

namespace Parsek.Tests
{
    /// <summary>
    /// Direct tests of the phase helpers <see cref="GhostMapPresence.ResolveMapPresenceGhostSource"/>
    /// is composed of. The end-to-end decision contract is pinned by
    /// <see cref="MapPresenceSourceResolveCharacterizationTests"/>; these cells pin each phase's
    /// own outputs, including the values a phase must leave alone.
    /// </summary>
    [Collection("Sequential")]
    public class MapPresenceSourcePhaseTests : IDisposable
    {
        /// <summary>When a hold ends, or NaN where nothing holds the ship.</summary>
        private static double HoldUntilUT(
            double endUT, IList<double> claimUTs, IList<KeyValuePair<double, double>> carrierWindows)
        {
            ContinuationTakeover takeover =
                GhostCommNetMath.ResolveContinuationTakeover(endUT, claimUTs, carrierWindows);
            return takeover.Kind == ContinuationTakeoverKind.HoldUntil ? takeover.TakeoverUT : double.NaN;
        }

        private readonly List<string> logLines = new List<string>();
        private readonly CelestialBody kerbin;
        private readonly CelestialBody mun;

        public MapPresenceSourcePhaseTests()
        {
            GhostMapPresence.ResetForTesting();
            RecordingStore.SuppressLogging = true;
            RecordingStore.ResetForTesting();
            EffectiveState.ResetCachesForTesting();
            ParsekScenario.ResetInstanceForTesting();
            kerbin = TestBodyRegistry.CreateBody("Kerbin", 600000.0, 3.5316e12);
            mun = TestBodyRegistry.CreateBody("Mun", 200000.0, 6.5138398e10);
            GhostMapPresence.FindBodyByNameForTesting = name =>
                string.Equals(name, "Mun", StringComparison.Ordinal) ? mun
                : string.Equals(name, "Kerbin", StringComparison.Ordinal) ? kerbin
                : null;
            ParsekLog.ResetTestOverrides();
            ParsekLog.SuppressLogging = false;
            ParsekLog.VerboseOverrideForTesting = true;
            ParsekLog.ClockOverrideForTesting = () => 1000.0;
            ParsekLog.ResetRateLimitsForTesting();
            ParsekLog.TestSinkForTesting = line => logLines.Add(line);
        }

        public void Dispose()
        {
            GhostMapPresence.ResetForTesting();
            RecordingStore.ResetForTesting();
            Ledger.ResetForTesting();
            EffectiveState.ResetRecoveredIndexForTesting();
            EffectiveState.ResetCachesForTesting();
            ParsekScenario.ResetInstanceForTesting();
            ParsekLog.ResetTestOverrides();
            ParsekLog.SuppressLogging = true;
        }

        private static Recording Orbiting(string id, double startUT = 100, double endUT = 200)
        {
            return new Recording
            {
                RecordingId = id,
                VesselName = "Phase " + id,
                TerminalStateValue = TerminalState.Orbiting,
                TerminalOrbitBody = "Kerbin",
                TerminalOrbitSemiMajorAxis = 700000,
                TerminalOrbitEccentricity = 0.01,
                TerminalOrbitInclination = 0.3,
                TerminalOrbitEpoch = 100,
                ExplicitStartUT = startUT,
                ExplicitEndUT = endUT,
            };
        }

        private static OrbitSegment Seg(double startUT, double endUT, string body = "Kerbin")
        {
            return new OrbitSegment
            {
                startUT = startUT, endUT = endUT, bodyName = body,
                semiMajorAxis = 694160, eccentricity = 0.05, inclination = 0.3, epoch = startUT
            };
        }

        private static TrajectoryPoint Sentinel()
        {
            return new TrajectoryPoint { ut = -7, bodyName = "Sentinel", altitude = 42 };
        }

        // ---------- TryDecideMapPresenceInputGate -------------------------------

        [Fact]
        public void InputGate_NullTrajectory_DecidesNull()
        {
            Assert.True(GhostMapPresence.TryDecideMapPresenceInputGate(
                null, false, out string reason, out string detail));
            Assert.Equal("null", reason);
            Assert.Equal("null trajectory", detail);
        }

        [Fact]
        public void InputGate_Debris_DecidesBeforeSuppression()
        {
            var rec = Orbiting("debris");
            rec.IsDebris = true;
            Assert.True(GhostMapPresence.TryDecideMapPresenceInputGate(
                rec, true, out string reason, out string detail));
            Assert.Equal("debris", reason);
            Assert.Equal("isDebris=True", detail);
        }

        [Fact]
        public void InputGate_PlaybackToggleOff_DecidesAndLogsTheSuppression()
        {
            var rec = Orbiting("toggle-off");
            rec.PlaybackEnabled = false;
            Assert.True(GhostMapPresence.TryDecideMapPresenceInputGate(
                rec, true, out string reason, out string detail));
            Assert.Equal(GhostMapPresence.TrackingStationGhostSkipPlaybackDisabled, reason);
            Assert.Equal("playbackEnabled=False", detail);
            Assert.Contains(logLines, l => l.Contains("toggle-off"));
        }

        [Fact]
        public void InputGate_Suppressed_Decides()
        {
            Assert.True(GhostMapPresence.TryDecideMapPresenceInputGate(
                Orbiting("suppressed"), true, out string reason, out string detail));
            Assert.Equal(GhostMapPresence.TrackingStationGhostSkipSuppressed, reason);
            Assert.Equal("isSuppressed=True", detail);
        }

        [Fact]
        public void InputGate_OrdinaryRecording_PassesWithNoReason()
        {
            Assert.False(GhostMapPresence.TryDecideMapPresenceInputGate(
                Orbiting("ok"), false, out string reason, out string detail));
            Assert.Null(reason);
            Assert.Null(detail);
            Assert.Empty(logLines);
        }

        // ---------- TryDecideMapPresenceMaterializedGate ------------------------

        [Fact]
        public void MaterializedGate_NotMaterialized_PassesSilently()
        {
            Assert.False(GhostMapPresence.TryDecideMapPresenceMaterializedGate(
                Orbiting("a"), "a", false, true, true, out string reason, out string detail));
            Assert.Null(reason);
            Assert.Null(detail);
            Assert.Empty(logLines);
        }

        [Fact]
        public void MaterializedGate_MaterializedOutsideLoop_AlreadySpawned()
        {
            Assert.True(GhostMapPresence.TryDecideMapPresenceMaterializedGate(
                Orbiting("a"), "a", true, false, false, out string reason, out string detail));
            Assert.Equal(GhostMapPresence.TrackingStationGhostSkipAlreadySpawned, reason);
            Assert.Equal("already spawned", detail);
            Assert.Empty(logLines);
        }

        [Fact]
        public void MaterializedGate_LiveBoundAnchorInLoop_LiveAnchorDoubleWithPid()
        {
            var rec = Orbiting("anchor");
            rec.VesselPersistentId = 4242u;
            Assert.True(GhostMapPresence.TryDecideMapPresenceMaterializedGate(
                rec, "anchor", true, true, true, out string reason, out string detail));
            Assert.Equal(GhostMapPresence.TrackingStationGhostSkipLiveAnchorDouble, reason);
            Assert.Equal("live-anchor double suppressed", detail);
            Assert.Contains(logLines, l => l.Contains("anchor-double-suppressed (live-bind event): rec=anchor anchorPid=4242"));
        }

        [Fact]
        public void MaterializedGate_LoopMemberInWindow_DrawsAlongsideAndLogs()
        {
            Assert.False(GhostMapPresence.TryDecideMapPresenceMaterializedGate(
                Orbiting("loop"), "loop", true, true, false, out string reason, out string detail));
            Assert.Null(reason);
            Assert.Null(detail);
            Assert.Contains(logLines, l => l.Contains(
                "ResolveMapPresenceGhostSource: loop member rec=loop drawing map ghost alongside persisted real vessel"));
        }

        // ---------- TryDecideMapPresenceTerminalGate ----------------------------

        [Fact]
        public void TerminalGate_LandedTerminal_PassesTheGateSinceStep9()
        {
            // Flipped by map icons step 9 (MAP-ICON-GROUND-ENDINGS): a Landed ending no longer
            // decides here; the gate passes it on to the source phases like an open flight.
            var rec = Orbiting("landed");
            rec.TerminalStateValue = TerminalState.Landed;
            Assert.False(GhostMapPresence.TryDecideMapPresenceTerminalGate(
                rec, 150, false, out TerminalState? terminal, out double _,
                out bool _, out string reason, out string _));
            Assert.Equal(TerminalState.Landed, terminal);
            Assert.Null(reason);
        }

        [Fact]
        public void TerminalGate_RecoveredTerminal_DecidesWithDefaultsForTheLaterInputs()
        {
            var rec = Orbiting("recovered");
            rec.TerminalStateValue = TerminalState.Recovered;
            Assert.True(GhostMapPresence.TryDecideMapPresenceTerminalGate(
                rec, 150, false, out TerminalState? terminal, out double activationStartUT,
                out bool region, out string reason, out string detail));
            Assert.Equal(TerminalState.Recovered, terminal);
            Assert.Equal(0.0, activationStartUT);
            Assert.False(region);
            Assert.Equal("terminal-Recovered", reason);
            Assert.Equal("terminal=Recovered", detail);
        }

        [Fact]
        public void TerminalGate_DescentContinuation_DecidesAfterResolvingActivation()
        {
            var rec = Orbiting("descent");
            Assert.True(GhostMapPresence.TryDecideMapPresenceTerminalGate(
                rec, 150, true, out TerminalState? terminal, out double activationStartUT,
                out bool _, out string reason, out string detail));
            Assert.Equal(TerminalState.Orbiting, terminal);
            Assert.Equal(PlaybackTrajectoryBoundsResolver.ResolveGhostActivationStartUT(rec), activationStartUT);
            Assert.Equal("transfer-member-descent-continuation", reason);
            Assert.StartsWith("descent-trigger transfer member handed off / landed: retire cleanly; ", detail);
        }

        [Fact]
        public void TerminalGate_EligibleTerminal_PassesWithActivationAndRegion()
        {
            var rec = Orbiting("eligible");
            Assert.False(GhostMapPresence.TryDecideMapPresenceTerminalGate(
                rec, 150, false, out TerminalState? terminal, out double activationStartUT,
                out bool region, out string reason, out string detail));
            Assert.Equal(TerminalState.Orbiting, terminal);
            Assert.Equal(PlaybackTrajectoryBoundsResolver.ResolveGhostActivationStartUT(rec), activationStartUT);
            Assert.Equal(GhostMapPresence.IsTerminalMapPresenceRegion(rec, 150), region);
            Assert.Null(reason);
            Assert.Null(detail);
        }

        // ---------- ResolveMapPresenceChainSegmentsLogged -----------------------

        [Fact]
        public void ChainSegmentsLogged_OwnSegments_ReturnedWithoutTheChainTipLine()
        {
            var rec = Orbiting("own");
            rec.OrbitSegments = new List<OrbitSegment> { Seg(100, 200) };
            List<OrbitSegment> segments = GhostMapPresence.ResolveMapPresenceChainSegmentsLogged(rec, "own");
            Assert.Single(segments);
            Assert.DoesNotContain(logLines, l => l.Contains("map-presence chain-tip segments:"));
        }

        [Fact]
        public void ChainSegmentsLogged_SplitHead_BorrowsTheTipSegmentsAndLogsOnce()
        {
            PredictedTailMapPresenceTests.RegisterSplitChain(out Recording head, out Recording tip);
            List<OrbitSegment> segments = GhostMapPresence.ResolveMapPresenceChainSegmentsLogged(head, head.RecordingId);
            Assert.Equal(tip.OrbitSegments.Count, segments.Count);
            GhostMapPresence.ResolveMapPresenceChainSegmentsLogged(head, head.RecordingId);
            Assert.Single(logLines.FindAll(l => l.Contains(
                "map-presence chain-tip segments: head=" + head.RecordingId + " tip=" + tip.RecordingId)));
        }

        // ---------- TryResolveCoveringSegmentSource -----------------------------

        [Fact]
        public void CoveringSegment_NoSegments_FalseWithDefaults()
        {
            int idx = -1;
            Assert.False(GhostMapPresence.TryResolveCoveringSegmentSource(
                Orbiting("none"), 150, null, false, false, null, false, ref idx,
                out OrbitSegment segment, out GhostMapPresence.TrackingStationGhostSource source,
                out string detail));
            Assert.Null(segment.bodyName);
            Assert.Equal(GhostMapPresence.TrackingStationGhostSource.None, source);
            Assert.Null(detail);
        }

        [Fact]
        public void CoveringSegment_CoveringSegment_SegmentSourceWithBodyAndWindow()
        {
            var rec = Orbiting("cover", 100, 30000);
            int idx = -1;
            Assert.True(GhostMapPresence.TryResolveCoveringSegmentSource(
                rec, 500, new List<OrbitSegment> { Seg(400, 600) }, false, false, null, false, ref idx,
                out OrbitSegment segment, out GhostMapPresence.TrackingStationGhostSource source,
                out string detail));
            Assert.Equal(GhostMapPresence.TrackingStationGhostSource.Segment, source);
            Assert.Equal("Kerbin", segment.bodyName);
            Assert.Equal(400.0, segment.startUT);
            Assert.Equal("segmentBody=Kerbin segmentUT=400.0-600.0", detail);
        }

        // ---------- FormatCoveringSegmentCheckpointDetail -----------------------

        [Fact]
        public void CoveringCheckpointDetail_NoCheckpoint_Null()
        {
            int idx = -1;
            Assert.Null(GhostMapPresence.FormatCoveringSegmentCheckpointDetail(
                Orbiting("plain"), 150, true, "Mun", ref idx));
        }

        [Fact]
        public void CoveringCheckpointDetail_Checkpoint_RejectedAsSaferSegment()
        {
            var rec = GhostMapSoiGapStateVectorTests.MakeSegmentAvailableRecording("seg-cp", "Mun");
            int idx = -1;
            string detail = GhostMapPresence.FormatCoveringSegmentCheckpointDetail(
                rec, 160, true, "Mun", ref idx);
            Assert.StartsWith(
                "stateVectorSource=OrbitalCheckpoint sectionUT=150.0-190.0 pointUT=150.0 stateVectorBody=Mun ", detail);
            Assert.Contains("orbitalCheckpointFallback=reject", detail);
            Assert.Contains("fallbackReason=" + GhostMapPresence.OrbitalCheckpointStateVectorRejectSaferSegment, detail);
            Assert.Equal(0, idx);
        }

        // ---------- TryAcceptCheckpointSoiGapStateVector ------------------------

        [Fact]
        public void CheckpointSoiGap_RecoveryAllowed_AcceptsAndSetsTheSkipReason()
        {
            var rec = GhostMapSoiGapStateVectorTests.MakeSoiGapRecording("soi", "Mun", "Mun");
            int idx = -1;
            string skipReason = null;
            Assert.True(GhostMapPresence.TryAcceptCheckpointSoiGapStateVector(
                rec, 160, true, "Mun", ref idx, out TrajectoryPoint point, ref skipReason,
                out string rejectReason, out string rejectDetail, out string detail));
            Assert.Equal(GhostMapPresence.SoiGapStateVectorFallbackReason, skipReason);
            Assert.Equal("Mun", point.bodyName);
            Assert.Null(rejectReason);
            Assert.Null(rejectDetail);
            Assert.Contains("orbitalCheckpointFallback=accept", detail);
        }

        [Fact]
        public void CheckpointSoiGap_RecoveryNotAllowed_RejectsAndKeepsTheSkipReason()
        {
            var rec = GhostMapSoiGapStateVectorTests.MakeSoiGapRecording("soi", "Mun", "Mun");
            int idx = -1;
            string skipReason = "kept";
            Assert.False(GhostMapPresence.TryAcceptCheckpointSoiGapStateVector(
                rec, 160, false, "Mun", ref idx, out TrajectoryPoint point, ref skipReason,
                out string rejectReason, out string rejectDetail, out string detail));
            Assert.Equal("kept", skipReason);
            Assert.Equal("Mun", point.bodyName);
            Assert.Equal(GhostMapPresence.OrbitalCheckpointStateVectorRejectNotSoiGap, rejectReason);
            Assert.Equal(detail, rejectDetail);
            Assert.Contains("orbitalCheckpointFallback=reject", detail);
        }

        [Fact]
        public void CheckpointSoiGap_NoCheckpoint_FalseWithNoRejection()
        {
            int idx = -1;
            string skipReason = "kept";
            Assert.False(GhostMapPresence.TryAcceptCheckpointSoiGapStateVector(
                Orbiting("plain"), 150, true, "Mun", ref idx, out TrajectoryPoint _, ref skipReason,
                out string rejectReason, out string rejectDetail, out string detail));
            Assert.Equal("kept", skipReason);
            Assert.Null(rejectReason);
            Assert.Null(rejectDetail);
            Assert.Null(detail);
        }

        // ---------- IsRelativeStateVectorDeferredForSegmentGap ------------------

        private static Recording WithSegments(params OrbitSegment[] segments)
        {
            var rec = Orbiting("rel");
            rec.OrbitSegments = new List<OrbitSegment>(segments);
            return rec;
        }

        [Fact]
        public void RelativeDefer_PastAndFutureSegmentsInRelativeFrame_True()
        {
            Assert.True(GhostMapPresence.IsRelativeStateVectorDeferredForSegmentGap(
                WithSegments(Seg(0, 50), Seg(300, 400)), 200, true));
        }

        [Fact]
        public void RelativeDefer_NotInRelativeFrame_False()
        {
            Assert.False(GhostMapPresence.IsRelativeStateVectorDeferredForSegmentGap(
                WithSegments(Seg(0, 50), Seg(300, 400)), 200, false));
        }

        [Fact]
        public void RelativeDefer_OnlyPastOrOnlyFutureSegment_False()
        {
            Assert.False(GhostMapPresence.IsRelativeStateVectorDeferredForSegmentGap(
                WithSegments(Seg(0, 50)), 200, true));
            Assert.False(GhostMapPresence.IsRelativeStateVectorDeferredForSegmentGap(
                WithSegments(Seg(300, 400)), 200, true));
        }

        [Fact]
        public void RelativeDefer_SegmentCoveringTheUT_NotPastNorFuture_False()
        {
            Assert.False(GhostMapPresence.IsRelativeStateVectorDeferredForSegmentGap(
                WithSegments(Seg(100, 300)), 200, true));
        }

        [Fact]
        public void RelativeDefer_NoSegments_False()
        {
            Assert.False(GhostMapPresence.IsRelativeStateVectorDeferredForSegmentGap(
                Orbiting("none"), 200, true));
        }

        // ---------- TryResolveMapPresenceStateVectorSource ----------------------

        // Reaches a body that builds a Quaternion through a Unity native (measured on mono).
        [UnityEntryFact]
        public void StateVector_PointOnlyRecording_ResolvesWithDetail()
        {
            var rec = new Recording
            {
                RecordingId = "sv",
                TerminalStateValue = TerminalState.SubOrbital,
                Points = new List<TrajectoryPoint>
                {
                    new TrajectoryPoint { ut = 100, bodyName = "Mun", altitude = 3000, velocity = new Vector3(0, 100, 0) },
                    new TrajectoryPoint { ut = 200, bodyName = "Mun", altitude = 3200, velocity = new Vector3(0, 110, 0) }
                }
            };
            int idx = -1;
            TrajectoryPoint point = Sentinel();
            Assert.True(GhostMapPresence.TryResolveMapPresenceStateVectorSource(
                rec, 150, ref idx, ref point, out bool consider, out bool defer,
                out string svSkip, out string gapDetail, out string detail));
            Assert.True(consider);
            Assert.False(defer);
            Assert.Null(gapDetail);
            Assert.Equal("Mun", point.bodyName);
            Assert.StartsWith("stateVectorBody=Mun alt=", detail);
        }

        [Fact]
        public void StateVector_SegmentRecordingOutsideRelativeFrame_NotConsideredAndPointUntouched()
        {
            var rec = WithSegments(Seg(400, 600));
            int idx = -1;
            TrajectoryPoint point = Sentinel();
            Assert.False(GhostMapPresence.TryResolveMapPresenceStateVectorSource(
                rec, 500, ref idx, ref point, out bool consider, out bool defer,
                out string svSkip, out string gapDetail, out string detail));
            Assert.False(consider);
            Assert.False(defer);
            Assert.Null(svSkip);
            Assert.Null(gapDetail);
            Assert.Null(detail);
            Assert.Equal("Sentinel", point.bodyName);
            Assert.Equal(-7.0, point.ut);
            Assert.Equal(-1, idx);
        }

        [Fact]
        public void StateVector_RelativeSegmentGap_DeferredWithReasonAndDetail()
        {
            var rec = GhostMapPresenceTests.BuildRelativeFrameRecordingBetweenOrbitSegments();
            int idx = -1;
            TrajectoryPoint point = Sentinel();
            Assert.False(GhostMapPresence.TryResolveMapPresenceStateVectorSource(
                rec, 200, ref idx, ref point, out bool consider, out bool defer,
                out string svSkip, out string gapDetail, out string detail));
            Assert.False(consider);
            Assert.True(defer);
            Assert.Equal(GhostMapPresence.TrackingStationGhostSkipRelativeStateVectorSegmentGap, svSkip);
            Assert.Equal("relativeFrame=True orbitSegmentGap=True", gapDetail);
            Assert.Null(detail);
            Assert.Equal("Sentinel", point.bodyName);
        }

        // ---------- TryDecideTerminalFallbackGate --------------------------------

        private static bool Gate(
            Recording rec, double currentUT, bool allowFallback, string rejectReason, string rejectDetail,
            out string reason, out string detail,
            bool consider = false, bool defer = false, string svSkip = null, string gapDetail = null,
            bool loopMemberInWindow = false)
        {
            return GhostMapPresence.TryDecideTerminalFallbackGate(
                rec, currentUT, rec.TerminalStateValue,
                PlaybackTrajectoryBoundsResolver.ResolveGhostActivationStartUT(rec),
                allowFallback, consider, defer, svSkip, gapDetail, rejectReason, rejectDetail,
                out reason, out detail, loopMemberInWindow);
        }

        [Fact]
        public void FallbackGate_NoFallbackAllowed_CheckpointRejectWinsAndDetailsJoinInOrder()
        {
            Assert.True(Gate(Orbiting("nf"), 500, false, "cp-reject", "cp-detail",
                out string reason, out string detail, defer: true, gapDetail: "gap-detail"));
            Assert.Equal("cp-reject", reason);
            Assert.Equal("terminalFallback=False hasOrbitSegments=False gap-detail cp-detail", detail);
        }

        [Fact]
        public void FallbackGate_TerminalNotAllowedForTerminalOrbit_Decides()
        {
            var rec = Orbiting("sub");
            rec.TerminalStateValue = TerminalState.SubOrbital;
            Assert.True(Gate(rec, 500, true, null, "cp-detail", out string reason, out string detail));
            Assert.Equal("terminal-SubOrbital", reason);
            Assert.Equal("terminal=SubOrbital terminalOrbitFallback=True cp-detail", detail);
        }

        [Fact]
        public void FallbackGate_BeforeActivation_Decides()
        {
            Assert.True(Gate(Orbiting("early", 1000, 2000), 500, true, null, null,
                out string reason, out string detail));
            Assert.Equal("before-activation", reason);
            Assert.Equal("activationStartUT=1000.0", detail);
        }

        [Fact]
        public void FallbackGate_AfterTheRecording_Passes()
        {
            Assert.False(Gate(Orbiting("done"), 500, true, null, null,
                out string reason, out string detail));
            Assert.Null(reason);
            Assert.Null(detail);
        }

        // ---------- TS-GHOSTS-OF-FINISHED-CHAIN-LEGS: successor-took-over gate --

        private const string ChainLaunchGuid = "6f1b0c2e-0000-4000-8000-0000000000c1";

        // Chain members of one launch share the vessel pid and launch guid, which is how the
        // continuation lookup finds a member's successor.
        private static Recording ChainMember(string id, int chainIndex, double startUT, double endUT)
        {
            var rec = Orbiting(id, startUT, endUT);
            rec.ChainId = "chain-ts";
            rec.ChainIndex = chainIndex;
            rec.ChainBranch = 0;
            rec.VesselPersistentId = 4242u;
            rec.RecordedVesselGuid = ChainLaunchGuid;
            return rec;
        }

        /// <summary>A committed 3-member chain [100,200] [200,300] [tipStart,tipStart+100];
        /// the middle member has a null terminal and one orbit segment over its own window,
        /// the shape of the 17 chain middles in the 2026-11-29 Steam log. A contiguous chain
        /// (tipStart 300) is the optimizer's cut; a later tipStart leaves a real gap.</summary>
        private (Recording head, Recording mid, Recording tip) CommitThreeMemberChain(double tipStartUT = 300)
        {
            var head = ChainMember("chain-head", 0, 100, 200);
            head.TerminalStateValue = null;
            var mid = ChainMember("chain-mid", 1, 200, 300);
            mid.TerminalStateValue = null;
            mid.OrbitSegments = new List<OrbitSegment> { Seg(200, 300) };
            var tip = ChainMember("chain-tip", 2, tipStartUT, tipStartUT + 100);
            RecordingStore.AddCommittedInternal(head);
            RecordingStore.AddCommittedInternal(mid);
            RecordingStore.AddCommittedInternal(tip);
            return (head, mid, tip);
        }

        /// <summary>A tip [100,200] whose terminal spawn a later continuation
        /// [600,700] supersedes; the continuation is committed only when asked.</summary>
        private static Recording SupersededTip(bool commitSuccessor)
        {
            var rec = Orbiting("superseded");
            rec.TerminalSpawnSupersededByRecordingId = "later-continuation";
            RecordingStore.AddCommittedInternal(rec);
            if (commitSuccessor)
                RecordingStore.AddCommittedInternal(Orbiting("later-continuation", 600, 700));
            return rec;
        }

        private static GhostMapPresence.TrackingStationGhostSource ResolveSource(
            Recording rec, double currentUT, out string skipReason, bool loopMemberInWindow = false)
        {
            int cachedIndex = -1;
            return GhostMapPresence.ResolveMapPresenceGhostSource(
                rec, false, false, currentUT, true, "phase-chain", ref cachedIndex,
                out OrbitSegment _, out TrajectoryPoint _, out skipReason,
                loopMemberInWindow: loopMemberInWindow);
        }

        [Fact]
        public void FallbackGate_ChainMiddlePastItsEnd_DecidesChainContinued()
        {
            var chain = CommitThreeMemberChain();
            Assert.True(Gate(chain.mid, 500, true, null, "cp-detail", out string reason, out string detail));
            Assert.Equal(GhostMapPresence.TrackingStationGhostSkipChainContinued, reason);
            Assert.Equal(
                "endUT=300.0 takeover=CarriedAtEnd successor=chain-tip successorStartUT=300.0 cp-detail",
                detail);
        }

        [Fact]
        public void ResolveSource_ChainMiddle_SegmentInsideItsWindow_NonePastItsEnd()
        {
            var chain = CommitThreeMemberChain();

            Assert.Equal(GhostMapPresence.TrackingStationGhostSource.Segment,
                ResolveSource(chain.mid, 250, out string insideReason));
            Assert.Null(insideReason);

            Assert.Equal(GhostMapPresence.TrackingStationGhostSource.None,
                ResolveSource(chain.mid, 500, out string pastReason));
            Assert.Equal(GhostMapPresence.TrackingStationGhostSkipChainContinued, pastReason);
            Assert.Contains(logLines, l =>
                l.Contains("phase-chain: rec=chain-mid currentUT=500.0 source=None reason=chain-continued"));
        }

        [Fact]
        public void ResolveSource_ChainMiddleInTheGapBeforeItsSuccessorStarts_KeepsTheTerminalOrbit()
        {
            // The next member starts at 450: from 300 to 450 the vessel really sits where the
            // middle member left it, so the middle member keeps it.
            var chain = CommitThreeMemberChain(tipStartUT: 450);
            Assert.False(Gate(chain.mid, 400, true, null, null, out string gapReason, out string _));
            Assert.Null(gapReason);
            Assert.Equal(GhostMapPresence.TrackingStationGhostSource.TerminalOrbit,
                ResolveSource(chain.mid, 400, out string resolveReason));
            Assert.Null(resolveReason);

            Assert.Equal(GhostMapPresence.TrackingStationGhostSource.None,
                ResolveSource(chain.mid, 450, out string startedReason));
            Assert.Equal(GhostMapPresence.TrackingStationGhostSkipChainContinued, startedReason);
        }

        [Fact]
        public void ResolveSource_ChainTipPastItsEnd_KeepsTheTerminalOrbit()
        {
            var chain = CommitThreeMemberChain();
            Assert.Equal(GhostMapPresence.TrackingStationGhostSource.TerminalOrbit,
                ResolveSource(chain.tip, 500, out string reason));
            Assert.Null(reason);
        }

        [Fact]
        public void ResolveSource_ChainMiddleLoopReplayPastItsEnd_KeepsTheFallback()
        {
            // A loop replay samples the loop clock, not live time: the takeover gate must not
            // touch it.
            var chain = CommitThreeMemberChain();
            Assert.False(Gate(chain.mid, 500, true, null, null, out string _, out string _,
                loopMemberInWindow: true));
            Assert.Equal(GhostMapPresence.TrackingStationGhostSource.TerminalOrbit,
                ResolveSource(chain.mid, 500, out string reason, loopMemberInWindow: true));
            Assert.Null(reason);
        }

        [Fact]
        public void FallbackGate_SpawnSupersededAfterItsSuccessorStarts_DecidesTerminalSpawnSuperseded()
        {
            var rec = SupersededTip(commitSuccessor: true);
            Assert.True(Gate(rec, 650, true, null, null, out string reason, out string detail));
            Assert.Equal(GhostMapPresence.TrackingStationGhostSkipTerminalSpawnSuperseded, reason);
            Assert.Equal(
                "endUT=200.0 takeover=HoldUntil successor=later-continuation successorStartUT=600.0", detail);

            Assert.Equal(GhostMapPresence.TrackingStationGhostSource.None,
                ResolveSource(rec, 650, out string resolveReason));
            Assert.Equal(GhostMapPresence.TrackingStationGhostSkipTerminalSpawnSuperseded, resolveReason);
        }

        [Fact]
        public void ResolveSource_SpawnSupersededInTheGapBeforeItsSuccessorStarts_KeepsTheTerminalOrbit()
        {
            // A satellite left in orbit at 200 and flown again from 600: the relay and the map
            // vessel both stay through the gap.
            var rec = SupersededTip(commitSuccessor: true);
            Assert.False(Gate(rec, 500, true, null, null, out string gapReason, out string _));
            Assert.Null(gapReason);
            Assert.Equal(GhostMapPresence.TrackingStationGhostSource.TerminalOrbit,
                ResolveSource(rec, 500, out string resolveReason));
            Assert.Null(resolveReason);
        }

        [Fact]
        public void ResolveSource_SpawnSupersededWithNoCommittedSuccessor_KeepsTheTerminalOrbit()
        {
            var rec = SupersededTip(commitSuccessor: false);
            Assert.False(Gate(rec, 650, true, null, null, out string gapReason, out string _));
            Assert.Null(gapReason);
            Assert.Equal(GhostMapPresence.TrackingStationGhostSource.TerminalOrbit,
                ResolveSource(rec, 650, out string resolveReason));
            Assert.Null(resolveReason);
        }

        [Fact]
        public void FallbackGate_SpawnSupersededInsideItsWindow_KeepsTheEarlierGate()
        {
            var rec = SupersededTip(commitSuccessor: true);
            Assert.True(Gate(rec, 150, true, null, null, out string reason, out string _));
            Assert.Equal("before-terminal-orbit", reason);
        }

        [Fact]
        public void ResolveSource_SameVesselFlownAgainLater_HoldsThroughTheGapAndGoesWhenItStarts()
        {
            // The 2026-11-29 playtest shape: #43 (P1) ends in Mun orbit at 60067.55 and #45, the
            // same vessel, starts at 60949.4 and supersedes its terminal spawn.
            const string guid = "6f1b0c2e-0000-4000-8000-000000000043";
            var p1 = Orbiting("rec-43", 59000, 60067.55);
            p1.VesselPersistentId = 777u;
            p1.RecordedVesselGuid = guid;
            p1.TerminalSpawnSupersededByRecordingId = "rec-45";
            var later = Orbiting("rec-45", 60949.4, 62000);
            later.VesselPersistentId = 777u;
            later.RecordedVesselGuid = guid;
            RecordingStore.AddCommittedInternal(p1);
            RecordingStore.AddCommittedInternal(later);

            Assert.Equal(GhostMapPresence.TrackingStationGhostSource.TerminalOrbit,
                ResolveSource(p1, 60500, out string gapReason));
            Assert.Null(gapReason);
            Assert.Equal(GhostMapPresence.TrackingStationGhostSource.None,
                ResolveSource(p1, 60949.4, out string startedReason));
            Assert.Equal(GhostMapPresence.TrackingStationGhostSkipTerminalSpawnSuperseded, startedReason);
            Assert.Equal(GhostMapPresence.TrackingStationGhostSource.None,
                ResolveSource(p1, 155478, out string _));
        }

        // catches: map presence giving the vessel to a later recording a rewind retired, and
        // the display-only hide toggle changing who owns the vessel past the end, through the
        // shared continuation core: a hidden successor still takes over at its start, a retired
        // one leaves the map vessel with the earlier recording.
        [Fact]
        public void SuccessorTookOver_HiddenSuccessorTakesOver_RetiredKeepsTheMapVessel()
        {
            const string guid = "6f1b0c2e-0000-4000-8000-0000000000bb";
            var p1 = Orbiting("rec-h43", 59000, 60067.55);
            p1.VesselPersistentId = 779u;
            p1.RecordedVesselGuid = guid;
            p1.TerminalSpawnSupersededByRecordingId = "rec-h45";
            var later = Orbiting("rec-h45", 60949.4, 62000);
            later.VesselPersistentId = 779u;
            later.RecordedVesselGuid = guid;
            RecordingStore.AddCommittedInternal(p1);
            RecordingStore.AddCommittedInternal(later);

            Assert.True(GhostMapPresence.TryDecideSuccessorTookOverPastEnd(
                p1, 61000, RecordingStore.CommittedRecordings, out string reason, out string _));
            Assert.Equal(GhostMapPresence.TrackingStationGhostSkipTerminalSpawnSuperseded, reason);

            later.PlaybackEnabled = false;
            Assert.False(GhostMapPresence.TryDecideSuccessorTookOverPastEnd(
                p1, 60500, RecordingStore.CommittedRecordings, out reason, out string _));
            Assert.True(GhostMapPresence.TryDecideSuccessorTookOverPastEnd(
                p1, 61000, RecordingStore.CommittedRecordings, out reason, out string _));
            Assert.Equal(GhostMapPresence.TrackingStationGhostSkipTerminalSpawnSuperseded, reason);

            later.PlaybackEnabled = true;
            var scenario = new ParsekScenario();
            scenario.RecordingRewindRetirements.Add(new RecordingRewindRetirement { RecordingId = "rec-h45" });
            ParsekScenario.SetInstanceForTesting(scenario);
            Assert.False(GhostMapPresence.TryDecideSuccessorTookOverPastEnd(
                p1, 61000, RecordingStore.CommittedRecordings, out reason, out string _));
            Assert.Null(reason);
        }

        // catches: the takeover rule reaching an orbiting tip that is neither a chain middle
        // nor spawn-superseded, only because another recording of the same launch exists (a
        // toggled-off, superseded or rewind-retired one is no proof the vessel moved on).
        [Fact]
        public void ResolveSource_UnchainedTipWithALaterSameLaunchRecording_KeepsTheTerminalOrbit()
        {
            const string guid = "6f1b0c2e-0000-4000-8000-0000000000aa";
            var tip = Orbiting("rec-tip", 100, 200);
            tip.VesselPersistentId = 888u;
            tip.RecordedVesselGuid = guid;
            var sameLaunch = Orbiting("rec-same-launch", 300, 400);
            sameLaunch.VesselPersistentId = 888u;
            sameLaunch.RecordedVesselGuid = guid;
            RecordingStore.AddCommittedInternal(tip);
            RecordingStore.AddCommittedInternal(sameLaunch);

            Assert.False(GhostMapPresence.TryDecideSuccessorTookOverPastEnd(
                tip, 350, RecordingStore.CommittedRecordings, out string reason, out string _));
            Assert.Null(reason);
            Assert.Equal(GhostMapPresence.TrackingStationGhostSource.TerminalOrbit,
                ResolveSource(tip, 350, out string _));
        }

        // ---------- TS-GHOSTS-OF-DOCKED-AND-EVA-LEGS: structural successors --

        private static Recording Leg(string id, uint pid, double startUT, double endUT,
            string parentBp = null, string childBp = null, TerminalState? terminal = TerminalState.Orbiting)
        {
            var rec = Orbiting(id, startUT, endUT);
            rec.VesselPersistentId = pid;
            rec.ParentBranchPointId = parentBp;
            rec.ChildBranchPointId = childBp;
            rec.TerminalStateValue = terminal;
            RecordingStore.AddCommittedInternal(rec);
            return rec;
        }

        private static bool Gone(Recording rec, double ut, out string reason)
            => GhostMapPresence.TryDecideVesselGonePastEnd(rec, ut, out reason, out string _);

        // catches: both ships of a dock keeping their map vessels after it (save 42 #307 / #312:
        // the merged ship carries one partner's PID, so the other one shares none with it).
        [Fact]
        public void ResolveSource_BothShipsOfADock_GoWhenTheMergedShipStarts()
        {
            var ship = Leg("dock-a", 11u, 100, 200, childBp: "bp-dock", terminal: TerminalState.Docked);
            var lander = Leg("dock-b", 22u, 100, 200, childBp: "bp-dock", terminal: TerminalState.Docked);
            Leg("dock-merged", 11u, 200, 300, parentBp: "bp-dock");

            foreach (Recording rec in new[] { ship, lander })
            {
                Assert.Equal(GhostMapPresence.TrackingStationGhostSource.None,
                    ResolveSource(rec, 500, out string reason));
                Assert.Equal(GhostMapPresence.TrackingStationGhostSkipBranchContinued, reason);
                Assert.Equal(GhostMapPresence.TrackingStationGhostSkipBranchContinued,
                    GhostMapPresence.ResolveTrackingStationRefreshRemovalReason(
                        rec, false, false, true, false, false, 500.0, 500.0, 0.0, rec.OrbitSegments, out _));
            }
        }

        // catches: a ship an EVA or undock left keeping its map vessel (save 42 #333, #341, #357),
        // and the kerbal or the part that left being taken for the ship.
        [Fact]
        public void SuccessorTookOver_SplitParent_GoesOnlyToTheChildThatFliesTheShipOn()
        {
            var ship = Leg("eva-ship", 11u, 100, 200, childBp: "bp-eva", terminal: null);
            var kerbal = Leg("eva-kerbal", 33u, 200, 260, parentBp: "bp-eva");
            kerbal.EvaCrewName = "Jeb";
            Assert.False(Gone(ship, 500, out string alone));
            Assert.Null(alone);

            Leg("eva-ship-on", 11u, 200.02, 300, parentBp: "bp-eva");
            Assert.False(Gone(ship, 150, out _));
            Assert.True(Gone(ship, 500, out string reason));
            Assert.Equal(GhostMapPresence.TrackingStationGhostSkipBranchContinued, reason);
        }

        // catches: a ship left in orbit and flown again later losing its map vessel in the gap.
        [Fact]
        public void SuccessorTookOver_SwitchContinuationWithANewPid_HoldsThroughTheGap()
        {
            var parked = Leg("parked", 11u, 100, 200, childBp: "bp-switch");
            var later = Leg("later", 99u, 600, 700, parentBp: "bp-switch");
            Assert.False(Gone(parked, 800, out _));
            later.SwitchSegmentSessionId = "session";
            Assert.False(Gone(parked, 599, out _));
            Assert.True(Gone(parked, 600, out string reason));
            Assert.Equal(GhostMapPresence.TrackingStationGhostSkipBranchContinued, reason);
        }

        // catches: a chain piece whose next piece has a new vessel PID keeping its map vessel
        // (save 42 #121 / #122).
        [Fact]
        public void SuccessorTookOver_NextChainPieceWithANewPid_TakesOver()
        {
            var chain = CommitThreeMemberChain(tipStartUT: 450);
            chain.tip.VesselPersistentId = 777u;
            chain.tip.RecordedVesselGuid = "6f1b0c2e-0000-4000-8000-0000000000c2";
            Assert.False(Gone(chain.mid, 449, out _));
            Assert.True(Gone(chain.mid, 450, out string reason));
            Assert.Equal(GhostMapPresence.TrackingStationGhostSkipChainContinued, reason);
            Assert.False(Gone(chain.tip, 900, out _));
        }

        // catches: the vessel given to a branch child a rewind retired.
        [Fact]
        public void SuccessorTookOver_RetiredBranchChild_LeavesTheMapVessel()
        {
            var ship = Leg("undock-ship", 11u, 100, 200, childBp: "bp-undock");
            Leg("undock-ship-on", 11u, 200, 300, parentBp: "bp-undock");
            var scenario = new ParsekScenario();
            scenario.RecordingRewindRetirements.Add(
                new RecordingRewindRetirement { RecordingId = "undock-ship-on" });
            ParsekScenario.SetInstanceForTesting(scenario);
            Assert.False(Gone(ship, 500, out string reason));
            Assert.Null(reason);
        }

        // ---------- TS-GHOST-OF-TERMINATED-VESSEL --

        // catches: a vessel the player terminated or recovered coming back as a map ghost for
        // good (save 42 #130, #137, #205), and the ghost going before the moment it was removed.
        [Theory]
        [InlineData(GameActionType.VesselTerminated)]
        [InlineData(GameActionType.VesselRecovered)]
        [InlineData(GameActionType.VesselDestroyed)] // another flight destroyed it
        public void ResolveSource_VesselThePlayerRemoved_GoesFromThatMomentOn(GameActionType type)
        {
            var rec = Leg("removed", 11u, 100, 200);
            bool destroyed = type == GameActionType.VesselDestroyed;
            foreach (double ut in new[] { 900.0, 600.0 })
                Ledger.AddAction(new GameAction
                {
                    UT = ut, Type = type,
                    RecordingId = destroyed ? "attacker" : "removed",
                    LostRecordingId = destroyed ? "removed" : null,
                });
            EffectiveState.ResetCachesForTesting();

            Assert.Equal(GhostMapPresence.TrackingStationGhostSource.TerminalOrbit,
                ResolveSource(rec, 599, out _));
            Assert.Equal(GhostMapPresence.TrackingStationGhostSource.None,
                ResolveSource(rec, 600, out string reason));
            Assert.Equal(GhostMapPresence.TrackingStationGhostSkipVesselRemoved, reason);
            Assert.Equal(GhostMapPresence.TrackingStationGhostSkipVesselRemoved,
                GhostMapPresence.ResolveTrackingStationRefreshRemovalReason(
                    rec, false, false, true, false, false, 600.0, 600.0, 0.0, rec.OrbitSegments, out _));
            Assert.Equal(GhostMapPresence.TrackingStationGhostSource.TerminalOrbit,
                ResolveSource(rec, 600, out _, loopMemberInWindow: true));
        }

        [Fact]
        public void ContinuationTakeover_KeepsCarriedAtEndAndNoTakeoverApart()
        {
            var carried = new List<KeyValuePair<double, double>>
            {
                new KeyValuePair<double, double>(300, 400),
            };
            var later = new List<KeyValuePair<double, double>>
            {
                new KeyValuePair<double, double>(900, 950),
                new KeyValuePair<double, double>(600, 700),
            };
            var history = new List<KeyValuePair<double, double>>
            {
                new KeyValuePair<double, double>(100, 300),
            };

            ContinuationTakeover atEnd = GhostCommNetMath.ResolveContinuationTakeover(300, null, carried);
            Assert.Equal(ContinuationTakeoverKind.CarriedAtEnd, atEnd.Kind);
            Assert.Equal(0, atEnd.CarrierIndex);
            Assert.True(double.IsNaN(HoldUntilUT(300, null, carried)));

            ContinuationTakeover hold = GhostCommNetMath.ResolveContinuationTakeover(300, null, later);
            Assert.Equal(ContinuationTakeoverKind.HoldUntil, hold.Kind);
            Assert.Equal(600.0, hold.TakeoverUT);
            Assert.Equal(1, hold.CarrierIndex);
            Assert.Equal(600.0, HoldUntilUT(300, null, later));

            ContinuationTakeover claim = GhostCommNetMath.ResolveContinuationTakeover(
                300, new List<double> { 500 }, later);
            Assert.Equal(ContinuationTakeoverKind.HoldUntil, claim.Kind);
            Assert.Equal(500.0, claim.TakeoverUT);
            Assert.Equal(-1, claim.CarrierIndex);

            // A docking claims the vessel at the time its own recording starts: that recording takes over.
            ContinuationTakeover docked = GhostCommNetMath.ResolveContinuationTakeover(
                300, new List<double> { 600 }, later);
            Assert.Equal(600.0, docked.TakeoverUT);
            Assert.Equal(1, docked.CarrierIndex);

            ContinuationTakeover none = GhostCommNetMath.ResolveContinuationTakeover(300, null, history);
            Assert.Equal(ContinuationTakeoverKind.None, none.Kind);
            Assert.True(double.IsNaN(none.TakeoverUT));
            Assert.True(double.IsNaN(HoldUntilUT(300, null, history)));
        }

        [Fact]
        public void SuccessorTookOver_InsideItsOwnWindow_NeverRefuses()
        {
            var chain = CommitThreeMemberChain();
            Assert.False(GhostMapPresence.TryDecideSuccessorTookOverPastEnd(
                chain.mid, 250, RecordingStore.CommittedRecordings, out string reason, out string _));
            Assert.Null(reason);
        }

        [Fact]
        public void RefreshRemoval_SuccessorTookOver_RetiresAGhostCreatedInsideItsWindow()
        {
            // Returns before the endpoint-tail rescue and every KSP read, so a plain Fact.
            var chain = CommitThreeMemberChain();
            Assert.Equal(GhostMapPresence.TrackingStationGhostSkipChainContinued,
                GhostMapPresence.ResolveTrackingStationRefreshRemovalReason(
                    chain.mid, false, false, true, false, false, 500.0, 500.0, 0.0,
                    chain.mid.OrbitSegments, out bool acceptTerminal));
            Assert.False(acceptTerminal);

            var superseded = SupersededTip(commitSuccessor: true);
            Assert.Equal(GhostMapPresence.TrackingStationGhostSkipTerminalSpawnSuperseded,
                GhostMapPresence.ResolveTrackingStationRefreshRemovalReason(
                    superseded, false, false, true, false, false, 650.0, 650.0, 0.0,
                    superseded.OrbitSegments, out _));
        }

        // ---------- ResolveTerminalOrbitMapPresenceSource / the fallback wrapper --

        [Fact]
        public void TerminalOrbit_SeedsFromTheTerminalOrbitAndKeepsTheSkipReason()
        {
            var rec = Orbiting("orbit");
            string skipReason = "kept";
            GhostMapPresence.TrackingStationGhostSource source =
                GhostMapPresence.ResolveTerminalOrbitMapPresenceSource(
                    rec, 500, 100, false, false, "cp-detail", ref skipReason,
                    out OrbitSegment segment, out string detail);
            Assert.Equal(GhostMapPresence.TrackingStationGhostSource.TerminalOrbit, source);
            Assert.Equal("kept", skipReason);
            Assert.Equal("Kerbin", segment.bodyName);
            Assert.Equal(100.0, segment.startUT);
            Assert.Equal(200.0, segment.endUT);
            Assert.Equal(700000.0, segment.semiMajorAxis);
            Assert.StartsWith("terminalBody=Kerbin endUT=200.0 seedBody=Kerbin ", detail);
            Assert.EndsWith(" cp-detail", detail);
        }

        [Fact]
        public void TerminalOrbit_EndpointConflict_NoneWithTheConflictReason()
        {
            var rec = new Recording
            {
                RecordingId = "conflict", TerminalOrbitBody = "Kerbin",
                TerminalOrbitSemiMajorAxis = 700000, TerminalStateValue = TerminalState.Orbiting,
                ExplicitEndUT = 200,
                Points = new List<TrajectoryPoint>
                {
                    new TrajectoryPoint { ut = 200, bodyName = "Mun", latitude = 1, longitude = 2, altitude = 3000 }
                }
            };
            string skipReason = null;
            GhostMapPresence.TrackingStationGhostSource source =
                GhostMapPresence.ResolveTerminalOrbitMapPresenceSource(
                    rec, 1000, 200, false, false, null, ref skipReason,
                    out OrbitSegment segment, out string detail);
            Assert.Equal(GhostMapPresence.TrackingStationGhostSource.None, source);
            Assert.Equal(GhostMapPresence.TrackingStationGhostSkipEndpointConflict, skipReason);
            Assert.Null(segment.bodyName);
            Assert.StartsWith("terminalBody=Kerbin endUT=200.0 seedFailure=endpoint-conflict endpointBody=Mun ", detail);
        }

        [Fact]
        public void TerminalFallback_GateDecides_NoneWithDefaultSegment()
        {
            var rec = Orbiting("early", 1000, 2000);
            string skipReason = null;
            GhostMapPresence.TrackingStationGhostSource source =
                GhostMapPresence.ResolveTerminalFallbackMapPresenceSource(
                    rec, 500, rec.TerminalStateValue, 1000, false, true, false,
                    false, false, null, null, null, null,
                    ref skipReason, out OrbitSegment segment, out string detail);
            Assert.Equal(GhostMapPresence.TrackingStationGhostSource.None, source);
            Assert.Equal("before-activation", skipReason);
            Assert.Null(segment.bodyName);
            Assert.Equal("activationStartUT=1000.0", detail);
        }

        [Fact]
        public void TerminalFallback_GatePasses_ReachesTheTerminalOrbit()
        {
            var rec = Orbiting("orbit");
            string skipReason = null;
            GhostMapPresence.TrackingStationGhostSource source =
                GhostMapPresence.ResolveTerminalFallbackMapPresenceSource(
                    rec, 500, rec.TerminalStateValue, 100, false, true, false,
                    false, false, null, null, null, null,
                    ref skipReason, out OrbitSegment segment, out string _);
            Assert.Equal(GhostMapPresence.TrackingStationGhostSource.TerminalOrbit, source);
            Assert.Null(skipReason);
            Assert.Equal("Kerbin", segment.bodyName);
        }

        // ---------- EmitMapPresenceSourceDecision --------------------------------

        [Fact]
        public void EmitDecision_NoOperationName_ReturnsTheSourceSilently()
        {
            Assert.Equal(GhostMapPresence.TrackingStationGhostSource.Segment,
                GhostMapPresence.EmitMapPresenceSourceDecision(
                    Orbiting("silent"), "silent", 2, 500, null,
                    GhostMapPresence.TrackingStationGhostSource.Segment, null, "d",
                    Seg(400, 600), default(TrajectoryPoint)));
            Assert.Empty(logLines);
        }

        [Fact]
        public void EmitDecision_OperationName_WritesTheDecisionThenTheStructuredLine()
        {
            Assert.Equal(GhostMapPresence.TrackingStationGhostSource.None,
                GhostMapPresence.EmitMapPresenceSourceDecision(
                    Orbiting("emit"), "emit", 2, 500, "phase-op",
                    GhostMapPresence.TrackingStationGhostSource.None, "why", "the-detail",
                    default(OrbitSegment), default(TrajectoryPoint)));
            Assert.Equal(2, logLines.Count);
            Assert.Contains("phase-op: rec=emit currentUT=500.0 source=None reason=why the-detail", logLines[0]);
            Assert.Contains("source-resolve: rec=emit idx=2", logLines[1]);
            Assert.Contains("reason=why", logLines[1]);
        }

        [Fact]
        public void EmitDecision_SameDecisionTwice_DecisionLineOnChangeOnly()
        {
            for (int i = 0; i < 2; i++)
                GhostMapPresence.EmitMapPresenceSourceDecision(
                    Orbiting("emit"), "emit", 2, 500, "phase-op",
                    GhostMapPresence.TrackingStationGhostSource.None, "why", null,
                    default(OrbitSegment), default(TrajectoryPoint));
            Assert.Single(logLines.FindAll(l => l.Contains("phase-op: rec=emit")));
        }
    }
}
