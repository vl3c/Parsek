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

        // Todo PER-FRAME-COSTS-2026-12-22: a map pass asks which chains loop once, up front. The set
        // equals the per-chain walk for every chain and shape (a loop on a dock branch does not
        // loop the chain, a chain-less loop is no chain, null rows are skipped).
        [Fact]
        public void CollectLoopingChainIds_EqualsTheWalkPerChain()
        {
            var rows = new List<Recording>
            {
                new Recording { ChainId = "head", ChainIndex = 0, LoopPlayback = true },
                new Recording { ChainId = "head", ChainIndex = 1 },
                new Recording { ChainId = "last", ChainIndex = 0 },
                new Recording { ChainId = "last", ChainIndex = 1, LoopPlayback = true },
                new Recording { ChainId = "branch", ChainIndex = 0 },
                new Recording { ChainId = "branch", ChainIndex = 0, ChainBranch = 1, LoopPlayback = true },
                new Recording { ChainId = "still", ChainIndex = 0 },
                new Recording { LoopPlayback = true },
            };
            var looping = new HashSet<string>(StringComparer.Ordinal) { "left over" };
            GhostPlaybackLogic.CollectLoopingChainIds(rows, looping);
            foreach (string chain in new[] { "head", "last", "branch", "still", "left over", "" })
                Assert.Equal(RecordingChainQueries.IsChainLoopingWalk(chain, rows), looping.Contains(chain));
            Assert.Equal(2, looping.Count);

            rows.Insert(0, null);
            GhostPlaybackLogic.CollectLoopingChainIds(rows, looping);
            Assert.Equal(2, looping.Count);
            GhostPlaybackLogic.CollectLoopingChainIds(null, looping);
            Assert.Empty(looping);
        }

        // A career of a real one's shape: every recording's answer with the pass's set equals the
        // answer without it, and a loop toggled between two passes is in the next pass's answer.
        [Fact]
        public void HideReason_WithThePassSet_EqualsTheSingleAnswer_AndSeesALoopToggle()
        {
            RealCareerShape.Install(1);
            try
            {
                IReadOnlyList<Recording> rows = RecordingStore.CommittedRecordings;
                var looping = new HashSet<string>(StringComparer.Ordinal);
                Dictionary<MapLineGhostHideReason, int> idle = ComparePass(rows, looping);
                Assert.True(idle[MapLineGhostHideReason.HistoricalNotReplayed] > 0);

                Recording head = null;
                foreach (Recording rec in rows)
                    if (rec.IsChainRecording && rec.ChainBranch == 0) { head = rec; break; }
                head.LoopPlayback = true;
                Dictionary<MapLineGhostHideReason, int> after = ComparePass(rows, looping);
                Assert.True(after[MapLineGhostHideReason.None]
                    > (idle.TryGetValue(MapLineGhostHideReason.None, out int shown) ? shown : 0) + 1);
            }
            finally { ParsekScenario.ResetInstanceForTesting(); }
        }

        // Todo PER-FRAME-COSTS-2026-12-22 (MAP2-4): the walk asks "has this run started" before it
        // hashes the recording and collects its chain. On a career of a real one's shape, at heads
        // before, inside and after it, the early answer is the one the forward pass reaches.
        [Fact]
        public void IsRunNotStarted_EqualsTheForwardPass_ForEveryRecordingAndHead()
        {
            RealCareerShape.Install(1);
            try
            {
                IReadOnlyList<Recording> rows = RecordingStore.CommittedRecordings;
                var starts = new Dictionary<string, GhostTrajectoryPolylineRenderer.ChainDataStart>(
                    StringComparer.Ordinal);
                GhostTrajectoryPolylineRenderer.CollectChainDataStarts(rows, starts);
                var heads = new List<double> { -10.0, RealCareerShape.NowUT };
                for (int i = 0; i < rows.Count; i += 9)
                    heads.AddRange(new[] { rows[i].StartUT - 1.5, rows[i].StartUT - 0.5, rows[i].EndUT });
                var run = new List<(int index, Recording rec)>();
                int notStarted = 0, laterPieceOfAStartedChain = 0;
                foreach (double head in heads)
                    for (int i = 0; i < rows.Count; i++)
                    {
                        GhostTrajectoryPolylineRenderer.CollectChainRunMembers(rows, rows[i], i, run);
                        double dataStart = double.PositiveInfinity;
                        foreach (var m in run) dataStart = Math.Min(dataStart, m.rec.StartUT);
                        bool pass = ForwardRenderWindow.ComputeForwardWindow(null, head, body => double.NaN,
                                double.NegativeInfinity, dataStart).Reason
                            == ForwardRenderWindow.ForwardStopReason.BeforeDataStart;
                        Assert.Equal(pass, GhostTrajectoryPolylineRenderer.IsRunNotStarted(
                            rows[i], head, starts, out GhostTrajectoryPolylineRenderer.ChainDataStart answer));
                        Assert.Equal(dataStart, answer.StartUT);
                        Assert.Equal(run.Count, answer.Members);
                        if (pass) notStarted++;
                        else if (head < rows[i].StartUT - 1.0) laterPieceOfAStartedChain++;
                    }
                Assert.True(notStarted > rows.Count);
                Assert.True(laterPieceOfAStartedChain > 0);
            }
            finally { ParsekScenario.ResetInstanceForTesting(); }
        }

        // The walk itself needs Unity. catches: the early test moved behind the hash it saves, or
        // asked before the legs were built once, for a loop's member or for a second head.
        [Fact]
        public void Walk_AsksForANotStartedRun_BeforeTheHash_OnlyOnceItsLegsAreBuilt()
        {
            string walk = GhostTrajectoryPolylineRendererSourceFiles.ReadAll(System.IO.Path.GetFullPath(
                System.IO.Path.Combine(AppDomain.CurrentDomain.BaseDirectory,
                    "..", "..", "..", "..", "Parsek", "Display"))).Replace("\r\n", "\n");
            int gate = walk.IndexOf(
                "if (!hasSecondaryHead && polylineCache.ContainsKey(rec.RecordingId)\n"
                + "                        && (loopUnits == null || !loopUnits.IsMember(recordingIndex)))",
                StringComparison.Ordinal);
            int ask = walk.IndexOf("if (IsRunNotStarted(rec, headUT, chainDataStarts,", StringComparison.Ordinal);
            int hash = walk.IndexOf("RefreshForRecording(rec, surface, liveGapSampler);", StringComparison.Ordinal);
            Assert.True(gate > 0 && ask > gate && hash > ask, $"gate={gate} ask={ask} hash={hash}");
        }

        private static Dictionary<MapLineGhostHideReason, int> ComparePass(
            IReadOnlyList<Recording> rows, HashSet<string> looping)
        {
            var counts = new Dictionary<MapLineGhostHideReason, int>();
            GhostPlaybackLogic.CollectLoopingChainIds(rows, looping);
            for (int i = 0; i < rows.Count; i++)
            {
                MapLineGhostHideReason single = GhostPlaybackLogic.ResolveMapLineGhostHideReasonForRecording(
                    rows[i], i, rows, GhostPlaybackLogic.LoopUnitSet.Empty, RealCareerShape.NowUT, null, r => false);
                Assert.Equal(single, GhostPlaybackLogic.ResolveMapLineGhostHideReasonForRecording(
                    rows[i], i, rows, GhostPlaybackLogic.LoopUnitSet.Empty, RealCareerShape.NowUT, null, r => false,
                    looping));
                counts[single] = counts.TryGetValue(single, out int n) ? n + 1 : 1;
            }
            return counts;
        }

        // The recording's remembered tree position is only a first guess: after trees are removed,
        // reordered, replaced or added the answer equals the scan by id.
        [Fact]
        public void FindCommittedTreeOf_EqualsTheScan_AfterEveryListChange()
        {
            for (int t = 0; t < 6; t++)
            {
                RecordingStore.AddCommittedTreeForTesting(new RecordingTree { Id = "tree_" + t });
                RecordingStore.AddCommittedInternal(
                    new Recording { RecordingId = "rec_" + t, TreeId = "tree_" + t });
            }
            var rows = new List<Recording>(RecordingStore.CommittedRecordings);
            rows.Add(new Recording { RecordingId = "gone", TreeId = "tree_none" });
            rows.Add(new Recording { RecordingId = "standalone" });
            List<RecordingTree> trees = RecordingStore.CommittedTrees;

            AssertTreesEqualTheScan(rows);
            RecordingTree first = trees[0];
            trees.RemoveAt(0);
            AssertTreesEqualTheScan(rows);
            Assert.Null(RecordingStore.FindCommittedTreeOf(rows[0]));
            trees.Reverse();
            AssertTreesEqualTheScan(rows);
            trees[2] = new RecordingTree { Id = trees[2].Id };
            AssertTreesEqualTheScan(rows);
            trees.Add(first);
            AssertTreesEqualTheScan(rows);
            Assert.Same(first, RecordingStore.FindCommittedTreeOf(rows[0]));
            trees.Clear();
            AssertTreesEqualTheScan(rows);
            Assert.Null(RecordingStore.FindCommittedTreeOf(null));
        }

        private static void AssertTreesEqualTheScan(List<Recording> rows)
        {
            for (int pass = 0; pass < 2; pass++)
                foreach (Recording rec in rows)
                    Assert.Same(RecordingStore.FindCommittedTreeById(rec.TreeId),
                        RecordingStore.FindCommittedTreeOf(rec));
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

        // Review of PR 3390, item 1: in FLIGHT the walk reads only what the flight engine skips.
        // A lander lands, one kerbal goes EVA and stays, the ship flies home; after a rewind the
        // ship's ghost replays past the EVA, so its line must too. The Tracking Station's set hides
        // a parent once its continuation starts and must not be what FLIGHT reads; the kerbal is no
        // continuation, so it keeps the ship too (todo TS-EVA-HIDES-SHIP).
        [Fact]
        public void FlightSuppressedSet_KeepsTheShipWhoseKerbalWentEvaAndStayed()
        {
            var ship = new Recording { RecordingId = "ship", VesselName = "Lander" };
            ship.Points.Add(new TrajectoryPoint { ut = 0.0, bodyName = "Mun" });
            ship.Points.Add(new TrajectoryPoint { ut = 1000.0, bodyName = "Kerbin" });
            var eva = new Recording
            {
                RecordingId = "eva", VesselName = "Jeb", ParentRecordingId = "ship",
                EvaCrewName = "Jebediah Kerman",
            };
            eva.Points.Add(new TrajectoryPoint { ut = 400.0, bodyName = "Mun" });
            eva.Points.Add(new TrajectoryPoint { ut = 600.0, bodyName = "Mun" });
            var committed = new List<Recording> { ship, eva };
            Assert.Empty(GhostMapPresence.ComputeMapSuppressedRecordingIds(committed, 500.0));

            // The Tracking Station keeps its own rule for a later leg of the ship.
            var later = new Recording { RecordingId = "later", ParentRecordingId = "ship" };
            later.Points.Add(new TrajectoryPoint { ut = 450.0, bodyName = "Mun" });
            later.Points.Add(new TrajectoryPoint { ut = 1000.0, bodyName = "Kerbin" });
            committed.Add(later);
            Assert.Contains("ship", GhostMapPresence.ComputeMapSuppressedRecordingIds(committed, 500.0));
            // FLIGHT never applies it.
            var flight = GhostTrajectoryPolylineRenderer.ComputeFlightPolylineSuppressedIds(committed);
            Assert.DoesNotContain("ship", flight);
            Assert.Empty(flight);
        }

        [Fact]
        public void FlightSuppressedSet_HoldsWhatTheEngineSkips()
        {
            var r1 = new Recording { RecordingId = "r1" };
            var fork = new Recording { RecordingId = "fork" };
            var suppressedBySession = new Recording { RecordingId = "sess" };
            var companion = new Recording
            {
                RecordingId = "debris", IsDebris = true, ParentAnchorRecordingId = "origin",
                MergeState = MergeState.Immutable,
            };
            companion.Points.Add(new TrajectoryPoint { ut = 50.0, bodyName = "Kerbin" });
            companion.Points.Add(new TrajectoryPoint { ut = 60.0, bodyName = "Kerbin" });
            var committed = new List<Recording> { r1, fork, suppressedBySession, companion };
            var supersedes = new List<RecordingSupersedeRelation>
            {
                new RecordingSupersedeRelation { OldRecordingId = "r1", NewRecordingId = "fork" },
            };
            var marker = new ReFlySessionMarker
            {
                OriginChildRecordingId = "origin", ActiveReFlyRecordingId = "active", RewindPointUT = 100.0,
            };

            var set = GhostMapPresence.ComputeFlightMapSuppressedRecordingIds(
                committed, supersedes, null, marker, i => i >= 2);
            Assert.Contains("r1", set);
            Assert.Contains("sess", set);
            Assert.DoesNotContain("debris", set);   // the engine still renders the origin's companion debris
            Assert.DoesNotContain("fork", set);

            // No Re-Fly session: the session bits are not read.
            var noSession = GhostMapPresence.ComputeFlightMapSuppressedRecordingIds(
                committed, supersedes, null, null, i => true);
            Assert.Equal(new HashSet<string> { "r1" }, noSession);
        }

        // Review item minor: at a seam (the hidden member ends where the shown one starts) the run
        // goes by the shown member, so it does not vanish for the seam frame.
        [Fact]
        public void FindRunMemberHoldingHead_AtASeam_PrefersTheShownMember()
        {
            var a = new Recording { RecordingId = "a" };
            a.Points.Add(new TrajectoryPoint { ut = 100.0 });
            a.Points.Add(new TrajectoryPoint { ut = 500.0 });
            var b = new Recording { RecordingId = "b" };
            b.Points.Add(new TrajectoryPoint { ut = 500.0 });
            b.Points.Add(new TrajectoryPoint { ut = 900.0 });
            var members = new List<(int index, Recording rec)> { (3, a), (4, b) };

            Assert.Equal(0, GhostTrajectoryPolylineRenderer.FindRunMemberHoldingHead(members, 500.0));
            Assert.Equal(1, GhostTrajectoryPolylineRenderer.FindRunMemberHoldingHead(
                members, 500.0, (idx, r) => idx != 3));
            // Every holder hidden: the first is returned, so the caller still sees it hidden.
            Assert.Equal(0, GhostTrajectoryPolylineRenderer.FindRunMemberHoldingHead(
                members, 500.0, (idx, r) => false));
            Assert.Equal(0, GhostTrajectoryPolylineRenderer.FindRunMemberHoldingHead(
                members, 300.0, (idx, r) => false));
        }

        // Review item 3: the Tracking Station's non-proto marker reads the same decision, so a ghost
        // the player cannot see draws neither a line nor a marker.
        [Fact]
        public void TrackingStationMarker_FollowsTheGhostVisibilityDecision()
        {
            var probe = Probe();
            var hide = Resolve(probe, 1000.0, r => true);
            Assert.Equal(MapLineGhostHideReason.HistoricalNotReplayed, hide);
            Assert.Equal(ParsekTrackingStation.AtmosphericMarkerSkipReason.GhostNotVisible,
                ParsekTrackingStation.ClassifyAtmosphericMarkerSkip(probe, 0, 1000.0, null, hide));
            Assert.NotEqual(ParsekTrackingStation.AtmosphericMarkerSkipReason.GhostNotVisible,
                ParsekTrackingStation.ClassifyAtmosphericMarkerSkip(
                    probe, 0, 1000.0, null, MapLineGhostHideReason.None));
            Assert.Equal("ghost-not-visible", ParsekTrackingStation.AtmosphericMarkerSkipReasonToken(
                ParsekTrackingStation.AtmosphericMarkerSkipReason.GhostNotVisible));
        }

        [Fact]
        public void SceneEntrySummary_CountsEachReasonAndCapsTheIds()
        {
            string line = GhostTrajectoryPolylineRenderer.FormatMapLineSceneEntrySummary(
                "FLIGHT", 701.94, 4, 2, 1, 0, new List<string> { "a", "b", "c" }, maxIds: 2);
            Assert.Equal("Polyline ghost lines at scene entry: scene=FLIGHT ut=701.9 shown=4 hidden=3 "
                + "historical=2 external=1 predictedTail=0 hiddenRecs=a,b,+1 more", line);
            Assert.EndsWith("hiddenRecs=none", GhostTrajectoryPolylineRenderer.FormatMapLineSceneEntrySummary(
                "TRACKSTATION", 1.0, 0, 0, 0, 0, null));
        }
    }
}
