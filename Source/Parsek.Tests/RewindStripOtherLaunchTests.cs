using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using Xunit;

namespace Parsek.Tests
{
    /// <summary>
    /// REWIND-STRIPS-AN-EARLIER-LAUNCH: a plain rewind took a real ship out of the world because a
    /// LATER launch of the same craft file carries its craft-baked persistent id. Evidence shape:
    /// the Steam play test of 2027-01-01 (build 74dfce2f6a), a Mission Rewatch to parsek_rw_f03f3d:
    /// 'Minmus 10 - Depot S' (launch f71c075d) stood in orbit with pid 4128370813; it got a new pid
    /// at a later undock, so 'Minmus 12 - Transporter S' (launch 2d133a84), flown after that, was
    /// stamped with the same pid and replays after the landing.
    /// </summary>
    [Collection("Sequential")]
    public class RewindStripOtherLaunchTests : IDisposable
    {
        private const double SaveUT = 287102018.56;
        private const double AdjustedUT = SaveUT - RecordingStore.RewindToLaunchLeadTimeSeconds;
        private const uint SharedPid = 4128370813u;
        private const string DepotGuid = "f71c075d9865480a8ae653a7125780a1";
        private const string TransporterGuid = "2d133a84000000000000000000000001";
        private const string TransporterId = "bbdae1db217d4a24a1a18b42fd8542c5";

        private readonly List<string> logLines = new List<string>();
        private readonly string tempDir;

        public RewindStripOtherLaunchTests()
        {
            Reset();
            RecordingStore.SuppressLogging = false;
            ParsekLog.SuppressLogging = false;
            ParsekLog.TestSinkForTesting = line => logLines.Add(line);
            tempDir = Path.Combine(Path.GetTempPath(), "parsek_rsol_" + Guid.NewGuid().ToString("N").Substring(0, 8));
            Directory.CreateDirectory(tempDir);
        }

        public void Dispose()
        {
            Reset();
            ParsekLog.SuppressLogging = true;
            RecordingStore.SuppressLogging = true;
            if (Directory.Exists(tempDir))
            {
                try { Directory.Delete(tempDir, true); }
                catch { }
            }
        }

        private static void Reset()
        {
            ParsekLog.ResetTestOverrides();
            RecordingStore.ResetForTesting();
            RewindContext.ResetForTesting();
            PlaybackScopeTracker.ResetForTesting();
            Ledger.ResetForTesting();
            EffectiveState.ResetCachesForTesting();
            EffectiveState.ResetRecoveredIndexForTesting();
        }

        /// <summary>A committed flight whose ship kept its craft-baked pid (an adoption stamp).</summary>
        private static Recording Flight(
            string id, string name, string guid, double startUT, double endUT, string snapshotGuid)
        {
            var rec = new Recording
            {
                RecordingId = id,
                VesselName = name,
                TreeId = "tree-" + id,
                ExplicitStartUT = startUT,
                ExplicitEndUT = endUT,
                VesselPersistentId = SharedPid,
                RecordedVesselGuid = guid,
                SpawnedVesselPersistentId = SharedPid,
                VesselSpawned = true,
                TerminalStateValue = TerminalState.Orbiting,
            };
            if (snapshotGuid != null)
            {
                rec.VesselSnapshot = new ConfigNode("VESSEL");
                rec.VesselSnapshot.AddValue("pid", snapshotGuid);
            }
            var tree = new RecordingTree { Id = rec.TreeId, TreeName = name, RootRecordingId = id };
            tree.AddOrReplaceRecording(rec);
            RecordingStore.AddCommittedTreeForTesting(tree);
            RecordingStore.AddRecordingWithTreeForTesting(rec);
            return rec;
        }

        private static Recording LaterTransporter(
            string guid = TransporterGuid, string snapshotGuid = TransporterGuid, double startUT = 289270974) =>
            Flight(TransporterId, "Minmus 12 - Transporter S", guid, startUT, 291000000, snapshotGuid);

        private static string VesselNode(string name, uint pid, string guid) =>
            "    VESSEL\n    {\n" + (guid != null ? "      pid = " + guid + "\n" : "") +
            "      persistentId = " + pid.ToString(CultureInfo.InvariantCulture) + "\n" +
            "      name = " + name + "\n    }\n";

        private string WriteRewindSave(string shipName, string shipGuid)
        {
            string path = Path.Combine(tempDir, "parsek_rw_f03f3d.sfs");
            File.WriteAllText(path,
                "GAME\n{\n  FLIGHTSTATE\n  {\n    UT = " + SaveUT.ToString("R", CultureInfo.InvariantCulture) + "\n" +
                VesselNode("Minmus 11 - Miner S", 2473872789u, "630a0309000000000000000000000001") +
                VesselNode(shipName, SharedPid, shipGuid) +
                "  }\n  SCENARIO\n  {\n    name = ParsekScenario\n  }\n}\n");
            return path;
        }

        private static List<string> RewindAndReadShips(string sfs)
        {
            RewindLauncher.PreProcessRewindSave(
                sfs, new HashSet<string> { "Minmus 11 - Miner S" },
                RewindSpawnScope.ResolveRewindStripSpawnedPids,
                RecordingStore.RewindToLaunchLeadTimeSeconds);
            ConfigNode root = ConfigNode.Load(sfs);
            ConfigNode game = root.HasNode("GAME") ? root.GetNode("GAME") : root;
            var names = new List<string>();
            foreach (ConfigNode v in game.GetNode("FLIGHTSTATE").GetNodes("VESSEL"))
                names.Add(v.GetValue("name"));
            return names;
        }

        [Fact]
        public void EarlierLaunchOfTheCraft_StaysInTheRewoundWorld()
        {
            LaterTransporter();

            List<string> ships = RewindAndReadShips(WriteRewindSave("Minmus 10 - Depot S", DepotGuid));

            Assert.Equal(new[] { "Minmus 10 - Depot S" }, ships);
            Assert.Contains(logLines, l => l.Contains("[Rewind]")
                && l.Contains("spawned pid=4128370813 of 'Minmus 12 - Transporter S'")
                && l.Contains("via holder-replays left alone") && l.Contains("guid=" + DepotGuid));
            Assert.Contains(logLines, l => l.Contains("Rewind strip scope: adjustedUT=")
                && l.Contains("stripPids=0") && l.Contains("otherLaunch=1"));
        }

        // The ship's own flight is over before the landing, so nothing brings it back: it is kept as
        // history, its spawn state with it, whichever of the two holders is decided first.
        [Theory]
        [InlineData(true)]
        [InlineData(false)]
        public void EarlierLaunchWithItsOwnFlight_IsKeptAsHistory(bool depotFirst)
        {
            if (!depotFirst)
                LaterTransporter();
            Flight("depot", "Minmus 10 - Depot S", DepotGuid, 280000000, 281000000, DepotGuid);
            if (depotFirst)
                LaterTransporter();

            List<string> ships = RewindAndReadShips(WriteRewindSave("Minmus 10 - Depot S", DepotGuid));

            Assert.Equal(new[] { "Minmus 10 - Depot S" }, ships);
            Assert.Equal(new HashSet<string> { "depot" }, RewindContext.RewindHistoricalSpawnKeepRecordingIds);
        }

        // The mirror: the save's vessel is the replaying flight's own, or cannot be told from it. A
        // kept copy would stand beside the one the replay puts back.
        [Theory]
        [InlineData(TransporterGuid, TransporterGuid, TransporterGuid)] // its own launch
        [InlineData(null, TransporterGuid, TransporterGuid)]            // the save's launch is unknown
        [InlineData(DepotGuid, null, TransporterGuid)]                  // the recording's launch is unknown
        [InlineData(DepotGuid, TransporterGuid, null)]                  // no end snapshot to witness another launch
        [InlineData(DepotGuid, TransporterGuid, DepotGuid)]             // a put-back ship flown on: the end snapshot is it
        public void OwnOrUnprovenLaunch_IsStillStripped(string savedGuid, string recordedGuid, string snapshotGuid)
        {
            // Its flight begins in the save's world, so the ship does not wait for it (the vessel hold).
            LaterTransporter(recordedGuid, snapshotGuid, startUT: SaveUT - 1);

            Assert.Empty(RewindAndReadShips(WriteRewindSave("Minmus 12 - Transporter S", savedGuid)));
            Assert.Contains(logLines, l => l.Contains("Rewind strip scope: adjustedUT=")
                && l.Contains("stripPids=1") && l.Contains("otherLaunch=0"));
        }

        // A later flight of the earlier launch itself still strips it, beside the other launch's holder.
        [Fact]
        public void EarlierLaunchThatReplaysItself_IsStripped()
        {
            LaterTransporter();
            Flight("depot-again", "Minmus 10 - Depot S", DepotGuid, SaveUT - 1, 288000000, DepotGuid);
            PlaybackScopeTracker.NotePlayhead("depot-again", 1000.0, SaveUT - 1);

            Assert.Empty(RewindAndReadShips(WriteRewindSave("Minmus 10 - Depot S", DepotGuid)));
        }
    }
}
