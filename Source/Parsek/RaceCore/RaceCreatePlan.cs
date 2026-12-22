using System;
using System.Collections.Generic;

namespace Parsek
{
    /// <summary>What the creator of a race chose, as typed (design 7.2). The mode and the difficulty come beside it.</summary>
    internal sealed class RaceCreateRequest
    {
        internal string RaceName;
        internal string DisplayName;
        internal int Look;
        internal string SharedFolderPath;
        internal bool AlternateSites;
        /// <summary>Null: the sets this install has (owner, 2026-12-22).</summary>
        internal string[] PartSets;
        /// <summary>UTC; null: the race never ends.</summary>
        internal DateTime? EndRealTime;
        internal bool NoRetakes;
        /// <summary>Null: made from the two names. The automation seam names it in advance.</summary>
        internal string SaveName;
    }

    /// <summary>What a race takes from the creator's install and game.</summary>
    internal sealed class RaceInstall
    {
        internal DateTime UtcNow;
        internal string GameMode;
        /// <summary>The <see cref="RaceDifficulty"/> keys with their values, in order.</summary>
        internal ConfigNode Difficulty;
        internal string[] PartSets;
        internal bool KerbinDays;
        internal string ParsekVersion;
        internal ConfigNode ModList;
        /// <summary>Characters in the full path of the <c>saves</c> folder.</summary>
        internal int SavesRootLength;
    }

    /// <summary>
    /// A race about to be made, checked and complete: the mark, the save's name and the bytes of its
    /// three files. Building it touches no file, and nothing is written before one exists.
    /// </summary>
    internal sealed class RaceCreatePlan
    {
        internal readonly RaceLink Link;
        internal readonly string SaveName;
        internal readonly string SharedFolderPath;
        internal readonly int Look;
        internal byte[] RaceFile;
        internal byte[] PlayerFile;
        internal byte[] LocalFile;

        private RaceCreatePlan(RaceLink link, string saveName, string sharedFolderPath, int look)
        {
            Link = link;
            SaveName = saveName;
            SharedFolderPath = sharedFolderPath;
            Look = look;
        }

        /// <summary>This player's record in the shared folder.</summary>
        internal string SharedPlayerPath =>
            RacePlayerFolders.DirectoryName + "/" + Link.PlayerId + "/" + RaceManifestCodec.PlayerFileName;

        /// <summary>False with a <see cref="RaceSetupReasons"/> reason.</summary>
        internal static bool TryBuild(RaceCreateRequest request, RaceInstall install, out RaceCreatePlan plan, out string reason)
        {
            plan = null;
            string raceName, displayName;
            string[] partSets;
            string bad = RaceNames.Check(request.RaceName, out raceName);
            if (bad != null)
                return Refuse(RaceSetupReasons.RaceNamePrefix + bad, out reason);
            bad = RaceNames.Check(request.DisplayName, out displayName);
            if (bad != null)
                return Refuse(RaceSetupReasons.DisplayNamePrefix + bad, out reason);
            if (request.Look < 0 || request.Look >= RaceSlots.LookCount)
                return Refuse(RaceSetupReasons.LookInvalid, out reason);
            if (request.EndRealTime <= install.UtcNow)
                return Refuse(RaceSetupReasons.EndDatePast, out reason);
            if (!RacePartSets.TryOrder((ICollection<string>)request.PartSets ?? install.PartSets, out partSets))
                return Refuse(RaceSetupReasons.PartSetUnknown, out reason);
            string folder = (request.SharedFolderPath ?? "").Trim();
            // First: the path rules refuse a brace too, and this reason says what to change.
            if (!RaceNames.FitsCfgValue(folder))
                return Refuse(RaceSetupReasons.FolderCharacters, out reason);
            if (!RacePathRules.CheckRoot(folder))
                return Refuse(RaceSetupReasons.FolderPathUnsafe, out reason);

            var race = new RaceManifest
            {
                RaceFormat = RaceFormat.Current,
                RaceId = RaceIds.NewRaceId(),
                Name = raceName,
                CreatedRealTime = install.UtcNow,
                GameMode = install.GameMode,
                Difficulty = install.Difficulty,
                DifficultyDigest = RaceDifficulty.Digest(install.Difficulty),
                LadderId = RaceFormat.LadderStandard1,
                DateUnit = RaceFormat.DateUnitSecond,
                Calendar = install.KerbinDays ? RaceCalendar.Kerbin : RaceCalendar.Earth,
                AlternateSites = request.AlternateSites,
                EndRealTime = request.EndRealTime,
                NoRetakes = request.NoRetakes,
                SiteTableId = RaceFormat.SiteTableKerbinEquator1,
                PartSets = partSets,
                ParsekVersion = install.ParsekVersion,
                ModList = install.ModList,
            };
            bad = RaceInstallCheck.Check(race, Array.IndexOf(install.PartSets, RacePartSets.MakingHistory) >= 0);
            if (bad != null)
                return Refuse(bad, out reason);

            int budget = RaceFolderCheck.SaveNameBudget(install.SavesRootLength);
            if (budget < Math.Max(RaceFolderCheck.MinSaveNameLength, (request.SaveName ?? "").Length))
                return Refuse(RaceSetupReasons.SavePathTooLong, out reason);

            // The creator has the first seat: the stock space center.
            var player = new PlayerManifest(RaceIds.NewPlayerId(), displayName, request.Look, 0, install.UtcNow, race.RaceId);
            var link = new RaceLink(RaceFormat.LinkCurrent, race.RaceId, player.PlayerId, player.SiteSlot,
                race.SiteTableId, race.LadderId, race.DateUnit, race.Calendar, race.AlternateSites,
                race.GameMode, race.DifficultyDigest, partSets);
            var local = new RaceLocal { SharedFolderPath = folder, DisplayName = displayName, Look = request.Look };
            var built = new RaceCreatePlan(link,
                request.SaveName ?? RaceNames.BuildSaveName(raceName, displayName, budget), folder, request.Look);

            // Each file has to read back through the codec every player's game uses, and say the same.
            ConfigNode node;
            RaceManifest raceBack;
            PlayerManifest playerBack;
            RaceLocal localBack;
            string why;
            if (!TryFormat(RaceManifestCodec.WriteRace(race), out built.RaceFile, out node, out why)
                || !RaceManifestCodec.TryReadRace(node, out raceBack, out why)
                || !IsSame(RaceManifestCodec.KeyName, raceName, raceBack.Name, out why))
                return Refuse(NotReadable(RaceManifestCodec.RaceFileName, why), out reason);
            if (!TryFormat(RaceManifestCodec.WritePlayer(player), out built.PlayerFile, out node, out why)
                || !RaceManifestCodec.TryReadPlayer(node, out playerBack, out why)
                || !IsSame(RaceManifestCodec.KeyDisplayName, displayName, playerBack.DisplayName, out why))
                return Refuse(NotReadable(RaceManifestCodec.PlayerFileName, why), out reason);
            if (!TryFormat(RaceManifestCodec.WriteLocal(local), out built.LocalFile, out node, out why)
                || !RaceManifestCodec.TryReadLocal(node, out localBack, out why)
                || !IsSame(RaceManifestCodec.KeyDisplayName, displayName, localBack.DisplayName, out why)
                || !IsSame(RaceManifestCodec.KeySharedFolderPath, folder, localBack.SharedFolderPath, out why))
                return Refuse(NotReadable(RaceManifestCodec.LocalFileName, why), out reason);
            plan = built;
            reason = null;
            return true;
        }

        private static bool TryFormat(ConfigNode contents, out byte[] bytes, out ConfigNode back, out string reason)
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

        private static string NotReadable(string file, string why)
        {
            return RaceSetupReasons.With(RaceSetupReasons.FileNotReadable, file + ":" + why);
        }

        private static bool Refuse(string why, out string reason)
        {
            reason = why;
            return false;
        }
    }
}
