using System.Collections.Generic;
using Xunit;

namespace Parsek.Tests
{
    /// <summary>
    /// The end-of-recording spawn's screen message: a vessel gets "has appeared!", a debris
    /// recording appears silently and only logs (V, 2026-12-04).
    /// </summary>
    [Collection("Sequential")]
    public class EndOfRecordingSpawnMessageTests : System.IDisposable
    {
        private readonly List<string> logLines = new List<string>();
        private readonly List<string> screenMessages = new List<string>();

        public EndOfRecordingSpawnMessageTests()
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
    }
}
