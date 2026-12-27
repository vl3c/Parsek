using System;
using System.Collections.Generic;
using System.IO;
using Xunit;

namespace Parsek.Tests
{
    /// <summary>
    /// Design section 1.8 rule 3 (todo REFLY-INTERACTION-SEAL-PERSIST): the interaction seal is
    /// written into the slot tip's MergeState at a tree commit and by the load sweep, never
    /// while a Re-Fly marker is live and never for a route; a Re-Fly session running on a slot
    /// that becomes sealed has its Merge refused (Discard only). Plus the per-slot verdict
    /// cache (todo SLOT-SEAL-CLOSURE-BUILT-PER-FRAME).
    /// </summary>
    public partial class SlotInteractionSealTests
    {
        private const string SealSess = "sess_seal";

        private string WireReaper()
        {
            string path = Path.Combine(tempDir, "rp_quicksave.sfs");
            File.WriteAllText(path, "GAME\n{\n}\n");
            RewindPointReaper.ResolveQuicksaveAbsolutePathForTesting = _ => path;
            RewindPointReaper.ReleaseQuicksaveForTesting = _ => true;
            return path;
        }

        private static Recording Tip(RecordingTree tree, string id) => tree.Recordings[id];

        // ---------------------------------------------------------------- persist

        // catches: the seal living only in the derived predicate. A later mission's commit
        // writes it into the docked-to station's slot tip, through the commit funnel; the
        // other half stays open and the rewind point is kept for it.
        [Fact]
        public void Persist_ALaterMissionsCommit_WritesTheSealIntoTheStationTip()
        {
            MilestoneStore.ResetForTesting();
            GameStateStore.SuppressLogging = true;
            RecordingSidecarStore.SkipSidecarCurrencyCheckForTesting = true;
            try
            {
                RecordingTree a = MissionA(MergeState.CommittedProvisional);
                Commit(a);
                InstallScenario(RpA());
                WireReaper();

                Assert.True(TreeCommitService.CommitTree(MissionBDocks(stampedGuid: StationGuid)));

                Assert.Equal(MergeState.Immutable, Tip(a, "a_station").MergeState);
                Assert.False(Tip(a, "a_station").FilesDirty);
                Assert.Equal(MergeState.CommittedProvisional, Tip(a, "a_stage").MergeState);
                Assert.Single(ParsekScenario.Instance.RewindPoints);
                Assert.Contains(logLines, l => l.Contains("[Supersede]")
                    && l.Contains("Interaction seal written: rp=rp_a slot=0 tip=a_station " +
                        "mergeState=CommittedProvisional->Immutable claimTree=tree_b kind=Dock bp=bp_dock")
                    && l.Contains("identity=positive context=commit-tree"));
                Assert.Contains(logLines, l => l.Contains("Interaction seal persist (commit-tree): checked=2 sealed=1"));
            }
            finally
            {
                MilestoneStore.ResetForTesting();
                RecordingSidecarStore.SkipSidecarCurrencyCheckForTesting = false;
            }
        }

        // catches: sealing a slot from under a running Re-Fly (the session owns its rewind
        // point's slots until it merges or is discarded), and a pass that is not idempotent.
        [Fact]
        public void Persist_SkippedWhileAReFlyMarkerIsLive_ThenWrittenOnce()
        {
            RecordingTree a = MissionA(MergeState.CommittedProvisional);
            Commit(a);
            Commit(MissionBDocks(stampedGuid: StationGuid));
            InstallScenario(RpA());
            WireReaper();
            ParsekScenario.Instance.ActiveReFlySessionMarker = new ReFlySessionMarker
            {
                SessionId = SealSess, TreeId = "tree_a", RewindPointId = "rp_a",
                OriginChildRecordingId = "a_stage", ActiveReFlyRecordingId = "a_refly",
            };

            var r = SupersedeCommit.PersistInteractionSeals(ParsekScenario.Instance, "test");
            Assert.True(r.SkippedLiveSession);
            Assert.Equal(0, r.Sealed);
            Assert.Equal(MergeState.CommittedProvisional, Tip(a, "a_station").MergeState);
            Assert.Contains(logLines, l => l.Contains("Interaction seal persist (test) skipped: live Re-Fly session sess=sess_seal"));

            ParsekScenario.Instance.ActiveReFlySessionMarker = null;
            r = SupersedeCommit.PersistInteractionSeals(ParsekScenario.Instance, "test");
            Assert.Equal(1, r.Sealed);
            Assert.Equal(MergeState.Immutable, Tip(a, "a_station").MergeState);

            r = SupersedeCommit.PersistInteractionSeals(ParsekScenario.Instance, "test");
            Assert.Equal(0, r.Sealed);
            Assert.Equal(1, r.Checked);
        }

        // catches: writing a route seal, which must lift when the route is deleted.
        [Fact]
        public void Persist_ARouteSeal_IsNotWritten()
        {
            RecordingTree a = MissionA(MergeState.CommittedProvisional);
            Commit(a);
            RewindPoint rp = InstallScenario(RpA());
            WireReaper();
            Parsek.Logistics.RouteStore.AddRoute(DeliveringRoute(StationPid, StationGuid));

            var r = SupersedeCommit.PersistInteractionSeals(ParsekScenario.Instance, "test");

            Assert.Equal(0, r.Sealed);
            Assert.Equal(MergeState.CommittedProvisional, Tip(a, "a_station").MergeState);
            SlotInteractionSeal.SealingClaim claim;
            Assert.True(SlotInteractionSeal.IsSlotSealed(rp, rp.ChildSlots[0], null, null, out claim));
            Assert.True(claim.IsRoute);
        }

        // The own-tree closure rule holds for the write too: the tug's one-parent dock seals
        // the station's slot, never the tug's own.
        [Fact]
        public void Persist_OwnTreeSiblingDock_WritesTheStationSlotOnly()
        {
            RecordingTree a = MissionAWithTugDockingLater();
            Tip(a, "a_station").MergeState = MergeState.CommittedProvisional;
            Commit(a);
            InstallScenario(RpA());
            WireReaper();

            var r = SupersedeCommit.PersistInteractionSeals(ParsekScenario.Instance, "test");

            Assert.Equal(1, r.Sealed);
            Assert.Equal(MergeState.Immutable, Tip(a, "a_station").MergeState);
            Assert.Equal(MergeState.CommittedProvisional, Tip(a, "a_stage").MergeState);
            Assert.Contains(logLines, l => l.Contains("Interaction seal written: rp=rp_a slot=0")
                && l.Contains("claimTree=tree_a kind=Dock bp=bp_tugdock"));
        }

        // catches: a save made before the commit-time write. The load sweep writes it, and a
        // rewind point whose every slot is now Immutable is reaped, as after a player Seal.
        [Fact]
        public void LoadSweep_WritesTheSealForAnExistingSave_AndReapsAFullySealedPoint()
        {
            RecordingTree a = MissionA(MergeState.CommittedProvisional);
            Commit(a);
            Commit(MissionBDocks(stampedGuid: StationGuid));
            RewindPoint rp = RpA();
            rp.ChildSlots.RemoveAt(1);
            InstallScenario(rp);
            WireReaper();

            LoadTimeSweep.Run();

            Assert.Equal(MergeState.Immutable, Tip(a, "a_station").MergeState);
            Assert.Empty(ParsekScenario.Instance.RewindPoints);
            Assert.Contains(logLines, l => l.Contains("Interaction seal written: rp=rp_a slot=0")
                && l.Contains("context=load-sweep"));
            Assert.Contains(logLines, l => l.Contains("Interaction seal persist (load-sweep): checked=1 sealed=1 pidOnly=0 rpsReaped=1"));
        }

        // catches: an irreversible write on a doubtful identity. A dock whose partner guid is
        // unknown (a fixture-era branch point, no recording of the pid in the claiming tree)
        // is a pid-only match: the gate still refuses the slot ("every doubt seals"), but the
        // tip stays CommittedProvisional and the pass logs it once.
        [Fact]
        public void Persist_APidOnlyClaim_SealsTheGate_ButIsNotWritten()
        {
            RecordingTree a = MissionA(MergeState.CommittedProvisional);
            Commit(a);
            Commit(MissionBDocks());
            RewindPoint rp = InstallScenario(RpA());
            WireReaper();

            SlotInteractionSeal.SealingClaim claim;
            Assert.True(SlotInteractionSeal.IsSlotSealed(rp, rp.ChildSlots[0], null, null, out claim));
            Assert.False(claim.IdentityPositive);
            Assert.Null(claim.PositiveIdentityClaim);

            var r = SupersedeCommit.PersistInteractionSeals(ParsekScenario.Instance, "test");
            SupersedeCommit.PersistInteractionSeals(ParsekScenario.Instance, "test");

            Assert.Equal(0, r.Sealed);
            Assert.Equal(1, r.NotWrittenPidOnly);
            Assert.Equal(MergeState.CommittedProvisional, Tip(a, "a_station").MergeState);
            Assert.False(Tip(a, "a_station").FilesDirty);
            Assert.Single(logLines, l => l.Contains("[Supersede]")
                && l.Contains("Interaction seal not written: rp=rp_a slot=0 tip=a_station identity=pid-only")
                && l.Contains("claimTree=tree_b kind=Dock bp=bp_dock"));
            Assert.True(SlotInteractionSeal.IsSlotSealed(rp, rp.ChildSlots[0], null, null, out claim));
        }

        // catches: a doubtful earlier claim hiding a positive later one. The gate reports the
        // earliest claim; the write takes the earliest positive one.
        [Fact]
        public void Persist_ADoubtfulEarlierClaim_StillWritesTheLaterPositiveOne()
        {
            RecordingTree a = MissionA(MergeState.CommittedProvisional);
            Commit(a);
            Commit(MissionBDocks());
            const double LaterDockUT = DockUT + 100.0;
            var cShip = Rec("c_ship", "tree_c", 3488240999u, "cccccccc000000000000000000000001",
                8000, LaterDockUT, TerminalState.Docked);
            cShip.ChildBranchPointId = "bp_dock_c";
            var cMerged = Rec("c_merged", "tree_c", 3488240999u, "cccccccc000000000000000000000001",
                LaterDockUT, 9300, TerminalState.Orbiting);
            cMerged.ParentBranchPointId = "bp_dock_c";
            RecordingTree c = Tree("tree_c", cShip, cMerged);
            c.RootRecordingId = cShip.RecordingId;
            c.BranchPoints.Add(new BranchPoint
            {
                Id = "bp_dock_c",
                UT = LaterDockUT,
                Type = BranchPointType.Dock,
                ParentRecordingIds = new List<string> { "c_ship" },
                ChildRecordingIds = new List<string> { "c_merged" },
                TargetVesselPersistentId = StationPid,
                TargetVesselGuid = StationGuid,
            });
            Commit(c);
            RewindPoint rp = InstallScenario(RpA());
            WireReaper();

            SlotInteractionSeal.SealingClaim claim;
            Assert.True(SlotInteractionSeal.IsSlotSealed(rp, rp.ChildSlots[0], null, null, out claim));
            Assert.Equal("tree_b", claim.TreeId);
            Assert.False(claim.IdentityPositive);
            Assert.NotNull(claim.PositiveIdentityClaim);
            Assert.Equal("tree_c", claim.PositiveIdentityClaim.TreeId);

            var r = SupersedeCommit.PersistInteractionSeals(ParsekScenario.Instance, "test");

            Assert.Equal(1, r.Sealed);
            Assert.Equal(MergeState.Immutable, Tip(a, "a_station").MergeState);
            Assert.Contains(logLines, l => l.Contains("Interaction seal written: rp=rp_a slot=0")
                && l.Contains("claimTree=tree_c kind=Dock bp=bp_dock_c") && l.Contains("identity=positive"));
        }

        [Fact]
        public void IdentityStrength_GuidEqualOrLinkedOrGenuineSpawnPid_IsPositive_PidOnlyIsNot()
        {
            var station = new Recording
            {
                RecordingId = "s", VesselPersistentId = StationPid, RecordedVesselGuid = StationGuid,
            };
            Assert.True(SlotInteractionSeal.IsPositiveIdentityMatch(station, StationPid, StationGuid));
            Assert.False(SlotInteractionSeal.IsPositiveIdentityMatch(station, StationPid, null));
            Assert.False(SlotInteractionSeal.IsPositiveIdentityMatch(
                new Recording { RecordingId = "u", VesselPersistentId = StationPid }, StationPid, StationGuid));

            Assert.True(VesselNameStore.AddLink("eeeeeeee000000000000000000000003", StationGuid,
                VesselIdentityLinkKind.Spawn, "test"));
            Assert.True(SlotInteractionSeal.IsPositiveIdentityMatch(
                station, StationPid, "eeeeeeee000000000000000000000003"));

            station.SpawnedVesselPersistentId = SpawnPid;
            Assert.True(SlotInteractionSeal.IsPositiveIdentityMatch(station, SpawnPid, null));
            // An adoption stamp reuses the craft-baked pid: still pid-only without a guid.
            station.SpawnedVesselPersistentId = StationPid;
            Assert.False(SlotInteractionSeal.IsPositiveIdentityMatch(station, StationPid, null));
        }

        // ---------------------------------------------------------------- rule 3: merge refused

        /// <summary>A live Re-Fly session on the station slot: the provisional is in the
        /// pending tree and (the in-session union shape) in the committed copy of tree A.</summary>
        private RecordingTree InstallStationSession(out RecordingTree committedA)
        {
            committedA = MissionA(MergeState.CommittedProvisional);
            var provisional = Rec("a_refly", "tree_a", StationPid, StationGuid, RpUT + 1.0, 600,
                TerminalState.Orbiting, MergeState.NotCommitted, "bp_sep");
            provisional.CreatingSessionId = SealSess;
            provisional.SupersedeTargetId = "a_station";
            committedA.AddOrReplaceRecording(provisional);
            Commit(committedA);
            InstallScenario(RpA());
            ParsekScenario.Instance.ActiveReFlySessionMarker = new ReFlySessionMarker
            {
                SessionId = SealSess,
                TreeId = "tree_a",
                ActiveReFlyRecordingId = "a_refly",
                OriginChildRecordingId = "a_station",
                RewindPointId = "rp_a",
                RewindPointUT = RpUT,
                InvokedUT = RpUT,
            };
            EffectiveState.ResetCachesForTesting();
            var pending = new RecordingTree
            {
                Id = "tree_a", TreeName = "Re-Fly", RootRecordingId = "a_refly", ActiveRecordingId = "a_refly",
            };
            pending.AddOrReplaceRecording(provisional);
            return pending;
        }

        // catches: the attempt sealing its own slot. Before the merge writes its supersede
        // row the attempt is outside the slot's own closure; read unexcluded it is a recording
        // of the station flown after the rewind point.
        [Fact]
        public void SessionSlot_TheAttemptsOwnRecordings_DoNotSealIt()
        {
            RecordingTree a;
            RecordingTree pending = InstallStationSession(out a);
            RewindPoint rp = ParsekScenario.Instance.RewindPoints[0];
            SlotInteractionSeal.SealingClaim claim;

            Assert.False(SlotInteractionSeal.IsSessionSlotSealed(
                rp, rp.ChildSlots[0],
                ReFlyMergeDominance.CollectAttemptRecordingIds(pending, ParsekScenario.Instance.ActiveReFlySessionMarker),
                out claim));
            // The exclusion is load-bearing.
            Assert.True(SlotInteractionSeal.IsSessionSlotSealed(rp, rp.ChildSlots[0], null, out claim));
            Assert.Equal("a_refly", claim.ClaimantRecordingId);
        }

        // catches: a merge of a session whose slot a route sealed mid-session (the reachable
        // shape: a route can be created during a Re-Fly). Merge refused, Discard only, nothing
        // committed, the session still live.
        [Fact]
        public void Merge_ASlotSealedMidSessionByARoute_IsRefused_DiscardStaysOffered()
        {
            RecordingTree a;
            RecordingTree pending = InstallStationSession(out a);
            List<GameAction> rows;
            ReFlyMergeDominanceVerdict v = ReFlyMergeDominance.EvaluateForMerge(pending, "dialog-open", out rows);
            Assert.NotEqual(ReFlyMergeDominance.InteractionSealPool, v.Pool);

            Parsek.Logistics.RouteStore.AddRoute(DeliveringRoute(StationPid, StationGuid));
            v = ReFlyMergeDominance.EvaluateForMerge(pending, "dialog-open", out rows);

            Assert.True(v.Applicable);
            Assert.False(v.Pass);
            Assert.Equal(ReFlyMergeDominance.InteractionSealPool, v.Pool);
            Assert.Equal(SlotInteractionSeal.RouteReasonCode, v.SealReasonCode);
            string refusal = ReFlyMergeDominance.DescribeRefusal(v);
            Assert.Equal(SlotInteractionSeal.RoutePlayerReason + ".", refusal);
            string body = MergeDialog.BuildReFlyDialogBody(
                "Kerbal X", 120.0, ReFlyAutoSealPreviewResult.NoSeal(), false, refusal);
            Assert.Contains("cannot be merged", body);
            Assert.Contains("discard", body);
            Assert.Contains(logLines, l => l.Contains("[LedgerSwap]")
                && l.Contains("Merge refused: the Re-Fly session's slot is sealed sess=sess_seal rp=rp_a slot=0 " +
                    "reason=" + SlotInteractionSeal.RouteReasonCode));
            Assert.Contains(logLines, l => l.Contains("Merge dominance check sess=sess_seal result=refuse " +
                "reason=" + SlotInteractionSeal.RouteReasonCode));
        }

        // catches: the Merge click going through for a slot a later mission sealed while the
        // session ran: the click refuses, the tree stays pending and the dialog comes back.
        [Fact]
        public void MergeCommit_ASlotALaterMissionSealedMidSession_IsRefusedAtTheClick()
        {
            RecordingTree a;
            RecordingTree pending = InstallStationSession(out a);
            Commit(MissionBDocks());
            EffectiveState.ResetCachesForTesting();
            PendingTreeSlot.StashPendingTree(pending);
            int refusalsBefore = MergeDialog.MergeDominanceRefusalCount;
            int committedTreesBefore = RecordingStore.CommittedTrees.Count;
            RecordingTree reShown = null;
            MergeDialog.ReShowRefusedMergeDialogForTesting = t => reShown = t;

            MergeDialog.MergeCommit(pending, new Dictionary<string, bool>(), 0,
                refreshQuicksaveAfterCommit: false, reShowDialogOnRefusal: true);

            Assert.Same(pending, PendingTreeSlot.PendingTree);
            Assert.Same(pending, reShown);
            Assert.Equal(refusalsBefore + 1, MergeDialog.MergeDominanceRefusalCount);
            Assert.Equal(committedTreesBefore, RecordingStore.CommittedTrees.Count);
            Assert.NotNull(ParsekScenario.Instance.ActiveReFlySessionMarker);
            Assert.Equal(MergeState.NotCommitted, Tip(a, "a_refly").MergeState);
            Assert.Contains(logLines, l => l.Contains("Merge refused: the Re-Fly session's slot is sealed")
                && l.Contains("reason=" + SlotInteractionSeal.ReasonCode)
                && l.Contains("tree=tree_b") && l.Contains("bp=bp_dock"));
            Assert.Contains(logLines, l => l.Contains("[MergeDialog]") && l.Contains("Merge refused by the dominance check"));
        }

        // ---------------------------------------------------------------- verdict cache

        [Fact]
        public void Cache_RepeatReadsHit_AndEveryVersionItReadsRebuildsIt()
        {
            Commit(MissionA());
            RewindPoint rp = InstallScenario(RpA());
            ChildSlot station = rp.ChildSlots[0];
            SlotInteractionSeal.SealingClaim claim;

            Assert.False(SlotInteractionSeal.IsSlotSealed(rp, station, null, null, out claim));
            Assert.False(SlotInteractionSeal.IsSlotSealed(rp, station, null, null, out claim));
            Assert.Equal(1, SlotInteractionSeal.CacheMissesForTesting);
            Assert.Equal(1, SlotInteractionSeal.CacheHitsForTesting);

            // A different slot (or subject) is its own entry.
            SlotInteractionSeal.IsSlotSealed(rp, rp.ChildSlots[1], null, null, out claim);
            Assert.Equal(2, SlotInteractionSeal.CacheMissesForTesting);

            RecordingStore.BumpStateVersion();
            SlotInteractionSeal.IsSlotSealed(rp, station, null, null, out claim);
            Assert.Equal(3, SlotInteractionSeal.CacheMissesForTesting);

            ParsekScenario.Instance.BumpSupersedeStateVersion();
            SlotInteractionSeal.IsSlotSealed(rp, station, null, null, out claim);
            Assert.Equal(4, SlotInteractionSeal.CacheMissesForTesting);

            Ledger.BumpStateVersion();
            SlotInteractionSeal.IsSlotSealed(rp, station, null, null, out claim);
            Assert.Equal(5, SlotInteractionSeal.CacheMissesForTesting);

            ParsekScenario.Instance.BumpTombstoneStateVersion();
            SlotInteractionSeal.IsSlotSealed(rp, station, null, null, out claim);
            Assert.Equal(6, SlotInteractionSeal.CacheMissesForTesting);

            // A link row (the store that holds them moves the identity's link version).
            Assert.True(VesselNameStore.AddLink("eeeeeeee000000000000000000000001",
                "eeeeeeee000000000000000000000002", VesselIdentityLinkKind.Spawn, "test"));
            SlotInteractionSeal.IsSlotSealed(rp, station, null, null, out claim);
            Assert.Equal(7, SlotInteractionSeal.CacheMissesForTesting);
            Assert.Equal(1, SlotInteractionSeal.CacheHitsForTesting);
        }

        // catches: a stale open verdict after a tree that was appended without a store bump
        // (every recording of it already committed).
        [Fact]
        public void Cache_ATreeAppendedWithoutABump_StillRebuildsIt()
        {
            Commit(MissionA());
            RecordingTree b = MissionBDocks();
            foreach (Recording r in b.Recordings.Values)
                RecordingStore.AddRecordingWithTreeForTesting(r, b.Id);
            RewindPoint rp = InstallScenario(RpA());
            SlotInteractionSeal.SealingClaim claim;
            Assert.False(SlotInteractionSeal.IsSlotSealed(rp, rp.ChildSlots[0], null, null, out claim));

            RecordingStore.CommittedTrees.Add(b);

            Assert.True(SlotInteractionSeal.IsSlotSealed(rp, rp.ChildSlots[0], null, null, out claim));
            Assert.Equal("bp_dock", claim.BranchPointId);
        }

        // catches: a route seal hidden behind a cached open verdict (the route store has no
        // version, so the route arm is read live on every call).
        [Fact]
        public void Cache_TheRouteArmIsReadLive()
        {
            Commit(MissionA());
            RewindPoint rp = InstallScenario(RpA());
            SlotInteractionSeal.SealingClaim claim;
            Assert.False(SlotInteractionSeal.IsSlotSealed(rp, rp.ChildSlots[0], null, null, out claim));

            Parsek.Logistics.RouteStore.AddRoute(DeliveringRoute(StationPid, StationGuid));
            Assert.True(SlotInteractionSeal.IsSlotSealed(rp, rp.ChildSlots[0], null, null, out claim));
            Assert.True(claim.IsRoute);

            Assert.True(Parsek.Logistics.RouteStore.RemoveRoute("route_tanker"));
            Assert.False(SlotInteractionSeal.IsSlotSealed(rp, rp.ChildSlots[0], null, null, out claim));
            Assert.Equal(1, SlotInteractionSeal.CacheMissesForTesting);
            Assert.Equal(2, SlotInteractionSeal.CacheHitsForTesting);
        }

        // A read with a tree being committed is never cached (no version covers that tree).
        [Fact]
        public void Cache_AReadWithATreeContext_BypassesIt()
        {
            RecordingTree a = MissionA();
            Commit(a);
            RewindPoint rp = InstallScenario(RpA());
            SlotInteractionSeal.SealingClaim claim;
            SlotInteractionSeal.IsSlotSealed(rp, rp.ChildSlots[0], a.Recordings["a_station"], a, out claim);
            SlotInteractionSeal.IsSlotSealed(rp, rp.ChildSlots[0], a.Recordings["a_station"], a, out claim);
            Assert.Equal(0, SlotInteractionSeal.CacheMissesForTesting);
            Assert.Equal(0, SlotInteractionSeal.CacheHitsForTesting);
        }
    }
}
