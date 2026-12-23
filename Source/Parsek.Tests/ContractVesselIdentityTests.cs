using System;
using System.Collections.Generic;
using System.Reflection;
using System.Runtime.Serialization;
using Parsek.Patches;
using Xunit;

namespace Parsek.Tests
{
    /// <summary>
    /// todo CONTRACT-TARGET-SHIP-LOST-AFTER-REWIND: a stock contract keeps its vessel and parts by
    /// id, and a Parsek spawn regenerates every id.
    /// </summary>
    [Collection("Sequential")]
    public class ContractVesselIdentityTests : IDisposable
    {
        private const string Recorded = "11111111111111111111111111111111";
        private const string FirstSpawn = "22222222222222222222222222222222";
        private const string SecondSpawn = "33333333333333333333333333333333";

        private readonly List<string> logLines = new List<string>();

        public ContractVesselIdentityTests()
        {
            ParsekLog.TestSinkForTesting = line => logLines.Add(line);
            VesselNameStore.ResetForTesting();
        }

        public void Dispose()
        {
            VesselNameStore.ResetForTesting();
            ParsekLog.ResetTestOverrides();
        }

        private static Dictionary<uint, uint> Map(params uint[] pairs)
        {
            var map = new Dictionary<uint, uint>();
            for (int i = 0; i < pairs.Length; i += 2) map[pairs[i]] = pairs[i + 1];
            return map;
        }

        // Recorded station: pid 500, parts uid 10 / 11, persistentId 100 / 101.
        private static void Spawn(string guid, uint vesselPid, uint uidBase, uint partPidBase)
        {
            Assert.True(SpawnIdentityMap.Add(guid, Recorded, 500u,
                Map(10u, uidBase, 11u, uidBase + 1), Map(100u, partPidBase, 101u, partPidBase + 1)));
            SpawnIdentityMap.NoteVesselPid(guid, vesselPid);
        }

        private static ContractVesselWorld World(string guid, uint vesselPid, uint uidBase, uint partPidBase)
        {
            var world = new ContractVesselWorld();
            world.Add(new Guid(guid), vesselPid, new[]
            {
                new KeyValuePair<uint, uint>(uidBase, partPidBase),
                new KeyValuePair<uint, uint>(uidBase + 1, partPidBase + 1),
            });
            return world;
        }

        private static ConfigNode StationContract(string guid, string partIds)
        {
            var node = new ConfigNode("CONTRACT");
            node.AddValue("guid", "c0ffee00c0ffee00c0ffee00c0ffee00");
            ConfigNode p = node.AddNode("PARAM");
            p.AddValue("name", "SpecificVesselParameter");
            p.AddValue("targetVesselID", guid);
            p.AddValue("targetVesselName", "Station One");
            p.AddValue("partIDs", partIds);
            return node;
        }

        [Fact]
        public void StationContract_FollowsTheRespawnedStation()
        {
            Spawn(FirstSpawn, 900u, 20u, 200u);
            ConfigNode node = StationContract(Recorded, "10|11");

            Assert.True(ContractVesselIdentity.NamesAnyMovedId(node));
            ContractVesselIdentity.RewriteNode(node, World(FirstSpawn, 900u, 20u, 200u));

            ConfigNode p = node.GetNode("PARAM");
            Assert.Equal(FirstSpawn, p.GetValue("targetVesselID"));
            Assert.Equal("20|21", p.GetValue("partIDs"));
        }

        [Fact]
        public void ContractAcceptedAgainstOneSpawn_FollowsTheNextSpawnOfTheSameRecording()
        {
            Spawn(FirstSpawn, 900u, 20u, 200u);
            Spawn(SecondSpawn, 901u, 30u, 300u);
            ConfigNode node = StationContract(FirstSpawn, "20|21");

            ContractVesselIdentity.RewriteNode(node, World(SecondSpawn, 901u, 30u, 300u));

            Assert.Equal(SecondSpawn, node.GetNode("PARAM").GetValue("targetVesselID"));
            Assert.Equal("30|31", node.GetNode("PARAM").GetValue("partIDs"));
        }

        [Fact]
        public void TargetInTheWorld_IsNeverMoved()
        {
            Spawn(FirstSpawn, 900u, 20u, 200u);
            ContractVesselWorld world = World(Recorded, 500u, 10u, 100u);
            world.Add(new Guid(FirstSpawn), 900u, new[] { new KeyValuePair<uint, uint>(20u, 200u) });
            ConfigNode node = StationContract(Recorded, "10|11");

            Assert.Equal(0, ContractVesselIdentity.RewriteNode(node, world));
            Assert.Equal(Recorded, node.GetNode("PARAM").GetValue("targetVesselID"));
        }

        [Fact]
        public void LostTarget_IsLeftForStockToFail()
        {
            Spawn(FirstSpawn, 900u, 20u, 200u);
            ConfigNode node = StationContract(Recorded, "10|11");

            Assert.Equal(0, ContractVesselIdentity.RewriteNode(node, new ContractVesselWorld()));
            Assert.Equal("10|11", node.GetNode("PARAM").GetValue("partIDs"));
        }

        [Fact]
        public void SpawnOlderThanThePartRows_IsFoundByItsLinkAndGivesItsParts()
        {
            VesselNameStore.AddLink(FirstSpawn, Recorded, VesselIdentityLinkKind.Spawn, "test");
            ConfigNode node = StationContract(Recorded, "10|11");

            ContractVesselIdentity.RewriteNode(node, World(FirstSpawn, 900u, 20u, 200u));

            Assert.Equal(FirstSpawn, node.GetNode("PARAM").GetValue("targetVesselID"));
            Assert.Equal("20|21", node.GetNode("PARAM").GetValue("partIDs"));
        }

        [Theory]
        // A key per place stock keeps an id: (key, saved, expected after the re-spawn).
        [InlineData("existingParts", "10|77", "20|77")]
        [InlineData("tested", "11", "21")]
        [InlineData("part", "10", "20")]
        [InlineData("part", "liquidEngine2", "liquidEngine2")]
        [InlineData("partID", "10", "20")]
        [InlineData("partPersistentId", "101", "201")]
        [InlineData("repairPartId", "101", "201")]
        [InlineData("vesselPersistentId", "500", "900")]
        [InlineData("roverVslId", "500", "900")]
        [InlineData("constructionVslId", "500", "900")]
        [InlineData("repairVslId", "500", "900")]
        // Not an id of ours: untouched even when the number matches.
        [InlineData("cometPersistentId", "500", "500")]
        public void EveryStoredId_FollowsTheRespawnedVessel(string key, string saved, string expected)
        {
            Spawn(FirstSpawn, 900u, 20u, 200u);
            var node = new ConfigNode("CONTRACT");
            node.AddNode("PARAM").AddNode("PARAM").AddValue(key, saved);

            ContractVesselIdentity.RewriteNode(node, World(FirstSpawn, 900u, 20u, 200u));

            Assert.Equal(expected, node.GetNode("PARAM").GetNode("PARAM").GetValue(key));
        }

        public static IEnumerable<object[]> StockFields() => new[]
        {
            new object[] { typeof(FinePrint.Contracts.Parameters.SpecificVesselParameter), "partIDs" },
            new object[] { typeof(FinePrint.Contracts.Parameters.PartRequestParameter), "existingParts" },
            new object[] { typeof(Contracts.Parameters.PartTest), "testedParts" },
            new object[] { typeof(Contracts.Parameters.RecoverPart), "partsToRecover" },
            new object[] { typeof(Contracts.Parameters.AcquirePart), "partsToRecover" },
            new object[] { typeof(Contracts.Templates.RecoverAsset), "partID" },
            new object[] { typeof(FinePrint.Contracts.Parameters.RepairPartParameter), "partPersistentId" },
            new object[] { typeof(FinePrint.Contracts.Parameters.RepairPartParameter), "vesselPersistentId" },
            new object[] { typeof(FinePrint.Contracts.Parameters.ConstructionParameter), "vesselPersistentId" },
            new object[] { typeof(FinePrint.Contracts.Parameters.RoverWayPointParameter), "roverVslId" },
            new object[] { typeof(Contracts.Templates.RoverConstructionContract), "roverVesselId" },
            new object[] { typeof(Contracts.Templates.OrbitalConstructionContract), "constructionVesselId" },
            new object[] { typeof(Contracts.Templates.VesselRepairContract), "repairVesselId" },
            new object[] { typeof(Contracts.Templates.VesselRepairContract), "repairPartId" },
        };

        /// <summary>The loaded contract (accepted before the spawn) follows it too, through the
        /// field names of the real stock types.</summary>
        [Theory]
        [MemberData(nameof(StockFields))]
        public void LoadedContract_FollowsTheRespawnedVessel(Type stockType, string field)
        {
            Spawn(FirstSpawn, 900u, 20u, 200u);
            object owner = FormatterServices.GetUninitializedObject(stockType);
            GC.SuppressFinalize(owner);
            FieldInfo f = null;
            for (Type t = stockType; t != null && f == null; t = t.BaseType)
                f = t.GetField(field, BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic
                    | BindingFlags.DeclaredOnly);
            Assert.NotNull(f);
            ContractIdKind kind = ContractVesselIdentity.FieldNames[field];
            uint old = kind == ContractIdKind.VesselPid ? 500u : kind == ContractIdKind.PartPid ? 100u : 10u;
            uint next = kind == ContractIdKind.VesselPid ? 900u : kind == ContractIdKind.PartPid ? 200u : 20u;
            if (f.FieldType == typeof(uint)) f.SetValue(owner, old);
            else f.SetValue(owner, new List<uint> { old });

            Assert.Equal(1, ContractVesselIdentity.RewriteFields(owner, World(FirstSpawn, 900u, 20u, 200u)));

            Assert.Equal(next, f.FieldType == typeof(uint)
                ? (uint)f.GetValue(owner) : ((List<uint>)f.GetValue(owner))[0]);
        }

        [Fact]
        public void LoadedStationContract_TakesTheNewGuid()
        {
            Spawn(FirstSpawn, 900u, 20u, 200u);
            var p = (FinePrint.Contracts.Parameters.SpecificVesselParameter)FormatterServices
                .GetUninitializedObject(typeof(FinePrint.Contracts.Parameters.SpecificVesselParameter));
            p.targetVesselID = new Guid(Recorded);
            p.partIDs = new List<uint> { 10u, 11u };

            Assert.Equal(3, ContractVesselIdentity.RewriteFields(p, World(FirstSpawn, 900u, 20u, 200u)));
            Assert.Equal(new Guid(FirstSpawn), p.targetVesselID);
        }

        [Fact]
        public void SpawnIds_SurviveASaveAndLoad()
        {
            Spawn(FirstSpawn, 900u, 20u, 200u);
            var scenario = new ConfigNode("SCENARIO");
            VesselNameStore.Save(scenario);
            VesselNameStore.ResetForTesting();
            Assert.Equal(0, SpawnIdentityMap.Count);

            VesselNameStore.Load(scenario);

            Assert.Equal(1, SpawnIdentityMap.Count);
            Assert.Equal(new[] { 20u }, SpawnIdentityMap.SamePartUids(10u));
            Assert.Equal(new[] { 200u }, SpawnIdentityMap.SamePartPids(100u));
            Assert.Equal(new[] { 900u }, SpawnIdentityMap.SameVesselPids(500u));
            Assert.Equal(new[] { FirstSpawn }, SpawnIdentityMap.SameVesselGuids(Recorded));
        }

        [Fact]
        public void MalformedSpawnIds_AreSkippedWithAWarning()
        {
            var scenario = new ConfigNode("SCENARIO");
            ConfigNode bad = scenario.AddNode(VesselNameStore.NodeName).AddNode(SpawnIdentityMap.NodeName);
            bad.AddValue("guid", FirstSpawn);
            bad.AddValue("uids", "10>x");

            VesselNameStore.Load(scenario);

            Assert.Equal(0, SpawnIdentityMap.Count);
            Assert.Contains(logLines, l => l.Contains("[SpawnIds]") && l.Contains("skipped a malformed SPAWN_IDS"));
        }

        [Fact]
        public void SpawnIds_KeepTheNewestRows()
        {
            for (int i = 0; i <= SpawnIdentityMap.MaxRows; i++)
                SpawnIdentityMap.Add(Guid.NewGuid().ToString("N"), Recorded, 0u,
                    Map(10u, (uint)(1000 + i)), null);

            Assert.Equal(SpawnIdentityMap.MaxRows, SpawnIdentityMap.Count);
            Assert.DoesNotContain(1000u, SpawnIdentityMap.SamePartUids(10u));
            Assert.Contains(1000u + SpawnIdentityMap.MaxRows, SpawnIdentityMap.SamePartUids(10u));
        }

        // ------------------------------------------------------------------ the hold

        private static readonly HashSet<string> Target =
            new HashSet<string>(StringComparer.OrdinalIgnoreCase) { Recorded };

        private static Recording Rec(string guid, double endUT)
        {
            var rec = new Recording { RecordingId = "station-rec", RecordedVesselGuid = guid };
            rec.Points.Add(new TrajectoryPoint { ut = 100, bodyName = "Kerbin" });
            rec.Points.Add(new TrajectoryPoint { ut = endUT, bodyName = "Kerbin" });
            return rec;
        }

        private static GhostChain Chain(double spawnUT, bool terminated = false) => new GhostChain
        {
            OriginalVesselPid = 500u, LaunchGuid = Recorded, SpawnUT = spawnUT,
            TipRecordingId = "tip-rec", IsTerminated = terminated,
        };

        [Fact]
        public void Hold_WhileTheRecordedFlightHasNotEnded()
        {
            Assert.Equal("still-replaying:station-rec", ContractTargetHold.Decide(
                Target, null, null, new[] { Rec(Recorded, 500) }, 300, r => false));
        }

        [Fact]
        public void Hold_WhileAnEndedFlightHasNotSpawnedItsVessel()
        {
            Assert.Equal("not-spawned-yet:station-rec", ContractTargetHold.Decide(
                Target, null, null, new[] { Rec(Recorded, 500) }, 600, r => true));
        }

        [Fact]
        public void Hold_WhileALaterFlightClaimsTheVessel()
        {
            Assert.Equal("claimed-by-tip:tip-rec", ContractTargetHold.Decide(
                Target, new[] { Chain(900) }, null, null, 600, null));
            // The tip's spawn is due but blocked: the flight still lists the chain.
            Assert.Equal("claimed-by-tip:tip-rec", ContractTargetHold.Decide(
                Target, new[] { Chain(900) }, new[] { Chain(900) }, null, 950, null));
        }

        [Fact]
        public void NoHold_ForAVesselThatIsReallyLost()
        {
            // Spawned (or destroyed) already, another vessel's recording, a chain that ends in a
            // loss, a chain whose tip has spawned.
            Assert.Null(ContractTargetHold.Decide(
                Target, null, null, new[] { Rec(Recorded, 500) }, 600, r => false));
            Assert.Null(ContractTargetHold.Decide(
                Target, null, null, new[] { Rec(FirstSpawn, 500), Rec(null, 500) }, 300, r => true));
            Assert.Null(ContractTargetHold.Decide(
                Target, new[] { Chain(900, terminated: true) }, null, null, 600, null));
            Assert.Null(ContractTargetHold.Decide(Target, new[] { Chain(900) }, null, null, 950, null));
        }

        // The live answer for one ended recording, with the decision the spawning scenes make.
        private static string DecideAtEnd(Recording rec, bool sameCraftInWorld, params GhostChain[] chains)
        {
            var byPid = new Dictionary<uint, GhostChain>();
            foreach (GhostChain c in chains) byPid[c.OriginalVesselPid] = c;
            return ContractTargetHold.Decide(Target, chains, null, new[] { rec }, 950,
                r => ContractTargetHold.StillOwesItsVessel(r, byPid, x => sameCraftInWorld));
        }

        private static Recording OrbitingStation()
        {
            Recording rec = Rec(Recorded, 500);
            rec.VesselName = "Station";
            rec.VesselPersistentId = 500u;
            rec.TerminalStateValue = TerminalState.Orbiting;
            rec.VesselSnapshot = new ConfigNode("VESSEL");
            rec.VesselSnapshot.AddValue("sit", "ORBITING");
            rec.VesselSnapshot.AddNode("PART").AddValue("name", "probeCoreOcto");
            return rec;
        }

        [Fact]
        public void Hold_WhileARewoundLaunchIsNotReflown()
        {
            Recording rec = OrbitingStation();
            Assert.Equal("not-spawned-yet:station-rec", DecideAtEnd(rec, false));

            rec.SpawnSuppressedByRewind = true;
            rec.SpawnSuppressedByRewindReason = ParsekScenario.RewindSpawnSuppressionReasonSameRecording;
            Assert.Equal("not-spawned-yet:station-rec", DecideAtEnd(rec, false));
            Assert.Null(DecideAtEnd(rec, true));
        }

        [Fact]
        public void NoHold_ForASpawnGivenUpForGood()
        {
            Recording rec = OrbitingStation();
            rec.TerminalSpawnCannotSpawnSafely = true;
            Assert.Null(DecideAtEnd(rec, false));
        }

        // The spawner refuses a recording whose load failed three times, in every scene.
        [Fact]
        public void NoHold_ForASpawnThatRanOutOfAttempts()
        {
            Recording rec = OrbitingStation();
            rec.SpawnAttempts = VesselSpawner.MaxSpawnAttempts - 1;
            Assert.NotNull(DecideAtEnd(rec, false));
            rec.SpawnAttempts = VesselSpawner.MaxSpawnAttempts;
            Assert.Null(DecideAtEnd(rec, false));
        }

        [Fact]
        public void AVesselALaterFlightContinues_IsHeldForThatFlightsTipOnly()
        {
            Recording station = OrbitingStation();
            GhostChain chain = Chain(900);
            chain.Links.Add(new ChainLink { recordingId = station.RecordingId, treeId = "t", ut = 400 });
            // Its tip has spawned (or was lost): the station's own recording owes nothing.
            Assert.Null(DecideAtEnd(station, false, chain));
            chain.IsTerminated = true;
            Assert.Null(DecideAtEnd(station, false, chain));

            // The tip is due and in orbit, which the Space Center does not spawn.
            chain.IsTerminated = false;
            Recording tip = OrbitingStation();
            tip.RecordingId = "tip-rec";
            tip.RecordedVesselGuid = FirstSpawn;
            Assert.Equal("claimed-by-tip:tip-rec", DecideAtEnd(tip, false, chain));
            tip.SpawnedVesselPersistentId = 7u;
            Assert.Null(DecideAtEnd(tip, false, chain));
        }
    }
}
