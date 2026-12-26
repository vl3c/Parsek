using System;
using System.Collections.Generic;
using System.IO;
using Xunit;

namespace Parsek.Tests
{
    /// <summary>
    /// Todo GAP-DUP-EVA-SPAWN-PATHS (owner ruling 8): the kerbal of an EVA recording who died
    /// while Parsek was uninstalled stays dead on every EVA spawn path, not only the end of
    /// the recording: a chain tip and the Space Center spawn used to skip the check for an
    /// EVA recording and could spawn him alive. Also todo CREWLESS-EVA-SPAWN: an EVA whose
    /// kerbal the crew passes took out (dead, or aboard another live vessel) is not loaded empty.
    /// </summary>
    [Collection("Sequential")]
    public class GapDeadEvaSpawnPathTests : IDisposable
    {
        private readonly List<string> logLines = new List<string>();

        public GapDeadEvaSpawnPathTests()
        {
            ParsekLog.ResetTestOverrides();
            ParsekLog.TestSinkForTesting = line => logLines.Add(line);
            ParsekLog.VerboseOverrideForTesting = true;
            Ledger.ResetForTesting();
            SpawnWarpOutcomeWatch.ResetForTesting();
            var gap = new GapTakeoverRecord("gap_eva", 5000.0, 1000.0);
            gap.AddDeadInGap("Bill Kerman");
            Ledger.AddGapTakeover(gap);
        }

        public void Dispose()
        {
            SpawnWarpOutcomeWatch.ResetForTesting();
            Ledger.ResetForTesting();
            ParsekLog.ResetTestOverrides();
            ParsekLog.SuppressLogging = true;
        }

        private static Recording Eva(string id, string kerbal) => new Recording
        {
            RecordingId = id, VesselName = kerbal, EvaCrewName = kerbal, VesselSnapshot = new ConfigNode("VESSEL"),
        };

        // catches: a chain tip of the gap-dead kerbal's EVA spawning him alive (the tip guard
        // returned early for every EVA tip).
        [Fact]
        public void ChainTip_EvaOfAGapDeadKerbal_IsAbandoned_WithItsReason()
        {
            Recording tip = Eva("tip-eva", "Bill Kerman");
            Assert.True(VesselSpawner.TryAbandonChainTipForDeadCrew(tip, tip.VesselSnapshot, "chain tip 'x'"));
            Assert.True(tip.VesselSpawned);
            Assert.True(tip.SpawnAbandoned);
            Assert.Equal(SpawnWarpOutcomeWatch.ReasonNoLivingCrew, SpawnWarpOutcomeWatch.GetAbandonNote("tip-eva"));
            Assert.Contains(logLines, l => l.Contains("[Spawner]")
                && l.Contains("Spawn refused (chain tip 'x'): Bill Kerman"));

            // A null snapshot does not let the dead kerbal through either.
            Recording noSnapshot = Eva("tip-eva-2", "Bill Kerman");
            Assert.True(VesselSpawner.TryAbandonChainTipForDeadCrew(noSnapshot, null, null));
        }

        // catches: the refusal widened to a living EVA kerbal, or to a non-EVA recording.
        [Fact]
        public void LivingEvaKerbal_OrNonEvaRecording_SpawnsAsBefore()
        {
            Recording live = Eva("tip-live", "Jebediah Kerman");
            Assert.False(VesselSpawner.TryAbandonChainTipForDeadCrew(live, live.VesselSnapshot, "ctx"));
            Assert.False(live.SpawnAbandoned);
            Assert.False(VesselSpawner.TryAbandonEvaSpawnForGapDeadKerbal(live, "ctx"));

            var pod = new Recording { RecordingId = "pod", VesselName = "Pod" };
            Assert.False(VesselSpawner.TryAbandonEvaSpawnForGapDeadKerbal(pod, "ctx"));
            Assert.False(VesselSpawner.TryAbandonEvaSpawnForGapDeadKerbal(null, "ctx"));
            Assert.False(pod.SpawnAbandoned);
        }

        // catches: the end-of-recording EVA refusal lost in the move to the shared helper.
        [Fact]
        public void EndOfRecording_EvaOfAGapDeadKerbal_IsStillAbandoned()
        {
            Recording eva = Eva("eor-eva", "Bill Kerman");
            Assert.True(VesselSpawner.TryAbandonEndOfRecordingSpawnForDeadCrew(eva, 4));
            Assert.True(eva.SpawnAbandoned);
            Assert.Contains(logLines, l => l.Contains("Spawn refused (eva #4): Bill Kerman"));
        }

        // catches: the Space Center spawn of an EVA recording skipping the gap-death refusal
        // (its crew check runs for non-EVA recordings only).
        [Fact]
        public void Wiring_SpaceCenterSpawn_RefusesAGapDeadEvaKerbalBeforeSpawning()
        {
            string path = Path.GetFullPath(Path.Combine(AppDomain.CurrentDomain.BaseDirectory,
                "..", "..", "..", "..", "..", "Source", "Parsek", "Controllers", "ParsekKSC.cs"));
            string source = SourceScanText.StripCSharpComments(SourceTextCache.ReadAllText(path)).Replace("\r", "");
            int start = source.IndexOf("private static void SpawnAtKscEnd(", StringComparison.Ordinal);
            Assert.True(start >= 0, "SpawnAtKscEnd not found");
            int guard = source.IndexOf(
                "if (isEva && VesselSpawner.TryAbandonEvaSpawnForGapDeadKerbal(rec, ", start, StringComparison.Ordinal);
            int spawnAtPosition = source.IndexOf("VesselSpawner.SpawnAtPosition(", start, StringComparison.Ordinal);
            int respawn = source.IndexOf("VesselSpawner.RespawnVessel(", start, StringComparison.Ordinal);
            Assert.True(guard > start, "SpawnAtKscEnd does not run the gap-dead EVA refusal");
            Assert.True(spawnAtPosition > guard && respawn > guard,
                "the gap-dead EVA refusal must run before either spawn call");
        }

        private static ConfigNode Snapshot(params string[][] partsWithCrew)
        {
            var node = new ConfigNode("VESSEL");
            foreach (string[] entry in partsWithCrew)
            {
                ConfigNode part = node.AddNode("PART");
                part.AddValue("name", entry[0]);
                for (int i = 1; i < entry.Length; i++)
                    part.AddValue("crew", entry[i]);
            }
            return node;
        }

        [Theory]
        [InlineData("kerbalEVA")]
        [InlineData("kerbalEVAfemale")]
        [InlineData("kerbalEVASlimSuitFemale")]
        public void CrewlessEvaSnapshot_IsAnEvaVesselWithNoKerbal(string partName)
        {
            Assert.True(VesselSnapshotOps.IsCrewlessEvaSnapshot(Snapshot(new[] { partName })));
            Assert.False(VesselSnapshotOps.IsCrewlessEvaSnapshot(Snapshot(new[] { partName, "Bob Kerman" })));
        }

        // Mirror: a probe, an empty pod, and a ship with an (empty) kerbal in an external seat load.
        [Fact]
        public void CrewlessEvaSnapshot_NeverMatchesAShipOrAnEmptyNode()
        {
            Assert.False(VesselSnapshotOps.IsCrewlessEvaSnapshot(null));
            Assert.False(VesselSnapshotOps.IsCrewlessEvaSnapshot(new ConfigNode("VESSEL")));
            Assert.False(VesselSnapshotOps.IsCrewlessEvaSnapshot(Snapshot(new[] { "mk1pod.v2" })));
            Assert.False(VesselSnapshotOps.IsCrewlessEvaSnapshot(
                Snapshot(new[] { "roverBody.v2" }, new[] { "kerbalEVA" })));
        }

        // catches: the kerbal already aboard another ship removed from his EVA and the empty EVA
        // loaded anyway.
        [Fact]
        public void EvaKerbalAboardAnotherVessel_TheEmptyEvaIsRefusedAndSettled()
        {
            Recording eva = Eva("eva-dup", "Bob Kerman");
            ConfigNode node = Snapshot(new[] { "kerbalEVA", "Bob Kerman" });
            Assert.False(VesselSpawner.TryRefuseCrewlessEvaSpawn(node, eva, "SpawnAtPosition"));
            Assert.False(eva.SpawnAbandoned);

            Assert.Equal(1, VesselSpawner.RemoveDuplicateCrewFromSnapshotCore(node,
                new Dictionary<string, string> { ["Bob Kerman"] = "\"Station\" (pid=5)" }));

            Assert.True(VesselSpawner.TryRefuseCrewlessEvaSpawn(node, eva, "SpawnAtPosition"));
            Assert.True(eva.VesselSpawned);
            Assert.True(eva.SpawnAbandoned);
            Assert.Equal(SpawnWarpOutcomeWatch.ReasonEvaKerbalUnavailable,
                SpawnWarpOutcomeWatch.GetAbandonNote("eva-dup"));
            Assert.Contains(logLines, l => l.Contains("[Spawner]")
                && l.Contains("Spawn ABANDONED (SpawnAtPosition) for EVA rec=eva-dup")
                && l.Contains("no kerbal left in the snapshot"));

            // A vessel that is no recording's (a rescue pod release, the unrecorded world copy).
            Assert.True(VesselSpawner.TryRefuseCrewlessEvaSpawn(node, null, "RespawnVessel"));
        }

        // catches: a materializer that loads the vessel without asking, or asks before the last
        // crew pass can empty it.
        [Theory]
        [InlineData("VesselSpawner.cs", "public static uint SpawnAtPosition(")]
        [InlineData("VesselSpawner.Respawn.cs", "public static uint RespawnVessel(")]
        public void Wiring_BothMaterializers_RefuseACrewlessEvaAfterTheLastCrewPass(string file, string signature)
        {
            string source = SourceScanText.StripCSharpComments(ControllerSource(file));
            int start = source.IndexOf(signature, StringComparison.Ordinal);
            Assert.True(start >= 0, signature + " not found");
            int crewPass = source.IndexOf("RemoveDuplicateCrewFromSnapshot(spawnNode);", start, StringComparison.Ordinal);
            int refusal = source.IndexOf("if (TryRefuseCrewlessEvaSpawn(spawnNode, nameSource, ", start, StringComparison.Ordinal);
            int load = source.IndexOf("new ProtoVessel(", start, StringComparison.Ordinal);
            Assert.True(crewPass > start && refusal > crewPass && load > refusal,
                $"{file}: crew pass={crewPass} refusal={refusal} load={load}");
        }

        // Lane EVA-21's shape, through the crew passes of the Space Center spawn in their order:
        // the recording started with the kerbal already outside (no EvaCrewName), he is reserved,
        // and his stand-in is flying another ship.
        // catches: the kerbal's one seat emptied because of where his stand-in is.
        [Fact]
        public void RecordingStartedOnEva_StandInAway_TheKerbalHimselfReachesTheLoad()
        {
            Recording eva = Eva("eva-21", null);
            eva.VesselName = "Jebediah Kerman";
            Assert.True(string.IsNullOrEmpty(eva.EvaCrewName));
            ConfigNode node = Snapshot(new[] { "kerbalEVA", "Jebediah Kerman" });

            ParsekKSC.SeatRecordedCrew(node, eva, 9);
            Assert.Equal(0, VesselSpawner.RemoveDuplicateCrewFromSnapshotCore(node,
                new Dictionary<string, string> { ["Mitcal Kerman"] = "\"Kerbal X\" (pid=7)" }));

            Assert.False(VesselSpawner.TryRefuseCrewlessEvaSpawn(node, eva, "RespawnVessel"));
            Assert.False(eva.SpawnAbandoned);
            Assert.Equal("Jebediah Kerman", Assert.Single(CrewReservationManager.ExtractCrewFromSnapshot(node)));
            // The line lane EVA-21 requires.
            Assert.Contains(logLines, l => l.Contains(
                "Crew seats for #9 \"Jebediah Kerman\": the crew who flew it: Jebediah Kerman (standIns=0)"));
        }

        // Mirror: the EVA was the stand-in's, and he is flying another ship when it ends. The owner
        // is not brought back in his place (his own flight may still be ahead): the EVA is refused.
        [Fact]
        public void StandInsOwnEva_WhileHeIsAway_IsRefused_NotGivenToTheOwner()
        {
            Recording eva = Eva("eva-standin", null);
            eva.VesselName = "Mitcal Kerman";
            ConfigNode node = Snapshot(new[] { "kerbalEVA", "Mitcal Kerman" });
            KerbalsModule.ReverseMapCrewNamesInSnapshot(node,
                new Dictionary<string, string> { ["Jebediah Kerman"] = "Mitcal Kerman" }, "test");

            ParsekKSC.SeatRecordedCrew(node, eva, 9);
            Assert.Equal(1, VesselSpawner.RemoveDuplicateCrewFromSnapshotCore(node,
                new Dictionary<string, string> { ["Mitcal Kerman"] = "\"Kerbal X\" (pid=7)" }));

            Assert.True(VesselSpawner.TryRefuseCrewlessEvaSpawn(node, eva, "RespawnVessel"));
            Assert.True(eva.SpawnAbandoned);
        }

        private static string ControllerSource(string file)
        {
            return SourceTextCache.ReadAllText(Path.GetFullPath(Path.Combine(AppDomain.CurrentDomain.BaseDirectory,
                "..", "..", "..", "..", "..", "Source", "Parsek", "Controllers", file))).Replace("\r", "");
        }
    }
}
