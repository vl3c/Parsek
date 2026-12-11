using System;
using System.Collections.Generic;
using System.Linq;
using Parsek.Logistics;
using Xunit;

namespace Parsek.Tests
{
    /// <summary>
    /// Looped station dock step 4 (todo LOOPED-DOCK-LIVE-STATION): the committed-list
    /// optimization pass keeps rows recorded against different foreign vessels apart and joins
    /// the FOREIGN_ANCHOR entries of rows it merges. Both live in the merge pass
    /// (<see cref="CommittedListOptimizer"/>), never in the frozen merge conditions
    /// (<see cref="RecordingOptimizer.CanAutoMerge"/> / <see cref="RecordingOptimizer.MergeInto"/>,
    /// pinned by SplitRuleFrozenProofTests). Drives the real pass over the committed list.
    /// </summary>
    [Collection("Sequential")]
    public class ForeignAnchorMergePassTests : IDisposable
    {
        private const string Mun = "Mun";
        private readonly List<string> logLines = new List<string>();

        public ForeignAnchorMergePassTests()
        {
            ParsekLog.ResetTestOverrides();
            ParsekLog.TestSinkForTesting = line => logLines.Add(line);
            ParsekLog.VerboseOverrideForTesting = true;
            RecordingStore.SuppressLogging = true;
            RecordingStore.ResetForTesting();
            Ledger.ResetForTesting();
            EffectiveState.ResetCachesForTesting();
            ParsekScenario.ResetInstanceForTesting();
            RouteStore.ResetForTesting();
            MissionStore.ResetForTesting();
            InstallScenario();
        }

        public void Dispose()
        {
            ParsekLog.ResetTestOverrides();
            RouteStore.ResetForTesting();
            RecordingStore.ResetForTesting();
            Ledger.ResetForTesting();
            EffectiveState.ResetCachesForTesting();
            ParsekScenario.ResetInstanceForTesting();
            MissionStore.ResetForTesting();
        }

        private static void InstallScenario()
        {
            var scenario = new ParsekScenario
            {
                RecordingSupersedes = new List<RecordingSupersedeRelation>(),
                LedgerTombstones = new List<LedgerTombstone>(),
                RewindPoints = new List<RewindPoint>(),
                ActiveReFlySessionMarker = null
            };
            ParsekScenario.SetInstanceForTesting(scenario);
            scenario.BumpSupersedeStateVersion();
            scenario.BumpTombstoneStateVersion();
            EffectiveState.ResetCachesForTesting();
        }

        private static void CommitTree(string treeId, params Recording[] members)
        {
            var tree = new RecordingTree
            {
                Id = treeId,
                TreeName = treeId,
                RootRecordingId = members[0].RecordingId,
            };
            for (int i = 0; i < members.Length; i++)
            {
                members[i].TreeId = treeId;
                members[i].TreeOrder = i;
                tree.AddOrReplaceRecording(members[i]);
            }
            RecordingStore.AddCommittedTreeForTesting(tree);
            for (int i = 0; i < members.Length; i++)
                RecordingStore.AddRecordingWithTreeForTesting(members[i]);
        }

        private static Recording ChainSegment(string id, string chainId, int chainIndex, double startUT, double endUT)
        {
            var rec = new Recording
            {
                RecordingId = id,
                VesselName = "Tug",
                ChainId = chainId,
                ChainIndex = chainIndex,
                ChainBranch = 0,
                SegmentPhase = "exo",
                SegmentBodyName = Mun,
                MergeState = MergeState.Immutable,
                SidecarEpoch = 3,
            };
            rec.Points.Add(new TrajectoryPoint { ut = startUT, altitude = 50000, bodyName = Mun });
            rec.Points.Add(new TrajectoryPoint { ut = endUT, altitude = 50000, bodyName = Mun });
            return rec;
        }

        private static Recording Committed(string id)
            => RecordingStore.CommittedRecordings.FirstOrDefault(r => r.RecordingId == id);

        // The positive control: the same pair with no foreign anchor merges.
        [Fact]
        public void PairWithoutForeignAnchors_Merges()
        {
            Recording head = ChainSegment("fa-ctl-head", "chain-ctl", 0, 17000, 17030);
            Recording tail = ChainSegment("fa-ctl-tail", "chain-ctl", 1, 17030, 17060);
            CommitTree("tree-ctl", head, tail);

            CommittedListOptimizer.RunOptimizationPass();

            Assert.Single(RecordingStore.CommittedRecordings);
            Assert.Null(Committed("fa-ctl-head").ForeignAnchors);
        }

        // catches: a merge joining a row that recorded an approach to a station with a row
        // that recorded none (or another station), which would leave the station's identity
        // on a row whose other half never saw it, and later merges across stations.
        [Fact]
        public void PairWithDifferentForeignAnchors_StaysApart()
        {
            Recording head = ChainSegment("fa-diff-head", "chain-diff", 0, 17000, 17030);
            Recording tail = ChainSegment("fa-diff-tail", "chain-diff", 1, 17030, 17060);
            ForeignAnchorList.AddOrKeep(ref tail.ForeignAnchors,
                ForeignAnchorRecorderTests.StationPid, ForeignAnchorRecorderTests.StationGuid, "Station", 17040);
            CommitTree("tree-diff", head, tail);

            CommittedListOptimizer.RunOptimizationPass();

            Assert.Equal(2, RecordingStore.CommittedRecordings.Count);
            Assert.NotNull(Committed("fa-diff-head"));
            Assert.NotNull(Committed("fa-diff-tail"));
            Assert.Contains(logLines, l => l.Contains("[RecordingStore]")
                && l.Contains("merge held for 1 pair(s) whose foreign anchors differ")
                && l.Contains("fa-diff-head") && l.Contains("fa-diff-tail"));
        }

        // catches: a merge of two rows that name the same station dropping the absorbed
        // row's entry (MergeInto is frozen and knows no FOREIGN_ANCHOR).
        [Fact]
        public void PairWithSameForeignAnchor_MergesAndKeepsTheEntry()
        {
            Recording head = ChainSegment("fa-same-head", "chain-same", 0, 17000, 17030);
            Recording tail = ChainSegment("fa-same-tail", "chain-same", 1, 17030, 17060);
            ForeignAnchorList.AddOrKeep(ref head.ForeignAnchors,
                ForeignAnchorRecorderTests.StationPid, ForeignAnchorRecorderTests.StationGuid, "Station", 17010);
            ForeignAnchorList.AddOrKeep(ref tail.ForeignAnchors,
                ForeignAnchorRecorderTests.StationPid, ForeignAnchorRecorderTests.StationGuid, "Station", 17040);
            CommitTree("tree-same", head, tail);

            CommittedListOptimizer.RunOptimizationPass();

            Recording merged = Assert.Single(RecordingStore.CommittedRecordings);
            ForeignAnchorRecord entry = Assert.Single(merged.ForeignAnchors);
            Assert.Equal(ForeignAnchorRecorderTests.StationPid, entry.Pid);
            Assert.Equal(ForeignAnchorRecorderTests.StationGuid, entry.Guid);
            Assert.Equal(17010.0, entry.FirstUT);
        }
    }
}
