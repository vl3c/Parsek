using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Runtime.Serialization;
using Xunit;

namespace Parsek.Tests
{
    /// <summary>
    /// Todo SEALED-FATE-RULINGS-2026-11-30 (the unstamped ordinary-vessel claim): a Dock or Board
    /// claim with no launch guid matches the vessel of the rewind's world with its pid only when
    /// that vessel's root part (part flightID, assigned per launch) is inside the vessel the
    /// claiming tree recorded right after the dock or board
    /// (<see cref="ReFlyInvokeHold.AdoptPartWitnessedClaimLaunches"/>). Never on a pid alone.
    /// </summary>
    [Collection("Sequential")]
    public class UnstampedDockClaimPartWitnessTests : IDisposable
    {
        private const string TugGuid = "22222222222222222222222222222222";
        private const string StationGuid = "11111111111111111111111111111111";
        private const string OtherLaunchGuid = "44444444444444444444444444444444";
        private const double RewindUT = 1000.0;
        private const uint StationPid = 42u;
        private const uint TugPid = 500u;
        private const uint StationRootUid = 7001u;
        private const uint StationOtherUid = 7002u;
        private const uint TugRootUid = 9001u;
        private const uint TugOtherUid = 9002u;

        private readonly List<string> logLines = new List<string>();

        public UnstampedDockClaimPartWitnessTests()
        {
            ParsekLog.ResetTestOverrides();
            ParsekLog.SuppressLogging = false;
            ParsekLog.VerboseOverrideForTesting = true;
            ParsekLog.TestSinkForTesting = line => logLines.Add(line);
        }

        public void Dispose()
        {
            ParsekLog.ResetTestOverrides();
        }

        private static ConfigNode VesselNode(string guid, uint pid, params uint[] partUids)
        {
            var ic = CultureInfo.InvariantCulture;
            var vessel = new ConfigNode("VESSEL");
            vessel.AddValue("pid", guid);
            vessel.AddValue("persistentId", pid.ToString(ic));
            vessel.AddValue("root", "0");
            for (int i = 0; i < partUids.Length; i++)
            {
                var part = vessel.AddNode("PART");
                part.AddValue("name", "part" + i.ToString(ic));
                part.AddValue("uid", partUids[i].ToString(ic));
                part.AddValue("persistentId", (100000u + (uint)i).ToString(ic));
            }
            return vessel;
        }

        private static Recording Rec(string id, uint pid, string guid, double startUt, double endUt)
        {
            return new Recording
            {
                RecordingId = id,
                VesselPersistentId = pid,
                RecordedVesselGuid = guid,
                ExplicitStartUT = startUt,
                ExplicitEndUT = endUt,
            };
        }

        // A later committed flight: the tug docks to the station at UT 1500 and takes it over
        // (the merged vessel keeps the tug's pid), then ends Recovered at 2000. The branch point
        // names the station's pid; stampedGuid null is a dock recorded without the partner guid.
        // mergedSnapshot null leaves the merged child without any snapshot.
        private static RecordingTree BuildTugDockTree(
            string stampedGuid, ConfigNode mergedSnapshot,
            BranchPointType type = BranchPointType.Dock)
        {
            var tree = new RecordingTree { Id = "tree-tug" };
            var tug = Rec("tug", TugPid, TugGuid, 1100.0, 1500.0);
            tug.TreeId = tree.Id;
            tree.Recordings[tug.RecordingId] = tug;
            tree.RootRecordingId = tug.RecordingId;
            var (bp, child) = ParsekFlight.BuildMergeBranchData(
                new List<string> { "tug" }, tree.Id, 1500.0, type, TugPid, "Tug",
                branchPartnerPid: StationPid, branchPartnerGuid: stampedGuid);
            tree.BranchPoints.Add(bp);
            tug.ChildBranchPointId = bp.Id;
            child.TreeId = tree.Id;
            child.RecordedVesselGuid = TugGuid;
            child.ExplicitEndUT = 2000.0;
            child.TerminalStateValue = TerminalState.Recovered;
            child.GhostVisualSnapshot = mergedSnapshot;
            child.VesselSnapshot = mergedSnapshot?.CreateCopy();
            tree.Recordings[child.RecordingId] = child;
            return tree;
        }

        private static ConfigNode MergedTugAndStation()
        {
            return VesselNode(TugGuid, TugPid, TugRootUid, TugOtherUid, StationRootUid, StationOtherUid);
        }

        private static List<ReFlyInvokeHold.ChangeClaim> Claims(RecordingTree tree)
        {
            int skipped;
            return ReFlyInvokeHold.CollectChangeClaims(
                new List<RecordingTree> { tree }, RewindUT, null, out skipped);
        }

        private static List<ReFlyHoldEntry> ClassifyStation(
            RecordingTree tree, List<ReFlyInvokeHold.ChangeClaim> claims, string worldGuid)
        {
            int matchedWithoutFuture;
            return ReFlyInvokeHold.Classify(
                new List<(uint, string)> { (StationPid, worldGuid) }, null,
                new List<Recording>(tree.Recordings.Values), new List<GameAction>(), claims, RewindUT,
                out matchedWithoutFuture);
        }

        private static Dictionary<uint, ReFlyInvokeHold.RootPartWitness> World(
            uint pid, string guid, uint rootUid)
        {
            return new Dictionary<uint, ReFlyInvokeHold.RootPartWitness>
            {
                { pid, new ReFlyInvokeHold.RootPartWitness(guid, rootUid) }
            };
        }

        [Fact]
        public void UnstampedDock_PartnerRootPartInTheMergedVessel_TakesItsGuid_AndIsHeldUntilTheDock()
        {
            var tree = BuildTugDockTree(null, MergedTugAndStation());
            var claims = Claims(tree);
            var claim = Assert.Single(claims);
            Assert.Equal(StationPid, claim.Pid);
            Assert.Null(claim.LaunchGuid);
            Assert.NotNull(claim.MergedSnapshots);
            Assert.Equal(2, claim.MergedSnapshots.Count);

            // The hole: no launch guid, the station matches nothing and stays real.
            Assert.Empty(ClassifyStation(tree, claims, StationGuid));

            int refused;
            Assert.Equal(1, ReFlyInvokeHold.AdoptPartWitnessedClaimLaunches(
                claims, World(StationPid, StationGuid, StationRootUid), out refused));
            Assert.Equal(0, refused);
            Assert.Equal(StationGuid, claim.LaunchGuid);

            var entry = Assert.Single(ClassifyStation(tree, claims, StationGuid));
            Assert.Equal(StationPid, entry.Pid);
            Assert.Equal(1500.0, entry.FirstClaimUT);
            Assert.Equal(ReFlyInvokeHold.EvidenceChanges, entry.Evidence);
            Assert.Equal("tug", entry.RecordingId);
            Assert.Contains(logLines, l => l.Contains("[RewindHold]")
                && l.Contains("Unstamped dock claim matched by part identity: pid=42")
                && l.Contains("rootPartUid=7001") && l.Contains("launchGuid=" + StationGuid));
        }

        [Fact]
        public void UnstampedDock_SamePidOtherLaunch_DifferentParts_IsNotAdopted()
        {
            // A later launch of the station's craft carries the same craft-baked pid but fresh
            // part flightIDs: it is not the vessel the tug docked to.
            var tree = BuildTugDockTree(null, MergedTugAndStation());
            var claims = Claims(tree);
            int refused;
            Assert.Equal(0, ReFlyInvokeHold.AdoptPartWitnessedClaimLaunches(
                claims, World(StationPid, OtherLaunchGuid, 6001u), out refused));
            Assert.Equal(1, refused);
            Assert.Null(claims[0].LaunchGuid);
            Assert.Empty(ClassifyStation(tree, claims, OtherLaunchGuid));
            Assert.Contains(logLines, l => l.Contains("[RewindHold]")
                && l.Contains("Unstamped dock claim not matched: pid=42")
                && l.Contains("reason=root-part-not-in-merged-vessel"));
        }

        [Fact]
        public void UnstampedDock_AVesselHoldingOnlyTheClaimersParts_IsNotAdopted()
        {
            // A vessel with the partner's pid whose own root is not in the merged vessel, even
            // though some of its parts are (the tug undocked from it before the rewind world's
            // clock moved on): the root rule refuses it where an any-part rule would not.
            var tree = BuildTugDockTree(null, MergedTugAndStation());
            var claims = Claims(tree);
            int refused;
            Assert.Equal(0, ReFlyInvokeHold.AdoptPartWitnessedClaimLaunches(
                claims, World(StationPid, OtherLaunchGuid, 8001u), out refused));
            Assert.Equal(1, refused);
            Assert.Null(claims[0].LaunchGuid);
        }

        private static ProtoVessel WorldProtoVessel(string guid, uint pid, int rootIndex, params uint[] partUids)
        {
            var pv = (ProtoVessel)FormatterServices.GetUninitializedObject(typeof(ProtoVessel));
            pv.persistentId = pid;
            pv.vesselID = new Guid(guid);
            pv.rootIndex = rootIndex;
            pv.protoPartSnapshots = new List<ProtoPartSnapshot>();
            for (int i = 0; i < partUids.Length; i++)
            {
                var pps = (ProtoPartSnapshot)FormatterServices.GetUninitializedObject(typeof(ProtoPartSnapshot));
                pps.flightID = partUids[i];
                pv.protoPartSnapshots.Add(pps);
            }
            return pv;
        }

        [Fact]
        public void UnstampedDock_WorldVesselWithANonRootPartInTheMergedVessel_ButNotItsRoot_IsRefused()
        {
            // The world vessel with the partner's pid holds one of the station's parts (uid 7002,
            // in the merged vessel) but its ROOT is a part the merged vessel never held (8001).
            // Read through the production witness collector over the world's proto vessels: the
            // root rule refuses it, where an any-part rule would adopt its guid and hold it.
            var tree = BuildTugDockTree(null, MergedTugAndStation());
            var claims = Claims(tree);
            Assert.True(VesselSnapshotOps.ContainsPartFlightId(claims[0].MergedSnapshots[0], StationOtherUid));
            Dictionary<uint, ReFlyInvokeHold.RootPartWitness> world = ParsekScenario.CollectRootPartWitnesses(
                new List<ProtoVessel> { WorldProtoVessel(OtherLaunchGuid, StationPid, 0, 8001u, StationOtherUid) });
            Assert.Equal(8001u, world[StationPid].RootPartUid);

            int refused;
            Assert.Equal(0, ReFlyInvokeHold.AdoptPartWitnessedClaimLaunches(claims, world, out refused));
            Assert.Equal(1, refused);
            Assert.Null(claims[0].LaunchGuid);
            Assert.Empty(ClassifyStation(tree, claims, OtherLaunchGuid));
            Assert.Contains(logLines, l => l.Contains("[RewindHold]")
                && l.Contains("Unstamped dock claim not matched: pid=42")
                && l.Contains("reason=root-part-not-in-merged-vessel"));
            Assert.DoesNotContain(logLines, l => l.Contains("Unstamped dock claim matched by part identity"));

            // The same world vessel through the shared scan: not held, counted as refused.
            List<ReFlyInvokeHold.ChangeClaim> changeClaims;
            ParsekScenario.CommittedFutureUseScan scan = ParsekScenario.ScanCommittedFutureUses(
                new List<(uint pid, string guid, IList<string> crew)> { (StationPid, OtherLaunchGuid, new List<string>()) },
                null, world, new List<RecordingTree> { tree }, null,
                new List<Recording>(tree.Recordings.Values), new List<GameAction>(), null, RewindUT,
                null, null, out changeClaims);
            Assert.Empty(scan.FutureEntries);
            Assert.Equal(0, scan.PartWitnessClaims);
            Assert.Equal(1, scan.PartWitnessRefused);
        }

        [Fact]
        public void StampedClaim_IsUntouched_AndCarriesNoMergedSnapshots()
        {
            var tree = BuildTugDockTree(StationGuid, MergedTugAndStation());
            var claims = Claims(tree);
            var claim = Assert.Single(claims);
            Assert.Equal(StationGuid, claim.LaunchGuid);
            Assert.Null(claim.MergedSnapshots);

            int refused;
            Assert.Equal(0, ReFlyInvokeHold.AdoptPartWitnessedClaimLaunches(
                claims, World(StationPid, OtherLaunchGuid, StationRootUid), out refused));
            Assert.Equal(0, refused);
            Assert.Equal(StationGuid, claim.LaunchGuid);
            Assert.DoesNotContain(logLines, l => l.Contains("Unstamped dock claim"));
        }

        [Fact]
        public void UnstampedDock_NoMergedSnapshot_IsNotAdopted()
        {
            var tree = BuildTugDockTree(null, null);
            var claims = Claims(tree);
            Assert.NotNull(claims[0].MergedSnapshots);
            Assert.Empty(claims[0].MergedSnapshots);
            int refused;
            Assert.Equal(0, ReFlyInvokeHold.AdoptPartWitnessedClaimLaunches(
                claims, World(StationPid, StationGuid, StationRootUid), out refused));
            Assert.Equal(1, refused);
            Assert.Null(claims[0].LaunchGuid);
            Assert.Empty(ClassifyStation(tree, claims, StationGuid));
            Assert.Contains(logLines, l => l.Contains("Unstamped dock claim not matched")
                && l.Contains("reason=no-merged-snapshot"));
        }

        [Fact]
        public void UnstampedDock_WorldVesselWithoutGuidOrRootUid_IsNotAdopted_AndNoVesselWithThePidIsNoRefusal()
        {
            var tree = BuildTugDockTree(null, MergedTugAndStation());
            int refused;
            var claims = Claims(tree);
            Assert.Equal(0, ReFlyInvokeHold.AdoptPartWitnessedClaimLaunches(
                claims, World(StationPid, null, StationRootUid), out refused));
            Assert.Equal(1, refused);
            Assert.Contains(logLines, l => l.Contains("reason=world-vessel-no-guid"));

            claims = Claims(tree);
            Assert.Equal(0, ReFlyInvokeHold.AdoptPartWitnessedClaimLaunches(
                claims, World(StationPid, StationGuid, 0u), out refused));
            Assert.Equal(1, refused);
            Assert.Contains(logLines, l => l.Contains("reason=world-vessel-no-root-uid"));

            // The partner is not in this world at all: nothing to hold, nothing refused.
            claims = Claims(tree);
            Assert.Equal(0, ReFlyInvokeHold.AdoptPartWitnessedClaimLaunches(
                claims, World(777u, StationGuid, StationRootUid), out refused));
            Assert.Equal(0, refused);

            Assert.Equal(0, ReFlyInvokeHold.AdoptPartWitnessedClaimLaunches(claims, null, out refused));
            Assert.Equal(0, ReFlyInvokeHold.AdoptPartWitnessedClaimLaunches(null,
                World(StationPid, StationGuid, StationRootUid), out refused));
        }

        [Fact]
        public void UnstampedBoard_BoardedVesselRootInTheMergedVessel_TakesItsGuid()
        {
            // A Board claim with the boarded vessel's pid but no guid: the merged vessel is the
            // boarded vessel itself with the kerbal aboard, so its root is in the snapshot.
            var boarded = VesselNode(StationGuid, StationPid, StationRootUid, StationOtherUid);
            var tree = BuildTugDockTree(null, boarded, BranchPointType.Board);
            var claims = Claims(tree);
            Assert.Equal("board", claims[0].Kind);
            int refused;
            Assert.Equal(1, ReFlyInvokeHold.AdoptPartWitnessedClaimLaunches(
                claims, World(StationPid, StationGuid, StationRootUid), out refused));
            Assert.Equal(StationGuid, claims[0].LaunchGuid);
            Assert.Contains(logLines, l => l.Contains("Unstamped board claim matched by part identity"));
        }

        [Fact]
        public void TheSharedScan_HoldsTheWitnessedPartner_AndCountsIt()
        {
            var tree = BuildTugDockTree(null, MergedTugAndStation());
            var trees = new List<RecordingTree> { tree };
            var ers = new List<Recording>(tree.Recordings.Values);
            var world = new List<(uint pid, string guid, IList<string> crew)>
            {
                (StationPid, StationGuid, new List<string>()),
            };
            List<ReFlyInvokeHold.ChangeClaim> changeClaims;
            ParsekScenario.CommittedFutureUseScan without = ParsekScenario.ScanCommittedFutureUses(
                world, null, null, trees, null, ers, new List<GameAction>(), null, RewindUT,
                null, null, out changeClaims);
            Assert.Empty(without.FutureEntries);
            Assert.Equal(0, without.PartWitnessClaims);

            ParsekScenario.CommittedFutureUseScan with = ParsekScenario.ScanCommittedFutureUses(
                world, null, World(StationPid, StationGuid, StationRootUid), trees, null, ers,
                new List<GameAction>(), null, RewindUT, null, null, out changeClaims);
            var entry = Assert.Single(with.FutureEntries);
            Assert.Equal(StationPid, entry.Pid);
            Assert.Equal(ReFlyInvokeHold.EvidenceChanges, entry.Evidence);
            Assert.Equal(1, with.PartWitnessClaims);
            Assert.Equal(0, with.PartWitnessRefused);

            ParsekScenario.CommittedFutureUseScan other = ParsekScenario.ScanCommittedFutureUses(
                new List<(uint pid, string guid, IList<string> crew)> { (StationPid, OtherLaunchGuid, new List<string>()) },
                null, World(StationPid, OtherLaunchGuid, 6001u), trees, null, ers,
                new List<GameAction>(), null, RewindUT, null, null, out changeClaims);
            Assert.Empty(other.FutureEntries);
            Assert.Equal(0, other.PartWitnessClaims);
            Assert.Equal(1, other.PartWitnessRefused);
        }

        [Fact]
        public void ContainsPartFlightId_ReadsThePartUids()
        {
            var node = MergedTugAndStation();
            Assert.True(VesselSnapshotOps.ContainsPartFlightId(node, StationRootUid));
            Assert.True(VesselSnapshotOps.ContainsPartFlightId(node, TugOtherUid));
            Assert.False(VesselSnapshotOps.ContainsPartFlightId(node, 6001u));
            Assert.False(VesselSnapshotOps.ContainsPartFlightId(node, 0u));
            Assert.False(VesselSnapshotOps.ContainsPartFlightId(null, StationRootUid));
        }

        // ---------- recorded harness fixtures (real docks, no targetVesselGuid) ----------

        private static string SavesDir()
        {
            return Path.GetFullPath(Path.Combine(AppDomain.CurrentDomain.BaseDirectory,
                "..", "..", "..", "..", "..", "harness", "fixtures", "saves"));
        }

        private static ConfigNode LoadSidecar(string save, string file)
        {
            string path = Path.Combine(SavesDir(), save, "Parsek", "Recordings", file);
            Assert.True(SnapshotSidecarCodec.TryLoad(path, out ConfigNode node, out _), path);
            Assert.NotNull(node);
            return node;
        }

        private static ReFlyInvokeHold.RootPartWitness WorldVessel(string save, uint pid)
        {
            ConfigNode root = ConfigNode.Load(Path.Combine(SavesDir(), save, "persistent.sfs"));
            Assert.NotNull(root);
            ConfigNode game = root.GetNode("GAME") ?? root;
            ConfigNode vessel = game.GetNode("FLIGHTSTATE").GetNodes("VESSEL")
                .Single(v => v.GetValue("persistentId") == pid.ToString(CultureInfo.InvariantCulture));
            uint rootUid;
            Assert.True(VesselSnapshotOps.TryReadRootPartFlightId(vessel, out rootUid));
            return new ReFlyInvokeHold.RootPartWitness(vessel.GetValue("pid"), rootUid);
        }

        [Fact]
        public void RecordedFixture_SamePidVesselOfAnotherSave_IsNotTheDockedPartner()
        {
            // rover-relay-c-recorded: vessel C (pid 612987736) docks at its second Dock to the
            // rover pid 2123618197 and absorbs it; the branch point carries no targetVesselGuid
            // and no recording of the tree carries that pid. rover-route-recorded holds a vessel
            // with the same craft-baked pid and none of the merged vessel's part flightIDs.
            ConfigNode merged = LoadSidecar("rover-relay-c-recorded",
                "b9df0ee00fd84831a0d9619b4e34fc97_ghost.craft");
            var claims = new List<ReFlyInvokeHold.ChangeClaim>
            {
                new ReFlyInvokeHold.ChangeClaim
                {
                    Pid = 2123618197u, UT = 300.0, RecordingId = "c", Kind = "dock",
                    MergedSnapshots = new List<ConfigNode> { merged },
                },
            };
            ReFlyInvokeHold.RootPartWitness other = WorldVessel("rover-route-recorded", 2123618197u);
            int refused;
            Assert.Equal(0, ReFlyInvokeHold.AdoptPartWitnessedClaimLaunches(claims,
                new Dictionary<uint, ReFlyInvokeHold.RootPartWitness> { { 2123618197u, other } },
                out refused));
            Assert.Equal(1, refused);
            Assert.Null(claims[0].LaunchGuid);

            // The claimer's own root is in its merged vessel: the snapshot does carry part uids.
            Assert.True(VesselSnapshotOps.ContainsPartFlightId(merged,
                WorldVessel("rover-relay-c-recorded", 612987736u).RootPartUid));
        }

        [Fact]
        public void RecordedFixture_DockedPartnerRoot_IsInTheMergedVessel_AndAgreesWithTheTreesGuid()
        {
            // interbody-route-recorded: an unstamped Dock onto pid 4277041026; the vessel with
            // that pid in the save has its root part in the dock child's snapshot, and the guid
            // the witness adopts is the one the tree's own recording of that pid stores.
            ConfigNode merged = LoadSidecar("interbody-route-recorded",
                "4759c914f4ce4e789abc0dd91238e75b_vessel.craft");
            var claims = new List<ReFlyInvokeHold.ChangeClaim>
            {
                new ReFlyInvokeHold.ChangeClaim
                {
                    Pid = 4277041026u, UT = 300.0, RecordingId = "r", Kind = "dock",
                    MergedSnapshots = new List<ConfigNode> { merged },
                },
            };
            ReFlyInvokeHold.RootPartWitness partner = WorldVessel("interbody-route-recorded", 4277041026u);
            int refused;
            Assert.Equal(1, ReFlyInvokeHold.AdoptPartWitnessedClaimLaunches(claims,
                new Dictionary<uint, ReFlyInvokeHold.RootPartWitness> { { 4277041026u, partner } },
                out refused));
            Assert.Equal("424fd14c8870407f81dffdf606a92db2", claims[0].LaunchGuid);
        }

        [Fact]
        public void EveryHoldSite_ReadsThePartWitness_AndLogsItsCount()
        {
            string scenario = ReadSourceFile("Controllers/ParsekScenario.RewindVesselHold.cs").Replace("\r\n", "\n");
            Assert.Contains("ReFlyInvokeHold.AdoptPartWitnessedClaimLaunches(\n                changeClaims, rootPartByPid, out partWitnessRefused);",
                scenario);
            Assert.Contains("CollectRootPartWitnesses(protoVessels), rewindUT,", scenario);
            Assert.Contains("CollectRootPartWitnesses(protoVessels),\n                cutoffUT,", scenario);
            // The plain rewind and Discard holds, and the stale-world pass's dock claims
            // (RewindSpawnScope.CollectStaleWorldDockClaims), each log the count once.
            Assert.Equal(3, CountOf(scenario, "partWitnessClaims={"));
            Assert.Contains("CollectSpaceObjectGuids(protoVessels), CollectRootPartWitnesses(protoVessels),", scenario);

            string invoke = ReadSourceFile("Rewind/RewindInvoker.StripActivate.cs").Replace("\r\n", "\n");
            Assert.Contains("rootParts =\n                ParsekScenario.CollectRootPartWitnesses(flightState.protoVessels);", invoke);
            Assert.Contains("ReFlyInvokeHold.AdoptPartWitnessedClaimLaunches(\n                changeClaims, rootParts,", invoke);
            Assert.Contains("partWitnessClaims={partWitnessClaims.ToString(ic)}", invoke);

            string gate = ReadSourceFile("Patches/ClaimedVesselDisposalGate.cs").Replace("\r\n", "\n");
            Assert.Contains("world, spaceObjects, rootParts, now, includeChains: false", gate);
            Assert.Contains("ParsekScenario.CollectRootPartWitnesses(vessels), now, includeChains: false", gate);
        }

        private static int CountOf(string text, string needle)
        {
            int n = 0, at = 0;
            while ((at = text.IndexOf(needle, at, StringComparison.Ordinal)) >= 0) { n++; at += needle.Length; }
            return n;
        }

        private static string ReadSourceFile(string relative)
        {
            string path = Path.GetFullPath(Path.Combine(AppDomain.CurrentDomain.BaseDirectory,
                "..", "..", "..", "..", "..", "Source", "Parsek", relative));
            return SourceScanText.StripCSharpComments(SourceScanText.ReadSourceText(path));
        }
    }
}
