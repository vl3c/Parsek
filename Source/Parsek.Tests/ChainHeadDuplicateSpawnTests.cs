using System;
using System.Collections.Generic;
using System.IO;
using System.Reflection;
using System.Runtime.Serialization;
using UnityEngine;
using Xunit;

namespace Parsek.Tests
{
    /// <summary>
    /// Todo CHAIN-HEAD-DUPLICATE-SPAWN-AFTER-F9: an optimizer split moved the end snapshot to the
    /// chain's second half in memory, but the head kept its <c>_vessel.craft</c>; the next load
    /// handed it back, and a completion that first fired past the chain end (an F9 past it)
    /// spawned a second copy of the vessel from the head. Three layers, one cell group each:
    /// the spawn refusal (shared decision and the flight policy), the split's sidecar write
    /// (a real sidecar store over a temp save root), and the load repair of saves the bug
    /// already damaged.
    /// </summary>
    [Collection("Sequential")]
    public class ChainHeadDuplicateSpawnTests : IDisposable
    {
        private const string ChainId = "chain-mun6";
        private const string DupName = "Mun 6 - SPL Debris";
        private const uint SourcePid = 4100u;
        private const uint HeadSpawnPid = 5550u;
        private const uint TipSpawnPid = 7770u;

        private readonly List<string> logLines = new List<string>();
        private readonly string saveRoot;
        private readonly GameScenes originalScene;
        private readonly bool priorStoreSuppress;

        public ChainHeadDuplicateSpawnTests()
        {
            originalScene = HighLogic.LoadedScene;
            // Many classes leave the store's own log gate shut; these cells read its lines.
            priorStoreSuppress = RecordingStore.SuppressLogging;
            RecordingStore.SuppressLogging = false;
            ParsekLog.ResetTestOverrides();
            RecordingStore.ResetForTesting();
            GhostPlaybackLogic.ResetForTesting();
            ParsekScenario.SetInstanceForTesting(null);
            RecordingSidecarStore.SkipSidecarCurrencyCheckForTesting = false;
            GameStateRecorder.SuppressCrewEvents = false;
            ParsekLog.VerboseOverrideForTesting = true;
            ParsekLog.TestSinkForTesting = line => logLines.Add(line);
            saveRoot = Path.Combine(Path.GetTempPath(), "parsek-dup-head-" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(saveRoot);
            RecordingPaths.SaveRootOverrideForTesting = saveRoot;
        }

        public void Dispose()
        {
            HighLogic.LoadedScene = originalScene;
            RecordingPaths.SaveRootOverrideForTesting = null;
            RecordingSidecarStore.SkipSidecarCurrencyCheckForTesting = false;
            GameStateRecorder.SuppressCrewEvents = false;
            try
            {
                if (Directory.Exists(saveRoot))
                    Directory.Delete(saveRoot, true);
            }
            catch (IOException) { }
            catch (UnauthorizedAccessException) { }
            ParsekLog.ResetTestOverrides();
            RecordingStore.ResetForTesting();
            GhostPlaybackLogic.ResetForTesting();
            ParsekScenario.SetInstanceForTesting(null);
            RecordingStore.SuppressLogging = priorStoreSuppress;
            ParsekLog.SuppressLogging = true;
        }

        private static ConfigNode VesselNode(string name)
        {
            var node = new ConfigNode("VESSEL");
            node.AddValue("name", name);
            node.AddValue("sit", "ORBITING");
            node.AddValue("persistentId", SourcePid.ToString());
            return node;
        }

        private static Recording Segment(string id, int chainIndex, uint spawnedPid = 0)
        {
            return new Recording
            {
                RecordingId = id,
                VesselName = DupName,
                ChainId = ChainId,
                ChainIndex = chainIndex,
                ChainBranch = 0,
                VesselPersistentId = SourcePid,
                SpawnedVesselPersistentId = spawnedPid,
                VesselSpawned = spawnedPid != 0,
            };
        }

        // ---- (a) the spawn refusal ----

        [Fact]
        public void SharedDecision_NonTipSegmentWithAHandedBackSnapshot_Refuses()
        {
            // The bug's state: the head got its stale snapshot back from the sidecar, so every
            // state gate passes; only the chain-tip gate stands between it and a duplicate.
            var head = Segment("rec-head", 0);
            head.VesselSnapshot = VesselNode(DupName);
            head.TerminalStateValue = TerminalState.Orbiting;
            var tip = Segment("rec-tip", 1);
            tip.VesselSnapshot = VesselNode(DupName);
            tip.TerminalStateValue = TerminalState.Orbiting;
            RecordingStore.AddRecordingWithTreeForTesting(head);
            RecordingStore.AddRecordingWithTreeForTesting(tip);

            var headResult = GhostPlaybackLogic.ShouldSpawnAtRecordingEnd(head, isActiveChainMember: false);
            Assert.False(headResult.needsSpawn);
            Assert.Equal(GhostPlaybackLogic.IntermediateChainSegmentSpawnReason, headResult.reason);

            var tipResult = GhostPlaybackLogic.ShouldSpawnAtRecordingEnd(tip, isActiveChainMember: false);
            Assert.NotEqual(GhostPlaybackLogic.IntermediateChainSegmentSpawnReason, tipResult.reason);
        }

        [Theory]
        [InlineData(true, true, true)]
        [InlineData(true, false, false)]
        [InlineData(false, true, false)]
        public void ShouldRefuseMidChainCompletionSpawn_OnlyPastTheChainEnd(
            bool isMidChain, bool pastEnd, bool expected)
        {
            var evt = new PlaybackCompletedEvent
            {
                Flags = new TrajectoryPlaybackFlags { isMidChain = isMidChain, needsSpawn = true },
                PastEffectiveEnd = pastEnd,
            };
            Assert.Equal(expected, ParsekPlaybackPolicy.ShouldRefuseMidChainCompletionSpawn(evt));
        }

        private (ParsekPlaybackPolicy policy, GhostPlaybackEngine engine, int index, Func<int> attempts)
            MakeRealPolicy(Recording rec)
        {
            RecordingStore.AddRecordingWithTreeForTesting(rec);
            int index = -1;
            for (int k = 0; k < RecordingStore.CommittedRecordings.Count; k++)
                if (ReferenceEquals(RecordingStore.CommittedRecordings[k], rec)) index = k;
            Assert.True(index >= 0);

            var host = (ParsekFlight)FormatterServices.GetUninitializedObject(typeof(ParsekFlight));
            typeof(ParsekFlight).GetField("watchMode", BindingFlags.Instance | BindingFlags.NonPublic)
                .SetValue(host, new WatchModeController(host));
            var engine = new GhostPlaybackEngine(null) { DestroyGhostResourcesOverrideForTesting = s => { } };
            int spawnAttempts = 0;
            var policy = new ParsekPlaybackPolicy(engine, host)
            {
                IsWarpActiveOverrideForTesting = () => false,
                CurrentRealTimeOverrideForTesting = () => 30f,
                SpawnVesselOrChainTipOverrideForTesting = (r, i) => spawnAttempts++,
            };
            engine.ghostStates[index] = new GhostPlaybackState { vesselName = rec.VesselName };
            return (policy, engine, index, () => spawnAttempts);
        }

        [Fact]
        public void FlightPolicy_MidChainCompletionPastTheChainEnd_RefusesTheSpawnAndEndsTheGhost()
        {
            // The log of the bug: "PlaybackCompleted ... pastEffectiveEnd=True needsSpawn=True
            // isMidChain=True" followed by a vessel spawn. needsSpawn stays true here so the
            // policy's own guard is what is tested.
            var head = Segment("rec-head-policy", 0);
            var ctx = MakeRealPolicy(head);
            var flags = new TrajectoryPlaybackFlags
            {
                recordingId = head.RecordingId,
                needsSpawn = true,
                isMidChain = true,
                chainEndUT = 100.0,
            };

            ctx.engine.RunPastEndFrameTailForTesting(ctx.index, head, flags, 101.0, queueCompletion: true);

            Assert.Equal(0, ctx.attempts());
            Assert.False(ctx.policy.heldGhosts.ContainsKey(ctx.index));
            Assert.False(ctx.engine.HasGhost(ctx.index));
            Assert.Contains(logLines, l => l.Contains("[Policy]")
                && l.Contains("Spawn refused for #" + ctx.index)
                && l.Contains(GhostPlaybackLogic.IntermediateChainSegmentSpawnReason)
                && l.Contains("completion past the chain end"));
        }

        [Fact]
        public void FlightPolicy_MidChainCompletionBeforeTheChainEnd_KeepsTheHoldPathAndNoRefusalLine()
        {
            var head = Segment("rec-head-hold", 0);
            var ctx = MakeRealPolicy(head);
            var flags = new TrajectoryPlaybackFlags
            {
                recordingId = head.RecordingId,
                needsSpawn = true,
                isMidChain = true,
                chainEndUT = 200.0,
            };

            ctx.engine.RunPastEndFrameTailForTesting(ctx.index, head, flags, 101.0, queueCompletion: true);

            Assert.Equal(0, ctx.attempts());
            Assert.DoesNotContain(logLines, l => l.Contains("Spawn refused for #"));
        }

        // ---- (b) the split's sidecar write ----

        private static Recording SplittableHead(string id)
        {
            var rec = new Recording
            {
                RecordingId = id,
                RecordingFormatVersion = RecordingStore.CurrentRecordingFormatVersion,
                RecordingSchemaGeneration = RecordingStore.CurrentRecordingSchemaGeneration,
                VesselName = DupName,
                VesselPersistentId = SourcePid,
            };
            foreach (var p in new[] { (17000.0, 80000.0), (17029.0, 40000.0), (17030.0, 30000.0), (17060.0, 100.0) })
            {
                rec.Points.Add(new TrajectoryPoint
                {
                    ut = p.Item1,
                    altitude = p.Item2,
                    bodyName = "Kerbin",
                    rotation = new Quaternion(0, 0, 0, 1),
                    velocity = new Vector3(0, 100, 0),
                });
            }
            rec.TrackSections.Add(new TrackSection
            {
                environment = SegmentEnvironment.ExoBallistic,
                startUT = 17000, endUT = 17030, frames = new List<TrajectoryPoint>(),
            });
            rec.TrackSections.Add(new TrackSection
            {
                environment = SegmentEnvironment.Atmospheric,
                startUT = 17030, endUT = 17060, frames = new List<TrajectoryPoint>(),
            });
            rec.VesselSnapshot = VesselNode(DupName);
            return rec;
        }

        private static string VesselPath(string id)
        {
            return RecordingPaths.ResolveSaveScopedPath(RecordingPaths.BuildVesselSnapshotRelativePath(id));
        }

        private static Recording ColdLoad(Recording saved)
        {
            var sfs = new ConfigNode("RECORDING");
            RecordingTree.SaveRecordingInto(sfs, saved);
            var rec = new Recording();
            RecordingTree.LoadRecordingFrom(sfs, rec);
            Assert.True(RecordingSidecarStore.LoadRecordingFiles(rec),
                "cold load failed: " + (rec.SidecarLoadFailureReason ?? "<none>"));
            return rec;
        }

        [Fact]
        public void Split_ThenSidecarSaveAndColdLoad_HeadNoLongerGetsTheSnapshotBack()
        {
            Recording head = SplittableHead("dupheadsplit0");
            // Committed before the split: the head's file exists, as in every save of the bug.
            Assert.True(RecordingSidecarStore.SaveRecordingFiles(head, incrementEpoch: true));
            Assert.True(File.Exists(VesselPath(head.RecordingId)));

            Recording tip = RecordingOptimizer.SplitAtSection(head, 1);
            tip.RecordingId = "duptipsplit0";
            tip.RecordingFormatVersion = head.RecordingFormatVersion;
            tip.RecordingSchemaGeneration = head.RecordingSchemaGeneration;
            Assert.Null(head.VesselSnapshot);
            Assert.True(head.VesselSnapshotGivenAway);
            Assert.NotNull(head.GhostVisualSnapshot);

            Assert.True(RecordingSidecarStore.SaveRecordingFiles(head, incrementEpoch: true));
            Assert.True(RecordingSidecarStore.SaveRecordingFiles(tip, incrementEpoch: true));

            Assert.False(File.Exists(VesselPath(head.RecordingId)));
            Assert.True(File.Exists(VesselPath(tip.RecordingId)));
            Assert.Null(head.VesselSnapshotHash);
            Assert.False(head.VesselSnapshotGivenAway);
            Assert.Contains(logLines, l => l.Contains("given-away vessel snapshot dropped")
                && l.Contains("deletedFile=True"));

            Recording reloadedHead = ColdLoad(head);
            Assert.Null(reloadedHead.VesselSnapshot);
            Assert.NotNull(reloadedHead.GhostVisualSnapshot);
            Assert.False(RecordingSidecarStore.TryHydrateVesselSnapshotFromSidecar(reloadedHead));
            Assert.Null(reloadedHead.VesselSnapshot);

            Recording reloadedTip = ColdLoad(tip);
            Assert.NotNull(reloadedTip.VesselSnapshot);
        }

        [Fact]
        public void EvictedSnapshot_NotGivenAway_KeepsTheFile()
        {
            // The lazy-hydration contract: a null in-memory snapshot alone never deletes the file.
            Recording rec = SplittableHead("dupevicted0");
            Assert.True(RecordingSidecarStore.SaveRecordingFiles(rec, incrementEpoch: true));
            rec.VesselSnapshot = null;
            Assert.True(RecordingSidecarStore.SaveRecordingFiles(rec, incrementEpoch: true));

            Assert.True(File.Exists(VesselPath(rec.RecordingId)));
            Assert.NotNull(rec.VesselSnapshotHash);
            Assert.True(RecordingSidecarStore.TryHydrateVesselSnapshotFromSidecar(rec));
            Assert.NotNull(rec.VesselSnapshot);
        }

        [Fact]
        public void GivenAwaySnapshot_IsNeverHydratedFromTheStaleFile()
        {
            Recording rec = SplittableHead("dupnohydrate0");
            Assert.True(RecordingSidecarStore.SaveRecordingFiles(rec, incrementEpoch: true));
            rec.VesselSnapshot = null;
            rec.VesselSnapshotGivenAway = true;

            Assert.False(RecordingSidecarStore.TryHydrateVesselSnapshotFromSidecar(rec));
            Assert.Null(rec.VesselSnapshot);
        }

        [Fact]
        public void MergeBackIntoTheHead_TakesTheTipsSnapshotAndClearsTheMark()
        {
            Recording head = SplittableHead("dupmerge0");
            Recording tip = RecordingOptimizer.SplitAtSection(head, 1);
            Assert.True(head.VesselSnapshotGivenAway);

            RecordingOptimizer.MergeInto(head, tip);

            Assert.NotNull(head.VesselSnapshot);
            Assert.False(head.VesselSnapshotGivenAway);
        }

        // ---- (c) the load repair ----

        private static ProtoCrewMember Kerbal(string name)
        {
            var pcm = (ProtoCrewMember)FormatterServices.GetUninitializedObject(typeof(ProtoCrewMember));
            typeof(ProtoCrewMember).GetField("_name", BindingFlags.Instance | BindingFlags.NonPublic)
                .SetValue(pcm, name);
            typeof(ProtoCrewMember).GetField("_rosterStatus", BindingFlags.Instance | BindingFlags.NonPublic)
                .SetValue(pcm, ProtoCrewMember.RosterStatus.Assigned);
            return pcm;
        }

        private static ProtoVessel World(uint pid, string name, params ProtoCrewMember[] crew)
        {
            var pps = (ProtoPartSnapshot)FormatterServices.GetUninitializedObject(typeof(ProtoPartSnapshot));
            pps.protoModuleCrew = new List<ProtoCrewMember>(crew);
            pps.protoCrewNames = new List<string>();
            foreach (ProtoCrewMember pcm in crew)
                pps.protoCrewNames.Add(pcm.name);
            var pv = (ProtoVessel)FormatterServices.GetUninitializedObject(typeof(ProtoVessel));
            pv.protoPartSnapshots = new List<ProtoPartSnapshot> { pps };
            typeof(ProtoVessel).GetField("crew", BindingFlags.Instance | BindingFlags.NonPublic)
                .SetValue(pv, new List<ProtoCrewMember>(crew));
            pv.persistentId = pid;
            pv.vesselID = Guid.NewGuid();
            pv.vesselName = name;
            return pv;
        }

        private static List<Recording> Chain(out Recording head, out Recording tip)
        {
            head = Segment("rec-repair-head", 0, HeadSpawnPid);
            tip = Segment("rec-repair-tip", 1, TipSpawnPid);
            return new List<Recording> { head, tip };
        }

        [Fact]
        public void Repair_OutsideFlight_RemovesExactlyTheHeadsDuplicate()
        {
            List<Recording> committed = Chain(out Recording head, out Recording tip);
            ProtoVessel dup = World(HeadSpawnPid, DupName);
            ProtoVessel tipVessel = World(TipSpawnPid, DupName);
            ProtoVessel other = World(9000u, "Kerbal X");
            var world = new List<ProtoVessel> { other, dup, tipVessel };

            var summary = ParsekScenario.RunChainHeadDuplicateRepair(committed, world, activeVesselIdx: 0,
                worldEditAllowed: true, scene: "SPACECENTER");

            Assert.Equal(1, summary.DuplicatesRemoved);
            Assert.DoesNotContain(dup, world);
            Assert.Contains(tipVessel, world);
            Assert.Contains(other, world);
            Assert.Equal(0u, head.SpawnedVesselPersistentId);
            Assert.False(head.VesselSpawned);
            Assert.Equal(TipSpawnPid, tip.SpawnedVesselPersistentId);
            Assert.True(tip.VesselSpawned);
            Assert.Contains(logLines, l => l.Contains("[ChainHeadRepair]") && l.Contains("Duplicate removed")
                && l.Contains("spawnedPid=" + HeadSpawnPid));
            Assert.Contains(logLines, l => l.Contains("[ChainHeadRepair]") && l.Contains("duplicatesRemoved=1"));
        }

        [Fact]
        public void Repair_TipMarkedSpawnedAtPidZero_KeepsTheHeadsOnlyRealVessel()
        {
            // The shape the older head-stamp bug left: the head holds the flight's only real
            // vessel, the tip is marked spawned with no pid. Not a proven duplicate.
            Recording head = Segment("rec-repair-head", 0, HeadSpawnPid);
            Recording tip = Segment("rec-repair-tip", 1, 0);
            tip.VesselSpawned = true;
            var committed = new List<Recording> { head, tip };
            ProtoVessel only = World(HeadSpawnPid, DupName);
            var world = new List<ProtoVessel> { World(9000u, "Kerbal X"), only };

            var summary = ParsekScenario.RunChainHeadDuplicateRepair(committed, world, activeVesselIdx: 0,
                worldEditAllowed: true, scene: "SPACECENTER");

            Assert.Equal(0, summary.DuplicatesRemoved);
            Assert.Contains(only, world);
            Assert.Equal(HeadSpawnPid, head.SpawnedVesselPersistentId);
            Assert.Contains(logLines, l => l.Contains("[ChainHeadRepair]") && l.Contains("Duplicate kept")
                && l.Contains("reason=SkipNoLaterSegmentVessel"));
        }

        [Fact]
        public void Repair_TipVesselNotInTheWorld_KeepsTheHeadsVessel()
        {
            List<Recording> committed = Chain(out Recording head, out _);
            ProtoVessel dup = World(HeadSpawnPid, DupName);
            var world = new List<ProtoVessel> { World(9000u, "Kerbal X"), dup };

            var summary = ParsekScenario.RunChainHeadDuplicateRepair(committed, world, activeVesselIdx: 0,
                worldEditAllowed: true, scene: "SPACECENTER");

            Assert.Equal(0, summary.DuplicatesRemoved);
            Assert.Contains(dup, world);
            Assert.Equal(HeadSpawnPid, head.SpawnedVesselPersistentId);
        }

        [Fact]
        public void Repair_FlightLoad_LeavesTheWorldAndTheBookkeepingAlone()
        {
            List<Recording> committed = Chain(out Recording head, out _);
            ProtoVessel dup = World(HeadSpawnPid, DupName);
            var world = new List<ProtoVessel> { World(TipSpawnPid, DupName), dup };

            var summary = ParsekScenario.RunChainHeadDuplicateRepair(committed, world, activeVesselIdx: 0,
                worldEditAllowed: false, scene: "FLIGHT");

            Assert.Equal(0, summary.DuplicatesRemoved);
            Assert.Equal(1, summary.DuplicatesKept);
            Assert.Contains(dup, world);
            Assert.Equal(HeadSpawnPid, head.SpawnedVesselPersistentId);
            Assert.Contains(logLines, l => l.Contains("Duplicate kept for now"));
        }

        [Fact]
        public void Repair_ActiveVessel_IsNeverRemoved()
        {
            List<Recording> committed = Chain(out Recording head, out _);
            ProtoVessel dup = World(HeadSpawnPid, DupName);
            var world = new List<ProtoVessel> { World(TipSpawnPid, DupName), dup };

            ParsekScenario.RunChainHeadDuplicateRepair(committed, world, activeVesselIdx: 1,
                worldEditAllowed: true, scene: "SPACECENTER");

            Assert.Contains(dup, world);
            Assert.Equal(HeadSpawnPid, head.SpawnedVesselPersistentId);
            Assert.Contains(logLines, l => l.Contains("[INFO]") && l.Contains("Duplicate kept")
                && l.Contains("reason=SkipActiveVessel"));
        }

        [Fact]
        public void Repair_CrewedDuplicate_CrewSetAvailableNotKilled()
        {
            List<Recording> committed = Chain(out Recording head, out _);
            ProtoCrewMember bill = Kerbal("Bill Kerman");
            ProtoVessel dup = World(HeadSpawnPid, DupName, bill);
            var world = new List<ProtoVessel> { World(TipSpawnPid, DupName), dup };

            var summary = ParsekScenario.RunChainHeadDuplicateRepair(committed, world, activeVesselIdx: 0,
                worldEditAllowed: true, scene: "TRACKSTATION");

            Assert.Equal(1, summary.DuplicatesRemoved);
            Assert.Equal(1, summary.CrewReleased);
            Assert.DoesNotContain(dup, world);
            Assert.Equal(ProtoCrewMember.RosterStatus.Available, bill.rosterStatus);
            Assert.Empty(dup.GetVesselCrew());
            Assert.False(GameStateRecorder.SuppressCrewEvents);
        }

        [Fact]
        public void Repair_KerbalAlsoAboardTheTipsVessel_KeepsTheDuplicate()
        {
            List<Recording> committed = Chain(out Recording head, out _);
            ProtoCrewMember bill = Kerbal("Bill Kerman");
            ProtoVessel dup = World(HeadSpawnPid, DupName, bill);
            var world = new List<ProtoVessel> { World(TipSpawnPid, DupName, bill), dup };

            ParsekScenario.RunChainHeadDuplicateRepair(committed, world, activeVesselIdx: 0,
                worldEditAllowed: true, scene: "SPACECENTER");

            Assert.Contains(dup, world);
            Assert.Equal(ProtoCrewMember.RosterStatus.Assigned, bill.rosterStatus);
            Assert.Contains(logLines, l => l.Contains("reason=SkipCrewAboardElsewhere"));
        }

        [Fact]
        public void Repair_ThePidTheTipOwns_IsNeverRemoved()
        {
            List<Recording> committed = Chain(out Recording head, out Recording tip);
            tip.SpawnedVesselPersistentId = HeadSpawnPid;
            ProtoVessel shared = World(HeadSpawnPid, DupName);
            var world = new List<ProtoVessel> { shared };

            ParsekScenario.RunChainHeadDuplicateRepair(committed, world, activeVesselIdx: -1,
                worldEditAllowed: true, scene: "SPACECENTER");

            Assert.Contains(shared, world);
            Assert.Contains(logLines, l => l.Contains("reason=SkipClaimedElsewhere"));
        }

        [Fact]
        public void Repair_AdoptedSourceOrOtherName_IsKept()
        {
            List<Recording> committed = Chain(out Recording head, out _);
            head.SpawnedVesselPersistentId = SourcePid;
            ProtoVessel source = World(SourcePid, DupName);
            var world = new List<ProtoVessel> { source };
            ParsekScenario.RunChainHeadDuplicateRepair(committed, world, -1, true, "SPACECENTER");
            Assert.Contains(source, world);
            Assert.Contains(logLines, l => l.Contains("reason=SkipAdoptedSource"));

            head.SpawnedVesselPersistentId = HeadSpawnPid;
            ProtoVessel renamed = World(HeadSpawnPid, "Something Else");
            world.Add(renamed);
            ParsekScenario.RunChainHeadDuplicateRepair(committed, world, -1, true, "SPACECENTER");
            Assert.Contains(renamed, world);
            Assert.Contains(logLines, l => l.Contains("reason=SkipNameMismatch"));
        }

        [Fact]
        public void Repair_NoVesselInTheWorld_ClearsTheBookkeepingOnly()
        {
            List<Recording> committed = Chain(out Recording head, out Recording tip);
            var world = new List<ProtoVessel> { World(TipSpawnPid, DupName) };

            var summary = ParsekScenario.RunChainHeadDuplicateRepair(committed, world, 0, true, "SPACECENTER");

            Assert.Equal(1, summary.BookkeepingCleared);
            Assert.Single(world);
            Assert.Equal(0u, head.SpawnedVesselPersistentId);
            Assert.Equal(TipSpawnPid, tip.SpawnedVesselPersistentId);
        }

        [Fact]
        public void Repair_TipAndSingleRecordings_AreNeverTouched()
        {
            var tip = Segment("rec-only-tip", 1, TipSpawnPid);
            var lone = new Recording { RecordingId = "rec-lone", VesselName = DupName, SpawnedVesselPersistentId = HeadSpawnPid };
            var world = new List<ProtoVessel> { World(TipSpawnPid, DupName), World(HeadSpawnPid, DupName) };

            var summary = ParsekScenario.RunChainHeadDuplicateRepair(new List<Recording> { tip, lone }, world, -1, true, "SPACECENTER");

            Assert.Equal(2, world.Count);
            Assert.Equal(0, summary.DuplicatesRemoved);
            Assert.Equal(0, summary.BookkeepingCleared);
        }

        [Fact]
        public void Repair_StaleHeadSnapshot_DroppedOnlyWhenTheTipHoldsTheSameNode()
        {
            List<Recording> committed = Chain(out Recording head, out Recording tip);
            head.SpawnedVesselPersistentId = 0;
            tip.VesselSnapshot = VesselNode(DupName);
            head.VesselSnapshot = VesselNode(DupName);
            head.GhostVisualSnapshot = VesselNode(DupName);

            var summary = ParsekScenario.RunChainHeadDuplicateRepair(committed, null, -1, true, "SPACECENTER");

            Assert.Equal(1, summary.StaleSnapshotsDropped);
            Assert.Null(head.VesselSnapshot);
            Assert.True(head.VesselSnapshotGivenAway);
            Assert.True(head.FilesDirty);
            Assert.NotNull(tip.VesselSnapshot);

            // A different node (the head's own end) is kept.
            List<Recording> other = Chain(out Recording head2, out Recording tip2);
            head2.SpawnedVesselPersistentId = 0;
            tip2.VesselSnapshot = VesselNode(DupName);
            head2.VesselSnapshot = VesselNode("Mun 6");
            head2.GhostVisualSnapshot = VesselNode("Mun 6");
            var kept = ParsekScenario.RunChainHeadDuplicateRepair(other, null, -1, true, "SPACECENTER");
            Assert.Equal(1, kept.StaleSnapshotsKept);
            Assert.NotNull(head2.VesselSnapshot);
            Assert.False(head2.VesselSnapshotGivenAway);
        }
    }
}
