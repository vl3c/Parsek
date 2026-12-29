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
        internal const string ReasonPlayerIdMismatch = "player-id-mismatch";

        /// <summary>
        /// The most entries of <c>players/</c> looked at. A race has four; a folder with more than
        /// this is damaged or made up, and reading on would hold the game up.
        /// </summary>
        internal const int MaxEntries = 256;

        /// <summary>So many of a player's newest standings are tried: the last ones can still be arriving.</summary>
        private const int MostStandingsTried = 3;

        /// <summary>The records that read, in no particular order, each with the name, look and site the player has now.</summary>
        internal readonly List<PlayerManifest> Players = new List<PlayerManifest>();

        /// <summary><c>&lt;playerId&gt;:&lt;reason&gt;</c> of each player folder whose record does not read (one still arriving, for example).</summary>
        internal readonly List<string> Refused = new List<string>();

        /// <summary>The newest standing that reads of each of <see cref="Players"/> who has one.</summary>
        internal readonly List<Standing> Newest = new List<Standing>();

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
            if (!shared.TryList(RacePaths.SharedPlayers, MaxEntries, out names, out result.ListReason))
                return result;
            foreach (string name in names)
            {
                if (!RaceIds.IsPlayerId(name))
                    continue;
                byte[] bytes;
                ConfigNode node;
                PlayerManifest player = null;
                string reason;
                bool read = shared.TryRead(RacePaths.SharedPlayers + "/" + name + "/" + RaceManifestCodec.PlayerFileName,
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
                    Standing newest;
                    result.Players.Add(AsNow(shared, player, out newest));
                    if (newest != null)
                        result.Newest.Add(newest);
                    result.Files[name] = bytes;
                }
            }
            return result;
        }

        /// <summary>
        /// The record brought up to date with the newest standing that reads. Without one, somebody who has
        /// shared counts as flown, and a listing that fails says he has shared: the answer no lets a seat go,
        /// moves him in the others' eyes and drops a warning.
        /// </summary>
        private static PlayerManifest AsNow(IRaceSharedFolder shared, PlayerManifest player, out Standing newest)
        {
            newest = null;
            string directory = RacePaths.SharedStandings(player.PlayerId), reason;
            string[] names;
            bool hasShared = shared.TryList(directory, OwnMirror.MaxEntries, out names, out reason)
                ? names.Length > 0
                : reason != RaceReadReasons.NotFound;
            List<int> seqs = OwnMirror.GivenOut(names ?? new string[0], new List<string>());
            for (int i = seqs.Count - 1; i >= 0 && i >= seqs.Count - MostStandingsTried; i--)
            {
                byte[] bytes;
                Standing standing;
                if (shared.TryRead(directory + "/" + RaceFileNames.Standing(seqs[i]), StandingCodec.MaxBytes, out bytes, out reason)
                    && StandingCodec.TryRead(bytes, out standing, out reason) && standing.PlayerId == player.PlayerId)
                    return player.AsIn(newest = standing);
            }
            return player.AsNow(player.DisplayName, player.Look, player.SiteSlot, hasShared, hasShared);
        }
    }
}
