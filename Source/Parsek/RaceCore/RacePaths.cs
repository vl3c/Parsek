namespace Parsek
{
    /// <summary>
    /// Where the exchange's files are (design 4.1), relative to the save's race directory, and the
    /// longest path any of them can have.
    /// </summary>
    internal static class RacePaths
    {
        internal const string OwnStandings = "own/standings";
        internal const string OwnPayload = "own/payload";
        internal const string OwnTrees = OwnPayload + "/trees";
        internal const string OwnIndex = "own/index.cfg";
        /// <summary>This player's own copy of the join record.</summary>
        internal const string OwnPlayer = "own/" + RaceManifestCodec.PlayerFileName;

        /// <summary>Which folder under <c>rivals/</c> is whose (design 6.3).</summary>
        internal const string RivalIndex = "rivals/index.cfg";
        /// <summary>In a rival's folder: what this PC has seen and refused of them (design 7.15).</summary>
        internal const string WitnessFileName = "witness.cfg";
        // A rival's folder has the layout of the own one.
        private const string StandingsFolder = "/standings";
        private const string PayloadFolder = "/payload";
        private const string TreesFolder = PayloadFolder + "/trees";

        /// <summary>The players' folders in the shared folder.</summary>
        internal const string SharedPlayers = "players";
        /// <summary>Where a player's shared standings lie, in his own folder (design 4.1).</summary>
        internal const string SharedStandingsFolder = "standings";

        /// <summary>The shared <c>race.cfg</c> as it was last read, to tell whose folder it is.</summary>
        internal const string SharedRaceCopy = "incoming/" + RaceManifestCodec.RaceFileName;

        /// <summary>A standing of the own history on its way back, before it was judged.</summary>
        internal static string OwnIncoming(int seq)
        {
            return "incoming/own/" + RaceFileNames.Standing(seq);
        }

        internal const string OwnIncomingPlayer = "incoming/own/" + RaceManifestCodec.PlayerFileName;

        /// <summary>
        /// What <c>RaceFolder</c>'s safe write adds to a name while it writes: a dot, eight digits and
        /// <c>.tmp</c>. Longer than <see cref="RaceFileNames.PartSuffix"/>.
        /// </summary>
        internal const int TemporarySuffixLength = 13;

        internal static string OwnStanding(int seq)
        {
            return OwnStandings + "/" + RaceFileNames.Standing(seq);
        }

        /// <param name="shortId"><see cref="RaceIds.ShortId"/>.</param>
        internal static string RivalFolder(string shortId)
        {
            return "rivals/" + shortId;
        }

        /// <param name="rival">The rival's folder, as <see cref="RivalFolder"/> gives it.</param>
        internal static string RivalStandings(string rival)
        {
            return rival + StandingsFolder;
        }

        internal static string RivalPayload(string rival)
        {
            return rival + PayloadFolder;
        }

        internal static string RivalTrees(string rival)
        {
            return rival + TreesFolder;
        }

        /// <summary>Where a rival's standing or join record lies until it was judged.</summary>
        internal static string RivalIncoming(string rival, string fileName)
        {
            return rival + "/incoming/" + fileName;
        }

        /// <summary>A player's folder in the shared folder.</summary>
        internal static string SharedPlayer(string playerId)
        {
            return SharedPlayers + "/" + playerId;
        }

        internal static string SharedStandings(string playerId)
        {
            return SharedPlayer(playerId) + "/" + SharedStandingsFolder;
        }

        internal static string SharedPayload(string playerId)
        {
            return SharedPlayer(playerId) + PayloadFolder;
        }

        internal static string SharedTrees(string playerId)
        {
            return SharedPlayer(playerId) + TreesFolder;
        }

        /// <summary>
        /// The most characters a path has below the shared folder's own, the first separator
        /// included: a ghost snapshot in <c>players/&lt;id&gt;/payload/</c>. The names in
        /// <c>payload/trees/</c> are shorter.
        /// </summary>
        internal static int LongestSharedPath
        {
            get
            {
                return ("/" + SharedPlayers + "/").Length + RaceIds.PlayerIdLength
                    + "/payload/".Length + LongestFile;
            }
        }

        /// <summary>
        /// The same below a save's folder: a rival's ghost snapshot on its way in, in
        /// <c>Parsek/Race/rivals/&lt;short id&gt;/incoming/</c>. The short id is counted with one
        /// lengthening; only a made-up player id can need a second.
        /// </summary>
        internal static int LongestLocalPath
        {
            get
            {
                return "/Parsek/Race/rivals/".Length + RaceIds.ShortLength + RaceIds.ShortStep
                    + "/incoming/".Length + LongestFile;
            }
        }

        private static int LongestFile
        {
            get
            {
                return RaceFileNames.Payload(new string('x', RaceFileNames.MaxIdLength),
                    new string('0', RaceHash.NameLength), RaceFileNames.GhostSuffix).Length + TemporarySuffixLength;
            }
        }
    }
}
