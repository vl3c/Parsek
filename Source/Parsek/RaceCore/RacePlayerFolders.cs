using System.Collections.Generic;

namespace Parsek
{
    /// <summary>
    /// The players of a shared folder: every <c>players/&lt;id&gt;/player.cfg</c> that reads. Only a
    /// name that is exactly a player id is opened, so a sync program's conflict copies and its own
    /// files are never read, and a record must name the folder it lies in, so no player can write
    /// another one's record. A record of another race takes no part in this one.
    /// </summary>
    internal sealed class RacePlayerFolders
    {
        internal const string DirectoryName = "players";
        internal const string ReasonPlayerIdMismatch = "player-id-mismatch";

        /// <summary>
        /// The most entries of <c>players/</c> looked at. A race has four; a folder with more than
        /// this is damaged or made up, and reading on would hold the game up.
        /// </summary>
        internal const int MaxEntries = 256;

        /// <summary>The records that read, in no particular order.</summary>
        internal readonly List<PlayerManifest> Players = new List<PlayerManifest>();

        /// <summary><c>&lt;playerId&gt;:&lt;reason&gt;</c> of each player folder whose record does not read (one still arriving, for example).</summary>
        internal readonly List<string> Refused = new List<string>();

        /// <summary>The ids of the players whose record names another race: somebody made one in this folder at the same moment.</summary>
        internal readonly List<string> OtherRace = new List<string>();

        /// <summary>Why <c>players/</c> itself could not be listed; null when it could.</summary>
        internal string ListReason;

        internal static RacePlayerFolders Read(IRaceSharedFolder shared, string raceId)
        {
            var result = new RacePlayerFolders();
            string[] names;
            if (!shared.TryList(DirectoryName, MaxEntries, out names, out result.ListReason))
                return result;
            foreach (string name in names)
            {
                if (!RaceIds.IsPlayerId(name))
                    continue;
                byte[] bytes;
                ConfigNode node;
                PlayerManifest player = null;
                string reason;
                bool read = shared.TryRead(DirectoryName + "/" + name + "/" + RaceManifestCodec.PlayerFileName,
                        RaceCfgText.MaxBytes, out bytes, out reason)
                    && RaceCfgText.TryParse(bytes, out node, out reason)
                    && RaceManifestCodec.TryReadPlayer(node, out player, out reason);
                if (read && player.PlayerId != name)
                {
                    read = false;
                    reason = ReasonPlayerIdMismatch;
                }
                if (!read)
                    result.Refused.Add(name + ":" + reason);
                else if (!RaceSlots.IsOfRace(player, raceId))
                    result.OtherRace.Add(name);
                else
                    result.Players.Add(player);
            }
            return result;
        }
    }
}
