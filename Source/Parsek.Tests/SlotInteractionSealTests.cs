using System;
using System.Collections.Generic;
using System.IO;
using Xunit;

namespace Parsek.Tests
{
    /// <summary>
    /// The interaction seal (owner rulings 2026-11-30, design section 1.8): a Re-Fly slot whose
    /// vessel a later committed mission docks with, boards, grabs, adopts or flies, or that a
    /// supply route delivers to, is sealed.
    /// The Unfinished Flights classifier, the Stash resolver and the Re-Fly start gate all read
    /// it, so no entry point re-flies it. Shape of the WL-5S reading (bdock-recorded): mission A
    /// separates the station (slot 0, the focus slot, Orbiting) from a spent stage (slot 1,
    /// crashed) at UT 382.7; mission B docks to the station at UT 8949.3.
    /// </summary>
    [Collection("Sequential")]
    public partial class SlotInteractionSealTests : IDisposable
    {
        private const uint StationPid = 3620499050u;
        private const uint StagePid = 3702669050u;
        private const uint ShipPid = 3488240671u;
        private const string StationGuid = "aaaaaaaa000000000000000000000001";
        private const string StageGuid = "aaaaaaaa000000000000000000000002";
        private const string ShipGuid = "bbbbbbbb000000000000000000000001";
        private const double RpUT = 382.7;
        private const double DockUT = 8949.3;

        private readonly List<string> logLines = new List<string>();
        private readonly GameScenes previousScene;
        private readonly string tempDir;

        public SlotInteractionSealTests()
        {
            ParsekLog.ResetTestOverrides();
            ParsekLog.SuppressLogging = false;
            RecordingStore.SuppressLogging = true;
            ParsekLog.VerboseOverrideForTesting = true;
            ParsekLog.TestSinkForTesting = line => logLines.Add(line);
            ParsekLog.ResetRateLimitsForTesting();

            RecordingStore.ResetForTesting();
            Ledger.ResetForTesting();
            Parsek.Logistics.RouteStore.ResetForTesting();
            VesselNameStore.ResetForTesting();
            EffectiveState.ResetCachesForTesting();
            ParsekScenario.ResetInstanceForTesting();
            RewindInvokeContext.Clear();
            RewindInvoker.PreconditionCache.InvalidateForTesting();

            previousScene = HighLogic.LoadedScene;
            HighLogic.LoadedScene = GameScenes.FLIGHT;
            tempDir = Path.Combine(Path.GetTempPath(), "parsek-seal-" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(tempDir);
        }

        public void Dispose()
        {
            HighLogic.LoadedScene = previousScene;
            RewindInvokeContext.Clear();
            RewindInvoker.PreconditionCache.InvalidateForTesting();
            RewindInvoker.ResolveAbsoluteQuicksavePathOverrideForTesting = null;
            RewindInvoker.PartLoaderPrecondition.PartExistsOverrideForTesting = null;
            RewindInvoker.NowUtProviderForTesting = null;
            RewindPointReaper.ResetTestOverrides();
            MergeDialog.ReShowRefusedMergeDialogForTesting = null;
            ParsekLog.ResetRateLimitsForTesting();
            ParsekLog.ResetTestOverrides();
            ParsekLog.SuppressLogging = true;
            RecordingStore.ResetForTesting();
            Ledger.ResetForTesting();
            Parsek.Logistics.RouteStore.ResetForTesting();
            VesselNameStore.ResetForTesting();
            EffectiveState.ResetCachesForTesting();
            ParsekScenario.ResetInstanceForTesting();
            try { if (Directory.Exists(tempDir)) Directory.Delete(tempDir, recursive: true); }
            catch { }
        }

        // ---------------------------------------------------------------- builders

        private static Recording Rec(string id, string treeId, uint pid, string guid,
            double startUT, double endUT, TerminalState? terminal,
            MergeState state = MergeState.Immutable, string parentBp = null)
        {
            return new Recording
            {
                RecordingId = id,
                VesselName = id,
                TreeId = treeId,
                VesselPersistentId = pid,
                RecordedVesselGuid = guid,
                ExplicitStartUT = startUT,
                ExplicitEndUT = endUT,
                TerminalStateValue = terminal,
                MergeState = state,
                ParentBranchPointId = parentBp,
            };
        }

        private static RecordingTree Tree(string id, params Recording[] recs)
        {
            var tree = new RecordingTree { Id = id, TreeName = "Tree_" + id };
            foreach (Recording r in recs)
                tree.AddOrReplaceRecording(r);
            return tree;
        }

        private static void Commit(RecordingTree tree)
        {
            foreach (Recording r in tree.Recordings.Values)
                RecordingStore.AddRecordingWithTreeForTesting(r, tree.Id);
            RecordingStore.CommittedTrees.Add(tree);
        }

        /// <summary>Mission A: the root stack separates the station (slot 0) and the stage
        /// (slot 1) at the rewind point.</summary>
        private static RecordingTree MissionA(MergeState stationState = MergeState.Immutable)
        {
            var root = Rec("a_root", "tree_a", StationPid, StationGuid, 300, RpUT, null);
            root.ChildBranchPointId = "bp_sep";
            var station = Rec("a_station", "tree_a", StationPid, StationGuid, RpUT, 387,
                TerminalState.Orbiting, stationState, "bp_sep");
            var stage = Rec("a_stage", "tree_a", StagePid, StageGuid, RpUT, 500,
                TerminalState.Destroyed, MergeState.CommittedProvisional, "bp_sep");
            RecordingTree tree = Tree("tree_a", root, station, stage);
            tree.RootRecordingId = root.RecordingId;
            tree.BranchPoints.Add(new BranchPoint
            {
                Id = "bp_sep",
                UT = RpUT,
                Type = BranchPointType.JointBreak,
                ParentRecordingIds = new List<string> { "a_root" },
                ChildRecordingIds = new List<string> { "a_station", "a_stage" },
                RewindPointId = "rp_a",
            });
            return tree;
        }

        /// <summary>Mission B: a ship that docks to the station (no stamped partner guid, the
        /// fixture-era shape, unless <paramref name="stampedGuid"/> is given).</summary>
        private static RecordingTree MissionBDocks(string stampedGuid = null, double dockUT = DockUT)
        {
            var ship = Rec("b_ship", "tree_b", ShipPid, ShipGuid, 8000, dockUT, TerminalState.Docked);
            ship.ChildBranchPointId = "bp_dock";
            var merged = Rec("b_merged", "tree_b", ShipPid, ShipGuid, dockUT, 9200, TerminalState.Orbiting);
            merged.ParentBranchPointId = "bp_dock";
            RecordingTree tree = Tree("tree_b", ship, merged);
            tree.RootRecordingId = ship.RecordingId;
            tree.BranchPoints.Add(new BranchPoint
            {
                Id = "bp_dock",
                UT = dockUT,
                Type = BranchPointType.Dock,
                ParentRecordingIds = new List<string> { "b_ship" },
                ChildRecordingIds = new List<string> { "b_merged" },
                TargetVesselPersistentId = StationPid,
                TargetVesselGuid = stampedGuid,
            });
            return tree;
        }

        private static RewindPoint RpA()
        {
            return new RewindPoint
            {
                RewindPointId = "rp_a",
                BranchPointId = "bp_sep",
                UT = RpUT,
                FocusSlotIndex = 0,
                SessionProvisional = false,
                QuicksaveFilename = "Parsek/RewindPoints/rp_a.sfs",
                ChildSlots = new List<ChildSlot>
                {
                    new ChildSlot { SlotIndex = 0, OriginChildRecordingId = "a_station", Controllable = true },
                    new ChildSlot { SlotIndex = 1, OriginChildRecordingId = "a_stage", Controllable = true },
                },
            };
        }

        private RewindPoint InstallScenario(RewindPoint rp)
        {
            ParsekScenario.SetInstanceForTesting(new ParsekScenario
            {
                RecordingSupersedes = new List<RecordingSupersedeRelation>(),
                RecordingRewindRetirements = new List<RecordingRewindRetirement>(),
                LedgerTombstones = new List<LedgerTombstone>(),
                RewindPoints = new List<RewindPoint> { rp },
            });
            EffectiveState.ResetCachesForTesting();
            string path = Path.Combine(tempDir, Guid.NewGuid().ToString("N") + ".sfs");
            File.WriteAllText(path, "GAME\n{\n  FLIGHTSTATE\n  {\n  }\n}\n");
            RewindInvoker.ResolveAbsoluteQuicksavePathOverrideForTesting = _ => path;
            RewindInvoker.PartLoaderPrecondition.PartExistsOverrideForTesting = _ => true;
            RewindInvoker.NowUtProviderForTesting = () => 9500.0;
            return rp;
        }

        private static List<Recording> Slot(RecordingTree a, string id)
            => new List<Recording> { a.Recordings[id] };

        private static List<RecordingTree> Trees(params RecordingTree[] trees)
            => new List<RecordingTree>(trees);

        // ---------------------------------------------------------------- pure predicate

        [Fact]
        public void Pure_ALaterMissionDocksToTheSlotVessel_Seals()
        {
            RecordingTree a = MissionA();
            SlotInteractionSeal.SealingClaim claim;
            Assert.True(SlotInteractionSeal.TryFindSealingClaim(
                RpUT, Slot(a, "a_station"), "tree_a", Trees(a, MissionBDocks()), null, null, null, null, out claim));
            Assert.Equal("tree_b", claim.TreeId);
            Assert.Equal("bp_dock", claim.BranchPointId);
            Assert.Equal("Dock", claim.Kind);
            Assert.Equal("b_ship", claim.ClaimantRecordingId);
            Assert.Equal(DockUT, claim.UT);
            Assert.Equal("a_station", claim.SlotRecordingId);
        }

        [Fact]
        public void Pure_TheOtherHalf_StaysUnsealed()
        {
            RecordingTree a = MissionA();
            SlotInteractionSeal.SealingClaim claim;
            Assert.False(SlotInteractionSeal.TryFindSealingClaim(
                RpUT, Slot(a, "a_stage"), "tree_a", Trees(a, MissionBDocks()), null, null, null, null, out claim));
        }

        private const uint TugPid = 3702669777u;
        private const string TugGuid = "aaaaaaaa000000000000000000000003";
        private const uint SpawnPid = 4100000001u;
        private const string SpawnGuid = "dddddddd000000000000000000000001";
        private const double SiblingDockUT = 5100.0;

        /// <summary>Mission A separates a station (slot 0) and a tug (slot 1) at the rewind
        /// point and commits with both real. Later the tug is flown from the Tracking Station
        /// (tree A resumes with the same id: a switch continuation) and docks to the station,
        /// a finished leaf, so the dock has ONE parent, the tug, and the station's tip no
        /// child branch point.</summary>
        private static RecordingTree MissionAWithTugDockingLater(bool dockTargetsStation = true)
        {
            RecordingTree tree = MissionA();
            Recording tug = tree.Recordings["a_stage"];
            tug.VesselPersistentId = TugPid;
            tug.RecordedVesselGuid = TugGuid;
            tug.TerminalStateValue = TerminalState.Orbiting;
            tug.ExplicitEndUT = 400;
            tug.ChildBranchPointId = "bp_switch";
            var tug2 = Rec("a_tug2", "tree_a", TugPid, TugGuid, 5000, SiblingDockUT, TerminalState.Docked,
                parentBp: "bp_switch");
            tug2.ChildBranchPointId = "bp_tugdock";
            var merged = Rec("a_merged", "tree_a", TugPid, TugGuid, SiblingDockUT, 5300, TerminalState.Orbiting,
                parentBp: "bp_tugdock");
            tree.AddOrReplaceRecording(tug2);
            tree.AddOrReplaceRecording(merged);
            tree.BranchPoints.Add(new BranchPoint
            {
                Id = "bp_switch",
                UT = 5000,
                Type = BranchPointType.VesselSwitchContinuation,
                ParentRecordingIds = new List<string> { "a_stage" },
                ChildRecordingIds = new List<string> { "a_tug2" },
            });
            tree.BranchPoints.Add(new BranchPoint
            {
                Id = "bp_tugdock",
                UT = SiblingDockUT,
                Type = BranchPointType.Dock,
                ParentRecordingIds = new List<string> { "a_tug2" },
                ChildRecordingIds = new List<string> { "a_merged" },
                TargetVesselPersistentId = dockTargetsStation ? StationPid : 0u,
            });
            return tree;
        }

        // catches: the whole-tree skip. A sibling vessel of the slot's own mission that docks
        // to the slot vessel later (a one-parent dock: the station was a finished leaf) is a
        // claim the chain walker makes, so the station's slot must be sealed by it.
        [Fact]
        public void Pure_OwnTree_ASiblingsOneParentDock_Seals_TheSiblingStaysOpen()
        {
            RecordingTree a = MissionAWithTugDockingLater();
            SlotInteractionSeal.SealingClaim claim;
            Assert.True(SlotInteractionSeal.TryFindSealingClaim(
                RpUT, Slot(a, "a_station"), "tree_a", Trees(a), null, null, null, null, out claim));
            Assert.Equal("tree_a", claim.TreeId);
            Assert.Equal("bp_tugdock", claim.BranchPointId);
            Assert.Equal("a_tug2", claim.ClaimantRecordingId);
            Assert.Equal(SiblingDockUT, claim.UT);

            // The tug's own dock is its own branch: its slot stays open.
            Assert.False(SlotInteractionSeal.TryFindSealingClaim(
                RpUT, Slot(a, "a_stage"), "tree_a", Trees(a), null, null, null, null, out claim));
        }

        // catches: a closure that crosses the rewind point's own branch point. The station's
        // slot origin is the parent that flew on through the separation, so it parents the
        // separation; the tug that split off there is not the station's own, and its later
        // one-parent dock to the station seals the station's slot.
        [Fact]
        public void Pure_OwnTree_ParentContinuesSlot_TheSplitOffSiblingsDockSeals()
        {
            RecordingTree a = MissionAWithTugDockingLater();
            a.Recordings.Remove("a_station");
            a.BranchPoints[0].ChildRecordingIds.Remove("a_station");
            Recording root = a.Recordings["a_root"];
            root.ExplicitEndUT = 387;
            root.TerminalStateValue = TerminalState.Orbiting;
            SlotInteractionSeal.SealingClaim claim;
            // The separation at the rewind UT is never crossed.
            Assert.True(SlotInteractionSeal.TryFindSealingClaim(
                RpUT, Slot(a, "a_root"), "tree_a", Trees(a), null, null, null, null, out claim));
            Assert.Equal("bp_tugdock", claim.BranchPointId);
            // Nor is the rewind point's own branch point when it was stamped a little later.
            a.BranchPoints[0].UT = RpUT + 0.02;
            Assert.True(SlotInteractionSeal.TryFindSealingClaim(
                RpUT, Slot(a, "a_root"), "tree_a", Trees(a), null, null, "bp_sep", null, out claim));
            Assert.Equal("bp_tugdock", claim.BranchPointId);
        }

        // catches: the same skip on the recording form. A recording of the station's pid that
        // the station's own closure never reaches (the combined vessel kept the station's pid)
        // flies it after the rewind point.
        [Fact]
        public void Pure_OwnTree_ARecordingOfTheVesselOutsideItsClosure_Seals()
        {
            RecordingTree a = MissionAWithTugDockingLater(dockTargetsStation: false);
            a.Recordings["a_merged"].VesselPersistentId = StationPid;
            a.Recordings["a_merged"].RecordedVesselGuid = StationGuid;
            SlotInteractionSeal.SealingClaim claim;
            Assert.True(SlotInteractionSeal.TryFindSealingClaim(
                RpUT, Slot(a, "a_station"), "tree_a", Trees(a), null, null, null, null, out claim));
            Assert.Equal(ReFlyInvokeHold.EvidenceFlies, claim.Kind);
            Assert.Equal("a_merged", claim.ClaimantRecordingId);
        }

        // The slot vessel's own branches inside its tree never seal it (section 1.6): its own
        // EVA and the Board back, its later segments of the same pid, and a dock it was
        // recorded into (a two-parent dock the downstream-branch rules decide).
        [Fact]
        public void Pure_OwnTree_TheSlotVesselsOwnBranches_DoNotSeal()
        {
            RecordingTree a = MissionA();
            a.Recordings["a_station"].ChildBranchPointId = "bp_eva";
            a.AddOrReplaceRecording(Rec("a_station2", "tree_a", StationPid, StationGuid, 387, 600, null,
                parentBp: "bp_eva"));
            a.AddOrReplaceRecording(Rec("a_kerbal", "tree_a", 5555u, null, 387, 590, null, parentBp: "bp_eva"));
            a.AddOrReplaceRecording(Rec("a_station3", "tree_a", StationPid, StationGuid, 590, 700, null,
                parentBp: "bp_board"));
            a.AddOrReplaceRecording(Rec("a_station4", "tree_a", StationPid, StationGuid, 700, 900,
                TerminalState.Orbiting, parentBp: "bp_twodock"));
            a.Recordings["a_station2"].ChildBranchPointId = "bp_board";
            a.Recordings["a_station3"].ChildBranchPointId = "bp_twodock";
            a.BranchPoints.Add(new BranchPoint
            {
                Id = "bp_eva", UT = 387, Type = BranchPointType.EVA,
                ParentRecordingIds = new List<string> { "a_station" },
                ChildRecordingIds = new List<string> { "a_station2", "a_kerbal" },
            });
            a.BranchPoints.Add(new BranchPoint
            {
                Id = "bp_board", UT = 590, Type = BranchPointType.Board,
                ParentRecordingIds = new List<string> { "a_kerbal", "a_station2" },
                ChildRecordingIds = new List<string> { "a_station3" },
                TargetVesselPersistentId = StationPid,
            });
            a.BranchPoints.Add(new BranchPoint
            {
                // The other vessel listed first: its claimant is not the station's, but the
                // station is a parent, so this is the station's own dock.
                Id = "bp_twodock", UT = 700, Type = BranchPointType.Dock,
                ParentRecordingIds = new List<string> { "a_stage", "a_station3" },
                ChildRecordingIds = new List<string> { "a_station4" },
                TargetVesselPersistentId = StationPid,
            });
            SlotInteractionSeal.SealingClaim claim;
            Assert.False(SlotInteractionSeal.TryFindSealingClaim(
                RpUT, Slot(a, "a_station"), "tree_a", Trees(a), null, null, null, null, out claim));
        }

        // The own closure follows a Re-Fly fork through its supersede row: the fork's own
        // later segment is the vessel itself.
        [Fact]
        public void Pure_OwnTree_TheClosureFollowsTheReFlyFork()
        {
            RecordingTree a = MissionA();
            var fork = Rec("a_station_fork", "tree_a", StationPid, StationGuid, RpUT, 500, null);
            fork.ChildBranchPointId = "bp_forkswitch";
            a.AddOrReplaceRecording(fork);
            a.AddOrReplaceRecording(Rec("a_station_fork2", "tree_a", StationPid, StationGuid, 500, 800,
                TerminalState.Orbiting, parentBp: "bp_forkswitch"));
            a.BranchPoints.Add(new BranchPoint
            {
                Id = "bp_forkswitch", UT = 500, Type = BranchPointType.VesselSwitchContinuation,
                ParentRecordingIds = new List<string> { "a_station_fork" },
                ChildRecordingIds = new List<string> { "a_station_fork2" },
            });
            var rows = new List<RecordingSupersedeRelation>
            {
                new RecordingSupersedeRelation
                {
                    RelationId = "rsr_fork", OldRecordingId = "a_station",
                    NewRecordingId = "a_station_fork", UT = RpUT,
                },
            };
            SlotInteractionSeal.SealingClaim claim;
            Assert.False(SlotInteractionSeal.TryFindSealingClaim(
                RpUT, Slot(a, "a_station"), "tree_a", Trees(a), null, rows, null, null, out claim));
            // Without the row the fork reads as an unrelated recording of the station.
            Assert.True(SlotInteractionSeal.TryFindSealingClaim(
                RpUT, Slot(a, "a_station"), "tree_a", Trees(a), null, null, null, null, out claim));
        }

        // catches: a pid-only identity match. A revert-merge spawns the station at its tip
        // with a regenerated pid; a later mission docking to that spawned copy, flying it or a
        // route delivering to it names the spawn pid, never the recorded one.
        [Fact]
        public void Pure_ADockToTheSpawnedTipCopy_Seals()
        {
            RecordingTree a = MissionA();
            SlotInteractionSeal.SealingClaim claim;
            RecordingTree bToSpawn = MissionBDocks(stampedGuid: SpawnGuid);
            bToSpawn.BranchPoints[0].TargetVesselPersistentId = SpawnPid;
            Assert.False(SlotInteractionSeal.TryFindSealingClaim(
                RpUT, Slot(a, "a_station"), "tree_a", Trees(a, bToSpawn), null, null, null, null, out claim));

            a.Recordings["a_station"].SpawnedVesselPersistentId = SpawnPid;
            Assert.True(SlotInteractionSeal.TryFindSealingClaim(
                RpUT, Slot(a, "a_station"), "tree_a", Trees(a, bToSpawn), null, null, null, null, out claim));
            Assert.Equal("bp_dock", claim.BranchPointId);
            Assert.Equal(SpawnPid, claim.Pid);

            var flown = Rec("b_spawn_member", "tree_b", SpawnPid, SpawnGuid, 8500, 8600, TerminalState.Orbiting);
            Assert.True(SlotInteractionSeal.TryFindSealingClaim(
                RpUT, Slot(a, "a_station"), "tree_a", Trees(a, Tree("tree_b", flown)), null, null, null, null, out claim));
            Assert.Equal("b_spawn_member", claim.ClaimantRecordingId);

            Assert.True(SlotInteractionSeal.TryFindDeliveringRoute(
                Slot(a, "a_station"), new[] { DeliveringRoute(SpawnPid, SpawnGuid) }, out claim));
        }

        [Fact]
        public void Pure_AClaimBeforeTheRewindPoint_DoesNotSeal()
        {
            RecordingTree a = MissionA();
            SlotInteractionSeal.SealingClaim claim;
            Assert.False(SlotInteractionSeal.TryFindSealingClaim(
                RpUT, Slot(a, "a_station"), "tree_a", Trees(a, MissionBDocks(dockUT: 350.0)), null, null, null,
                null, out claim));
        }

        [Fact]
        public void Pure_ADifferentLaunchOfTheSameCraft_DoesNotSeal_ButAnUnknownGuidDoes()
        {
            RecordingTree a = MissionA();
            SlotInteractionSeal.SealingClaim claim;
            Assert.False(SlotInteractionSeal.TryFindSealingClaim(
                RpUT, Slot(a, "a_station"), "tree_a",
                Trees(a, MissionBDocks(stampedGuid: "cccccccc000000000000000000000009")), null, null, null, null, out claim));
            Assert.True(SlotInteractionSeal.TryFindSealingClaim(
                RpUT, Slot(a, "a_station"), "tree_a",
                Trees(a, MissionBDocks(stampedGuid: StationGuid)), null, null, null, null, out claim));
            // No guid on either side: a pid match seals (every doubt seals).
            Assert.True(SlotInteractionSeal.TryFindSealingClaim(
                RpUT, Slot(a, "a_station"), "tree_a", Trees(a, MissionBDocks()), null, null, null, null, out claim));
        }

        [Fact]
        public void Pure_TheSealIsPermanent_TheClaimantsTreeIsReadWhole()
        {
            // The predicate takes no supersede rows: a Re-Fly that later superseded the
            // docking flight leaves the dock in the committed tree, so it still seals (C2).
            RecordingTree a = MissionA();
            SlotInteractionSeal.SealingClaim claim;
            Assert.True(SlotInteractionSeal.TryFindSealingClaim(
                RpUT, Slot(a, "a_station"), "tree_a", Trees(a, MissionBDocks()), null, null, null, null, out claim));
            Assert.Equal("bp_dock", claim.BranchPointId);
        }

        [Fact]
        public void Pure_ARendezvousWithoutContact_DoesNotSeal()
        {
            // Mission B flies near the station and leaves: no claiming branch point, and no
            // recording of the station in its tree.
            RecordingTree a = MissionA();
            var ship = Rec("b_ship", "tree_b", ShipPid, ShipGuid, 8000, 9200, TerminalState.Orbiting);
            SlotInteractionSeal.SealingClaim claim;
            Assert.False(SlotInteractionSeal.TryFindSealingClaim(
                RpUT, Slot(a, "a_station"), "tree_a", Trees(a, Tree("tree_b", ship)), null, null, null, null, out claim));
        }

        [Fact]
        public void Pure_ALaterMissionFliesTheSlotVessel_Seals()
        {
            // A later mission adopts or flies the station (a foreign inventory adoption, a
            // standalone switch continuation): its tree records the station's own launch.
            RecordingTree a = MissionA();
            var adopted = Rec("b_station_member", "tree_b", StationPid, StationGuid, 8500, 8600,
                TerminalState.Orbiting);
            SlotInteractionSeal.SealingClaim claim;
            Assert.True(SlotInteractionSeal.TryFindSealingClaim(
                RpUT, Slot(a, "a_station"), "tree_a", Trees(a, Tree("tree_b", adopted)), null, null, null,
                null, out claim));
            Assert.Equal(ReFlyInvokeHold.EvidenceFlies, claim.Kind);
            Assert.Equal("b_station_member", claim.ClaimantRecordingId);
            Assert.Equal(8500, claim.UT);
        }

        [Fact]
        public void Pure_ALaterTrackingStationTermination_Seals_AsARecoveryDoes()
        {
            // Owner ruling Q2 (2026-12-11): a ship terminated in the Tracking Station exists until
            // the termination, then is gone, the same as a recovered one. Another tree's recording
            // of the slot vessel that left it in the world, terminated after the rewind point,
            // seals the slot (kind terminated) the way a recovery row seals it (kind recovery).
            RecordingTree a = MissionA();
            var older = Rec("o_station", "tree_o", StationPid, StationGuid, 100, 300, TerminalState.Orbiting);
            List<RecordingTree> trees = Trees(a, Tree("tree_o", older));
            SlotInteractionSeal.SealingClaim claim;

            var terminated = new List<GameAction>
            {
                new GameAction { Type = GameActionType.VesselTerminated, RecordingId = "o_station", UT = 9000 },
            };
            Assert.True(SlotInteractionSeal.TryFindSealingClaim(
                RpUT, Slot(a, "a_station"), "tree_a", trees, terminated, null, null, null, out claim));
            Assert.Equal(ReFlyInvokeHold.EvidenceTerminated, claim.Kind);
            Assert.Equal("o_station", claim.ClaimantRecordingId);
            Assert.Equal(9000, claim.UT);

            var recovered = new List<GameAction>
            {
                new GameAction { Type = GameActionType.VesselRecovered, RecordingId = "o_station", UT = 9000 },
            };
            Assert.True(SlotInteractionSeal.TryFindSealingClaim(
                RpUT, Slot(a, "a_station"), "tree_a", trees, recovered, null, null, null, out claim));
            Assert.Equal(ReFlyInvokeHold.EvidenceRecovery, claim.Kind);

            // A termination at or before the rewind point is the restored save's own past.
            var early = new List<GameAction>
            {
                new GameAction { Type = GameActionType.VesselTerminated, RecordingId = "o_station", UT = 350 },
            };
            Assert.False(SlotInteractionSeal.TryFindSealingClaim(
                RpUT, Slot(a, "a_station"), "tree_a", trees, early, null, null, null, out claim));
        }

        [Fact]
        public void Pure_AnUndockSplitClaim_ReadsTheChildAsClaimant_AndTheEarliestUseWins()
        {
            RecordingTree a = MissionA();
            RecordingTree b = MissionBDocks();
            b.BranchPoints.Add(new BranchPoint
            {
                Id = "bp_undock",
                UT = 9100,
                Type = BranchPointType.Undock,
                ParentRecordingIds = new List<string> { "b_merged" },
                ChildRecordingIds = new List<string> { "b_station_after" },
                TargetVesselPersistentId = StationPid,
            });
            SlotInteractionSeal.SealingClaim claim;
            RecordingTree undockOnly = MissionBDocks();
            undockOnly.BranchPoints.Clear();
            undockOnly.BranchPoints.Add(b.BranchPoints[1]);
            Assert.True(SlotInteractionSeal.TryFindSealingClaim(
                RpUT, Slot(a, "a_station"), "tree_a", Trees(a, undockOnly), null, null, null, null, out claim));
            Assert.Equal("Undock", claim.Kind);
            Assert.Equal("b_station_after", claim.ClaimantRecordingId);

            Assert.True(SlotInteractionSeal.TryFindSealingClaim(
                RpUT, Slot(a, "a_station"), "tree_a", Trees(a, b), null, null, null, null, out claim));
            Assert.Equal("bp_dock", claim.BranchPointId);
        }

        // ---------------------------------------------------------------- live readers

        // catches: the WL-5S re-fly. The station slot was offered (Stash then Fly) and the seam
        // invoked it, though the docking mission fixed the station's history.
        [Fact]
        public void Live_DockedToStation_IsNotAnUnfinishedFlight_NorStashable_NorInvokable()
        {
            RecordingTree a = MissionA();
            Commit(a);
            RewindPoint rp = InstallScenario(RpA());
            ChildSlot stationSlot = rp.ChildSlots[0];
            ChildSlot stageSlot = rp.ChildSlots[1];

            // Before mission B: the focus-slot station is a stable leaf the player may Stash,
            // and both slots pass the start gate.
            string reason;
            Assert.False(UnfinishedFlightClassifier.TryQualify(a.Recordings["a_station"], stationSlot, rp, out reason));
            Assert.Equal("stableTerminalFocusSlot", reason);
            Assert.True(UnfinishedFlightClassifier.TryResolveStashableRewindPointForRecording(
                a.Recordings["a_station"], out _, out _, out reason), reason);
            Assert.True(RewindInvoker.CanInvoke(rp, stationSlot, out reason), reason);

            Commit(MissionBDocks());
            EffectiveState.ResetCachesForTesting();
            RewindInvoker.PreconditionCache.InvalidateForTesting();

            Assert.False(UnfinishedFlightClassifier.TryQualify(a.Recordings["a_station"], stationSlot, rp, out reason));
            Assert.Equal(SlotInteractionSeal.ReasonCode, reason);
            Assert.False(UnfinishedFlightClassifier.TryResolveStashableRewindPointForRecording(
                a.Recordings["a_station"], out _, out _, out reason));
            Assert.Equal(SlotInteractionSeal.ReasonCode, reason);

            Assert.False(RewindInvoker.CanInvoke(rp, stationSlot, out reason));
            Assert.Equal(SlotInteractionSeal.PlayerReason, reason);
            Assert.False(RecordingsTableUI.CanInvokeRewindPointSlot(rp, 0, out reason));
            Assert.Equal(SlotInteractionSeal.PlayerReason, reason);
            Assert.Contains(logLines, l => l.Contains("[Rewind]")
                && l.Contains("CanInvoke: refused rp=rp_a slot=0 tree=tree_b route=<none> kind=Dock bp=bp_dock")
                && l.Contains("reason=" + SlotInteractionSeal.ReasonCode));
            Assert.Contains(logLines, l => l.Contains("[UnfinishedFlights]")
                && l.Contains("Interaction seal: rp=rp_a slot=0 sealed by tree=tree_b kind=Dock"));

            // The other half stays re-flyable.
            Assert.True(UnfinishedFlightClassifier.TryQualify(a.Recordings["a_stage"], stageSlot, rp, out reason), reason);
            Assert.True(RewindInvoker.CanInvoke(rp, stageSlot, out reason), reason);
        }

        // catches: the whole-tree skip at the live gate. Mission A's own tug docks to the
        // station later (tree A resumed): the station's slot is refused, by the seal.
        [Fact]
        public void Live_OwnTreeSiblingDock_RefusesTheStationSlot()
        {
            Commit(MissionAWithTugDockingLater());
            RewindPoint rp = InstallScenario(RpA());
            string reason;
            Assert.False(RewindInvoker.CanInvoke(rp, rp.ChildSlots[0], out reason));
            Assert.Equal(SlotInteractionSeal.PlayerReason, reason);
            Assert.Contains(logLines, l => l.Contains("[Rewind]")
                && l.Contains("CanInvoke: refused rp=rp_a slot=0 tree=tree_a route=<none> kind=Dock bp=bp_tugdock")
                && l.Contains("reason=" + SlotInteractionSeal.ReasonCode));
        }

        // catches: the pid-only match at the live gate. The station was spawned at its tip
        // with a fresh pid, and mission B docks to that spawned copy.
        [Fact]
        public void Live_ADockToTheSpawnedStation_RefusesTheStationSlot()
        {
            RecordingTree a = MissionA();
            a.Recordings["a_station"].SpawnedVesselPersistentId = SpawnPid;
            Commit(a);
            RecordingTree b = MissionBDocks(stampedGuid: SpawnGuid);
            b.BranchPoints[0].TargetVesselPersistentId = SpawnPid;
            Commit(b);
            RewindPoint rp = InstallScenario(RpA());
            string reason;
            Assert.False(RewindInvoker.CanInvoke(rp, rp.ChildSlots[0], out reason));
            Assert.Equal(SlotInteractionSeal.PlayerReason, reason);
            Assert.True(RewindInvoker.CanInvoke(rp, rp.ChildSlots[1], out reason), reason);
        }

        // catches: the flight being flown saved and only then the Re-Fly of the ship it docked to
        // refused. The live tree is not on the timeline, so the gate itself cannot see it.
        [Fact]
        public void Live_TheFlightBeingFlown_ClosesTheStationSlotOnceItIsSaved()
        {
            Commit(MissionA());
            RecordingTree beingFlown = MissionBDocks();
            RewindPoint rp = InstallScenario(RpA());
            Assert.True(RewindInvoker.CanInvoke(rp, rp.ChildSlots[0], out string reason), reason);
            Assert.Equal(SlotInteractionSeal.PlayerReason,
                RewindInvoker.WhySavingClosesSlot(rp, rp.ChildSlots[0], beingFlown));
            Assert.Null(RewindInvoker.WhySavingClosesSlot(rp, rp.ChildSlots[1], beingFlown));
        }

        // The seal line is built only when the verdict changes: a second read of the same
        // sealed slot adds no line.
        [Fact]
        public void Live_TheSealLine_IsWrittenOncePerChange()
        {
            Commit(MissionA());
            Commit(MissionBDocks());
            RewindPoint rp = InstallScenario(RpA());
            SlotInteractionSeal.SealingClaim claim;
            Assert.True(SlotInteractionSeal.IsSlotSealed(rp, rp.ChildSlots[0], null, null, out claim));
            Assert.True(SlotInteractionSeal.IsSlotSealed(rp, rp.ChildSlots[0], null, null, out claim));
            Assert.Single(logLines, l => l.Contains("Interaction seal: rp=rp_a slot=0 sealed by tree=tree_b"));
        }

        // An open (non-focus, CommittedProvisional) station slot is an Unfinished Flight row
        // with no Stash needed; the seal closes that row too.
        [Fact]
        public void Live_OpenStationSlot_LeavesTheUnfinishedFlightsList()
        {
            RecordingTree a = MissionA(MergeState.CommittedProvisional);
            a.Recordings["a_station"].TerminalStateValue = TerminalState.SubOrbital;
            Commit(a);
            RewindPoint rp = InstallScenario(RpA());
            Assert.True(EffectiveState.IsUnfinishedFlight(a.Recordings["a_station"]));

            Commit(MissionBDocks());
            EffectiveState.ResetCachesForTesting();
            Assert.False(EffectiveState.IsUnfinishedFlight(a.Recordings["a_station"]));
            Assert.True(EffectiveState.IsUnfinishedFlight(a.Recordings["a_stage"]));
        }

        // catches: a seal that lifts. A Re-Fly that superseded mission B's docking flight
        // leaves the dock in the committed tree; the owner ruled the seal permanent (C2).
        [Fact]
        public void Live_SupersededDockingFlight_KeepsTheSeal()
        {
            RecordingTree a = MissionA();
            Commit(a);
            Commit(MissionBDocks());
            RewindPoint rp = InstallScenario(RpA());
            string reason;
            Assert.False(RewindInvoker.CanInvoke(rp, rp.ChildSlots[0], out reason));

            ParsekScenario.Instance.RecordingSupersedes.Add(new RecordingSupersedeRelation
            {
                RelationId = "rsr_1",
                OldRecordingId = "b_ship",
                NewRecordingId = "b_ship_refly",
                UT = 8100,
            });
            EffectiveState.ResetCachesForTesting();
            RewindInvoker.PreconditionCache.InvalidateForTesting();
            Assert.False(RewindInvoker.CanInvoke(rp, rp.ChildSlots[0], out reason));
            Assert.Equal(SlotInteractionSeal.PlayerReason, reason);
        }

        // ---------------------------------------------------------------- route deliveries

        private static Parsek.Logistics.Route DeliveringRoute(
            uint endpointPid, string endpointGuid, bool resources = true, bool parts = false)
        {
            var stop = new Parsek.Logistics.RouteStop
            {
                Endpoint = new RouteEndpoint { VesselPersistentId = endpointPid, LaunchGuid = endpointGuid },
            };
            if (resources)
                stop.DeliveryManifest = new Dictionary<string, double> { { "LiquidFuel", 90.0 } };
            if (parts)
                stop.InventoryDeliveryManifest = new List<InventoryPayloadItem> { new InventoryPayloadItem() };
            return new Parsek.Logistics.Route
            {
                Id = "route_tanker",
                Name = "Tanker",
                RecordingIds = new List<string> { "c_tanker" },
                Stops = new List<Parsek.Logistics.RouteStop> { stop },
                CreatedUT = 9000.0,
            };
        }

        [Fact]
        public void Pure_ARouteDeliveringToTheSlotVessel_Seals()
        {
            RecordingTree a = MissionA();
            SlotInteractionSeal.SealingClaim claim;
            Assert.True(SlotInteractionSeal.TryFindDeliveringRoute(
                Slot(a, "a_station"), new[] { DeliveringRoute(StationPid, null) }, out claim));
            Assert.True(claim.IsRoute);
            Assert.Equal("route_tanker", claim.RouteId);
            Assert.Equal(SlotInteractionSeal.RouteReasonCode, claim.ReasonCode);
            Assert.Equal(SlotInteractionSeal.RoutePlayerReason, claim.PlayerReason);
            Assert.True(SlotInteractionSeal.TryFindDeliveringRoute(
                Slot(a, "a_station"),
                new[] { DeliveringRoute(StationPid, StationGuid, resources: false, parts: true) }, out claim));
        }

        [Fact]
        public void Pure_ARouteThatDeliversNothingOrToAnotherLaunch_DoesNotSeal()
        {
            RecordingTree a = MissionA();
            SlotInteractionSeal.SealingClaim claim;
            Assert.False(SlotInteractionSeal.TryFindDeliveringRoute(
                Slot(a, "a_station"), new[] { DeliveringRoute(StationPid, null, resources: false) }, out claim));
            Assert.False(SlotInteractionSeal.TryFindDeliveringRoute(
                Slot(a, "a_station"),
                new[] { DeliveringRoute(StationPid, "cccccccc000000000000000000000009") }, out claim));
            Assert.False(SlotInteractionSeal.TryFindDeliveringRoute(
                Slot(a, "a_stage"), new[] { DeliveringRoute(StationPid, null) }, out claim));
        }

        // catches: a route delivering to a vessel whose flight is then re-flown (owner ruling
        // Q2). Deleting the route re-opens the slot, as with the route-source refusal.
        [Fact]
        public void Live_ARouteDeliveringToTheStation_SealsUntilTheRouteIsDeleted()
        {
            {
                RecordingTree a = MissionA();
                Commit(a);
                RewindPoint rp = InstallScenario(RpA());
                Parsek.Logistics.RouteStore.AddRoute(DeliveringRoute(StationPid, StationGuid));
                RewindInvoker.PreconditionCache.InvalidateForTesting();

                string reason;
                Assert.False(UnfinishedFlightClassifier.TryResolveStashableRewindPointForRecording(
                    a.Recordings["a_station"], out _, out _, out reason));
                Assert.Equal(SlotInteractionSeal.RouteReasonCode, reason);
                Assert.False(RewindInvoker.CanInvoke(rp, rp.ChildSlots[0], out reason));
                Assert.Equal(SlotInteractionSeal.RoutePlayerReason, reason);
                Assert.Contains(logLines, l => l.Contains("[Rewind]")
                    && l.Contains("CanInvoke: refused rp=rp_a slot=0")
                    && l.Contains("route=route_tanker kind=route")
                    && l.Contains("reason=" + SlotInteractionSeal.RouteReasonCode));
                Assert.True(RewindInvoker.CanInvoke(rp, rp.ChildSlots[1], out reason), reason);

                Assert.True(Parsek.Logistics.RouteStore.RemoveRoute("route_tanker"));
                EffectiveState.ResetCachesForTesting();
                RewindInvoker.PreconditionCache.InvalidateForTesting();
                Assert.True(RewindInvoker.CanInvoke(rp, rp.ChildSlots[0], out reason), reason);
            }
        }
    }
}
