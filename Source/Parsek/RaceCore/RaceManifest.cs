using System;
using System.Collections.Generic;
using System.Globalization;

namespace Parsek
{
    /// <summary>
    /// The race file, <c>race.cfg</c> (design 6.1): written once by the creator and never changed.
    /// The local race directory holds a copy.
    /// </summary>
    internal sealed class RaceManifest
    {
        internal int RaceFormat;
        internal string RaceId;
        internal string Name;
        internal DateTime CreatedRealTime;
        internal string GameMode;
        /// <summary>The <c>DIFFICULTY</c> node as read.</summary>
        internal ConfigNode Difficulty;
        internal string DifficultyDigest;
        internal string LadderId;
        internal string DateUnit;
        internal string Calendar;
        internal bool AlternateSites;
        /// <summary>Null: the race has no end date.</summary>
        internal DateTime? EndRealTime;
        internal bool NoRetakes;
        /// <summary>Made by the test tools; a file without the key is a normal game (design 7.12).</summary>
        internal bool TestGame;
        internal string SiteTableId;
        /// <summary>The counted part sets beside the base one (<see cref="RacePartSets"/>), as read: a newer build may know more.</summary>
        internal string[] PartSets;
        /// <summary>The race content table the parts and the tech tree are compared with (<see cref="RaceContentTables"/>); null: with none.</summary>
        internal string ContentTableId;
        /// <summary>A game whose tree or counted parts differ from the table may play, without scoring.</summary>
        internal bool AllowUnscoredPlay = true;
        /// <summary>Informational; may be null.</summary>
        internal string ParsekVersion;
        /// <summary>The <c>MOD_LIST</c> node as read, informational; null when absent.</summary>
        internal ConfigNode ModList;

        /// <summary>The name every player sees: a test game's says so.</summary>
        internal string Title => TitleOf(Name);

        /// <summary><see cref="Title"/> over the name as a surface shows it, cleaned or cut.</summary>
        internal string TitleOf(string shownName)
        {
            return TestGame ? shownName + " - Test game" : shownName;
        }
    }

    /// <summary>
    /// A player's join record, <c>player.cfg</c> (design 6.1): written once at the join and never
    /// changed. A later name, look or site travels in the player's standings, so the rules of
    /// <see cref="RaceSlots"/> take these values already brought up to date by their caller.
    /// </summary>
    internal sealed class PlayerManifest
    {
        internal readonly string PlayerId;
        internal readonly string DisplayName;
        /// <summary>His color, a row of <see cref="RaceLookTable"/>.</summary>
        internal readonly int Look;
        /// <summary>The suit of his kerbals, a row too; <see cref="Look"/>'s when the file names none.</summary>
        internal readonly int Suit;
        internal readonly int SiteSlot;
        internal readonly DateTime JoinedRealTime;

        /// <summary>
        /// Not in the file: the player has shared a standing (<see cref="RacePlayerFolders"/>). It is
        /// read from the shared folder for every player, this PC's own too, because the seats go by it
        /// and every PC has to give the same ones. That somebody launched and has not shared is known
        /// to his own PC only and never belongs here.
        /// </summary>
        internal readonly bool HasShared;

        /// <summary>
        /// Not in the file: his newest standing has a flight. Whoever has flown keeps his space center,
        /// because his flights left from it (<see cref="RaceSlots.Settle"/>).
        /// </summary>
        internal readonly bool HasFlown;

        /// <summary>
        /// The race the record was written for; null when the file does not say. Two races made in one
        /// synced folder at the same moment leave both their creators' records in it.
        /// </summary>
        internal readonly string RaceId;

        internal PlayerManifest(string playerId, string displayName, int look, int siteSlot, DateTime joinedRealTime,
            string raceId = null, bool hasShared = false, bool hasFlown = false, int? suit = null)
        {
            Suit = suit ?? look;
            HasShared = hasShared;
            HasFlown = hasFlown;
            RaceId = raceId;
            PlayerId = playerId;
            DisplayName = displayName;
            Look = look;
            SiteSlot = siteSlot;
            JoinedRealTime = joinedRealTime;
        }

        /// <summary>The same join brought up to date. He keeps his suit whatever color he gets, unless <paramref name="suit"/> says another.</summary>
        internal PlayerManifest AsNow(string displayName, int look, int siteSlot, bool hasShared, bool hasFlown, int? suit = null)
        {
            return new PlayerManifest(PlayerId, displayName, look, siteSlot, JoinedRealTime, RaceId, hasShared, hasFlown, suit ?? Suit);
        }

        /// <summary>The same join as the player's standing <paramref name="now"/> has him.</summary>
        internal PlayerManifest AsIn(Standing now)
        {
            return AsNow(now.Look.DisplayName, now.Look.Look, now.Look.SiteSlot, true, now.Recordings.Count > 0, now.Look.Wears);
        }
    }

    /// <summary>
    /// This PC's own settings for one race save, <c>local.cfg</c> (design 6.1): never in the save,
    /// so no load rolls it back, and never shared.
    /// </summary>
    internal sealed class RaceLocal
    {
        /// <summary>As the player typed it, unchecked (<see cref="RacePathRules.CheckRoot"/>); null when absent.</summary>
        internal string SharedFolderPath;
        /// <summary>Null when the key is absent: nobody could say when the file was written.</summary>
        internal string DisplayName;
        /// <summary>The color; -1 when the key is absent.</summary>
        internal int Look;
        /// <summary>Null when the key is absent: the suit of <see cref="Look"/>.</summary>
        internal int? Suit;
        /// <summary>The stamp text of the last sync; null before the first.</summary>
        internal string LastSyncRealTime;
        internal string LastStandingDigest;
        /// <summary>Null when the key is absent.</summary>
        internal bool? FirstImportDone;
        /// <summary>The folder name of the save this file was last played in, which tells a copy of the save from it; null when absent.</summary>
        internal string SaveFolder;
        /// <summary>
        /// The <c>SHOW</c> node as read; null when absent
        /// (<see cref="RaceManifestCodec.ReadHiddenRivals"/>).
        /// </summary>
        internal ConfigNode Show;
        /// <summary>The <c>TOLD</c> node as read (<see cref="RaceTold"/>); null when absent.</summary>
        internal ConfigNode Told;
        /// <summary>The <c>MOVED</c> node as read (<see cref="RaceManifestCodec.ReadMovedSlot"/>); null when absent.</summary>
        internal ConfigNode Moved;
        /// <summary><see cref="RaceEndNotices.SoonOf"/>, <see cref="RaceEndNotices.PassedOf"/> and <see cref="RaceEndNotices.AskedOf"/>; null when absent.</summary>
        internal string EndSoonTold, EndPassedTold, EndAsked;

        internal RaceLocal Copy()
        {
            return (RaceLocal)MemberwiseClone();
        }
    }

    /// <summary>
    /// The codecs of <c>race.cfg</c>, <c>player.cfg</c> and <c>local.cfg</c>. Each read returns
    /// false with a reason and no value when a required key is missing (<c>missing:&lt;key&gt;</c>)
    /// or any known key does not parse (<c>bad-value:&lt;key&gt;</c>), never throws, and ignores
    /// keys and nodes it does not know. The race's format number is read first, so a file of a newer
    /// Parsek reads <c>format-newer</c> whatever else it holds.
    /// </summary>
    internal static class RaceManifestCodec
    {
        internal const string RaceFileName = "race.cfg";
        internal const string PlayerFileName = "player.cfg";
        internal const string LocalFileName = "local.cfg";

        internal const string KeyRaceFormat = "raceFormat";
        internal const string KeyName = "name";
        internal const string KeyCreatedRealTime = "createdRealTime";
        internal const string KeyEndRealTime = "endRealTime";
        internal const string KeyNoRetakes = "noRetakes";
        internal const string KeyTestGame = "testGame";
        internal const string KeyParsekVersion = "parsekVersion";
        internal const string NodeDifficulty = "DIFFICULTY";
        /// <summary>One <see cref="KeySet"/> per counted part set; absent counts the base game's parts only.</summary>
        internal const string NodePartSets = "PART_SETS";
        internal const string KeySet = "SET";
        internal const string NodeModList = "MOD_LIST";
        internal const string NodeMod = "MOD";
        internal const string KeyModId = "id";
        internal const string KeyModVersion = "version";

        internal const string KeyDisplayName = "displayName";
        internal const string KeyKind = "kind";
        internal const string KeyLook = "look";
        /// <summary>Optional, beside every <see cref="KeyLook"/>: absent, the suit is the look's own. Written only when it is another.</summary>
        internal const string KeySuit = "suit";
        internal const string KeyJoinedRealTime = "joinedRealTime";

        internal const string KeySharedFolderPath = "sharedFolderPath";
        internal const string KeyLastSyncRealTime = "lastSyncRealTime";
        internal const string KeyLastStandingDigest = "lastStandingDigest";
        internal const string KeyFirstImportDone = "firstImportDone";
        internal const string KeySaveFolder = "saveFolder";
        internal const string NodeShow = "SHOW";
        /// <summary>In <see cref="NodeShow"/>, one per rival the player has set: his id and <see cref="KeyShow"/>.</summary>
        internal const string NodeShowRival = "RIVAL";
        internal const string KeyShow = "show";
        /// <summary>Beside it: whether the rival's ships are on the map (<see cref="RivalMapFilter"/>).</summary>
        internal const string KeyOnMap = "map";
        internal const string NodeTold = "TOLD";
        internal const string KeyEndSoonTold = "endSoonTold";
        internal const string KeyEndPassedTold = "endPassedTold";
        internal const string KeyEndAsked = "endAsked";
        /// <summary>
        /// The space center this player moved to as the later of two who joined at one site: his id and
        /// <see cref="RaceLinkCodec.KeySiteSlot"/>. It goes before the race mark of every save of the
        /// folder (<see cref="RaceSession.MarkNow"/>), because no load takes this file back.
        /// </summary>
        internal const string NodeMoved = "MOVED";

        /// <summary>The values <see cref="WriteLocal"/> writes from a <see cref="RaceLocal"/>.</summary>
        private static readonly string[] LocalKeys =
        {
            KeySharedFolderPath, KeyDisplayName, KeyLook, KeySuit, KeyLastSyncRealTime, KeyLastStandingDigest, KeyFirstImportDone, KeySaveFolder,
            KeyEndSoonTold, KeyEndPassedTold, KeyEndAsked,
        };

        internal const string KindHuman = "HUMAN";
        internal const string ReasonKindUnsupported = "kind-unsupported";

        internal static bool TryReadRace(ConfigNode node, out RaceManifest manifest, out string reason)
        {
            manifest = null;
            var m = new RaceManifest();
            if (!TryReadFormat(node, out m.RaceFormat, out reason)
                || !TryReadId(node, RaceLinkCodec.KeyRaceId, RaceIds.IsRaceId, out m.RaceId, out reason)
                || !TryReadGameName(node, KeyName, out m.Name, out reason)
                || !TryReadStamp(node, KeyCreatedRealTime, out m.CreatedRealTime, out reason)
                || !RaceLinkCodec.TryReadString(node, RaceLinkCodec.KeyGameMode, out m.GameMode, out reason)
                || !RaceLinkCodec.TryReadString(node, RaceLinkCodec.KeyDifficultyDigest, out m.DifficultyDigest, out reason)
                || !RaceLinkCodec.TryReadString(node, RaceLinkCodec.KeyLadderId, out m.LadderId, out reason)
                || !RaceLinkCodec.TryReadString(node, RaceLinkCodec.KeyDateUnit, out m.DateUnit, out reason)
                || !RaceLinkCodec.TryReadString(node, RaceLinkCodec.KeyCalendar, out m.Calendar, out reason)
                || !RaceLinkCodec.TryReadBool(node, RaceLinkCodec.KeyAlternateSites, out m.AlternateSites, out reason)
                || !RaceLinkCodec.TryReadBool(node, KeyNoRetakes, out m.NoRetakes, out reason)
                || !RaceLinkCodec.TryReadString(node, RaceLinkCodec.KeySiteTableId, out m.SiteTableId, out reason))
                return false;
            if (m.GameMode != "SANDBOX" && m.GameMode != "SCIENCE_SANDBOX" && m.GameMode != "CAREER")
                return Bad(RaceLinkCodec.KeyGameMode, out reason);
            if (HasValue(node, KeyTestGame) && !RaceLinkCodec.TryReadBool(node, KeyTestGame, out m.TestGame, out reason))
                return false;
            if (HasValue(node, KeyEndRealTime))
            {
                DateTime end;
                if (!TryReadStamp(node, KeyEndRealTime, out end, out reason))
                    return false;
                m.EndRealTime = end;
            }
            m.Difficulty = node.GetNode(NodeDifficulty);
            if (m.Difficulty == null)
            {
                reason = RaceLinkCodec.MissingPrefix + NodeDifficulty;
                return false;
            }
            // Without it a race with extra parts would read as one with none.
            ConfigNode sets = node.GetNode(NodePartSets);
            if (sets == null)
            {
                reason = RaceLinkCodec.MissingPrefix + NodePartSets;
                return false;
            }
            // Each once: the Join page has a line for every one.
            m.PartSets = new List<string>(new HashSet<string>(sets.GetValues(KeySet), StringComparer.Ordinal)).ToArray();
            if (!RaceLinkCodec.TryReadContent(node, out m.ContentTableId, out m.AllowUnscoredPlay, out reason))
                return false;
            m.ParsekVersion = node.GetValue(KeyParsekVersion);
            m.ModList = node.GetNode(NodeModList);
            manifest = m;
            return true;
        }

        internal static bool TryReadPlayer(ConfigNode node, out PlayerManifest player, out string reason)
        {
            player = null;
            int format, look, slot;
            int? suit;
            string id, name, raceId = null;
            DateTime joined;
            if (!TryReadFormat(node, out format, out reason))
                return false;
            // An opponent that is not a person (design 15.10) needs a build that knows it; absent is HUMAN.
            if (HasValue(node, KeyKind) && node.GetValue(KeyKind) != KindHuman)
            {
                reason = ReasonKindUnsupported;
                return false;
            }
            if (HasValue(node, RaceLinkCodec.KeyRaceId)
                && !TryReadId(node, RaceLinkCodec.KeyRaceId, RaceIds.IsRaceId, out raceId, out reason))
                return false;
            if (!TryReadId(node, RaceLinkCodec.KeyPlayerId, RaceIds.IsPlayerId, out id, out reason)
                || !TryReadPlayerName(node, out name, out reason)
                || !TryReadIndex(node, KeyLook, RaceSlots.LookCount, out look, out reason)
                || !TryReadSuit(node, out suit, out reason)
                || !TryReadIndex(node, RaceLinkCodec.KeySiteSlot, RaceSlots.SeatCount, out slot, out reason)
                || !TryReadStamp(node, KeyJoinedRealTime, out joined, out reason))
                return false;
            player = new PlayerManifest(id, name, look, slot, joined, raceId, suit: suit);
            return true;
        }

        /// <summary>
        /// <c>local.cfg</c> has no format number today and is read by its keys; one written there by
        /// a newer build is honoured, so that build can say its file must not be read as this one's.
        /// Every key may be absent: a save that lost its files takes the shared folder again before
        /// anybody knows the player's name (<see cref="RacePlayerSettings"/>).
        /// </summary>
        internal static bool TryReadLocal(ConfigNode node, out RaceLocal local, out string reason)
        {
            local = null;
            if (node == null)
            {
                reason = RaceLinkCodec.ReasonNoNode;
                return false;
            }
            int format;
            if (HasValue(node, KeyRaceFormat) && !TryReadFormat(node, out format, out reason))
                return false;
            reason = null;
            var l = new RaceLocal { Look = -1 };
            if ((HasValue(node, KeyDisplayName) && !TryReadPlayerName(node, out l.DisplayName, out reason))
                || (HasValue(node, KeyLook) && !TryReadIndex(node, KeyLook, RaceSlots.LookCount, out l.Look, out reason))
                || !TryReadSuit(node, out l.Suit, out reason))
                return false;
            if (HasValue(node, KeySharedFolderPath))
                l.SharedFolderPath = node.GetValue(KeySharedFolderPath);
            if (HasValue(node, KeyLastSyncRealTime))
            {
                DateTime stamp;
                if (!TryReadStamp(node, KeyLastSyncRealTime, out stamp, out reason))
                    return false;
                l.LastSyncRealTime = node.GetValue(KeyLastSyncRealTime);
            }
            if (HasValue(node, KeyLastStandingDigest))
                l.LastStandingDigest = node.GetValue(KeyLastStandingDigest);
            if (HasValue(node, KeyFirstImportDone))
            {
                bool done;
                if (!RaceLinkCodec.TryReadBool(node, KeyFirstImportDone, out done, out reason))
                    return false;
                l.FirstImportDone = done;
            }
            if (HasValue(node, KeySaveFolder))
                l.SaveFolder = node.GetValue(KeySaveFolder);
            l.EndSoonTold = node.GetValue(KeyEndSoonTold);
            l.EndPassedTold = node.GetValue(KeyEndPassedTold);
            l.EndAsked = node.GetValue(KeyEndAsked);
            l.Show = node.GetNode(NodeShow);
            l.Told = node.GetNode(NodeTold);
            l.Moved = node.GetNode(NodeMoved);
            local = l;
            return true;
        }

        /// <summary>
        /// The ids of the rivals the player has hidden. Whoever has no row, or one that does not read, is
        /// shown. Never null.
        /// </summary>
        internal static HashSet<string> ReadHiddenRivals(ConfigNode show) => ReadOff(show, KeyShow);

        /// <summary>The same of the rivals whose filter button is off.</summary>
        internal static HashSet<string> ReadRivalsOffMap(ConfigNode show) => ReadOff(show, KeyOnMap);

        private static HashSet<string> ReadOff(ConfigNode show, string key)
        {
            var off = new HashSet<string>(StringComparer.Ordinal);
            if (show == null)
                return off;
            foreach (ConfigNode row in show.GetNodes(NodeShowRival))
            {
                string id, reason;
                bool on;
                if (TryReadId(row, RaceLinkCodec.KeyPlayerId, RaceIds.IsPlayerId, out id, out reason)
                    && RaceLinkCodec.TryReadBool(row, key, out on, out reason) && !on)
                    off.Add(id);
            }
            return off;
        }

        /// <summary>
        /// The space center <paramref name="playerId"/> moved to; -1 when he did not, or when the note is
        /// another player's or does not read: the race mark then stands as it is.
        /// </summary>
        internal static int ReadMovedSlot(ConfigNode moved, string playerId)
        {
            int slot;
            return moved != null && moved.GetValue(RaceLinkCodec.KeyPlayerId) == playerId
                && TryReadIndex(moved, RaceLinkCodec.KeySiteSlot, RaceSlots.SeatCount, out slot, out _) ? slot : -1;
        }

        internal static ConfigNode WriteMoved(string playerId, int slot)
        {
            var node = new ConfigNode(NodeMoved);
            node.AddValue(RaceLinkCodec.KeyPlayerId, playerId);
            node.AddValue(RaceLinkCodec.KeySiteSlot, Text(slot));
            return node;
        }

        internal static ConfigNode WriteRace(RaceManifest race)
        {
            var node = new ConfigNode();
            node.AddValue(KeyRaceFormat, Text(race.RaceFormat));
            node.AddValue(RaceLinkCodec.KeyRaceId, race.RaceId);
            node.AddValue(KeyName, race.Name);
            node.AddValue(KeyCreatedRealTime, RaceTimestamp.Format(race.CreatedRealTime));
            node.AddValue(RaceLinkCodec.KeyGameMode, race.GameMode);
            node.AddValue(RaceLinkCodec.KeyDifficultyDigest, race.DifficultyDigest);
            node.AddValue(RaceLinkCodec.KeyLadderId, race.LadderId);
            node.AddValue(RaceLinkCodec.KeyDateUnit, race.DateUnit);
            node.AddValue(RaceLinkCodec.KeyCalendar, race.Calendar);
            node.AddValue(RaceLinkCodec.KeyAlternateSites, Text(race.AlternateSites));
            if (race.EndRealTime.HasValue)
                node.AddValue(KeyEndRealTime, RaceTimestamp.Format(race.EndRealTime.Value));
            node.AddValue(KeyNoRetakes, Text(race.NoRetakes));
            node.AddValue(KeyTestGame, Text(race.TestGame));
            node.AddValue(RaceLinkCodec.KeySiteTableId, race.SiteTableId);
            RaceLinkCodec.WriteContent(node, race.ContentTableId, race.AllowUnscoredPlay);
            node.AddValue(KeyParsekVersion, race.ParsekVersion);
            race.Difficulty.CopyTo(node.AddNode(NodeDifficulty));
            ConfigNode sets = node.AddNode(NodePartSets);
            foreach (string set in race.PartSets)
                sets.AddValue(KeySet, set);
            race.ModList.CopyTo(node.AddNode(NodeModList));
            return node;
        }

        internal static bool TryReadSuit(ConfigNode node, out int? suit, out string reason)
        {
            suit = null;
            reason = null;
            if (!HasValue(node, KeySuit))
                return true;
            int read;
            if (!TryReadIndex(node, KeySuit, RaceSlots.LookCount, out read, out reason))
                return false;
            suit = read;
            return true;
        }

        internal static void WriteSuit(ConfigNode node, int look, int suit)
        {
            if (suit != look)
                node.AddValue(KeySuit, Text(suit));
        }

        internal static ConfigNode WritePlayer(PlayerManifest player)
        {
            var node = new ConfigNode();
            node.AddValue(KeyRaceFormat, Text(RaceFormat.Current));
            AddIfSet(node, RaceLinkCodec.KeyRaceId, player.RaceId);
            node.AddValue(RaceLinkCodec.KeyPlayerId, player.PlayerId);
            node.AddValue(KeyDisplayName, player.DisplayName);
            node.AddValue(KeyKind, KindHuman);
            node.AddValue(KeyLook, Text(player.Look));
            WriteSuit(node, player.Look, player.Suit);
            node.AddValue(RaceLinkCodec.KeySiteSlot, Text(player.SiteSlot));
            node.AddValue(KeyJoinedRealTime, RaceTimestamp.Format(player.JoinedRealTime));
            return node;
        }

        /// <summary>
        /// Everything a <see cref="RaceLocal"/> holds, then what the file being replaced,
        /// <paramref name="before"/>, holds that this build does not know: a rewrite drops nothing
        /// another writer put there.
        /// </summary>
        internal static ConfigNode WriteLocal(RaceLocal local, ConfigNode before = null)
        {
            var node = new ConfigNode();
            AddIfSet(node, KeySharedFolderPath, local.SharedFolderPath);
            AddIfSet(node, KeyDisplayName, local.DisplayName);
            if (local.Look >= 0)
                node.AddValue(KeyLook, Text(local.Look));
            if (local.Suit.HasValue)
                WriteSuit(node, local.Look, local.Suit.Value);
            AddIfSet(node, KeyLastSyncRealTime, local.LastSyncRealTime);
            AddIfSet(node, KeyLastStandingDigest, local.LastStandingDigest);
            if (local.FirstImportDone.HasValue)
                node.AddValue(KeyFirstImportDone, Text(local.FirstImportDone.Value));
            AddIfSet(node, KeySaveFolder, local.SaveFolder);
            AddIfSet(node, KeyEndSoonTold, local.EndSoonTold);
            AddIfSet(node, KeyEndPassedTold, local.EndPassedTold);
            AddIfSet(node, KeyEndAsked, local.EndAsked);
            if (local.Show != null)
                local.Show.CopyTo(node.AddNode(NodeShow));
            if (local.Told != null)
                local.Told.CopyTo(node.AddNode(NodeTold));
            if (local.Moved != null)
                local.Moved.CopyTo(node.AddNode(NodeMoved));
            if (before != null)
            {
                foreach (ConfigNode.Value value in before.values)
                    if (Array.IndexOf(LocalKeys, value.name) < 0)
                        node.AddValue(value.name, value.value);
                foreach (ConfigNode child in before.nodes)
                    if (child.name != NodeShow && child.name != NodeTold && child.name != NodeMoved)
                        child.CopyTo(node.AddNode(child.name));
            }
            return node;
        }

        private static void AddIfSet(ConfigNode node, string key, string value)
        {
            if (value != null)
                node.AddValue(key, value);
        }

        private static string Text(int value)
        {
            return value.ToString(CultureInfo.InvariantCulture);
        }

        private static string Text(bool value)
        {
            return value ? "True" : "False";
        }

        private static bool TryReadFormat(ConfigNode node, out int format, out string reason)
        {
            format = 0;
            if (node == null)
            {
                reason = RaceLinkCodec.ReasonNoNode;
                return false;
            }
            if (!RaceLinkCodec.TryReadInt(node, KeyRaceFormat, out format, out reason))
                return false;
            RaceFormatClass formatClass = RaceFormat.Classify(format, RaceFormat.Current);
            if (formatClass == RaceFormatClass.Newer)
            {
                reason = RaceLinkCodec.ReasonFormatNewer;
                return false;
            }
            if (formatClass != RaceFormatClass.Current)
            {
                reason = RaceLinkCodec.ReasonFormatOlder;
                return false;
            }
            return true;
        }

        private static bool TryReadId(ConfigNode node, string key, Func<string, bool> isId, out string id, out string reason)
        {
            return RaceLinkCodec.TryReadString(node, key, out id, out reason)
                && (isId(id) || Bad(key, out reason));
        }

        /// <summary>A longer name than a game may have is a damaged or made-up file.</summary>
        private static bool TryReadGameName(ConfigNode node, string key, out string name, out string reason)
        {
            if (!RaceLinkCodec.TryReadString(node, key, out name, out reason))
                return false;
            name = name.Trim();
            return name.Length <= RaceText.MaxGameNameLength || Bad(key, out reason);
        }

        /// <summary>
        /// The one reader of a player's name: every file that carries one goes through it. A longer name
        /// than a new one may be was allowed until 2026-12-23, so it is cut here and never refused.
        /// </summary>
        internal static bool TryReadPlayerName(ConfigNode node, out string name, out string reason)
        {
            if (!RaceLinkCodec.TryReadString(node, KeyDisplayName, out name, out reason))
                return false;
            name = RaceNames.Cut(name.Trim(), RaceText.MaxPlayerNameLength);
            return true;
        }

        internal static bool TryReadIndex(ConfigNode node, string key, int count, out int value, out string reason)
        {
            return RaceLinkCodec.TryReadInt(node, key, out value, out reason)
                && ((value >= 0 && value < count) || Bad(key, out reason));
        }

        private static bool TryReadStamp(ConfigNode node, string key, out DateTime utc, out string reason)
        {
            utc = default(DateTime);
            string text;
            return RaceLinkCodec.TryReadString(node, key, out text, out reason)
                && (RaceTimestamp.TryParse(text, out utc) || Bad(key, out reason));
        }

        private static bool HasValue(ConfigNode node, string key)
        {
            string text = node.GetValue(key);
            return text != null && text.Trim().Length > 0;
        }

        private static bool Bad(string key, out string reason)
        {
            reason = RaceLinkCodec.BadValuePrefix + key;
            return false;
        }
    }
}
