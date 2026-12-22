using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Xunit;

namespace Parsek.Tests
{
    /// <summary>A discarded flight's rewind point and its contract snapshots (todo CONTRACT-SNAPSHOTS-LEFT-BEHIND).</summary>
    [Collection("Sequential")]
    public class RewindPointContractSnapshotPurgeTests : IDisposable
    {
        public RewindPointContractSnapshotPurgeTests() { Reset(); TreeDiscardPurge.ReleaseQuicksaveForTesting = id => true; }
        public void Dispose() { Reset(); }

        private static void Reset()
        {
            TreeDiscardPurge.ResetTestOverrides();
            ParsekLog.ResetTestOverrides();
            ParsekLog.SuppressLogging = true;
            RecordingStore.SuppressLogging = true;
            RecordingStore.ResetForTesting();
            GameStateStore.ResetForTesting();
            Ledger.ResetForTesting();
            EffectiveState.ResetCachesForTesting();
            ParsekScenario.ResetInstanceForTesting();
            LedgerOrchestrator.ResetForTesting();
        }

        [Fact]
        public void DiscardingAFlight_DropsItsRewindPointsContractSnapshots()
        {
            var rec = new Recording
            {
                RecordingId = "rec_a", VesselName = "A", TreeId = "tree_1", MergeState = MergeState.Immutable,
            };
            var tree = new RecordingTree
            {
                Id = "tree_1", TreeName = "T",
                BranchPoints = new List<BranchPoint>
                {
                    new BranchPoint { Id = "bp_1", Type = BranchPointType.Undock, RewindPointId = "rp_1" },
                },
            };
            tree.AddOrReplaceRecording(rec);
            RecordingStore.AddRecordingWithTreeForTesting(rec, "tree_1");
            var trees = RecordingStore.CommittedTrees;
            for (int i = trees.Count - 1; i >= 0; i--)
                if (trees[i].Id == "tree_1") trees.RemoveAt(i);
            trees.Add(tree);
            var scenario = new ParsekScenario
            {
                RewindPoints = new List<RewindPoint>
                {
                    new RewindPoint
                    {
                        RewindPointId = "rp_1", BranchPointId = "bp_1", UT = 200.0, QuicksaveFilename = "rp_1.sfs",
                        ChildSlots = new List<ChildSlot>
                        {
                            new ChildSlot { SlotIndex = 0, OriginChildRecordingId = "rec_a", Controllable = true },
                        },
                    },
                },
                RecordingSupersedes = new List<RecordingSupersedeRelation>(),
                RecordingRewindRetirements = new List<RecordingRewindRetirement>(),
                LedgerTombstones = new List<LedgerTombstone>(),
            };
            ParsekScenario.SetInstanceForTesting(scenario);
            EffectiveState.ResetCachesForTesting();
            // The contract was accepted before the flight; the flight's rewind point holds its
            // half-done state.
            var atAccept = new ConfigNode("CONTRACT"); atAccept.AddValue("progress", "accept");
            var atPoint = new ConfigNode("CONTRACT"); atPoint.AddValue("progress", "discarded flight");
            GameStateStore.AddContractSnapshot("guid-1", atAccept, 50.0);
            GameStateStore.AddContractSnapshotAtRp("guid-1", atPoint, 200.0, "rp_1");

            TreeDiscardPurge.PurgeTree("tree_1");

            Assert.Empty(scenario.RewindPoints);
            string rebuiltFrom = GameStateStore.GetContractSnapshotForPatch("guid-1", 300.0).GetValue("progress");
            int left = GameStateStore.ContractSnapshots.Count(s => s.sourceRpId == "rp_1");
            Assert.True(left == 0 && rebuiltFrom == "accept",
                "snapshots left for the removed point: " + left + "; the contract is rebuilt from: " + rebuiltFrom);
        }

        // Five places remove a rewind point; four of them used to leave its
        // contract snapshots behind. All go through RewindPointReaper.RemoveRewindPointAt now.
        [Fact]
        public void NoPlaceRemovesARewindPointWithoutItsSnapshots()
        {
            string root = Path.GetFullPath(Path.Combine(
                AppDomain.CurrentDomain.BaseDirectory, "..", "..", "..", "..", "Parsek"));
            var offenders = new List<string>();
            int helperCalls = 0;
            foreach (string module in Directory.GetDirectories(root))
            {
                string name = Path.GetFileName(module);
                if (name == "bin" || name == "obj" || name == "InGameTests") continue;
                foreach (string file in Directory.GetFiles(module, "*.cs", SearchOption.AllDirectories))
                {
                    string src = SourceScanText.StripCSharpComments(SourceTextCache.ReadAllText(file));
                    if (src.Contains("RewindPoints.RemoveA") || src.Contains("RewindPoints.Remove("))
                        offenders.Add(Path.GetFileName(file));
                    helperCalls += src.Split(new[] { "RemoveRewindPointAt(" }, StringSplitOptions.None).Length - 1;
                }
            }
            Assert.Empty(offenders);
            Assert.Equal(6, helperCalls); // the declaration and its five callers
        }

        [Fact]
        public void RemovingAPoint_KeepsTheOtherPointsAndTheAcceptTimeSnapshots()
        {
            var points = new List<RewindPoint>
            {
                new RewindPoint { RewindPointId = "rp_1" }, null, new RewindPoint { RewindPointId = "rp_2" },
            };
            GameStateStore.AddContractSnapshot("g", new ConfigNode("CONTRACT"), 50.0);
            GameStateStore.AddContractSnapshotAtRp("g", new ConfigNode("CONTRACT"), 200.0, "rp_1");
            GameStateStore.AddContractSnapshotAtRp("g", new ConfigNode("CONTRACT"), 300.0, "rp_2");

            Assert.Equal(1, RewindPointReaper.RemoveRewindPointAt(points, 0));
            Assert.Equal(0, RewindPointReaper.RemoveRewindPointAt(points, 0));

            Assert.Equal("rp_2", Assert.Single(points).RewindPointId);
            Assert.Equal(new[] { null, "rp_2" }, GameStateStore.ContractSnapshots
                .Select(x => string.IsNullOrEmpty(x.sourceRpId) ? null : x.sourceRpId).ToArray());
        }
    }
}
