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
    /// EVA recording and could spawn him alive.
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
    }
}
