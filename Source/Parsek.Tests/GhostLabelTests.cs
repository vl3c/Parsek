using System;
using System.Collections.Generic;
using Xunit;

namespace Parsek.Tests
{
    /// <summary>
    /// Tests for <see cref="ParsekFlight.GetChainStatusForRecording"/>: which recordings' Status
    /// hover carries the ghost ship's sentence.
    /// </summary>
    [Collection("Sequential")]
    public class GhostLabelTests : IDisposable
    {
        private readonly List<string> logLines = new List<string>();

        public GhostLabelTests()
        {
            ParsekLog.ResetTestOverrides();
            ParsekLog.SuppressLogging = false;
            ParsekLog.VerboseOverrideForTesting = true;
            ParsekLog.TestSinkForTesting = line => logLines.Add(line);
            ParsekTimeFormat.FormatterOverrideForTesting = new ModdedCalendarTests.FakeFormatter();
        }

        public void Dispose()
        {
            ParsekTimeFormat.ResetForTesting();
            ParsekLog.ResetTestOverrides();
            ParsekLog.SuppressLogging = true;
        }

        // ────────────────────────────────────────────────────────────
        //  GetChainStatusForRecording (ParsekFlight static method)
        // ────────────────────────────────────────────────────────────

        [Fact]
        public void GetChainStatusForRecording_NoChains_ReturnsNull()
        {
            string status = ParsekFlight.GetChainStatusForRecording(null, null);
            Assert.Null(status);
        }

        [Fact]
        public void GetChainStatusForRecording_EmptyChains_ReturnsNull()
        {
            var chains = new Dictionary<uint, GhostChain>();
            var rec = new Recording { VesselPersistentId = 100 };

            string status = ParsekFlight.GetChainStatusForRecording(chains, rec);
            Assert.Null(status);
        }

        [Fact]
        public void GetChainStatusForRecording_MatchingChain_ReturnsStatus()
        {
            var chain = new GhostChain
            {
                OriginalVesselPid = 100,
                SpawnUT = 18500.0,
                TipRecordingId = "rec-1",
                IsTerminated = false,
                SpawnBlocked = false
            };
            var chains = new Dictionary<uint, GhostChain> { { 100, chain } };
            var rec = new Recording { VesselPersistentId = 100 };

            string status = ParsekFlight.GetChainStatusForRecording(chains, rec);

            Assert.Equal("Ghost until Y1, D01, 5:08, then the real ship appears.", status);
        }

        [Fact]
        public void GetChainStatusForRecording_NoMatchingChain_ReturnsNull()
        {
            var chain = new GhostChain
            {
                OriginalVesselPid = 200,
                SpawnUT = 18500.0,
                TipRecordingId = "rec-1",
                IsTerminated = false,
                SpawnBlocked = false
            };
            var chains = new Dictionary<uint, GhostChain> { { 200, chain } };
            var rec = new Recording { VesselPersistentId = 100 };

            string status = ParsekFlight.GetChainStatusForRecording(chains, rec);
            Assert.Null(status);
        }

        [Fact]
        public void GetChainStatusForRecording_TipRecording_ReadsAsTheShipItCarries()
        {
            var chain = new GhostChain
            {
                OriginalVesselPid = 200,
                SpawnUT = 18500.0,
                TipRecordingId = "rec-tip",
                IsTerminated = false,
                SpawnBlocked = false
            };
            var chains = new Dictionary<uint, GhostChain> { { 200, chain } };
            var rec = new Recording
            {
                RecordingId = "rec-tip",
                VesselPersistentId = 999 // different PID — this is the recording that spawns the chain tip
            };

            string status = ParsekFlight.GetChainStatusForRecording(chains, rec);

            // The same sentence as the ship's own rows: "Chain tip" is a word of the code.
            Assert.Equal("Ghost until Y1, D01, 5:08, then the real ship appears.", status);

            // A tip that ended the ship for good never promises that it appears.
            chain.IsTerminated = true;
            Assert.Equal("Ghost: this ship was lost, recovered or dismantled later, so it does not come back.",
                ParsekFlight.GetChainStatusForRecording(chains, rec));
        }
    }
}
