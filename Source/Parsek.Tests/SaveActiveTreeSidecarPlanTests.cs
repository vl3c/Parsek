using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using Xunit;

namespace Parsek.Tests
{
    /// <summary>
    /// Coverage for the classify pass of <c>SaveActiveTreeIfAny</c>
    /// (<c>PlanActiveTreeSidecarSaves</c>) and for the rule that the active-tree node is
    /// always written.
    ///
    /// <para><b>History.</b> The writer once skipped the WHOLE <c>RECORDING_TREE</c> node
    /// when any one recording could not be written, which first orphaned sidecars already
    /// flushed (BUG-C latent secondary, 2026-06-07) and then, under a "both or neither"
    /// rule, dropped the whole flight from the save over one unwritable piece of debris
    /// (todo SAVE-LOCKED-FILE-DROPS-FLIGHT). Now a recording whose files cannot be written
    /// costs only its own write: the node is written from memory, naming that recording by
    /// the epoch and hashes of its last good files.</para>
    ///
    /// <para>The full <c>Scenario.OnSave</c> path is not drivable from xUnit (it needs
    /// a live FLIGHT scene and <c>ParsekFlight.Instance</c>), so the classify pass is
    /// tested directly and the always-written shape of the method is a source gate; the
    /// write half itself is driven through <c>WriteActiveTreeNode</c> in
    /// <c>UnwritableFlightMemberTests</c>.</para>
    /// </summary>
    [Collection("Sequential")]
    public class SaveActiveTreeSidecarPlanTests : IDisposable
    {
        private const string AttemptTreeId = "tree_attempt";
        private const string LiveTreeId = "tree_attempt_live";
        private const string OverlapRecordingId = "rec_overlap";
        private const string SegmentRecordingId = "rec_segment_owned";

        private readonly List<string> logLines = new List<string>();

        public SaveActiveTreeSidecarPlanTests()
        {
            RecordingStore.SuppressLogging = true;
            MilestoneStore.ResetForTesting();
            GameStateStore.SuppressLogging = true;
            GameStateStore.ResetForTesting();
            RecordingStore.ResetForTesting();
            ParsekScenario.ResetInstanceForTesting();
            ParsekLog.ResetTestOverrides();
            ParsekLog.SuppressLogging = false;
            // The marker-owned bypass line is Verbose; pin the level rather than
            // relying on whatever ParsekSettings a sibling test left loaded.
            ParsekLog.VerboseOverrideForTesting = true;
            ParsekLog.TestSinkForTesting = line => logLines.Add(line);
        }

        public void Dispose()
        {
            ParsekScenario.SetInstanceForTesting(null);
            RecordingStore.ResetForTesting();
            MilestoneStore.ResetForTesting();
            GameStateStore.ResetForTesting();
            ParsekLog.ResetTestOverrides();
            ParsekLog.SuppressLogging = true;
        }

        // -----------------------------------------------------------------
        // The exact shape from the todo entry
        // -----------------------------------------------------------------

        // Fails if: a restore attempt's member that shares its id with the committed copy
        // (a committed recording resumed in place) blocks the whole active-tree node again.
        // That skip left an F5 inside a resumed flight with no live tree, so an F9 lost the
        // path flown since the resume (todo ATTEMPT-EVENTS-DROPPED-WHEN-RESUMED-IN-PLACE);
        // the write now retains the committed bytes as their hashed version instead.
        [Fact]
        public void OverlapPlusMarkerOwnedSegment_PlanWritesBoth()
        {
            RecordingTree activeTree = BuildOverlapPlusSegmentActiveTree(
                out Recording overlap, out Recording segment);

            logLines.Clear();
            ParsekScenario.ActiveTreeSidecarSavePlan plan =
                ParsekScenario.PlanActiveTreeSidecarSaves(activeTree);

            Assert.Empty(plan.SkippedIds);
            Assert.Equal(1, plan.CommittedRestoreOverlapCount);
            Assert.Equal(0, plan.SkippedDegradedCount);
            Assert.Equal(2, plan.WriteCandidates.Count);
            Assert.Contains(overlap, plan.WriteCandidates);
            Assert.Contains(segment, plan.WriteCandidates);
            Assert.Equal(2, plan.RecordingCount);
            Assert.Equal(2, plan.DirtyCount);

            // The classify pass writes nothing.
            Assert.True(overlap.FilesDirty);
            Assert.True(segment.FilesDirty);

            Assert.Contains(logLines, l =>
                l.Contains("[Scenario]") &&
                l.Contains("writing restore-attempt recording '" + OverlapRecordingId + "'"));
            Assert.DoesNotContain(logLines, l => l.Contains("skipped dirty sidecar save"));
        }

        // Fails if: the classify pass is order-dependent.
        [Theory]
        [InlineData(true)]
        [InlineData(false)]
        public void OverlapPlusMarkerOwnedSegment_VerdictIsIndependentOfIterationOrder(
            bool segmentFirst)
        {
            RecordingTree activeTree = BuildOverlapPlusSegmentActiveTree(
                out _, out _, segmentFirst: segmentFirst);
            ParsekScenario.ActiveTreeSidecarSavePlan plan =
                ParsekScenario.PlanActiveTreeSidecarSaves(activeTree);

            Assert.Empty(plan.SkippedIds);
            Assert.Equal(1, plan.CommittedRestoreOverlapCount);
            Assert.Equal(2, plan.RecordingCount);
            Assert.Equal(2, plan.DirtyCount);
            Assert.Equal(2, plan.WriteCandidates.Count);
        }

        // Fails if: a marker-owned recording that ALSO shares an id with the armed
        // committed-restore attempt gets skipped. The narrowing (segment-scoped
        // switch/Fly Phase D) must keep the marker-owned bypass, otherwise a new
        // segment's data never becomes durable.
        [Fact]
        public void MarkerOwnedRecordingSharingOverlapId_StaysAWriteCandidate()
        {
            ParsekScenario scenario = MakeScenarioWithSession(out SwitchSegmentSession session);

            var shared = MakeRecording(OverlapRecordingId, AttemptTreeId,
                switchSegmentSessionId: ToSessionString(session.SessionId));
            var attemptTree = MakeTreeWithRecordings(AttemptTreeId, shared);
            RecordingStore.AddCommittedTreeForTesting(attemptTree);
            RecordingStore.AddCommittedInternal(shared);
            CommittedTreeRestoreAttempt.ArmCommittedTreeRestoreAttempt(attemptTree, "test-arm");
            Assert.NotNull(scenario.ActiveSwitchSegmentSession);

            var activeTree = MakeTreeWithRecordings(LiveTreeId, shared);

            logLines.Clear();
            ParsekScenario.ActiveTreeSidecarSavePlan plan =
                ParsekScenario.PlanActiveTreeSidecarSaves(activeTree);

            Assert.Empty(plan.SkippedIds);
            Assert.Equal(0, plan.CommittedRestoreOverlapCount);
            Assert.Same(shared, Assert.Single(plan.WriteCandidates));
            Assert.Contains(logLines, l =>
                l.Contains("[Scenario]") &&
                l.Contains("reason=marker-owned-switch-segment"));
        }

        // Fails if: an ordinary active tree (no restore attempt, no session) reports
        // anything other than "write everything". The classify pass must not become a
        // new way to lose a plain in-flight save.
        [Fact]
        public void OrdinaryActiveTree_PlanWritesEveryRecording()
        {
            var first = MakeRecording("rec_a", LiveTreeId);
            var second = MakeRecording("rec_b", LiveTreeId);
            second.FilesDirty = false;
            var activeTree = MakeTreeWithRecordings(LiveTreeId, first, second);

            ParsekScenario.ActiveTreeSidecarSavePlan plan =
                ParsekScenario.PlanActiveTreeSidecarSaves(activeTree);

            Assert.Empty(plan.SkippedIds);
            Assert.Equal(2, plan.WriteCandidates.Count);
            Assert.Equal(2, plan.RecordingCount);
            Assert.Equal(1, plan.DirtyCount);
            Assert.Equal(0, plan.CommittedRestoreOverlapCount);
            Assert.Equal(0, plan.SkippedDegradedCount);
        }

        // Fails if: the skip of a hydration-failed recording with an empty trajectory
        // payload (which must not overwrite a good sidecar with nothing) stops skipping
        // that one recording's write, or starts cancelling the other recordings' writes
        // again: the healthy recording stays a write candidate and the skipped one is
        // reported for the tree's warning.
        [Fact]
        public void DegradedEmptySidecarRecording_PlanSkipsOnlyThatRecording()
        {
            var healthy = MakeRecording("rec_healthy", LiveTreeId);
            var degraded = MakeRecording("rec_degraded", LiveTreeId);
            degraded.SidecarLoadFailed = true;
            // Deliberately NOT one of the snapshot-hydration reasons: those are
            // repaired elsewhere and do not trigger the empty-overwrite skip.
            degraded.SidecarLoadFailureReason = "trajectory-missing";
            var activeTree = MakeTreeWithRecordings(LiveTreeId, healthy, degraded);

            logLines.Clear();
            ParsekScenario.ActiveTreeSidecarSavePlan plan =
                ParsekScenario.PlanActiveTreeSidecarSaves(activeTree);

            Assert.Equal(new[] { "rec_degraded" }, plan.SkippedIds);
            Assert.Equal(1, plan.SkippedDegradedCount);
            Assert.Same(healthy, Assert.Single(plan.WriteCandidates));
            // The degraded recording is skipped BEFORE the recording counter, matching
            // the pre-fix accounting for this branch.
            Assert.Equal(1, plan.RecordingCount);
            Assert.Contains(logLines, l =>
                l.Contains("[Scenario]") &&
                l.Contains("skipped empty sidecar overwrite for hydration-failed") &&
                l.Contains("reason=trajectory-missing"));
        }

        // Fails if: a null / empty tree throws instead of returning a writable,
        // empty plan. SaveActiveTreeIfAny already guards for a null tree, but the
        // planner must not depend on that.
        [Fact]
        public void NullOrEmptyTree_ReturnsEmptyWritablePlan()
        {
            ParsekScenario.ActiveTreeSidecarSavePlan nullPlan =
                ParsekScenario.PlanActiveTreeSidecarSaves(null);
            Assert.Empty(nullPlan.SkippedIds);
            Assert.Empty(nullPlan.WriteCandidates);
            Assert.Equal(0, nullPlan.RecordingCount);

            ParsekScenario.ActiveTreeSidecarSavePlan emptyPlan =
                ParsekScenario.PlanActiveTreeSidecarSaves(MakeTreeWithRecordings(LiveTreeId));
            Assert.Empty(emptyPlan.SkippedIds);
            Assert.Empty(emptyPlan.WriteCandidates);
        }

        // -----------------------------------------------------------------
        // Shape gate - source text
        //
        // The decision half is unit-tested above. What the source pins is that the
        // write half classifies first, writes from the plan, and then ALWAYS writes the
        // tree node: no return between the plan and the node.
        // -----------------------------------------------------------------

        // Fails if: a return comes back between the classify pass and the tree node, so a
        // recording whose files cannot be written costs the whole flight again (todo
        // SAVE-LOCKED-FILE-DROPS-FLIGHT), or the writes stop coming from the plan.
        [Fact]
        public void SaveActiveTreeIfAny_ClassifiesThenAlwaysWritesTheTreeNode()
        {
            string methodSrc = ReadSaveActiveTreeIfAnyBody();
            int writerStart = methodSrc.IndexOf(
                "private static void WriteActiveTreeNode(", StringComparison.Ordinal);
            Assert.True(writerStart >= 0, "WriteActiveTreeNode not found after SaveActiveTreeIfAny");
            string writer = methodSrc.Substring(writerStart);

            int planIdx = writer.IndexOf(
                "PlanActiveTreeSidecarSaves(activeTree)", StringComparison.Ordinal);
            int writeIdx = writer.IndexOf(
                "EnsureRecordingFilesCurrentForSave(writeCandidate, ActiveTreeKind)",
                StringComparison.Ordinal);
            int nodeIdx = writer.IndexOf(
                "node.AddNode(\"RECORDING_TREE\")", StringComparison.Ordinal);

            Assert.True(planIdx >= 0, "WriteActiveTreeNode no longer runs the classify pass");
            Assert.True(writeIdx >= 0,
                "WriteActiveTreeNode no longer writes active-tree sidecars from the deferred plan");
            Assert.True(nodeIdx >= 0, "WriteActiveTreeNode no longer writes the tree node");
            Assert.True(planIdx < writeIdx, "the classify pass must run before any sidecar write");
            Assert.True(writeIdx < nodeIdx, "the sidecar writes come before the tree node");

            string between = writer.Substring(planIdx, nodeIdx - planIdx);
            Assert.DoesNotContain("return;", between);
            Assert.DoesNotContain("both-or-neither", writer);
        }

        // Fails if: a second, un-deferred sidecar write sneaks back into the method.
        // Exactly one active-tree write site may exist, and it must be the deferred
        // one that reads from the plan.
        [Fact]
        public void SaveActiveTreeIfAny_HasExactlyOneDeferredSidecarWriteSite()
        {
            string methodSrc = ReadSaveActiveTreeIfAnyBody();

            int total = CountOccurrences(methodSrc, "EnsureRecordingFilesCurrentForSave(");
            int deferred = CountOccurrences(methodSrc,
                "EnsureRecordingFilesCurrentForSave(writeCandidate, ActiveTreeKind)");

            Assert.Equal(1, total);
            Assert.Equal(1, deferred);
        }

        // -----------------------------------------------------------------
        // Helpers
        // -----------------------------------------------------------------

        /// <summary>
        /// The todo entry's shape: one committed-restore-overlap recording (dirty, id
        /// belongs to the armed attempt tree, NOT marker-owned) plus one
        /// legitimately-new marker-owned switch-segment recording (dirty), both in the
        /// live active tree.
        /// </summary>
        private RecordingTree BuildOverlapPlusSegmentActiveTree(
            out Recording overlap, out Recording segment, bool segmentFirst = false)
        {
            MakeScenarioWithSession(out SwitchSegmentSession session);

            overlap = MakeRecording(OverlapRecordingId, AttemptTreeId);
            var attemptTree = MakeTreeWithRecordings(AttemptTreeId, overlap);
            RecordingStore.AddCommittedTreeForTesting(attemptTree);
            RecordingStore.AddCommittedInternal(overlap);
            CommittedTreeRestoreAttempt.ArmCommittedTreeRestoreAttempt(attemptTree, "test-arm");

            segment = MakeRecording(SegmentRecordingId, AttemptTreeId,
                switchSegmentSessionId: ToSessionString(session.SessionId));
            RecordingStore.AddCommittedInternal(segment);

            return segmentFirst
                ? MakeTreeWithRecordings(LiveTreeId, segment, overlap)
                : MakeTreeWithRecordings(LiveTreeId, overlap, segment);
        }

        private static ParsekScenario MakeScenarioWithSession(out SwitchSegmentSession session)
        {
            var scenario = new ParsekScenario();
            ParsekScenario.SetInstanceForTesting(scenario);
            session = new SwitchSegmentSession
            {
                SessionId = Guid.NewGuid(),
                IntentId = Guid.NewGuid(),
                EntryReason = SwitchSegmentEntryReason.TrackingStationFly,
                TreeId = AttemptTreeId,
                ActiveSegmentRecordingId = SegmentRecordingId,
                SwitchUT = 250.0,
            };
            scenario.ArmSwitchSegmentSession(session);
            return scenario;
        }

        private static string ToSessionString(Guid sessionId)
            => sessionId.ToString("D", CultureInfo.InvariantCulture);

        private static Recording MakeRecording(
            string recordingId, string treeId, string switchSegmentSessionId = null)
        {
            return new Recording
            {
                RecordingId = recordingId,
                TreeId = treeId,
                VesselName = "Test Recording",
                ExplicitStartUT = 100.0,
                ExplicitEndUT = 200.0,
                SwitchSegmentSessionId = switchSegmentSessionId,
                FilesDirty = true,
            };
        }

        private static RecordingTree MakeTreeWithRecordings(
            string treeId, params Recording[] recordings)
        {
            var tree = new RecordingTree
            {
                Id = treeId,
                TreeName = treeId,
                RootRecordingId = recordings.Length > 0 ? recordings[0].RecordingId : null,
                ActiveRecordingId = recordings.Length > 0 ? recordings[0].RecordingId : null,
            };
            foreach (var rec in recordings)
                tree.AddOrReplaceRecording(rec);
            return tree;
        }

        /// <summary>
        /// Returns the source text of <c>SaveActiveTreeIfAny</c>, bounded by its
        /// signature and its terminal log line, so the gates below cannot match text
        /// belonging to a neighbouring method.
        /// </summary>
        private static string ReadSaveActiveTreeIfAnyBody()
        {
            string projectRoot = Path.GetFullPath(
                Path.Combine(AppDomain.CurrentDomain.BaseDirectory,
                    "..", "..", "..", "..", ".."));
            string scenarioPath = Path.Combine(projectRoot, "Source", "Parsek", "Controllers", "ParsekScenario.cs");
            Assert.True(File.Exists(scenarioPath), $"ParsekScenario.cs not found at {scenarioPath}");

            string source = SourceScanText.StripCSharpComments(ParsekScenarioSourceFiles.ReadText(scenarioPath));
            int start = source.IndexOf(
                "private static void SaveActiveTreeIfAny(ConfigNode node)", StringComparison.Ordinal);
            Assert.True(start >= 0, "SaveActiveTreeIfAny method signature not found");

            int end = source.IndexOf("OnSave: wrote ACTIVE tree", start, StringComparison.Ordinal);
            Assert.True(end > start, "SaveActiveTreeIfAny terminal log line not found");

            return source.Substring(start, end - start);
        }

        private static int CountOccurrences(string haystack, string needle)
        {
            int count = 0;
            int idx = haystack.IndexOf(needle, StringComparison.Ordinal);
            while (idx >= 0)
            {
                count++;
                idx = haystack.IndexOf(needle, idx + needle.Length, StringComparison.Ordinal);
            }
            return count;
        }
    }
}
