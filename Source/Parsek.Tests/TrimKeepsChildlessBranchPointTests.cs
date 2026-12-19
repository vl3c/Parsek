using System;
using System.Collections.Generic;
using Xunit;

namespace Parsek.Tests
{
    /// <summary>
    /// Todo QUICKLOAD-TRIM-DROPS-CHILDLESS-BRANCH-POINT: a quickload trim (and the load-time
    /// drop of recordings whose sidecar failed) removes only the branch points it empties
    /// itself. A branch point already childless before the trim, at or before the cutoff,
    /// is history: a debris-only staging whose trivial pieces were never recorded keeps its
    /// parent and no child, and the Mission Log reads it as a "Staged" step.
    /// </summary>
    [Collection("Sequential")]
    public class TrimKeepsChildlessBranchPointTests : IDisposable
    {
        private readonly List<string> logLines = new List<string>();

        public TrimKeepsChildlessBranchPointTests()
        {
            RecordingStore.ResetForTesting();
            ParsekLog.ResetTestOverrides();
            RecordingStore.SuppressLogging = false;
            ParsekLog.SuppressLogging = false;
            ParsekLog.VerboseOverrideForTesting = true;
            ParsekLog.TestSinkForTesting = line => logLines.Add(line);
            GameStateStore.SuppressLogging = true;
        }

        public void Dispose()
        {
            RecordingStore.ResetForTesting();
            ParsekLog.ResetTestOverrides();
            ParsekLog.SuppressLogging = true;
        }

        private static Recording MakeRecording(string id, string treeId, double start, double end)
        {
            var rec = new Recording
            {
                RecordingId = id,
                VesselName = id,
                TreeId = treeId,
                ExplicitStartUT = start,
                ExplicitEndUT = end,
            };
            rec.Points.Add(new TrajectoryPoint { ut = start });
            rec.Points.Add(new TrajectoryPoint { ut = end });
            return rec;
        }

        /// <summary>
        /// Ship root 100..300, a debris-only staging at 120 (parent, no child), and an EVA
        /// at 250 whose kerbal recording starts at 250.
        /// </summary>
        private static RecordingTree BuildTree()
        {
            var tree = new RecordingTree
            {
                Id = "trim-stage-tree",
                TreeName = "Trim Stage Tree",
                RootRecordingId = "ship",
                ActiveRecordingId = "ship",
            };
            Recording ship = MakeRecording("ship", tree.Id, 100.0, 300.0);
            Recording eva = MakeRecording("eva", tree.Id, 250.0, 280.0);
            eva.ParentBranchPointId = "bp-eva";
            eva.ParentRecordingId = "ship";
            ship.ChildBranchPointId = "bp-eva";
            tree.Recordings[ship.RecordingId] = ship;
            tree.Recordings[eva.RecordingId] = eva;
            tree.BranchPoints.Add(new BranchPoint
            {
                Id = "bp-stage",
                UT = 120.0,
                Type = BranchPointType.JointBreak,
                ParentRecordingIds = new List<string> { "ship" },
                ChildRecordingIds = new List<string>(),
            });
            tree.BranchPoints.Add(new BranchPoint
            {
                Id = "bp-eva",
                UT = 250.0,
                Type = BranchPointType.EVA,
                ParentRecordingIds = new List<string> { "ship" },
                ChildRecordingIds = new List<string> { "eva" },
            });
            return tree;
        }

        [Fact]
        public void Trim_KeepsChildlessStagingBeforeCutoff_PrunesTheBranchPointItEmptied()
        {
            RecordingTree tree = BuildTree();

            bool mutated = ParsekScenario.TrimRecordingTreePastUT(tree, 200.0);

            Assert.True(mutated);
            Assert.False(tree.Recordings.ContainsKey("eva"));
            Assert.Single(tree.BranchPoints);
            Assert.Equal("bp-stage", tree.BranchPoints[0].Id);
            Assert.Null(tree.Recordings["ship"].ChildBranchPointId);
            Assert.Contains(logLines, l =>
                l.Contains("[Scenario]") &&
                l.Contains("Quickload tree trim:") &&
                l.Contains("prunedFutureRecordings=1") &&
                l.Contains("prunedBranchPoints=1") &&
                l.Contains("keptChildlessBranchPoints=1"));
        }

        [Fact]
        public void Trim_ChildlessStagingAfterCutoff_IsPruned()
        {
            RecordingTree tree = BuildTree();
            tree.BranchPoints[0].UT = 220.0;

            ParsekScenario.TrimRecordingTreePastUT(tree, 200.0);

            Assert.Empty(tree.BranchPoints);
            Assert.Contains(logLines, l =>
                l.Contains("Quickload tree trim:") &&
                l.Contains("prunedBranchPoints=2") &&
                l.Contains("keptChildlessBranchPoints=0"));
        }

        [Fact]
        public void Trim_ChildlessStagingAfterCutoff_OnHistoryKeptWhole_Stays()
        {
            RecordingTree tree = BuildTree();
            tree.BranchPoints[0].UT = 220.0;
            var keepWhole = new HashSet<string>(StringComparer.Ordinal) { "ship" };

            ParsekScenario.TrimRecordingTreePastUT(tree, 200.0, keepWhole);

            Assert.Contains(tree.BranchPoints, bp => bp.Id == "bp-stage");
        }

        [Fact]
        public void CollectChildlessBranchPointsKeptByTrim_ReadsOnlyEmptyPointsAtOrBeforeCutoff()
        {
            RecordingTree tree = BuildTree();
            tree.BranchPoints.Add(new BranchPoint
            {
                Id = "bp-orphan-late",
                UT = 260.0,
                Type = BranchPointType.JointBreak,
                ParentRecordingIds = new List<string> { "ship" },
                ChildRecordingIds = new List<string>(),
            });

            HashSet<string> kept = ParsekScenario.CollectChildlessBranchPointsKeptByTrim(tree, 200.0, null);

            Assert.NotNull(kept);
            Assert.Single(kept);
            Assert.Contains("bp-stage", kept);
            Assert.Null(ParsekScenario.CollectChildlessBranchPointsKeptByTrim(tree, 100.0, null));
            // Exactly at the cutoff counts as before it.
            Assert.Contains("bp-stage", ParsekScenario.CollectChildlessBranchPointsKeptByTrim(tree, 120.0, null));
        }

        [Fact]
        public void IsEmptyBranchPoint_NoParentOrNoChild()
        {
            Assert.False(ParsekScenario.IsEmptyBranchPoint(null));
            Assert.True(ParsekScenario.IsEmptyBranchPoint(new BranchPoint
            {
                ParentRecordingIds = new List<string> { "a" },
                ChildRecordingIds = new List<string>(),
            }));
            Assert.True(ParsekScenario.IsEmptyBranchPoint(new BranchPoint
            {
                ParentRecordingIds = null,
                ChildRecordingIds = new List<string> { "b" },
            }));
            Assert.False(ParsekScenario.IsEmptyBranchPoint(new BranchPoint
            {
                ParentRecordingIds = new List<string> { "a" },
                ChildRecordingIds = new List<string> { "b" },
            }));
        }

        [Fact]
        public void DropFailedSidecarHydration_KeepsAlreadyChildlessStaging()
        {
            RecordingTree tree = BuildTree();
            tree.Recordings["eva"].SidecarLoadFailed = true;
            tree.Recordings["eva"].SidecarLoadFailureReason = "test-failure";

            int removed = ParsekScenario.DropFailedSidecarHydrationRecordings(tree, "test-drop");

            Assert.Equal(1, removed);
            Assert.Single(tree.BranchPoints);
            Assert.Equal("bp-stage", tree.BranchPoints[0].Id);
            Assert.Contains(logLines, l =>
                l.Contains("[Scenario]") &&
                l.Contains("test-drop") &&
                l.Contains("removedBranchPoints=1"));
        }
    }
}
