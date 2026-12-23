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
        /// <summary>Whether a game that differs from the race content table may play, without scoring (design 7.2).</summary>
        internal bool AllowUnscoredPlay = true;

        /// <summary>Set by the automation seam and by nothing a player can reach (design 7.12).</summary>
        internal bool TestGame { get; set; }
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
        /// <summary>What the creator's game counts days in (<c>ParsekTimeFormat.Calendar</c>).</summary>
        internal GameCalendar Calendar;
        /// <summary>How Kerbin differs from stock's; null: it does not.</summary>
        internal string KerbinDifference;
        internal string ParsekVersion;
        internal ConfigNode ModList;
        /// <summary>Characters in the full path of the <c>saves</c> folder.</summary>
        internal int SavesRootLength;
    }

    /// <summary>
    /// A race about to be made, checked and complete. Building it touches no file, and nothing is
    /// written before one exists.
    /// </summary>
    internal sealed class RaceCreatePlan : RaceSavePlan
    {
        private readonly bool testGame;

        private RaceCreatePlan(RaceLink link, string saveName, string sharedFolderPath, int look, bool testGame)
            : base(link, saveName, sharedFolderPath, look)
        {
            this.testGame = testGame;
        }

        internal override string Action => "Create";

        internal override string LogTail => " testGame=" + (testGame ? "true" : "false");

        // race.cfg last: it is what makes the folder a race.
        internal override KeyValuePair<string, byte[]>[] SharedFiles => new[]
        {
            new KeyValuePair<string, byte[]>(SharedPlayerPath, PlayerFile),
            new KeyValuePair<string, byte[]>(RaceManifestCodec.RaceFileName, RaceFile),
        };

        /// <summary>False with a <see cref="RaceSetupReasons"/> reason.</summary>
        internal static bool TryBuild(RaceCreateRequest request, RaceInstall install, out RaceCreatePlan plan, out string reason)
        {
            plan = null;
            string raceName, displayName;
            string[] partSets;
            string bad = RaceNames.CheckGame(request.RaceName, out raceName);
            if (bad != null)
                return Refuse(RaceSetupReasons.RaceNamePrefix + bad, out reason);
            bad = RaceNames.CheckPlayer(request.DisplayName, out displayName);
            if (bad != null)
                return Refuse(RaceSetupReasons.DisplayNamePrefix + bad, out reason);
            if (request.Look < 0 || request.Look >= RaceSlots.LookCount)
                return Refuse(RaceSetupReasons.LookInvalid, out reason);
            if (request.EndRealTime <= install.UtcNow)
                return Refuse(RaceSetupReasons.EndDatePast, out reason);
            if (!RacePartSets.TryOrder((ICollection<string>)request.PartSets ?? install.PartSets, out partSets))
                return Refuse(RaceSetupReasons.PartSetUnknown, out reason);
            string folder;
            bad = CheckFolderPath(request.SharedFolderPath, out folder);
            if (bad != null)
                return Refuse(bad, out reason);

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
                Calendar = RaceCalendar.Write(install.Calendar),
                AlternateSites = request.AlternateSites,
                EndRealTime = request.EndRealTime,
                NoRetakes = request.NoRetakes,
                TestGame = request.TestGame,
                SiteTableId = RaceFormat.SiteTableKerbinEquator1,
                PartSets = partSets,
                ContentTableId = RaceContentTables.CurrentId,
                AllowUnscoredPlay = request.AllowUnscoredPlay,
                ParsekVersion = install.ParsekVersion,
                ModList = install.ModList,
            };
            bad = RaceInstallCheck.Check(race, install);
            if (bad != null)
                return Refuse(bad, out reason);

            int budget;
            if (!TryGetSaveNameBudget(install, request.SaveName, out budget))
                return Refuse(RaceSetupReasons.SavePathTooLong, out reason);

            // The creator has the first seat: the stock space center.
            var player = new PlayerManifest(RaceIds.NewPlayerId(), displayName, request.Look, RaceSlots.CreatorSlot,
                install.UtcNow, race.RaceId);
            var local = new RaceLocal { SharedFolderPath = folder, DisplayName = displayName, Look = request.Look };
            var built = new RaceCreatePlan(BuildLink(race, player, partSets),
                request.SaveName ?? RaceNames.BuildSaveName(raceName, displayName, budget), folder, request.Look, race.TestGame);

            // Each file has to read back through the codec every player's game uses, and say the same.
            ConfigNode node;
            RaceManifest raceBack;
            string why;
            if (!TryFormat(RaceManifestCodec.WriteRace(race), out built.RaceFile, out node, out why)
                || !RaceManifestCodec.TryReadRace(node, out raceBack, out why)
                || !IsSame(RaceManifestCodec.KeyName, raceName, raceBack.Name, out why))
                return Refuse(NotReadable(RaceManifestCodec.RaceFileName, why), out reason);
            if (!built.TryFormatPlayer(player, out reason) || !built.TryFormatLocal(local, out reason))
                return false;
            plan = built;
            return true;
        }
    }
}
