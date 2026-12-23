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

        /// <summary>Where a player's shared standings lie, in his own folder (design 4.1).</summary>
        internal const string StandingsDirectoryName = "standings";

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

        /// <summary>The bytes of each record in <see cref="Players"/>, by player id.</summary>
        internal readonly Dictionary<string, byte[]> Files = new Dictionary<string, byte[]>();

        /// <summary>The ids of the players whose record names another race: somebody made one in this folder at the same moment.</summary>
        internal readonly List<string> OtherRace = new List<string>();

        /// <summary>Why <c>players/</c> itself could not be listed; null when it could.</summary>
        internal string ListReason;

        /// <summary>
        /// Whether somebody's seat, site and look are still unknown: a record does not read, or the
        /// creator's is not there. He has the first site, and a sync program can bring his record last.
        /// </summary>
        internal bool StillArriving => Refused.Count > 0 || !CreatorSeen;

        /// <summary>No seat is left. A folder whose record does not read keeps its seat, and so does a creator not seen yet.</summary>
        internal bool IsFull =>
            Players.Count + Refused.Count + (CreatorSeen || Refused.Count > 0 ? 0 : 1) >= RaceSlots.SeatCount;

        private bool CreatorSeen => Players.Exists(p => p.SiteSlot == RaceSlots.CreatorSlot);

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
                {
                    result.Players.Add(player.AsNow(player.DisplayName, player.Look, player.SiteSlot, HasShared(shared, name)));
                    result.Files[name] = bytes;
                }
            }
            return result;
        }

        // A listing that fails says yes: the answer no lets a seat go and drops a warning.
        private static bool HasShared(IRaceSharedFolder shared, string playerId)
        {
            string[] names;
            string reason;
            return shared.TryList(DirectoryName + "/" + playerId + "/" + StandingsDirectoryName, MaxEntries, out names, out reason)
                ? names.Length > 0
                : reason != RaceReadReasons.NotFound;
        }
    }
}
