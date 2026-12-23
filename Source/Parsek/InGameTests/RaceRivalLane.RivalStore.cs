using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;

namespace Parsek.InGameTests
{
    public partial class RaceRivalLane
    {
        [InGameTest(Category = "RaceRivalLane", Scene = GameScenes.FLIGHT,
            Description = "The rival store over a rival cache on the real disk, made from what this save shares: every shared flight is there and playable while its trajectory and ghost files are locked, so none is opened, and the paths the store gives load a flight")]
        public void RivalStoreBuildsFromScratchCache()
        {
            string scratch = Path.Combine(Path.GetTempPath(), "parsek-rival-store-" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(scratch);
            var locks = new List<FileStream>();
            try
            {
                var folder = new RaceFolder(scratch);
                string playerId = RaceIds.NewPlayerId();
                if (!ShareInto(folder, playerId, out string why))
                {
                    InGameAssert.Skip("Needs a committed mission that can be shared (a flown and merged flight, saved since, and no open Re-Fly); the share said: " + why);
                    return;
                }
                string shortId = RaceIds.ShortId(playerId, new List<string>());
                Directory.CreateDirectory(Path.Combine(scratch, "rivals"));
                Directory.Move(Path.Combine(scratch, "own"), Path.Combine(scratch, "rivals", shortId));
                InGameAssert.IsTrue(folder.Replace(RacePaths.RivalIndex, System.Text.Encoding.UTF8.GetBytes(
                    RivalCache.KeyIndexVersion + " = " + RivalCache.IndexVersion.ToString(CultureInfo.InvariantCulture) + "\n"
                    + RivalCache.NodeRival + "\n{\n" + RaceLinkCodec.KeyPlayerId + " = " + playerId + "\n"
                    + RivalCache.KeyFolder + " = " + shortId + "\n}\n"), out string reason), "The index must be written, got " + reason);
                int committed = RecordingStore.CommittedRecordings.Count;

                foreach (string file in Directory.GetFiles(Path.Combine(scratch, "rivals", shortId, "payload")))
                    locks.Add(new FileStream(file, FileMode.Open, FileAccess.Read, FileShare.None));
                List<RivalStandingVerdict> verdicts = RivalCache.ReadVerdicts(folder);
                RivalStore store = RivalStore.Build(verdicts, folder, CoastBridgePlayback.LiveBodies);
                Release(locks);

                InGameAssert.AreEqual(1, verdicts.Count, "One rival");
                InGameAssert.AreEqual(RivalStandingOutcome.Applied, verdicts[0].Outcome, "The standing is in effect");
                InGameAssert.AreEqual(verdicts[0].FilesTotal, verdicts[0].FilesDone, "Every file it names is here");
                InGameAssert.AreEqual(verdicts[0].Shared.Recordings.Count, store.Flights.Count, "Every shared flight is in the store");
                foreach (RivalFlight each in store.Flights)
                    InGameAssert.IsTrue(each.Playable, each.Header.RecordingId + " is playable, got " + each.UnplayableReason);
                InGameAssert.AreEqual(committed, RecordingStore.CommittedRecordings.Count, "Nothing joins the own recordings");

                RivalFlight flight = store.Flights[0];
                InGameAssert.IsTrue(RivalFlightLoader.TryLoadPayload(flight, store.PathsOf(flight), CoastBridgePlayback.LiveBodies,
                    GhostVisualBuilder.IsPartInstalled, out reason), "The first flight's files must load, got " + reason);

                ParsekLog.Info(LandedTag, string.Format(CultureInfo.InvariantCulture,
                    "RaceRivalLane rival store OK: flights={0} files={1}", store.Flights.Count, verdicts[0].FilesTotal));
            }
            finally
            {
                Release(locks);
                Directory.Delete(scratch, true);
            }
        }

        private static void Release(List<FileStream> locks)
        {
            locks.ForEach(l => l.Dispose());
            locks.Clear();
        }

        /// <summary>The real export of the loaded save, in one go, into another folder than the save's.</summary>
        private static bool ShareInto(IRaceFolder folder, string playerId, out string why)
        {
            var memory = new SyncMemory();
            var source = new RaceExportSource(memory.Files, ParsekRaceBoot.GravParameterOf);
            var ports = new SyncPorts { Local = folder, Clock = new RaceClock(), Own = source };
            var inputs = new SyncInputs
            {
                PlayerId = playerId, RaceFormat = RaceFormat.Current, Memory = memory, Mirror = OwnMirror.Scan(folder, playerId),
                Look = new StandingLook { DisplayName = "Rival" },
            };
            SyncResult result = RaceSync.Run(ports, inputs);
            if (result.Outcome == SyncOutcome.Deriving)
            {
                Func<bool> derive = source.Derive(result.PublicState, file => RaceSync.KeepPayload(folder, memory.Files, file));
                while (derive()) { }
                result = RaceSync.Run(ports, inputs);
            }
            why = result.Outcome + " " + result.Reason;
            return result.Outcome == SyncOutcome.Exported && inputs.Mirror.Latest.Recordings.Count > 0;
        }
    }
}
