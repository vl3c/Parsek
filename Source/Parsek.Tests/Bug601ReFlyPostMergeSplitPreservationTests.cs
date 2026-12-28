using System;
using System.Collections.Generic;
using Xunit;

namespace Parsek.Tests
{
    /// <summary>
    /// Bug #601: Re-Fly load preserves post-RP merge tree mutations.
    ///
    /// <para>
    /// The Rewind Point's frozen <c>.sfs</c> snapshots the recording tree at the
    /// moment the RP was authored. If <c>RecordingOptimizer.SplitAtSection</c>
    /// (or any other tree-shape mutation) ran AFTER RP creation but BEFORE the
    /// player invoked Re-Fly, the in-memory <c>RecordingStore.CommittedTrees</c>
    /// has post-mutation recording IDs (and updated BranchPoint parent refs)
    /// that the loaded RP <c>.sfs</c> does NOT know about. Without the splice
    /// helper, those orphaned-but-on-disk recordings vanish from the active
    /// tree on Re-Fly load.
    /// </para>
    ///
    /// <para>
    /// Pins the contract that
    /// <see cref="ParsekScenario.SpliceMissingCommittedRecordingsIntoLoadedTree"/>
    /// (called inside <c>TryRestoreActiveTreeNode</c> right before
    /// <c>RemoveCommittedTreeById</c>) deep-clones the missing recordings AND
    /// any committed-tree-only / parent-id-mutated BranchPoints into the loaded
    /// tree, marks them <c>FilesDirty</c>, and emits a structured
    /// <c>[Scenario][INFO]</c> log line reporting the splice counts.
    /// </para>
    /// </summary>
    [Collection("Sequential")]
    public class Bug601ReFlyPostMergeSplitPreservationTests : IDisposable
    {
        private readonly List<string> logLines = new List<string>();

        public Bug601ReFlyPostMergeSplitPreservationTests()
        {
            RecordingStore.ResetForTesting();
            MilestoneStore.ResetForTesting();
            ParsekLog.ResetTestOverrides();
            RecordingStore.SuppressLogging = false;
            ParsekLog.SuppressLogging = false;
            ParsekLog.VerboseOverrideForTesting = true;
            ParsekLog.TestSinkForTesting = line => logLines.Add(line);
            GameStateStore.SuppressLogging = true;
        }

        public void Dispose()
        {
            ParsekLog.ResetTestOverrides();
            ParsekLog.SuppressLogging = true;
            RecordingStore.SuppressLogging = true;
            RecordingStore.ResetForTesting();
            MilestoneStore.ResetForTesting();
        }

        // ============================================================
        // The user's playtest case — RP frozen pre-merge, merge ran
        // SplitAtSection, Re-Fly invoked. The committed tree has the
        // post-split halves; the loaded tree doesn't. The splice must
        // pull them in so the live tree shape survives the load.
        // ============================================================

        [Fact]
        public void Splice_TreeWithMissingPostSplitRecordings_PullsThemFromCommitted()
        {
            // Committed tree (in-memory): the post-merge state — capsule
            // recording was split into atmo (rec_capsule_atmo) + exo
            // (rec_capsule_exo); booster recording was split into atmo
            // (rec_booster_atmo) + exo (rec_booster_exo).
            var committed = MakeBaseTree("tree_kerbalx");
            AddRecording(committed, "rec_capsule_atmo", "Kerbal X", utStart: 6, utEnd: 222, points: 229);
            AddRecording(committed, "rec_capsule_exo", "Kerbal X", utStart: 222, utEnd: 4618, points: 52);
            AddRecording(committed, "rec_booster_atmo", "Kerbal X Probe", utStart: 159, utEnd: 222, points: 21);
            AddRecording(committed, "rec_booster_exo", "Kerbal X Probe", utStart: 219, utEnd: 235, points: 6);
            committed.ActiveRecordingId = "rec_capsule_atmo";
            // BranchPoint linking the booster split chain: parent points
            // at the post-split exo half (the merge updated this from
            // rec_booster_atmo -> rec_booster_exo). The loaded tree's
            // BP version still references rec_booster_atmo.
            committed.BranchPoints.Add(new BranchPoint
            {
                Id = "bp_booster_split",
                UT = 222.0,
                Type = BranchPointType.Undock,
                ParentRecordingIds = new List<string> { "rec_booster_exo" },
                ChildRecordingIds = new List<string> { "rec_capsule_exo" },
            });
            RecordingStore.AddCommittedTreeForTesting(committed);

            // Loaded tree (from the frozen RP .sfs): the pre-merge
            // shape — capsule recording was a single rec, booster was
            // a single rec, and the BP parent points at the original
            // un-split id.
            var loaded = MakeBaseTree("tree_kerbalx");
            AddRecording(loaded, "rec_capsule_atmo", "Kerbal X", utStart: 6, utEnd: 4618, points: 281);
            AddRecording(loaded, "rec_booster_atmo", "Kerbal X Probe", utStart: 159, utEnd: 235, points: 27);
            loaded.ActiveRecordingId = "rec_capsule_atmo";
            loaded.BranchPoints.Add(new BranchPoint
            {
                Id = "bp_booster_split",
                UT = 222.0,
                Type = BranchPointType.Undock,
                ParentRecordingIds = new List<string> { "rec_booster_atmo" },
                ChildRecordingIds = new List<string> { "rec_capsule_atmo" },
            });

            int spliced = ParsekScenario.SpliceMissingCommittedRecordingsIntoLoadedTree(loaded);

            Assert.Equal(2, spliced);
            Assert.Equal(4, loaded.Recordings.Count);
            Assert.True(loaded.Recordings.ContainsKey("rec_capsule_exo"));
            Assert.True(loaded.Recordings.ContainsKey("rec_booster_exo"));

            // Spliced recordings must be deep clones, not aliased — mutating
            // the committed copy must not affect the loaded one (and vice
            // versa). This protects against the pending-tree path racing
            // with the splice on a future scene change.
            var splicedCapsuleExo = loaded.Recordings["rec_capsule_exo"];
            Assert.NotSame(committed.Recordings["rec_capsule_exo"], splicedCapsuleExo);

            // The committed copies are saved and clean, so the clones carry the
            // epoch of the files on disk and need no write: a write would move
            // the epoch and stop a supply route made from them. (A copy that is
            // not on disk is marked dirty:
            // ParsekScenarioSpliceMissingPhaseTests.)
            Assert.False(splicedCapsuleExo.FilesDirty);
            Assert.False(loaded.Recordings["rec_booster_exo"].FilesDirty);
            Assert.Equal(
                committed.Recordings["rec_capsule_exo"].SidecarEpoch,
                splicedCapsuleExo.SidecarEpoch);

            // BranchPoint parent ids must follow the post-merge truth.
            BranchPoint bp = loaded.BranchPoints.Find(b => b.Id == "bp_booster_split");
            Assert.NotNull(bp);
            Assert.Single(bp.ParentRecordingIds);
            Assert.Equal("rec_booster_exo", bp.ParentRecordingIds[0]);
        }

        [Fact]
        public void Splice_TreeAlreadyMatches_NoSplice_LogsAlreadyInSync()
        {
            // Sanity case: RP was created post-merge so the loaded tree
            // already matches the committed tree. The helper must be a
            // pure no-op and emit the "already in sync" verbose line.
            var committed = MakeBaseTree("tree_already_synced");
            AddRecording(committed, "rec_a", "Vessel A", utStart: 10, utEnd: 100, points: 50);
            AddRecording(committed, "rec_b", "Vessel A", utStart: 100, utEnd: 200, points: 50);
            committed.ActiveRecordingId = "rec_a";
            RecordingStore.AddCommittedTreeForTesting(committed);

            var loaded = MakeBaseTree("tree_already_synced");
            AddRecording(loaded, "rec_a", "Vessel A", utStart: 10, utEnd: 100, points: 50);
            AddRecording(loaded, "rec_b", "Vessel A", utStart: 100, utEnd: 200, points: 50);
            loaded.ActiveRecordingId = "rec_a";

            int spliced = ParsekScenario.SpliceMissingCommittedRecordingsIntoLoadedTree(loaded);

            Assert.Equal(0, spliced);
            Assert.Equal(2, loaded.Recordings.Count);
            // The "already in sync" decision is auditable.
            Assert.Contains(logLines, l =>
                l.Contains("[Scenario]")
                && l.Contains("SpliceMissingCommittedRecordings")
                && l.Contains("already in sync"));
            // Critically NO recording should have been marked dirty by the
            // no-op pass (the existing FilesDirty=false on the loaded
            // recordings is preserved).
            Assert.False(loaded.Recordings["rec_a"].FilesDirty);
            Assert.False(loaded.Recordings["rec_b"].FilesDirty);
        }

        [Fact]
        public void Splice_NoCommittedTreeForId_GracefulNoOp()
        {
            // Edge case: the loaded tree has no in-memory committed
            // counterpart (e.g. mod just installed, or the RP belongs to
            // a tree that was discarded mid-session and only the .sfs
            // survives). The helper must return 0 without throwing.
            var loaded = MakeBaseTree("tree_no_committed");
            AddRecording(loaded, "rec_solo", "Solo Vessel", utStart: 0, utEnd: 50, points: 25);
            loaded.ActiveRecordingId = "rec_solo";

            int spliced = ParsekScenario.SpliceMissingCommittedRecordingsIntoLoadedTree(loaded);

            Assert.Equal(0, spliced);
            Assert.Single(loaded.Recordings);
            Assert.Contains(logLines, l =>
                l.Contains("[Scenario]")
                && l.Contains("SpliceMissingCommittedRecordings")
                && l.Contains("no in-memory")
                && l.Contains("committed counterpart"));
        }

        [Fact]
        public void Splice_BranchPointOnlyInCommitted_ClonedIntoLoaded()
        {
            // After RP creation the merge added a brand-new BranchPoint
            // (e.g. a Breakup BP for a debris event recorded post-RP).
            // The loaded tree doesn't know about it; the splice must
            // copy it in so the live tree's chain linkage survives.
            var committed = MakeBaseTree("tree_new_bp");
            AddRecording(committed, "rec_root", "Root", utStart: 0, utEnd: 200, points: 100);
            committed.ActiveRecordingId = "rec_root";
            committed.BranchPoints.Add(new BranchPoint
            {
                Id = "bp_post_rp_breakup",
                UT = 150.0,
                Type = BranchPointType.Breakup,
                BreakupCause = "STRUCTURAL_FAILURE",
                ParentRecordingIds = new List<string> { "rec_root" },
                ChildRecordingIds = new List<string> { "rec_root" },
                DebrisCount = 4,
            });
            RecordingStore.AddCommittedTreeForTesting(committed);

            var loaded = MakeBaseTree("tree_new_bp");
            AddRecording(loaded, "rec_root", "Root", utStart: 0, utEnd: 200, points: 100);
            loaded.ActiveRecordingId = "rec_root";
            // Loaded tree has NO BranchPoints (RP was authored before the
            // breakup happened).

            int spliced = ParsekScenario.SpliceMissingCommittedRecordingsIntoLoadedTree(loaded);

            Assert.Equal(0, spliced);
            Assert.Single(loaded.BranchPoints);
            BranchPoint clonedBp = loaded.BranchPoints[0];
            Assert.Equal("bp_post_rp_breakup", clonedBp.Id);
            Assert.Equal(BranchPointType.Breakup, clonedBp.Type);
            Assert.Equal("STRUCTURAL_FAILURE", clonedBp.BreakupCause);
            Assert.Equal(4, clonedBp.DebrisCount);
            // Deep-cloned: mutating the committed BP must not affect the
            // loaded one. The BranchPoint's ParentRecordingIds list is the
            // most-mutated field, so check that one explicitly.
            Assert.NotSame(committed.BranchPoints[0].ParentRecordingIds, clonedBp.ParentRecordingIds);
        }

        [Fact]
        public void Splice_StructuredLogShape_MatchesContract()
        {
            // Pin the structured INFO log line shape so observability
            // tooling and post-playtest log scans can parse it. The line
            // shipped in PR #602 is:
            // "SpliceMissingCommittedRecordings: tree '<name>' (id=<id>) "
            // "loadedBefore=<n> committed=<n> after=<n> "
            // "splicedRecordings=<n> "
            // "refreshedRecordings=<n> (full=<n> recorderStatePreserved=<n>) "
            // "splicedBranchPoints=<n> updatedBranchPoints=<n> "
            // "source=committed-tree-in-memory"
            // PR #575 P1 review follow-up: `refreshedRecordings` is the
            // count of same-ID recordings whose structural fields were
            // refreshed from the committed tree (the post-merge truth)
            // because SplitAtSection mutated them in place after the RP
            // .sfs was authored. The (full=N1 recorderStatePreserved=N2)
            // split was added when the second P1 follow-up dropped the
            // active-id skip and now refreshes the active recording too,
            // preserving its [NonSerialized] recorder-owned flags.
            // In this scenario rec_a's loaded copy (UT 0-200, 100 pts)
            // diverges from the committed truncated first half (UT 0-100,
            // 50 pts), so it gets refreshed in full mode (no active id).
            var committed = MakeBaseTree("tree_log_shape");
            AddRecording(committed, "rec_a", "A", utStart: 0, utEnd: 100, points: 50);
            AddRecording(committed, "rec_b", "A", utStart: 100, utEnd: 200, points: 50);
            committed.ActiveRecordingId = "rec_a";
            RecordingStore.AddCommittedTreeForTesting(committed);

            var loaded = MakeBaseTree("tree_log_shape");
            AddRecording(loaded, "rec_a", "A", utStart: 0, utEnd: 200, points: 100);
            // No active id passed → refresh runs in full mode.
            loaded.ActiveRecordingId = null;

            ParsekScenario.SpliceMissingCommittedRecordingsIntoLoadedTree(loaded);

            string entry = logLines.Find(l =>
                l.Contains("[Scenario]")
                && l.Contains("[INFO]")
                && l.Contains("SpliceMissingCommittedRecordings"));
            Assert.NotNull(entry);
            Assert.Contains("loadedBefore=1", entry);
            Assert.Contains("committed=2", entry);
            Assert.Contains("after=2", entry);
            Assert.Contains("splicedRecordings=1", entry);
            Assert.Contains("refreshedRecordings=1", entry);
            Assert.Contains("(full=1 recorderStatePreserved=0)", entry);
            Assert.Contains("source=committed-tree-in-memory", entry);
        }

        // ============================================================
        // PR #575 P1 review follow-up — same-ID recording refresh.
        //
        // The reviewer pointed out that SplitAtSection mutates the
        // *original* recording in place (truncates trajectory, moves
        // terminal payload to the new second half, reassigns
        // ChildBranchPointId to the second half) before adding the
        // second half to the tree. The previous splice loop skipped
        // any committed-tree recording whose id matched a loaded-tree
        // recording — so a restored pre-split tree kept the stale
        // pre-split first half AND its old child-link, while the BP
        // loop already overwrote the parent BP's ParentRecordingIds
        // to name the new second half. That left the tree internally
        // inconsistent (the old first half claimed to parent the BP
        // via ChildBranchPointId, but the BP's ParentRecordingIds
        // listed the new second half).
        //
        // The first follow-up landed the same-ID refresh BUT skipped
        // the active recording — which was the one most likely to be
        // the stale post-split first half (the post-split atmo half
        // keeps the pre-split id). The reviewer rejected the skip:
        // production calls the helper with `tree.ActiveRecordingId`,
        // so the active path was never refreshed in real Re-Fly.
        //
        // Second follow-up (this test set): the helper now refreshes
        // the active recording too, but in recorder-state-preserving
        // mode that keeps the [NonSerialized] mitigation flags
        // (FilesDirty, SidecarLoadFailed, SidecarLoadFailureReason,
        // Pre-ReFly anchor snapshots) that
        // load-time code paths may have set on the loaded copy. The
        // load-order analysis: at splice time the recorder has not
        // yet rebound to the active recording (rebind fires on the
        // deferred onFlightReady callback), so there is no in-flight
        // payload state to lose.
        // ============================================================

        [Fact]
        public void Splice_ActiveStaleFirstHalfAfterSplit_RefreshesAndPreservesRecorderOwnedState()
        {
            // The realistic playtest shape from the original bug #601
            // report: rec_R is the active recording at the moment Re-Fly
            // loads. The committed tree has the post-split truncated
            // first half (UT 0-100, 50 pts) AND the new second half
            // rec_R_exo (UT 100-200, 50 pts) because the merge ran
            // after the RP was authored. The loaded RP .sfs only knows
            // the pre-split full recording (UT 0-200, 100 pts).
            //
            // Production path: TryRestoreActiveTreeNode forwards
            // tree.ActiveRecordingId into the helper, so rec_R gets the
            // recorder-state-preserving refresh. After splice the active
            // recording's structural fields must match the committed
            // truncated first half AND the recorder-owned flags
            // (pre-set on the loaded copy by load-time mitigation paths)
            // must survive.
            var committed = MakeBaseTree("tree_active_refresh");
            AddRecording(committed, "rec_R", "Vessel R", utStart: 0, utEnd: 100, points: 50);
            AddRecording(committed, "rec_R_exo", "Vessel R", utStart: 100, utEnd: 200, points: 50);
            committed.Recordings["rec_R"].ChildBranchPointId = "bp_split_new";
            committed.Recordings["rec_R"].TerminalStateValue = null;
            committed.Recordings["rec_R"].TerminalOrbitBody = null;
            committed.Recordings["rec_R_exo"].TerminalStateValue = TerminalState.SubOrbital;
            committed.Recordings["rec_R_exo"].TerminalOrbitBody = "Kerbin";
            committed.ActiveRecordingId = "rec_R";
            committed.BranchPoints.Add(new BranchPoint
            {
                Id = "bp_split_new",
                UT = 100.0,
                Type = BranchPointType.Undock,
                ParentRecordingIds = new List<string> { "rec_R_exo" },
                ChildRecordingIds = new List<string> { },
            });
            RecordingStore.AddCommittedTreeForTesting(committed);

            var loaded = MakeBaseTree("tree_active_refresh");
            AddRecording(loaded, "rec_R", "Vessel R", utStart: 0, utEnd: 200, points: 100);
            loaded.Recordings["rec_R"].ChildBranchPointId = "bp_pre_split_old";
            loaded.Recordings["rec_R"].TerminalStateValue = TerminalState.SubOrbital;
            loaded.Recordings["rec_R"].TerminalOrbitBody = "Kerbin";
            loaded.ActiveRecordingId = "rec_R";
            // Pre-set recorder-owned flags as load-time mitigation paths
            // would (FilesDirty from a prior structural healing pass,
            // SidecarLoadFailed from the stale-epoch detector). These
            // MUST survive the refresh.
            loaded.Recordings["rec_R"].FilesDirty = true;
            loaded.Recordings["rec_R"].SidecarLoadFailed = true;
            loaded.Recordings["rec_R"].SidecarLoadFailureReason = "stale-epoch";

            int spliced = ParsekScenario.SpliceMissingCommittedRecordingsIntoLoadedTree(
                loaded, activeRecordingId: "rec_R");

            // rec_R_exo is the new id → spliced count is 1; rec_R is
            // refreshed (and is the ACTIVE recording, so it goes through
            // the recorder-state-preserving path).
            Assert.Equal(1, spliced);
            Assert.Equal(2, loaded.Recordings.Count);

            // Structural fields match the committed truncated first half.
            Recording loadedR = loaded.Recordings["rec_R"];
            Assert.Equal(50, loadedR.Points.Count);
            Assert.Equal(100.0, loadedR.Points[loadedR.Points.Count - 1].ut);
            Assert.Equal("bp_split_new", loadedR.ChildBranchPointId);
            Assert.Null(loadedR.TerminalStateValue);
            Assert.Null(loadedR.TerminalOrbitBody);

            // Identity is preserved.
            Assert.Equal("rec_R", loadedR.RecordingId);
            Assert.Equal("tree_active_refresh", loadedR.TreeId);

            // Recorder-owned [NonSerialized] flags are preserved through
            // the refresh — load-time mitigation must not be wiped.
            Assert.True(loadedR.FilesDirty);
            Assert.True(loadedR.SidecarLoadFailed);
            Assert.Equal("stale-epoch", loadedR.SidecarLoadFailureReason);

            // Structured log: refreshedRecordings=1 in
            // recorderStatePreserved=1 sub-bucket; refreshedIds list
            // contains rec_R.
            string entry = logLines.Find(l =>
                l.Contains("[Scenario]")
                && l.Contains("[INFO]")
                && l.Contains("SpliceMissingCommittedRecordings"));
            Assert.NotNull(entry);
            Assert.Contains("refreshedRecordings=1", entry);
            Assert.Contains("(full=0 recorderStatePreserved=1)", entry);
            string verbose = logLines.Find(l =>
                l.Contains("[Scenario]")
                && l.Contains("refreshedIds=[rec_R]"));
            Assert.NotNull(verbose);
        }

        // ============================================================
        // Orphan-chain-predecessor repair: a 2026-05-02 playtest log
        // showed a same-vessel chain successor (Kerbal X, ChainIndex=1)
        // present with its ChainId, but the matching first-half
        // predecessor had ChainId=null / ChainIndex=-1 in the
        // committed tree on disk. SpliceMissingCommittedRecordings
        // copies the broken state faithfully — playback then treats
        // the successor as a fresh ghost and rebuilds engines/FX on
        // the chain boundary. The load-time repair grafts the
        // predecessor back as ChainIndex=0 of the same chain.
        // ============================================================

        [Fact]
        public void Splice_OptimizerSuccessorWithLostFirstHalfChain_RepairsPredecessorChain()
        {
            var committed = MakeBaseTree("tree_missing_chain_root");
            AddRecording(committed, "rec_upper_atmo", "Kerbal X", utStart: 0, utEnd: 100, points: 20);
            AddRecording(committed, "rec_upper_exo", "Kerbal X", utStart: 100, utEnd: 200, points: 20);
            committed.Recordings["rec_upper_atmo"].VesselPersistentId = 3377584740;
            committed.Recordings["rec_upper_atmo"].TreeOrder = 0;
            committed.Recordings["rec_upper_exo"].VesselPersistentId = 3377584740;
            committed.Recordings["rec_upper_exo"].TreeOrder = 8;
            committed.Recordings["rec_upper_exo"].ChainId = "chain_upper";
            committed.Recordings["rec_upper_exo"].ChainIndex = 1;
            committed.Recordings["rec_upper_exo"].SegmentPhase = "exo";
            committed.ActiveRecordingId = "rec_upper_atmo";
            RecordingStore.AddCommittedTreeForTesting(committed);

            // Loaded tree (RP .sfs frozen pre-split): predecessor only,
            // chain fields unset.
            var loaded = MakeBaseTree("tree_missing_chain_root");
            AddRecording(loaded, "rec_upper_atmo", "Kerbal X", utStart: 0, utEnd: 100, points: 20);
            loaded.Recordings["rec_upper_atmo"].VesselPersistentId = 3377584740;
            loaded.Recordings["rec_upper_atmo"].TreeOrder = 0;
            loaded.ActiveRecordingId = "rec_upper_atmo";

            int spliced = ParsekScenario.SpliceMissingCommittedRecordingsIntoLoadedTree(
                loaded, activeRecordingId: "rec_upper_atmo");

            Assert.Equal(1, spliced);
            Assert.Equal(2, loaded.Recordings.Count);
            Recording repaired = loaded.Recordings["rec_upper_atmo"];
            Recording successor = loaded.Recordings["rec_upper_exo"];
            Assert.Equal("chain_upper", repaired.ChainId);
            Assert.Equal(0, repaired.ChainIndex);
            Assert.Equal(0, repaired.ChainBranch);
            Assert.True(repaired.FilesDirty);
            Assert.Equal("chain_upper", successor.ChainId);
            Assert.Equal(1, successor.ChainIndex);

            Assert.Contains(logLines, l =>
                l.Contains("[Scenario]")
                && l.Contains("RepairMissingChainPredecessor")
                && l.Contains("predecessor=rec_upper_atmo")
                && l.Contains("successor=rec_upper_exo"));
            Assert.Contains(logLines, l =>
                l.Contains("[Scenario]")
                && l.Contains("SpliceMissingCommittedRecordings")
                && l.Contains("repairedChainPredecessors=1"));
        }

        [Fact]
        public void RepairMissingContiguousChainPredecessors_DoesNotRepairDifferentVessel()
        {
            var tree = MakeBaseTree("tree_no_false_repair");
            AddRecording(tree, "rec_parent", "Kerbal X", utStart: 0, utEnd: 100, points: 20);
            AddRecording(tree, "rec_other_exo", "Other", utStart: 100, utEnd: 200, points: 20);
            tree.Recordings["rec_parent"].VesselPersistentId = 111;
            tree.Recordings["rec_parent"].TreeOrder = 0;
            tree.Recordings["rec_other_exo"].VesselPersistentId = 222;
            tree.Recordings["rec_other_exo"].TreeOrder = 1;
            tree.Recordings["rec_other_exo"].ChainId = "chain_other";
            tree.Recordings["rec_other_exo"].ChainIndex = 1;

            int repaired = ParsekScenario.RepairMissingContiguousChainPredecessors(
                tree, "unit-test");

            Assert.Equal(0, repaired);
            Assert.Null(tree.Recordings["rec_parent"].ChainId);
            Assert.Equal(-1, tree.Recordings["rec_parent"].ChainIndex);
        }

        [Fact]
        public void RepairMissingContiguousChainPredecessors_IsIdempotentOnSecondCall()
        {
            // Repair runs from three load-time seams in sequence on the same
            // tree (LoadRecordingTrees, splice-internal, and TryRestoreActiveTreeNode).
            // A second call must find no candidate (every former orphan now
            // has ChainId set) and return 0 — no double-repair, no duplicate
            // log lines.
            var tree = MakeBaseTree("tree_idempotent");
            AddRecording(tree, "rec_pre",  "Vessel I", utStart: 0, utEnd: 100, points: 10);
            AddRecording(tree, "rec_post", "Vessel I", utStart: 100, utEnd: 200, points: 10);
            tree.Recordings["rec_pre"].VesselPersistentId = 999;
            tree.Recordings["rec_pre"].TreeOrder = 0;
            tree.Recordings["rec_post"].VesselPersistentId = 999;
            tree.Recordings["rec_post"].TreeOrder = 1;
            tree.Recordings["rec_post"].ChainId = "chain_idem";
            tree.Recordings["rec_post"].ChainIndex = 1;

            int firstPass = ParsekScenario.RepairMissingContiguousChainPredecessors(
                tree, "unit-test-idem-1");
            int secondPass = ParsekScenario.RepairMissingContiguousChainPredecessors(
                tree, "unit-test-idem-2");

            Assert.Equal(1, firstPass);
            Assert.Equal(0, secondPass);
            Assert.Equal("chain_idem", tree.Recordings["rec_pre"].ChainId);
            Assert.Equal(0, tree.Recordings["rec_pre"].ChainIndex);
            int repairLines = logLines.FindAll(l =>
                l.Contains("[Scenario]")
                && l.Contains("RepairMissingChainPredecessor:")
                && l.Contains("predecessor=rec_pre")).Count;
            Assert.Equal(1, repairLines);
        }

        [Fact]
        public void RepairMissingContiguousChainPredecessors_RejectsUnsetTreeOrder()
        {
            // Tightened gate: both successor.TreeOrder >= 0 and
            // candidate.TreeOrder >= 0 are required, and candidate must be
            // strictly less. Any -1 on either side fails the gate.
            // Case 1: successor.TreeOrder unset → no repair.
            var t1 = MakeBaseTree("tree_unset_succ");
            AddRecording(t1, "rec_a", "Vessel U", utStart: 0, utEnd: 100, points: 10);
            AddRecording(t1, "rec_b", "Vessel U", utStart: 100, utEnd: 200, points: 10);
            t1.Recordings["rec_a"].VesselPersistentId = 555;
            t1.Recordings["rec_a"].TreeOrder = 0;
            t1.Recordings["rec_b"].VesselPersistentId = 555;
            t1.Recordings["rec_b"].TreeOrder = -1;
            t1.Recordings["rec_b"].ChainId = "chain_unset_succ";
            t1.Recordings["rec_b"].ChainIndex = 1;

            int repaired1 = ParsekScenario.RepairMissingContiguousChainPredecessors(
                t1, "unit-test-unset-succ");
            Assert.Equal(0, repaired1);
            Assert.Null(t1.Recordings["rec_a"].ChainId);

            // Case 2: candidate.TreeOrder unset → no repair.
            var t2 = MakeBaseTree("tree_unset_cand");
            AddRecording(t2, "rec_c", "Vessel U", utStart: 0, utEnd: 100, points: 10);
            AddRecording(t2, "rec_d", "Vessel U", utStart: 100, utEnd: 200, points: 10);
            t2.Recordings["rec_c"].VesselPersistentId = 666;
            t2.Recordings["rec_c"].TreeOrder = -1;
            t2.Recordings["rec_d"].VesselPersistentId = 666;
            t2.Recordings["rec_d"].TreeOrder = 5;
            t2.Recordings["rec_d"].ChainId = "chain_unset_cand";
            t2.Recordings["rec_d"].ChainIndex = 1;

            int repaired2 = ParsekScenario.RepairMissingContiguousChainPredecessors(
                t2, "unit-test-unset-cand");
            Assert.Equal(0, repaired2);
            Assert.Null(t2.Recordings["rec_c"].ChainId);

            // Case 3: both unset → no repair.
            var t3 = MakeBaseTree("tree_unset_both");
            AddRecording(t3, "rec_e", "Vessel U", utStart: 0, utEnd: 100, points: 10);
            AddRecording(t3, "rec_f", "Vessel U", utStart: 100, utEnd: 200, points: 10);
            t3.Recordings["rec_e"].VesselPersistentId = 777;
            t3.Recordings["rec_e"].TreeOrder = -1;
            t3.Recordings["rec_f"].VesselPersistentId = 777;
            t3.Recordings["rec_f"].TreeOrder = -1;
            t3.Recordings["rec_f"].ChainId = "chain_unset_both";
            t3.Recordings["rec_f"].ChainIndex = 1;

            int repaired3 = ParsekScenario.RepairMissingContiguousChainPredecessors(
                t3, "unit-test-unset-both");
            Assert.Equal(0, repaired3);
            Assert.Null(t3.Recordings["rec_e"].ChainId);
        }

        [Fact]
        public void RepairMissingContiguousChainPredecessors_LogsBoundaryUTAndGapMs()
        {
            // Per-repair INFO line must carry predecessorEndUT,
            // successorStartUT, and gapMs in the format any future log-only
            // post-mortem of a borderline boundary case can rely on.
            var tree = MakeBaseTree("tree_logfields");
            AddRecording(tree, "rec_p", "Vessel L", utStart: 50, utEnd: 100, points: 10);
            AddRecording(tree, "rec_s", "Vessel L", utStart: 100, utEnd: 200, points: 10);
            tree.Recordings["rec_p"].VesselPersistentId = 4242;
            tree.Recordings["rec_p"].TreeOrder = 0;
            tree.Recordings["rec_s"].VesselPersistentId = 4242;
            tree.Recordings["rec_s"].TreeOrder = 1;
            tree.Recordings["rec_s"].ChainId = "chain_log";
            tree.Recordings["rec_s"].ChainIndex = 1;

            int repaired = ParsekScenario.RepairMissingContiguousChainPredecessors(
                tree, "unit-test-logfields");

            Assert.Equal(1, repaired);
            Assert.Contains(logLines, l =>
                l.Contains("[Scenario]")
                && l.Contains("RepairMissingChainPredecessor:")
                && l.Contains("predecessorEndUT=")
                && l.Contains("successorStartUT=")
                && l.Contains("gapMs=")
                && l.Contains("vesselPid=4242"));
        }

        [Fact]
        public void RepairMissingContiguousChainPredecessors_TieBreaksByTreeOrderThenRecordingId()
        {
            // Two equally-valid candidates with the same boundary UT and
            // same vessel pid. Lower TreeOrder must win; if TreeOrder is
            // tied, ordinal RecordingId order decides.
            var tree = MakeBaseTree("tree_tie_break");
            AddRecording(tree, "rec_late",  "Kerbal X", utStart: 0, utEnd: 100, points: 10);
            AddRecording(tree, "rec_early", "Kerbal X", utStart: 0, utEnd: 100, points: 10);
            AddRecording(tree, "rec_succ",  "Kerbal X", utStart: 100, utEnd: 200, points: 10);
            tree.Recordings["rec_late"].VesselPersistentId = 777;
            tree.Recordings["rec_late"].TreeOrder = 5;
            tree.Recordings["rec_early"].VesselPersistentId = 777;
            tree.Recordings["rec_early"].TreeOrder = 2;
            tree.Recordings["rec_succ"].VesselPersistentId = 777;
            tree.Recordings["rec_succ"].TreeOrder = 7;
            tree.Recordings["rec_succ"].ChainId = "chain_tie";
            tree.Recordings["rec_succ"].ChainIndex = 1;

            int repaired = ParsekScenario.RepairMissingContiguousChainPredecessors(
                tree, "unit-test-tiebreak");

            Assert.Equal(1, repaired);
            // Lower TreeOrder wins.
            Assert.Equal("chain_tie", tree.Recordings["rec_early"].ChainId);
            Assert.Equal(0, tree.Recordings["rec_early"].ChainIndex);
            Assert.Null(tree.Recordings["rec_late"].ChainId);
            Assert.Equal(-1, tree.Recordings["rec_late"].ChainIndex);
        }

        [Fact]
        public void Splice_NonActiveStaleFirstHalfAfterSplit_RefreshesInFullMode()
        {
            // Same structural divergence as the active-refresh test,
            // but rec_R is NOT the active recording. The helper runs
            // the FULL refresh (no recorder-state preservation needed)
            // and the structured log places the refresh in the
            // (full=1 recorderStatePreserved=0) sub-bucket.
            var committed = MakeBaseTree("tree_nonactive_refresh");
            AddRecording(committed, "rec_R", "Vessel R", utStart: 0, utEnd: 100, points: 50);
            AddRecording(committed, "rec_R_exo", "Vessel R", utStart: 100, utEnd: 200, points: 50);
            committed.Recordings["rec_R"].ChildBranchPointId = "bp_split_new";
            committed.Recordings["rec_R"].TerminalStateValue = null;
            committed.Recordings["rec_R"].TerminalOrbitBody = null;
            committed.Recordings["rec_R_exo"].TerminalStateValue = TerminalState.SubOrbital;
            committed.Recordings["rec_R_exo"].TerminalOrbitBody = "Kerbin";
            committed.ActiveRecordingId = "rec_R_exo";
            RecordingStore.AddCommittedTreeForTesting(committed);

            var loaded = MakeBaseTree("tree_nonactive_refresh");
            AddRecording(loaded, "rec_R", "Vessel R", utStart: 0, utEnd: 200, points: 100);
            loaded.Recordings["rec_R"].ChildBranchPointId = "bp_pre_split_old";
            loaded.Recordings["rec_R"].TerminalStateValue = TerminalState.SubOrbital;
            loaded.Recordings["rec_R"].TerminalOrbitBody = "Kerbin";
            // rec_R_exo is the active id; rec_R is refreshed in full
            // mode because it does not match.
            loaded.ActiveRecordingId = "rec_R_exo";

            int spliced = ParsekScenario.SpliceMissingCommittedRecordingsIntoLoadedTree(
                loaded, activeRecordingId: "rec_R_exo");

            Assert.Equal(1, spliced);
            Assert.Equal(2, loaded.Recordings.Count);

            Recording loadedR = loaded.Recordings["rec_R"];
            Assert.Equal(50, loadedR.Points.Count);
            Assert.Equal("bp_split_new", loadedR.ChildBranchPointId);
            // It is now the committed copy that is on disk: nothing to write.
            Assert.False(loadedR.FilesDirty);
            Assert.Equal(committed.Recordings["rec_R"].SidecarEpoch, loadedR.SidecarEpoch);

            string entry = logLines.Find(l =>
                l.Contains("[Scenario]")
                && l.Contains("[INFO]")
                && l.Contains("SpliceMissingCommittedRecordings"));
            Assert.NotNull(entry);
            Assert.Contains("refreshedRecordings=1", entry);
            Assert.Contains("(full=1 recorderStatePreserved=0)", entry);
        }

        [Fact]
        public void Splice_RecorderOwnedFlagsPreservedOnActiveRefresh()
        {
            // Dedicated coverage for the recorder-owned-state preservation
            // contract: every [NonSerialized] flag tracked in Recording.cs
            // that load-time mitigation paths may have set must survive
            // the active refresh.
            //
            // Field set audit anchor (see Recording.cs):
            //   FilesDirty, SidecarLoadFailed, SidecarLoadFailureReason,
            //   PreReFlyAnchor*.
            var committed = MakeBaseTree("tree_owned_flags");
            AddRecording(committed, "rec_R", "Vessel R", utStart: 0, utEnd: 100, points: 50);
            committed.Recordings["rec_R"].ChildBranchPointId = "bp_split_new";
            committed.ActiveRecordingId = "rec_R";
            RecordingStore.AddCommittedTreeForTesting(committed);

            var loaded = MakeBaseTree("tree_owned_flags");
            AddRecording(loaded, "rec_R", "Vessel R", utStart: 0, utEnd: 200, points: 100);
            loaded.Recordings["rec_R"].ChildBranchPointId = "bp_pre_split_old";
            loaded.ActiveRecordingId = "rec_R";
            // Set every recorder-owned [NonSerialized] flag to a non-default
            // value the active refresh must preserve.
            var loadedR = loaded.Recordings["rec_R"];
            loadedR.FilesDirty = true;
            loadedR.SidecarLoadFailed = true;
            loadedR.SidecarLoadFailureReason = "snapshot-hydration-failed";
            loadedR.PreReFlyAnchorSessionId = "session-before";
            loadedR.PreReFlyAnchorPoints = new List<TrajectoryPoint> { new TrajectoryPoint { ut = 7 } };

            ParsekScenario.SpliceMissingCommittedRecordingsIntoLoadedTree(
                loaded, activeRecordingId: "rec_R");

            // The structural overwrite happened (Points truncated to 50,
            // ChildBranchPointId reassigned).
            Assert.Equal(50, loadedR.Points.Count);
            Assert.Equal("bp_split_new", loadedR.ChildBranchPointId);

            // Every recorder-owned flag is still set as before.
            Assert.True(loadedR.FilesDirty);
            Assert.True(loadedR.SidecarLoadFailed);
            Assert.Equal("snapshot-hydration-failed", loadedR.SidecarLoadFailureReason);
            Assert.Equal("session-before", loadedR.PreReFlyAnchorSessionId);
            Assert.NotNull(loadedR.PreReFlyAnchorPoints);
            Assert.Single(loadedR.PreReFlyAnchorPoints);
            Assert.Equal(7, loadedR.PreReFlyAnchorPoints[0].ut);
        }

        [Fact]
        public void Splice_ActiveRecordingAlreadyMatchesCommitted_NoRefreshNoFlagChurn()
        {
            // When the active recording's structural fields already match
            // the committed copy (RP authored post-split or no split ran)
            // the refresh path is a no-op — divergence detection short-
            // circuits, FilesDirty stays as-is on the loaded copy, and
            // refreshedRecordings counts zero in both buckets.
            var committed = MakeBaseTree("tree_active_match");
            AddRecording(committed, "rec_R", "Vessel R", utStart: 0, utEnd: 100, points: 50);
            committed.Recordings["rec_R"].ChildBranchPointId = "bp_split_new";
            committed.ActiveRecordingId = "rec_R";
            RecordingStore.AddCommittedTreeForTesting(committed);

            var loaded = MakeBaseTree("tree_active_match");
            AddRecording(loaded, "rec_R", "Vessel R", utStart: 0, utEnd: 100, points: 50);
            loaded.Recordings["rec_R"].ChildBranchPointId = "bp_split_new";
            loaded.ActiveRecordingId = "rec_R";
            Assert.False(loaded.Recordings["rec_R"].FilesDirty);

            int spliced = ParsekScenario.SpliceMissingCommittedRecordingsIntoLoadedTree(
                loaded, activeRecordingId: "rec_R");

            Assert.Equal(0, spliced);
            // No refresh ran → FilesDirty stays clean.
            Assert.False(loaded.Recordings["rec_R"].FilesDirty);
            // "already in sync" path runs (no INFO emitted, just verbose).
            Assert.Contains(logLines, l =>
                l.Contains("[Scenario]")
                && l.Contains("SpliceMissingCommittedRecordings")
                && l.Contains("already in sync"));
        }

        // ============================================================
        // Helpers
        // ============================================================

        private static RecordingTree MakeBaseTree(string id)
        {
            return new RecordingTree
            {
                Id = id,
                TreeName = id,
                RootRecordingId = null,
            };
        }

        private static void AddRecording(
            RecordingTree tree, string recId, string vesselName,
            double utStart, double utEnd, int points)
        {
            var rec = new Recording
            {
                RecordingId = recId,
                VesselName = vesselName,
                TreeId = tree.Id,
                ExplicitStartUT = utStart,
                ExplicitEndUT = utEnd,
                FilesDirty = false,
                SidecarEpoch = 5,
            };
            for (int i = 0; i < points; i++)
            {
                double t = points <= 1
                    ? utStart
                    : utStart + ((utEnd - utStart) * i / (points - 1));
                rec.Points.Add(new TrajectoryPoint { ut = t });
            }
            tree.AddOrReplaceRecording(rec);
            if (string.IsNullOrEmpty(tree.RootRecordingId))
                tree.RootRecordingId = recId;
        }
    }
}
