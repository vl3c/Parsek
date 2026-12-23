using System;
using System.Linq;

namespace Parsek.Tests.Race.Sim
{
    /// <summary>
    /// Reads a rival's standings straight from one PC's view of the shared folder, by the rule of design 7.6:
    /// from the highest number down to the first one that is whole and all of whose files are there. It stands
    /// in for the import in <see cref="RaceSim"/>, and it is stricter: it proves every file.
    /// </summary>
    internal static class PlainRivalReader
    {
        /// <param name="skip">So many of the newest are passed over.</param>
        internal static Standing Newest(FakeSyncedStore store, string machine, string rivalId, int skip = 0)
        {
            string folder = RacePaths.SharedStandings(rivalId) + "/";
            foreach (SyncedFileInfo file in store.List(machine, RacePaths.SharedStandings(rivalId)).Reverse())
            {
                RaceFileName name;
                if (!RaceFileNames.TryParse(file.Path.Substring(folder.Length), out name, out _) || name.FileKind != RaceFileKind.Standing)
                    continue;
                byte[] bytes;
                Standing standing;
                if (store.TryOpen(machine, file.Path, out bytes, out _) && StandingCodec.TryRead(bytes, out standing, out _)
                    && standing.PlayerId == rivalId && standing.Seq == name.Seq && FirstMissing(store, machine, standing, true) == null && skip-- <= 0)
                    return standing;
            }
            return null;
        }

        /// <summary>
        /// The first file the standing names that is not there with the right bytes; null when all are.
        /// </summary>
        /// <param name="opens">Files kept online are opened. Otherwise one counts as not there.</param>
        internal static string FirstMissing(FakeSyncedStore store, string machine, Standing standing, bool opens, Predicate<string> passOver = null)
        {
            string payload = RacePaths.SharedPayload(standing.PlayerId) + "/", trees = RacePaths.SharedTrees(standing.PlayerId) + "/";
            foreach (StandingRecording rec in standing.Recordings)
            {
                foreach (string path in new[] { payload + RaceFileNames.Payload(rec.Id, rec.Prec, RaceFileNames.TrajectorySuffix),
                    payload + RaceFileNames.Payload(rec.Id, rec.Ghost, RaceFileNames.GhostSuffix) })
                {
                    byte[] bytes;
                    if ((passOver == null || !passOver(path)) && (!Read(store, machine, path, opens, out bytes)
                        || RaceHash.Name64(bytes) != path.Substring(path.IndexOf('.') + 1, RaceHash.NameLength)))
                        return path;
                }
            }
            foreach (StandingTree tree in standing.Trees)
            {
                string path = trees + RaceFileNames.Payload(tree.Id, tree.Hash, RaceFileNames.TreeSuffix);
                byte[] bytes;
                if ((passOver == null || !passOver(path)) && (!Read(store, machine, path, opens, out bytes) || RaceHash.Proof256(bytes) != tree.Proof))
                    return path;
            }
            return null;
        }

        private static bool Read(FakeSyncedStore store, string machine, string path, bool opens, out byte[] bytes)
        {
            return opens ? store.TryOpen(machine, path, out bytes, out _) : store.TryPeek(machine, path, out bytes);
        }
    }
}
