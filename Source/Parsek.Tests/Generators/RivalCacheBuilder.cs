using System.Collections.Generic;
using System.Globalization;

namespace Parsek.Tests.Generators
{
    /// <summary>
    /// What one PC keeps of its rivals (<c>rivals/</c>, multiplayer R3W-05), made from the players of a
    /// <see cref="RaceFolderBuilder"/>: their folders as they were shared, each under its short id, with
    /// the index that says whose it is.
    /// </summary>
    internal sealed class RivalCacheBuilder
    {
        private sealed class Rival
        {
            internal RacePlayerBuilder Player;
            internal string Folder;
            internal readonly ConfigNode Witness = new ConfigNode();
        }

        private readonly List<Rival> rivals = new List<Rival>();

        /// <param name="players">Those of whom this PC keeps something.</param>
        internal RivalCacheBuilder(params RacePlayerBuilder[] players)
        {
            var taken = new List<string>();
            foreach (RacePlayerBuilder player in players)
            {
                string shortId = RaceIds.ShortId(player.Id, taken);
                taken.Add(shortId);
                rivals.Add(new Rival { Player = player, Folder = shortId });
            }
        }

        /// <summary>The rival's folder, relative to the race directory.</summary>
        internal string FolderOf(RacePlayerBuilder player)
        {
            return RacePaths.RivalFolder(rivals.Find(r => r.Player == player).Folder);
        }

        /// <summary>The import refused that standing, for that reason, as R3E-19 writes it down.</summary>
        internal RivalCacheBuilder Refused(RacePlayerBuilder player, int seq, string reason)
        {
            Rival rival = rivals.Find(r => r.Player == player);
            ConfigNode row = rival.Witness.AddNode(WitnessLog.NodeRefused);
            row.AddValue(StandingCodec.KeySeq, seq.ToString(CultureInfo.InvariantCulture));
            row.AddValue(StandingCodec.KeyProof, RaceHash.Proof256(player.Files()["standings/" + RaceFileNames.Standing(seq)]));
            row.AddValue(WitnessLog.KeyReason, reason);
            return this;
        }

        internal void WriteTo(IRaceFolder folder)
        {
            var index = new ConfigNode();
            index.AddValue(RivalCache.KeyIndexVersion, RivalCache.IndexVersion.ToString(CultureInfo.InvariantCulture));
            foreach (Rival rival in rivals)
            {
                ConfigNode row = index.AddNode(RivalCache.NodeRival);
                row.AddValue(RaceLinkCodec.KeyPlayerId, rival.Player.Id);
                row.AddValue(RivalCache.KeyFolder, rival.Folder);
                foreach (KeyValuePair<string, byte[]> file in rival.Player.Files())
                    Write(folder, FolderOf(rival.Player) + "/" + file.Key, file.Value);
                if (rival.Witness.CountNodes > 0)
                    Write(folder, FolderOf(rival.Player) + "/" + RacePaths.WitnessFileName, RaceFolderBuilder.Cfg(rival.Witness));
            }
            Write(folder, RacePaths.RivalIndex, RaceFolderBuilder.Cfg(index));
        }

        private static void Write(IRaceFolder folder, string path, byte[] bytes)
        {
            string reason;
            if (!folder.Replace(path, bytes, out reason))
                throw new System.InvalidOperationException(path + ": " + reason);
        }
    }
}
