using System;
using System.Collections.Generic;
using UnityEngine;
using Xunit;

namespace Parsek.Tests
{
    /// <summary>
    /// Unit tests for <see cref="RecordingTreeSplitter.SplitOriginAtRewindUT"/>
    /// — the Re-Fly merge-time orchestrator that splits the origin recording at
    /// the rewind UT into a kept HEAD half and a TIP half that the fork will
    /// supersede. Plan §7a (Task A4) enumerates the 12 required test shapes;
    /// case 13 additionally exercises <c>RollBackInMemory</c> by direct invocation
    /// (the production catch-and-rollback path is exercised via an in-game test
    /// in Task A6).
    /// </summary>
    [Collection("Sequential")]
    public class RecordingTreeSplitterTests : IDisposable
    {
        private readonly List<string> logLines = new List<string>();
        private readonly bool priorParsekLogSuppress;
        private readonly bool priorStoreSuppress;

        public RecordingTreeSplitterTests()
        {
            priorParsekLogSuppress = ParsekLog.SuppressLogging;
            priorStoreSuppress = RecordingStore.SuppressLogging;

            ParsekLog.ResetTestOverrides();
            ParsekLog.SuppressLogging = false;
            RecordingStore.SuppressLogging = true;
            ParsekLog.VerboseOverrideForTesting = true;
            ParsekLog.TestSinkForTesting = line => logLines.Add(line);

            RecordingStore.ResetForTesting();
            Ledger.ResetForTesting();
            MilestoneStore.ResetForTesting();
            EffectiveState.ResetCachesForTesting();
            ParsekScenario.ResetInstanceForTesting();
        }

        public void Dispose()
        {
            ParsekLog.ResetTestOverrides();
            ParsekLog.SuppressLogging = priorParsekLogSuppress;
            RecordingStore.SuppressLogging = priorStoreSuppress;
            RecordingStore.ResetForTesting();
            Ledger.ResetForTesting();
            MilestoneStore.ResetForTesting();
            EffectiveState.ResetCachesForTesting();
            ParsekScenario.ResetInstanceForTesting();
        }

        // ---------- Fixture helpers ----------------------------------------

        private static TrajectoryPoint PointAt(double ut, double altitude = 50000.0,
            string body = "Kerbin")
        {
            return new TrajectoryPoint
            {
                ut = ut,
                altitude = altitude,
                latitude = 0.0,
                longitude = 0.0,
                bodyName = body,
                rotation = Quaternion.identity,
                velocity = Vector3.zero,
            };
        }

        /// <summary>
        /// Builds a single-section recording spanning [startUT, endUT] with a
        /// point at <paramref name="midUT"/> so <c>SplitAtSection</c>'s
        /// interpolation branch (Unity-runtime-only Slerp) is bypassed.
        /// </summary>
        private static Recording BuildRecording(string id, double startUT, double endUT,
            double midUT, string treeId, TerminalState? terminal = null)
        {
            var rec = new Recording
            {
                RecordingId = id,
                VesselName = id,
                TreeId = treeId,
                MergeState = MergeState.Immutable,
                TerminalStateValue = terminal,
            };
            rec.Points.Add(PointAt(startUT));
            if (midUT > startUT && midUT < endUT)
                rec.Points.Add(PointAt(midUT));
            rec.Points.Add(PointAt(endUT));
            rec.TrackSections.Add(new TrackSection
            {
                environment = SegmentEnvironment.Atmospheric,
                referenceFrame = ReferenceFrame.Absolute,
                startUT = startUT,
                endUT = endUT,
                sampleRateHz = 1f,
                minAltitude = float.NaN,
                maxAltitude = float.NaN,
                frames = midUT > startUT && midUT < endUT
                    ? new List<TrajectoryPoint>
                    {
                        PointAt(startUT),
                        PointAt(midUT),
                        PointAt(endUT),
                    }
                    : new List<TrajectoryPoint>
                    {
                        PointAt(startUT),
                        PointAt(endUT),
                    },
            });
            return rec;
        }

        /// <summary>
        /// Registers a recording (origin) under its own RecordingTree and
        /// installs both into <see cref="RecordingStore"/>. Returns the tree.
        /// </summary>
        private static RecordingTree InstallOriginInTree(Recording origin, string treeId,
            string rootId = null)
        {
            origin.TreeId = treeId;
            var tree = new RecordingTree
            {
                Id = treeId,
                TreeName = treeId,
                RootRecordingId = rootId ?? origin.RecordingId,
                ActiveRecordingId = origin.RecordingId,
            };
            tree.AddOrReplaceRecording(origin);
            RecordingStore.AddCommittedInternal(origin);
            RecordingStore.AddCommittedTreeForTesting(tree);
            return tree;
        }

        private static ReFlySessionMarker BuildMarker(Recording origin, double rewindUT,
            string forkId = "rec_fork")
        {
            return new ReFlySessionMarker
            {
                SessionId = "sess_test",
                TreeId = origin.TreeId,
                ActiveReFlyRecordingId = forkId,
                OriginChildRecordingId = origin.RecordingId,
                SupersedeTargetId = origin.RecordingId,
                RewindPointUT = rewindUT,
                InvokedUT = rewindUT,
            };
        }

        private static Recording FindCommitted(string id)
        {
            var src = RecordingStore.CommittedRecordings;
            for (int i = 0; i < src.Count; i++)
            {
                if (src[i] != null && src[i].RecordingId == id) return src[i];
            }
            return null;
        }

        // =====================================================================
        // 1. Happy path
        // =====================================================================

        [Fact]
        public void SplitOriginAtRewindUT_OriginSpansRewindUT_SplitsHeadAndTip()
        {
            var origin = BuildRecording("rec_origin", startUT: 8.0, endUT: 53.0,
                midUT: 34.0, treeId: "tree_1",
                terminal: TerminalState.Destroyed);
            var tree = InstallOriginInTree(origin, "tree_1");
            var marker = BuildMarker(origin, rewindUT: 34.0);

            var result = RecordingTreeSplitter.SplitOriginAtRewindUT(marker, null);

            Assert.False(result.Skipped);
            Assert.Null(result.SkipReason);
            Assert.Equal("rec_origin", result.HeadRecordingId);
            Assert.NotNull(result.TipRecordingId);
            Assert.NotEqual("rec_origin", result.TipRecordingId);

            Recording head = FindCommitted("rec_origin");
            Recording tip = FindCommitted(result.TipRecordingId);
            Assert.NotNull(head);
            Assert.NotNull(tip);

            // UT bounds
            Assert.Equal(8.0, head.StartUT);
            Assert.Equal(34.0, head.EndUT);
            Assert.Equal(34.0, tip.StartUT);
            Assert.Equal(53.0, tip.EndUT);

            // Chain wiring: shared ChainId, head=0 tip=1.
            Assert.False(string.IsNullOrEmpty(head.ChainId));
            Assert.Equal(head.ChainId, tip.ChainId);
            Assert.Equal(0, head.ChainIndex);
            Assert.Equal(1, tip.ChainIndex);

            // Terminal state transferred to TIP via SplitAtSection.
            Assert.Null(head.TerminalStateValue);
            Assert.Equal(TerminalState.Destroyed, tip.TerminalStateValue);

            // Marker mutated.
            Assert.Equal(tip.RecordingId, marker.SupersedeTargetId);

            // FilesDirty flagged on both halves.
            Assert.True(head.FilesDirty);
            Assert.True(tip.FilesDirty);

            // Tree-dict membership.
            Assert.True(tree.Recordings.ContainsKey(head.RecordingId));
            Assert.True(tree.Recordings.ContainsKey(tip.RecordingId));

            Assert.Contains(logLines, l =>
                l.Contains("[Splitter]")
                && l.Contains("Split origin rec_origin at UT=34.00")
                && l.Contains("HEAD=[8.00..34.00]")
                && l.Contains($"TIP={tip.RecordingId}"));

            // Bug fix-refly-abandon-and-fork-persist §Bug2c: Step 2.12
            // actively promotes tree.ActiveRecordingId from HEAD (origin)
            // to TIP. Previous behavior left it pointing at HEAD (the
            // pre-rewind portion), which is the wrong "live recording"
            // for an in-place continuation. MigrateActiveReFlyForkInto-
            // CommittedTree (§Bug2b) further refines this to the fork id.
            Assert.Equal(tip.RecordingId, tree.ActiveRecordingId);
            Assert.Contains(logLines, l =>
                l.Contains("[Splitter]") &&
                l.Contains("Step12: promoted tree.ActiveRecordingId") &&
                l.Contains($"{origin.RecordingId} -> {tip.RecordingId}"));
        }

        [Fact]
        public void SplitOriginAtRewindUT_RenamedOrigin_TipCarriesTheRecordedName()
        {
            // Owner ruling 10 (design-vessel-and-mission-names.md 1.1): the TIP is the same
            // flight as the origin, so it keeps the name the origin was recorded with and
            // shows the name a decision put over it.
            var origin = BuildRecording("rec_origin", startUT: 8.0, endUT: 53.0,
                midUT: 34.0, treeId: "tree_1");
            origin.SetRecordedVesselName("Mission1");
            origin.SetDisplayVesselName("P1");
            InstallOriginInTree(origin, "tree_1");
            var marker = BuildMarker(origin, rewindUT: 34.0);

            var result = RecordingTreeSplitter.SplitOriginAtRewindUT(marker, null);

            Assert.False(result.Skipped);
            Recording head = FindCommitted("rec_origin");
            Recording tip = FindCommitted(result.TipRecordingId);
            Assert.Equal("P1", head.VesselName);
            Assert.Equal("Mission1", head.RecordedVesselName);
            Assert.Equal("P1", tip.VesselName);
            Assert.Equal("Mission1", tip.RecordedVesselName);
        }

        [Fact]
        public void SplitOriginAtRewindUT_NoPromotion_WhenActiveIdDiffersFromOrigin()
        {
            // §Bug2c guard: the promotion is gated on tree.ActiveRecordingId
            // currently referencing origin.RecordingId. If a prior session
            // already promoted it to a different id (e.g. nested Re-Fly),
            // the splitter must NOT overwrite that.
            var origin = BuildRecording("rec_origin", startUT: 8.0, endUT: 53.0,
                midUT: 34.0, treeId: "tree_4",
                terminal: TerminalState.Destroyed);
            var tree = InstallOriginInTree(origin, "tree_4");
            tree.ActiveRecordingId = "rec_unrelated_active";
            var marker = BuildMarker(origin, rewindUT: 34.0);

            var result = RecordingTreeSplitter.SplitOriginAtRewindUT(marker, null);

            Assert.False(result.Skipped);
            Assert.Equal("rec_unrelated_active", tree.ActiveRecordingId);
        }

        // =====================================================================
        // 2. Origin entirely pre-rewind -> Skipped
        // =====================================================================

        [Fact]
        public void SplitOriginAtRewindUT_OriginEntirelyPreRewind_NoSplit()
        {
            var origin = BuildRecording("rec_pre", 8.0, 30.0, midUT: double.NaN,
                treeId: "tree_2");
            InstallOriginInTree(origin, "tree_2");
            var marker = BuildMarker(origin, rewindUT: 34.0);
            string markerTargetBefore = marker.SupersedeTargetId;
            int committedCountBefore = RecordingStore.CommittedRecordings.Count;

            var result = RecordingTreeSplitter.SplitOriginAtRewindUT(marker, null);

            Assert.True(result.Skipped);
            Assert.Equal("OriginDoesNotSpanRewindUT", result.SkipReason);
            Assert.Equal(committedCountBefore, RecordingStore.CommittedRecordings.Count);
            Assert.Equal(markerTargetBefore, marker.SupersedeTargetId);
        }

        // =====================================================================
        // 3. Origin entirely post-rewind -> Skipped
        // =====================================================================

        [Fact]
        public void SplitOriginAtRewindUT_OriginEntirelyPostRewind_NoSplit()
        {
            var origin = BuildRecording("rec_post", 40.0, 53.0, midUT: double.NaN,
                treeId: "tree_3");
            InstallOriginInTree(origin, "tree_3");
            var marker = BuildMarker(origin, rewindUT: 34.0);
            int committedCountBefore = RecordingStore.CommittedRecordings.Count;

            var result = RecordingTreeSplitter.SplitOriginAtRewindUT(marker, null);

            Assert.True(result.Skipped);
            Assert.Equal("OriginDoesNotSpanRewindUT", result.SkipReason);
            Assert.Equal(committedCountBefore, RecordingStore.CommittedRecordings.Count);
        }

        // =====================================================================
        // 3b. Stale ExplicitStartUT must not lure splitter into empty-HEAD split
        // =====================================================================
        //
        // Regression for the build-PR-872 phantom STASH entry: a recording whose
        // sampled content starts at the rewind UT (no pre-rewind data) but whose
        // `ExplicitStartUT` carries a stale earlier value would, under the old
        // `Recording.StartUT`-based strict-span check, pass the splitter's gate
        // and reach `RecordingOptimizer.SplitAtSection`. The section-boundary
        // partition there ignores `ExplicitStartUT`, so HEAD ended up empty
        // (0 Points / 0 sections / 0 OrbitSegments) while still carrying the
        // origin's id + terminal state + slot/chain metadata; `IsPreRewindCarveOut`
        // then protected that empty HEAD from the supersede write-set as a
        // PreRewindChainHead and the user saw a phantom STASH entry on the slot.
        // The strict-span check now reads from `TryGetActualTrajectoryBounds`,
        // which ignores `ExplicitStartUT`.

        [Fact]
        public void SplitOriginAtRewindUT_StaleExplicitStartUT_NoEmptyHeadSplit()
        {
            // Actual content [82.96, 92.72]; rewindUT == 82.96 so the recording
            // has no pre-rewind sampled content.
            var origin = BuildRecording("rec_stale", startUT: 82.96, endUT: 92.72,
                midUT: 88.0, treeId: "tree_stale",
                terminal: TerminalState.Destroyed);
            // Stale `ExplicitStartUT` pointing before the rewind UT. Mirrors the
            // failure mode observed in saves where an earlier optimizer pass
            // trimmed leading Points but left `ExplicitStartUT` behind.
            origin.ExplicitStartUT = 82.4;
            InstallOriginInTree(origin, "tree_stale");

            // Sanity: blended `StartUT` returns the stale 82.4, but actual
            // bounds report 82.96 — exactly the divergence the bug exploited.
            Assert.Equal(82.4, origin.StartUT);
            Assert.True(origin.TryGetActualTrajectoryBounds(
                out double actualStart, out double actualEnd));
            Assert.Equal(82.96, actualStart);
            Assert.Equal(92.72, actualEnd);

            var marker = BuildMarker(origin, rewindUT: 82.96);
            string markerTargetBefore = marker.SupersedeTargetId;
            int committedCountBefore = RecordingStore.CommittedRecordings.Count;

            var result = RecordingTreeSplitter.SplitOriginAtRewindUT(marker, null);

            Assert.True(result.Skipped);
            Assert.Equal("OriginDoesNotSpanRewindUT", result.SkipReason);
            // No TIP was created.
            Assert.Null(result.TipRecordingId);
            Assert.Equal(committedCountBefore, RecordingStore.CommittedRecordings.Count);
            // Marker untouched so the caller's whole-recording supersede row
            // still names origin as the target.
            Assert.Equal(markerTargetBefore, marker.SupersedeTargetId);
            // Origin payload untouched — Points / TrackSections still describe
            // the live post-rewind history (no empty-HEAD trim happened).
            Assert.Equal(3, origin.Points.Count);
            Assert.Single(origin.TrackSections);
            // Skip log reports both views so a reader can spot stale
            // `ExplicitStartUT` at a glance.
            Assert.Contains(logLines, l =>
                l.Contains("[Splitter]")
                && l.Contains("actual trajectory bounds [82.96,92.72]")
                && l.Contains("blended bounds=[82.40,92.72]"));
        }

        // =====================================================================
        // 3c. Symmetric stale ExplicitEndUT must not lure splitter into empty-TIP
        // =====================================================================
        //
        // Mirror direction of case 3b: a recording whose actual content ENDS
        // before the rewind UT but whose `ExplicitEndUT` carries a later stale
        // value. Without the actual-bounds gate, the splitter's strict-span
        // check (and `SplitAtUT`'s own precondition) would happily proceed,
        // `SplitAtSection`'s section-boundary partition would push everything
        // into HEAD and leave TIP with zero content — a phantom on the
        // post-rewind side instead of the pre-rewind side. Same fix as 3b:
        // the actual-bounds view at the strict-span gate catches both
        // directions of "data doesn't strictly span rewindUT" symmetrically.

        [Fact]
        public void SplitOriginAtRewindUT_StaleExplicitEndUT_NoEmptyTipSplit()
        {
            // Actual content [80.0, 82.5]; rewindUT == 82.96 is past the
            // last sampled point. No real post-rewind data to put in TIP.
            var origin = BuildRecording("rec_stale_end", startUT: 80.0, endUT: 82.5,
                midUT: 81.2, treeId: "tree_stale_end",
                terminal: TerminalState.Destroyed);
            // Stale `ExplicitEndUT` pointing past the rewind UT — mirrors a
            // recording that was once longer but had its post-rewind tail
            // trimmed by an earlier optimizer pass without clearing the
            // explicit bound.
            origin.ExplicitEndUT = 92.72;
            InstallOriginInTree(origin, "tree_stale_end");

            // Sanity: blended `EndUT` returns the stale 92.72, but actual
            // bounds report 82.5 — exactly the divergence the bug would
            // exploit in the mirror direction.
            Assert.Equal(92.72, origin.EndUT);
            Assert.True(origin.TryGetActualTrajectoryBounds(
                out double actualStart, out double actualEnd));
            Assert.Equal(80.0, actualStart);
            Assert.Equal(82.5, actualEnd);

            var marker = BuildMarker(origin, rewindUT: 82.96);
            string markerTargetBefore = marker.SupersedeTargetId;
            int committedCountBefore = RecordingStore.CommittedRecordings.Count;

            var result = RecordingTreeSplitter.SplitOriginAtRewindUT(marker, null);

            Assert.True(result.Skipped);
            Assert.Equal("OriginDoesNotSpanRewindUT", result.SkipReason);
            Assert.Null(result.TipRecordingId);
            Assert.Equal(committedCountBefore, RecordingStore.CommittedRecordings.Count);
            Assert.Equal(markerTargetBefore, marker.SupersedeTargetId);
            Assert.Equal(3, origin.Points.Count);
            Assert.Single(origin.TrackSections);
            Assert.Contains(logLines, l =>
                l.Contains("[Splitter]")
                && l.Contains("actual trajectory bounds [80.00,82.50]")
                && l.Contains("blended bounds=[80.00,92.72]"));
        }

        // =====================================================================
        // 3d. Recording with no sampled content at all -> Skipped
        // =====================================================================
        //
        // Covers the `<no sampled content>` log-branch string in the new
        // skip-message format. A Recording carrying only ExplicitStartUT /
        // ExplicitEndUT but zero Points / TrackSections / OrbitSegments
        // (pre-sampling transient state, or a synthesized fixture) reaches
        // `TryGetActualTrajectoryBounds`-returns-false and the strict-span
        // gate rejects with the `<no sampled content>` log payload.

        [Fact]
        public void SplitOriginAtRewindUT_NoActualBounds_NoSplit()
        {
            var origin = new Recording
            {
                RecordingId = "rec_explicit_only",
                VesselName = "rec_explicit_only",
                TreeId = "tree_explicit_only",
                MergeState = MergeState.Immutable,
                // Explicit bounds that span the rewind UT, but no Points /
                // TrackSections / OrbitSegments — `TryGetActualTrajectoryBounds`
                // returns false.
                ExplicitStartUT = 70.0,
                ExplicitEndUT = 100.0,
            };
            InstallOriginInTree(origin, "tree_explicit_only");

            Assert.False(origin.HasActualTrajectoryBounds);
            // Blended view would happily span the rewind point — the old
            // gate would have proceeded.
            Assert.Equal(70.0, origin.StartUT);
            Assert.Equal(100.0, origin.EndUT);

            var marker = BuildMarker(origin, rewindUT: 85.0);
            int committedCountBefore = RecordingStore.CommittedRecordings.Count;

            var result = RecordingTreeSplitter.SplitOriginAtRewindUT(marker, null);

            Assert.True(result.Skipped);
            Assert.Equal("OriginDoesNotSpanRewindUT", result.SkipReason);
            Assert.Null(result.TipRecordingId);
            Assert.Equal(committedCountBefore, RecordingStore.CommittedRecordings.Count);
            Assert.Contains(logLines, l =>
                l.Contains("[Splitter]")
                && l.Contains("actual trajectory bounds <no sampled content>")
                && l.Contains("blended bounds=[70.00,100.00]"));
        }

        // =====================================================================
        // 4. NaN rewindUT -> Skipped
        // =====================================================================

        [Fact]
        public void SplitOriginAtRewindUT_NaNRewindUT_NoSplit()
        {
            var origin = BuildRecording("rec_nan", 8.0, 53.0, midUT: 34.0,
                treeId: "tree_4");
            InstallOriginInTree(origin, "tree_4");
            var marker = BuildMarker(origin, rewindUT: double.NaN);

            var result = RecordingTreeSplitter.SplitOriginAtRewindUT(marker, null);

            Assert.True(result.Skipped);
            Assert.Equal("RewindPointUTUnset", result.SkipReason);
            Assert.Contains(logLines, l =>
                l.Contains("[Splitter]") && l.Contains("RewindPointUT is NaN"));
        }

        // =====================================================================
        // 5. BranchPoints reparented
        // =====================================================================

        [Fact]
        public void SplitOriginAtRewindUT_BPsReparented()
        {
            var origin = BuildRecording("rec_origin", 8.0, 53.0, midUT: 34.0,
                treeId: "tree_5", terminal: TerminalState.Destroyed);
            var tree = InstallOriginInTree(origin, "tree_5");

            var bpEarly = new BranchPoint
            {
                Id = "bp_early",
                Type = BranchPointType.Breakup,
                UT = 20.0,
                ParentRecordingIds = new List<string> { origin.RecordingId },
            };
            var bpEdge = new BranchPoint
            {
                Id = "bp_edge",
                Type = BranchPointType.Breakup,
                UT = 34.0,
                ParentRecordingIds = new List<string> { origin.RecordingId },
            };
            var bpLate = new BranchPoint
            {
                Id = "bp_late",
                Type = BranchPointType.Breakup,
                UT = 40.0,
                ParentRecordingIds = new List<string> { origin.RecordingId },
            };
            tree.BranchPoints.Add(bpEarly);
            tree.BranchPoints.Add(bpEdge);
            tree.BranchPoints.Add(bpLate);

            var marker = BuildMarker(origin, rewindUT: 34.0);

            var result = RecordingTreeSplitter.SplitOriginAtRewindUT(marker, null);

            Assert.False(result.Skipped);
            Recording tip = FindCommitted(result.TipRecordingId);

            // bp_early stays on HEAD.
            Assert.Contains(origin.RecordingId, bpEarly.ParentRecordingIds);
            Assert.DoesNotContain(tip.RecordingId, bpEarly.ParentRecordingIds);

            // bp_edge (UT == rewindUT) reparents to TIP per Step 2.6 edge rule.
            Assert.DoesNotContain(origin.RecordingId, bpEdge.ParentRecordingIds);
            Assert.Contains(tip.RecordingId, bpEdge.ParentRecordingIds);

            // bp_late reparents to TIP.
            Assert.DoesNotContain(origin.RecordingId, bpLate.ParentRecordingIds);
            Assert.Contains(tip.RecordingId, bpLate.ParentRecordingIds);

            // Counter (2 = edge + late; early stayed on HEAD).
            Assert.Equal(2, result.BpReparented);
        }

        // catches: the Re-Fly split repointing a branch point to TIP but leaving the EVA
        // kerbal that branch point created naming HEAD (SplitParentLinks child links), and
        // the rollback ledger not undoing the child rewrite.
        [Fact]
        public void SplitOriginAtRewindUT_ChildParentLinksFollowTheirBranchPoint_AndRollBack()
        {
            var origin = BuildRecording("rec_origin", 8.0, 53.0, midUT: 34.0,
                treeId: "tree_5c", terminal: TerminalState.Destroyed);
            var tree = InstallOriginInTree(origin, "tree_5c");

            var evaEarly = new BranchPoint
            {
                Id = "bp_eva_early", Type = BranchPointType.EVA, UT = 20.0,
                ParentRecordingIds = new List<string> { origin.RecordingId },
                ChildRecordingIds = new List<string> { "kerbal_early" },
            };
            var evaLate = new BranchPoint
            {
                Id = "bp_eva_late", Type = BranchPointType.EVA, UT = 40.0,
                ParentRecordingIds = new List<string> { origin.RecordingId },
                ChildRecordingIds = new List<string> { "kerbal_late" },
            };
            tree.BranchPoints.Add(evaEarly);
            tree.BranchPoints.Add(evaLate);
            var kerbalEarly = BuildRecording("kerbal_early", 20.0, 30.0, midUT: 25.0, treeId: "tree_5c");
            kerbalEarly.EvaCrewName = "Jeb";
            kerbalEarly.ParentRecordingId = origin.RecordingId;
            kerbalEarly.ParentBranchPointId = evaEarly.Id;
            var kerbalLate = BuildRecording("kerbal_late", 40.0, 50.0, midUT: 45.0, treeId: "tree_5c");
            kerbalLate.EvaCrewName = "Bill";
            kerbalLate.ParentRecordingId = origin.RecordingId;
            kerbalLate.ParentBranchPointId = evaLate.Id;
            tree.AddOrReplaceRecording(kerbalEarly);
            tree.AddOrReplaceRecording(kerbalLate);

            var marker = BuildMarker(origin, rewindUT: 34.0);
            var result = RecordingTreeSplitter.SplitOriginAtRewindUT(marker, null);

            Assert.False(result.Skipped);
            string tipId = result.TipRecordingId;
            Assert.Equal(new[] { origin.RecordingId }, evaEarly.ParentRecordingIds);
            Assert.Equal(origin.RecordingId, kerbalEarly.ParentRecordingId);
            Assert.Equal(new[] { tipId }, evaLate.ParentRecordingIds);
            Assert.Equal(tipId, kerbalLate.ParentRecordingId);
            Assert.Equal(1, result.BpReparented);
            Assert.Equal(1, result.ChildParentReparented);
            Assert.Contains(logLines, l => l.Contains("[SplitParentLinks]")
                && l.Contains("Re-Fly split") && l.Contains("childParents=1"));

            // The ledger entry for the child rewrite undoes it.
            RecordingTreeSplitter.SplitMutationLedger.Undo(
                RecordingTreeSplitter.SplitMutationLedger.ChildParent(
                    kerbalLate, origin.RecordingId, tipId));
            Assert.Equal(origin.RecordingId, kerbalLate.ParentRecordingId);
        }

        // =====================================================================
        // 6. Debris reparented
        // =====================================================================

        [Fact]
        public void SplitOriginAtRewindUT_DebrisReparented()
        {
            var origin = BuildRecording("rec_origin", 8.0, 53.0, midUT: 34.0,
                treeId: "tree_6", terminal: TerminalState.Destroyed);
            var tree = InstallOriginInTree(origin, "tree_6");

            // Two pre-rewind, two post-rewind debris.
            var debrisPre1 = BuildDebrisRecording("d_pre1", origin.RecordingId, startUT: 22.0,
                endUT: 30.0, treeId: "tree_6");
            var debrisPre2 = BuildDebrisRecording("d_pre2", origin.RecordingId, startUT: 22.5,
                endUT: 32.0, treeId: "tree_6");
            var debrisPost1 = BuildDebrisRecording("d_post1", origin.RecordingId, startUT: 40.0,
                endUT: 52.0, treeId: "tree_6");
            var debrisPost2 = BuildDebrisRecording("d_post2", origin.RecordingId, startUT: 42.0,
                endUT: 50.0, treeId: "tree_6");
            tree.AddOrReplaceRecording(debrisPre1);
            tree.AddOrReplaceRecording(debrisPre2);
            tree.AddOrReplaceRecording(debrisPost1);
            tree.AddOrReplaceRecording(debrisPost2);
            RecordingStore.AddCommittedInternal(debrisPre1);
            RecordingStore.AddCommittedInternal(debrisPre2);
            RecordingStore.AddCommittedInternal(debrisPost1);
            RecordingStore.AddCommittedInternal(debrisPost2);

            var marker = BuildMarker(origin, rewindUT: 34.0);

            var result = RecordingTreeSplitter.SplitOriginAtRewindUT(marker, null);

            Assert.False(result.Skipped);
            Assert.Equal(2, result.DebrisReparented);
            Assert.Equal(origin.RecordingId, debrisPre1.ParentAnchorRecordingId);
            Assert.Equal(origin.RecordingId, debrisPre2.ParentAnchorRecordingId);
            Assert.Equal(result.TipRecordingId, debrisPost1.ParentAnchorRecordingId);
            Assert.Equal(result.TipRecordingId, debrisPost2.ParentAnchorRecordingId);
        }

        private static Recording BuildDebrisRecording(string id, string parentRecordingId,
            double startUT, double endUT, string treeId)
        {
            var rec = new Recording
            {
                RecordingId = id,
                VesselName = id,
                TreeId = treeId,
                IsDebris = true,
                ParentAnchorRecordingId = parentRecordingId,
                MergeState = MergeState.Immutable,
            };
            rec.Points.Add(PointAt(startUT));
            rec.Points.Add(PointAt(endUT));
            rec.TrackSections.Add(new TrackSection
            {
                environment = SegmentEnvironment.Atmospheric,
                referenceFrame = ReferenceFrame.Absolute,
                startUT = startUT,
                endUT = endUT,
                sampleRateHz = 1f,
                minAltitude = float.NaN,
                maxAltitude = float.NaN,
                frames = new List<TrajectoryPoint>
                {
                    PointAt(startUT),
                    PointAt(endUT),
                },
            });
            return rec;
        }

        // =====================================================================
        // 6a. Relative sections of other recordings follow the cut (L12)
        // =====================================================================

        private static TrackSection RelativeSection(double startUT, double endUT, string anchorId)
        {
            return new TrackSection
            {
                environment = SegmentEnvironment.ExoBallistic,
                referenceFrame = ReferenceFrame.Relative,
                anchorRecordingId = anchorId,
                startUT = startUT,
                endUT = endUT,
                sampleRateHz = 1f,
                minAltitude = float.NaN,
                maxAltitude = float.NaN,
                frames = new List<TrajectoryPoint> { PointAt(startUT), PointAt(endUT) },
            };
        }

        [Fact]
        public void SplitOriginAtRewindUT_OtherRecordingsRelativeSectionsAfterTheCut_FollowTip()
        {
            // L12: a vessel recorded relative to the origin after the rewind UT kept its
            // anchor on HEAD, which ends at the rewind UT, so its ghost lost the anchor.
            var origin = BuildRecording("rec_origin", 8.0, 53.0, midUT: 34.0,
                treeId: "tree_l12", terminal: TerminalState.Orbiting);
            var tree = InstallOriginInTree(origin, "tree_l12");

            var docker = new Recording
            {
                RecordingId = "rec_docker", VesselName = "docker", TreeId = "tree_other",
                MergeState = MergeState.Immutable,
            };
            docker.TrackSections.Add(RelativeSection(10.0, 20.0, origin.RecordingId));
            docker.TrackSections.Add(RelativeSection(30.0, 38.0, origin.RecordingId));
            docker.TrackSections.Add(RelativeSection(40.0, 50.0, origin.RecordingId));
            docker.Points.Add(PointAt(10.0));
            docker.Points.Add(PointAt(50.0));
            RecordingStore.AddCommittedInternal(docker);

            var marker = BuildMarker(origin, rewindUT: 34.0);
            var attempt = new Recording
            {
                RecordingId = "rec_attempt_child", VesselName = "attempt", TreeId = "tree_l12",
                MergeState = MergeState.NotCommitted, CreatingSessionId = marker.SessionId,
            };
            attempt.TrackSections.Add(RelativeSection(40.0, 50.0, origin.RecordingId));
            attempt.Points.Add(PointAt(40.0));
            attempt.Points.Add(PointAt(50.0));
            tree.AddOrReplaceRecording(attempt);
            RecordingStore.AddCommittedInternal(attempt);

            var result = RecordingTreeSplitter.SplitOriginAtRewindUT(marker, null);

            Assert.False(result.Skipped);
            Assert.Equal(origin.RecordingId, docker.TrackSections[0].anchorRecordingId);
            Assert.Equal(origin.RecordingId, docker.TrackSections[1].anchorRecordingId);
            Assert.Equal(result.TipRecordingId, docker.TrackSections[2].anchorRecordingId);
            Assert.Equal(origin.RecordingId, attempt.TrackSections[0].anchorRecordingId);
            Assert.Equal(1, result.OtherAnchorRewrites);
            Assert.Equal(1, result.OtherAnchorStraddlers);
            Assert.True(docker.FilesDirty);
            Assert.Contains(logLines, l => l.Contains("Step8: anchor rewrites")
                && l.Contains("otherSections=1") && l.Contains("otherStraddlersKeptOnHead=1"));
        }

        // =====================================================================
        // 6a'. The cut never lands inside a time jump (owner ruling Q18)
        // =====================================================================

        [Fact]
        public void SplitOriginAtRewindUT_RewindInsideATimeJump_CutsAtTheJumpStart_AndReentryIsIdempotent()
        {
            var origin = BuildRecording("rec_origin", 8.0, 53.0, midUT: 30.0,
                treeId: "tree_q18", terminal: TerminalState.Orbiting);
            origin.SegmentEvents.Add(TimeJumpManager.CreateTimeJumpEvent(
                30.0, 40.0, 0, 0, 0, 0f, 0f, 0f));
            InstallOriginInTree(origin, "tree_q18");
            var marker = BuildMarker(origin, rewindUT: 34.0);

            var result = RecordingTreeSplitter.SplitOriginAtRewindUT(marker, null);

            Assert.False(result.Skipped);
            var tip = FindCommitted(result.TipRecordingId);
            Assert.NotNull(tip);
            Assert.Equal(30.0, origin.EndUT, 6);
            Assert.Equal(30.0, tip.StartUT, 6);
            Assert.Contains(tip.SegmentEvents, e => e.type == SegmentEventType.TimeJump);
            Assert.Contains(logLines, l => l.Contains("Re-Fly cut moved out of time-jump")
                && l.Contains("rewindUT=34.00") && l.Contains("cutUT=30.00"));

            // A finisher re-run after the marker names TIP resolves the same cut.
            int committedBefore = RecordingStore.CommittedRecordings.Count;
            Assert.Equal(tip.RecordingId, marker.SupersedeTargetId);
            var again = RecordingTreeSplitter.SplitOriginAtRewindUT(marker, null);
            Assert.Equal(committedBefore, RecordingStore.CommittedRecordings.Count);
            Assert.Equal(tip.RecordingId, again.TipRecordingId);
            Assert.Contains(logLines, l => l.Contains("idempotent re-entry"));
        }

        // =====================================================================
        // 6b. Continuation-parented redo debris is NOT reparented to TIP
        // =====================================================================

        /// <summary>
        /// Regression for "v0.9.2 In-place Re-Fly debris attributed to pre-rewind
        /// root recording". Post-rewind debris that the recorder correctly anchors
        /// to the in-place continuation fork (<see cref="Recording.ParentAnchorRecordingId"/>
        /// == the marker's <c>ActiveReFlyRecordingId</c>, NOT origin) must be left
        /// untouched by the origin splitter. Only ORIGIN-parented post-rewind
        /// debris (genuine original-timeline breakup debris the re-fly redid)
        /// reparent to the superseded TIP. The splitter cannot distinguish the
        /// two populations by UT alone — both separate after the rewind moment —
        /// so it keys strictly on <c>ParentAnchorRecordingId == origin</c>. This
        /// pins that a fork-parented row survives the split on the fork, so it
        /// stays visible after the supersede commit (the
        /// <c>SupersedeCommitTests</c> counterpart proves the visibility half).
        /// </summary>
        [Fact]
        public void SplitOriginAtRewindUT_ContinuationParentedDebris_NotReparentedToTip()
        {
            var origin = BuildRecording("rec_origin", 8.0, 53.0, midUT: 34.0,
                treeId: "tree_6b", terminal: TerminalState.Destroyed);
            var tree = InstallOriginInTree(origin, "tree_6b");

            // Post-rewind debris from the ORIGINAL timeline (parent == origin):
            // must reparent to TIP.
            var debrisOriginPost = BuildDebrisRecording("d_origin_post", origin.RecordingId,
                startUT: 40.0, endUT: 52.0, treeId: "tree_6b");
            // Post-rewind redo debris the recorder anchored to the in-place
            // continuation fork (parent == "rec_fork"): must stay on the fork.
            var debrisForkPost = BuildDebrisRecording("d_fork_post", "rec_fork",
                startUT: 41.0, endUT: 52.0, treeId: "tree_6b");
            tree.AddOrReplaceRecording(debrisOriginPost);
            tree.AddOrReplaceRecording(debrisForkPost);
            RecordingStore.AddCommittedInternal(debrisOriginPost);
            RecordingStore.AddCommittedInternal(debrisForkPost);

            var marker = BuildMarker(origin, rewindUT: 34.0, forkId: "rec_fork");

            var result = RecordingTreeSplitter.SplitOriginAtRewindUT(marker, null);

            Assert.False(result.Skipped);
            // Only the origin-parented post-rewind debris reparents.
            Assert.Equal(1, result.DebrisReparented);
            Assert.Equal(result.TipRecordingId, debrisOriginPost.ParentAnchorRecordingId);
            // The fork-parented redo debris is left exactly where the recorder
            // put it — on the continuation, which survives the merge visible.
            Assert.Equal("rec_fork", debrisForkPost.ParentAnchorRecordingId);
        }

        // =====================================================================
        // 7. Ledger action retag by UT
        // =====================================================================

        [Fact]
        public void SplitOriginAtRewindUT_LedgerActionsRetagged()
        {
            var origin = BuildRecording("rec_origin", 8.0, 53.0, midUT: 34.0,
                treeId: "tree_7", terminal: TerminalState.Destroyed);
            InstallOriginInTree(origin, "tree_7");

            var a10 = new GameAction
            {
                UT = 10.0,
                Type = GameActionType.FundsEarning,
                RecordingId = origin.RecordingId,
                FundsAwarded = 100f,
            };
            var a20 = new GameAction
            {
                UT = 20.0,
                Type = GameActionType.ScienceEarning,
                RecordingId = origin.RecordingId,
                ScienceAwarded = 5f,
            };
            var a50 = new GameAction
            {
                UT = 50.0,
                Type = GameActionType.ReputationPenalty,
                RecordingId = origin.RecordingId,
                NominalPenalty = 10f,
            };
            Ledger.AddAction(a10);
            Ledger.AddAction(a20);
            Ledger.AddAction(a50);

            int versionBefore = Ledger.StateVersion;

            var marker = BuildMarker(origin, rewindUT: 34.0);
            var result = RecordingTreeSplitter.SplitOriginAtRewindUT(marker, null);

            Assert.False(result.Skipped);
            Assert.Equal(origin.RecordingId, a10.RecordingId);
            Assert.Equal(origin.RecordingId, a20.RecordingId);
            Assert.Equal(result.TipRecordingId, a50.RecordingId);
            Assert.Equal(1, result.ActionsRetagged);
            Assert.True(Ledger.StateVersion > versionBefore,
                $"Expected Ledger.StateVersion bump after retag (before={versionBefore} after={Ledger.StateVersion})");
        }

        [Fact]
        public void SplitOriginAtRewindUT_PreRewindBoardedDeath_RetaggedToTipByEndUT()
        {
            // TOMBSTONE-GUARD-SCREENS-AN-INTERVAL-ACTION-BY-ITS-START, splitter side:
            // a KerbalAssignment that boarded before the rewind and encodes a death
            // after it moves to TIP by its EndUT (the mirror of the tombstone guard);
            // an Aboard interval follows it by its EndUT too (the crew's end-of-flight fate,
            // REFLY-MERGED-DEATH-PERMANENT-VIA-SUPERSEDED-CO-ROW); a Recovered interval
            // stays on HEAD by its UT.
            var origin = BuildRecording("rec_origin", 8.0, 53.0, midUT: 34.0,
                treeId: "tree_7d", terminal: TerminalState.Destroyed);
            InstallOriginInTree(origin, "tree_7d");

            var death = new GameAction
            {
                UT = 8.0,
                Type = GameActionType.KerbalAssignment,
                RecordingId = origin.RecordingId,
                KerbalName = "Bill Kerman",
                StartUT = 8.0f,
                EndUT = 53.0f,
                KerbalEndStateField = KerbalEndState.Dead,
            };
            var aboard = new GameAction
            {
                UT = 8.0,
                Type = GameActionType.KerbalAssignment,
                RecordingId = origin.RecordingId,
                KerbalName = "Bob Kerman",
                StartUT = 8.0f,
                EndUT = 53.0f,
                KerbalEndStateField = KerbalEndState.Aboard,
            };
            var recovered = new GameAction
            {
                UT = 8.0,
                Type = GameActionType.KerbalAssignment,
                RecordingId = origin.RecordingId,
                KerbalName = "Val Kerman",
                StartUT = 8.0f,
                EndUT = 53.0f,
                KerbalEndStateField = KerbalEndState.Recovered,
            };
            Ledger.AddAction(death);
            Ledger.AddAction(aboard);
            Ledger.AddAction(recovered);

            var marker = BuildMarker(origin, rewindUT: 34.0);
            var result = RecordingTreeSplitter.SplitOriginAtRewindUT(marker, null);

            Assert.False(result.Skipped);
            Assert.Equal(result.TipRecordingId, death.RecordingId);
            Assert.Equal(result.TipRecordingId, aboard.RecordingId);
            Assert.Equal(origin.RecordingId, recovered.RecordingId);
            Assert.Equal(2, result.ActionsRetagged);
            Assert.Contains(logLines, l =>
                l.Contains("Step9: ledger action retag") && l.Contains("actionsRetagged=2 ")
                && l.Contains("deathIntervalsRetaggedByEndUT=1 "));
            Assert.Contains(logLines, l =>
                l.Contains("Step9: 1 pre-rewind-boarded open-ended crew row(s) retagged to TIP by endUT"));
        }

        // =====================================================================
        // 8. Partial-resume idempotent
        // =====================================================================

        [Fact]
        public void SplitOriginAtRewindUT_PartialResumeIdempotent()
        {
            var origin = BuildRecording("rec_origin", 8.0, 53.0, midUT: 34.0,
                treeId: "tree_8", terminal: TerminalState.Destroyed);
            var tree = InstallOriginInTree(origin, "tree_8");

            // Add a late BP that should reparent to TIP.
            var bpLate = new BranchPoint
            {
                Id = "bp_late",
                Type = BranchPointType.Breakup,
                UT = 40.0,
                ParentRecordingIds = new List<string> { origin.RecordingId },
            };
            tree.BranchPoints.Add(bpLate);

            var marker = BuildMarker(origin, rewindUT: 34.0);

            // First call: split runs end-to-end.
            var first = RecordingTreeSplitter.SplitOriginAtRewindUT(marker, null);
            Assert.False(first.Skipped);
            string tipId = first.TipRecordingId;
            Assert.Equal(tipId, marker.SupersedeTargetId);
            Assert.Equal(1, first.BpReparented);
            Assert.DoesNotContain(origin.RecordingId, bpLate.ParentRecordingIds);
            Assert.Contains(tipId, bpLate.ParentRecordingIds);

            int committedCount = RecordingStore.CommittedRecordings.Count;

            // Second call: idempotent re-entry path detects the existing TIP
            // and replays the post-split steps without adding a duplicate.
            var second = RecordingTreeSplitter.SplitOriginAtRewindUT(marker, null);
            Assert.False(second.Skipped);
            Assert.Equal(tipId, second.TipRecordingId);
            // No new recording added.
            Assert.Equal(committedCount, RecordingStore.CommittedRecordings.Count);
            // Predicate no longer matches -> no new BP retag.
            Assert.Equal(0, second.BpReparented);
            // Marker still points at TIP.
            Assert.Equal(tipId, marker.SupersedeTargetId);

            Assert.Contains(logLines, l =>
                l.Contains("[Splitter]")
                && l.Contains("idempotent re-entry"));
        }

        // =====================================================================
        // 9. Orbit-segment straddles rewindUT -> split now succeeds (tail-clone)
        // =====================================================================

        [Fact]
        public void SplitOriginAtRewindUT_OrbitSegmentStraddlesRewindUT_SplitsCleanly()
        {
            // Task A7 removed the SplitAtUT orbit-segment-straddle guard.
            // SplitAtSection's OrbitSegments partition now tail-clones the
            // straddling segment into TIP at startUT=splitUT, so the splitter
            // completes cleanly and marker.SupersedeTargetId is mutated to TIP's
            // id (so AppendRelations writes a TIP -> fork row instead of
            // origin -> fork).
            //
            // Build the origin directly (not via BuildRecording) so the
            // TrackSection has null frames. HasCompleteTrackSectionPayloadForFlatSync
            // then fails and SplitAtSection's downstream TrySyncFlat does not
            // rebuild OrbitSegments from the (un-partitioned) OrbitalCheckpoint
            // section's checkpoints — which would undo the partition under test.
            // Also use isPredicted=true so the EnsureCheckpoint bridge does not
            // add an OrbitalCheckpoint section that would be re-sorted in front
            // of the synthetic boundary section, invalidating sectionIndex and
            // routing SplitAtSection into the Unity-only Slerp interpolation
            // branch (xUnit tests run outside the Unity runtime).
            var origin = new Recording
            {
                RecordingId = "rec_straddle",
                VesselName = "rec_straddle",
                TreeId = "tree_9",
                MergeState = MergeState.Immutable,
                TerminalStateValue = TerminalState.Destroyed,
            };
            origin.Points.Add(PointAt(8.0));
            origin.Points.Add(PointAt(34.0));
            origin.Points.Add(PointAt(53.0));
            origin.TrackSections.Add(new TrackSection
            {
                environment = SegmentEnvironment.ExoBallistic,
                referenceFrame = ReferenceFrame.Absolute,
                startUT = 8.0,
                endUT = 53.0,
                sampleRateHz = 1f,
                minAltitude = float.NaN,
                maxAltitude = float.NaN,
                frames = null,
            });
            var orbitalRot = new Quaternion(0.1f, 0.2f, 0.3f, 0.9f);
            var angVel = new Vector3(0.01f, 0.02f, 0.03f);
            origin.OrbitSegments.Add(new OrbitSegment
            {
                startUT = 20.0,
                endUT = 50.0,
                bodyName = "Kerbin",
                inclination = 12.5,
                eccentricity = 0.123,
                semiMajorAxis = 700000.0,
                longitudeOfAscendingNode = 45.0,
                argumentOfPeriapsis = 90.0,
                meanAnomalyAtEpoch = 1.5,
                epoch = 20.0,
                isPredicted = true,
                orbitalFrameRotation = orbitalRot,
                angularVelocity = angVel,
            });
            InstallOriginInTree(origin, "tree_9");

            var marker = BuildMarker(origin, rewindUT: 34.0);

            var result = RecordingTreeSplitter.SplitOriginAtRewindUT(marker, null);

            // Split completes (no fallback).
            Assert.False(result.Skipped);
            Assert.Null(result.SkipReason);
            Assert.Equal("rec_straddle", result.HeadRecordingId);
            Assert.NotNull(result.TipRecordingId);
            Assert.NotEqual("rec_straddle", result.TipRecordingId);

            Recording head = FindCommitted("rec_straddle");
            Recording tip = FindCommitted(result.TipRecordingId);
            Assert.NotNull(head);
            Assert.NotNull(tip);

            // HEAD keeps the head-trimmed segment [20, 34].
            Assert.Single(head.OrbitSegments);
            Assert.Equal(20.0, head.OrbitSegments[0].startUT);
            Assert.Equal(34.0, head.OrbitSegments[0].endUT);

            // TIP carries the tail-clone [34, 50] with identical Kepler elements.
            Assert.Single(tip.OrbitSegments);
            var tipSeg = tip.OrbitSegments[0];
            Assert.Equal(34.0, tipSeg.startUT);
            Assert.Equal(50.0, tipSeg.endUT);
            Assert.Equal("Kerbin", tipSeg.bodyName);
            Assert.Equal(12.5, tipSeg.inclination);
            Assert.Equal(0.123, tipSeg.eccentricity);
            Assert.Equal(700000.0, tipSeg.semiMajorAxis);
            Assert.Equal(45.0, tipSeg.longitudeOfAscendingNode);
            Assert.Equal(90.0, tipSeg.argumentOfPeriapsis);
            Assert.Equal(1.5, tipSeg.meanAnomalyAtEpoch);
            Assert.Equal(20.0, tipSeg.epoch);
            Assert.True(tipSeg.isPredicted);
            Assert.Equal(orbitalRot, tipSeg.orbitalFrameRotation);
            Assert.Equal(angVel, tipSeg.angularVelocity);

            // Marker mutated to TIP's id — AppendRelations will write TIP -> fork.
            Assert.Equal(tip.RecordingId, marker.SupersedeTargetId);
        }

        // =====================================================================
        // 10. EVA recording preserves linkage
        // =====================================================================

        [Fact]
        public void SplitOriginAtRewindUT_OriginIsEVARecording_SplitsAndPreservesEVALinkage()
        {
            var origin = BuildRecording("rec_eva", 8.0, 53.0, midUT: 34.0,
                treeId: "tree_10", terminal: TerminalState.Destroyed);
            origin.EvaCrewName = "Bob Kerman";
            origin.ParentRecordingId = "rec_parent_vessel";
            InstallOriginInTree(origin, "tree_10");

            var marker = BuildMarker(origin, rewindUT: 34.0);
            var result = RecordingTreeSplitter.SplitOriginAtRewindUT(marker, null);

            Assert.False(result.Skipped);
            Recording tip = FindCommitted(result.TipRecordingId);
            Recording head = FindCommitted(origin.RecordingId);
            Assert.NotNull(tip);

            Assert.Equal("Bob Kerman", head.EvaCrewName);
            Assert.Equal("Bob Kerman", tip.EvaCrewName);
            Assert.Equal("rec_parent_vessel", head.ParentRecordingId);
            Assert.Equal("rec_parent_vessel", tip.ParentRecordingId);
        }

        // =====================================================================
        // 11. ChildBranchPointId move rule
        // =====================================================================

        [Fact]
        public void SplitOriginAtRewindUT_ChildBranchPointIdMovesPerRewindUTRule_PreRewindStays()
        {
            var origin = BuildRecording("rec_origin", 8.0, 53.0, midUT: 34.0,
                treeId: "tree_11", terminal: TerminalState.Destroyed);
            var tree = InstallOriginInTree(origin, "tree_11");

            var bpPre = new BranchPoint
            {
                Id = "bp_pre",
                Type = BranchPointType.Undock,
                UT = 20.0, // pre-rewind
                ParentRecordingIds = new List<string> { origin.RecordingId },
            };
            tree.BranchPoints.Add(bpPre);
            origin.ChildBranchPointId = "bp_pre";

            var marker = BuildMarker(origin, rewindUT: 34.0);
            var result = RecordingTreeSplitter.SplitOriginAtRewindUT(marker, null);

            Assert.False(result.Skipped);
            Recording tip = FindCommitted(result.TipRecordingId);

            Assert.Equal("bp_pre", origin.ChildBranchPointId);
            Assert.Null(tip.ChildBranchPointId);
            // BP's ParentRecordingIds still references origin (HEAD).
            Assert.Contains(origin.RecordingId, bpPre.ParentRecordingIds);
        }

        [Fact]
        public void SplitOriginAtRewindUT_ChildBranchPointIdMovesPerRewindUTRule_AtOrAfterRewindMoves()
        {
            var origin = BuildRecording("rec_origin", 8.0, 53.0, midUT: 34.0,
                treeId: "tree_11b", terminal: TerminalState.Destroyed);
            var tree = InstallOriginInTree(origin, "tree_11b");

            var bpAt = new BranchPoint
            {
                Id = "bp_at",
                Type = BranchPointType.Breakup,
                UT = 34.0, // exactly at rewindUT
                ParentRecordingIds = new List<string> { origin.RecordingId },
            };
            tree.BranchPoints.Add(bpAt);
            origin.ChildBranchPointId = "bp_at";

            var marker = BuildMarker(origin, rewindUT: 34.0);
            var result = RecordingTreeSplitter.SplitOriginAtRewindUT(marker, null);

            Assert.False(result.Skipped);
            Recording tip = FindCommitted(result.TipRecordingId);

            Assert.Null(origin.ChildBranchPointId);
            Assert.Equal("bp_at", tip.ChildBranchPointId);
            // BP's ParentRecordingIds rewritten to TIP.
            Assert.Contains(tip.RecordingId, bpAt.ParentRecordingIds);
            Assert.DoesNotContain(origin.RecordingId, bpAt.ParentRecordingIds);
        }

        // =====================================================================
        // 12. Milestones retagged by UT
        // =====================================================================

        [Fact]
        public void SplitOriginAtRewindUT_MilestonesRetaggedByUT()
        {
            var origin = BuildRecording("rec_origin", 8.0, 53.0, midUT: 34.0,
                treeId: "tree_12", terminal: TerminalState.Destroyed);
            InstallOriginInTree(origin, "tree_12");

            var msPre1 = new Milestone
            {
                MilestoneId = "ms_pre1",
                StartUT = 0.0,
                EndUT = 9.0,
                RecordingId = origin.RecordingId,
                Committed = true,
                Events = new List<GameStateEvent>(),
            };
            var msPre2 = new Milestone
            {
                MilestoneId = "ms_pre2",
                StartUT = 9.0,
                EndUT = 22.0,
                RecordingId = origin.RecordingId,
                Committed = true,
                Events = new List<GameStateEvent>(),
            };
            var msPost = new Milestone
            {
                MilestoneId = "ms_post",
                StartUT = 40.0,
                EndUT = 52.0,
                RecordingId = origin.RecordingId,
                Committed = true,
                Events = new List<GameStateEvent>(),
            };
            MilestoneStore.AddMilestoneForTesting(msPre1);
            MilestoneStore.AddMilestoneForTesting(msPre2);
            MilestoneStore.AddMilestoneForTesting(msPost);

            bool timelineSignalFired = false;
            LedgerTimelineSignal.OnTimelineDataChanged = () => timelineSignalFired = true;

            try
            {
                var marker = BuildMarker(origin, rewindUT: 34.0);
                var result = RecordingTreeSplitter.SplitOriginAtRewindUT(marker, null);

                Assert.False(result.Skipped);
                Assert.Equal(1, result.MilestonesRetagged);
                Assert.Equal(origin.RecordingId, msPre1.RecordingId);
                Assert.Equal(origin.RecordingId, msPre2.RecordingId);
                Assert.Equal(result.TipRecordingId, msPost.RecordingId);

                Assert.True(timelineSignalFired,
                    "Expected LedgerTimelineSignal.OnTimelineDataChanged invocation after milestone retag");
            }
            finally
            {
                LedgerTimelineSignal.OnTimelineDataChanged = null;
            }
        }

        // =====================================================================
        // 13. RollBackInMemory direct invocation
        //
        // Production code does not expose a clean throw-injection seam mid-split
        // (the catch path in `SplitOriginAtRewindUT` invokes RollBackInMemory
        // and re-throws — exercised end-to-end by the in-game acceptance test
        // in Task A6). Per the task spec's fallback option, this test builds a
        // SplitSnapshot manually, exercises the production split until partial
        // state exists, then calls RollBackInMemory directly and asserts every
        // inverse mutation took effect.
        // =====================================================================

        [Fact]
        public void SplitOriginAtRewindUT_RollBackInMemory_DirectInvocation_RestoresAllMutations()
        {
            // Build a scenario with origin, a late BP, post-rewind debris, a
            // post-rewind ledger action, and a post-rewind milestone.
            var origin = BuildRecording("rec_origin", 8.0, 53.0, midUT: 34.0,
                treeId: "tree_13", terminal: TerminalState.Destroyed);
            origin.ChainId = "chain_X";
            origin.ChainIndex = 0;
            var tree = InstallOriginInTree(origin, "tree_13");

            var bpLate = new BranchPoint
            {
                Id = "bp_late",
                Type = BranchPointType.Breakup,
                UT = 40.0,
                ParentRecordingIds = new List<string> { origin.RecordingId },
            };
            tree.BranchPoints.Add(bpLate);

            var debrisPost = BuildDebrisRecording("d_post", origin.RecordingId,
                startUT: 40.0, endUT: 52.0, treeId: "tree_13");
            tree.AddOrReplaceRecording(debrisPost);
            RecordingStore.AddCommittedInternal(debrisPost);

            var action50 = new GameAction
            {
                UT = 50.0,
                Type = GameActionType.ReputationPenalty,
                RecordingId = origin.RecordingId,
                NominalPenalty = 10f,
            };
            Ledger.AddAction(action50);
            int ledgerVersionBefore = Ledger.StateVersion;

            var msPost = new Milestone
            {
                MilestoneId = "ms_post",
                StartUT = 40.0,
                EndUT = 52.0,
                RecordingId = origin.RecordingId,
                Committed = true,
                Events = new List<GameStateEvent>(),
            };
            MilestoneStore.AddMilestoneForTesting(msPost);

            // Snapshot the pre-call state we'll assert restoration against.
            string originChildBpBefore = origin.ChildBranchPointId; // null
            int originChainIndexBefore = origin.ChainIndex;
            string debrisParentBefore = debrisPost.ParentAnchorRecordingId;
            string actionTagBefore = action50.RecordingId;
            string msTagBefore = msPost.RecordingId;
            string markerTargetBefore = origin.RecordingId;
            int committedCountBefore = RecordingStore.CommittedRecordings.Count;
            int treeRecCountBefore = tree.Recordings.Count;

            // Run a real split end-to-end.
            var marker = BuildMarker(origin, rewindUT: 34.0);
            var result = RecordingTreeSplitter.SplitOriginAtRewindUT(marker, null);
            Assert.False(result.Skipped);
            string tipId = result.TipRecordingId;

            // Verify the post-split state is mutated as expected before rollback.
            Assert.Equal(tipId, marker.SupersedeTargetId);
            Assert.Equal(tipId, debrisPost.ParentAnchorRecordingId);
            Assert.Equal(tipId, action50.RecordingId);
            Assert.Equal(tipId, msPost.RecordingId);
            Assert.Contains(tipId, bpLate.ParentRecordingIds);
            Assert.True(RecordingStore.CommittedRecordings.Count > committedCountBefore);
            Assert.True(tree.Recordings.ContainsKey(tipId));

            // Manually build a snapshot mirroring the freshly-run split, then
            // call RollBackInMemory directly. The snapshot fields are exactly
            // what the production catch path would carry.
            var snapshot = new RecordingTreeSplitter.SplitSnapshot
            {
                TreeId = "tree_13",
                TipAdded = true,
                TipRecordingId = tipId,
                // OriginClone left null intentionally: we want to verify the
                // ledger-walk path independently. The reference-swap path is
                // separately covered by the partial-snapshot test below.
            };
            // Mirror the production ledger entries (reverse order on undo).
            // BP late reparent.
            int parentIdx = bpLate.ParentRecordingIds.IndexOf(tipId);
            Assert.True(parentIdx >= 0);
            snapshot.Ledger.Add(RecordingTreeSplitter.SplitMutationLedger.BpParent(
                bpLate, parentIdx, origin.RecordingId, tipId));
            // Debris reparent.
            snapshot.Ledger.Add(RecordingTreeSplitter.SplitMutationLedger.DebrisParent(
                debrisPost, origin.RecordingId, tipId));
            // Ledger action retag.
            snapshot.Ledger.Add(RecordingTreeSplitter.SplitMutationLedger.LedgerAction(
                action50, origin.RecordingId, tipId));
            // Milestone retag.
            snapshot.Ledger.Add(RecordingTreeSplitter.SplitMutationLedger.MilestoneRetag(
                msPost, origin.RecordingId, tipId));

            RecordingTreeSplitter.RollBackInMemory(null, snapshot);

            // Tip removed from committed list + tree dict.
            Assert.Null(FindCommitted(tipId));
            Assert.False(tree.Recordings.ContainsKey(tipId));
            // Ledger entries reversed.
            Assert.Equal(origin.RecordingId, debrisPost.ParentAnchorRecordingId);
            Assert.Equal(origin.RecordingId, action50.RecordingId);
            Assert.Equal(origin.RecordingId, msPost.RecordingId);
            Assert.Contains(origin.RecordingId, bpLate.ParentRecordingIds);
            Assert.DoesNotContain(tipId, bpLate.ParentRecordingIds);

            // RollBack log present.
            Assert.Contains(logLines, l =>
                l.Contains("[Splitter]")
                && l.Contains("RollBackInMemory: rolled back split")
                && l.Contains("tipsRemoved=1")
                && l.Contains("ledgerEntries=4"));
        }

        // -----------------------------------------------------------------
        // 13b. Production catch path, driven through a throwing seam
        // -----------------------------------------------------------------

        [Fact]
        public void SplitOriginAtRewindUT_MidSplitThrow_RollsBackRealSnapshot()
        {
            // Every other rollback cell hand-builds a SplitSnapshot, so the
            // production catch at SplitOriginAtRewindUT (rollback + re-throw) and
            // the snapshot the orchestrator itself populated are both unpinned:
            // a dropped ledger entry in RunPostSplitSteps leaves the suite green.
            // LedgerTimelineSignal.OnTimelineDataChanged is fired exactly once on
            // the forward path (step 9b, after the milestone retag), which makes
            // it a headless mid-split throw seam. A one-shot delegate is used so
            // rollback's own guarded invoke is clean.
            var origin = BuildRecording("rec_origin", 8.0, 53.0, midUT: 34.0,
                treeId: "tree_13b", terminal: TerminalState.Destroyed);
            origin.ChainId = "chain_T";
            origin.ChainIndex = 0;
            var tree = InstallOriginInTree(origin, "tree_13b");

            var debrisPost = BuildDebrisRecording("d_post", origin.RecordingId,
                startUT: 40.0, endUT: 52.0, treeId: "tree_13b");
            tree.AddOrReplaceRecording(debrisPost);
            RecordingStore.AddCommittedInternal(debrisPost);

            var action50 = new GameAction
            {
                UT = 50.0,
                Type = GameActionType.ReputationPenalty,
                RecordingId = origin.RecordingId,
                NominalPenalty = 10f,
            };
            Ledger.AddAction(action50);

            var msPost = new Milestone
            {
                MilestoneId = "ms_post",
                StartUT = 40.0,
                EndUT = 52.0,
                RecordingId = origin.RecordingId,
                Committed = true,
                Events = new List<GameStateEvent>(),
            };
            MilestoneStore.AddMilestoneForTesting(msPost);

            int committedCountBefore = RecordingStore.CommittedRecordings.Count;
            int treeRecCountBefore = tree.Recordings.Count;
            var marker = BuildMarker(origin, rewindUT: 34.0);
            string markerTargetBefore = marker.SupersedeTargetId;

            int invocations = 0;
            LedgerTimelineSignal.OnTimelineDataChanged = () =>
            {
                invocations++;
                if (invocations == 1)
                    throw new InvalidOperationException("injected mid-split failure");
            };

            try
            {
                var thrown = Assert.Throws<InvalidOperationException>(
                    () => RecordingTreeSplitter.SplitOriginAtRewindUT(marker, null));
                Assert.Equal("injected mid-split failure", thrown.Message);
            }
            finally
            {
                LedgerTimelineSignal.OnTimelineDataChanged = null;
            }

            // TIP removed from both the flat list and the tree dictionary.
            Assert.Equal(committedCountBefore, RecordingStore.CommittedRecordings.Count);
            Assert.Equal(treeRecCountBefore, tree.Recordings.Count);

            // Origin reference swapped back to the pre-split deep clone: not the
            // object the splitter trimmed, and still carrying the full span.
            Recording restoredOrigin = FindCommitted(origin.RecordingId);
            Assert.NotNull(restoredOrigin);
            Assert.NotSame(origin, restoredOrigin);
            Assert.Same(restoredOrigin, tree.Recordings[origin.RecordingId]);
            Assert.Equal(53.0, restoredOrigin.Points[restoredOrigin.Points.Count - 1].ut);

            // Every retag recorded in the REAL snapshot ledger is undone.
            Assert.Equal(origin.RecordingId, debrisPost.ParentAnchorRecordingId);
            Assert.Equal(origin.RecordingId, action50.RecordingId);
            Assert.Equal(origin.RecordingId, msPost.RecordingId);

            // The throw landed before step 2.10, so the marker was never retargeted.
            Assert.Equal(markerTargetBefore, marker.SupersedeTargetId);

            Assert.Contains(logLines, l => l.Contains("[Splitter]")
                && l.Contains("RollBackInMemory: rolled back split")
                && l.Contains("tipsRemoved=1"));
        }

        // -----------------------------------------------------------------
        // Reference-swap rollback (origin clone restoration)
        // -----------------------------------------------------------------

        [Fact]
        public void SplitOriginAtRewindUT_RollBackInMemory_SwapsOriginReferenceBack()
        {
            var origin = BuildRecording("rec_origin", 8.0, 53.0, midUT: 34.0,
                treeId: "tree_swap", terminal: TerminalState.Destroyed);
            origin.ChainId = "chain_S";
            origin.ChainIndex = 0;
            var tree = InstallOriginInTree(origin, "tree_swap");

            // Capture a clone of pre-split origin (this mirrors what the
            // production splitter does BEFORE calling SplitAtUT).
            Recording originClone = Recording.DeepClone(origin);
            int chainIndexBefore = origin.ChainIndex;

            // Now intentionally mutate origin's fields so we can prove the
            // reference swap restored the pre-mutation values.
            origin.ChainIndex = 7;
            origin.VesselName = "MUTATED";

            var snapshot = new RecordingTreeSplitter.SplitSnapshot
            {
                TreeId = "tree_swap",
                TipAdded = false,
                OriginClone = originClone,
            };
            // Capture the pre-call chainSiblings map so RollBack restores
            // ChainIndex from the snapshot map.
            snapshot.ChainSiblingsBefore[origin.RecordingId] = chainIndexBefore;

            RecordingTreeSplitter.RollBackInMemory(null, snapshot);

            // Lookup via CommittedRecordings: should now resolve to the clone.
            Recording resolved = FindCommitted(origin.RecordingId);
            Assert.NotNull(resolved);
            Assert.Same(originClone, resolved);
            // Tree dict also points at the clone.
            Assert.Same(originClone, tree.Recordings[origin.RecordingId]);
            // ChainIndex restored.
            Assert.Equal(chainIndexBefore, resolved.ChainIndex);
        }

        // =====================================================================
        // 14. End-to-end: split + supersede row + RunOptimizationPass
        //
        // Reviewer Pass 1 Finding 5: the splitter and the optimizer's CanAutoMerge
        // supersede-row guard are each unit-tested in isolation. This test wires
        // them together to lock in the system-level invariant: after the splitter
        // produces HEAD+TIP and AppendRelations writes a TIP→fork row, a later
        // RunOptimizationPass must NOT merge HEAD+TIP back together. Without the
        // CanAutoMerge guard, HEAD and TIP would qualify as merge candidates
        // (same env, adjacent chain, no ghosting-trigger events in this synthetic
        // fixture) and the optimizer would silently undo the split.
        // =====================================================================

        [Fact]
        public void SplitThenSupersedeRow_OptimizerPreservesHeadAndTip()
        {
            // Step 1: build origin (homogeneous Atmospheric env so post-split
            // halves would be auto-merge candidates without a guard).
            var origin = BuildRecording("rec_origin", startUT: 8.0, endUT: 53.0,
                midUT: 34.0, treeId: "tree_14",
                terminal: TerminalState.Destroyed);
            InstallOriginInTree(origin, "tree_14");

            // Step 2: split with a null scenario (matches happy-path setup).
            var marker = BuildMarker(origin, rewindUT: 34.0);
            var splitResult = RecordingTreeSplitter.SplitOriginAtRewindUT(marker, null);
            Assert.False(splitResult.Skipped);
            string tipId = splitResult.TipRecordingId;
            Recording head = FindCommitted("rec_origin");
            Recording tip = FindCommitted(tipId);
            Assert.NotNull(head);
            Assert.NotNull(tip);
            Assert.Equal(head.ChainId, tip.ChainId);
            Assert.Equal(0, head.ChainIndex);
            Assert.Equal(1, tip.ChainIndex);

            // Step 3: install a scenario carrying the production-shaped
            // supersede row that AppendRelations would have written
            // (TIP -> fork). CanAutoMerge reads ParsekScenario.Instance to
            // find this row, so a plain-CLR scenario installed via
            // SetInstanceForTesting is all the guard needs.
            var scenario = new ParsekScenario
            {
                RecordingSupersedes = new List<RecordingSupersedeRelation>
                {
                    new RecordingSupersedeRelation
                    {
                        RelationId = "rsr_test_14",
                        OldRecordingId = tipId,
                        NewRecordingId = "rec_fork",
                        UT = 34.0,
                        CreatedRealTime = "2026-05-16T00:00:00Z",
                    },
                },
            };
            ParsekScenario.SetInstanceForTesting(scenario);

            // Step 4: run the optimizer. With the guard in place, HEAD+TIP
            // must NOT be merged. (Without the guard, FindMergeCandidates
            // would return (head, tip) and MergeInto would collapse them
            // into a single recording.)
            int committedCountBefore = RecordingStore.CommittedRecordings.Count;
            CommittedListOptimizer.RunOptimizationPass();

            // Step 5: assert HEAD+TIP both survived intact.
            Assert.Equal(committedCountBefore, RecordingStore.CommittedRecordings.Count);
            Recording headAfter = FindCommitted("rec_origin");
            Recording tipAfter = FindCommitted(tipId);
            Assert.NotNull(headAfter);
            Assert.NotNull(tipAfter);
            Assert.Equal(8.0, headAfter.StartUT);
            Assert.Equal(34.0, headAfter.EndUT);
            Assert.Equal(34.0, tipAfter.StartUT);
            Assert.Equal(53.0, tipAfter.EndUT);
            Assert.Equal(headAfter.ChainId, tipAfter.ChainId);
            Assert.Equal(0, headAfter.ChainIndex);
            Assert.Equal(1, tipAfter.ChainIndex);

            // Supersede row untouched.
            Assert.Single(scenario.RecordingSupersedes);
            Assert.Equal(tipId, scenario.RecordingSupersedes[0].OldRecordingId);
            Assert.Equal("rec_fork", scenario.RecordingSupersedes[0].NewRecordingId);

            // Guard's Verbose log fired naming the rejected pair.
            Assert.Contains(logLines, l =>
                l.Contains("[Optimizer]")
                && l.Contains("CanAutoMerge: rejecting merge")
                && l.Contains("rec_origin")
                && l.Contains(tipId));
        }

        // =====================================================================
        // 15. RollBackInMemory restores marker.SupersedeTargetId
        //
        // Pass 2 review Opus-H3 / User-M1: the orchestrator's step 2.10
        // mutates marker.SupersedeTargetId from its pre-call value to TIP's
        // id. Without snapshot capture, an exception in steps 2.11-2.13 (or
        // any future tail step) would leave the marker pointing at TIP's
        // about-to-be-removed id after rollback. The snapshot now carries the
        // pre-mutation value + the marker reference; rollback restores both.
        // =====================================================================

        [Fact]
        public void SplitOriginAtRewindUT_RollBackInMemory_RestoresMarkerSupersedeTargetId()
        {
            var origin = BuildRecording("rec_origin", 8.0, 53.0, midUT: 34.0,
                treeId: "tree_15", terminal: TerminalState.Destroyed);
            origin.ChainId = "chain_M";
            origin.ChainIndex = 0;
            InstallOriginInTree(origin, "tree_15");

            var marker = BuildMarker(origin, rewindUT: 34.0);
            // Initial SupersedeTargetId — typically the origin's id before the
            // splitter runs; could also be null on a marker that hasn't been
            // routed yet. We pick origin.RecordingId so the post-rollback value
            // is observably distinct from "null".
            marker.SupersedeTargetId = origin.RecordingId;
            string preMutationSupersedeTargetId = marker.SupersedeTargetId;

            // Synthesize a snapshot mirroring a partially-completed split:
            // step 2.10 ran (PreSplitSupersedeTargetId captured, marker
            // mutated to TIP); steps 2.11-2.13 threw before they could be
            // recorded into the ledger.
            string tipId = "tip_synth_" + Guid.NewGuid().ToString("N");
            marker.SupersedeTargetId = tipId;

            // Add a synthetic TIP into the store + tree dict so rollback's
            // step-1 removal has something to remove.
            var tip = new Recording
            {
                RecordingId = tipId,
                TreeId = "tree_15",
                ChainId = origin.ChainId,
                ChainBranch = origin.ChainBranch,
                ChainIndex = 1,
                MergeState = MergeState.Immutable,
            };
            RecordingStore.AddCommittedInternal(tip);
            var tree = RecordingStore.CommittedTrees[0];
            tree.AddOrReplaceRecording(tip);

            var snapshot = new RecordingTreeSplitter.SplitSnapshot
            {
                TreeId = "tree_15",
                TipAdded = true,
                TipRecordingId = tipId,
                MarkerForRollback = marker,
                PreSplitSupersedeTargetId = preMutationSupersedeTargetId,
                SupersedeTargetIdCaptured = true,
            };

            RecordingTreeSplitter.RollBackInMemory(null, snapshot);

            // Marker's SupersedeTargetId restored to pre-mutation value.
            Assert.Equal(preMutationSupersedeTargetId, marker.SupersedeTargetId);
            // TIP gone from store + tree.
            Assert.Null(FindCommitted(tipId));
            Assert.False(tree.Recordings.ContainsKey(tipId));
            // Rollback log surfaces the marker restoration.
            Assert.Contains(logLines, l =>
                l.Contains("[Splitter]")
                && l.Contains("RollBackInMemory")
                && l.Contains("markerRestored=true")
                && l.Contains($"markerRestoredTo={preMutationSupersedeTargetId}"));
        }

        // =====================================================================
        // 16. Idempotency probe — false-positive guard (Pass 3 Test gap 1)
        //
        // The idempotency probe at TryFindExistingTip requires all three of
        // (ChainId match, ChainIndex+1, |StartUT - rewindUT| < eps). Without
        // the third predicate, an env-class chain sibling already sitting at
        // ChainIndex+1 (e.g. from a prior optimizer split at an environment
        // boundary) would be mistaken for an "already-split TIP" — the
        // splitter would skip the fresh split and return result.TipRecordingId
        // pointing at the env-class sibling instead. This test pins the
        // false-positive guard: a chain sibling at ChainIndex+1 whose
        // StartUT is at the env-transition UT (not the rewind UT) must NOT
        // prevent the splitter from running.
        // =====================================================================

        [Fact]
        public void SplitOriginAtRewindUT_EnvClassSiblingAtChainIndexPlusOne_DoesNotFalsePositiveIntoIdempotentReentry()
        {
            // Origin covers [8..40] on chain "chain_idem", ChainIndex=0. An
            // env-class sibling covers [40..60] on the same chain at
            // ChainIndex=1 — like an Atmospheric→ExoBallistic optimizer split.
            // The env-class sibling's StartUT (40) is NOT at the rewind UT
            // (34), so the idempotency probe's third predicate must reject it
            // and the splitter must proceed with a fresh split that produces
            // a brand-new TIP at [34..40].
            // midUT must equal rewindUT so SplitAtSection's interpolation
            // branch (Unity-runtime-only Slerp) is bypassed under xUnit.
            var origin = BuildRecording("rec_origin_idem", 8.0, 40.0, midUT: 34.0,
                treeId: "tree_idem", terminal: null);
            origin.ChainId = "chain_idem";
            origin.ChainIndex = 0;
            var tree = InstallOriginInTree(origin, "tree_idem");

            var envClassSibling = BuildRecording("rec_envclass_sibling",
                40.0, 60.0, midUT: 50.0,
                treeId: "tree_idem", terminal: TerminalState.Destroyed);
            envClassSibling.ChainId = "chain_idem";
            envClassSibling.ChainIndex = 1;
            tree.AddOrReplaceRecording(envClassSibling);
            RecordingStore.AddCommittedInternal(envClassSibling);

            var marker = BuildMarker(origin, rewindUT: 34.0);

            var result = RecordingTreeSplitter.SplitOriginAtRewindUT(marker, null);

            // Splitter ran a fresh split — did NOT fall into the idempotent
            // re-entry path.
            Assert.False(result.Skipped);
            Assert.NotNull(result.TipRecordingId);
            Assert.NotEqual("rec_envclass_sibling", result.TipRecordingId);
            Assert.DoesNotContain(logLines, l =>
                l.Contains("[Splitter]") && l.Contains("idempotent re-entry"));

            // New TIP exists at the rewind UT, distinct from the env-class
            // sibling.
            Recording newTip = FindCommitted(result.TipRecordingId);
            Assert.NotNull(newTip);
            Assert.Equal(34.0, newTip.StartUT);
            Assert.Equal(40.0, newTip.EndUT);

            // Env-class sibling still exists and was reindexed to the new
            // ChainIndex (push by one because TIP took its old slot).
            Recording siblingAfter = FindCommitted("rec_envclass_sibling");
            Assert.NotNull(siblingAfter);
            Assert.Equal(2, siblingAfter.ChainIndex);
        }

        // Mirror direction of the cell above, on the OTHER side of the idempotency
        // probe. Here the closure root itself looks like a TIP (ChainIndex 1, StartUT at
        // the rewind UT), so the probe passes and TryFindChainPredecessor -- which
        // matches purely on (ChainId, ChainBranch, ChainIndex-1) -- hands back an
        // env-class sibling at slot 0 that ends at 30, NOT at the rewind UT. The Pass-5
        // M5 EndUT check is what refuses to treat that sibling as HEAD; without it the
        // splitter replays RunPostSplitSteps against the wrong origin.
        [Fact]
        public void SplitOriginAtRewindUT_ChainPredecessorEndUTMismatch_AbortsIdempotentReentry()
        {
            // Closure root [34..40]: StartUT == rewindUT and ChainIndex 1, so it reads
            // as an already-mutated TIP. It does NOT span the rewind UT, so once the
            // re-entry aborts the strict-span check refuses the fresh split too.
            var origin = BuildRecording("rec_tip_lookalike", 34.0, 40.0, midUT: 37.0,
                treeId: "tree_pred_mismatch", terminal: null);
            origin.ChainId = "chain_pred_mismatch";
            origin.ChainIndex = 1;
            var tree = InstallOriginInTree(origin, "tree_pred_mismatch");

            // Slot 0 on the same chain, but its EndUT (30) is an env-transition UT, not
            // the rewind UT -- exactly the env-class sibling the guard is aimed at.
            var predecessor = BuildRecording("rec_envclass_predecessor", 8.0, 30.0,
                midUT: 20.0, treeId: "tree_pred_mismatch", terminal: null);
            predecessor.ChainId = "chain_pred_mismatch";
            predecessor.ChainIndex = 0;
            tree.AddOrReplaceRecording(predecessor);
            RecordingStore.AddCommittedInternal(predecessor);

            var marker = BuildMarker(origin, rewindUT: 34.0);

            var result = RecordingTreeSplitter.SplitOriginAtRewindUT(marker, null);

            Assert.Contains(logLines, l =>
                l.Contains("[Splitter]")
                && l.Contains("idempotent re-entry aborted")
                && l.Contains("rec_envclass_predecessor"));
            Assert.DoesNotContain(logLines, l =>
                l.Contains("[Splitter]")
                && l.Contains("idempotent re-entry — closure root"));
            // The abort falls through to the strict-span check, which refuses.
            Assert.True(result.Skipped);
            Assert.Equal("OriginDoesNotSpanRewindUT", result.SkipReason);
            Assert.Null(result.TipRecordingId);
            // No post-split replay ran against the wrong origin: the predecessor keeps
            // its own bounds and slot, and no third recording was created.
            Recording predecessorAfter = FindCommitted("rec_envclass_predecessor");
            Assert.NotNull(predecessorAfter);
            Assert.Equal(30.0, predecessorAfter.EndUT);
            Assert.Equal(0, predecessorAfter.ChainIndex);
            Assert.Equal(2, RecordingStore.CommittedRecordings.Count);
        }

        // =====================================================================
        // 17. Env-homogeneous-origin defensive log (Pass 6 review L4)
        //
        // Pass 5 added a defensive log at the top of SplitOriginAtRewindUT
        // that walks origin.TrackSections counting distinct env-class runs
        // and surfaces a Warn if > 1. The warning fires only when the
        // upstream optimizer-ordering invariant is violated (a third
        // RunMerge entry point skipping RunOptimizationPass), which today's
        // production call graph never does. Pass 6 review L4: with no test
        // exercising the violation path, a future refactor that breaks the
        // Warn formatting / condition wouldn't be caught. Fixture: build
        // origin with three distinct env-class TrackSections (Atmospheric →
        // ExoBallistic → Atmospheric — the "atmospheric grazing trajectory"
        // shape the optimizer would normally collapse / split before merge).
        // Invoke the splitter directly. Assert the Warn fires AND the split
        // still produces correct HEAD/TIP at the rewind UT — the defense
        // is "log-and-proceed," not "abort."
        // =====================================================================

        [Fact]
        public void SplitOriginAtRewindUT_OriginWithMultipleEnvClasses_LogsWarnAndProceeds()
        {
            // Build origin with three distinct env-class TrackSection runs:
            // Atmospheric [8..15], ExoBallistic [15..30], Atmospheric [30..40].
            // Total: 3 distinct env-class transitions across 3 sections —
            // the kind of recording the optimizer should env-split before
            // merge time but hasn't.
            var origin = new Recording
            {
                RecordingId = "rec_origin_multienv",
                VesselName = "rec_origin_multienv",
                TreeId = "tree_multienv",
                MergeState = MergeState.Immutable,
                TerminalStateValue = TerminalState.Destroyed,
            };
            origin.Points.Add(PointAt(8.0));
            origin.Points.Add(PointAt(15.0));
            origin.Points.Add(PointAt(25.0)); // == rewindUT, bypasses Slerp
            origin.Points.Add(PointAt(30.0));
            origin.Points.Add(PointAt(40.0));
            origin.TrackSections.Add(new TrackSection
            {
                environment = SegmentEnvironment.Atmospheric,
                referenceFrame = ReferenceFrame.Absolute,
                startUT = 8.0,
                endUT = 15.0,
                sampleRateHz = 1f,
                minAltitude = float.NaN,
                maxAltitude = float.NaN,
                frames = new List<TrajectoryPoint>
                {
                    PointAt(8.0), PointAt(15.0),
                },
            });
            origin.TrackSections.Add(new TrackSection
            {
                environment = SegmentEnvironment.ExoBallistic,
                referenceFrame = ReferenceFrame.Absolute,
                startUT = 15.0,
                endUT = 30.0,
                sampleRateHz = 1f,
                minAltitude = float.NaN,
                maxAltitude = float.NaN,
                frames = new List<TrajectoryPoint>
                {
                    PointAt(15.0), PointAt(25.0), PointAt(30.0),
                },
            });
            origin.TrackSections.Add(new TrackSection
            {
                environment = SegmentEnvironment.Atmospheric,
                referenceFrame = ReferenceFrame.Absolute,
                startUT = 30.0,
                endUT = 40.0,
                sampleRateHz = 1f,
                minAltitude = float.NaN,
                maxAltitude = float.NaN,
                frames = new List<TrajectoryPoint>
                {
                    PointAt(30.0), PointAt(40.0),
                },
            });
            InstallOriginInTree(origin, "tree_multienv");

            var marker = BuildMarker(origin, rewindUT: 25.0);

            var result = RecordingTreeSplitter.SplitOriginAtRewindUT(marker, null);

            // Split must NOT be aborted by the env invariant violation — the
            // defense is log-and-proceed. HEAD/TIP at rewindUT=25 produced
            // correctly.
            Assert.False(result.Skipped);
            Assert.NotNull(result.TipRecordingId);
            Recording head = FindCommitted("rec_origin_multienv");
            Recording tip = FindCommitted(result.TipRecordingId);
            Assert.NotNull(head);
            Assert.NotNull(tip);
            Assert.Equal(8.0, head.StartUT);
            Assert.Equal(25.0, head.EndUT);
            Assert.Equal(25.0, tip.StartUT);
            Assert.Equal(40.0, tip.EndUT);

            // The defensive Warn fired with the env-class count.
            Assert.Contains(logLines, l =>
                l.Contains("[Splitter]")
                && l.Contains("[WARN]")
                && l.Contains("env-homogeneous-origin invariant violated")
                && l.Contains("rec_origin_multienv")
                && l.Contains("3 distinct env-class runs"));
        }

        [Fact]
        public void SplitOriginAtRewindUT_OriginWithSingleEnvClass_DoesNotLogWarn()
        {
            // Control test: a normal env-homogeneous origin (one Atmospheric
            // section spanning the rewind UT) must NOT trigger the
            // defensive Warn. Production Re-Flys all land here.
            var origin = BuildRecording("rec_origin_singleenv", 8.0, 40.0,
                midUT: 25.0, treeId: "tree_singleenv",
                terminal: TerminalState.Destroyed);
            InstallOriginInTree(origin, "tree_singleenv");

            var marker = BuildMarker(origin, rewindUT: 25.0);

            var result = RecordingTreeSplitter.SplitOriginAtRewindUT(marker, null);

            Assert.False(result.Skipped);
            Assert.DoesNotContain(logLines, l =>
                l.Contains("[Splitter]")
                && l.Contains("env-homogeneous-origin invariant violated"));
        }

        [Fact]
        public void SplitOriginAtRewindUT_RollBackInMemory_MarkerUntouchedIfSupersedeTargetIdNotCaptured()
        {
            // Rollback path before step 2.10 ran: SupersedeTargetIdCaptured is
            // false (default), so rollback must NOT touch marker.SupersedeTargetId.
            var origin = BuildRecording("rec_origin", 8.0, 53.0, midUT: 34.0,
                treeId: "tree_15b", terminal: TerminalState.Destroyed);
            InstallOriginInTree(origin, "tree_15b");

            var marker = BuildMarker(origin, rewindUT: 34.0);
            marker.SupersedeTargetId = "external_value_unchanged_by_rollback";

            var snapshot = new RecordingTreeSplitter.SplitSnapshot
            {
                TreeId = "tree_15b",
                TipAdded = false,
                MarkerForRollback = null,
                SupersedeTargetIdCaptured = false,
            };

            RecordingTreeSplitter.RollBackInMemory(null, snapshot);

            Assert.Equal("external_value_unchanged_by_rollback", marker.SupersedeTargetId);
            Assert.Contains(logLines, l =>
                l.Contains("[Splitter]")
                && l.Contains("RollBackInMemory")
                && l.Contains("markerRestored=false"));
        }
    }
}
