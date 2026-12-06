using System.Collections.Generic;
using Xunit;

namespace Parsek.Tests
{
    /// <summary>
    /// Screen messages leave debris out (V, 2026-12-04, DEBRIS-APPEAR-NO-TOAST): the
    /// end-of-recording spawn's "has appeared!" is silent for debris, and the merge message's
    /// vessel count does not count it.
    /// </summary>
    [Collection("Sequential")]
    public class DebrisScreenMessageTests : System.IDisposable
    {
        private readonly List<string> logLines = new List<string>();
        private readonly List<string> screenMessages = new List<string>();

        public DebrisScreenMessageTests()
        {
            ParsekLog.TestSinkForTesting = line => logLines.Add(line);
            ParsekLog.VerboseOverrideForTesting = true;
            ParsekLog.ScreenMessageSinkForTesting = (msg, _) => screenMessages.Add(msg);
        }

        public void Dispose()
        {
            ParsekLog.ResetTestOverrides();
        }

        [Fact]
        public void FormatEndOfRecordingSpawnMessage_Vessel_NamesIt()
        {
            var rec = new Recording { VesselName = "Kerbal X" };

            Assert.Equal("Vessel 'Kerbal X' has appeared!",
                VesselSpawner.FormatEndOfRecordingSpawnMessage(rec));
        }

        [Fact]
        public void FormatEndOfRecordingSpawnMessage_DebrisOrNull_IsSilent()
        {
            var debris = new Recording { VesselName = "Kerbal X Debris", IsDebris = true };

            Assert.Null(VesselSpawner.FormatEndOfRecordingSpawnMessage(debris));
            Assert.Null(VesselSpawner.FormatEndOfRecordingSpawnMessage(null));
        }

        [Fact]
        public void AnnounceEndOfRecordingSpawn_Vessel_PostsTheMessage()
        {
            var rec = new Recording { VesselName = "Kerbal X" };

            VesselSpawner.AnnounceEndOfRecordingSpawn(rec, 3);

            Assert.Equal(new[] { "Vessel 'Kerbal X' has appeared!" }, screenMessages);
            Assert.DoesNotContain(logLines, l => l.Contains("screen message skipped"));
        }

        [Fact]
        public void AnnounceEndOfRecordingSpawn_Debris_PostsNothingAndLogs()
        {
            var rec = new Recording
            {
                VesselName = "Kerbal X Debris",
                IsDebris = true,
                SpawnedVesselPersistentId = 4242u
            };

            VesselSpawner.AnnounceEndOfRecordingSpawn(rec, 7);

            Assert.Empty(screenMessages);
            Assert.Contains(logLines, l => l.Contains("[Spawner]")
                && l.Contains("End spawn screen message skipped for debris #7 (Kerbal X Debris) pid=4242"));
        }

        [Fact]
        public void CountSpawningNonDebris_LeavesDebrisAndGhostOnlyOut()
        {
            var tree = new RecordingTree();
            tree.AddOrReplaceRecording(new Recording { RecordingId = "ship", VesselName = "Kerbal X" });
            tree.AddOrReplaceRecording(new Recording { RecordingId = "stage", VesselName = "Kerbal X Debris", IsDebris = true });
            tree.AddOrReplaceRecording(new Recording { RecordingId = "ghost", VesselName = "Probe" });
            var decisions = new Dictionary<string, bool>
            {
                { "ship", true },
                { "stage", true },
                { "ghost", false },
            };

            Assert.Equal(1, MergeDialog.CountSpawningNonDebris(tree, decisions));
            Assert.Equal(0, MergeDialog.CountSpawningNonDebris(tree, null));
        }

        [Fact]
        public void CountSpawningNonDebris_OnlyDebrisSpawns_CountsZero()
        {
            var tree = new RecordingTree();
            tree.AddOrReplaceRecording(new Recording { RecordingId = "stage", IsDebris = true });
            var decisions = new Dictionary<string, bool> { { "stage", true } };

            Assert.Equal(0, MergeDialog.CountSpawningNonDebris(tree, decisions));
        }
    }
}
