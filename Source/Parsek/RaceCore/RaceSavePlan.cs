using System;
using System.Collections.Generic;
using System.Globalization;

namespace Parsek
{
    /// <summary>
    /// A race save about to be made: the mark, the save's name and the bytes of its local files,
    /// and what of them goes to the shared folder. <see cref="RaceCreatePlan"/> makes the race too,
    /// <see cref="RaceJoinPlan"/> takes a seat in one.
    /// </summary>
    internal abstract class RaceSavePlan
    {
        internal readonly RaceLink Link;
        internal readonly string SaveName;
        internal readonly string SharedFolderPath;
        internal readonly int Look, Suit;
        internal byte[] RaceFile;
        /// <summary>The game's own content table (<see cref="RaceGameTable"/>); null when it uses a shipped one.</summary>
        internal byte[] ContentFile;
        internal byte[] PlayerFile;
        internal byte[] LocalFile;

        protected RaceSavePlan(RaceLink link, string saveName, string sharedFolderPath, int look, int suit)
        {
            Link = link;
            SaveName = saveName;
            SharedFolderPath = sharedFolderPath;
            Look = look;
            Suit = suit;
        }

        /// <summary>The first word of this plan's log lines.</summary>
        internal abstract string Action { get; }

        /// <summary>What the log line of a finished setup adds, a space in front.</summary>
        internal virtual string LogTail => "";

        /// <summary>The files written to the shared folder once the save is whole, in order: relative path and bytes.</summary>
        internal abstract KeyValuePair<string, byte[]>[] SharedFiles { get; }

        /// <summary>
        /// Asked right after <see cref="SharedFiles"/> are written and before the game starts. False
        /// when somebody who joined at the same moment has the seat.
        /// </summary>
        internal virtual bool HasSeat(IRaceSharedFolder shared)
        {
            return true;
        }

        /// <summary>This player's record in the shared folder.</summary>
        internal string SharedPlayerPath =>
            RacePaths.SharedPlayers + "/" + Link.PlayerId + "/" + RaceManifestCodec.PlayerFileName;

        protected static RaceLink BuildLink(RaceManifest race, PlayerManifest player, string[] partSets)
        {
            return new RaceLink(RaceFormat.LinkCurrent, race.RaceId, player.PlayerId, player.SiteSlot,
                race.SiteTableId, race.LadderId, race.DateUnit, race.Calendar, race.AlternateSites,
                race.GameMode, race.DifficultyDigest, partSets,
                race.ContentTableId, race.AllowUnscoredPlay);
        }

        /// <summary>Null when the typed location can be opened and kept in <c>local.cfg</c>, else a <see cref="RaceSetupReasons"/> token.</summary>
        /// <param name="folder">The corrected path (<see cref="CleanFolderPath"/>), the only one to open or to keep.</param>
        internal static string CheckFolderPath(string typed, out string folder)
        {
            folder = CleanFolderPath(typed);
            // First: the path rules refuse a brace too, and this reason says what to change.
            if (!RaceNames.FitsCfgValue(folder))
                return RaceSetupReasons.FolderCharacters;
            return RacePathRules.CheckRoot(folder) ? null : RaceSetupReasons.FolderPathUnsafe;
        }

        // Straight and curly, also the low ones that open a quotation in German or Romanian.
        private const string DoubleQuotes = "\"\u201C\u201D\u201E\u201F", SingleQuotes = "'\u2018\u2019\u201A\u201B";
        private const string FileUrl = "file:";
        private static readonly char[] Separators = { '/', '\\' };

        /// <summary>
        /// The path in what a player pasted (owner, 2026-12-26: "string should auto correct"): without blanks, line
        /// breaks and invisible characters around it, one pair of quotes (Windows' "Copy as path" adds them), the
        /// start of a link (<see cref="FromLink"/>) and separators at its end. A link's <c>%20</c> is a space; in any other path it is
        /// part of a folder's name. What is still no path stays wrong, for <see cref="CheckFolderPath"/> to refuse.
        /// </summary>
        internal static string CleanFolderPath(string typed)
        {
            string path = TrimAround(typed ?? "");
            if (path.Length > 1 && (IsPair(DoubleQuotes, path) || IsPair(SingleQuotes, path)))
                path = TrimAround(path.Substring(1, path.Length - 2));
            if (path.StartsWith(FileUrl, StringComparison.OrdinalIgnoreCase))
                path = FromLink(path);
            // The separator of a drive's or a file system's root is no end to cut.
            int end = path.Length, root = HasDrive(path) ? 3 : 1;
            while (end > root && (path[end - 1] == '\\' || path[end - 1] == '/'))
                end--;
            return path.Substring(0, end);
        }

        /// <summary>
        /// The path a <c>file:</c> link names. Programs write a folder of the network with its computer as the link's host
        /// (<c>file://nas/race</c>) or with an empty host before it (<c>file:////nas/race</c>, <c>file:///\\nas\race</c>).
        /// </summary>
        private static string FromLink(string link)
        {
            string path = Uri.UnescapeDataString(link.Substring(FileUrl.Length));
            if (Leading(path) >= 2)
            {
                int end = path.IndexOfAny(Separators, 2);
                string host = path.Substring(2, (end < 0 ? path.Length : end) - 2);
                if (host.Length == 0 || host.Equals("localhost", StringComparison.OrdinalIgnoreCase))
                    path = path.Substring(2 + host.Length);
            }
            int leading = Leading(path);
            string rest = TrimAround(path.Substring(leading));
            if (rest.Length == 0)
                return "";
            if (HasDrive(rest))
                return rest.Replace('/', '\\');
            return leading >= 2 ? "\\\\" + rest.Replace('/', '\\') : leading == 1 ? "/" + rest : link;
        }

        private static int Leading(string path)
        {
            return path.Length - path.TrimStart(Separators).Length;
        }

        private static bool IsPair(string quotes, string text)
        {
            return quotes.IndexOf(text[0]) >= 0 && quotes.IndexOf(text[text.Length - 1]) >= 0;
        }

        private static bool HasDrive(string path)
        {
            return path.Length > 1 && path[1] == ':';
        }

        /// <summary>Also a direction mark, which Windows puts before a path copied from a file's properties.</summary>
        private static string TrimAround(string text)
        {
            int start = 0, end = text.Length;
            while (start < end && IsAround(text[start]))
                start++;
            while (end > start && IsAround(text[end - 1]))
                end--;
            return text.Substring(start, end - start);
        }

        private static bool IsAround(char c)
        {
            return char.IsWhiteSpace(c) || CharUnicodeInfo.GetUnicodeCategory(c) == UnicodeCategory.Format;
        }

        /// <summary>The longest name the save may have; false when none fits, or not the one asked for.</summary>
        protected static bool TryGetSaveNameBudget(RaceInstall install, string asked, out int budget)
        {
            budget = RaceFolderCheck.SaveNameBudget(install.SavesRootLength);
            return budget >= Math.Max(RaceFolderCheck.MinSaveNameLength, (asked ?? "").Length);
        }

        protected bool TryFormatPlayer(PlayerManifest player, out string reason)
        {
            ConfigNode node;
            PlayerManifest back;
            string why;
            bool ok = TryFormat(RaceManifestCodec.WritePlayer(player), out PlayerFile, out node, out why)
                && RaceManifestCodec.TryReadPlayer(node, out back, out why)
                && IsSame(RaceManifestCodec.KeyDisplayName, player.DisplayName, back.DisplayName, out why);
            reason = ok ? null : NotReadable(RaceManifestCodec.PlayerFileName, why);
            return ok;
        }

        protected bool TryFormatLocal(RaceLocal local, out string reason)
        {
            return TryFormatLocal(local, out LocalFile, out reason);
        }

        /// <summary>The bytes of <c>local.cfg</c>, once they read back as what was written; else a <see cref="RaceSetupReasons"/> reason.</summary>
        /// <param name="before">The file they replace, whose unknown keys stay.</param>
        internal static bool TryFormatLocal(RaceLocal local, out byte[] bytes, out string reason, ConfigNode before = null)
        {
            ConfigNode node;
            RaceLocal back;
            string why;
            bool ok = TryFormat(RaceManifestCodec.WriteLocal(local, before), out bytes, out node, out why)
                && RaceManifestCodec.TryReadLocal(node, out back, out why)
                && IsSame(RaceManifestCodec.KeyDisplayName, local.DisplayName, back.DisplayName, out why)
                && IsSame(RaceManifestCodec.KeySharedFolderPath, local.SharedFolderPath, back.SharedFolderPath, out why);
            reason = ok ? null : NotReadable(RaceManifestCodec.LocalFileName, why);
            return ok;
        }

        protected static bool TryFormat(ConfigNode contents, out byte[] bytes, out ConfigNode back, out string reason)
        {
            back = null;
            return RaceCfgText.TryFormat(contents, out bytes, out reason)
                && RaceCfgText.TryParse(bytes, out back, out reason);
        }

        internal static bool IsSame(string key, string written, string back, out string reason)
        {
            reason = string.Equals(written, back, StringComparison.Ordinal) ? null : "differs:" + key;
            return reason == null;
        }

        protected static string NotReadable(string file, string why)
        {
            return RaceSetupReasons.With(RaceSetupReasons.FileNotReadable, file + ":" + why);
        }

        protected static bool Refuse(string why, out string reason)
        {
            reason = why;
            return false;
        }
    }
}
