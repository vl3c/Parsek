using System;
using System.Collections.Generic;
using System.Runtime.Serialization;
using Parsek.Patches;
using Xunit;

namespace Parsek.Tests
{
    /// <summary>
    /// Rewind design 1.8 rule 5 outside a rewind (todo SEALED-FATE-RULINGS-2026-11-30): a vessel
    /// a committed flight flies, recovers, destroys or docks to after the clock is held by the
    /// one future-use predicate (<see cref="ParsekScenario.ScanCommittedFutureUses"/>) at a stock
    /// revert, and the GC-2 / Fly gate reads that predicate too, not only the ghost chains,
    /// which drop every claim of a tree whose leaves all ended destroyed or recovered.
    /// </summary>
    [Collection("Sequential")]
    public class CommittedFutureUseHoldTests : IDisposable
    {
        private const string GuidA = "aaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaa";
        private const string GuidB = "bbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbb";
        private const string GuidPad = "cccccccccccccccccccccccccccccccc";
        private const string GuidTug = "dddddddddddddddddddddddddddddddd";
        private const uint StationPid = 42u;
        private const uint TugPid = 50u;
        private const uint PadPid = 7u;
        private const double RevertUT = 1000.0;

        private readonly List<string> logLines = new List<string>();

        public CommittedFutureUseHoldTests()
        {
            RecordingStore.SuppressLogging = true;
            MilestoneStore.ResetForTesting();
            GameStateStore.ResetForTesting();
            GameStateStore.SuppressLogging = true;
            RecordingStore.ResetForTesting();
            RewindVesselHold.ResetForTesting();
            ClaimedVesselDisposalGate.ResetForTesting();
            SceneEntryVesselScope.ResetForTesting();
            ParsekLog.ResetTestOverrides();
            ParsekLog.VerboseOverrideForTesting = true;
            ParsekLog.TestSinkForTesting = line => logLines.Add(line);
        }

        public void Dispose()
        {
            ClaimedVesselDisposalGate.ResetForTesting();
            RewindVesselHold.ResetForTesting();
            SceneEntryVesselScope.ResetForTesting();
            RecordingStore.ResetForTesting();
            MilestoneStore.ResetForTesting();
            GameStateStore.ResetForTesting();
            ParsekLog.ResetTestOverrides();
            RecordingStore.SuppressLogging = true;
        }

        private static Recording Rec(string id, string treeId, uint pid, string guid, double start, double end,
            TerminalState? terminal = null)
        {
            return new Recording
            {
                RecordingId = id,
                TreeId = treeId,
                VesselPersistentId = pid,
                RecordedVesselGuid = guid,
                ExplicitStartUT = start,
                ExplicitEndUT = end,
                TerminalStateValue = terminal,
                Points = new List<TrajectoryPoint>(),
            };
        }

        /// <summary>
        /// Tug T (pid 50) launches at 1100, docks to the pre-existing station (pid 42, launch
        /// <paramref name="stationGuid"/>) at 1500, and the merged vessel crashes at 1600:
        /// every leaf ended destroyed, so the chain walker drops the tree.
        /// </summary>
        private static RecordingTree DockThenCrashTree(string stationGuid)
        {
            var tree = new RecordingTree { Id = "tree-T", TreeName = "Tug", RootRecordingId = "T" };
            var tug = Rec("T", tree.Id, TugPid, GuidTug, 1100.0, 1500.0);
            tug.ChildBranchPointId = "bp-dock";
            var merged = Rec("T-merged", tree.Id, TugPid, GuidTug, 1500.0, 1600.0, TerminalState.Destroyed);
            merged.ParentBranchPointId = "bp-dock";
            tree.Recordings[tug.RecordingId] = tug;
            tree.Recordings[merged.RecordingId] = merged;
            tree.BranchPoints.Add(new BranchPoint
            {
                Id = "bp-dock",
                Type = BranchPointType.Dock,
                UT = 1500.0,
                TargetVesselPersistentId = StationPid,
                TargetVesselGuid = stationGuid,
                ParentRecordingIds = new List<string> { "T" },
                ChildRecordingIds = new List<string> { "T-merged" },
            });
            return tree;
        }

        private static List<(uint pid, string guid, IList<string> crew)> World(params (uint pid, string guid)[] vessels)
        {
            var world = new List<(uint pid, string guid, IList<string> crew)>();
            foreach (var v in vessels)
                world.Add((v.pid, v.guid, new List<string>()));
            return world;
        }

        private static ParsekScenario.CommittedFutureUseScan Scan(
            List<RecordingTree> trees, double cutoff,
            List<(uint pid, string guid, IList<string> crew)> world, Func<Recording, bool> replays = null,
            IReadOnlyList<RewindVesselHold.RevertLaunch> revertLaunches = null)
        {
            return Scan(trees, cutoff, world, out _, replays, revertLaunches);
        }

        private static ParsekScenario.CommittedFutureUseScan Scan(
            List<RecordingTree> trees, double cutoff,
            List<(uint pid, string guid, IList<string> crew)> world,
            out List<ReFlyInvokeHold.ChangeClaim> changeClaims, Func<Recording, bool> replays = null,
            IReadOnlyList<RewindVesselHold.RevertLaunch> revertLaunches = null)
        {
            var ers = new List<Recording>();
            foreach (var t in trees)
                ers.AddRange(t.Recordings.Values);
            return ParsekScenario.ScanCommittedFutureUses(
                world, null, null, trees, GhostChainWalker.ComputeAllGhostChains(trees, cutoff, supersedes: null),
                ers, new List<GameAction>(), null, cutoff, replays, revertLaunches, out changeClaims);
        }

        /// <summary>The pad flight P: its own launch (pad vessel) flown from the reverted clock to 1400.</summary>
        private static RecordingTree PadFlightTree()
        {
            var tree = new RecordingTree { Id = "tree-P", TreeName = "Pad", RootRecordingId = "P" };
            var flight = Rec("P", tree.Id, PadPid, GuidPad, RevertUT, 1400.0, TerminalState.Orbiting);
            tree.Recordings[flight.RecordingId] = flight;
            return tree;
        }

        private static Recording PadRec(RecordingTree tree) => tree.Recordings["P"];

        /// <summary>
        /// A later flight of the pad vessel in tree P itself: the player flies the handed-back
        /// vessel after the revert and the switch-continuation consume attaches the segment
        /// under P's terminal leaf (SwitchSegmentBuilder.CreateSwitchContinuationSegment: a new
        /// recording id, the tree's id, no chain). It flies the vessel 1500-1800 and crashes.
        /// </summary>
        private static Recording AddSwitchContinuation(RecordingTree tree, string id = "C")
        {
            Recording parent = tree.Recordings["P"];
            parent.ChildBranchPointId = "bp-switch";
            var seg = Rec(id, tree.Id, PadPid, GuidPad, 1500.0, 1800.0, TerminalState.Destroyed);
            seg.ParentBranchPointId = "bp-switch";
            tree.Recordings[seg.RecordingId] = seg;
            tree.BranchPoints.Add(new BranchPoint
            {
                Id = "bp-switch",
                Type = BranchPointType.VesselSwitchContinuation,
                UT = 1500.0,
                ParentRecordingIds = new List<string> { "P" },
                ChildRecordingIds = new List<string> { id },
            });
            return seg;
        }

        private static List<RewindVesselHold.RevertLaunch> PadLaunchRecord(params Recording[] claimants)
        {
            RewindVesselHold.AddRevertLaunch(PadPid, GuidPad, claimants, "stock-revert");
            var copy = new List<RewindVesselHold.RevertLaunch>(RewindVesselHold.RevertLaunches);
            RewindVesselHold.ResetForTesting();
            return copy;
        }

        private static Func<string, Recording> ById(params RecordingTree[] trees)
        {
            return id =>
            {
                foreach (var t in trees)
                {
                    Recording r;
                    if (id != null && t.Recordings.TryGetValue(id, out r)) return r;
                }
                return null;
            };
        }

        /// <summary>A later tree R whose tug docks to the pad vessel (PadPid, GuidPad) at 1500, then crashes.</summary>
        private static RecordingTree LaterDockToPadVesselTree()
        {
            var tree = new RecordingTree { Id = "tree-R", TreeName = "Tug R", RootRecordingId = "R" };
            var tug = Rec("R", tree.Id, TugPid, GuidTug, 1100.0, 1500.0);
            tug.ChildBranchPointId = "bp-r-dock";
            // Ends destroyed, so no ghost chain claims the vessel: only the future-use arm sees the dock.
            var merged = Rec("R-merged", tree.Id, TugPid, GuidTug, 1500.0, 1700.0, TerminalState.Destroyed);
            merged.ParentBranchPointId = "bp-r-dock";
            tree.Recordings[tug.RecordingId] = tug;
            tree.Recordings[merged.RecordingId] = merged;
            tree.BranchPoints.Add(new BranchPoint
            {
                Id = "bp-r-dock",
                Type = BranchPointType.Dock,
                UT = 1500.0,
                TargetVesselPersistentId = PadPid,
                TargetVesselGuid = GuidPad,
                ParentRecordingIds = new List<string> { "R" },
                ChildRecordingIds = new List<string> { "R-merged" },
            });
            return tree;
        }

        // ---------- the shared predicate ------------------------------------

        [Fact]
        public void DockByAFlightThatEndsDestroyed_IsAFutureUse_TheChainArmDropsIt()
        {
            var trees = new List<RecordingTree> { DockThenCrashTree(GuidA) };
            var scan = Scan(trees, RevertUT, World((StationPid, GuidA)));

            Assert.Empty(scan.ChainEntries);
            var use = Assert.Single(scan.FutureEntries);
            Assert.Equal(StationPid, use.Pid);
            Assert.Equal(ReFlyInvokeHold.EvidenceChanges, use.Evidence);
            Assert.Equal(1500.0, use.FirstClaimUT);
            Assert.Equal("T", use.RecordingId);
        }

        [Fact]
        public void DockInThePast_OrAnotherLaunchOfTheCraft_OrAnUnknownGuid_IsNoUse()
        {
            var trees = new List<RecordingTree> { DockThenCrashTree(GuidA) };
            // Clock past the dock: the committed history already happened.
            Assert.Empty(Scan(trees, 1500.0, World((StationPid, GuidA))).FutureEntries);
            // A relaunch of the same craft: same baked pid, a fresh launch guid.
            Assert.Empty(Scan(trees, RevertUT, World((StationPid, GuidB))).FutureEntries);
            // No launch guid on the live side: never held on a pid alone.
            Assert.Empty(Scan(trees, RevertUT, World((StationPid, null))).FutureEntries);
            // An unrelated vessel.
            Assert.Empty(Scan(trees, RevertUT, World((99u, GuidA))).FutureEntries);
        }

        [Fact]
        public void ACommittedRecordingFlyingTheVesselLater_IsAFutureUse_OnlyWhenItReplays()
        {
            var tree = new RecordingTree { Id = "tree-S", TreeName = "Station hop", RootRecordingId = "S" };
            var flight = Rec("S", tree.Id, StationPid, GuidA, 1200.0, 1400.0, TerminalState.Destroyed);
            tree.Recordings[flight.RecordingId] = flight;
            var trees = new List<RecordingTree> { tree };

            var scan = Scan(trees, RevertUT, World((StationPid, GuidA)));
            var use = Assert.Single(scan.FutureEntries);
            Assert.Equal(ReFlyInvokeHold.EvidenceFlies, use.Evidence);
            Assert.Equal(1200.0, use.FirstClaimUT);
            Assert.Contains("S", use.FlyingRecordingIds);

            var notReplayed = Scan(trees, RevertUT, World((StationPid, GuidA)), rec => false);
            Assert.Empty(notReplayed.FutureEntries);
            Assert.Equal(1, notReplayed.FliesNotReplayed);
        }

        // ---------- the stock revert hold ------------------------------------

        [Fact]
        public void StockRevertSelection_SkipsTheLaunchVessel_ChainHeld_AndAlreadyHeld()
        {
            var future = new List<ReFlyHoldEntry>
            {
                new ReFlyHoldEntry { Pid = StationPid, LaunchGuid = GuidA, FirstClaimUT = 1500.0, Evidence = "changes" },
                new ReFlyHoldEntry { Pid = PadPid, LaunchGuid = GuidPad, FirstClaimUT = 1000.0, Evidence = "flies" },
                new ReFlyHoldEntry { Pid = 60u, LaunchGuid = GuidB, FirstClaimUT = 1300.0, Evidence = "flies" },
                new ReFlyHoldEntry { Pid = 61u, LaunchGuid = GuidB, FirstClaimUT = 1300.0, Evidence = "recovery" },
            };
            var chain = new List<ReFlyHoldEntry> { new ReFlyHoldEntry { Pid = 60u } };
            var existing = new List<RewindVesselHold.Hold>
            {
                new RewindVesselHold.Hold { Entry = new ReFlyHoldEntry { Pid = 61u } },
            };
            var worldGuid = new Dictionary<uint, string>
            {
                { StationPid, GuidA }, { PadPid, GuidPad }, { 60u, GuidB }, { 61u, GuidB },
            };

            var selected = RewindVesselHold.SelectStockRevertHoldEntries(
                future, chain, existing, PadPid, GuidPad, pid => worldGuid[pid],
                out int launchSkipped, out int chainSkipped, out int alreadyHeld);

            var only = Assert.Single(selected);
            Assert.Equal(StationPid, only.Pid);
            Assert.Equal(1, launchSkipped);
            Assert.Equal(1, chainSkipped);
            Assert.Equal(1, alreadyHeld);
        }

        [Fact]
        public void StockRevertSelection_ASameCraftRelaunchOnThePad_IsNotTheLaunchVessel()
        {
            // The scene-entry vessel was another launch of the craft (another guid): the pad
            // exemption is by positive identity only.
            var future = new List<ReFlyHoldEntry>
            {
                new ReFlyHoldEntry { Pid = PadPid, LaunchGuid = GuidA, FirstClaimUT = 1200.0, Evidence = "flies" },
            };
            var selected = RewindVesselHold.SelectStockRevertHoldEntries(
                future, null, null, PadPid, GuidPad, pid => GuidA,
                out int launchSkipped, out _, out _);
            Assert.Single(selected);
            Assert.Equal(0, launchSkipped);
        }

        [Fact]
        public void RevertLaunch_ExemptsOnlyItsOwnRecordingsClaims_BeforeTheMerge()
        {
            // P's own flight of the pad vessel (to 1400) was handed back at a revert; a later
            // tree R docks to the same vessel at 1500. The exempt "flies" use must not hide R's
            // dock: the entry is R's change, first claim 1500.
            var padTree = PadFlightTree();
            var trees = new List<RecordingTree> { padTree, LaterDockToPadVesselTree() };
            var launches = PadLaunchRecord(PadRec(padTree));
            var scan = Scan(trees, RevertUT + 1.0, World((PadPid, GuidPad)), revertLaunches: launches);
            var use = Assert.Single(scan.FutureEntries);
            Assert.Equal("changes", use.Evidence);
            Assert.Equal("R", use.RecordingId);
            Assert.Equal(1500.0, use.FirstClaimUT);
            Assert.Equal(1, scan.RevertLaunchClaimsSkipped);

            // Without R, nothing uses the handed-back vessel.
            scan = Scan(new List<RecordingTree> { PadFlightTree() }, RevertUT + 1.0, World((PadPid, GuidPad)),
                revertLaunches: launches);
            Assert.Empty(scan.FutureEntries);

            // A same-craft relaunch (fresh guid) is not the recorded vessel: P does not fly it,
            // and the record exempts nothing of it either.
            var byId = ById(trees.ToArray());
            Assert.False(RewindVesselHold.IsRevertLaunchClaim(PadPid, GuidA, byId("P"), launches, byId));
            Assert.False(RewindVesselHold.IsRevertLaunchClaim(PadPid, GuidPad, byId("R"), launches, byId));
            Assert.False(RewindVesselHold.IsRevertLaunchClaim(PadPid, GuidPad, null, launches, byId));
            Assert.True(RewindVesselHold.IsRevertLaunchClaim(PadPid, GuidPad, byId("P"), launches, byId));
        }

        [Fact]
        public void ReviewCell_A_AStationHandedBackEarlier_IsHeldForALaterTreesDock()
        {
            // The station (StationPid, GuidA) was a revert's launch vessel, handed back from its
            // own tree. Tug T's later tree docks to it at 1500; reverting T's flight must hold it.
            RewindVesselHold.AddRevertLaunch(StationPid, GuidA, new[] { StationFlight() }, "stock-revert");
            var trees = new List<RecordingTree> { DockThenCrashTree(GuidA) };
            var scan = Scan(trees, RevertUT, World((StationPid, GuidA), (TugPid, GuidTug)),
                revertLaunches: RewindVesselHold.RevertLaunches);

            var selected = RewindVesselHold.SelectStockRevertHoldEntries(
                scan.FutureEntries, scan.ChainEntries, RewindVesselHold.Holds, TugPid, GuidTug,
                pid => pid == StationPid ? GuidA : GuidTug,
                out int launchSkipped, out _, out _);
            var held = Assert.Single(selected);
            Assert.Equal(StationPid, held.Pid);
            Assert.Equal(1, launchSkipped);
        }

        private static Recording StationFlight()
        {
            return Rec("S", "tree-S", StationPid, GuidA, RevertUT, 1400.0, TerminalState.Orbiting);
        }

        [Fact]
        public void CollectRevertLaunchClaimants_NamesTheRecordingsWhoseUsesTheRevertSkipped()
        {
            var trees = new List<RecordingTree> { PadFlightTree(), LaterDockToPadVesselTree() };
            var ers = new List<Recording>();
            foreach (var t in trees) ers.AddRange(t.Recordings.Values);
            Scan(trees, RevertUT + 1.0, World((PadPid, GuidPad)), out var claims);

            var recs = ParsekScenario.CollectRevertLaunchClaimants(
                PadPid, GuidPad, trees, ers, new List<GameAction>(), claims, RevertUT + 1.0, null);
            Assert.Equal(new[] { "P", "R" }, recs.ConvertAll(r => r.RecordingId).ToArray());

            // Not replaying: no use, no claimant; another launch of the craft: nothing.
            Assert.Equal(new[] { "R" }, ParsekScenario.CollectRevertLaunchClaimants(
                PadPid, GuidPad, trees, ers, new List<GameAction>(), claims, RevertUT + 1.0, rec => false)
                .ConvertAll(r => r.RecordingId).ToArray());
            Assert.Empty(ParsekScenario.CollectRevertLaunchClaimants(
                PadPid, GuidA, trees, ers, new List<GameAction>(), claims, RevertUT + 1.0, null));
        }

        // ---------- the record's scope: its recordings and their optimizer pieces ----------

        [Fact]
        public void RevertLaunch_ASwitchContinuationInTheSameTree_StillHoldsTheVessel()
        {
            // The revert handed P's launch vessel back (record: recording P). The player then
            // flies it, and the switch consume continues tree P (its leaf is restorable: newest
            // matching tree, not ended destroyed / recovered / docked / boarded, the clock not
            // behind it), committing segment C on (PadPid, GuidPad) after the hand-back. C is a
            // new recording on no chain: its flight holds the vessel.
            var padTree = PadFlightTree();
            var launches = PadLaunchRecord(PadRec(padTree));
            AddSwitchContinuation(padTree);
            var byId = ById(padTree);

            Assert.False(RewindVesselHold.IsRevertLaunchClaim(PadPid, GuidPad, byId("C"), launches, byId));
            var scan = Scan(new List<RecordingTree> { padTree }, RevertUT + 1.0, World((PadPid, GuidPad)),
                revertLaunches: launches);
            var use = Assert.Single(scan.FutureEntries);
            Assert.Equal(ReFlyInvokeHold.EvidenceFlies, use.Evidence);
            Assert.Equal("C", use.RecordingId);
            Assert.Equal(1500.0, use.FirstClaimUT);
            Assert.Equal(1, scan.RevertLaunchClaimsSkipped);
        }

        [Fact]
        public void Gate_ASwitchContinuationCommittedAfterTheHandBack_GreysTheVessel()
        {
            // End to end through GC-2: the pad flight is committed, the revert records P, the
            // pad vessel is not greyed; then C (the switch continuation of tree P flying the
            // vessel 1500-1800) commits, and the vessel is held and greyed again.
            var padTree = PadFlightTree();
            CommitTree(padTree);
            ClaimedVesselDisposalGate.UtOverrideForTesting = () => RevertUT + 1.0;
            RewindVesselHold.AddRevertLaunch(PadPid, GuidPad, new[] { PadRec(padTree) }, "stock-revert");
            Assert.False(ClaimedVesselDisposalGate.IsHeldLive(PadPid, GuidPad, "test", out _));

            Recording seg = AddSwitchContinuation(padTree);
            RecordingStore.AddCommittedInternal(seg);
            Assert.True(ClaimedVesselDisposalGate.IsHeldLive(PadPid, GuidPad, "test", out GhostChain claiming));
            Assert.Null(claiming);
            Assert.Contains(logLines, l => l.Contains("Claimed vessel held by a committed future use: pid=7 evidence=flies rec=C"));
            // Once C has flown, nothing future uses the vessel.
            ClaimedVesselDisposalGate.UtOverrideForTesting = () => 1800.0;
            Assert.False(ClaimedVesselDisposalGate.IsHeldLive(PadPid, GuidPad, "test", out _));
        }

        [Fact]
        public void RevertLaunch_AnOptimizerSplitOfARecordedRecording_StaysExempt()
        {
            // At the revert P was on no chain. A later optimizer split keeps the head's id and
            // puts both halves on a fresh chain (CommittedListOptimizer.CopySplitIdentityFields):
            // the tip P2 is exempt through P's current chain.
            var padTree = PadFlightTree();
            var launches = PadLaunchRecord(PadRec(padTree));
            Recording head = PadRec(padTree);
            head.ChainId = "chain-1";
            head.ChainIndex = 0;
            head.ExplicitEndUT = 1200.0;
            var tip = Rec("P2", padTree.Id, PadPid, GuidPad, 1200.0, 1400.0, TerminalState.Orbiting);
            tip.ChainId = "chain-1";
            tip.ChainIndex = 1;
            padTree.Recordings[tip.RecordingId] = tip;
            var byId = ById(padTree);

            Assert.True(RewindVesselHold.IsRevertLaunchClaim(PadPid, GuidPad, tip, launches, byId));
            Assert.Empty(Scan(new List<RecordingTree> { padTree }, RevertUT + 1.0, World((PadPid, GuidPad)),
                revertLaunches: launches).FutureEntries);
            // Without the lookup the chainless record cannot see the new chain.
            Assert.False(RewindVesselHold.IsRevertLaunchClaim(PadPid, GuidPad, tip, launches, null));
            // A same-named chain in another tree is another chain.
            var other = Rec("X", "tree-X", PadPid, GuidPad, 1200.0, 1400.0);
            other.ChainId = "chain-1";
            Assert.False(RewindVesselHold.IsRevertLaunchClaim(PadPid, GuidPad, other, launches, byId));
        }

        [Fact]
        public void RevertLaunch_ARecordedChainPiece_MergedAway_IsCoveredByTheStoredChain()
        {
            // At the revert the record saw two chain pieces P (index 0) and P2 (index 1). An
            // auto-merge keeps the earlier piece and removes P2; the stored chain still covers
            // P, and a later split's fresh tip on that chain too, without any lookup.
            var p = Rec("P", "tree-P", PadPid, GuidPad, RevertUT, 1200.0);
            p.ChainId = "chain-1";
            var p2 = Rec("P2", "tree-P", PadPid, GuidPad, 1200.0, 1400.0, TerminalState.Orbiting);
            p2.ChainId = "chain-1";
            p2.ChainIndex = 1;
            var launches = PadLaunchRecord(p, p2);
            var only = Assert.Single(launches);
            Assert.Equal(new[] { "P", "P2" }, only.RecordingIds.ToArray());
            var chain = Assert.Single(only.Chains);
            Assert.Equal("tree-P", chain.TreeId);
            Assert.Equal("chain-1", chain.ChainId);

            var reSplit = Rec("P3", "tree-P", PadPid, GuidPad, 1300.0, 1400.0, TerminalState.Orbiting);
            reSplit.ChainId = "chain-1";
            Assert.True(RewindVesselHold.IsRevertLaunchClaim(PadPid, GuidPad, reSplit, launches, null));
            // A chainless recording of the same tree is not one of the record's.
            var chainless = Rec("Q", "tree-P", PadPid, GuidPad, 1500.0, 1600.0);
            Assert.False(RewindVesselHold.IsRevertLaunchClaim(PadPid, GuidPad, chainless, launches, null));
        }

        [Fact]
        public void StockRevertSelection_AlreadyHeld_MatchesPidAndAKnownGuid()
        {
            var future = new List<ReFlyHoldEntry>
            {
                new ReFlyHoldEntry { Pid = StationPid, FirstClaimUT = 1500.0, Evidence = "changes" },
            };
            // Held for another launch of the same craft: this vessel is not held yet.
            var otherLaunch = new List<RewindVesselHold.Hold>
            {
                new RewindVesselHold.Hold { Entry = new ReFlyHoldEntry { Pid = StationPid, LaunchGuid = GuidB } },
            };
            var selected = RewindVesselHold.SelectStockRevertHoldEntries(
                future, null, otherLaunch, PadPid, GuidPad, pid => GuidA,
                out _, out _, out int alreadyHeld);
            Assert.Single(selected);
            Assert.Equal(0, alreadyHeld);

            // Held for the same launch, or with no guid on the hold (pid fallback): already held.
            foreach (string heldGuid in new[] { GuidA, null })
            {
                var same = new List<RewindVesselHold.Hold>
                {
                    new RewindVesselHold.Hold { Entry = new ReFlyHoldEntry { Pid = StationPid, LaunchGuid = heldGuid } },
                };
                selected = RewindVesselHold.SelectStockRevertHoldEntries(
                    future, null, same, PadPid, GuidPad, pid => GuidA,
                    out _, out _, out alreadyHeld);
                Assert.Empty(selected);
                Assert.Equal(1, alreadyHeld);
            }
        }

        [Fact]
        public void IsRevertLaunchVessel_NeedsPidAndBothGuidsEqual()
        {
            Assert.True(RewindVesselHold.IsRevertLaunchVessel(PadPid, GuidPad, PadPid, GuidPad));
            Assert.True(RewindVesselHold.IsRevertLaunchVessel(PadPid, GuidPad.ToUpperInvariant(), PadPid, GuidPad));
            Assert.False(RewindVesselHold.IsRevertLaunchVessel(PadPid, GuidA, PadPid, GuidPad));
            Assert.False(RewindVesselHold.IsRevertLaunchVessel(PadPid, null, PadPid, GuidPad));
            Assert.False(RewindVesselHold.IsRevertLaunchVessel(PadPid, GuidPad, PadPid, null));
            Assert.False(RewindVesselHold.IsRevertLaunchVessel(8u, GuidPad, PadPid, GuidPad));
            Assert.False(RewindVesselHold.IsRevertLaunchVessel(0u, GuidPad, 0u, GuidPad));
        }

        [Fact]
        public void AddHolds_KeepsMemorysHolds_AndAddsOnlyNewPids()
        {
            RewindVesselHold.Replace(new List<RewindVesselHold.Hold>
            {
                new RewindVesselHold.Hold { Entry = new ReFlyHoldEntry { Pid = 5u, FirstClaimUT = 900.0 } },
            }, "test");

            int added = RewindVesselHold.AddHolds(new List<RewindVesselHold.Hold>
            {
                new RewindVesselHold.Hold { Entry = new ReFlyHoldEntry { Pid = 5u, FirstClaimUT = 1900.0 } },
                new RewindVesselHold.Hold { Entry = new ReFlyHoldEntry { Pid = StationPid, FirstClaimUT = 1500.0 } },
                null,
            }, "stock-revert");

            Assert.Equal(1, added);
            Assert.Equal(2, RewindVesselHold.Holds.Count);
            Assert.Equal(900.0, RewindVesselHold.Holds[0].Entry.FirstClaimUT);
            Assert.Equal(StationPid, RewindVesselHold.Holds[1].Entry.Pid);
            Assert.Contains(logLines, l => l.Contains("[RewindHold]")
                && l.Contains("Rewind vessel holds added: before=1 added=1 after=2 reason=stock-revert"));
            Assert.Equal(0, RewindVesselHold.AddHolds(null, "none"));
        }

        [Fact]
        public void AddHolds_MatchesPidAndAKnownGuid()
        {
            RewindVesselHold.Replace(new List<RewindVesselHold.Hold>
            {
                new RewindVesselHold.Hold { Entry = new ReFlyHoldEntry { Pid = StationPid, LaunchGuid = GuidB } },
            }, "test");

            int added = RewindVesselHold.AddHolds(new List<RewindVesselHold.Hold>
            {
                new RewindVesselHold.Hold { Entry = new ReFlyHoldEntry { Pid = StationPid, LaunchGuid = GuidA } },
            }, "stock-revert");
            Assert.Equal(1, added);
            Assert.Equal(2, RewindVesselHold.Holds.Count);

            added = RewindVesselHold.AddHolds(new List<RewindVesselHold.Hold>
            {
                new RewindVesselHold.Hold { Entry = new ReFlyHoldEntry { Pid = StationPid, LaunchGuid = GuidA } },
                new RewindVesselHold.Hold { Entry = new ReFlyHoldEntry { Pid = StationPid, LaunchGuid = null } },
            }, "stock-revert");
            Assert.Equal(0, added);
            Assert.Equal(2, RewindVesselHold.Holds.Count);
        }

        // ---------- a revert into FLIGHT leaves the vessel list alone ---------

        private static ProtoVessel MakeProtoVessel(uint pid, string guid)
        {
            var pv = (ProtoVessel)FormatterServices.GetUninitializedObject(typeof(ProtoVessel));
            pv.persistentId = pid;
            pv.vesselID = new Guid(guid);
            pv.vesselName = "pv" + pid;
            return pv;
        }

        [Fact]
        public void StockRevertStripsWorld_OnlyOutsideFlight()
        {
            Assert.False(ParsekScenario.StockRevertStripsWorld(GameScenes.FLIGHT));
            Assert.True(ParsekScenario.StockRevertStripsWorld(GameScenes.EDITOR));
            Assert.True(ParsekScenario.StockRevertStripsWorld(GameScenes.SPACECENTER));
        }

        [Fact]
        public void HoldWorldVessels_IntoFlight_KeepsEveryIndex_AndStillHolds()
        {
            // Stock focuses FlightGlobals.Vessels[FocusVesselAfterLoad] after this OnLoad: the
            // station listed before the pad vessel must not move the pad vessel's index.
            var station = MakeProtoVessel(StationPid, GuidA);
            var pad = MakeProtoVessel(PadPid, GuidPad);
            var world = new List<ProtoVessel> { station, pad };
            var entries = new List<ReFlyHoldEntry>
            {
                new ReFlyHoldEntry { Pid = StationPid, LaunchGuid = GuidA, FirstClaimUT = 1500.0, Evidence = "changes" },
            };

            var held = ParsekScenario.HoldWorldVessels(world, entries, "test", out int notInWorld, out _,
                removeFromWorld: ParsekScenario.StockRevertStripsWorld(GameScenes.FLIGHT));

            Assert.Single(held);
            Assert.Equal(StationPid, held[0].Entry.Pid);
            Assert.Equal(0, notInWorld);
            Assert.Equal(2, world.Count);
            Assert.Same(station, world[0]);
            Assert.Same(pad, world[1]);

            // Into the editor the vessel leaves the list, as a plain rewind does.
            held = ParsekScenario.HoldWorldVessels(world, entries, "test", out _, out _,
                removeFromWorld: ParsekScenario.StockRevertStripsWorld(GameScenes.EDITOR));
            Assert.Single(held);
            Assert.Single(world);
            Assert.Same(pad, world[0]);
        }

        [Fact]
        public void StockRevertPass_IsWiredAfterTheSpawnReconcile_AndReadsTheSharedScan()
        {
            string onLoad = ReadSource("Controllers/ParsekScenario.cs");
            int reconcile = onLoad.IndexOf("ReconcileSpawnStateAfterStrip(\n                        CollectSurvivingVesselIdentities(flightStateForReconcile.protoVessels)", StringComparison.Ordinal);
            int revert = onLoad.IndexOf("else if (refinedLoadKind == LoadKind.StockRevert)", StringComparison.Ordinal);
            int pass = onLoad.IndexOf("ApplyStockRevertVesselHolds(recordings, KerbalsModule.ReadLoadedSaveUT(), HighLogic.LoadedScene);", StringComparison.Ordinal);
            Assert.True(reconcile >= 0 && reconcile < revert && revert < pass);

            string hold = ReadSource("Controllers/ParsekScenario.RewindVesselHold.cs");
            string body = Between(hold, "private void ApplyStockRevertVesselHolds(", "internal static List<(uint pid, string guid, IList<string> crew)> ReadVesselCrews(");
            int scan = body.IndexOf("ScanLiveCommittedFutureUses(", StringComparison.Ordinal);
            int select = body.IndexOf("RewindVesselHold.SelectStockRevertHoldEntries(", StringComparison.Ordinal);
            int collect = body.IndexOf("CollectRevertLaunchClaimants(\n                    launchPid, launchGuid, RecordingStore.CommittedTrees, scan.Ers, scan.Els,\n                    changeClaims,", StringComparison.Ordinal);
            int record = body.IndexOf("RewindVesselHold.AddRevertLaunch(\n                    launchPid, launchGuid, revertClaimants, RewindHoldSourceStockRevert);", StringComparison.Ordinal);
            int recordGuard = body.IndexOf("if (launchVesselSkipped > 0)", StringComparison.Ordinal);
            int strip = body.IndexOf("bool strip = StockRevertStripsWorld(landingScene);", StringComparison.Ordinal);
            int take = body.IndexOf("HoldWorldVessels(", StringComparison.Ordinal);
            int add = body.IndexOf("RewindVesselHold.AddHolds(held, RewindHoldSourceStockRevert);", StringComparison.Ordinal);
            int keepReturn = body.IndexOf("if (held.Count <= 0 || !strip)\n                return;", StringComparison.Ordinal);
            int reconcileAfterStrip = body.IndexOf("ReconcileSpawnStateAfterStrip(", StringComparison.Ordinal);
            Assert.True(select < recordGuard && recordGuard < collect && collect < record);
            Assert.True(scan >= 0 && scan < select && select < record && record < strip && strip < take
                && take < add && add < keepReturn && keepReturn < reconcileAfterStrip);
            Assert.Contains("removeFromWorld: strip);", body);
            Assert.DoesNotContain("RewindVesselHold.RevertLaunches", body);
            // The scan reads the revert launches itself, per claim.
            string live = Between(hold, "internal static CommittedFutureUseScan ScanLiveCommittedFutureUses(", "internal static List<RewindVesselHold.Hold> HoldWorldVessels(");
            Assert.Contains("RewindVesselHold.RevertLaunches, out changeClaims);", live);
            Assert.DoesNotContain("RewindVesselHold.Replace(", body);
            Assert.DoesNotContain(".RemoveAt(", body);
            Assert.DoesNotContain("protoVessels.Remove(", body);

            // The one vessel-list edit of the hold is behind the flag.
            string world = Between(hold, "internal static List<RewindVesselHold.Hold> HoldWorldVessels(", "internal static bool StockRevertStripsWorld(");
            Assert.Contains("if (removeFromWorld)\n                    protoVessels.RemoveAt(index);", world);
            Assert.Equal(1, Count(world, ".RemoveAt("));
        }

        [Fact]
        public void RevertLaunches_TravelWithTheHolds_AndAClearingLoadDropsThem()
        {
            string hold = ReadSource("Controllers/ParsekScenario.RewindVesselHold.cs");
            string load = Between(hold, "private static void LoadRewindVesselHolds(", "internal static double ResolveRescueCarryLandingUT(");
            string save = Between(load, "case LoadReconcileAction.Save:", "case LoadReconcileAction.Clear:");
            Assert.Contains("RewindVesselHold.ReplaceRevertLaunches(\n                        RewindVesselHold.LoadRevertLaunchesFrom(node)", save);
            string clear = Between(load, "case LoadReconcileAction.Clear:", "default:");
            Assert.Contains("RewindVesselHold.ReplaceRevertLaunches(null,", clear);
            Assert.DoesNotContain("ReplaceRevertLaunches", load.Substring(load.IndexOf("default:", StringComparison.Ordinal)));
        }

        // ---------- GC-2 / Fly gate ------------------------------------------

        [Fact]
        public void Gate_SelectFutureUse_FindsTheVesselsUse()
        {
            var entries = new List<ReFlyHoldEntry>
            {
                new ReFlyHoldEntry { Pid = PadPid, Evidence = "flies" },
                new ReFlyHoldEntry { Pid = StationPid, Evidence = "changes" },
            };
            Assert.Equal("changes", ClaimedVesselDisposalGate.SelectFutureUse(entries, StationPid).Evidence);
            Assert.Null(ClaimedVesselDisposalGate.SelectFutureUse(entries, 99u));
            Assert.Null(ClaimedVesselDisposalGate.SelectFutureUse(null, StationPid));
            Assert.Null(ClaimedVesselDisposalGate.SelectFutureUse(entries, 0u));
        }

        [Fact]
        public void Gate_AFutureUseGreysFlyAndRecover_WithTheNeutralReason()
        {
            ClaimedVesselDisposalGate.UtOverrideForTesting = () => RevertUT;
            ClaimedVesselDisposalGate.FutureUseOverrideForTesting = (pid, guid, crew, so, now) =>
                pid == StationPid && guid == GuidA
                    ? new ReFlyHoldEntry { Pid = pid, LaunchGuid = guid, Evidence = "changes", RecordingId = "T", FirstClaimUT = 1500.0 }
                    : null;

            Assert.True(ClaimedVesselDisposalGate.IsHeldLive(StationPid, GuidA, "test", out GhostChain claiming));
            Assert.Null(claiming);
            Assert.False(ClaimedVesselDisposalGate.IsHeldLive(StationPid, GuidB, "test", out _));
            Assert.True(ClaimedVesselDisposalPatches.RefuseFly(StationPid, GuidA, "Station", "Tracking Station Fly", true));
            Assert.Contains(logLines, l => l.Contains("[ClaimedVessel]")
                && l.Contains("Blocked Tracking Station Fly of claimed vessel 'Station' pid=42 chainTip=<none>")
                && l.Contains("a committed future flight flies, recovers or changes this vessel later"));
            Assert.Contains(logLines, l => l.Contains("[ClaimedVessel]")
                && l.Contains("Claimed vessel held by a committed future use: pid=42 evidence=changes rec=T"));
            Assert.Equal(
                ReservationExplanation.ClaimedVesselHold(double.NaN, ReservationExplanation.DefaultDateFormatter),
                ClaimedVesselDisposalGate.HoldSentence(null));
        }

        [Fact]
        public void Gate_ReadsTheSharedScan_OverTheCommittedTrees()
        {
            // End to end through ParsekScenario.ScanLiveCommittedFutureUses: the committed tree
            // whose every leaf crashed claims no chain, and the gate still holds the station.
            var tree = DockThenCrashTree(GuidA);
            RecordingStore.AddCommittedTreeForTesting(tree);
            foreach (Recording rec in tree.Recordings.Values)
                RecordingStore.AddCommittedInternal(rec);
            ClaimedVesselDisposalGate.UtOverrideForTesting = () => RevertUT;

            Assert.True(ClaimedVesselDisposalGate.IsHeldLive(StationPid, GuidA, "test", out GhostChain claiming));
            Assert.Null(claiming);
            // Another launch of the station's craft, and the clock past the dock: not held.
            Assert.False(ClaimedVesselDisposalGate.IsHeldLive(StationPid, GuidB, "test", out _));
            ClaimedVesselDisposalGate.UtOverrideForTesting = () => 1600.0;
            Assert.False(ClaimedVesselDisposalGate.IsHeldLive(StationPid, GuidA, "test", out _));
        }

        private static void CommitTree(RecordingTree tree)
        {
            RecordingStore.AddCommittedTreeForTesting(tree);
            foreach (Recording rec in tree.Recordings.Values)
                RecordingStore.AddCommittedInternal(rec);
        }

        private static void CommitPadFlight()
        {
            // A tree committed during the reverted flight flies its own launch vessel after the
            // reverted clock; after a Revert to Launch that vessel is the pad vessel.
            CommitTree(PadFlightTree());
            ClaimedVesselDisposalGate.UtOverrideForTesting = () => RevertUT + 1.0;
        }

        [Fact]
        public void Gate_TheRevertedFlightsPadVessel_InMemory_IsNotGreyed()
        {
            CommitPadFlight();
            Assert.True(ClaimedVesselDisposalGate.IsHeldLive(PadPid, GuidPad, "test", out _));

            // The revert recorded it with its own tree: not greyed, whatever the scene entry.
            Assert.Equal(1, RewindVesselHold.AddRevertLaunch(
                PadPid, GuidPad, new[] { RecordingStore.CommittedRecordings[0] }, "stock-revert"));
            SceneEntryVesselScope.SceneEntryActiveVesselPid = StationPid;
            SceneEntryVesselScope.SceneEntryActiveVesselGuid = GuidA;
            Assert.False(ClaimedVesselDisposalGate.IsHeldLive(PadPid, GuidPad, "test", out _));
            Assert.Contains(logLines, l => l.Contains("[RewindHold]")
                && l.Contains("Revert launch vessel recorded: pid=7 guid=" + GuidPad + " recordings=P chains=0 newRecordings=1"));

            // A later tree docks to it at 1500: held again for that dock.
            CommitTree(LaterDockToPadVesselTree());
            Assert.True(ClaimedVesselDisposalGate.IsHeldLive(PadPid, GuidPad, "test", out _));
            Assert.Contains(logLines, l => l.Contains("Claimed vessel held by a committed future use: pid=7 evidence=changes rec=R"));
        }

        [Fact]
        public void Gate_TheRevertedFlightsPadVessel_AfterAColdReload_IsNotGreyed()
        {
            CommitPadFlight();
            Recording padFlight = RecordingStore.CommittedRecordings[0];
            padFlight.ChainId = "chain-1";
            RewindVesselHold.AddRevertLaunch(PadPid, GuidPad, new[] { padFlight }, "stock-revert");
            var parsekNode = new ConfigNode("SCENARIO");
            RewindVesselHold.SaveInto(parsekNode);
            Assert.NotNull(parsekNode.GetNode(RewindVesselHold.NodeName));

            // Save, quit, cold load: memory and the scene-entry value are gone; the load
            // installs the save's revert launches beside its holds.
            RewindVesselHold.ResetForTesting();
            SceneEntryVesselScope.ResetForTesting();
            Assert.True(ClaimedVesselDisposalGate.IsHeldLive(PadPid, GuidPad, "test", out _));
            RewindVesselHold.Replace(RewindVesselHold.LoadFrom(parsekNode), "load Cold");
            RewindVesselHold.ReplaceRevertLaunches(RewindVesselHold.LoadRevertLaunchesFrom(parsekNode), "load Cold");

            var only = Assert.Single(RewindVesselHold.RevertLaunches);
            Assert.Equal(PadPid, only.Pid);
            Assert.Equal(GuidPad, only.Guid);
            Assert.Equal(new[] { "P" }, only.RecordingIds.ToArray());
            var savedChain = Assert.Single(only.Chains);
            Assert.Equal("tree-P", savedChain.TreeId);
            Assert.Equal("chain-1", savedChain.ChainId);
            Assert.Empty(RewindVesselHold.Holds);
            Assert.False(ClaimedVesselDisposalGate.IsHeldLive(PadPid, GuidPad, "test", out _));

            // A clearing load (a rewind) drops it.
            RewindVesselHold.ReplaceRevertLaunches(null, "load PlainRewind");
            Assert.True(ClaimedVesselDisposalGate.IsHeldLive(PadPid, GuidPad, "test", out _));
        }

        [Fact]
        public void ReviewCell_B_AHandedBackStation_IsHeldLiveForALaterTreesDock()
        {
            RewindVesselHold.AddRevertLaunch(StationPid, GuidA, new[] { StationFlight() }, "stock-revert");
            CommitTree(DockThenCrashTree(GuidA));
            ClaimedVesselDisposalGate.UtOverrideForTesting = () => RevertUT;
            Assert.True(ClaimedVesselDisposalGate.IsHeldLive(StationPid, GuidA, "test", out GhostChain claiming));
            Assert.Null(claiming);
        }

        [Fact]
        public void AddRevertLaunch_NeedsPidGuidAndClaimants_AndMerges()
        {
            var pRec = PadRec(PadFlightTree());
            var nRec = Rec("N", "tree-N", PadPid, GuidPad, 1100.0, 1200.0);
            nRec.ChainId = "chain-n";
            var p = new[] { pRec };
            Assert.Equal(0, RewindVesselHold.AddRevertLaunch(PadPid, null, p, "t"));
            Assert.Equal(0, RewindVesselHold.AddRevertLaunch(0u, GuidPad, p, "t"));
            Assert.Equal(0, RewindVesselHold.AddRevertLaunch(PadPid, GuidPad, new Recording[0], "t"));
            Assert.Equal(0, RewindVesselHold.AddRevertLaunch(PadPid, GuidPad, new Recording[] { null }, "t"));
            Assert.Empty(RewindVesselHold.RevertLaunches);
            Assert.Equal(1, RewindVesselHold.AddRevertLaunch(PadPid, GuidPad, p, "t"));
            Assert.Equal(0, RewindVesselHold.AddRevertLaunch(PadPid, GuidPad.ToUpperInvariant(), p, "t"));
            Assert.Equal(1, RewindVesselHold.AddRevertLaunch(PadPid, GuidPad, new[] { pRec, nRec, nRec }, "t"));
            var only = Assert.Single(RewindVesselHold.RevertLaunches);
            Assert.Equal(new[] { "P", "N" }, only.RecordingIds.ToArray());
            var onlyChain = Assert.Single(only.Chains);
            Assert.Equal("tree-N", onlyChain.TreeId);
            Assert.Equal("chain-n", onlyChain.ChainId);
            Assert.NotNull(RewindVesselHold.FindRevertLaunch(PadPid, GuidPad, RewindVesselHold.RevertLaunches));
            Assert.Null(RewindVesselHold.FindRevertLaunch(PadPid, GuidA, RewindVesselHold.RevertLaunches));
            Assert.Null(RewindVesselHold.FindRevertLaunch(PadPid, null, RewindVesselHold.RevertLaunches));
        }

        [Fact]
        public void Gate_NoCommittedRecording_ReadsNeitherClockNorVessels()
        {
            ClaimedVesselDisposalGate.UtOverrideForTesting = () => throw new InvalidOperationException("clock read");
            Assert.False(ClaimedVesselDisposalGate.IsHeldLive(StationPid, GuidA, "test", out _));
            Assert.DoesNotContain(logLines, l => l.Contains("Claimed-vessel check threw"));
        }

        private static string Between(string text, string start, string end)
        {
            int a = text.IndexOf(start, StringComparison.Ordinal);
            Assert.True(a >= 0, "missing: " + start);
            int b = text.IndexOf(end, a, StringComparison.Ordinal);
            Assert.True(b > a, "missing: " + end);
            return text.Substring(a, b - a);
        }

        private static int Count(string text, string needle)
        {
            int n = 0;
            for (int i = text.IndexOf(needle, StringComparison.Ordinal); i >= 0;
                 i = text.IndexOf(needle, i + needle.Length, StringComparison.Ordinal))
                n++;
            return n;
        }

        private static string ReadSource(string relative)
        {
            string dir = AppDomain.CurrentDomain.BaseDirectory;
            for (int i = 0; i < 10 && !string.IsNullOrEmpty(dir); i++)
            {
                string candidate = System.IO.Path.Combine(dir, "Source", "Parsek", relative);
                if (System.IO.File.Exists(candidate))
                    return SourceScanText.StripCSharpComments(SourceTextCache.ReadAllText(candidate)).Replace("\r\n", "\n");
                dir = System.IO.Path.GetDirectoryName(dir);
            }
            throw new System.IO.FileNotFoundException(relative);
        }
    }
}
