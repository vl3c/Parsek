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

        private static Func<uint, string, GroundPartResolution?> Resolver(
            Dictionary<uint, uint> map, Func<string, string> guidOf)
            => (p, g) => map.TryGetValue(p, out uint n)
                ? new GroundPartResolution { Pid = n, VesselGuid = g == null ? null : guidOf(g) }
                : (GroundPartResolution?)null;

        [Fact]
        public void RemapScienceClusterNode_AllMapped_KeepsCountersAndSetsClocksToNow()
        {
            ConfigNode stored = Cluster(100,
                ClusterPart(100, null, 0, 900),
                ClusterPart(200, OldGuidA, 4.75, 950));
            var map = new Dictionary<uint, uint> { { 100, 500 }, { 200, 600 } };

            ConfigNode result = GroundScienceClusterCopy.RemapScienceClusterNode(
                stored, Resolver(map, g => g == OldGuidA ? NewGuidA : null), 5000.0, out int kept, out int dropped);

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
                stored, Resolver(map, g => null), 10.0, out int kept, out int dropped);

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
                stored, Resolver(new Dictionary<uint, uint> { { 200, 600 } }, g => null), 10.0, out int kept, out _);
            Assert.Null(result);
            Assert.Equal(0, kept);
            Assert.Null(GroundScienceClusterCopy.RemapScienceClusterNode(
                null, (p, g) => new GroundPartResolution { Pid = p }, 10.0, out _, out _));
        }

        [Fact]
        public void MergeStoredClusterParts_AddsAbsentParts_LiveProgressKept()
        {
            ConfigNode live = Cluster(500, ClusterPart(500, null, 0, 1), ClusterPart(600, null, 9, 1));
            ConfigNode remapped = Cluster(500, ClusterPart(500, null, 0, 2), ClusterPart(600, null, 1, 2), ClusterPart(700, null, 2, 2));

            Assert.True(GroundScienceClusterCopy.MergeStoredClusterParts(live, remapped, out int added, out int restored));

            Assert.Equal(1, added);
            Assert.Equal(0, restored);
            Assert.Equal(new List<uint> { 500, 600, 700 }, GroundScienceClusterCopy.ClusterPartIds(live));
            ConfigNode kept600 = live.GetNode("MANNEDSCIENCEPARTS").GetNodes("MANNEDSCIENCEPART")[1].GetNode("EXPERIMENT");
            Assert.Equal("9", kept600.GetValue("TotalScienceGenerated"));
            Assert.False(GroundScienceClusterCopy.MergeStoredClusterParts(live, remapped, out _, out _));
        }

        [Fact]
        public void MergeStoredClusterParts_PartStockConnectedWithNoProgress_TakesTheStoredEntry()
        {
            // An experiment that spawns loaded beside its running station: stock connects it at
            // once, under its new id, as a new experiment that has generated nothing.
            ConfigNode live = Cluster(500, ClusterPart(500, null, 0, 1), ClusterPart(600, NewGuidA, 0, 1));
            ConfigNode remapped = Cluster(500, ClusterPart(500, null, 0, 2), ClusterPart(600, NewGuidA, 4.75, 2));

            Assert.True(GroundScienceClusterCopy.MergeStoredClusterParts(live, remapped, out int added, out int restored));

            Assert.Equal(0, added);
            Assert.Equal(1, restored);
            Assert.Equal(new List<uint> { 500, 600 }, GroundScienceClusterCopy.ClusterPartIds(live));
            Assert.Equal(4.75, GroundScienceClusterCopy.SumScienceGenerated(live));
            // The second pass finds nothing to do: the entry now carries its progress.
            Assert.False(GroundScienceClusterCopy.MergeStoredClusterParts(live, remapped, out _, out _));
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
            Assert.True(PreRewindWorldCapture.TryGetCluster(100, Guid.Empty, out _));
            Assert.False(PreRewindWorldCapture.TryGetCluster(200, Guid.Empty, out _));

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

        // ------------------------------------------------------------------ previously spawned station

        private static ConfigNode SnapshotVessel(string guid, ConfigNode part)
        {
            var v = new ConfigNode("VESSEL");
            v.AddValue("pid", guid);
            v.AddNode(part);
            return v;
        }

        private static LiveSpawnedVessel Spawned(Guid liveGuid, uint livePid, string partName, ConfigNode snapshot) =>
            new LiveSpawnedVessel
            {
                LiveGuid = liveGuid,
                LiveParts = new List<KeyValuePair<uint, string>> { new KeyValuePair<uint, string>(livePid, partName) },
                RecordedSnapshot = snapshot,
                RecordingId = "rec",
            };

        private static readonly Guid RecordedControllerGuid = new Guid("44444444-4444-4444-4444-444444444444");
        private static readonly Guid RecordedExperimentGuid = new Guid("55555555-5555-5555-5555-555555555555");
        private static readonly Guid LiveControllerGuid = new Guid("66666666-6666-6666-6666-666666666666");
        private static readonly Guid LiveExperimentGuid = new Guid("77777777-7777-7777-7777-777777777777");

        /// <summary>A pre-rewind world whose station a Parsek spawn made earlier (live pids
        /// 510 / 511): the capture is keyed and written in the recorded snapshot's ids (10 /
        /// 11), the ids the restored world's spawn of the same recordings starts from, so the
        /// station's progress comes back from the capture, not the older commit-time copy.</summary>
        [Fact]
        public void PreRewindCapture_PreviouslySpawnedStation_KeyedByTheRecordedIds()
        {
            ConfigNode controllerSnapshot = SnapshotVessel(RecordedControllerGuid.ToString("N"),
                GroundPart(10, "ModuleGroundExpControl", 10));
            ConfigNode experimentSnapshot = SnapshotVessel(RecordedExperimentGuid.ToString("N"),
                GroundPart(11, "ModuleGroundExperiment", 10));
            GroundScienceSpawnLineage lineage = GroundScienceClusterCopy.BuildSpawnLineage(new List<LiveSpawnedVessel>
            {
                Spawned(LiveControllerGuid, 510, "groundPart", controllerSnapshot),
                Spawned(LiveExperimentGuid, 511, "groundPart", experimentSnapshot),
            });
            Assert.Equal(2, lineage.Vessels);
            Assert.Equal(0, lineage.Refused);

            ConfigNode live = Cluster(510, ClusterPart(511, LiveExperimentGuid.ToString(), 7.5, 4000));
            PreRewindWorldCapture.Install(new Dictionary<uint, ConfigNode> { { 510, live } }, null, "test", lineage);
            PreRewindWorldCapture.OnScenarioLoad(true, "OnLoad");

            Assert.False(PreRewindWorldCapture.TryGetCluster(510, Guid.Empty, out _));
            Assert.True(PreRewindWorldCapture.TryGetCluster(10, Guid.Empty, out ConfigNode got));
            Assert.Equal("10", got.GetValue("ControlModulePartId"));
            ConfigNode part = got.GetNode("MANNEDSCIENCEPARTS").GetNode("MANNEDSCIENCEPART");
            Assert.Equal("11", part.GetValue("PartId"));
            ConfigNode exp = part.GetNode("EXPERIMENT");
            Assert.Equal("11", exp.GetValue("PartId"));
            Assert.Equal(RecordedExperimentGuid, new Guid(exp.GetValue("VesselId")));
            Assert.Equal(7.5, double.Parse(exp.GetValue("TotalScienceGenerated"), ic));
            // The live world's node is untouched.
            Assert.Equal("510", live.GetValue("ControlModulePartId"));
            Assert.Contains(logLines, l => l.Contains("[RestoredWorld]") && l.Contains("clustersOnParsekSpawns=1")
                && l.Contains("spawnLineageVessels=2"));
        }

        [Fact]
        public void SpawnLineage_ChangedVessel_IsRefused_ClusterKeepsItsLiveIds()
        {
            ConfigNode controllerSnapshot = SnapshotVessel(RecordedControllerGuid.ToString("N"),
                GroundPart(10, "ModuleGroundExpControl", 10));
            GroundScienceSpawnLineage lineage = GroundScienceClusterCopy.BuildSpawnLineage(new List<LiveSpawnedVessel>
            {
                Spawned(LiveControllerGuid, 510, "otherPart", controllerSnapshot),
                new LiveSpawnedVessel { LiveGuid = LiveExperimentGuid, RecordedSnapshot = controllerSnapshot },
            });
            Assert.Equal(0, lineage.Vessels);
            Assert.Equal(2, lineage.Refused);
            Assert.Empty(lineage.LivePartToRecorded);

            ConfigNode translated = GroundScienceClusterCopy.TranslateClusterToRecordedIds(Cluster(510), lineage, out int n);
            Assert.Equal(0, n);
            Assert.Equal("510", translated.GetValue("ControlModulePartId"));
        }

        [Fact]
        public void SpawnLineage_UnderscorePartNames_MatchTheirRuntimeDotForm()
        {
            ConfigNode part = GroundPart(10, "ModuleGroundExpControl", 10);
            part.SetValue("name", "DeployedCentralStation_v2");
            GroundScienceSpawnLineage lineage = GroundScienceClusterCopy.BuildSpawnLineage(new List<LiveSpawnedVessel>
            {
                Spawned(LiveControllerGuid, 510, "DeployedCentralStation.v2", SnapshotVessel(RecordedControllerGuid.ToString("N"), part)),
            });
            Assert.Equal(1, lineage.Vessels);
            Assert.Equal(10u, lineage.LivePartToRecorded[510]);
            Assert.Equal(RecordedControllerGuid, lineage.LiveGuidToRecorded[LiveControllerGuid]);
        }

        /// <summary>Experiment E was spawned before the rewind point (it stays in the restored
        /// world under its live id) and controller C after it (the restored world spawns it
        /// again). The capture holds E under its recorded id; the restore must find E by the
        /// live id the earlier spawn gave it and keep it, with its progress.</summary>
        [Fact]
        public void ClusterRestore_PartNotSpawnedAgain_KeptUnderItsLiveId()
        {
            ConfigNode controllerSnapshot = SnapshotVessel(RecordedControllerGuid.ToString("N"),
                GroundPart(10, "ModuleGroundExpControl", 10));
            ConfigNode experimentSnapshot = SnapshotVessel(RecordedExperimentGuid.ToString("N"),
                GroundPart(11, "ModuleGroundExperiment", 10));
            GroundScienceSpawnLineage lineage = GroundScienceClusterCopy.BuildSpawnLineage(new List<LiveSpawnedVessel>
            {
                Spawned(LiveControllerGuid, 510, "groundPart", controllerSnapshot),
                Spawned(LiveExperimentGuid, 511, "groundPart", experimentSnapshot),
            });
            ConfigNode live = Cluster(510, ClusterPart(511, LiveExperimentGuid.ToString(), 7.5, 4000));
            PreRewindWorldCapture.Install(new Dictionary<uint, ConfigNode> { { 510, live } }, null, "test", lineage);
            PreRewindWorldCapture.OnScenarioLoad(true, "OnLoad");

            // The restored world spawns only the controller: recorded 10 -> new 910.
            Guid respawnedControllerGuid = Guid.NewGuid();
            ConfigNode spawn = SnapshotVessel(respawnedControllerGuid.ToString("N"), GroundPart(910, "ModuleGroundExpControl", 10));
            GroundScienceClusterRestore.NoteSpawn(spawn, new Dictionary<uint, uint> { { 10, 910 } },
                RecordedControllerGuid.ToString("N"), respawnedControllerGuid.ToString("N"), null, 0f);

            Assert.True(PreRewindWorldCapture.TryGetCluster(10, Guid.Empty, out ConfigNode stored));
            var world = new HashSet<uint> { 910, 511 };
            ConfigNode remapped = GroundScienceClusterRestore.RemapStored(stored,
                new ClusterStationKey(10, Guid.Empty), 5000.0, world.Contains, null, out int kept, out int dropped);

            Assert.NotNull(remapped);
            Assert.Equal("910", remapped.GetValue("ControlModulePartId"));
            Assert.Equal(1, kept);
            Assert.Equal(0, dropped);
            ConfigNode part = remapped.GetNode("MANNEDSCIENCEPARTS").GetNode("MANNEDSCIENCEPART");
            Assert.Equal("511", part.GetValue("PartId"));
            ConfigNode exp = part.GetNode("EXPERIMENT");
            Assert.Equal(LiveExperimentGuid, new Guid(exp.GetValue("VesselId")));
            Assert.Equal(7.5, double.Parse(exp.GetValue("TotalScienceGenerated"), ic));
            Assert.Equal(5000.0, double.Parse(exp.GetValue("LastScienceGeneratedUT"), ic));

            // A part this load spawned again resolves only to its new id, never to the old live one.
            Assert.Null(GroundScienceClusterRestore.ResolvePart(10, Guid.Empty, new HashSet<uint> { 510 }.Contains));
            // Without the capture (another load), the recorded id is not in the world: dropped.
            PreRewindWorldCapture.OnScenarioLoad(false, "OnLoad");
            Assert.Null(GroundScienceClusterRestore.ResolvePart(11, RecordedExperimentGuid, world.Contains));
        }

        /// <summary>RLH-7's measured shape: the rewind's Space Center spawns controller C, a
        /// scene change comes before the restore's quiet second, and experiment E spawns in a
        /// later scene. The capture is gone by then (another load), the carry holds the
        /// station's cluster; the restore must find C through the spawn that made it in the
        /// earlier scene and register the carried copy on it, progress kept.</summary>
        [Fact]
        public void ClusterRestore_ControllerSpawnedInAnEarlierScene_CarriedClusterRestoresOnIt()
        {
            RestoredWorldCarry.ResetForTesting();
            try
            {
                ConfigNode carried = Cluster(10, ClusterPart(11, RecordedExperimentGuid.ToString(), 7.5, 4000));
                RestoredWorldCarry.Replace(null, new Dictionary<ClusterStationKey, ConfigNode>
                {
                    { new ClusterStationKey(10, RecordedControllerGuid), carried },
                }, "test");

                // Scene 1 (the rewind's Space Center): controller recorded 10 -> new 910.
                Guid newControllerGuid = Guid.NewGuid();
                GroundScienceClusterRestore.NoteSpawn(
                    SnapshotVessel(newControllerGuid.ToString("N"), GroundPart(910, "ModuleGroundExpControl", 10)),
                    new Dictionary<uint, uint> { { 10, 910 } },
                    RecordedControllerGuid.ToString("N"), newControllerGuid.ToString("N"), null, 0f);
                // The scene changes before the quiet second: an in-session load.
                PreRewindWorldCapture.OnScenarioLoad(false, "OnLoad");
                GroundScienceClusterRestore.OnScenarioLoad(false, false);
                Assert.Equal(1, GroundScienceClusterRestore.PendingCountForTesting);

                // Scene 2: experiment recorded 11 -> new 911, still naming the old controller.
                Guid newExperimentGuid = Guid.NewGuid();
                GroundScienceClusterRestore.NoteSpawn(
                    SnapshotVessel(newExperimentGuid.ToString("N"), GroundPart(911, "ModuleGroundExperiment", 10)),
                    new Dictionary<uint, uint> { { 11, 911 } },
                    RecordedExperimentGuid.ToString("N"), newExperimentGuid.ToString("N"), null, 5f);
                Assert.Equal(1, GroundScienceClusterRestore.PendingCountForTesting);

                var world = new HashSet<uint> { 910, 911 };
                string source = GroundScienceClusterRestore.ResolveQueuedCluster(
                    new ClusterStationKey(10, RecordedControllerGuid), 5000.0, world.Contains, null,
                    out ConfigNode stored, out ConfigNode remapped);
                Assert.Equal("carried", source);
                Assert.Same(carried, stored);
                Assert.NotNull(remapped);
                Assert.Equal("910", remapped.GetValue("ControlModulePartId"));
                ConfigNode part = remapped.GetNode("MANNEDSCIENCEPARTS").GetNode("MANNEDSCIENCEPART");
                Assert.Equal("911", part.GetValue("PartId"));
                ConfigNode exp = part.GetNode("EXPERIMENT");
                Assert.Equal(newExperimentGuid, new Guid(exp.GetValue("VesselId")));
                Assert.Equal(7.5, double.Parse(exp.GetValue("TotalScienceGenerated"), ic));
                Assert.Contains(logLines, l => l.Contains("[GroundScience]")
                    && l.Contains("Ground-science spawn links kept across the load (same save)"));

                // A load that replaces the world drops the links: cold, or restored-world.
                GroundScienceClusterRestore.OnScenarioLoad(false, true);
                Assert.Equal(0, GroundScienceClusterRestore.PendingCountForTesting);
                Assert.Null(GroundScienceClusterRestore.ResolvePart(10, RecordedControllerGuid, world.Contains));
            }
            finally
            {
                RestoredWorldCarry.ResetForTesting();
            }
        }

        [Theory]
        [InlineData(false, false, true)]
        [InlineData(true, false, false)]
        [InlineData(false, true, false)]
        [InlineData(true, true, false)]
        public void SpawnLinks_KeptByEveryLoadOfTheSameSave_DroppedByANewSessionOrARestoredWorld(
            bool newSaveSession, bool restoredWorld, bool keep)
        {
            // An F9 / pause-menu load and a stock revert are loads of the same save: kept.
            Assert.Equal(keep, GroundScienceClusterRestore.KeepsSpawnLinksAcrossLoad(newSaveSession, restoredWorld));
        }

        /// <summary>A recording spawned twice: its old part id resolves to the one copy still in
        /// the world, and to nothing while both are (never a guess).</summary>
        [Fact]
        public void ResolvePart_RecordingSpawnedTwice_OnlyTheCopyInTheWorld()
        {
            GroundScienceClusterRestore.NoteSpawn(Vessel(GroundPart(910, "ModuleGroundExpControl", 10)),
                new Dictionary<uint, uint> { { 10, 910 } }, null, null, null, 0f);
            GroundScienceClusterRestore.OnScenarioLoad(false, false);
            GroundScienceClusterRestore.NoteSpawn(Vessel(GroundPart(920, "ModuleGroundExpControl", 10)),
                new Dictionary<uint, uint> { { 10, 920 } }, null, null, null, 1f);
            Assert.Equal(920u, GroundScienceClusterRestore.ResolvePart(10, Guid.Empty, new HashSet<uint> { 920 }.Contains)?.Pid);
            Assert.Equal(910u, GroundScienceClusterRestore.ResolvePart(10, Guid.Empty, new HashSet<uint> { 910, 10 }.Contains)?.Pid);
            Assert.Null(GroundScienceClusterRestore.ResolvePart(10, Guid.Empty, new HashSet<uint> { 910, 920 }.Contains));
            Assert.Null(GroundScienceClusterRestore.ResolvePart(10, Guid.Empty, new HashSet<uint> { 10 }.Contains));
        }

        private static readonly Guid StationA = new Guid("a0000000-0000-0000-0000-00000000000a");
        private static readonly Guid StationB = new Guid("b0000000-0000-0000-0000-00000000000b");
        private static readonly Guid ExpA = new Guid("a1000000-0000-0000-0000-00000000000a");
        private static readonly Guid ExpB = new Guid("b1000000-0000-0000-0000-00000000000b");
        private static readonly Guid PanelA = new Guid("a2000000-0000-0000-0000-00000000000a");
        private static readonly Guid PanelB = new Guid("b2000000-0000-0000-0000-00000000000b");

        private static void SpawnOne(uint oldPid, string module, uint controlUnit, uint newPid, Guid oldGuid, Guid newGuid)
        {
            GroundScienceClusterRestore.NoteSpawn(
                SnapshotVessel(newGuid.ToString("N"), GroundPart(newPid, module, controlUnit)),
                new Dictionary<uint, uint> { { oldPid, newPid } },
                oldGuid.ToString("N"), newGuid.ToString("N"), null, 0f);
        }

        /// <summary>Finding 1: one recorded experiment vessel spawned twice gives two new
        /// vessels; the copy in the world is 910 of the FIRST spawn, so its experiment must name
        /// the first spawn's vessel, never the last spawn's (a last-wins old -> new guid map).</summary>
        [Fact]
        public void ResolvePart_SameOldGuidSpawnedTwice_PartAndVesselGuidComeFromOneCopy()
        {
            Guid first = Guid.NewGuid(), second = Guid.NewGuid();
            SpawnOne(10, "ModuleGroundExpControl", 10, 900, StationA, Guid.NewGuid());
            SpawnOne(11, "ModuleGroundExperiment", 10, 910, ExpA, first);
            SpawnOne(11, "ModuleGroundExperiment", 10, 920, ExpA, second);
            var world = new HashSet<uint> { 900, 910 };

            ConfigNode remapped = GroundScienceClusterRestore.RemapStored(
                Cluster(10, ClusterPart(11, ExpA.ToString(), 3.0, 100)),
                new ClusterStationKey(10, StationA), 500.0, world.Contains, null, out int kept, out int dropped);

            Assert.Equal(1, kept);
            Assert.Equal(0, dropped);
            ConfigNode part = remapped.GetNode("MANNEDSCIENCEPARTS").GetNode("MANNEDSCIENCEPART");
            Assert.Equal("910", part.GetValue("PartId"));
            Assert.Equal(first, new Guid(part.GetNode("EXPERIMENT").GetValue("VesselId")));
        }

        /// <summary>Finding 2: two stations of one craft (placed ground parts keep the stored
        /// inventory part's craft-baked persistentId, so both stations' parts share pids 10 /
        /// 11 / 12). Each restores on its own controller with its own experiment (told apart by
        /// the experiment's recorded vessel) and its own panel (no vessel id: the copy nearest
        /// its controller).</summary>
        [Fact]
        public void ClusterRestore_TwoStationsOfOneCraft_EachRestoredOnItsOwnParts()
        {
            Guid nA = Guid.NewGuid(), nB = Guid.NewGuid(), nEA = Guid.NewGuid(), nEB = Guid.NewGuid();
            SpawnOne(10, "ModuleGroundExpControl", 10, 910, StationA, nA);
            SpawnOne(11, "ModuleGroundExperiment", 10, 911, ExpA, nEA);
            SpawnOne(12, "ModuleGroundSciencePart", 10, 912, PanelA, Guid.NewGuid());
            SpawnOne(10, "ModuleGroundExpControl", 10, 920, StationB, nB);
            SpawnOne(11, "ModuleGroundExperiment", 10, 921, ExpB, nEB);
            SpawnOne(12, "ModuleGroundSciencePart", 10, 922, PanelB, Guid.NewGuid());
            var world = new HashSet<uint> { 910, 911, 912, 920, 921, 922 };
            var position = new Dictionary<uint, double> { { 910, 0 }, { 911, 3 }, { 912, 5 }, { 920, 1000 }, { 921, 1004 }, { 922, 1006 } };
            Func<uint, uint, double?> distance = (a, b) => Math.Abs(position[a] - position[b]);

            ConfigNode StoredOf(Guid exp, double total) => Cluster(10,
                ClusterPart(11, exp.ToString(), total, 100), ClusterPart(12, null, 0, 100));
            ConfigNode a = GroundScienceClusterRestore.RemapStored(StoredOf(ExpA, 1.0),
                new ClusterStationKey(10, StationA), 500.0, world.Contains, distance, out int keptA, out _);
            ConfigNode b = GroundScienceClusterRestore.RemapStored(StoredOf(ExpB, 2.0),
                new ClusterStationKey(10, StationB), 500.0, world.Contains, distance, out int keptB, out _);

            Assert.Equal("910", a.GetValue("ControlModulePartId"));
            Assert.Equal(new List<uint> { 911, 912 }, GroundScienceClusterCopy.ClusterPartIds(a));
            Assert.Equal(nEA, new Guid(a.GetNode("MANNEDSCIENCEPARTS").GetNodes("MANNEDSCIENCEPART")[0]
                .GetNode("EXPERIMENT").GetValue("VesselId")));
            Assert.Equal("920", b.GetValue("ControlModulePartId"));
            Assert.Equal(new List<uint> { 921, 922 }, GroundScienceClusterCopy.ClusterPartIds(b));
            Assert.Equal(nEB, new Guid(b.GetNode("MANNEDSCIENCEPARTS").GetNodes("MANNEDSCIENCEPART")[0]
                .GetNode("EXPERIMENT").GetValue("VesselId")));
            Assert.Equal(2, keptA);
            Assert.Equal(2, keptB);

            // With no distance known, the panel shared by both stations is never guessed.
            ConfigNode blind = GroundScienceClusterRestore.RemapStored(StoredOf(ExpA, 1.0),
                new ClusterStationKey(10, StationA), 500.0, world.Contains, null, out int keptBlind, out int droppedBlind);
            Assert.Equal(new List<uint> { 911 }, GroundScienceClusterCopy.ClusterPartIds(blind));
            Assert.Equal(1, droppedBlind);
        }

        [Fact]
        public void PickPartLink_Rules()
        {
            var links = new List<GroundSciencePartLink>
            {
                new GroundSciencePartLink { OldVesselGuid = StationA, NewPid = 1 },
                new GroundSciencePartLink { OldVesselGuid = StationB, NewPid = 2 },
            };
            Func<uint, bool> both = p => p == 1 || p == 2;
            // Scoped by the recorded vessel.
            Assert.Equal(2u, GroundScienceClusterCopy.PickPartLink(links, StationB, both, 0, null, out bool inScope)?.NewPid);
            Assert.True(inScope);
            Assert.Null(GroundScienceClusterCopy.PickPartLink(links, PanelA, both, 0, null, out inScope));
            Assert.False(inScope);
            // Unknown vessel: nearest to the controller, never on a tie or with no distance.
            Assert.Equal(1u, GroundScienceClusterCopy.PickPartLink(links, Guid.Empty, both, 9,
                (p, c) => p == 1 ? 2.0 : 30.0, out _)?.NewPid);
            Assert.Null(GroundScienceClusterCopy.PickPartLink(links, Guid.Empty, both, 9, (p, c) => 5.0 + p * 0.1, out _));
            Assert.Null(GroundScienceClusterCopy.PickPartLink(links, Guid.Empty, both, 9, (p, c) => null, out _));
            Assert.Null(GroundScienceClusterCopy.PickPartLink(links, Guid.Empty, both, 0, (p, c) => 1.0 * p, out _));
            // Two present copies that could be one recorded vessel spawned twice: never a guess.
            var twice = new List<GroundSciencePartLink>
            {
                new GroundSciencePartLink { OldVesselGuid = StationA, NewPid = 1 },
                new GroundSciencePartLink { OldVesselGuid = StationA, NewPid = 2 },
            };
            Assert.Null(GroundScienceClusterCopy.PickPartLink(twice, Guid.Empty, both, 9,
                (p, c) => p == 1 ? 2.0 : 30.0, out _));
            var unknownOld = new List<GroundSciencePartLink>
            {
                new GroundSciencePartLink { OldVesselGuid = Guid.Empty, NewPid = 1 },
                new GroundSciencePartLink { OldVesselGuid = StationB, NewPid = 2 },
            };
            Assert.Null(GroundScienceClusterCopy.PickPartLink(unknownOld, Guid.Empty, both, 9,
                (p, c) => p == 1 ? 2.0 : 30.0, out _));
        }

        [Fact]
        public void QueuedStations_APartSpawnNamesTheStationsOfItsController()
        {
            SpawnOne(10, "ModuleGroundExpControl", 10, 910, StationA, Guid.NewGuid());
            SpawnOne(10, "ModuleGroundExpControl", 10, 920, StationB, Guid.NewGuid());
            Assert.Equal(2, GroundScienceClusterRestore.PendingCountForTesting);
            // A panel names controller 10 only: it queues the two known stations, nothing new.
            SpawnOne(12, "ModuleGroundSciencePart", 10, 912, PanelA, Guid.NewGuid());
            Assert.Equal(2, GroundScienceClusterRestore.PendingCountForTesting);

            // Before any controller spawn, a part queues its controller pid with an unknown vessel.
            GroundScienceClusterRestore.ResetForTesting();
            SpawnOne(11, "ModuleGroundExperiment", 10, 911, ExpA, Guid.NewGuid());
            Assert.Equal(1, GroundScienceClusterRestore.PendingCountForTesting);

            List<ClusterStationKey> expanded = GroundScienceClusterRestore.ExpandQueuedStations(
                new[] { new ClusterStationKey(10, Guid.Empty), new ClusterStationKey(10, StationA), new ClusterStationKey(7, Guid.Empty) },
                new List<ClusterStationKey> { new ClusterStationKey(10, StationA), new ClusterStationKey(10, StationB) });
            Assert.Equal(new List<ClusterStationKey>
            {
                new ClusterStationKey(7, Guid.Empty), new ClusterStationKey(10, StationA), new ClusterStationKey(10, StationB),
            }, expanded);
        }

        /// <summary>Two stations of one craft spawned from two recordings: each queued station
        /// finds its own recording's commit-time copy, never the other's (one baked pid).</summary>
        [Fact]
        public void ClusterRestore_RecordingCopiesKeptPerStation()
        {
            RestoredWorldCarry.ResetForTesting();
            try
            {
                var recA = new Recording { RecordingId = "a", GroundScienceClusterNode = Cluster(10, ClusterPart(11, ExpA.ToString(), 1.0, 1)) };
                var recB = new Recording { RecordingId = "b", GroundScienceClusterNode = Cluster(10, ClusterPart(11, ExpB.ToString(), 2.0, 1)) };
                Guid nA = Guid.NewGuid(), nB = Guid.NewGuid();
                GroundScienceClusterRestore.NoteSpawn(SnapshotVessel(nA.ToString("N"), GroundPart(910, "ModuleGroundExpControl", 10)),
                    new Dictionary<uint, uint> { { 10, 910 } }, StationA.ToString("N"), nA.ToString("N"), recA, 0f);
                GroundScienceClusterRestore.NoteSpawn(SnapshotVessel(nB.ToString("N"), GroundPart(920, "ModuleGroundExpControl", 10)),
                    new Dictionary<uint, uint> { { 10, 920 } }, StationB.ToString("N"), nB.ToString("N"), recB, 0f);
                var world = new HashSet<uint> { 910, 920 };
                Assert.Equal("recording", GroundScienceClusterRestore.ResolveQueuedCluster(
                    new ClusterStationKey(10, StationA), 5.0, world.Contains, null, out ConfigNode a, out ConfigNode ra));
                Assert.Same(recA.GroundScienceClusterNode, a);
                Assert.Equal("910", ra.GetValue("ControlModulePartId"));
                Assert.Equal("recording", GroundScienceClusterRestore.ResolveQueuedCluster(
                    new ClusterStationKey(10, StationB), 5.0, world.Contains, null, out ConfigNode b, out ConfigNode rb));
                Assert.Same(recB.GroundScienceClusterNode, b);
                Assert.Equal("920", rb.GetValue("ControlModulePartId"));
            }
            finally
            {
                RestoredWorldCarry.ResetForTesting();
            }
        }

        [Fact]
        public void PickSpawnSource_PrefersTheSpawnLinksLaunch_LogsNothingForOne()
        {
            var a = new Recording { RecordingId = "a", RecordedVesselGuid = Guid.NewGuid().ToString("N") };
            var b = new Recording { RecordingId = "b", RecordedVesselGuid = Guid.NewGuid().ToString("N") };
            Assert.Same(b, GroundScienceClusterCopy.PickSpawnSource(new[] { a, b }, b.RecordedVesselGuid, out bool collision));
            Assert.True(collision);
            Assert.Same(a, GroundScienceClusterCopy.PickSpawnSource(new[] { a, b }, null, out collision));
            Assert.True(collision);
            Assert.Same(a, GroundScienceClusterCopy.PickSpawnSource(new[] { a, b }, Guid.NewGuid().ToString("N"), out _));
            Assert.Same(b, GroundScienceClusterCopy.PickSpawnSource(new[] { b }, a.RecordedVesselGuid, out collision));
            Assert.False(collision);
            Assert.Null(GroundScienceClusterCopy.PickSpawnSource(new Recording[0], null, out collision));
            Assert.False(collision);
        }

        [Theory]
        [InlineData(null, 0f)]
        [InlineData(12.5, 12.5f)]
        [InlineData(-1.0, 0f)]
        [InlineData(double.NaN, 0f)]
        [InlineData(double.PositiveInfinity, 0f)]
        public void LinkedDistance_IsTheMeasuredDistance_ElseZero(double? measured, float expected)
        {
            Assert.Equal(expected, GroundScienceClusterRestore.LinkedDistance(measured));
        }

        // ------------------------------------------------------------------ cluster copy carries

        [Fact]
        public void SessionMerge_CarriesTheClusterCopy_AsACopy()
        {
            var src = new Recording
            {
                RecordingId = "gs1",
                TreeId = "T",
                ExplicitStartUT = 0,
                ExplicitEndUT = 100,
                StartBodyName = "Kerbin",
                TerminalStateValue = TerminalState.Landed,
            };
            src.SetRecordedVesselName("Station");
            src.Points.Add(new TrajectoryPoint { ut = 0, bodyName = "Kerbin" });
            src.Points.Add(new TrajectoryPoint { ut = 100, bodyName = "Kerbin" });
            ConfigNode cluster = Cluster(10);
            src.GroundScienceClusterNode = cluster;
            var tree = new RecordingTree { Id = "T", RootRecordingId = "gs1", ActiveRecordingId = "gs1" };
            tree.Recordings["gs1"] = src;

            Dictionary<string, Recording> merged = SessionMerger.MergeTree(tree);

            ConfigNode carried = merged["gs1"].GroundScienceClusterNode;
            Assert.NotNull(carried);
            Assert.NotSame(cluster, carried);
            Assert.Equal("10", carried.GetValue("ControlModulePartId"));
        }

        [Fact]
        public void ApplyPersistenceArtifactsFrom_CarriesTheClusterCopy_AsACopy()
        {
            ConfigNode cluster = Cluster(10);
            var source = new Recording { GroundScienceClusterNode = cluster };
            var target = new Recording();

            target.ApplyPersistenceArtifactsFrom(source);

            Assert.NotNull(target.GroundScienceClusterNode);
            Assert.NotSame(cluster, target.GroundScienceClusterNode);
            Assert.Equal("10", target.GroundScienceClusterNode.GetValue("ControlModulePartId"));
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
            int count = KerbalsModule.PromoteReachedCommittedHires(
                new[] { "Made Kerman" },
                name => (ProtoCrewMember.KerbalType?)null,
                name => true,
                name => true,
                name => null,
                name => { askedPreRewind = true; return true; });
            Assert.Equal(1, count);
            Assert.False(askedPreRewind);
            Assert.Contains(logLines, l => l.Contains("'Made Kerman' was made by the debug menu"));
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
            int reads = 0;
            Func<List<KerbalOccupancyAudit.VesselCrew>> reader = () =>
            {
                reads++;
                return new List<KerbalOccupancyAudit.VesselCrew> { Crew("A", "Jeb"), Crew("B", "Jeb") };
            };
            KerbalOccupancyAudit.TickAfterRestoredWorldLoad(1f, reader);
            KerbalOccupancyAudit.TickAfterRestoredWorldLoad(1f + KerbalOccupancyAudit.DelaySeconds - 0.5f, reader);
            Assert.True(KerbalOccupancyAudit.IsArmedForTesting);
            Assert.Equal(0, reads);
            KerbalOccupancyAudit.ResetForLoad();
            Assert.False(KerbalOccupancyAudit.IsArmedForTesting);
        }

        [Fact]
        public void OccupancyAudit_RunsOnceAfterTheDelay_WarnsForTheDoubledKerbal()
        {
            int reads = 0;
            Func<List<KerbalOccupancyAudit.VesselCrew>> reader = () =>
            {
                reads++;
                return new List<KerbalOccupancyAudit.VesselCrew> { Crew("A", "Jeb"), Crew("B", "Jeb") };
            };
            KerbalOccupancyAudit.Arm();
            KerbalOccupancyAudit.TickAfterRestoredWorldLoad(1f, reader);
            KerbalOccupancyAudit.TickAfterRestoredWorldLoad(1f + KerbalOccupancyAudit.DelaySeconds + 0.1f, reader);
            KerbalOccupancyAudit.TickAfterRestoredWorldLoad(1f + 2 * KerbalOccupancyAudit.DelaySeconds, reader);
            Assert.Equal(1, reads);
            Assert.False(KerbalOccupancyAudit.IsArmedForTesting);
            Assert.Contains(logLines, l => l.Contains("[WARN][RestoredWorld]")
                && l.Contains("Kerbal on several vessels after a restored-world load (restored world): 'Jeb' is crew of 2 vessels"));
        }

        // ------------------------------------------------------------------ contract guard

        [Fact]
        public void ContractGuard_SkipsOnlyTheVesselInstanceParsekRemoved()
        {
            object removedInstance = new object();
            Guid removed = Guid.NewGuid();
            var table = ParsekRemovalContractGuard.NewRemovalTable();
            table[removedInstance] = removed;
            Assert.True(ParsekRemovalContractGuard.ShouldSkipStockVesselLoss(removedInstance, removed, table));
            Assert.False(ParsekRemovalContractGuard.ShouldSkipStockVesselLoss(new object(), Guid.NewGuid(), table));
            Assert.False(ParsekRemovalContractGuard.ShouldSkipStockVesselLoss(removedInstance, Guid.NewGuid(), table));
            Assert.False(ParsekRemovalContractGuard.ShouldSkipStockVesselLoss(removedInstance, Guid.Empty, table));
            Assert.False(ParsekRemovalContractGuard.ShouldSkipStockVesselLoss(null, removed, table));
            Assert.False(ParsekRemovalContractGuard.ShouldSkipStockVesselLoss(removedInstance, removed, null));
        }

        [Fact]
        public void ContractGuard_RespawnWithTheSameGuid_ARealLossIsNotSkipped()
        {
            // A ghost-chain hold removes the vessel, then the chain tip respawns with
            // preserveIdentity: same launch guid, a new Vessel instance.
            Guid launchGuid = Guid.NewGuid();
            object heldInstance = new object();
            object respawnedInstance = new object();
            ParsekRemovalContractGuard.NoteRemoval(heldInstance, launchGuid, 42, "claimed-vessel removal");
            Assert.True(ParsekRemovalContractGuard.ShouldSkip(heldInstance, launchGuid, 42, "Station", "willDestroy"));
            Assert.True(ParsekRemovalContractGuard.ShouldSkip(heldInstance, launchGuid, 42, "Station", "destroy"));

            Assert.False(ParsekRemovalContractGuard.ShouldSkip(respawnedInstance, launchGuid, 42, "Station", "willDestroy"));
            Assert.False(ParsekRemovalContractGuard.ShouldSkip(respawnedInstance, launchGuid, 42, "Station", "destroy"));
            Assert.Equal(2, logLines.FindAll(l => l.Contains("[ContractGuard]")
                && l.Contains("Stock contract vessel-loss check skipped")).Count);
        }

        [Fact]
        public void ContractGuard_NoteThenSkip_LogsOneInfo_ClearedByTheNextLoad()
        {
            Guid removed = Guid.NewGuid();
            object instance = new object();
            Assert.False(ParsekRemovalContractGuard.ShouldSkip(instance, removed, 42, "Station", "test-trigger"));
            ParsekRemovalContractGuard.NoteRemoval(instance, removed, 42, "claimed-vessel removal");
            Assert.True(ParsekRemovalContractGuard.ShouldSkip(instance, removed, 42, "Station", "test-trigger"));
            Assert.Contains(logLines, l => l.Contains("[INFO][ContractGuard]")
                && l.Contains("Stock contract vessel-loss check skipped: trigger=test-trigger pid=42"));
            ParsekRemovalContractGuard.ResetForLoad();
            Assert.False(ParsekRemovalContractGuard.ShouldSkip(instance, removed, 42, "Station", "test-trigger"));
            Assert.Equal(0, ParsekRemovalContractGuard.NotedCountForTesting);
        }

        private sealed class EqualsEverything
        {
            public override bool Equals(object obj) => true;
            public override int GetHashCode() => 1;
        }

        [Fact]
        public void ContractGuard_ComparesInstancesByReference_NotByAnOverriddenEquals()
        {
            Guid launchGuid = Guid.NewGuid();
            var removedInstance = new EqualsEverything();
            var respawnedInstance = new EqualsEverything();
            Assert.True(removedInstance.Equals(respawnedInstance));
            var table = ParsekRemovalContractGuard.NewRemovalTable();
            table[removedInstance] = launchGuid;
            table[respawnedInstance] = launchGuid;
            Assert.Equal(2, table.Count);
            table.Remove(respawnedInstance);
            Assert.True(ParsekRemovalContractGuard.ShouldSkipStockVesselLoss(removedInstance, launchGuid, table));
            Assert.False(ParsekRemovalContractGuard.ShouldSkipStockVesselLoss(respawnedInstance, launchGuid, table));
        }

        [Fact]
        public void ContractGuard_FailedRemoval_ForgottenOnlyWhileTheVesselIsAlive()
        {
            Assert.True(ParsekRemovalContractGuard.ShouldForgetFailedRemoval(vesselReachedDeadState: false));
            Assert.False(ParsekRemovalContractGuard.ShouldForgetFailedRemoval(vesselReachedDeadState: true));

            Guid g = Guid.NewGuid();
            object alive = new object();
            object dead = new object();
            ParsekRemovalContractGuard.NoteRemoval(alive, g, 1, "test");
            ParsekRemovalContractGuard.NoteRemoval(dead, g, 2, "test");
            ParsekRemovalContractGuard.OnRemovalFailed(alive, false, 1, "test");
            ParsekRemovalContractGuard.OnRemovalFailed(dead, true, 2, "test");
            Assert.False(ParsekRemovalContractGuard.ShouldSkip(alive, g, 1, "A", "t"));
            Assert.True(ParsekRemovalContractGuard.ShouldSkip(dead, g, 2, "D", "t"));
            Assert.Contains(logLines, l => l.Contains("[ContractGuard]")
                && l.Contains("Parsek removal forgotten for stock contract checks (test): pid=1"));
        }

        /// <summary>Every live <c>Die()</c> a Parsek timeline removal issues (the claimed-vessel
        /// hold, which the disabled-slot strip goes through, and two Re-Fly strips) notes the vessel with the contract guard first and
        /// forgets it when <c>Die()</c> throws. Source gate: a new Die() in these files without
        /// the guard reds here.</summary>
        [Theory]
        [InlineData("Controllers/ClaimedVesselRemoval.cs", 1)]
        [InlineData("Rewind/PostLoadStripper.cs", 1)]
        [InlineData("Rewind/RewindInvoker.SlotStrip.cs", 0)] // removes through ClaimedVesselRemoval
        [InlineData("Rewind/RewindInvoker.InPlaceDebris.cs", 1)]
        public void ParsekRemovalDieSites_AreGuardedForStockContracts(string relPath, int expectedSites)
        {
            string root = System.IO.Path.GetFullPath(System.IO.Path.Combine(
                AppDomain.CurrentDomain.BaseDirectory, "..", "..", "..", "..", ".."));
            string[] lines = SourceScanText.StripCSharpComments(SourceTextCache.ReadAllText(System.IO.Path.Combine(root, "Source", "Parsek", relPath))).Split('\n');
            var code = new string[lines.Length];
            for (int i = 0; i < lines.Length; i++)
            {
                int c = lines[i].IndexOf("//", StringComparison.Ordinal);
                code[i] = c >= 0 ? lines[i].Substring(0, c) : lines[i];
            }
            int sites = 0;
            for (int i = 0; i < code.Length; i++)
            {
                if (!System.Text.RegularExpressions.Regex.IsMatch(code[i], @"\b\w+\.Die\(\);"))
                    continue;
                // The adapter's own body is the call StripVessel guards.
                if (i > 0 && code[i - 2 < 0 ? 0 : i - 2].Contains("public void Die()"))
                    continue;
                sites++;
                bool noted = false, forgotten = false;
                for (int k = Math.Max(0, i - 15); k < i; k++)
                    if (code[k].Contains("ParsekRemovalContractGuard.NoteRemoval(")) noted = true;
                for (int k = i + 1; k < Math.Min(code.Length, i + 25); k++)
                    if (code[k].Contains("ParsekRemovalContractGuard.OnRemovalFailed(")) forgotten = true;
                Assert.True(noted, relPath + ":" + (i + 1) + " Die() without ParsekRemovalContractGuard.NoteRemoval before it");
                Assert.True(forgotten, relPath + ":" + (i + 1) + " Die() without ParsekRemovalContractGuard.OnRemovalFailed in its catch");
            }
            Assert.Equal(expectedSites, sites);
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
