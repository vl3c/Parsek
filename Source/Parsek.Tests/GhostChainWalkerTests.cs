using System;
using System.Collections.Generic;
using Xunit;

namespace Parsek.Tests
{
    [Collection("Sequential")]
    public class GhostChainWalkerTests : IDisposable
    {
        private readonly List<string> logLines = new List<string>();

        public GhostChainWalkerTests()
        {
            RecordingStore.SuppressLogging = true;
            MilestoneStore.ResetForTesting();
            GameStateStore.SuppressLogging = true;
            ParsekLog.ResetTestOverrides();
            ParsekLog.SuppressLogging = false;
            ParsekLog.VerboseOverrideForTesting = true;
            ParsekLog.TestSinkForTesting = line => logLines.Add(line);
        }

        public void Dispose()
        {
            ParsekLog.ResetTestOverrides();
            ParsekLog.SuppressLogging = true;
            RecordingStore.SuppressLogging = true;
        }

        #region Helpers

        static RecordingTree MakeTree(string treeId, Recording[] recordings,
            BranchPoint[] branchPoints)
        {
            var tree = new RecordingTree
            {
                Id = treeId,
                RootRecordingId = recordings.Length > 0 ? recordings[0].RecordingId : ""
            };

            for (int i = 0; i < recordings.Length; i++)
            {
                recordings[i].TreeId = treeId;
                tree.Recordings[recordings[i].RecordingId] = recordings[i];
            }

            if (branchPoints != null)
            {
                for (int i = 0; i < branchPoints.Length; i++)
                    tree.BranchPoints.Add(branchPoints[i]);
            }

            return tree;
        }

        static Recording MakeRecording(string id, uint vesselPid,
            double startUT, double endUT,
            TerminalState? terminal = null,
            string parentBpId = null, string childBpId = null,
            string treeId = null)
        {
            var rec = new Recording
            {
                RecordingId = id,
                VesselPersistentId = vesselPid,
                ExplicitStartUT = startUT,
                ExplicitEndUT = endUT,
                TerminalStateValue = terminal,
                ParentBranchPointId = parentBpId,
                ChildBranchPointId = childBpId,
                TreeId = treeId,
                // Clear default Points list to avoid confusing StartUT/EndUT
                Points = new List<TrajectoryPoint>()
            };
            return rec;
        }

        static BranchPoint MakeBranchPoint(string id, BranchPointType type,
            double ut, uint targetVesselPid,
            string[] parentRecIds, string[] childRecIds)
        {
            var bp = new BranchPoint
            {
                Id = id,
                Type = type,
                UT = ut,
                TargetVesselPersistentId = targetVesselPid,
                ParentRecordingIds = new List<string>(parentRecIds),
                ChildRecordingIds = new List<string>(childRecIds)
            };
            return bp;
        }

        #endregion

        #region ComputeAllGhostChains — basic chain construction

        /// <summary>
        /// R1 docks A to S(PID=100). Tree has Dock BP with target=100.
        /// Chain: vessel=100, 1 link.
        /// Guards: basic chain construction.
        /// </summary>
        [Fact]
        public void SingleTree_SingleMerge_ClaimsVessel()
        {
            // R1 records vessel A (PID=50) docking to station S (PID=100)
            var r1 = MakeRecording("R1", 50, 1000, 1060, childBpId: "bp-dock");
            var r1Leaf = MakeRecording("R1-leaf", 100, 1060, 1120,
                parentBpId: "bp-dock");

            var dockBp = MakeBranchPoint("bp-dock", BranchPointType.Dock,
                1060, 100, new[] { "R1" }, new[] { "R1-leaf" });

            var tree = MakeTree("tree-1", new[] { r1, r1Leaf },
                new[] { dockBp });

            var chains = GhostChainWalker.ComputeAllGhostChains(
                new List<RecordingTree> { tree }, 900);

            Assert.Single(chains);
            Assert.True(chains.ContainsKey(100));
            var chain = chains[100];
            Assert.Equal((uint)100, chain.OriginalVesselPid);
            Assert.Single(chain.Links);
            Assert.Equal("MERGE", chain.Links[0].interactionType);
            Assert.Equal("tree-1", chain.Links[0].treeId);
            Assert.Equal(1060.0, chain.GhostStartUT); // earliest link UT, not rewindUT
            Assert.False(chain.IsTerminated);
        }

        /// <summary>
        /// R1 leaf has TerminalState.Destroyed. Chain terminated=true.
        /// Guards: terminated chains don't spawn.
        /// </summary>
        [Fact]
        public void SingleTree_DestructionTerminatesChain()
        {
            var r1 = MakeRecording("R1", 50, 1000, 1060, childBpId: "bp-dock");
            var r1Leaf = MakeRecording("R1-leaf", 100, 1060, 1120,
                terminal: TerminalState.Destroyed, parentBpId: "bp-dock");
            // Non-terminated leaf so tree isn't fully-terminated (#174 skip)
            var r1LeafB = MakeRecording("R1-leafB", 200, 1060, 1120,
                terminal: TerminalState.Landed, parentBpId: "bp-dock");

            var dockBp = MakeBranchPoint("bp-dock", BranchPointType.Dock,
                1060, 100, new[] { "R1" }, new[] { "R1-leaf", "R1-leafB" });

            var tree = MakeTree("tree-1", new[] { r1, r1Leaf, r1LeafB },
                new[] { dockBp });

            var chains = GhostChainWalker.ComputeAllGhostChains(
                new List<RecordingTree> { tree }, 900);

            Assert.Single(chains);
            Assert.True(chains[100].IsTerminated);
        }

        /// <summary>
        /// Tree1: R1 merges with S(100), R1 leaf has VesselPersistentId=100.
        /// Tree2: R2 merges with target=100.
        /// Chain extends to R2's leaf.
        /// Guards: PID-based cross-tree linking (THE critical feature).
        /// </summary>
        [Fact]
        public void CrossTree_TwoLinks_ChainsExtend()
        {
            // Tree1: R1 docks to S(100), resulting vessel keeps PID 100
            var r1 = MakeRecording("R1", 50, 1000, 1060, childBpId: "bp-dock1");
            var r1Leaf = MakeRecording("R1-leaf", 100, 1060, 1120,
                parentBpId: "bp-dock1");

            var dock1 = MakeBranchPoint("bp-dock1", BranchPointType.Dock,
                1060, 100, new[] { "R1" }, new[] { "R1-leaf" });

            var tree1 = MakeTree("tree-1", new[] { r1, r1Leaf },
                new[] { dock1 });

            // Tree2: R2 docks to the same vessel (now S+A, PID=100)
            var r2 = MakeRecording("R2", 60, 1200, 1260, childBpId: "bp-dock2");
            var r2Leaf = MakeRecording("R2-leaf", 100, 1260, 1320,
                parentBpId: "bp-dock2");

            var dock2 = MakeBranchPoint("bp-dock2", BranchPointType.Dock,
                1260, 100, new[] { "R2" }, new[] { "R2-leaf" });

            var tree2 = MakeTree("tree-2", new[] { r2, r2Leaf },
                new[] { dock2 });

            var chains = GhostChainWalker.ComputeAllGhostChains(
                new List<RecordingTree> { tree1, tree2 }, 900);

            // Should have a single chain for PID=100 (both claims merged)
            Assert.Single(chains);
            Assert.True(chains.ContainsKey(100));
            var chain = chains[100];
            Assert.Equal(2, chain.Links.Count);
            Assert.Equal("R2-leaf", chain.TipRecordingId);
            Assert.Equal(1320.0, chain.SpawnUT);
        }

        /// <summary>
        /// Two committed trees can both continue the same claimed vessel across an
        /// overlapping rewind window. The later claim must still extend the chain.
        /// Guards: overlapping continuations are not dropped as "ambiguous."
        /// </summary>
        [Fact]
        public void CrossTree_OverlappingHistoricalReuse_StillExtendsChain()
        {
            var r1 = MakeRecording("R1", 50, 1000, 1060, childBpId: "bp-dock1");
            var r1Leaf = MakeRecording("R1-leaf", 100, 1060, 1120,
                parentBpId: "bp-dock1");
            var dock1 = MakeBranchPoint("bp-dock1", BranchPointType.Dock,
                1060, 100, new[] { "R1" }, new[] { "R1-leaf" });
            var tree1 = MakeTree("tree-1", new[] { r1, r1Leaf }, new[] { dock1 });

            var r2 = MakeRecording("R2", 60, 1020, 1080, childBpId: "bp-dock2");
            var r2Leaf = MakeRecording("R2-leaf", 100, 1080, 1160,
                parentBpId: "bp-dock2");
            var dock2 = MakeBranchPoint("bp-dock2", BranchPointType.Dock,
                1080, 100, new[] { "R2" }, new[] { "R2-leaf" });
            var tree2 = MakeTree("tree-2", new[] { r2, r2Leaf }, new[] { dock2 });

            var chains = GhostChainWalker.ComputeAllGhostChains(
                new List<RecordingTree> { tree1, tree2 }, 900);

            Assert.Single(chains);
            Assert.True(chains.ContainsKey(100));
            var chain = chains[100];
            Assert.Equal(2, chain.Links.Count);
            Assert.Equal("R2-leaf", chain.TipRecordingId);
            Assert.Equal(1160.0, chain.SpawnUT);
        }

        /// <summary>
        /// Two rewind branches inside the same tree can both continue the same claimed
        /// vessel PID. The later branch must still extend the chain.
        /// Guards: branch-local overlap is not treated as self-owned history.
        /// </summary>
        [Fact]
        public void SameTree_OverlappingHistoricalReuse_StillExtendsChain()
        {
            var root = MakeRecording("root", 50, 1000, 1020, childBpId: "bp-split");

            var branchA = MakeRecording("branch-a", 60, 1020, 1060,
                parentBpId: "bp-split", childBpId: "bp-dock-a");
            var branchALeaf = MakeRecording("branch-a-leaf", 100, 1060, 1120,
                parentBpId: "bp-dock-a");

            var branchB = MakeRecording("branch-b", 70, 1020, 1080,
                parentBpId: "bp-split", childBpId: "bp-dock-b");
            var branchBLeaf = MakeRecording("branch-b-leaf", 100, 1080, 1160,
                parentBpId: "bp-dock-b");

            var splitBp = MakeBranchPoint("bp-split", BranchPointType.Breakup,
                1020, 0, new[] { "root" }, new[] { "branch-a", "branch-b" });
            var dockA = MakeBranchPoint("bp-dock-a", BranchPointType.Dock,
                1060, 100, new[] { "branch-a" }, new[] { "branch-a-leaf" });
            var dockB = MakeBranchPoint("bp-dock-b", BranchPointType.Dock,
                1080, 100, new[] { "branch-b" }, new[] { "branch-b-leaf" });

            var tree = MakeTree("tree-1",
                new[] { root, branchA, branchALeaf, branchB, branchBLeaf },
                new[] { splitBp, dockA, dockB });

            var chains = GhostChainWalker.ComputeAllGhostChains(
                new List<RecordingTree> { tree }, 900);

            Assert.Single(chains);
            Assert.True(chains.ContainsKey(100));
            var chain = chains[100];
            Assert.Equal(2, chain.Links.Count);
            Assert.Equal("branch-b-leaf", chain.TipRecordingId);
            Assert.Equal(1160.0, chain.SpawnUT);
        }

        /// <summary>
        /// Equal-time claims must still sort deterministically so later chain lookup does
        /// not depend on unstable List.Sort tie handling.
        /// Guards: same-UT links use a stable secondary key order.
        /// </summary>
        [Fact]
        public void EqualTimeClaims_SortDeterministically()
        {
            var aRec = MakeRecording("A-rec", 50, 1000, 1060, childBpId: "bp-a");
            var aLeaf = MakeRecording("A-leaf", 100, 1060, 1120, parentBpId: "bp-a");
            var aTree = MakeTree("tree-a", new[] { aRec, aLeaf },
                new[] { MakeBranchPoint("bp-a", BranchPointType.Dock, 1060, 100, new[] { "A-rec" }, new[] { "A-leaf" }) });

            var bRec = MakeRecording("B-rec", 60, 1000, 1060, childBpId: "bp-b");
            var bLeaf = MakeRecording("B-leaf", 100, 1060, 1140, parentBpId: "bp-b");
            var bTree = MakeTree("tree-b", new[] { bRec, bLeaf },
                new[] { MakeBranchPoint("bp-b", BranchPointType.Dock, 1060, 100, new[] { "B-rec" }, new[] { "B-leaf" }) });

            var chains = GhostChainWalker.ComputeAllGhostChains(
                new List<RecordingTree> { bTree, aTree }, 900);

            var chain = chains[100];
            Assert.Equal(2, chain.Links.Count);
            Assert.Equal("tree-a", chain.Links[0].treeId);
            Assert.Equal("tree-b", chain.Links[1].treeId);
        }

        /// <summary>
        /// R1 targets S1(100), R2 targets S2(200). Two independent chains.
        /// Guards: chains don't bleed.
        /// </summary>
        [Fact]
        public void IndependentChains_TwoVessels_SeparateChains()
        {
            var r1 = MakeRecording("R1", 50, 1000, 1060, childBpId: "bp-dock1");
            var r1Leaf = MakeRecording("R1-leaf", 100, 1060, 1120,
                parentBpId: "bp-dock1");
            var dock1 = MakeBranchPoint("bp-dock1", BranchPointType.Dock,
                1060, 100, new[] { "R1" }, new[] { "R1-leaf" });

            var r2 = MakeRecording("R2", 70, 1000, 1060, childBpId: "bp-dock2");
            var r2Leaf = MakeRecording("R2-leaf", 200, 1060, 1120,
                parentBpId: "bp-dock2");
            var dock2 = MakeBranchPoint("bp-dock2", BranchPointType.Dock,
                1060, 200, new[] { "R2" }, new[] { "R2-leaf" });

            var tree = MakeTree("tree-1",
                new[] { r1, r1Leaf, r2, r2Leaf },
                new[] { dock1, dock2 });

            var chains = GhostChainWalker.ComputeAllGhostChains(
                new List<RecordingTree> { tree }, 900);

            Assert.Equal(2, chains.Count);
            Assert.True(chains.ContainsKey(100));
            Assert.True(chains.ContainsKey(200));
            Assert.Single(chains[100].Links);
            Assert.Single(chains[200].Links);
        }

        /// <summary>
        /// R1 records combined vessel S+A(PID=100) undocking. Undock BP has target=100.
        /// SPLIT path uses ChildRecordingIds[0] as the claiming recording.
        /// Guards: SPLIT branch point chain construction.
        /// </summary>
        [Fact]
        public void SingleTree_UndockSplit_ClaimsVessel()
        {
            // R1 is the parent recording (vessel combined S+A, PID=50)
            // After undock, S (PID=100) splits off as a separate vessel
            var r1 = MakeRecording("R1", 50, 1000, 1060, childBpId: "bp-undock");
            var r1Child = MakeRecording("R1-child", 100, 1060, 1120,
                parentBpId: "bp-undock");

            var undockBp = MakeBranchPoint("bp-undock", BranchPointType.Undock,
                1060, 100, new[] { "R1" }, new[] { "R1-child" });

            var tree = MakeTree("tree-1", new[] { r1, r1Child },
                new[] { undockBp });

            var chains = GhostChainWalker.ComputeAllGhostChains(
                new List<RecordingTree> { tree }, 900);

            Assert.Single(chains);
            Assert.True(chains.ContainsKey(100));
            var chain = chains[100];
            Assert.Equal((uint)100, chain.OriginalVesselPid);
            Assert.Single(chain.Links);
            Assert.Equal("SPLIT", chain.Links[0].interactionType);
            Assert.Equal("R1-child", chain.Links[0].recordingId);
            Assert.Equal("tree-1", chain.Links[0].treeId);
            Assert.False(chain.IsTerminated);
        }

        /// <summary>
        /// S's background recording has a Destroyed PartEvent. Chain via BACKGROUND_EVENT.
        /// Guards: non-BranchPoint claiming.
        /// </summary>
        [Fact]
        public void BackgroundEventClaim_PartDestroyed()
        {
            // Root recording (vessel A, PID=50)
            var r1 = MakeRecording("R1", 50, 1000, 1120);

            // Background recording for station S (PID=100), has a part destroyed event
            var bgRec = MakeRecording("BG-S", 100, 1000, 1120);
            bgRec.PartEvents = new List<PartEvent>
            {
                new PartEvent
                {
                    ut = 1050,
                    partPersistentId = 999,
                    eventType = PartEventType.Destroyed,
                    partName = "solarPanel"
                }
            };

            var tree = MakeTree("tree-1", new[] { r1, bgRec }, null);

            var chains = GhostChainWalker.ComputeAllGhostChains(
                new List<RecordingTree> { tree }, 900);

            Assert.Single(chains);
            Assert.True(chains.ContainsKey(100));
            var chain = chains[100];
            Assert.Single(chain.Links);
            Assert.Equal("BACKGROUND_EVENT", chain.Links[0].interactionType);
            Assert.Equal("BG-S", chain.Links[0].recordingId);
        }

        /// <summary>
        /// A root-lineage recording can contain ghost-trigger events, but that does not
        /// make the tree claim its own vessel via BACKGROUND_EVENT.
        /// Guards: self/root recordings are never treated as background claims.
        /// </summary>
        [Fact]
        public void RootLineageRecording_WithTriggerEvents_DoesNotCreateBackgroundClaim()
        {
            var root = MakeRecording("R1", 50, 1000, 1120);
            root.PartEvents = new List<PartEvent>
            {
                new PartEvent
                {
                    ut = 1050,
                    partPersistentId = 123,
                    eventType = PartEventType.Destroyed,
                    partName = "panel"
                }
            };

            var tree = MakeTree("tree-1", new[] { root }, null);

            var chains = GhostChainWalker.ComputeAllGhostChains(
                new List<RecordingTree> { tree }, 900);

            Assert.Empty(chains);
        }

        /// <summary>
        /// Background recording with only cosmetic events (LightOn/LightOff) does NOT
        /// create a chain claim. Only ghosting-trigger events qualify.
        /// Guards: cosmetic-only background recordings don't ghost.
        /// </summary>
        [Fact]
        public void BackgroundRecording_CosmeticOnlyEvents_NoClaim()
        {
            // Root recording (vessel A, PID=50)
            var r1 = MakeRecording("R1", 50, 1000, 1120);

            // Background recording for station S (PID=100), only cosmetic events
            var bgRec = MakeRecording("BG-S", 100, 1000, 1120);
            bgRec.PartEvents = new List<PartEvent>
            {
                new PartEvent
                {
                    ut = 1020,
                    partPersistentId = 999,
                    eventType = PartEventType.LightOn,
                    partName = "spotLight"
                },
                new PartEvent
                {
                    ut = 1080,
                    partPersistentId = 999,
                    eventType = PartEventType.LightOff,
                    partName = "spotLight"
                }
            };

            var tree = MakeTree("tree-1", new[] { r1, bgRec }, null);

            var chains = GhostChainWalker.ComputeAllGhostChains(
                new List<RecordingTree> { tree }, 900);

            Assert.Empty(chains);
        }

        /// <summary>
        /// Tree with Launch BP only, no target PIDs. Empty dict.
        /// Guards: normal recordings don't ghost.
        /// </summary>
        [Fact]
        public void NoClaimsInTrees_ReturnsEmptyDict()
        {
            var r1 = MakeRecording("R1", 50, 1000, 1120);

            var launchBp = MakeBranchPoint("bp-launch", BranchPointType.Launch,
                1000, 0, new string[0], new[] { "R1" });

            var tree = MakeTree("tree-1", new[] { r1 }, new[] { launchBp });

            var chains = GhostChainWalker.ComputeAllGhostChains(
                new List<RecordingTree> { tree }, 900);

            Assert.Empty(chains);
        }

        /// <summary>
        /// Tip has TerminalState.Docked. NOT terminated — only Destroyed/Recovered terminate.
        /// Guards: Docked state does not terminate chain.
        /// </summary>
        [Fact]
        public void DockedTerminalState_DoesNotTerminateChain()
        {
            var r1 = MakeRecording("R1", 50, 1000, 1060, childBpId: "bp-dock");
            var r1Leaf = MakeRecording("R1-leaf", 100, 1060, 1120,
                terminal: TerminalState.Docked, parentBpId: "bp-dock");

            var dockBp = MakeBranchPoint("bp-dock", BranchPointType.Dock,
                1060, 100, new[] { "R1" }, new[] { "R1-leaf" });

            var tree = MakeTree("tree-1", new[] { r1, r1Leaf },
                new[] { dockBp });

            var chains = GhostChainWalker.ComputeAllGhostChains(
                new List<RecordingTree> { tree }, 900);

            Assert.Single(chains);
            Assert.False(chains[100].IsTerminated);
        }

        /// <summary>
        /// Tip has TerminalState.Recovered. Terminated.
        /// Guards: recovery handled.
        /// </summary>
        [Fact]
        public void RecoveryTerminatesChain()
        {
            var r1 = MakeRecording("R1", 50, 1000, 1060, childBpId: "bp-dock");
            var r1Leaf = MakeRecording("R1-leaf", 100, 1060, 1120,
                terminal: TerminalState.Recovered, parentBpId: "bp-dock");
            // Non-terminated leaf so tree isn't fully-terminated (#174 skip)
            var r1LeafB = MakeRecording("R1-leafB", 200, 1060, 1120,
                terminal: TerminalState.Orbiting, parentBpId: "bp-dock");

            var dockBp = MakeBranchPoint("bp-dock", BranchPointType.Dock,
                1060, 100, new[] { "R1" }, new[] { "R1-leaf", "R1-leafB" });

            var tree = MakeTree("tree-1", new[] { r1, r1Leaf, r1LeafB },
                new[] { dockBp });

            var chains = GhostChainWalker.ComputeAllGhostChains(
                new List<RecordingTree> { tree }, 900);

            Assert.True(chains[100].IsTerminated);
        }

        #endregion

        #region IsIntermediateChainLink

        /// <summary>
        /// Two-link chain. IsIntermediateChainLink(R1's rec) = true.
        /// Guards: intermediate detection.
        /// </summary>
        [Fact]
        public void IntermediateLink_SpawnSuppressed()
        {
            // Build a two-link chain via two trees
            var r1 = MakeRecording("R1", 50, 1000, 1060, childBpId: "bp-dock1");
            var r1Leaf = MakeRecording("R1-leaf", 100, 1060, 1120,
                parentBpId: "bp-dock1");
            var dock1 = MakeBranchPoint("bp-dock1", BranchPointType.Dock,
                1060, 100, new[] { "R1" }, new[] { "R1-leaf" });
            var tree1 = MakeTree("tree-1", new[] { r1, r1Leaf },
                new[] { dock1 });

            var r2 = MakeRecording("R2", 60, 1200, 1260, childBpId: "bp-dock2");
            var r2Leaf = MakeRecording("R2-leaf", 100, 1260, 1320,
                parentBpId: "bp-dock2");
            var dock2 = MakeBranchPoint("bp-dock2", BranchPointType.Dock,
                1260, 100, new[] { "R2" }, new[] { "R2-leaf" });
            var tree2 = MakeTree("tree-2", new[] { r2, r2Leaf },
                new[] { dock2 });

            var chains = GhostChainWalker.ComputeAllGhostChains(
                new List<RecordingTree> { tree1, tree2 }, 900);

            // R1 (the first link's recording) should be intermediate
            Assert.True(GhostChainWalker.IsIntermediateChainLink(chains, r1));
        }

        /// <summary>
        /// Same chain. IsIntermediateChainLink(R2's leaf) = false.
        /// Guards: tips are NOT suppressed.
        /// </summary>
        [Fact]
        public void ChainTip_SpawnNotSuppressed()
        {
            var r1 = MakeRecording("R1", 50, 1000, 1060, childBpId: "bp-dock1");
            var r1Leaf = MakeRecording("R1-leaf", 100, 1060, 1120,
                parentBpId: "bp-dock1");
            var dock1 = MakeBranchPoint("bp-dock1", BranchPointType.Dock,
                1060, 100, new[] { "R1" }, new[] { "R1-leaf" });
            var tree1 = MakeTree("tree-1", new[] { r1, r1Leaf },
                new[] { dock1 });

            var r2 = MakeRecording("R2", 60, 1200, 1260, childBpId: "bp-dock2");
            var r2Leaf = MakeRecording("R2-leaf", 100, 1260, 1320,
                parentBpId: "bp-dock2");
            var dock2 = MakeBranchPoint("bp-dock2", BranchPointType.Dock,
                1260, 100, new[] { "R2" }, new[] { "R2-leaf" });
            var tree2 = MakeTree("tree-2", new[] { r2, r2Leaf },
                new[] { dock2 });

            var chains = GhostChainWalker.ComputeAllGhostChains(
                new List<RecordingTree> { tree1, tree2 }, 900);

            // R2-leaf (the tip) should NOT be suppressed
            Assert.False(GhostChainWalker.IsIntermediateChainLink(chains, r2Leaf));
        }

        /// <summary>
        /// F7 / #976: two DISTINCT launches of the same craft (same baked pid 100, different launch
        /// guids) must NOT pool into one chain. Without the fix, the later launch's claim made the
        /// earlier launch's claiming recording look like an intermediate link (suppressing its spawn).
        /// </summary>
        [Fact]
        public void DistinctLaunchesSamePid_DoNotPool_PriorLaunchNotSuppressed()
        {
            const string guidA = "2b6e6a60d2c947489753371317fa067e";
            const string guidB = "a424011b746440baae6030e225c9de31";

            var r1 = MakeRecording("R1", 50, 1000, 1060, childBpId: "bp-dock1");
            var r1Leaf = MakeRecording("R1-leaf", 100, 1060, 1120, parentBpId: "bp-dock1");
            r1.RecordedVesselGuid = guidA;
            r1Leaf.RecordedVesselGuid = guidA; // launch A occupies pid 100 in tree 1
            var dock1 = MakeBranchPoint("bp-dock1", BranchPointType.Dock,
                1060, 100, new[] { "R1" }, new[] { "R1-leaf" });
            var tree1 = MakeTree("tree-1", new[] { r1, r1Leaf }, new[] { dock1 });

            var r2 = MakeRecording("R2", 60, 1200, 1260, childBpId: "bp-dock2");
            var r2Leaf = MakeRecording("R2-leaf", 100, 1260, 1320, parentBpId: "bp-dock2");
            r2.RecordedVesselGuid = guidB;
            r2Leaf.RecordedVesselGuid = guidB; // launch B occupies pid 100 in tree 2 (different launch)
            var dock2 = MakeBranchPoint("bp-dock2", BranchPointType.Dock,
                1260, 100, new[] { "R2" }, new[] { "R2-leaf" });
            var tree2 = MakeTree("tree-2", new[] { r2, r2Leaf }, new[] { dock2 });

            var chains = GhostChainWalker.ComputeAllGhostChains(
                new List<RecordingTree> { tree1, tree2 }, 900);

            // The pid-100 chain represents the latest launch (B); A's claim was dropped.
            Assert.Equal(guidB, chains[100].LaunchGuid);
            // R1 (launch A) is no longer pooled into launch B's chain, so it is not suppressed.
            Assert.False(GhostChainWalker.IsIntermediateChainLink(chains, r1));
            // Launch B's own tip is still not suppressed.
            Assert.False(GhostChainWalker.IsIntermediateChainLink(chains, r2Leaf));
        }

        /// <summary>
        /// Recording not in any chain. IsIntermediateChainLink = false.
        /// THE MOST CRITICAL TEST — if this fails, all existing spawn-at-end breaks.
        /// </summary>
        [Fact]
        public void StandaloneRecording_NotInChain_NotSuppressed()
        {
            // Build a chain for PID=100
            var r1 = MakeRecording("R1", 50, 1000, 1060, childBpId: "bp-dock");
            var r1Leaf = MakeRecording("R1-leaf", 100, 1060, 1120,
                parentBpId: "bp-dock");
            var dockBp = MakeBranchPoint("bp-dock", BranchPointType.Dock,
                1060, 100, new[] { "R1" }, new[] { "R1-leaf" });
            var tree = MakeTree("tree-1", new[] { r1, r1Leaf },
                new[] { dockBp });

            var chains = GhostChainWalker.ComputeAllGhostChains(
                new List<RecordingTree> { tree }, 900);

            // Standalone recording with PID=300 not in any chain
            var standalone = MakeRecording("standalone", 300, 2000, 2120);

            Assert.False(GhostChainWalker.IsIntermediateChainLink(chains, standalone));
        }

        #endregion

        #region FindChainForVessel

        /// <summary>
        /// Basic lookup.
        /// </summary>
        [Fact]
        public void FindChain_ExistingVessel_ReturnsChain()
        {
            var r1 = MakeRecording("R1", 50, 1000, 1060, childBpId: "bp-dock");
            var r1Leaf = MakeRecording("R1-leaf", 100, 1060, 1120,
                parentBpId: "bp-dock");
            var dockBp = MakeBranchPoint("bp-dock", BranchPointType.Dock,
                1060, 100, new[] { "R1" }, new[] { "R1-leaf" });
            var tree = MakeTree("tree-1", new[] { r1, r1Leaf },
                new[] { dockBp });

            var chains = GhostChainWalker.ComputeAllGhostChains(
                new List<RecordingTree> { tree }, 900);

            var found = GhostChainWalker.FindChainForVessel(chains, 100);

            Assert.NotNull(found);
            Assert.Equal((uint)100, found.OriginalVesselPid);
        }

        /// <summary>
        /// Not claimed.
        /// </summary>
        [Fact]
        public void FindChain_UnclaimedVessel_ReturnsNull()
        {
            var r1 = MakeRecording("R1", 50, 1000, 1060, childBpId: "bp-dock");
            var r1Leaf = MakeRecording("R1-leaf", 100, 1060, 1120,
                parentBpId: "bp-dock");
            var dockBp = MakeBranchPoint("bp-dock", BranchPointType.Dock,
                1060, 100, new[] { "R1" }, new[] { "R1-leaf" });
            var tree = MakeTree("tree-1", new[] { r1, r1Leaf },
                new[] { dockBp });

            var chains = GhostChainWalker.ComputeAllGhostChains(
                new List<RecordingTree> { tree }, 900);

            var found = GhostChainWalker.FindChainForVessel(chains, 999);

            Assert.Null(found);
        }

        #endregion

        #region Edge Cases

        /// <summary>
        /// No NPE on empty list.
        /// </summary>
        [Fact]
        public void EmptyCommittedTrees_ReturnsEmptyDict()
        {
            var chains = GhostChainWalker.ComputeAllGhostChains(
                new List<RecordingTree>(), 900);

            Assert.NotNull(chains);
            Assert.Empty(chains);
        }

        /// <summary>
        /// Null safety.
        /// </summary>
        [Fact]
        public void NullCommittedTrees_ReturnsEmptyDict()
        {
            var chains = GhostChainWalker.ComputeAllGhostChains(null, 900);

            Assert.NotNull(chains);
            Assert.Empty(chains);
        }

        /// <summary>
        /// Target=0 means internal, not external.
        /// </summary>
        [Fact]
        public void BranchPointWithZeroTargetPid_Ignored()
        {
            var r1 = MakeRecording("R1", 50, 1000, 1060, childBpId: "bp-dock");
            var r1Leaf = MakeRecording("R1-leaf", 50, 1060, 1120,
                parentBpId: "bp-dock");

            // Dock BP with target PID = 0 (internal dock, not external vessel)
            var dockBp = MakeBranchPoint("bp-dock", BranchPointType.Dock,
                1060, 0, new[] { "R1" }, new[] { "R1-leaf" });

            var tree = MakeTree("tree-1", new[] { r1, r1Leaf },
                new[] { dockBp });

            var chains = GhostChainWalker.ComputeAllGhostChains(
                new List<RecordingTree> { tree }, 900);

            Assert.Empty(chains);
        }

        #endregion

        #region Log Assertion Tests

        /// <summary>
        /// Verify log contains "claimed by tree" for each merge.
        /// </summary>
        [Fact]
        public void LogsClaim_ForEachMerge()
        {
            logLines.Clear();

            var r1 = MakeRecording("R1", 50, 1000, 1060, childBpId: "bp-dock");
            var r1Leaf = MakeRecording("R1-leaf", 100, 1060, 1120,
                parentBpId: "bp-dock");
            var dockBp = MakeBranchPoint("bp-dock", BranchPointType.Dock,
                1060, 100, new[] { "R1" }, new[] { "R1-leaf" });
            var tree = MakeTree("tree-1", new[] { r1, r1Leaf },
                new[] { dockBp });

            GhostChainWalker.ComputeAllGhostChains(
                new List<RecordingTree> { tree }, 900);

            Assert.Contains(logLines, l =>
                l.Contains("[ChainWalker]") && l.Contains("claimed by tree=tree-1")
                && l.Contains("PID=100"));
        }

        /// <summary>
        /// Verify log contains "Chain built" with correct fields.
        /// </summary>
        [Fact]
        public void LogsChainBuilt_WithCorrectFields()
        {
            logLines.Clear();

            var r1 = MakeRecording("R1", 50, 1000, 1060, childBpId: "bp-dock");
            var r1Leaf = MakeRecording("R1-leaf", 100, 1060, 1120,
                parentBpId: "bp-dock");
            var dockBp = MakeBranchPoint("bp-dock", BranchPointType.Dock,
                1060, 100, new[] { "R1" }, new[] { "R1-leaf" });
            var tree = MakeTree("tree-1", new[] { r1, r1Leaf },
                new[] { dockBp });

            GhostChainWalker.ComputeAllGhostChains(
                new List<RecordingTree> { tree }, 900);

            Assert.Contains(logLines, l =>
                l.Contains("[ChainWalker]") && l.Contains("Chain built")
                && l.Contains("vessel=100") && l.Contains("links=1"));
        }

        /// <summary>
        /// Verify "No claims found" when empty.
        /// </summary>
        [Fact]
        public void LogsNoClaims_WhenEmpty()
        {
            logLines.Clear();

            var r1 = MakeRecording("R1", 50, 1000, 1120);
            var tree = MakeTree("tree-1", new[] { r1 }, null);

            GhostChainWalker.ComputeAllGhostChains(
                new List<RecordingTree> { tree }, 900);

            Assert.Contains(logLines, l =>
                l.Contains("[ChainWalker]") && l.Contains("No claims found"));
        }

        /// <summary>
        /// Regression: per-frame callers (e.g. ParsekTrackingStation.RefreshGhostActionCache)
        /// invoke ComputeAllGhostChains every Update tick. Every diagnostic in the
        /// chain-walk path — claim, chain-built, walk-step, walk-reached-leaf,
        /// terminate, claims summary, has-ghosting-trigger — must coalesce silently
        /// when the input is stable. Counts every flavor of ChainWalker line, not
        /// just the leaf summary, so per-step walk diagnostics can't silently slip
        /// back into the per-frame path.
        /// </summary>
        [Fact]
        public void RepeatedCalls_StableInput_DoNotRespamDiagnostics()
        {
            // Multi-step chain: R1 → R1-mid → R1-leaf so WalkToLeaf takes >1 step.
            var r1 = MakeRecording("R1", 50, 1000, 1060, childBpId: "bp-dock");
            var r1Mid = MakeRecording("R1-mid", 100, 1060, 1090,
                parentBpId: "bp-dock", childBpId: "bp-split");
            var r1Leaf = MakeRecording("R1-leaf", 100, 1090, 1120,
                terminal: TerminalState.Destroyed, parentBpId: "bp-split");
            var r1LeafB = MakeRecording("R1-leafB", 200, 1090, 1120,
                terminal: TerminalState.Landed, parentBpId: "bp-split");
            var dockBp = MakeBranchPoint("bp-dock", BranchPointType.Dock,
                1060, 100, new[] { "R1" }, new[] { "R1-mid" });
            var splitBp = MakeBranchPoint("bp-split", BranchPointType.Breakup,
                1090, 0, new[] { "R1-mid" }, new[] { "R1-leaf", "R1-leafB" });
            var tree = MakeTree("tree-1", new[] { r1, r1Mid, r1Leaf, r1LeafB },
                new[] { dockBp, splitBp });
            var trees = new List<RecordingTree> { tree };

            // Warm-up call seeds VerboseOnChange state and emits each diagnostic once.
            GhostChainWalker.ComputeAllGhostChains(trees, 900);
            logLines.Clear();

            // Subsequent calls with identical input must emit zero new lines for any
            // of the per-frame-spammy diagnostics. Suppressed counters absorb the
            // repeats; only the next genuine state flip would re-emit.
            for (int i = 0; i < 8; i++)
                GhostChainWalker.ComputeAllGhostChains(trees, 900);

            int spamCount = 0;
            foreach (var l in logLines)
            {
                if (!l.Contains("[ChainWalker]")) continue;
                if (l.Contains("claimed by tree=")) spamCount++;
                else if (l.Contains("Chain built:")) spamCount++;
                else if (l.Contains("WalkToLeaf: reached leaf=")) spamCount++;
                else if (l.Contains("WalkToLeaf: step ")) spamCount++;
                else if (l.Contains("ResolveTermination:") && l.Contains("marked terminated")) spamCount++;
                else if (l.Contains("Found claims for")) spamCount++;
                else if (l.Contains("HasGhostingTriggerEvents:")) spamCount++;
            }

            Assert.Equal(0, spamCount);
        }

        /// <summary>
        /// Regression: per-frame callers also hit the no-claim path in saves with
        /// no chain claims yet (e.g. fresh sandbox with one selected ghost). The
        /// "No claims found" and "No committed trees" summaries must coalesce.
        /// </summary>
        [Fact]
        public void RepeatedCalls_NoClaims_DoNotRespamSummary()
        {
            // Tree with no ghosting-trigger events and no claiming branch points.
            var r1 = MakeRecording("R1", 50, 1000, 1120);
            var tree = MakeTree("tree-1", new[] { r1 }, null);
            var trees = new List<RecordingTree> { tree };

            GhostChainWalker.ComputeAllGhostChains(trees, 900);
            logLines.Clear();

            for (int i = 0; i < 8; i++)
                GhostChainWalker.ComputeAllGhostChains(trees, 900);

            int spamCount = 0;
            foreach (var l in logLines)
            {
                if (!l.Contains("[ChainWalker]")) continue;
                if (l.Contains("No claims found in")) spamCount++;
                else if (l.Contains("No committed trees")) spamCount++;
                else if (l.Contains("HasGhostingTriggerEvents:")) spamCount++;
            }

            Assert.Equal(0, spamCount);

            // And the empty-input path is also coalesced.
            var empty = new List<RecordingTree>();
            GhostChainWalker.ComputeAllGhostChains(empty, 900);
            logLines.Clear();

            for (int i = 0; i < 8; i++)
                GhostChainWalker.ComputeAllGhostChains(empty, 900);

            Assert.DoesNotContain(logLines, l =>
                l.Contains("[ChainWalker]") && l.Contains("No committed trees"));
        }

        /// <summary>
        /// Regression: a chain that spans two trees via PID-based linking
        /// (CrossTree_TwoLinks_ChainsExtend shape) hits the cross-tree merge
        /// path on every ComputeAllGhostChains call. The "Cross-tree link"
        /// per-merge line and the "MergeCrossTreeLinks: absorbed N chain(s)"
        /// summary must coalesce; otherwise a selected ghost whose chain spans
        /// trees re-emits both lines per frame.
        /// </summary>
        [Fact]
        public void RepeatedCalls_CrossTreeLinkedChain_DoNotRespamMergeLines()
        {
            // Tree1: R1 docks to S(100), resulting vessel keeps PID 100.
            var r1 = MakeRecording("R1", 50, 1000, 1060, childBpId: "bp-dock1");
            var r1Leaf = MakeRecording("R1-leaf", 100, 1060, 1120,
                parentBpId: "bp-dock1");
            var dock1 = MakeBranchPoint("bp-dock1", BranchPointType.Dock,
                1060, 100, new[] { "R1" }, new[] { "R1-leaf" });
            var tree1 = MakeTree("tree-1", new[] { r1, r1Leaf },
                new[] { dock1 });

            // Tree2: R2 docks to the same vessel (PID 100).
            var r2 = MakeRecording("R2", 60, 1200, 1260, childBpId: "bp-dock2");
            var r2Leaf = MakeRecording("R2-leaf", 100, 1260, 1320,
                parentBpId: "bp-dock2");
            var dock2 = MakeBranchPoint("bp-dock2", BranchPointType.Dock,
                1260, 100, new[] { "R2" }, new[] { "R2-leaf" });
            var tree2 = MakeTree("tree-2", new[] { r2, r2Leaf },
                new[] { dock2 });

            var trees = new List<RecordingTree> { tree1, tree2 };

            GhostChainWalker.ComputeAllGhostChains(trees, 900);
            logLines.Clear();

            for (int i = 0; i < 8; i++)
                GhostChainWalker.ComputeAllGhostChains(trees, 900);

            int respam = 0;
            foreach (var l in logLines)
            {
                if (!l.Contains("[ChainWalker]")) continue;
                if (l.Contains("Cross-tree link:") && l.Contains("merged with chain"))
                    respam++;
                else if (l.Contains("MergeCrossTreeLinks: absorbed"))
                    respam++;
            }

            Assert.Equal(0, respam);
        }

        /// <summary>
        /// Regression: when multiple branch points claim the same vessel PID in
        /// the same tree, the per-claim VerboseOnChange identity must scope to
        /// the individual claim (bp.Id / rec.RecordingId), not just the
        /// (pid, treeId) pair. Otherwise the two claims share an identity slot
        /// and their differing state keys ping-pong, re-emitting on every frame.
        /// </summary>
        [Fact]
        public void RepeatedCalls_MultipleClaimsSamePidSameTree_DoNotRespam()
        {
            // Same tree, two Dock branch points, both claiming PID=100.
            var root = MakeRecording("root", 50, 1000, 1020, childBpId: "bp-split");
            var branchA = MakeRecording("branch-a", 60, 1020, 1060,
                parentBpId: "bp-split", childBpId: "bp-dock-a");
            var branchALeaf = MakeRecording("branch-a-leaf", 100, 1060, 1120,
                parentBpId: "bp-dock-a");
            var branchB = MakeRecording("branch-b", 70, 1020, 1080,
                parentBpId: "bp-split", childBpId: "bp-dock-b");
            var branchBLeaf = MakeRecording("branch-b-leaf", 100, 1080, 1160,
                parentBpId: "bp-dock-b");

            var splitBp = MakeBranchPoint("bp-split", BranchPointType.Breakup,
                1020, 0, new[] { "root" }, new[] { "branch-a", "branch-b" });
            var dockA = MakeBranchPoint("bp-dock-a", BranchPointType.Dock,
                1060, 100, new[] { "branch-a" }, new[] { "branch-a-leaf" });
            var dockB = MakeBranchPoint("bp-dock-b", BranchPointType.Dock,
                1080, 100, new[] { "branch-b" }, new[] { "branch-b-leaf" });

            var tree = MakeTree("tree-1",
                new[] { root, branchA, branchALeaf, branchB, branchBLeaf },
                new[] { splitBp, dockA, dockB });
            var trees = new List<RecordingTree> { tree };

            GhostChainWalker.ComputeAllGhostChains(trees, 900);
            logLines.Clear();

            for (int i = 0; i < 8; i++)
                GhostChainWalker.ComputeAllGhostChains(trees, 900);

            int respam = 0;
            foreach (var l in logLines)
            {
                if (l.Contains("[ChainWalker]") && l.Contains("claimed by tree="))
                    respam++;
            }

            Assert.Equal(0, respam);
        }

        #endregion

        #region IsIntermediateChainLink — null/empty safety

        [Fact]
        public void IsIntermediateChainLink_NullChains_ReturnsFalse()
        {
            var rec = MakeRecording("R1", 50, 1000, 1060);
            Assert.False(GhostChainWalker.IsIntermediateChainLink(null, rec));
        }

        [Fact]
        public void IsIntermediateChainLink_EmptyChains_ReturnsFalse()
        {
            var rec = MakeRecording("R1", 50, 1000, 1060);
            Assert.False(GhostChainWalker.IsIntermediateChainLink(
                new Dictionary<uint, GhostChain>(), rec));
        }

        [Fact]
        public void IsIntermediateChainLink_NullRecording_ReturnsFalse()
        {
            var chains = new Dictionary<uint, GhostChain>();
            chains[100] = new GhostChain { OriginalVesselPid = 100 };
            Assert.False(GhostChainWalker.IsIntermediateChainLink(chains, null));
        }

        #endregion

        #region Cross-tree cycle detection

        /// <summary>
        /// Two chains 100 -> 200 where chain 200's tip is its own vessel (200): after the
        /// merge the walk reaches the merged chain's own key. That is the normal end of a
        /// successful merge and must not read as a cycle (no Warn), while the merge itself
        /// still happens.
        /// </summary>
        [Fact]
        public void MergeCrossTreeLinks_MergedChainEndsOnOwnVessel_NoCycleWarn()
        {
            // Tree1 claims vessel 100 and leaves the merged vessel carrying PID 200.
            var r1 = MakeRecording("R1", 50, 1000, 1060, childBpId: "bp-dock1");
            var r1Leaf = MakeRecording("R1-leaf", 200, 1060, 1120,
                parentBpId: "bp-dock1");
            var dock1 = MakeBranchPoint("bp-dock1", BranchPointType.Dock,
                1060, 100, new[] { "R1" }, new[] { "R1-leaf" });
            var tree1 = MakeTree("tree-1", new[] { r1, r1Leaf }, new[] { dock1 });

            // Tree2 claims vessel 200 and its tip stays vessel 200.
            var r2 = MakeRecording("R2", 60, 1200, 1260, childBpId: "bp-dock2");
            var r2Leaf = MakeRecording("R2-leaf", 200, 1260, 1320,
                parentBpId: "bp-dock2");
            var dock2 = MakeBranchPoint("bp-dock2", BranchPointType.Dock,
                1260, 200, new[] { "R2" }, new[] { "R2-leaf" });
            var tree2 = MakeTree("tree-2", new[] { r2, r2Leaf }, new[] { dock2 });

            var chains = GhostChainWalker.ComputeAllGhostChains(
                new List<RecordingTree> { tree1, tree2 }, 900);

            Assert.Single(chains);
            Assert.True(chains.ContainsKey(100));
            Assert.Equal("R2-leaf", chains[100].TipRecordingId);
            Assert.Equal(2, chains[100].Links.Count);
            Assert.DoesNotContain(logLines, l =>
                l.Contains("[WARN]") && l.Contains("Cross-tree link cycle detected"));
            Assert.Contains(logLines, l =>
                l.Contains("[ChainWalker]")
                && l.Contains("Cross-tree link walk ended: vessel=100 merged chain for vessel=200")
                && l.Contains("ends on its own vessel (tip=R2-leaf)"));
        }

        [Theory]
        [InlineData(0u, 200u, false)]   // nothing merged yet
        [InlineData(200u, 200u, true)]  // merged chain's tip is its own vessel
        [InlineData(300u, 200u, false)] // tip is an earlier vessel: a genuine cycle
        public void IsMergedChainOwnTipExit_Decides(uint lastMergedPid, uint tipPid, bool expected)
        {
            Assert.Equal(expected, GhostChainWalker.IsMergedChainOwnTipExit(lastMergedPid, tipPid));
        }

        /// <summary>
        /// Three chains linked 100 -> 200 -> 300 -> 200: the cycle does NOT include the
        /// walk origin, so the tipVesselPid == originPid short-circuit cannot see it and
        /// the per-walk chainVisited set is the only thing that ends the walk. The walk
        /// runs from ParsekTrackingStation.RefreshGhostActionCache every Update, so a
        /// missed break is a frozen game, not a wrong ghost.
        /// </summary>
        [Fact]
        public void MergeCrossTreeLinks_TwoChainsPointingAtEachOther_BreaksCycleAndWarns()
        {
            // Tree1 claims vessel 100 and leaves the merged vessel carrying PID 200.
            var r1 = MakeRecording("R1", 50, 1000, 1060, childBpId: "bp-dock1");
            var r1Leaf = MakeRecording("R1-leaf", 200, 1060, 1120,
                parentBpId: "bp-dock1");
            var dock1 = MakeBranchPoint("bp-dock1", BranchPointType.Dock,
                1060, 100, new[] { "R1" }, new[] { "R1-leaf" });
            var tree1 = MakeTree("tree-1", new[] { r1, r1Leaf }, new[] { dock1 });

            // Tree2 claims vessel 200 and leaves the merged vessel carrying PID 300.
            var r2 = MakeRecording("R2", 60, 1200, 1260, childBpId: "bp-dock2");
            var r2Leaf = MakeRecording("R2-leaf", 300, 1260, 1320,
                parentBpId: "bp-dock2");
            var dock2 = MakeBranchPoint("bp-dock2", BranchPointType.Dock,
                1260, 200, new[] { "R2" }, new[] { "R2-leaf" });
            var tree2 = MakeTree("tree-2", new[] { r2, r2Leaf }, new[] { dock2 });

            // Tree3 claims vessel 300 and leaves the merged vessel carrying PID 200
            // again - closing the 200 -> 300 -> 200 loop.
            var r3 = MakeRecording("R3", 70, 1400, 1460, childBpId: "bp-dock3");
            var r3Leaf = MakeRecording("R3-leaf", 200, 1460, 1520,
                parentBpId: "bp-dock3");
            var dock3 = MakeBranchPoint("bp-dock3", BranchPointType.Dock,
                1460, 300, new[] { "R3" }, new[] { "R3-leaf" });
            var tree3 = MakeTree("tree-3", new[] { r3, r3Leaf }, new[] { dock3 });

            // Bounded: without the break the walk never returns, and an unbounded call
            // would stall the whole run instead of failing. Ten seconds is orders of
            // magnitude above the real cost (three chains, microseconds). The log sink is
            // ThreadStatic, so the walk installs its own on the worker thread and the
            // captured lines come back through a locked list.
            Dictionary<uint, GhostChain> chains = null;
            var walkLines = new List<string>();
            var walk = System.Threading.Tasks.Task.Run(() =>
            {
                ParsekLog.TestSinkForTesting = line =>
                {
                    lock (walkLines) walkLines.Add(line);
                };
                try
                {
                    chains = GhostChainWalker.ComputeAllGhostChains(
                        new List<RecordingTree> { tree1, tree2, tree3 }, 900);
                }
                finally
                {
                    ParsekLog.ResetTestOverrides();
                }
            });
            Assert.True(walk.Wait(TimeSpan.FromSeconds(10)),
                "the cross-tree link walk did not terminate: the cycle guard is gone");

            Assert.NotNull(chains);
            Assert.Contains(walkLines, l =>
                l.Contains("[ChainWalker]")
                && l.Contains("Cross-tree link cycle detected: vessel=200 already visited"));
            // The walk stops at the repeat: vessel 200 is absorbed exactly once, so the
            // merged chain cannot accumulate the loop's links over and over.
            Assert.True(chains.ContainsKey(100));
            Assert.Equal(3, chains[100].Links.Count);
        }

        #endregion

        #region FindChainForVessel — null safety

        [Fact]
        public void FindChainForVessel_NullChains_ReturnsNull()
        {
            Assert.Null(GhostChainWalker.FindChainForVessel(null, 100));
        }

        #endregion

        #region GetRootLineageVesselPids — chain following

        [Fact]
        public void GetRootLineageVesselPids_FollowsChainLinks()
        {
            // Root recording was split by the optimizer into 2 chain segments.
            // The ChildBranchPointId is on the second segment.
            // GetRootLineageVesselPids must follow chain links to reach the BP
            // and include child vessel PIDs in the lineage.
            var rootFirst = MakeRecording("root_first", 1000, 17000, 17030);
            rootFirst.ChainId = "chain_001";
            rootFirst.ChainIndex = 0;
            rootFirst.ChainBranch = 0;
            // No ChildBranchPointId on first half (moved to second)

            var rootSecond = MakeRecording("root_second", 1000, 17030, 17060,
                childBpId: "bp_staging");
            rootSecond.ChainId = "chain_001";
            rootSecond.ChainIndex = 1;
            rootSecond.ChainBranch = 0;

            var debris = MakeRecording("debris", 2000, 17060, 17100,
                parentBpId: "bp_staging",
                terminal: TerminalState.Destroyed);

            var bp = MakeBranchPoint("bp_staging", BranchPointType.JointBreak,
                17060, 0,
                new[] { "root_second" }, new[] { "debris" });

            var tree = MakeTree("tree_chain", new[] { rootFirst, rootSecond, debris },
                new[] { bp });

            var pids = GhostChainWalker.GetRootLineageVesselPids(tree);

            // Should include both root PID and debris PID (reached via chain + BP)
            Assert.Contains((uint)1000, pids);
            Assert.Contains((uint)2000, pids);
        }

        [Fact]
        public void GetRootLineageVesselPids_NoChain_StillFollowsBP()
        {
            // Root recording with direct ChildBranchPointId (no chain split).
            // Should still work as before.
            var root = MakeRecording("root", 1000, 17000, 17060,
                childBpId: "bp_staging");

            var stage = MakeRecording("stage", 3000, 17060, 17120,
                parentBpId: "bp_staging",
                terminal: TerminalState.Destroyed);

            var bp = MakeBranchPoint("bp_staging", BranchPointType.JointBreak,
                17060, 0,
                new[] { "root" }, new[] { "stage" });

            var tree = MakeTree("tree_nobp", new[] { root, stage }, new[] { bp });

            var pids = GhostChainWalker.GetRootLineageVesselPids(tree);

            Assert.Contains((uint)1000, pids);
            Assert.Contains((uint)3000, pids);
        }

        #endregion

        #region Claimed-vessel identity through dock and undock (CHAIN-WALK-FOLLOWS-DOMINANT-DOCK-PARTNER)

        // Part persistentIds of the two vessels in the dock / undock shapes below.
        static readonly uint[] TransportParts = { 1, 2, 3 };
        static readonly uint[] StationParts = { 11, 12 };

        static ConfigNode MakeSnapshot(params uint[] partPids)
        {
            var vessel = new ConfigNode("VESSEL");
            vessel.AddValue("root", "0");
            for (int i = 0; i < partPids.Length; i++)
            {
                ConfigNode part = vessel.AddNode("PART");
                part.AddValue("persistentId",
                    partPids[i].ToString(System.Globalization.CultureInfo.InvariantCulture));
            }
            return vessel;
        }

        static uint[] Concat(uint[] a, uint[] b)
        {
            var all = new uint[a.Length + b.Length];
            a.CopyTo(all, 0);
            b.CopyTo(all, a.Length);
            return all;
        }

        /// <summary>
        /// The flying vessel F (pid <paramref name="flyingPid"/>, parts <paramref name="flyingParts"/>)
        /// docks to the foreign vessel C (pid <paramref name="claimedPid"/>, parts
        /// <paramref name="claimedParts"/>), which the Dock claims. The merged recording keeps
        /// <paramref name="mergedPid"/> (the dominant vessel's pid); on undock the half that
        /// was dominant keeps that pid and the other half departs with
        /// <paramref name="departingPid"/>. Undock children: "F-half" first (the flying
        /// vessel stays active), "C-half" second.
        /// </summary>
        static RecordingTree DockUndockTree(
            uint flyingPid, uint[] flyingParts, uint claimedPid, uint[] claimedParts,
            uint mergedPid, uint departingPid,
            TerminalState flyingHalfTerminal, TerminalState claimedHalfTerminal,
            bool withSnapshots = true)
        {
            var f = MakeRecording("F", flyingPid, 1000, 1060, childBpId: "bp-dock");
            var m = MakeRecording("M", mergedPid, 1060, 1100,
                parentBpId: "bp-dock", childBpId: "bp-undock");
            uint flyingHalfPid = mergedPid == flyingPid ? flyingPid : departingPid;
            uint claimedHalfPid = mergedPid == claimedPid ? claimedPid : departingPid;
            var fHalf = MakeRecording("F-half", flyingHalfPid, 1100, 1200,
                terminal: flyingHalfTerminal, parentBpId: "bp-undock");
            var cHalf = MakeRecording("C-half", claimedHalfPid, 1100, 1150,
                terminal: claimedHalfTerminal, parentBpId: "bp-undock");

            if (withSnapshots)
            {
                // The flying vessel's start state still carried a stage it later dropped.
                f.GhostVisualSnapshot = MakeSnapshot(Concat(flyingParts, new uint[] { 99 }));
                f.VesselSnapshot = MakeSnapshot(flyingParts);
                m.VesselSnapshot = MakeSnapshot(Concat(flyingParts, claimedParts));
                fHalf.VesselSnapshot = MakeSnapshot(flyingParts);
                cHalf.VesselSnapshot = MakeSnapshot(claimedParts);
            }

            var dockBp = MakeBranchPoint("bp-dock", BranchPointType.Dock,
                1060, claimedPid, new[] { "F" }, new[] { "M" });
            var undockBp = MakeBranchPoint("bp-undock", BranchPointType.Undock,
                1100, 0, new[] { "M" }, new[] { "F-half", "C-half" });

            return MakeTree("tree-dock", new[] { f, m, fHalf, cHalf },
                new[] { dockBp, undockBp });
        }

        /// <summary>
        /// The defect: a heavier transport (pid 50) docks to a foreign station (pid 100), so
        /// the merged vessel keeps the transport's pid, and on undock the station half gets a
        /// new pid (77). The station's chain tip must be the station half, found by its parts.
        /// </summary>
        [Fact]
        public void TransportDominantDockThenUndock_TipIsStationHalf()
        {
            var tree = DockUndockTree(50, TransportParts, 100, StationParts,
                mergedPid: 50, departingPid: 77,
                flyingHalfTerminal: TerminalState.Orbiting,
                claimedHalfTerminal: TerminalState.Orbiting);

            var chains = GhostChainWalker.ComputeAllGhostChains(
                new List<RecordingTree> { tree }, 900);

            Assert.True(chains.ContainsKey(100));
            Assert.Equal("C-half", chains[100].TipRecordingId);
            Assert.Equal(1150.0, chains[100].SpawnUT);
            Assert.False(chains[100].IsTerminated);
            Assert.Contains(logLines, l => l.Contains("[ChainWalker]")
                && l.Contains("part identity source=merged-minus-partner") && l.Contains("parts=2"));
            Assert.Contains(logLines, l => l.Contains("[ChainWalker]")
                && l.Contains("WalkToLeaf: step") && l.Contains("child=C-half")
                && l.Contains("rule=claimed-parts"));
        }

        /// <summary>
        /// The duplicate: in the transport-dominant shape the transport half is later
        /// recovered. The station's chain must not count as terminated (that skipped the
        /// station's ghosting and let the new-pid station half spawn next to the real
        /// station), and neither half is an intermediate link.
        /// </summary>
        [Fact]
        public void TransportDominant_TransportHalfRecovered_StationChainNotTerminated()
        {
            var tree = DockUndockTree(50, TransportParts, 100, StationParts,
                mergedPid: 50, departingPid: 77,
                flyingHalfTerminal: TerminalState.Recovered,
                claimedHalfTerminal: TerminalState.Orbiting);

            var chains = GhostChainWalker.ComputeAllGhostChains(
                new List<RecordingTree> { tree }, 900);

            Assert.True(chains.ContainsKey(100));
            Assert.Equal("C-half", chains[100].TipRecordingId);
            Assert.False(chains[100].IsTerminated);
            Assert.False(GhostChainWalker.IsIntermediateChainLink(chains, tree.Recordings["C-half"]));
            Assert.False(GhostChainWalker.IsIntermediateChainLink(chains, tree.Recordings["F-half"]));
        }

        /// <summary>
        /// Mirror: the station half itself ends Destroyed in the transport-dominant shape.
        /// The station's chain terminates on its own ending, not the transport's.
        /// </summary>
        [Fact]
        public void TransportDominant_StationHalfDestroyed_ChainTerminated()
        {
            var tree = DockUndockTree(50, TransportParts, 100, StationParts,
                mergedPid: 50, departingPid: 77,
                flyingHalfTerminal: TerminalState.Orbiting,
                claimedHalfTerminal: TerminalState.Destroyed);

            var chains = GhostChainWalker.ComputeAllGhostChains(
                new List<RecordingTree> { tree }, 900);

            Assert.Equal("C-half", chains[100].TipRecordingId);
            Assert.True(chains[100].IsTerminated);
        }

        /// <summary>
        /// Mirror (the bdock-recorded shape): the station outweighs the transport, so the
        /// merged vessel and the station half keep the station's pid and the transport half
        /// departs with a new pid. Unchanged: the tip is the station half, with or without
        /// part snapshots.
        /// </summary>
        [Theory]
        [InlineData(true)]
        [InlineData(false)]
        public void StationDominantDockThenUndock_TipIsStationHalf(bool withSnapshots)
        {
            var tree = DockUndockTree(50, TransportParts, 100, StationParts,
                mergedPid: 100, departingPid: 88,
                flyingHalfTerminal: TerminalState.Recovered,
                claimedHalfTerminal: TerminalState.Orbiting,
                withSnapshots: withSnapshots);

            var chains = GhostChainWalker.ComputeAllGhostChains(
                new List<RecordingTree> { tree }, 900);

            Assert.Equal("C-half", chains[100].TipRecordingId);
            Assert.Equal((uint)100, tree.Recordings["C-half"].VesselPersistentId);
            Assert.False(chains[100].IsTerminated);
        }

        /// <summary>
        /// Mirror: the claimed vessel is the TRANSPORT (pid 50), docked to by a flying
        /// station (pid 100) it outweighs. The walk must still follow the transport half,
        /// which kept its pid (the same answer the pid rule gave).
        /// </summary>
        [Fact]
        public void ClaimedTransportDominant_TipIsTransportHalf()
        {
            var tree = DockUndockTree(100, StationParts, 50, TransportParts,
                mergedPid: 50, departingPid: 77,
                flyingHalfTerminal: TerminalState.Orbiting,
                claimedHalfTerminal: TerminalState.Orbiting);

            var chains = GhostChainWalker.ComputeAllGhostChains(
                new List<RecordingTree> { tree }, 900);

            Assert.True(chains.ContainsKey(50));
            Assert.Equal("C-half", chains[50].TipRecordingId);
            Assert.Equal((uint)50, tree.Recordings["C-half"].VesselPersistentId);
        }

        /// <summary>
        /// The defect seen from the other side: the claimed transport (pid 50) is the
        /// LIGHTER partner of the flying station (pid 100), so the merged vessel keeps the
        /// station's pid and the transport half departs with a new pid (88). The pid rule
        /// followed the flying station; the part rule follows the claimed transport.
        /// </summary>
        [Fact]
        public void ClaimedTransportNotDominant_TipIsTransportHalf()
        {
            var tree = DockUndockTree(100, StationParts, 50, TransportParts,
                mergedPid: 100, departingPid: 88,
                flyingHalfTerminal: TerminalState.Recovered,
                claimedHalfTerminal: TerminalState.Orbiting);

            var chains = GhostChainWalker.ComputeAllGhostChains(
                new List<RecordingTree> { tree }, 900);

            Assert.Equal("C-half", chains[50].TipRecordingId);
            Assert.Equal((uint)88, tree.Recordings["C-half"].VesselPersistentId);
            Assert.False(chains[50].IsTerminated);
        }

        /// <summary>
        /// The claimed station was recorded in the docking tree (a two-parent Dock): its part
        /// set comes from its own recording, not the merged-minus-partner difference.
        /// </summary>
        [Fact]
        public void TransportDominant_StationRecordedInTree_UsesMergeParentParts()
        {
            var tree = DockUndockTree(50, TransportParts, 100, StationParts,
                mergedPid: 50, departingPid: 77,
                flyingHalfTerminal: TerminalState.Recovered,
                claimedHalfTerminal: TerminalState.Orbiting);
            var station = MakeRecording("S-bg", 100, 900, 1060,
                terminal: TerminalState.Docked, childBpId: "bp-dock", treeId: tree.Id);
            station.VesselSnapshot = MakeSnapshot(StationParts);
            tree.Recordings[station.RecordingId] = station;
            tree.BranchPoints[0].ParentRecordingIds.Add("S-bg");

            var chains = GhostChainWalker.ComputeAllGhostChains(
                new List<RecordingTree> { tree }, 800);

            Assert.Equal("C-half", chains[100].TipRecordingId);
            Assert.False(chains[100].IsTerminated);
            Assert.Contains(logLines, l => l.Contains("[ChainWalker]")
                && l.Contains("part identity source=merge-parent"));
        }

        /// <summary>
        /// Fallback contract: with no part snapshot anywhere the walk keeps the pid rule
        /// (the child carrying the current recording's pid), and logs that it did.
        /// </summary>
        [Fact]
        public void NoPartSnapshots_FallsBackToSamePidChild()
        {
            var tree = DockUndockTree(50, TransportParts, 100, StationParts,
                mergedPid: 50, departingPid: 77,
                flyingHalfTerminal: TerminalState.Orbiting,
                claimedHalfTerminal: TerminalState.Orbiting,
                withSnapshots: false);

            var chains = GhostChainWalker.ComputeAllGhostChains(
                new List<RecordingTree> { tree }, 900);

            Assert.Equal("F-half", chains[100].TipRecordingId);
            Assert.Contains(logLines, l => l.Contains("[ChainWalker]")
                && l.Contains("part identity source=none"));
            Assert.Contains(logLines, l => l.Contains("[ChainWalker]")
                && l.Contains("child=F-half") && l.Contains("rule=same-pid"));
        }

        [Fact]
        public void ResolveClaimedPartIds_StartRecordingCarriesClaimedPid_UsesItsOwnParts()
        {
            var bg = MakeRecording("S-bg", 100, 900, 1000);
            bg.GhostVisualSnapshot = MakeSnapshot(11, 12, 13);
            bg.VesselSnapshot = MakeSnapshot(11, 12);
            var tree = MakeTree("tree-bg", new[] { bg }, null);

            string source;
            HashSet<uint> parts = GhostChainWalker.ResolveClaimedPartIds(
                bg, tree, 100, null, out source);

            Assert.Equal(GhostChainWalker.ClaimedPartsSourceClaimRecording, source);
            Assert.Equal(new HashSet<uint> { 11, 12, 13 }, parts);
        }

        [Fact]
        public void ResolveClaimedPartIds_NoPartnerSnapshot_ReturnsNull()
        {
            // Without the docking partner's parts the difference would be the whole merged
            // vessel, which holds parts of both undock halves.
            var tree = DockUndockTree(50, TransportParts, 100, StationParts,
                mergedPid: 50, departingPid: 77,
                flyingHalfTerminal: TerminalState.Orbiting,
                claimedHalfTerminal: TerminalState.Orbiting);
            tree.Recordings["F"].GhostVisualSnapshot = null;
            tree.Recordings["F"].VesselSnapshot = null;

            string source;
            HashSet<uint> parts = GhostChainWalker.ResolveClaimedPartIds(
                tree.Recordings["F"], tree, 100, "bp-dock", out source);

            Assert.Null(parts);
            Assert.Equal(GhostChainWalker.ClaimedPartsSourceNone, source);
        }

        /// <summary>
        /// A vessel that sheds a piece of itself leaves claimed parts on both children; the
        /// child keeping the current pid (KSP's root-part side) continues it, even when the
        /// shed piece holds more of the claimed parts.
        /// </summary>
        [Fact]
        public void SelectWalkChild_ClaimedPartsOnBothChildren_PrefersSamePidChild()
        {
            var parent = MakeRecording("P", 100, 1000, 1100, childBpId: "bp-split");
            var core = MakeRecording("core", 100, 1100, 1200, parentBpId: "bp-split");
            core.VesselSnapshot = MakeSnapshot(11);
            var chunk = MakeRecording("chunk", 300, 1100, 1200, parentBpId: "bp-split");
            chunk.VesselSnapshot = MakeSnapshot(12, 13, 14);
            var bp = MakeBranchPoint("bp-split", BranchPointType.JointBreak,
                1100, 0, new[] { "P" }, new[] { "chunk", "core" });
            var tree = MakeTree("tree-split", new[] { parent, core, chunk }, new[] { bp });

            string rule;
            string childId = GhostChainWalker.SelectWalkChild(
                bp, tree, parent, new HashSet<uint> { 11, 12, 13, 14 }, out rule);

            Assert.Equal("core", childId);
            Assert.Equal(GhostChainWalker.RuleClaimedPartsSamePid, rule);
        }

        [Fact]
        public void SelectWalkChild_ClaimedPartsOnBothChildren_NoSamePid_PicksMostParts()
        {
            var parent = MakeRecording("P", 50, 1000, 1100, childBpId: "bp-split");
            var small = MakeRecording("small", 300, 1100, 1200, parentBpId: "bp-split");
            small.VesselSnapshot = MakeSnapshot(11);
            var large = MakeRecording("large", 301, 1100, 1200, parentBpId: "bp-split");
            large.VesselSnapshot = MakeSnapshot(12, 13);
            var bp = MakeBranchPoint("bp-split", BranchPointType.JointBreak,
                1100, 0, new[] { "P" }, new[] { "small", "large" });
            var tree = MakeTree("tree-split", new[] { parent, small, large }, new[] { bp });

            string rule;
            string childId = GhostChainWalker.SelectWalkChild(
                bp, tree, parent, new HashSet<uint> { 11, 12, 13 }, out rule);

            Assert.Equal("large", childId);
            Assert.Equal(GhostChainWalker.RuleClaimedPartsMost, rule);
        }

        /// <summary>
        /// A same-pid child with no part snapshot cannot be ruled out: a claimed vessel that
        /// drops a piece keeps going on the same-pid side even when only the dropped piece's
        /// snapshot shows claimed parts.
        /// </summary>
        [Fact]
        public void SelectWalkChild_SamePidChildHasNoPartData_KeepsSamePidChild()
        {
            var parent = MakeRecording("P", 100, 1000, 1100, childBpId: "bp-split");
            var debris = MakeRecording("debris", 300, 1100, 1200, parentBpId: "bp-split");
            debris.GhostVisualSnapshot = MakeSnapshot(13);
            var core = MakeRecording("core", 100, 1100, 1200, parentBpId: "bp-split");
            var bp = MakeBranchPoint("bp-split", BranchPointType.JointBreak,
                1100, 0, new[] { "P" }, new[] { "debris", "core" });
            var tree = MakeTree("tree-split", new[] { parent, debris, core }, new[] { bp });

            string rule;
            string childId = GhostChainWalker.SelectWalkChild(
                bp, tree, parent, new HashSet<uint> { 11, 12, 13 }, out rule);

            Assert.Equal("core", childId);
            Assert.Equal(GhostChainWalker.RuleSamePidNoPartData, rule);
        }

        [Fact]
        public void SelectWalkChild_NoChildHoldsClaimedPart_NoSamePid_FirstChild()
        {
            var parent = MakeRecording("P", 50, 1000, 1100, childBpId: "bp-split");
            var a = MakeRecording("a", 300, 1100, 1200, parentBpId: "bp-split");
            a.VesselSnapshot = MakeSnapshot(1);
            var b = MakeRecording("b", 301, 1100, 1200, parentBpId: "bp-split");
            b.VesselSnapshot = MakeSnapshot(2);
            var bp = MakeBranchPoint("bp-split", BranchPointType.Undock,
                1100, 0, new[] { "P" }, new[] { "a", "b" });
            var tree = MakeTree("tree-split", new[] { parent, a, b }, new[] { bp });

            string rule;
            string childId = GhostChainWalker.SelectWalkChild(
                bp, tree, parent, new HashSet<uint> { 11 }, out rule);

            Assert.Equal("a", childId);
            Assert.Equal(GhostChainWalker.RuleFirstChild, rule);
        }

        #endregion
    }
}
