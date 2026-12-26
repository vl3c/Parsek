using System;
using System.Globalization;

namespace Parsek
{
    /// <summary>
    /// The race mark (design 6.1): the identity and the choices of a race save that never change
    /// after the save is created, so every kind of load takes them from the loaded save as is. One can:
    /// the space center, once, before the player's first launch (<see cref="RaceSession.MarkNow"/>).
    /// It lives in the node of its own scenario module (<see cref="RaceFormat.ScenarioModuleName"/>),
    /// never in the PARSEK node. The display name and the look are NOT here: they are cosmetic,
    /// may change, and live in player.cfg and local.cfg.
    /// </summary>
    internal sealed class RaceLink
    {
        internal readonly int RaceLinkFormat;
        internal readonly string RaceId;
        internal readonly string PlayerId;
        internal readonly int SiteSlot;
        internal readonly string SiteTableId;
        internal readonly string LadderId;
        internal readonly string DateUnit;
        internal readonly string Calendar;
        internal readonly bool AlternateSites;
        internal readonly string GameMode;
        internal readonly string DifficultyDigest;
        /// <summary>The counted part sets beside the base one, as the race file lists them.</summary>
        internal readonly string[] PartSets;
        /// <summary>The race content table of the race; null: it is compared with none.</summary>
        internal readonly string ContentTableId;
        internal readonly bool AllowUnscoredPlay;
        /// <summary>The creator's switch: whether a player may practise with KSP's teleports (teleport test mode).</summary>
        internal readonly bool AllowTeleportTest;

        internal RaceLink(int raceLinkFormat, string raceId, string playerId, int siteSlot,
            string siteTableId, string ladderId, string dateUnit, string calendar,
            bool alternateSites, string gameMode, string difficultyDigest, string[] partSets,
            string contentTableId = null, bool allowUnscoredPlay = true, bool allowTeleportTest = true)
        {
            RaceLinkFormat = raceLinkFormat;
            RaceId = raceId;
            PlayerId = playerId;
            SiteSlot = siteSlot;
            SiteTableId = siteTableId;
            LadderId = ladderId;
            DateUnit = dateUnit;
            Calendar = calendar;
            AlternateSites = alternateSites;
            GameMode = gameMode;
            DifficultyDigest = difficultyDigest;
            PartSets = partSets;
            ContentTableId = contentTableId;
            AllowUnscoredPlay = allowUnscoredPlay;
            AllowTeleportTest = allowTeleportTest;
        }
    }

    /// <summary>
    /// Reads the race mark from its scenario node and writes a new one. Numbers and bools parse
    /// invariantly; keys this build does not know are ignored on read (the scenario keeps the whole
    /// node verbatim, so they survive a save, and of a loaded mark only the space center is ever
    /// written again, by <see cref="WithSlot"/>).
    /// </summary>
    internal static class RaceLinkCodec
    {
        internal const string KeyRaceLinkFormat = "raceLinkFormat";
        internal const string KeyRaceId = "raceId";
        internal const string KeyPlayerId = "playerId";
        internal const string KeySiteSlot = "siteSlot";
        internal const string KeySiteTableId = "siteTableId";
        internal const string KeyLadderId = "ladderId";
        internal const string KeyDateUnit = "dateUnit";
        internal const string KeyCalendar = "calendar";
        internal const string KeyAlternateSites = "alternateSites";
        internal const string KeyGameMode = "gameMode";
        internal const string KeyDifficultyDigest = "difficultyDigest";
        /// <summary>Optional: absent or blank counts the base game's parts only.</summary>
        internal const string KeyPartSets = "partSets";
        private const char PartSetSeparator = ',';
        /// <summary>Optional, here and in the race file: absent, the race is compared with no table.</summary>
        internal const string KeyContentTableId = "contentTableId";
        /// <summary>Optional, here and in the race file: absent, it is allowed.</summary>
        internal const string KeyAllowUnscoredPlay = "allowUnscoredPlay";
        /// <summary>Optional, here and in the race file: absent, it is allowed. Written only when it is not.</summary>
        internal const string KeyAllowTeleportTest = "allowTeleportTest";

        /// <summary>Seats are always four (design 7.3): slots 0 to 3.</summary>
        internal const int MaxSiteSlot = 3;

        internal const string ReasonNoNode = "no-node";
        internal const string ReasonFormatNewer = "format-newer";
        internal const string ReasonFormatOlder = "format-older";
        internal const string MissingPrefix = "missing:";
        internal const string BadValuePrefix = "bad-value:";

        /// <summary>
        /// Pure: parses <paramref name="node"/> into a link. False with a reason when it does not
        /// read: <c>no-node</c>; <c>missing:&lt;key&gt;</c> for an absent or empty required key;
        /// <c>bad-value:&lt;key&gt;</c> for a number or bool that does not parse or a slot outside
        /// 0..3; <c>format-newer</c> / <c>format-older</c> for a <c>raceLinkFormat</c> this build
        /// does not read. The format is classified first, so a mark from a newer build reads
        /// <c>format-newer</c> whatever else it carries.
        /// </summary>
        internal static bool TryRead(ConfigNode node, out RaceLink link, out string reason)
        {
            link = null;
            if (node == null)
            {
                reason = ReasonNoNode;
                return false;
            }

            int format;
            if (!TryReadInt(node, KeyRaceLinkFormat, out format, out reason))
                return false;
            RaceFormatClass formatClass = RaceFormat.Classify(format, RaceFormat.LinkCurrent);
            if (formatClass == RaceFormatClass.Newer)
            {
                reason = ReasonFormatNewer;
                return false;
            }
            // No upgrade step exists while LinkCurrent equals the baseline; a bump adds its step
            // and reads an Upgradable mark through it here.
            if (formatClass != RaceFormatClass.Current)
            {
                reason = ReasonFormatOlder;
                return false;
            }

            string raceId, playerId, siteTableId, ladderId, dateUnit, calendar, gameMode, digest;
            int siteSlot;
            bool alternateSites;
            if (!TryReadString(node, KeyRaceId, out raceId, out reason)
                || !TryReadString(node, KeyPlayerId, out playerId, out reason)
                || !TryReadInt(node, KeySiteSlot, out siteSlot, out reason)
                || !TryReadString(node, KeySiteTableId, out siteTableId, out reason)
                || !TryReadString(node, KeyLadderId, out ladderId, out reason)
                || !TryReadString(node, KeyDateUnit, out dateUnit, out reason)
                || !TryReadString(node, KeyCalendar, out calendar, out reason)
                || !TryReadBool(node, KeyAlternateSites, out alternateSites, out reason)
                || !TryReadString(node, KeyGameMode, out gameMode, out reason)
                || !TryReadString(node, KeyDifficultyDigest, out digest, out reason))
                return false;
            if (siteSlot < 0 || siteSlot > MaxSiteSlot)
            {
                reason = BadValuePrefix + KeySiteSlot;
                return false;
            }

            string contentTableId;
            bool allowUnscoredPlay, allowTeleportTest;
            if (!TryReadContent(node, out contentTableId, out allowUnscoredPlay, out reason)
                || !TryReadTeleport(node, out allowTeleportTest, out reason))
                return false;

            link = new RaceLink(format, raceId, playerId, siteSlot, siteTableId, ladderId,
                dateUnit, calendar, alternateSites, gameMode, digest,
                (node.GetValue(KeyPartSets) ?? "").Split(new[] { PartSetSeparator, ' ' }, StringSplitOptions.RemoveEmptyEntries),
                contentTableId, allowUnscoredPlay, allowTeleportTest);
            reason = null;
            return true;
        }

        /// <summary>Adds the mark's keys to the node of a new race scenario.</summary>
        internal static void Write(ConfigNode node, RaceLink link)
        {
            node.AddValue(KeyRaceLinkFormat, link.RaceLinkFormat.ToString(CultureInfo.InvariantCulture));
            node.AddValue(KeyRaceId, link.RaceId);
            node.AddValue(KeyPlayerId, link.PlayerId);
            node.AddValue(KeySiteSlot, link.SiteSlot.ToString(CultureInfo.InvariantCulture));
            node.AddValue(KeySiteTableId, link.SiteTableId);
            node.AddValue(KeyLadderId, link.LadderId);
            node.AddValue(KeyDateUnit, link.DateUnit);
            node.AddValue(KeyCalendar, link.Calendar);
            node.AddValue(KeyAlternateSites, link.AlternateSites ? "True" : "False");
            node.AddValue(KeyPartSets, string.Join(PartSetSeparator.ToString(), link.PartSets));
            WriteContent(node, link.ContentTableId, link.AllowUnscoredPlay);
            WriteTeleport(node, link.AllowTeleportTest);
            node.AddValue(KeyGameMode, link.GameMode);
            node.AddValue(KeyDifficultyDigest, link.DifficultyDigest);
        }

        /// <summary>A copy of a mark's node with another space center; all else in it stays as it is.</summary>
        internal static ConfigNode WithSlot(ConfigNode node, int slot)
        {
            ConfigNode moved = node.CreateCopy();
            moved.SetValue(KeySiteSlot, slot.ToString(CultureInfo.InvariantCulture));
            return moved;
        }

        /// <summary>The two content keys, spelled alike in the mark and in the race file.</summary>
        internal static bool TryReadContent(ConfigNode node, out string contentTableId, out bool allowUnscoredPlay, out string reason)
        {
            TryReadString(node, KeyContentTableId, out contentTableId, out reason);
            reason = null;
            allowUnscoredPlay = true;
            return node.GetValue(KeyAllowUnscoredPlay) == null
                || TryReadBool(node, KeyAllowUnscoredPlay, out allowUnscoredPlay, out reason);
        }

        internal static void WriteContent(ConfigNode node, string contentTableId, bool allowUnscoredPlay)
        {
            if (contentTableId != null)
                node.AddValue(KeyContentTableId, contentTableId);
            node.AddValue(KeyAllowUnscoredPlay, allowUnscoredPlay ? "True" : "False");
        }

        /// <summary>The teleport switch, spelled alike in the mark and in the race file.</summary>
        internal static bool TryReadTeleport(ConfigNode node, out bool allowTeleportTest, out string reason)
        {
            reason = null;
            allowTeleportTest = true;
            return node.GetValue(KeyAllowTeleportTest) == null
                || TryReadBool(node, KeyAllowTeleportTest, out allowTeleportTest, out reason);
        }

        internal static void WriteTeleport(ConfigNode node, bool allowTeleportTest)
        {
            if (!allowTeleportTest)
                node.AddValue(KeyAllowTeleportTest, "False");
        }

        /// <summary>A required key: false with <c>missing:&lt;key&gt;</c> when absent or blank. The race's other codecs read through these three too.</summary>
        internal static bool TryReadString(ConfigNode node, string key, out string value, out string reason)
        {
            value = node.GetValue(key);
            if (string.IsNullOrEmpty(value) || value.Trim().Length == 0)
            {
                value = null;
                reason = MissingPrefix + key;
                return false;
            }
            reason = null;
            return true;
        }

        internal static bool TryReadInt(ConfigNode node, string key, out int value, out string reason)
        {
            value = 0;
            string text;
            if (!TryReadString(node, key, out text, out reason))
                return false;
            if (!int.TryParse(text.Trim(), NumberStyles.Integer, CultureInfo.InvariantCulture, out value))
            {
                reason = BadValuePrefix + key;
                return false;
            }
            return true;
        }

        internal static bool TryReadBool(ConfigNode node, string key, out bool value, out string reason)
        {
            value = false;
            string text;
            if (!TryReadString(node, key, out text, out reason))
                return false;
            if (!bool.TryParse(text.Trim(), out value))
            {
                reason = BadValuePrefix + key;
                return false;
            }
            return true;
        }
    }
}
