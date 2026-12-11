using System;
using System.Collections.Generic;
using System.Globalization;
using Xunit;

namespace Parsek.Tests
{
    /// <summary>
    /// Restored-world reconcile, part A (todo REWIND-RESTORED-WORLD-PHASE-3): the ground-science
    /// cluster remap across a Parsek spawn, the pre-rewind world capture's lifetime, the
    /// committed hire recreated from the pre-rewind roster, the kerbal occupancy audit and the
    /// stock contract guard for a vessel Parsek removes.
    /// </summary>
    [Collection("Sequential")]
    public class RestoredWorldReconcileTests : IDisposable
    {
        private readonly List<string> logLines = new List<string>();
        private static readonly CultureInfo ic = CultureInfo.InvariantCulture;

        public RestoredWorldReconcileTests()
        {
            ParsekLog.ResetTestOverrides();
            ParsekLog.TestSinkForTesting = line => logLines.Add(line);
            ParsekLog.VerboseOverrideForTesting = true;
            PreRewindWorldCapture.ResetForTesting();
            GroundScienceClusterRestore.ResetForTesting();
            ParsekRemovalContractGuard.ResetForTesting();
            KerbalOccupancyAudit.ResetForLoad();
        }

        public void Dispose()
        {
            PreRewindWorldCapture.ResetForTesting();
            GroundScienceClusterRestore.ResetForTesting();
            ParsekRemovalContractGuard.ResetForTesting();
            KerbalOccupancyAudit.ResetForLoad();
            ParsekLog.ResetTestOverrides();
            ParsekLog.SuppressLogging = true;
        }

        // ------------------------------------------------------------------ fixtures

        private static ConfigNode GroundPart(uint pid, string module, uint controlUnitId)
        {
            var part = new ConfigNode("PART");
            part.AddValue("name", "groundPart");
            part.AddValue("persistentId", pid.ToString(ic));
            var m = part.AddNode("MODULE");
            m.AddValue("name", module);
            m.AddValue("ControlUnitId", controlUnitId.ToString(ic));
            m.AddValue("DistanceToController", "3.5");
            return part;
        }

        private static ConfigNode Vessel(params ConfigNode[] parts)
        {
            var v = new ConfigNode("VESSEL");
            foreach (ConfigNode p in parts) v.AddNode(p);
            return v;
        }

        private static ConfigNode ClusterPart(uint pid, string vesselGuid, double total, double lastUT)
        {
            var part = new ConfigNode("MANNEDSCIENCEPART");
            part.AddValue("PartId", pid.ToString(ic));
            part.AddValue("Enabled", "True");
            part.AddValue("PowerUnitsProduced", "0");
            var exp = part.AddNode("EXPERIMENT");
            exp.AddValue("PartId", pid.ToString(ic));
            exp.AddValue("ExperimentName", "seismicScan");
            exp.AddValue("TotalScienceGenerated", total.ToString("R", ic));
            exp.AddValue("StoredScienceData", "0.25");
            exp.AddValue("TransmittedScienceData", "1.5");
            exp.AddValue("LastScienceGeneratedUT", lastUT.ToString("R", ic));
            if (vesselGuid != null) exp.AddValue("VesselId", vesselGuid);
            return part;
        }

        private static ConfigNode Cluster(uint controller, params ConfigNode[] parts)
        {
            var c = new ConfigNode("SCIENCECLUSTER");
            c.AddValue("ControlModulePartId", controller.ToString(ic));
            c.AddValue("DeployedBody", "1");
            c.AddValue("LastScienceGeneratedUT", "1000");
            var ps = c.AddNode("MANNEDSCIENCEPARTS");
            foreach (ConfigNode p in parts) ps.AddNode(p);
            return c;
        }

        // ------------------------------------------------------------------ link remap

        [Theory]
        [InlineData(0u, 10u, 20u, 0u)]     // unlinked stays unlinked
        [InlineData(10u, 10u, 20u, 20u)]   // the controller names its own new id
        [InlineData(99u, 10u, 20u, 0u)]    // a link to another part is cleared for re-adoption
        public void RemapControlUnitId_Table(uint oldId, uint ownOld, uint ownNew, uint expected)
        {
            Assert.Equal(expected, GroundScienceClusterCopy.RemapControlUnitId(oldId, ownOld, ownNew));
        }

        [Fact]
        public void RemapControlUnitsInSpawnNode_ControllerSelfLinks_PartsClearedWithMaxDistance()
        {
            // Spawn node after RegeneratePartIdentities: 100 -> 500 (controller), 200 -> 600.
            ConfigNode spawn = Vessel(
                GroundPart(500, "ModuleGroundExpControl", 100),
                GroundPart(600, "ModuleGroundExperiment", 100));
            var plain = new ConfigNode("PART");
            plain.AddValue("persistentId", "700");
            spawn.AddNode(plain);
            var pidMap = new Dictionary<uint, uint> { { 100, 500 }, { 200, 600 }, { 300, 700 } };

            List<GroundSciencePartSpawn> parts = GroundScienceClusterCopy.RemapControlUnitsInSpawnNode(spawn, pidMap);

            Assert.Equal(2, parts.Count);
            Assert.True(parts[0].IsController);
            Assert.Equal(100u, parts[0].OldPartPid);
            Assert.Equal(500u, parts[0].NewControlUnitId);
            Assert.False(parts[1].IsController);
            Assert.Equal(200u, parts[1].OldPartPid);
            Assert.Equal(100u, parts[1].OldControlUnitId);
            Assert.Equal(0u, parts[1].NewControlUnitId);

            ConfigNode[] nodes = spawn.GetNodes("PART");
            Assert.Equal("500", nodes[0].GetNode("MODULE").GetValue("ControlUnitId"));
            Assert.Equal("3.5", nodes[0].GetNode("MODULE").GetValue("DistanceToController"));
            Assert.Equal("0", nodes[1].GetNode("MODULE").GetValue("ControlUnitId"));
            Assert.Equal(GroundScienceClusterCopy.UnlinkedDistanceText,
                nodes[1].GetNode("MODULE").GetValue("DistanceToController"));
            Assert.Equal(float.MaxValue, float.Parse(GroundScienceClusterCopy.UnlinkedDistanceText, ic));
        }

        [Fact]
        public void FindControllerPartPid_ReadsTheExpControlPart()
        {
            ConfigNode v = Vessel(GroundPart(7, "ModuleGroundExperiment", 0), GroundPart(9, "ModuleGroundExpControl", 9));
            Assert.Equal(9u, GroundScienceClusterCopy.FindControllerPartPid(v));
            Assert.Equal(0u, GroundScienceClusterCopy.FindControllerPartPid(Vessel(GroundPart(7, "ModuleGroundExperiment", 0))));
            Assert.Equal(0u, GroundScienceClusterCopy.FindControllerPartPid(null));
        }

        // ------------------------------------------------------------------ cluster remap

        private static readonly string OldGuidA = new Guid("11111111-1111-1111-1111-111111111111").ToString();
        private static readonly string NewGuidA = new Guid("22222222-2222-2222-2222-222222222222").ToString();
        private static readonly string OldGuidB = new Guid("33333333-3333-3333-3333-333333333333").ToString();

        [Fact]
        public void RemapScienceClusterNode_AllMapped_KeepsCountersAndSetsClocksToNow()
        {
            ConfigNode stored = Cluster(100,
                ClusterPart(100, null, 0, 900),
                ClusterPart(200, OldGuidA, 4.75, 950));
            var map = new Dictionary<uint, uint> { { 100, 500 }, { 200, 600 } };

            ConfigNode result = GroundScienceClusterCopy.RemapScienceClusterNode(
                stored, p => map.TryGetValue(p, out uint n) ? n : (uint?)null,
                g => g == OldGuidA ? NewGuidA : null, 5000.0, out int kept, out int dropped);

            Assert.NotNull(result);
            Assert.Equal(2, kept);
            Assert.Equal(0, dropped);
            Assert.Equal("500", result.GetValue("ControlModulePartId"));
            Assert.Equal("5000", result.GetValue("LastScienceGeneratedUT"));
            ConfigNode[] parts = result.GetNode("MANNEDSCIENCEPARTS").GetNodes("MANNEDSCIENCEPART");
            Assert.Equal("600", parts[1].GetValue("PartId"));
            ConfigNode exp = parts[1].GetNode("EXPERIMENT");
            Assert.Equal("600", exp.GetValue("PartId"));
            Assert.Equal(NewGuidA, exp.GetValue("VesselId"));
            Assert.Equal("5000", exp.GetValue("LastScienceGeneratedUT"));
            // Progress kept byte-equal.
            Assert.Equal("4.75", exp.GetValue("TotalScienceGenerated"));
            Assert.Equal("0.25", exp.GetValue("StoredScienceData"));
            Assert.Equal("1.5", exp.GetValue("TransmittedScienceData"));
            // The stored copy is not touched.
            Assert.Equal("100", stored.GetValue("ControlModulePartId"));
        }

        [Fact]
        public void RemapScienceClusterNode_PartNotInWorld_IsDropped_UnknownGuidRemoved()
        {
            ConfigNode stored = Cluster(100,
                ClusterPart(100, null, 0, 900),
                ClusterPart(200, OldGuidA, 1, 950),
                ClusterPart(300, OldGuidB, 2, 950));
            var map = new Dictionary<uint, uint> { { 100, 500 }, { 300, 700 } };

            ConfigNode result = GroundScienceClusterCopy.RemapScienceClusterNode(
                stored, p => map.TryGetValue(p, out uint n) ? n : (uint?)null,
                g => null, 10.0, out int kept, out int dropped);

            Assert.Equal(2, kept);
            Assert.Equal(1, dropped);
            Assert.Equal(new List<uint> { 500, 700 }, GroundScienceClusterCopy.ClusterPartIds(result));
            ConfigNode exp = result.GetNode("MANNEDSCIENCEPARTS").GetNodes("MANNEDSCIENCEPART")[1].GetNode("EXPERIMENT");
            Assert.False(exp.HasValue("VesselId"));
        }

        [Fact]
        public void RemapScienceClusterNode_ControllerNotInWorld_IsNull()
        {
            ConfigNode stored = Cluster(100, ClusterPart(100, null, 0, 900), ClusterPart(200, null, 3, 900));
            ConfigNode result = GroundScienceClusterCopy.RemapScienceClusterNode(
                stored, p => p == 200 ? 600u : (uint?)null, g => null, 10.0, out int kept, out _);
            Assert.Null(result);
            Assert.Equal(0, kept);
            Assert.Null(GroundScienceClusterCopy.RemapScienceClusterNode(
                null, p => p, g => g, 10.0, out _, out _));
        }

        [Fact]
        public void MergeMissingClusterParts_AddsOnlyAbsentParts_LiveProgressKept()
        {
            ConfigNode live = Cluster(500, ClusterPart(500, null, 0, 1), ClusterPart(600, null, 9, 1));
            ConfigNode remapped = Cluster(500, ClusterPart(500, null, 0, 2), ClusterPart(600, null, 1, 2), ClusterPart(700, null, 2, 2));

            int added = GroundScienceClusterCopy.MergeMissingClusterParts(live, remapped);

            Assert.Equal(1, added);
            Assert.Equal(new List<uint> { 500, 600, 700 }, GroundScienceClusterCopy.ClusterPartIds(live));
            ConfigNode kept600 = live.GetNode("MANNEDSCIENCEPARTS").GetNodes("MANNEDSCIENCEPART")[1].GetNode("EXPERIMENT");
            Assert.Equal("9", kept600.GetValue("TotalScienceGenerated"));
            Assert.Equal(0, GroundScienceClusterCopy.MergeMissingClusterParts(live, remapped));
        }

        [Fact]
        public void RecordingCodec_RoundTripsTheClusterCopy_AbsentStaysAbsent()
        {
            var source = new Recording { RecordingId = "gs-1", GroundScienceClusterNode = Cluster(100, ClusterPart(100, null, 0, 5)) };
            var node = new ConfigNode("RECORDING");
            RecordingTree.SaveRecordingInto(node, source);
            Assert.NotNull(node.GetNode(GroundScienceClusterCopy.RecordingNodeName));

            var loaded = new Recording();
            RecordingTree.LoadRecordingFrom(node, loaded);
            Assert.NotNull(loaded.GroundScienceClusterNode);
            Assert.Equal("100", loaded.GroundScienceClusterNode.GetValue("ControlModulePartId"));
            Assert.Equal(new List<uint> { 100 }, GroundScienceClusterCopy.ClusterPartIds(loaded.GroundScienceClusterNode));

            var bare = new ConfigNode("RECORDING");
            RecordingTree.SaveRecordingInto(bare, new Recording { RecordingId = "gs-2" });
            Assert.Null(bare.GetNode(GroundScienceClusterCopy.RecordingNodeName));
            var loadedBare = new Recording();
            RecordingTree.LoadRecordingFrom(bare, loadedBare);
            Assert.Null(loadedBare.GroundScienceClusterNode);
        }

        [Fact]
        public void StampAtCommit_NoControllerOrAlreadyStamped_StoresNothing()
        {
            var rec = new Recording { RecordingId = "r", VesselSnapshot = Vessel(GroundPart(7, "ModuleGroundExperiment", 0)) };
            Assert.False(GroundScienceClusterCopy.StampAtCommit(rec, "test"));
            Assert.Null(rec.GroundScienceClusterNode);

            ConfigNode existing = Cluster(9);
            var stamped = new Recording
            {
                RecordingId = "s",
                VesselSnapshot = Vessel(GroundPart(9, "ModuleGroundExpControl", 9)),
                GroundScienceClusterNode = existing,
            };
            Assert.False(GroundScienceClusterCopy.StampAtCommit(stamped, "test"));
            Assert.Same(existing, stamped.GroundScienceClusterNode);
        }

        [Fact]
        public void NoteSpawn_QueuesTheControllerOfEveryLinkedPart()
        {
            ConfigNode spawn = Vessel(GroundPart(600, "ModuleGroundExperiment", 100));
            GroundScienceClusterRestore.NoteSpawn(spawn, new Dictionary<uint, uint> { { 200, 600 } },
                OldGuidA, NewGuidA, new Recording { RecordingId = "exp" }, 1f);
            Assert.Equal(1, GroundScienceClusterRestore.PendingCountForTesting);
            Assert.Contains(logLines, l => l.Contains("[GroundScience]") && l.Contains("Ground-science links reset at spawn")
                && l.Contains("unlinked=1"));

            // A vessel without ground-science parts queues nothing.
            GroundScienceClusterRestore.ResetForTesting();
            var plain = new ConfigNode("VESSEL");
            plain.AddNode("PART").AddValue("persistentId", "5");
            GroundScienceClusterRestore.NoteSpawn(plain, new Dictionary<uint, uint>(), null, null, null, 1f);
            Assert.Equal(0, GroundScienceClusterRestore.PendingCountForTesting);
        }

        [Fact]
        public void ClusterTick_WaitsForQuietSpawns()
        {
            ConfigNode spawn = Vessel(GroundPart(500, "ModuleGroundExpControl", 100));
            GroundScienceClusterRestore.NoteSpawn(spawn, new Dictionary<uint, uint> { { 100, 500 } }, null, null, null, 5f);
            // Inside the quiet window nothing is processed (and no live read happens).
            GroundScienceClusterRestore.Tick(10.0, 5.5f);
            Assert.Equal(1, GroundScienceClusterRestore.PendingCountForTesting);
        }

        // ------------------------------------------------------------------ capture lifetime

        [Fact]
        public void PreRewindCapture_KeptByItsRestoredWorldLoad_DroppedByAnyOther()
        {
            var kerbal = new ConfigNode("KERBAL");
            kerbal.AddValue("name", "Hired Kerman");
            PreRewindWorldCapture.Install(
                new Dictionary<uint, ConfigNode> { { 100, Cluster(100) } },
                new Dictionary<string, ConfigNode> { { "Hired Kerman", kerbal } }, "test");

            // Armed but not yet consumed by its load: not readable.
            Assert.False(PreRewindWorldCapture.TryGetKerbal("Hired Kerman", out _));

            PreRewindWorldCapture.OnScenarioLoad(true, "OnLoad");
            Assert.True(PreRewindWorldCapture.TryGetKerbal("Hired Kerman", out ConfigNode got));
            Assert.Equal("Hired Kerman", got.GetValue("name"));
            Assert.True(PreRewindWorldCapture.TryGetCluster(100, out _));
            Assert.False(PreRewindWorldCapture.TryGetCluster(200, out _));

            // The next load (a scene change, an F9, a Cold load) drops it.
            PreRewindWorldCapture.OnScenarioLoad(false, "OnLoad");
            Assert.False(PreRewindWorldCapture.IsHeld);
            Assert.False(PreRewindWorldCapture.TryGetKerbal("Hired Kerman", out _));
            Assert.Contains(logLines, l => l.Contains("[RestoredWorld]") && l.Contains("Pre-rewind world captured (test): clusters=1 crew=1"));
        }

        [Fact]
        public void PreRewindCapture_ASecondRestoredWorldLoad_DropsTheOldCapture()
        {
            PreRewindWorldCapture.Install(null, new Dictionary<string, ConfigNode> { { "A", new ConfigNode("KERBAL") } }, "first");
            PreRewindWorldCapture.OnScenarioLoad(true, "OnLoad");
            PreRewindWorldCapture.OnScenarioLoad(true, "OnLoad");
            Assert.False(PreRewindWorldCapture.IsHeld);
        }

        // ------------------------------------------------------------------ committed hire

        [Fact]
        public void ReachedHire_MissingKerbal_RecreatedFromPreRewindRoster()
        {
            var recreated = new List<string>();
            int count = KerbalsModule.PromoteReachedCommittedHires(
                new[] { "Later Kerman", "Broken Kerman", "Unknown Kerman" },
                name => (ProtoCrewMember.KerbalType?)null,
                name => true,
                name => null,
                name => null,
                name =>
                {
                    if (name == "Later Kerman") { recreated.Add(name); return true; }
                    if (name == "Broken Kerman") return false;
                    return null;
                });

            Assert.Equal(1, count);
            Assert.Equal(new[] { "Later Kerman" }, recreated.ToArray());
            Assert.Contains(logLines, l => l.Contains("[INFO][KerbalsModule]")
                && l.Contains("'Later Kerman' is not on the restored save's roster; recreated from the pre-rewind roster and hired"));
            Assert.Contains(logLines, l => l.Contains("[WARN][KerbalsModule]")
                && l.Contains("recreating 'Broken Kerman' from the pre-rewind roster failed"));
            Assert.Contains(logLines, l => l.Contains("[WARN][KerbalsModule]")
                && l.Contains("'Unknown Kerman' is not on the roster; nothing to hire"));
            Assert.Contains(logLines, l => l.Contains("PromoteReachedCommittedHires: rows=3 promoted=0")
                && l.Contains("missing=1 failed=1") && l.Contains("fromPreRewind=1"));
        }

        [Fact]
        public void ReachedHire_DebugMenuKerbal_TakesPrecedenceOverThePreRewindCopy()
        {
            bool askedPreRewind = false;
            KerbalsModule.PromoteReachedCommittedHires(
                new[] { "Made Kerman" },
                name => (ProtoCrewMember.KerbalType?)null,
                name => true,
                name => true,
                name => null,
                name => { askedPreRewind = true; return true; });
            Assert.False(askedPreRewind);
        }

        // ------------------------------------------------------------------ occupancy audit

        private static KerbalOccupancyAudit.VesselCrew Crew(string label, params string[] names) =>
            new KerbalOccupancyAudit.VesselCrew { VesselLabel = label, CrewNames = names };

        [Fact]
        public void OccupancyAudit_FindsAKerbalOnTwoVessels_OnlyOnce()
        {
            var vessels = new List<KerbalOccupancyAudit.VesselCrew>
            {
                Crew("A", "Jeb", "Bill"),
                Crew("B", "Jeb"),
                Crew("C", "Bob", "Bob"), // a repeat inside one vessel is not two vessels
                Crew("D"),
            };
            List<KeyValuePair<string, List<string>>> doubled = KerbalOccupancyAudit.FindKerbalsOnSeveralVessels(vessels);
            Assert.Single(doubled);
            Assert.Equal("Jeb", doubled[0].Key);
            Assert.Equal(new List<string> { "A", "B" }, doubled[0].Value);

            int n = KerbalOccupancyAudit.Report(vessels, "test");
            Assert.Equal(1, n);
            Assert.Contains(logLines, l => l.Contains("[WARN][RestoredWorld]") && l.Contains("'Jeb' is crew of 2 vessels: A, B"));
            Assert.Contains(logLines, l => l.Contains("[INFO][RestoredWorld]")
                && l.Contains("Kerbal occupancy audit (test): vessels=4 crewSeats=5 onSeveralVessels=1"));
        }

        [Fact]
        public void OccupancyAudit_Clean_NoWarn()
        {
            Assert.Equal(0, KerbalOccupancyAudit.Report(new[] { Crew("A", "Jeb"), Crew("B", "Bill") }, "test"));
            Assert.DoesNotContain(logLines, l => l.Contains("[WARN]"));
            Assert.Empty(KerbalOccupancyAudit.FindKerbalsOnSeveralVessels(null));
        }

        [Fact]
        public void OccupancyAudit_ArmsOnlyUntilTheNextLoad()
        {
            KerbalOccupancyAudit.Arm();
            Assert.True(KerbalOccupancyAudit.IsArmedForTesting);
            // The first tick starts the delay; before it ends nothing runs (no live read).
            KerbalOccupancyAudit.TickAfterRestoredWorldLoad(1f);
            KerbalOccupancyAudit.TickAfterRestoredWorldLoad(1f + KerbalOccupancyAudit.DelaySeconds - 0.5f);
            Assert.True(KerbalOccupancyAudit.IsArmedForTesting);
            KerbalOccupancyAudit.ResetForLoad();
            Assert.False(KerbalOccupancyAudit.IsArmedForTesting);
        }

        // ------------------------------------------------------------------ contract guard

        [Fact]
        public void ContractGuard_SkipsOnlyAVesselParsekRemoved()
        {
            Guid removed = Guid.NewGuid();
            Guid other = Guid.NewGuid();
            var set = new HashSet<Guid> { removed };
            Assert.True(ParsekRemovalContractGuard.ShouldSkipStockVesselLoss(removed, set));
            Assert.False(ParsekRemovalContractGuard.ShouldSkipStockVesselLoss(other, set));
            Assert.False(ParsekRemovalContractGuard.ShouldSkipStockVesselLoss(Guid.Empty, new HashSet<Guid> { Guid.Empty }));
            Assert.False(ParsekRemovalContractGuard.ShouldSkipStockVesselLoss(removed, null));
        }

        [Fact]
        public void ContractGuard_NoteThenSkip_LogsOneInfo_ClearedByTheNextLoad()
        {
            Guid removed = Guid.NewGuid();
            Assert.False(ParsekRemovalContractGuard.ShouldSkip(removed, 42, "Station", "test-trigger"));
            ParsekRemovalContractGuard.NoteRemoval(removed, 42, "claimed-vessel removal");
            Assert.True(ParsekRemovalContractGuard.ShouldSkip(removed, 42, "Station", "test-trigger"));
            Assert.Contains(logLines, l => l.Contains("[INFO][ContractGuard]")
                && l.Contains("Stock contract vessel-loss check skipped: trigger=test-trigger pid=42"));
            ParsekRemovalContractGuard.ResetForLoad();
            Assert.False(ParsekRemovalContractGuard.ShouldSkip(removed, 42, "Station", "test-trigger"));
        }

        [Fact]
        public void ContractGuardPatches_TargetTheStockContractTypesByName()
        {
            Assert.Equal(new[]
            {
                "Contracts.Templates.OrbitalConstructionContract",
                "Contracts.Templates.RoverConstructionContract",
                "Contracts.Templates.VesselRepairContract",
            }, Parsek.Patches.ParsekRemovalPrebuiltVesselContractPatch.TargetTypeNames);
        }
    }
}
