using System;
using System.Collections.Generic;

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
        internal readonly int Look;
        internal byte[] RaceFile;
        /// <summary>The game's own content table (<see cref="RaceGameTable"/>); null when it uses a shipped one.</summary>
        internal byte[] ContentFile;
        internal byte[] PlayerFile;
        internal byte[] LocalFile;

        protected RaceSavePlan(RaceLink link, string saveName, string sharedFolderPath, int look)
        {
            Link = link;
            SaveName = saveName;
            SharedFolderPath = sharedFolderPath;
            Look = look;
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
                race.ContentTableId, race.AllowUnscoredPlay, race.AllowTeleportTest);
        }

        /// <summary>Null when the typed location can be opened and kept in <c>local.cfg</c>, else a <see cref="RaceSetupReasons"/> token.</summary>
        internal static string CheckFolderPath(string typed, out string folder)
        {
            folder = (typed ?? "").Trim();
            // First: the path rules refuse a brace too, and this reason says what to change.
            if (!RaceNames.FitsCfgValue(folder))
                return RaceSetupReasons.FolderCharacters;
            return RacePathRules.CheckRoot(folder) ? null : RaceSetupReasons.FolderPathUnsafe;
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
