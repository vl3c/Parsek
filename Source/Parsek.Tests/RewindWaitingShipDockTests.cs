using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using Xunit;

namespace Parsek.Tests
{
    /// <summary>
    /// DOCKED-TO-SHIP-GONE-AFTER-REWIND: a plain rewind to the launch of a ship that later docks
    /// with a waiting one and keeps the vessel (the arriving ship is the bigger one, or of a higher
    /// vessel type). The waiting ship L is absorbed: its end spawn is handed to the joined flight C,
    /// which flies the ARRIVING ship's pid, so nothing named L's next use and the strip took it out
    /// of the save for good. It has to stay for the vessel hold, which draws it until the docking.
    /// </summary>
    [Collection("Sequential")]
    public class RewindWaitingShipDockTests : IDisposable
    {
        private const uint LabPid = 100u;
        private const string LabGuid = "11111111111111111111111111111111";
        private const string SiblingGuid = "99999999999999999999999999999999";
        private const uint DepotPid = 200u;
        private const string DepotGuid = "22222222222222222222222222222222";
        private const uint SpawnPid = 555u;
        private const string SpawnGuid = "55555555555555555555555555555555";
        private const uint LabRootUid = 4242u;

        private const double SaveUT = 1000.0;
        private const double AdjustedUT = SaveUT - RecordingStore.RewindToLaunchLeadTimeSeconds;
        private const double DockUT = 1100.0;

        private readonly List<string> logLines = new List<string>();
        private readonly string tempDir;

        public RewindWaitingShipDockTests()
        {
            RecordingStore.SuppressLogging = false;
            RecordingStore.ResetForTesting();
            RewindContext.ResetForTesting();
            PlaybackScopeTracker.ResetForTesting();
            ClaimedVesselHoldGhost.ResetRewindSaveVesselsForTesting();
            ParsekLog.ResetTestOverrides();
            ParsekLog.SuppressLogging = false;
            ParsekLog.TestSinkForTesting = line => logLines.Add(line);
            tempDir = Path.Combine(Path.GetTempPath(), "parsek_rwd_" + Guid.NewGuid().ToString("N").Substring(0, 8));
            Directory.CreateDirectory(tempDir);
        }

        public void Dispose()
        {
            ParsekLog.ResetTestOverrides();
            ParsekLog.SuppressLogging = true;
            RecordingStore.SuppressLogging = true;
            RecordingStore.ResetForTesting();
            RewindContext.ResetForTesting();
            PlaybackScopeTracker.ResetForTesting();
            ClaimedVesselHoldGhost.ResetRewindSaveVesselsForTesting();
            try { Directory.Delete(tempDir, true); }
            catch { }
        }

        // ---- Fixture ----

        private sealed class Timeline
        {
            internal Recording Lab;
            internal Recording Depot;
            internal Recording Joined;
            internal BranchPoint Dock;
        }

        /// <summary>
        /// The lab's flight [labStart, labEnd]; the depot's flight from <paramref name="depotStart"/>
        /// to the docking at <see cref="DockUT"/>; the joined flight C after it, on the depot's pid.
        /// </summary>
        private static Timeline Build(
            double labStart = 500.0, double labEnd = 600.0, double depotStart = SaveUT, double dockUT = DockUT,
            uint targetPid = LabPid, string targetGuid = LabGuid, BranchPointType type = BranchPointType.Dock,
            TerminalState joinedEnding = TerminalState.Orbiting)
        {
            var t = new Timeline
            {
                Lab = Rec("L", "Lab", "treeL", labStart, labEnd, LabPid, LabGuid),
                Depot = Rec("D", "Depot", "treeD", depotStart, dockUT, DepotPid, DepotGuid),
                Joined = Rec("C", "Depot", "treeD", dockUT, dockUT + 100.0, DepotPid, DepotGuid),
            };
            t.Dock = new BranchPoint
            {
                Id = "bp-dock", Type = type, UT = dockUT,
                TargetVesselPersistentId = targetPid, TargetVesselGuid = targetGuid,
            };
            t.Dock.ParentRecordingIds.Add("D");
            t.Dock.ChildRecordingIds.Add("C");
            t.Depot.ChildBranchPointId = t.Dock.Id;
            t.Depot.TerminalStateValue = type == BranchPointType.Dock ? TerminalState.Docked : TerminalState.Boarded;
            t.Joined.ParentBranchPointId = t.Dock.Id;
            t.Joined.TerminalStateValue = joinedEnding;
            // What MarkTerminalSpawnSupersededByDockMerge leaves on the absorbed ship's recording.
            t.Lab.TerminalSpawnSupersededByRecordingId = "C";
            return t;
        }

        private static Recording Rec(
            string id, string name, string treeId, double startUT, double endUT, uint pid, string guid)
        {
            return new Recording
            {
                RecordingId = id, VesselName = name, TreeId = treeId,
                ExplicitStartUT = startUT, ExplicitEndUT = endUT,
                VesselPersistentId = pid, RecordedVesselGuid = guid,
                TerminalStateValue = TerminalState.Orbiting,
            };
        }

        private static void Commit(Timeline t, params Recording[] more)
        {
            var recs = new List<Recording> { t.Lab, t.Depot, t.Joined };
            recs.AddRange(more);
            foreach (var group in recs.GroupBy(r => r.TreeId))
            {
                var tree = new RecordingTree
                    { Id = group.Key, TreeName = group.First().VesselName, RootRecordingId = group.First().RecordingId };
                foreach (Recording r in group)
                    tree.AddOrReplaceRecording(r);
                if (group.Key == "treeD")
                    tree.BranchPoints.Add(t.Dock);
                RecordingStore.AddCommittedTreeForTesting(tree);
            }
            foreach (Recording r in recs)
                RecordingStore.AddRecordingWithTreeForTesting(r);
        }

        private static string VesselNode(string name, uint pid, string guid, uint rootUid = 0u)
        {
            return "  VESSEL\n  {\n    pid = " + guid + "\n    name = " + name + "\n    persistentId = " + pid + "\n" +
                (rootUid != 0u ? "    root = 0\n    PART\n    {\n      uid = " + rootUid + "\n    }\n" : "") + "  }\n";
        }

        /// <summary>
        /// The depot's launch save: the depot on the pad, the lab in orbit, and the lab's recording
        /// with the spawn stamp it had then.
        /// </summary>
        private string WriteSave(uint labPid = LabPid, string labGuid = LabGuid, uint rootUid = 0u, string name = "Lab")
        {
            string path = Path.Combine(tempDir, "parsek_rw_dock.sfs");
            File.WriteAllText(path,
                "SCENARIO\n{\n  name = ParsekScenario\n  RECORDING_TREE\n  {\n    id = treeL\n    RECORDING\n    {\n" +
                "      recordingId = L\n      treeId = treeL\n      vesselPersistentId = " + LabPid + "\n" +
                "      spawnedPid = " + labPid + "\n    }\n  }\n}\n" +
                "FLIGHTSTATE\n{\n  UT = " + SaveUT.ToString("R", CultureInfo.InvariantCulture) + "\n" +
                VesselNode(name, labPid, labGuid, rootUid) +
                VesselNode("Depot", DepotPid, DepotGuid) + "}\n");
            return path;
        }

        private static List<uint> Rewind(string sfs)
        {
            RewindLauncher.PreProcessRewindSave(
                sfs, RewindSpawnScope.BuildRewindOwnerStrip(RecordingStore.FindRecordingById("D")),
                RewindSpawnScope.ResolveRewindStripSpawnedPids,
                RecordingStore.RewindToLaunchLeadTimeSeconds,
                RewindSpawnScope.ResolveRewindClaimedVesselPids);
            return ConfigNode.Load(sfs).GetNode("FLIGHTSTATE").GetNodes("VESSEL")
                .Select(v => uint.Parse(v.GetValue("persistentId"), CultureInfo.InvariantCulture)).ToList();
        }

        /// <summary>The load's own hold scan over the ship the save kept (no chain arm: the
        /// chain feed drops a flight that ended, the change claims do not).</summary>
        private static List<ReFlyHoldEntry> HoldFinds(uint pid, string guid, uint rootUid = 0u)
        {
            var world = new List<(uint pid, string guid, IList<string> crew)> { (pid, guid, new List<string>()) };
            var roots = new Dictionary<uint, ReFlyInvokeHold.RootPartWitness>
                { { pid, new ReFlyInvokeHold.RootPartWitness(guid, rootUid) } };
            return ParsekScenario.ScanLiveCommittedFutureUses(
                world, null, roots, AdjustedUT, includeChains: false, changeClaims: out _).FutureEntries;
        }

        private void AssertHeldUntilTheDock(
            List<uint> pidsInSave, uint pid, string guid, uint rootUid = 0u, string claimedBy = "D")
        {
            Assert.Contains(pid, pidsInSave);
            Assert.DoesNotContain(DepotPid, pidsInSave);
            var left = Assert.Single(RewindContext.RewindSaveInventory.LeftForHold);
            Assert.Equal(pid, left.Key);
            Assert.Equal(guid, left.Value);
            Assert.Contains(pid, RewindContext.RewindQuicksaveVesselPids);
            Assert.NotNull(ClaimedVesselHoldGhost.TryGetRewindSaveVessel(pid, guid));
            ReFlyHoldEntry hold = Assert.Single(HoldFinds(pid, guid, rootUid));
            Assert.Equal(ReFlyInvokeHold.EvidenceChanges, hold.Evidence);
            Assert.Equal(DockUT, hold.FirstClaimUT, 6);
            Assert.Equal(claimedBy, hold.RecordingId);
        }

        private void AssertStripped(List<uint> pidsInSave, uint pid = LabPid)
        {
            Assert.DoesNotContain(pid, pidsInSave);
            Assert.Empty(RewindContext.RewindSaveInventory.LeftForHold);
        }

        // ---- The case ----

        [Fact]
        public void ArrivingShipKeepsTheVessel_TheDockedToShipIsLeftForTheHold()
        {
            Commit(Build());

            AssertHeldUntilTheDock(Rewind(WriteSave()), LabPid, LabGuid);
            Assert.Contains(logLines, l => l.Contains("[Rewind]")
                && l.Contains("leave spawned pid=100 of 'Lab' (id=L) in the rewind save for the vessel hold")
                && l.Contains("its flight L is over (endUT=600.0)")
                && l.Contains("D joins it (dock at UT 1100.0)")
                && l.Contains("superseding-continuation-replays:C"));
        }

        [Fact]
        public void ShipParsekPutBackUnderAPidOfItsOwn_IsLeftToo()
        {
            // An earlier rewind: the lab's end spawned it with a fresh pid and launch id, and the
            // depot docked with that one.
            Commit(Build(targetPid: SpawnPid, targetGuid: SpawnGuid));

            AssertHeldUntilTheDock(Rewind(WriteSave(SpawnPid, SpawnGuid)), SpawnPid, SpawnGuid);
        }

        [Theory]
        [InlineData(TerminalState.Destroyed)]
        [InlineData(TerminalState.Recovered)]
        public void HoweverTheJoinedFlightEnds_TheShipIsLeft(TerminalState ending)
        {
            Commit(Build(joinedEnding: ending));
            AssertHeldUntilTheDock(Rewind(WriteSave()), LabPid, LabGuid);
        }

        [Fact]
        public void DockRecordedWithoutTheLaunchId_IsMatchedByTheRootPart()
        {
            // A docking recorded before the partner's launch id was stamped on it.
            Timeline t = Build(targetGuid: null);
            t.Joined.GhostVisualSnapshot = ConfigNode.Parse(
                "PART\n{\n  uid = 7\n}\nPART\n{\n  uid = " + LabRootUid + "\n}\n");
            Commit(t);

            AssertHeldUntilTheDock(Rewind(WriteSave(rootUid: LabRootUid)), LabPid, LabGuid, LabRootUid);
        }

        [Fact]
        public void LabWhoseFlightReplayedAfterAnEarlierRewind_IsLeftToo()
        {
            // In replay scope since an earlier rewind, but over before this landing.
            Commit(Build());
            PlaybackScopeTracker.NotePlayhead("L", 480.0, 500.0);
            Assert.True(RewindSpawnScope.WillReplayAfterRewind(RecordingStore.FindRecordingById("L"), AdjustedUT));

            AssertHeldUntilTheDock(Rewind(WriteSave()), LabPid, LabGuid);
        }

        [Fact]
        public void LabWithAOneSecondFlight_IsLeftToo()
        {
            Commit(Build(labStart: 500.0, labEnd: 501.0));
            PlaybackScopeTracker.NotePlayhead("L", 500.5, 500.0);
            AssertHeldUntilTheDock(Rewind(WriteSave()), LabPid, LabGuid);
        }

        [Fact]
        public void BoardedShip_IsLeftUntilTheKerbalBoards()
        {
            // The boarded ship survives as the joined flight's vessel, so its next flight already
            // names it; the boarding says the same moment.
            Timeline t = Build(type: BranchPointType.Board);
            t.Joined.VesselPersistentId = LabPid;
            t.Joined.RecordedVesselGuid = LabGuid;
            Commit(t);

            Assert.Contains(LabPid, Rewind(WriteSave()));
            Assert.Equal(DockUT, Assert.Single(HoldFinds(LabPid, LabGuid)).FirstClaimUT, 6);
        }

        // ---- The mirror cases: today's result stays ----

        [Fact]
        public void LandingAfterTheDock_LeavesNothingForTheHold()
        {
            Commit(Build(depotStart: 800.0, dockUT: 900.0));
            Rewind(WriteSave());
            Assert.Empty(RewindContext.RewindSaveInventory.LeftForHold);
            Assert.Empty(HoldFinds(LabPid, LabGuid));
        }

        [Fact]
        public void LabLaunchedAfterTheLanding_StaysStripped()
        {
            Commit(Build(labStart: 990.0, labEnd: 995.0));
            AssertStripped(Rewind(WriteSave()));
        }

        [Fact]
        public void EarlyCopyWhoseSpawningFlightIsStillAhead_StaysStripped()
        {
            Commit(Build(labStart: 990.0, labEnd: 995.0, targetPid: SpawnPid, targetGuid: SpawnGuid));
            AssertStripped(Rewind(WriteSave(SpawnPid, SpawnGuid)), SpawnPid);
        }

        [Fact]
        public void DockWithASiblingLaunchOfTheCraft_ClaimsNothing()
        {
            // The docking names another launch under the same craft-baked pid.
            Commit(Build(targetGuid: SiblingGuid));
            AssertStripped(Rewind(WriteSave()));
        }

        [Fact]
        public void SiblingLaunchInTheSave_IsNotTheDocksShip()
        {
            Commit(Build());
            Assert.Contains(LabPid, Rewind(WriteSave(labGuid: SiblingGuid)));
            Assert.Empty(RewindContext.RewindSaveInventory.LeftForHold);
            Assert.Empty(HoldFinds(LabPid, SiblingGuid));
        }

        [Fact]
        public void LabWhoseOwnReplayPutsItBack_StaysStripped()
        {
            // Its flight ends between the landing and the save's clock and replays: its own ghost
            // goes on from there.
            Commit(Build(labStart: 500.0, labEnd: 990.0));
            PlaybackScopeTracker.NotePlayhead("L", 480.0, 500.0);
            AssertStripped(Rewind(WriteSave()));
        }

        [Fact]
        public void LabWhoseEndSpawnIsStillItsOwn_StaysStripped_ThoughAFlightDocksWithIt()
        {
            // No mark: its own replay puts it back at once, so a hold would draw it a second time.
            Timeline t = Build();
            t.Lab.TerminalSpawnSupersededByRecordingId = null;
            Commit(t);
            PlaybackScopeTracker.NotePlayhead("L", 480.0, 500.0);
            AssertStripped(Rewind(WriteSave()));
            Assert.Contains(logLines, l => l.Contains("strip earlier spawn pid=100") && l.Contains("via holder-replays"));
        }

        [Fact]
        public void LabNoFlightTookOver_StaysStrippedForItsOwnEndSpawn()
        {
            Timeline t = Build(targetPid: 0u, targetGuid: null);
            t.Lab.TerminalSpawnSupersededByRecordingId = null;
            Commit(t);
            PlaybackScopeTracker.NotePlayhead("L", 480.0, 500.0);
            AssertStripped(Rewind(WriteSave()));
        }

        [Fact]
        public void DockOfAFlightAReFlyReplaced_ClaimsNothing()
        {
            // The effective set lacks the replaced docking flight and its joined one; the same
            // question with both in it leaves the ship to the hold.
            Timeline t = Build();
            Commit(t);
            RewindSpawnScope.RewindSaveInventory inventory = ReadInventory(WriteSave());
            Assert.NotEmpty(ScopeWith(inventory, new List<Recording> { t.Lab, t.Depot, t.Joined }).WaitingShips);

            RewindSpawnScope.RewindSpawnStripScope scope = ScopeWith(inventory, new List<Recording> { t.Lab });
            Assert.Empty(scope.WaitingShips);
            Assert.Contains(logLines, l => l.Contains("docks and boardings ahead of the landing: claims=0 skipped=1"));
        }

        [Theory]
        [InlineData(TerminalState.Orbiting)]
        [InlineData(TerminalState.Destroyed)]
        public void DockingFlightUnderWayAtTheLanding_TheJoinedFlightClaimsTheShip(TerminalState ending)
        {
            // The docking flight began before the landing and does not play again; the joined one does.
            // The strip did not count such a dock and took the lab, which was in no scene until then.
            Commit(Build(depotStart: 900.0, joinedEnding: ending));
            AssertHeldUntilTheDock(Rewind(WriteSave()), LabPid, LabGuid, claimedBy: "C");
        }

        [Fact]
        public void TheJoinedFlightsClaim_StaysTiedToTheArrivingFlight()
        {
            // A launch the player took back is known by the arriving flight's id.
            Commit(Build(depotStart: 900.0));
            List<ReFlyInvokeHold.ChangeClaim> claims = ReFlyInvokeHold.CollectChangeClaims(
                RecordingStore.CommittedTrees, AdjustedUT, id => id == "D", out int skipped, (claimant, joined) => joined == "C");
            ReFlyInvokeHold.ChangeClaim claim = Assert.Single(claims);
            Assert.Equal(("C", "D", 0), (claim.RecordingId, claim.ArrivingRecordingId, skipped));

            Assert.Empty(ReFlyInvokeHold.CollectChangeClaims(
                RecordingStore.CommittedTrees, AdjustedUT, id => id == "D", out skipped));
            Assert.Equal(1, skipped);
        }

        [Fact]
        public void AReplacedDockingFlightUnderWay_ClaimsNothing_ThoughTheJoinedFlightIsStillListed()
        {
            Timeline t = Build(depotStart: 900.0);
            Commit(t);
            RewindSpawnScope.RewindSaveInventory inventory = ReadInventory(WriteSave());
            Assert.NotEmpty(ScopeWith(inventory, new List<Recording> { t.Lab, t.Depot, t.Joined }).WaitingShips);
            Assert.Empty(ScopeWith(inventory, new List<Recording> { t.Lab, t.Joined }).WaitingShips);
        }

        private static RewindSpawnScope.RewindSaveInventory ReadInventory(string sfs)
        {
            ConfigNode root = ConfigNode.Load(sfs);
            var inventory = RewindSpawnScope.RewindSaveInventory.Read(root, root.GetNode("FLIGHTSTATE"));
            inventory.ClockUT = SaveUT;
            return inventory;
        }

        private static RewindSpawnScope.RewindSpawnStripScope ScopeWith(
            RewindSpawnScope.RewindSaveInventory inventory, List<Recording> effective)
        {
            return RewindSpawnScope.ResolveRewindSpawnStripScope(
                RecordingStore.CollectAllCommittedRecordings(), AdjustedUT, null, inventory, effective,
                RewindSpawnScope.CollectWaitingShipClaims(
                    RecordingStore.CommittedTrees, inventory, effective, AdjustedUT));
        }

        // ---- The kerbal who stood outside before the launch (the name half of the owner strip) ----

        [Fact]
        public void KerbalLeftOutsideByAnEarlierFlight_WhoBoardsTheRewoundShip_IsHeldUntilHeWalks()
        {
            // Bob stands where flight L left him. The depot's flight (cut in two by the optimizer, so
            // it has a chain) lands beside him; the player flies him to its hatch and he boards. His
            // walk is a recording of that tree, not of the ship's chain, so no name strips him.
            Timeline t = Build();
            t.Lab.VesselName = t.Lab.EvaCrewName = "Bob Kerman";
            Recording walk = Rec("K", "Bob Kerman", "treeD", 1080.0, DockUT, LabPid, LabGuid);
            walk.EvaCrewName = "Bob Kerman";
            walk.TerminalStateValue = TerminalState.Boarded;
            walk.ChildBranchPointId = t.Dock.Id;
            Recording landed = Rec("D2", "Depot", "treeD", 1050.0, DockUT, DepotPid, DepotGuid);
            t.Depot.ExplicitEndUT = 1050.0;
            t.Depot.ChainId = landed.ChainId = "chain-depot";
            t.Depot.ChainIndex = 0;
            landed.ChainIndex = 1;
            landed.ChildBranchPointId = t.Dock.Id;
            t.Dock.Type = BranchPointType.Board;
            t.Dock.TargetVesselPersistentId = 0u;
            t.Dock.TargetVesselGuid = null;
            t.Dock.ParentRecordingIds.Clear();
            t.Dock.ParentRecordingIds.Add("K");
            t.Dock.ParentRecordingIds.Add("D2");
            t.Lab.TerminalSpawnSupersededByRecordingId = "K";
            Commit(t, landed, walk);

            Assert.Empty(RewindSpawnScope.BuildRewindOwnerStrip(t.Depot).NameOnly);
            Assert.Contains(LabPid, Rewind(WriteSave(name: "Bob Kerman")));
            Assert.Equal(LabGuid, Assert.Single(RewindContext.RewindSaveInventory.LeftForHold).Value);
            ReFlyHoldEntry hold = Assert.Single(HoldFinds(LabPid, LabGuid));
            Assert.Equal(ReFlyInvokeHold.EvidenceFlies, hold.Evidence);
            Assert.Equal(1080.0, hold.FirstClaimUT, 6);
        }
    }
}
