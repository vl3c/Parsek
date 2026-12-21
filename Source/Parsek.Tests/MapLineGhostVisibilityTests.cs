using System;
using System.Collections.Generic;
using Parsek.Display;
using Xunit;

namespace Parsek.Tests
{
    /// <summary>
    /// Todo MAP-FORWARD-LINE-OF-LIVE-VESSEL: the map's ghost line (the polyline Driver walk in
    /// FLIGHT and the Tracking Station) draws only for a ghost the player could see now. A
    /// committed recording whose own vessel is live (the in-flight pre-switch Merge commits the
    /// player's probes, with predicted tails covering now) or that is historical and not replayed
    /// draws no line; a loop keeps every line it draws today. Also finding 3: in FLIGHT the walk
    /// reads a suppression set the flight scene computes, never the Tracking Station's cache.
    /// </summary>
    [Collection("Sequential")]
    public class MapLineGhostVisibilityTests : IDisposable
    {
        private const uint ProbePid = 4242u;
        private const string ProbeGuid = "0123456789abcdef0123456789abcdef";

        public MapLineGhostVisibilityTests()
        {
            ParsekLog.ResetTestOverrides();
            ParsekLog.SuppressLogging = true;
            RecordingStore.ResetForTesting();
            PlaybackScopeTracker.ResetForTesting();
            GhostPlaybackLogic.ResetVesselExistsOverride();
            GhostPlaybackLogic.ResetVesselCacheForTesting();
        }

        public void Dispose()
        {
            PlaybackScopeTracker.ResetForTesting();
            GhostPlaybackLogic.ResetVesselExistsOverride();
            GhostPlaybackLogic.ResetVesselCacheForTesting();
            RecordingStore.ResetForTesting();
            ParsekLog.ResetTestOverrides();
        }

        // A probe recording committed in flight: real samples 100..160, then a predicted coast
        // to 5000 (the horizon cap), so its span holds the live UT of 1000.
        private static Recording Probe(string id = "rec_probe")
        {
            var rec = new Recording
            {
                RecordingId = id, VesselName = "Laythe 1",
                VesselPersistentId = ProbePid, RecordedVesselGuid = ProbeGuid,
            };
            rec.Points.Add(new TrajectoryPoint { ut = 100.0, bodyName = "Jool" });
            rec.Points.Add(new TrajectoryPoint { ut = 160.0, bodyName = "Jool" });
            rec.OrbitSegments.Add(new OrbitSegment
            {
                startUT = 160.0, endUT = 5000.0, bodyName = "Jool",
                semiMajorAxis = 9000000, eccentricity = 0.2, isPredicted = true,
            });
            return rec;
        }

        private static MapLineGhostHideReason Resolve(
            Recording rec, double ut, Func<Recording, bool> vesselLive, ReFlySessionMarker marker = null)
        {
            var committed = new List<Recording> { rec };
            return GhostPlaybackLogic.ResolveMapLineGhostHideReasonForRecording(
                rec, 0, committed, GhostPlaybackLogic.LoopUnitSet.Empty, ut, marker, vesselLive);
        }

        // The bug shape: the probe was committed while flying (no rewind), so the playhead only
        // moved forward past its start; the walk must leave it out although its span holds now.
        // Without the fix the walk had no ghost gate and included it (primaryRenders true).
        [Fact]
        public void HistoricalCommittedProbe_IsLeftOutOfTheWalk()
        {
            Recording rec = Probe();
            MapLineGhostHideReason reason = Resolve(rec, 1000.0, r => true);
            Assert.Equal(MapLineGhostHideReason.HistoricalNotReplayed, reason);

            GhostTrajectoryPolylineRenderer.DecidePolylineWalkInclusion(
                ghostVisible: reason == MapLineGhostHideReason.None,
                primaryRenders: true, hasSecondary: false,
                out bool skip, out bool drawPrimary, out bool drawSecondary);
            Assert.True(skip);
            Assert.False(drawPrimary);
            Assert.False(drawSecondary);
        }

        // Replayed (the playhead stood at its start after a rewind) and its vessel is live on
        // the predicted tail: the real orbit line is the truth, so no ghost line (Q1b).
        [Fact]
        public void ReplayedProbe_OnItsPredictedTail_WithItsVesselLive_IsHidden()
        {
            Recording rec = Probe();
            PlaybackScopeTracker.NotePlayhead(rec.RecordingId, 100.0,
                GhostPlaybackEngine.ResolveGhostActivationStartUT(rec));
            Assert.Equal(MapLineGhostHideReason.PredictedTailLiveVessel,
                Resolve(rec, 1000.0, r => true));
            // Before the tail, or with the vessel gone, the replayed ghost is visible: its line draws.
            Assert.Equal(MapLineGhostHideReason.None, Resolve(rec, 150.0, r => true));
            Assert.Equal(MapLineGhostHideReason.None, Resolve(rec, 1000.0, r => false));
        }

        [Fact]
        public void Loop_IsNeverHidden()
        {
            Recording rec = Probe();
            rec.LoopPlayback = true;
            Assert.Equal(MapLineGhostHideReason.None, Resolve(rec, 1000.0, r => true));
            Assert.Equal(MapLineGhostHideReason.None,
                GhostPlaybackLogic.ResolveMapLineGhostHideReason(
                    loopingLike: true, inReFlySessionTree: false, scopeHistorical: true,
                    externalVesselSuppressed: true, predictedTailLiveVessel: true));
        }

        // The active Re-Fly session's own tree is exempt from the historical gate, as in the engine.
        [Fact]
        public void ReFlySessionTree_IsNotHistorical()
        {
            Recording rec = Probe();
            rec.TreeId = "tree_refly";
            var marker = new ReFlySessionMarker { TreeId = "tree_refly" };
            GhostPlaybackLogic.SetVesselExistsOverrideForTesting(pid => false);
            Assert.Equal(MapLineGhostHideReason.None, Resolve(rec, 1000.0, r => false, marker));
        }

        [Fact]
        public void Composition_FollowsTheEngineOrder()
        {
            Assert.Equal(MapLineGhostHideReason.HistoricalNotReplayed,
                GhostPlaybackLogic.ResolveMapLineGhostHideReason(false, false, true, true, true));
            Assert.Equal(MapLineGhostHideReason.ExternalVesselSuppressed,
                GhostPlaybackLogic.ResolveMapLineGhostHideReason(false, false, false, true, true));
            Assert.Equal(MapLineGhostHideReason.PredictedTailLiveVessel,
                GhostPlaybackLogic.ResolveMapLineGhostHideReason(false, false, false, false, true));
            Assert.Equal(MapLineGhostHideReason.None,
                GhostPlaybackLogic.ResolveMapLineGhostHideReason(false, true, true, false, false));
        }

        [Fact]
        public void WalkInclusion_VisibleGhost_KeepsTheRenderHiddenTable()
        {
            GhostTrajectoryPolylineRenderer.DecidePolylineWalkInclusion(
                ghostVisible: true, primaryRenders: false, hasSecondary: true,
                out bool skip, out bool drawPrimary, out bool drawSecondary);
            Assert.False(skip);
            Assert.False(drawPrimary);
            Assert.True(drawSecondary);
        }

        // A chain run is refused when the member holding the head is hidden, even if the walk
        // reached a later visible member first; this picks that member.
        [Fact]
        public void FindRunMemberHoldingHead_PicksTheMemberWhoseSpanHoldsNow()
        {
            Recording a = Probe("a");
            var b = new Recording { RecordingId = "b" };
            b.Points.Add(new TrajectoryPoint { ut = 6000.0, bodyName = "Jool" });
            b.Points.Add(new TrajectoryPoint { ut = 7000.0, bodyName = "Jool" });
            var members = new List<(int index, Recording rec)> { (3, a), (7, b) };

            Assert.Equal(0, GhostTrajectoryPolylineRenderer.FindRunMemberHoldingHead(members, 1000.0));
            Assert.Equal(1, GhostTrajectoryPolylineRenderer.FindRunMemberHoldingHead(members, 6500.0));
            Assert.Equal(-1, GhostTrajectoryPolylineRenderer.FindRunMemberHoldingHead(members, 5500.0));
            Assert.Equal(-1, GhostTrajectoryPolylineRenderer.FindRunMemberHoldingHead(members, 50.0));
            Assert.Equal(-1, GhostTrajectoryPolylineRenderer.FindRunMemberHoldingHead(members, double.NaN));
        }

        // Finding 3: FLIGHT never reads the Tracking Station's cache (stale from the last visit).
        [Fact]
        public void SuppressedSet_FlightReadsItsOwn_TrackingStationReadsTheCache()
        {
            var stale = new HashSet<string> { "superseded-long-ago" };
            var fresh = new HashSet<string> { "superseded-now" };
            Assert.Same(fresh, GhostTrajectoryPolylineRenderer.SelectPolylineSuppressedIds(
                GameScenes.FLIGHT, stale, fresh));
            Assert.Same(stale, GhostTrajectoryPolylineRenderer.SelectPolylineSuppressedIds(
                GameScenes.TRACKSTATION, stale, fresh));
        }

        [Fact]
        public void FlightSuppressedRefresh_OnListChangeOrCadence()
        {
            Assert.True(GhostTrajectoryPolylineRenderer.ShouldRefreshFlightPolylineSuppressedIds(
                int.MinValue, 0, 0f, float.NegativeInfinity));
            Assert.True(GhostTrajectoryPolylineRenderer.ShouldRefreshFlightPolylineSuppressedIds(
                4, 5, 1.0f, 2.0f));
            Assert.False(GhostTrajectoryPolylineRenderer.ShouldRefreshFlightPolylineSuppressedIds(
                5, 5, 1.0f, 2.0f));
            Assert.True(GhostTrajectoryPolylineRenderer.ShouldRefreshFlightPolylineSuppressedIds(
                5, 5, 2.0f, 2.0f));
        }

        // The flight set is the same computation the Tracking Station caches: a parent whose
        // child has started is in it.
        [Fact]
        public void ComputeMapSuppressedRecordingIds_HoldsAParentWhoseChildStarted()
        {
            var parent = new Recording { RecordingId = "parent" };
            parent.Points.Add(new TrajectoryPoint { ut = 100.0, bodyName = "Kerbin" });
            parent.Points.Add(new TrajectoryPoint { ut = 200.0, bodyName = "Kerbin" });
            var child = new Recording { RecordingId = "child", ParentRecordingId = "parent" };
            child.Points.Add(new TrajectoryPoint { ut = 200.0, bodyName = "Kerbin" });
            child.Points.Add(new TrajectoryPoint { ut = 300.0, bodyName = "Kerbin" });
            var committed = new List<Recording> { parent, child };

            Assert.Contains("parent", GhostMapPresence.ComputeMapSuppressedRecordingIds(committed, 250.0));
            Assert.DoesNotContain("parent", GhostMapPresence.ComputeMapSuppressedRecordingIds(committed, 150.0));
            Assert.Empty(GhostMapPresence.ComputeMapSuppressedRecordingIds(new List<Recording>(), 150.0));
        }
    }
}
