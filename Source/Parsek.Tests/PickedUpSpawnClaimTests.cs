using System;
using System.Collections.Generic;
using System.Runtime.Serialization;
using Xunit;

namespace Parsek.Tests
{
    /// <summary>
    /// SPAWN-CLAIM-RESET-BY-FOREIGN-PICKUP (lane EVA-18, run 2026-12-02_2103): an earlier
    /// committed flight placed a ground part and its commit adopted the standing part as its
    /// member's end spawn. A later flight's kerbal picked it up; the destroy seam adopted the
    /// part as his InventoryTransfer member stamped Disassembled, and on the next frame
    /// <see cref="ParsekPlaybackPolicy.RunSpawnDeathChecks"/> read the vanished spawn as a death
    /// and reset the earlier flight's claim for re-spawn. The later commit then had no spawned
    /// pid to supersede, the rewind's strip scope had no pid to keep, and the earlier flight
    /// spawned the part again after the rewind while the replayed kerbal carried it. A pick-up
    /// by a recorded kerbal now keeps the claim.
    /// </summary>
    [Collection("Sequential")]
    public class PickedUpSpawnClaimTests : IDisposable
    {
        private const uint PartPid = 2246833901u;
        private const string PartGuid = "b1c2d3e4f5a60718293a4b5c6d7e8f91";
        private const string OtherLaunchGuid = "1f1e2d3c4b5a69788796a5b4c3d2e1f0";
        private const string PartName = "Grand Slam Passive Seismometer";
        private const double PlaceUT = 35.0;
        private const double PickUpUT = 135.0;
        private const double RewindAdjustedUT = 90.2;

        private readonly List<string> logLines = new List<string>();
        private readonly bool priorSuppressCrewEvents;

        public PickedUpSpawnClaimTests()
        {
            ParsekLog.ResetTestOverrides();
            ParsekLog.SuppressLogging = false;
            ParsekLog.TestSinkForTesting = line => logLines.Add(line);
            ParsekLog.VerboseOverrideForTesting = true;

            priorSuppressCrewEvents = GameStateRecorder.SuppressCrewEvents;
            GameStateRecorder.SuppressCrewEvents = false;
            RecordingStore.ResetForTesting();
            RecordingStore.SuppressLogging = false;
            PlaybackScopeTracker.ResetForTesting();
            KspStatePatcher.SuppressUnityCallsForTesting = true;
            GameStateStore.SuppressLogging = true;
            GameStateStore.ResetForTesting();
            LedgerOrchestrator.ResetForTesting();
            Ledger.ResetForTesting();
            EffectiveState.ResetCachesForTesting();
            EffectiveState.ResetRecoveredIndexForTesting();
            RewindContext.ResetForTesting();
            GhostMapPresence.ResetForTesting();
            ParsekScenario.ResetInstanceForTesting();
            ParsekScenario.SetOnLoadInProgressForTesting(false);
            CrewReservationManager.ResetReplacementsForTesting();
        }

        public void Dispose()
        {
            GameStateRecorder.SuppressCrewEvents = priorSuppressCrewEvents;
            EffectiveState.ResetRecoveredIndexForTesting();
            EffectiveState.ResetCachesForTesting();
            Ledger.ResetForTesting();
            LedgerOrchestrator.ResetForTesting();
            KspStatePatcher.ResetForTesting();
            RecordingStore.ResetForTesting();
            RecordingStore.SuppressLogging = false;
            PlaybackScopeTracker.ResetForTesting();
            GameStateStore.ResetForTesting();
            RewindContext.ResetForTesting();
            GhostMapPresence.ResetForTesting();
            ParsekScenario.ResetInstanceForTesting();
            ParsekScenario.SetOnLoadInProgressForTesting(false);
            CrewReservationManager.ResetReplacementsForTesting();
            ParsekLog.ResetTestOverrides();
            ParsekLog.SuppressLogging = true;
        }

        // ---- fixtures: the lane's story ----

        private static ConfigNode Snapshot()
        {
            var snapshot = new ConfigNode("VESSEL");
            snapshot.AddValue("name", PartName);
            snapshot.AddValue("sit", "LANDED");
            snapshot.AddValue("type", "DeployedSciencePart");
            return snapshot;
        }

        private static TrajectoryPoint Pose(double ut)
        {
            return new TrajectoryPoint
            {
                ut = ut, latitude = -0.097, longitude = -74.557, altitude = 68.0,
                rotation = UnityEngine.Quaternion.identity, bodyName = "Kerbin"
            };
        }

        // Tree A (Bob's flight): the placed part's member, whose in-flight commit adopted the
        // still-standing part as its end spawn (adoption stamp: spawned pid == recorded pid).
        private static (RecordingTree tree, Recording placed) CommitEarlierPlacingFlight()
        {
            var tree = new RecordingTree { Id = "tree-a", TreeName = "Bob Kerman", RootRecordingId = "bob" };
            var bob = new Recording
            {
                RecordingId = "bob", TreeId = tree.Id, VesselPersistentId = 61u,
                VesselName = "Bob Kerman", EvaCrewName = "Bob Kerman",
                ExplicitStartUT = 30.0, ExplicitEndUT = 45.0, TerminalStateValue = TerminalState.Landed,
                Points = new List<TrajectoryPoint> { Pose(30.0), Pose(45.0) }
            };
            tree.AddOrReplaceRecording(bob);
            var (bp, placed) = GroundPartPlacement.BuildPlacementBranchData(
                bob.RecordingId, tree.Id, PlaceUT, PartPid, PartName, 0);
            GroundPartPlacement.AttachMember(tree, bob, bp, placed, 5u, "DeployedSeismicSensor", PlaceUT);
            placed.RecordedVesselGuid = PartGuid;
            placed.VesselSnapshot = Snapshot();
            placed.ExplicitEndUT = 45.0;
            placed.Points = new List<TrajectoryPoint> { Pose(PlaceUT), Pose(45.0) };
            placed.TerminalStateValue = TerminalState.Landed;
            placed.PlaybackEnabled = true;
            placed.VesselSpawned = true;
            placed.SpawnedVesselPersistentId = PartPid;

            RecordingStore.AddCommittedTreeForTesting(tree);
            RecordingStore.AddRecordingWithTreeForTesting(bob);
            RecordingStore.AddRecordingWithTreeForTesting(placed);
            return (tree, placed);
        }

        // Tree B (Bill's flight), still live: the destroy seam's adoption of the picked-up part.
        private static (RecordingTree tree, Recording member) BuildPickingUpFlight(
            string memberGuid = PartGuid, bool stampDisassembled = true)
        {
            var tree = new RecordingTree { Id = "tree-b", TreeName = "Bill Kerman", RootRecordingId = "bill" };
            var bill = new Recording
            {
                RecordingId = "bill", TreeId = tree.Id, VesselPersistentId = 62u,
                VesselName = "Bill Kerman", EvaCrewName = "Bill Kerman",
                ExplicitStartUT = 105.0, ExplicitEndUT = 150.0,
                Points = new List<TrajectoryPoint> { Pose(105.0), Pose(150.0) }
            };
            tree.AddOrReplaceRecording(bill);
            tree.ActiveRecordingId = bill.RecordingId;
            var (bp, member) = ForeignInventoryTransfer.BuildMemberBranchData(
                bill.RecordingId, tree.Id, PickUpUT, PartPid, PartName, 0);
            member.RecordedVesselGuid = memberGuid;
            member.VesselSnapshot = Snapshot();
            SegmentEvent pickup = GroundPartPlacement.BuildForeignRetrievalSegmentEvent(
                PickUpUT, "DeployedSeismicSensor", 5u);
            if (stampDisassembled)
            {
                ForeignInventoryTransfer.AttachPickedUpMember(tree, bill, bp, member, pickup,
                    Pose(PickUpUT), PickUpUT, GroundPartPlacement.RetrievedTerminalReason);
            }
            else
            {
                // An ordinary inventory transfer: the foreign vessel stays in the world.
                ForeignInventoryTransfer.AttachMember(tree, bill, bp, member, pickup);
            }
            return (tree, member);
        }

        private static ParsekPlaybackPolicy NewPolicy(RecordingTree activeTree)
        {
            var host = (ParsekFlight)FormatterServices.GetUninitializedObject(typeof(ParsekFlight));
            host.activeTree = activeTree;
            return new ParsekPlaybackPolicy(new GhostPlaybackEngine(null), host);
        }

        private static void CommitPickingUpFlight(RecordingTree tree)
        {
            RecordingStore.AddCommittedTreeForTesting(tree);
            foreach (Recording rec in tree.Recordings.Values)
                RecordingStore.AddRecordingWithTreeForTesting(rec);
            TreeCommitService.MarkSupersededTerminalSpawnsForContinuedSources(tree, "CommitTree");
        }

        private static void AssertClaimHeld(Recording placed)
        {
            Assert.True(placed.VesselSpawned);
            Assert.Equal(PartPid, placed.SpawnedVesselPersistentId);
            Assert.Equal(0, placed.SpawnDeathCount);
            Assert.False(placed.SpawnAbandoned);
        }

        private static void AssertClaimReset(Recording placed)
        {
            Assert.False(placed.VesselSpawned);
            Assert.Equal(0u, placed.SpawnedVesselPersistentId);
            Assert.Equal(1, placed.SpawnDeathCount);
        }

        // ---- the run's chain ----

        [Fact]
        public void PickUpByTheLiveFlight_KeepsTheClaim_TheCommitSupersedesIt_AndTheRewindKeepsIt()
        {
            var (_, placed) = CommitEarlierPlacingFlight();
            var (treeB, member) = BuildPickingUpFlight();

            // The part vanished into Bill's inventory; tree B is still recording.
            NewPolicy(treeB).RunSpawnDeathChecks();
            AssertClaimHeld(placed);
            Assert.DoesNotContain(logLines, l => l.Contains("Spawn-death detected"));
            Assert.Contains(logLines, l => l.Contains("[Policy]")
                && l.Contains("Spawned vessel picked up by a recorded kerbal")
                && l.Contains("(id=" + placed.RecordingId + ") pid=" + PartPid)
                && l.Contains("member=" + member.RecordingId)
                && l.Contains("tree=tree-b (active)"));

            // B's commit: the pid still names A's spawn, so the supersede lands.
            CommitPickingUpFlight(treeB);
            Assert.Equal(member.RecordingId, placed.TerminalSpawnSupersededByRecordingId);
            Assert.Contains(logLines, l => l.Contains("[RecordingStore]")
                && l.Contains("CommitTree: terminal spawn for recording '" + placed.RecordingId + "'")
                && l.Contains("superseded by continuation '" + member.RecordingId + "'")
                && l.Contains("vesselPid=" + PartPid)
                && l.Contains("reason=spawned-pid-match"));

            // After the commit the scene has no active tree: the committed member keeps it.
            logLines.Clear();
            NewPolicy(null).RunSpawnDeathChecks();
            AssertClaimHeld(placed);
            Assert.DoesNotContain(logLines, l => l.Contains("Spawn-death detected"));
            Assert.Contains(logLines, l => l.Contains("Spawned vessel picked up by a recorded kerbal")
                && l.Contains("tree=tree-b (committed)"));

            // The rewind of B: the strip scope keeps the part as A's committed history. Tree A
            // was committed in this session while the playhead sat on it, so its recordings are
            // latched in replay scope behind the landing UT (run 2026-12-02_2144): A's member
            // still "replays", but its superseded end spawn re-produces nothing.
            PlaybackScopeTracker.NotePlayhead(placed.RecordingId, PlaceUT + 1.0,
                PlaybackTrajectoryBoundsResolver.ResolveGhostActivationStartUT(placed));
            Assert.True(RewindSpawnScope.WillReplayAfterRewind(placed, RewindAdjustedUT));
            var scope = RewindSpawnScope.ResolveRewindSpawnStripScope(
                RecordingStore.CollectAllCommittedRecordings(), RewindAdjustedUT,
                ForeignInventoryTransfer.CollectForeignAdoptedVesselMemberRecordingIds(
                    RecordingStore.CommittedTrees));
            Assert.Contains(PartPid, scope.KeptPids);
            Assert.DoesNotContain(PartPid, scope.StripPids);
            Assert.Contains(placed.RecordingId, scope.KeptHolderRecordingIds);
            Assert.Contains(logLines, l => l.Contains("[Rewind]")
                && l.Contains("is not re-produced by its superseding continuation '" + member.RecordingId + "'")
                && l.Contains("it flies the vessel its tree adopted by inventory transfer"));
            Assert.Contains(logLines, l => l.Contains("[Rewind]")
                && l.Contains("Rewind strip scope: keep spawned pid=" + PartPid)
                && l.Contains("as committed history"));

            // Nothing spawns A's part again: its end spawn is superseded.
            string rejectReason;
            Assert.True(GhostPlaybackLogic.TryRejectSpawnForRecordingState(placed, false, out rejectReason));
            Assert.Contains("terminal spawn superseded by recording " + member.RecordingId, rejectReason);
        }

        [Fact]
        public void PickUpInThePendingTree_KeepsTheClaim()
        {
            var (_, placed) = CommitEarlierPlacingFlight();
            var (treeB, _) = BuildPickingUpFlight();
            PendingTreeSlot.StashPendingTree(treeB);

            NewPolicy(null).RunSpawnDeathChecks();

            AssertClaimHeld(placed);
            Assert.Contains(logLines, l => l.Contains("Spawned vessel picked up by a recorded kerbal")
                && l.Contains("tree=tree-b (pending)"));
        }

        // ---- the mirror: no recorded pick-up, the death stands ----

        [Fact]
        public void DiscardedPickUp_TheNextCheckCountsTheDeath_SoTheVesselCanSpawnAgain()
        {
            var (_, placed) = CommitEarlierPlacingFlight();
            var (treeB, _) = BuildPickingUpFlight();
            NewPolicy(treeB).RunSpawnDeathChecks();
            AssertClaimHeld(placed);

            // The player discards Bill's flight: no tree holds the member any more.
            logLines.Clear();
            NewPolicy(null).RunSpawnDeathChecks();

            AssertClaimReset(placed);
            Assert.Null(placed.TerminalSpawnSupersededByRecordingId);
            Assert.Contains(logLines, l => l.Contains("[Policy]")
                && l.Contains("Spawn-death detected") && l.Contains("pid=" + PartPid));
            Assert.DoesNotContain(logLines, l => l.Contains("Spawned vessel picked up by a recorded kerbal"));
        }

        [Fact]
        public void APickUpOfAnotherLaunchOnTheSamePid_DoesNotKeepTheClaim()
        {
            var (_, placed) = CommitEarlierPlacingFlight();
            var (treeB, _) = BuildPickingUpFlight(memberGuid: OtherLaunchGuid);

            NewPolicy(treeB).RunSpawnDeathChecks();

            AssertClaimReset(placed);
            Assert.DoesNotContain(logLines, l => l.Contains("Spawned vessel picked up by a recorded kerbal"));
        }

        [Fact]
        public void AnInventoryTransferThatIsNotAPickUp_DoesNotKeepTheClaim()
        {
            var (_, placed) = CommitEarlierPlacingFlight();
            var (treeB, _) = BuildPickingUpFlight(stampDisassembled: false);

            NewPolicy(treeB).RunSpawnDeathChecks();

            AssertClaimReset(placed);
        }

        [Fact]
        public void NoPickUp_TheDeathStillResetsForRespawn()
        {
            var (_, placed) = CommitEarlierPlacingFlight();

            NewPolicy(null).RunSpawnDeathChecks();

            AssertClaimReset(placed);
            Assert.Contains(logLines, l => l.Contains("Spawn-death detected") && l.Contains("pid=" + PartPid));
        }

        // ---- the pure halves ----

        [Fact]
        public void FindPickUpMemberOfSpawnClaim_AUniqueSpawnPid_MatchesWhateverTheMembersGuid()
        {
            // A genuine Parsek spawn: the spawned vessel has a KSP-unique pid and a fresh guid.
            var holder = new Recording
            {
                RecordingId = "holder", TreeId = "tree-a", VesselPersistentId = 1234u,
                RecordedVesselGuid = PartGuid, VesselSpawned = true, SpawnedVesselPersistentId = PartPid
            };
            var (treeB, member) = BuildPickingUpFlight(memberGuid: OtherLaunchGuid);

            Recording found = ForeignInventoryTransfer.FindPickUpMemberOfSpawnClaim(
                holder, new List<RecordingTree> { null, treeB }, out int index);

            Assert.Same(member, found);
            Assert.Equal(1, index);
        }

        [Fact]
        public void FindPickUpMemberOfSpawnClaim_SupersedeMark_FindsTheMarkedMember_ElseScans()
        {
            var (treeB, member) = BuildPickingUpFlight();
            var trees = new List<RecordingTree> { new RecordingTree { Id = "empty" }, treeB };
            var holder = new Recording
            {
                RecordingId = "holder", TreeId = "tree-a", VesselPersistentId = PartPid,
                RecordedVesselGuid = PartGuid, VesselSpawned = true, SpawnedVesselPersistentId = PartPid,
                TerminalSpawnSupersededByRecordingId = member.RecordingId
            };

            Assert.Same(member, ForeignInventoryTransfer.FindPickUpMemberOfSpawnClaim(holder, trees, out int marked));
            Assert.Equal(1, marked);

            // A mark naming a recording that is no pick-up member falls back to the walk.
            holder.TerminalSpawnSupersededByRecordingId = "bill";
            Assert.Same(member, ForeignInventoryTransfer.FindPickUpMemberOfSpawnClaim(holder, trees, out int scanned));
            Assert.Equal(1, scanned);
        }

        [Fact]
        public void FindPickUpMemberOfSpawnClaim_NoClaim_NoTrees_OrNoPickUp_IsNull()
        {
            var (treeB, _) = BuildPickingUpFlight();
            var trees = new List<RecordingTree> { treeB };
            var unclaimed = new Recording { RecordingId = "h", VesselPersistentId = PartPid };
            var claimedElsewhere = new Recording
            {
                RecordingId = "h2", VesselPersistentId = 99u, SpawnedVesselPersistentId = 99u
            };

            Assert.Null(ForeignInventoryTransfer.FindPickUpMemberOfSpawnClaim(unclaimed, trees, out int i1));
            Assert.Equal(-1, i1);
            Assert.Null(ForeignInventoryTransfer.FindPickUpMemberOfSpawnClaim(claimedElsewhere, trees, out _));
            Assert.Null(ForeignInventoryTransfer.FindPickUpMemberOfSpawnClaim(
                new Recording { SpawnedVesselPersistentId = PartPid, VesselPersistentId = PartPid }, null, out _));
        }

        [Fact]
        public void CollectPickUpSearchTrees_ActivePendingThenCommitted_EachOnce()
        {
            var active = new RecordingTree { Id = "active" };
            var pending = new RecordingTree { Id = "pending" };
            var committed = new RecordingTree { Id = "committed" };

            List<RecordingTree> trees = ParsekPlaybackPolicy.CollectPickUpSearchTrees(
                active, pending, new List<RecordingTree> { committed, active, null }, out List<string> states);

            Assert.Equal(new[] { "active", "pending", "committed" }, trees.ConvertAll(t => t.Id).ToArray());
            Assert.Equal(new[] { "active", "pending", "committed" }, states.ToArray());

            List<RecordingTree> none = ParsekPlaybackPolicy.CollectPickUpSearchTrees(
                null, null, null, out List<string> noStates);
            Assert.Empty(none);
            Assert.Empty(noStates);
        }
    }
}
