using System;
using System.Collections.Generic;
using System.Linq;
using Xunit;

namespace Parsek.Tests
{
    /// <summary>
    /// SWITCH-LINK-LOST-AT-COMMIT: a ship of a committed mission is flown on (Tracking Station
    /// Fly) and the flight is committed through the real <see cref="TreeCommitService.CommitTree"/>.
    /// The switch-continuation branch point names the committed row as its parent; the committed
    /// row must name the branch point back, and every reader that walks forward by that link must
    /// land on the continuation.
    /// </summary>
    public partial class SplitRuleV4JudgmentTests
    {
        private const string SwBp = "bp-switch";
        private const uint SwTransportPid = 500u, SwDepotPid = 777u, SwProbePid = 888u;
        private const string SwTransportGuid = "7a7e11002b3c4d5e8f90a1b2c3d4e5f6";
        private const string SwDepotGuid = "5a7e11002b3c4d5e8f90a1b2c3d4e5f6";
        private const string SwProbeGuid = "8a7e11002b3c4d5e8f90a1b2c3d4e5f6";

        private static ConfigNode SwSnapshot(uint pid, params uint[] parts)
        {
            var v = new ConfigNode("VESSEL");
            v.AddValue("persistentId", pid.ToString(Ic));
            v.AddValue("sit", "ORBITING");
            v.AddValue("type", "Ship");
            foreach (uint p in parts) v.AddNode("PART").AddValue("persistentId", p.ToString(Ic));
            return v;
        }

        private static Recording SwRow(string id, uint pid, string guid, double start, double seconds, params uint[] parts)
        {
            Recording r = Build(id, start, Lko(seconds));
            r.VesselPersistentId = pid;
            r.RecordedVesselGuid = guid;
            Orbiting(r, 680000, 0.006);
            r.TerminalStateValue = TerminalState.Orbiting;
            r.VesselSnapshot = SwSnapshot(pid, parts);
            r.GhostVisualSnapshot = SwSnapshot(pid, parts);
            return r;
        }

        /// <summary>The live copy of the committed tree, switched onto <paramref name="parentId"/>'s
        /// ship by the real segment builder, flown on for <paramref name="seconds"/> and committed.</summary>
        private static void SwFlyOnAndCommit(string treeId, string parentId, string segmentId, string bpId,
            double switchUT, double seconds, TerminalState ending)
        {
            RecordingTree live = LiveCopy(Stored(treeId));
            Recording parent = Stored(treeId).Recordings[parentId];
            foreach (Recording r in live.Recordings.Values)
            {
                Recording c = Stored(treeId).Recordings[r.RecordingId];
                r.VesselSnapshot = c.VesselSnapshot;
                r.GhostVisualSnapshot = c.GhostVisualSnapshot;
            }
            var created = SwitchSegmentBuilder.CreateSwitchContinuationSegment(live, parentId, parent.VesselPersistentId,
                parent.VesselName, switchUT, SwitchSegmentEntryReason.TrackingStationFly, Guid.NewGuid(), Guid.NewGuid(),
                segmentId, bpId, ut => new TrajectoryPoint { ut = ut, altitude = 80000, bodyName = "Kerbin" },
                parent.VesselPersistentId);
            Assert.True(created.Created, created.FailureReason);
            Assert.Equal(bpId, live.Recordings[parentId].ChildBranchPointId);
            Recording seg = live.Recordings[segmentId];
            FlyOn(seg, Build("x", switchUT, Lko(seconds)));
            seg.RecordedVesselGuid = parent.RecordedVesselGuid;
            seg.VesselSnapshot = parent.VesselSnapshot;
            seg.GhostVisualSnapshot = parent.GhostVisualSnapshot;
            Orbiting(seg, 680000, 0.006);
            seg.TerminalStateValue = ending;
            seg.MergeState = MergeState.Immutable;
            Assert.True(TreeCommitService.CommitTree(live));
        }

        private static RecordingTree SwTree(string id, string root, params Recording[] rows)
        {
            var t = new RecordingTree { Id = id, TreeName = id, RootRecordingId = root };
            foreach (Recording r in rows) t.AddOrReplaceRecording(r);
            return t;
        }

        /// <summary>One ship in orbit (row "ship", UT 0 to 1000), committed, then flown on.</summary>
        private static RecordingTree SwShipFlownOn()
        {
            CommitThroughTheRealPath(SwTree("tsw", "ship", SwRow("ship", SwTransportPid, SwTransportGuid, 0, 1000)));
            CommittedListOptimizer.RunOptimizationPass();
            SwFlyOnAndCommit("tsw", "ship", "ship-on", SwBp, 1500, 500, TerminalState.Orbiting);
            return Stored("tsw");
        }

        // ------------------------------------------------------------------ the defect

        // catches: the kept committed row losing the link its live copy got from the switch, or the
        // commit touching anything else of that row.
        [Fact]
        public void SwitchLink_ShipFlownOn_TheCommittedRowNamesTheSwitch_AndNothingElseChanges()
        {
            CommitThroughTheRealPath(SwTree("tsw", "ship", SwRow("ship", SwTransportPid, SwTransportGuid, 0, 1000)));
            CommittedListOptimizer.RunOptimizationPass();
            Recording ship = Stored("tsw").Recordings["ship"];
            ship.FilesDirty = false;
            // What the commit's own marks write on the kept row without this change too.
            Func<string> row = () =>
            {
                var n = new ConfigNode("RECORDING");
                RecordingTree.SaveRecordingInto(n, ship);
                n.RemoveValue("childBranchPointId");
                n.RemoveValue("terminalSpawnSupersededBy");
                return n.ToString();
            };
            string before = row();
            SwFlyOnAndCommit("tsw", "ship", "ship-on", SwBp, 1500, 500, TerminalState.Orbiting);
            RecordingTree t = Stored("tsw");
            Assert.Equal(new[] { "ship" }, t.BranchPoints.Single(b => b.Id == SwBp).ParentRecordingIds.ToArray());
            Assert.Same(ship, t.Recordings["ship"]);
            Assert.Equal(SwBp, ship.ChildBranchPointId);
            Assert.Equal(before, row());
            Assert.False(ship.FilesDirty, "the kept row's files are not rewritten");
        }

        // catches: the third flight's commit moving or writing again the link the second one wrote.
        [Fact]
        public void SwitchLink_TheNextCommit_LeavesTheLinkAsItIs()
        {
            SwShipFlownOn();
            logLines.Clear();
            SwFlyOnAndCommit("tsw", "ship-on", "ship-on2", "bp-switch2", 3000, 500, TerminalState.Orbiting);
            Assert.Equal(new[] { SwBp, "bp-switch2", null }, new[] { "ship", "ship-on", "ship-on2" }
                .Select(id => Stored("tsw").Recordings[id].ChildBranchPointId).ToArray());
            Assert.Contains("rec=ship-on ", Assert.Single(logLines, l => l.Contains("takes its live copy's child link")));
        }

        // The other branch points a live copy's unflown row can be named by: the same branch of the
        // append loses them, so the commit takes them from the live copy the same way. A row with
        // later data goes through the cut instead, and the link moves to the new piece.
        // catches: the commit's half narrowed to the switch type.
        [Theory]
        [InlineData(BranchPointType.Dock)]
        [InlineData(BranchPointType.Board)]
        [InlineData(BranchPointType.Undock)]
        [InlineData(BranchPointType.EVA)]
        [InlineData(BranchPointType.JointBreak)]
        [InlineData(BranchPointType.Launch)]
        public void SwitchLink_AnyLinkTheLiveCopyGot_IsKeptOnAnUnflownRow(BranchPointType type)
        {
            RecordingTree live = SwLiveShipWithChild(type);
            Assert.True(TreeCommitService.CommitTree(live));
            Assert.Equal("bp-x", Stored("tsw").Recordings["ship"].ChildBranchPointId);
        }

        // catches: the dock / switch at the end of a flight that was resumed in place and flown on
        // left on the old row, or lost from the new piece.
        [Theory]
        [InlineData(BranchPointType.Dock)]
        [InlineData(BranchPointType.VesselSwitchContinuation)]
        public void SwitchLink_RowFlownOnInPlace_TheNewChainPieceHoldsTheLink(BranchPointType type)
        {
            RecordingTree live = SwLiveShipWithChild(type);
            FlyOn(live.Recordings["ship"], Build("x2", 1000, Lko(400)));
            Assert.True(TreeCommitService.CommitTree(live));
            RecordingTree t = Stored("tsw");
            Recording piece = t.Recordings.Values.Single(r => r.RecordingId != "ship" && r.RecordingId != "child");
            Assert.Null(t.Recordings["ship"].ChildBranchPointId);
            Assert.Equal("bp-x", piece.ChildBranchPointId);
            Assert.Equal(new[] { piece.RecordingId }, t.BranchPoints.Single(b => b.Id == "bp-x").ParentRecordingIds.ToArray());
        }

        // catches: a kerbal side branch (placed ground part, changed inventory) read as the row's end.
        [Theory]
        [InlineData(BranchPointType.GroundPartPlaced)]
        [InlineData(BranchPointType.InventoryTransfer)]
        public void SwitchLink_KerbalSideBranch_WritesNoLink(BranchPointType type)
        {
            RecordingTree live = SwLiveShipWithChild(type);
            live.Recordings["ship"].ChildBranchPointId = null;
            Assert.True(TreeCommitService.CommitTree(live));
            Assert.Null(Stored("tsw").Recordings["ship"].ChildBranchPointId);
        }

        // catches: a live link to a branch point that does not name the row, or is not in the tree.
        [Theory]
        [InlineData(true)]
        [InlineData(false)]
        public void SwitchLink_ALinkWhoseBranchPointDoesNotNameTheRow_IsNotTaken(bool branchPointInTree)
        {
            RecordingTree live = SwLiveShipWithChild(BranchPointType.Dock);
            if (branchPointInTree) live.BranchPoints.Single(b => b.Id == "bp-x").ParentRecordingIds = new List<string> { "child" };
            else live.Recordings["ship"].ChildBranchPointId = "bp-gone";
            Assert.True(TreeCommitService.CommitTree(live));
            Assert.Null(Stored("tsw").Recordings["ship"].ChildBranchPointId);
        }

        /// <summary>The live copy of a committed one-ship tree whose ship row (UT 0 to 1000) got a
        /// branch point "bp-x" of <paramref name="type"/> with one child at UT 1500.</summary>
        private static RecordingTree SwLiveShipWithChild(BranchPointType type)
        {
            CommitThroughTheRealPath(SwTree("tsw", "ship", SwRow("ship", SwTransportPid, SwTransportGuid, 0, 1000)));
            CommittedListOptimizer.RunOptimizationPass();
            RecordingTree live = LiveCopy(Stored("tsw"));
            Recording child = SwRow("child", SwProbePid, SwProbeGuid, 1500, 300);
            child.ParentBranchPointId = "bp-x";
            live.AddOrReplaceRecording(child);
            live.BranchPoints.Add(new BranchPoint
            {
                Id = "bp-x", UT = 1500, Type = type,
                ParentRecordingIds = new List<string> { "ship" }, ChildRecordingIds = new List<string> { "child" },
            });
            live.Recordings["ship"].ChildBranchPointId = "bp-x";
            return live;
        }

        // ------------------------------------------------------------------ readers

        [Fact]
        public void SwitchLink_Readers_FollowTheShipToItsLastFlight()
        {
            RecordingTree t = SwShipFlownOn();
            // The leaves the far watch, the ghost map and the spawn passes walk.
            Assert.Equal(new[] { "ship-on" }, t.GetSpawnableLeaves().Select(r => r.RecordingId).ToArray());
            Assert.False(GhostPlaybackLogic.ShouldSpawnAtRecordingEnd(t.Recordings["ship"], false, t).needsSpawn);
            Assert.True(GhostPlaybackLogic.ShouldSpawnAtRecordingEnd(t.Recordings["ship-on"], false, t).needsSpawn);
            // The parent of a third flight.
            var res = SwitchSegmentBuilder.ResolveSwitchContinuationParent(t, SwTransportPid);
            Assert.Equal(SwitchContinuationParentStatus.UniqueTerminalLeafFound, res.Status);
            Assert.Equal("ship-on", res.TerminalLeafRecordingId);
            // The vessel line split rule version 4 judges.
            Assert.Equal(new[] { "ship", "ship-on" },
                SplitRuleV4.BuildLines(t, null).Single().Pieces.Select(p => p.Rec.RecordingId).ToArray());
        }

        /// <summary>A carrier drops a probe (a Re-Fly point at UT 100 with the probe as slot 1);
        /// the probe is committed in orbit, then flown on and landed.</summary>
        private static RecordingTree SwProbeFlownOn(out RewindPoint rp)
        {
            Recording carrier = SwRow("carrier", SwTransportPid, SwTransportGuid, 0, 1000);
            Recording probe = SwRow("probe", SwProbePid, SwProbeGuid, 100, 900);
            carrier.ChildBranchPointId = "bp-sep";
            probe.ParentBranchPointId = "bp-sep";
            RecordingTree t = SwTree("tsw", "carrier", carrier, probe);
            t.BranchPoints.Add(new BranchPoint
            {
                Id = "bp-sep", UT = 100, Type = BranchPointType.JointBreak, SplitCause = "DECOUPLE", ParentContinues = true,
                RewindPointId = "rp-sep",
                ParentRecordingIds = new List<string> { "carrier" }, ChildRecordingIds = new List<string> { "probe" },
            });
            rp = new RewindPoint
            {
                RewindPointId = "rp-sep", BranchPointId = "bp-sep", UT = 100, SessionProvisional = false, FocusSlotIndex = 0,
                ChildSlots = new List<ChildSlot>
                {
                    new ChildSlot { SlotIndex = 0, OriginChildRecordingId = "carrier", Controllable = true },
                    new ChildSlot { SlotIndex = 1, OriginChildRecordingId = "probe", Controllable = true },
                },
            };
            var scenario = new ParsekScenario
            {
                RecordingSupersedes = new List<RecordingSupersedeRelation>(),
                LedgerTombstones = new List<LedgerTombstone>(),
                RewindPoints = new List<RewindPoint> { rp },
            };
            ParsekScenario.SetInstanceForTesting(scenario);
            CommitThroughTheRealPath(t);
            CommittedListOptimizer.RunOptimizationPass();
            SwFlyOnAndCommit("tsw", "probe", "probe-on", SwBp, 1500, 500, TerminalState.Landed);
            scenario.BumpSupersedeStateVersion();
            EffectiveState.ResetCachesForTesting();
            return Stored("tsw");
        }

        [Fact]
        public void SwitchLink_ReFlySlot_EndsAtTheLandedFlight_AndIsClosed()
        {
            RecordingTree t = SwProbeFlownOn(out RewindPoint rp);
            Assert.Equal("probe-on", rp.ChildSlots[1].EffectiveRecordingId(new List<RecordingSupersedeRelation>()));
            Assert.False(UnfinishedFlightClassifier.TryQualify(t.Recordings["probe"], rp.ChildSlots[1], rp, out string why, t));
            Assert.Equal("stableTerminal", why);
        }

        /// <summary>Mission 1 leaves a depot (777) in orbit. Mission 2's transport (500) docks to
        /// it at UT 1500 and stays docked, the transport keeping its identity; commit. The docked
        /// ship is flown on from UT 3000 and committed.</summary>
        private static RecordingTree SwDockedShipFlownOn(uint mergedPid, string mergedGuid)
        {
            CommitThroughTheRealPath(SwTree("tdepot", "depot", SwRow("depot", SwDepotPid, SwDepotGuid, 0, 900, 7771u, 7772u)));
            Recording transport = SwRow("transport", SwTransportPid, SwTransportGuid, 1000, 500, 5001u);
            transport.TerminalStateValue = TerminalState.Docked;
            transport.ChildBranchPointId = "bp-dock";
            Recording merged = SwRow("docked", mergedPid, mergedGuid, 1500, 500, 5001u, 7771u, 7772u);
            merged.ParentBranchPointId = "bp-dock";
            RecordingTree t = SwTree("tsw", "transport", transport, merged);
            t.BranchPoints.Add(new BranchPoint
            {
                Id = "bp-dock", UT = 1500, Type = BranchPointType.Dock, TargetVesselPersistentId = SwDepotPid,
                TargetVesselGuid = SwDepotGuid,
                ParentRecordingIds = new List<string> { "transport" }, ChildRecordingIds = new List<string> { "docked" },
            });
            CommitThroughTheRealPath(t);
            CommittedListOptimizer.RunOptimizationPass();
            SwFlyOnAndCommit("tsw", "docked", "docked-on", SwBp, 3000, 500, TerminalState.Orbiting);
            return Stored("tsw");
        }

        // Flying before the dock, the player is told when the depot is free again: at the end of the
        // docked ship's last flight, not of the flight that docked.
        // catches: the claim released at the first flight's end.
        [Theory]
        [InlineData(SwTransportPid, SwTransportGuid)]
        [InlineData(SwDepotPid, SwDepotGuid)]
        public void SwitchLink_TheDepotsClaim_EndsWithTheLastFlight(uint mergedPid, string mergedGuid)
        {
            SwDockedShipFlownOn(mergedPid, mergedGuid);
            GhostChain chain = GhostChainWalker.FindChainForVessel(
                GhostChainWalker.ComputeAllGhostChains(RecordingStore.CommittedTrees, 0.0), SwDepotPid);
            Assert.Equal("docked-on", chain.TipRecordingId);
            Assert.Equal(3500.0, chain.SpawnUT);
        }

        // Why no second depot appears after a rewind, whatever the link says: the rewind takes the
        // depot out of the game (its committed dock is a claim of its own), and the dock itself
        // closed the depot's end spawn.
        // catches: the hold or the dock merge's mark starting to depend on the lost link.
        [Theory]
        [InlineData(true)]
        [InlineData(false)]
        public void SwitchLink_RewindBeforeTheDock_TheDepotIsHeld_WithAndWithoutTheLink(bool linked)
        {
            RecordingTree t = SwDockedShipFlownOn(SwTransportPid, SwTransportGuid);
            if (!linked) SwSet(t, "docked", null);
            const double landing = 1200;
            var world = new List<(uint pid, string guid, IList<string> crew)> { (SwDepotPid, SwDepotGuid, new List<string>()) };
            var chains = GhostChainWalker.ComputeAllGhostChains(RecordingStore.CommittedTrees, landing);
            var scan = ParsekScenario.ScanCommittedFutureUses(world, null, null, RecordingStore.CommittedTrees, chains,
                EffectiveState.ComputeERS(), new List<GameAction>(), null, landing,
                rec => RewindSpawnScope.WillReplayAfterRewind(rec, landing), null, out _);
            ReFlyHoldEntry held = RewindVesselHold.Merge(scan.ChainEntries, scan.FutureEntries).Single();
            Assert.Equal(SwDepotPid, held.Pid);
            Assert.Equal(1500.0, held.FirstClaimUT);

            Recording depot = Stored("tdepot").Recordings["depot"];
            TreeCommitService.MarkTerminalSpawnSupersededByDockMerge(SwDepotPid, SwDepotGuid, SwTransportPid, "docked");
            Assert.False(GhostPlaybackLogic.ShouldSpawnAtRecordingEnd(depot, false, Stored("tdepot")).needsSpawn);
        }

        /// <summary>Writes <paramref name="link"/> on a committed row: the state version 1.0.5 left.</summary>
        private static void SwSet(RecordingTree t, string id, string link)
        {
            t.Recordings[id].ChildBranchPointId = link;
            EffectiveState.ResetCachesForTesting();
            RecordingStore.BumpStateVersion();
        }
    }
}
