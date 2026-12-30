using System;
using System.Collections.Generic;

namespace Parsek
{
    /// <summary>What the creator of a race chose, as typed (design 7.2). The mode and the difficulty come beside it.</summary>
    internal sealed class RaceCreateRequest
    {
        internal string RaceName;
        internal string DisplayName;
        /// <summary>The color, and the suit, null for the color's own: rows of <see cref="RaceLookTable"/>.</summary>
        internal int Look;
        internal int? Suit;
        internal string SharedFolderPath;
        internal bool AlternateSites;
        /// <summary>Null: the sets this install has (owner, 2026-12-22).</summary>
        internal string[] PartSets;
        /// <summary>
        /// The folders of the gameplay mods of the game (<see cref="RaceInstalledMod"/>). Null, as the Create page has it: all this
        /// install has (owner, 2026-12-29). Only the automation seam names some.
        /// </summary>
        internal string[] Mods;
        /// <summary>UTC; null: the race never ends.</summary>
        internal DateTime? EndRealTime;
        internal bool NoRetakes;
        /// <summary>Whether a KSP with other gameplay mods, or that differs from the race content table, may play without scoring (design 7.2).</summary>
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
        /// <summary>Every mod of <c>GameData</c>, by title.</summary>
        internal List<RaceInstalledMod> Mods = new List<RaceInstalledMod>();
        /// <summary>The tree, the parts and the planets; asked only for a game with gameplay mods. They throw when they cannot be read.</summary>
        internal Func<RaceContentSeen> ReadContent;
        internal Func<RaceWorldReading> ReadWorld;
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
        private readonly string mods;

        private RaceCreatePlan(RaceLink link, string saveName, string sharedFolderPath, int look, int suit, bool testGame, string mods)
            : base(link, saveName, sharedFolderPath, look, suit)
        {
            this.testGame = testGame;
            this.mods = mods;
        }

        internal override string Action => "Create";

        internal override string LogTail => " testGame=" + (testGame ? "true" : "false") + " mods=" + mods;

        // race.cfg last: it is what makes the folder a race, and a joiner who sees it needs the table.
        internal override KeyValuePair<string, byte[]>[] SharedFiles
        {
            get
            {
                var files = new List<KeyValuePair<string, byte[]>> { new KeyValuePair<string, byte[]>(SharedPlayerPath, PlayerFile) };
                if (ContentFile != null)
                    files.Add(new KeyValuePair<string, byte[]>(RaceGameTable.FileName, ContentFile));
                files.Add(new KeyValuePair<string, byte[]>(RaceManifestCodec.RaceFileName, RaceFile));
                return files.ToArray();
            }
        }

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
            if (request.Look < 0 || request.Look >= RaceSlots.LookCount || request.Suit < 0 || request.Suit >= RaceSlots.LookCount)
                return Refuse(RaceSetupReasons.LookInvalid, out reason);
            if (request.EndRealTime <= install.UtcNow)
                return Refuse(RaceSetupReasons.EndDatePast, out reason);
            if (!RacePartSets.TryOrder((ICollection<string>)request.PartSets ?? install.PartSets, out partSets))
                return Refuse(RaceSetupReasons.PartSetUnknown, out reason);
            string folder;
            bad = CheckFolderPath(request.SharedFolderPath, out folder);
            if (bad != null)
                return Refuse(bad, out reason);
            List<RaceGameMod> gameMods;
            if (!TryFindMods(request.Mods, install.Mods, out gameMods, out reason))
                return false;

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
            byte[] content = null;
            // With the shipped table first: an install that is refused with any mods needs no table.
            bad = RaceInstallCheck.Check(race, install);
            // Only the seam gets here with some of the mods left out. With none named and others free to play the game has the
            // shipped table; else it is made from this install, where what a mod left out has added cannot be told apart.
            if (bad == null && (gameMods.Count > 0 || !request.AllowUnscoredPlay))
                bad = RaceModCheck.Check(gameMods, install.Mods);
            if (bad == null && gameMods.Count > 0)
                bad = TryBuildTable(race, install, gameMods, out content);
            if (bad != null)
                return Refuse(bad, out reason);

            int budget;
            if (!TryGetSaveNameBudget(install, request.SaveName, out budget))
                return Refuse(RaceSetupReasons.SavePathTooLong, out reason);

            // The creator has the first seat: the stock space center.
            var player = new PlayerManifest(RaceIds.NewPlayerId(), displayName, request.Look, RaceSlots.CreatorSlot,
                install.UtcNow, race.RaceId, suit: request.Suit);
            var local = new RaceLocal { SharedFolderPath = folder, DisplayName = displayName, Look = request.Look, Suit = player.Suit };
            var built = new RaceCreatePlan(BuildLink(race, player, partSets),
                request.SaveName ?? RaceNames.BuildSaveName(raceName, displayName, budget), folder, request.Look, player.Suit, race.TestGame,
                RaceJoinPlan.Names(gameMods.ConvertAll(m => m.FolderName)))
            {
                ContentFile = content,
            };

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

        /// <summary>The mods of the game. False for one that is not here: its parts and its tree are read from this install.</summary>
        private static bool TryFindMods(string[] wanted, List<RaceInstalledMod> here, out List<RaceGameMod> found, out string reason)
        {
            List<RaceGameMod> ofGame = here.FindAll(m => wanted == null ? m.IsGameplay && !m.IsTestTool
                : m.IsGameplay && Array.Exists(wanted, w => string.Equals(w, m.FolderName, StringComparison.OrdinalIgnoreCase)))
                .ConvertAll(m => (RaceGameMod)m);
            found = ofGame;
            string[] unknown = Array.FindAll(wanted ?? new string[0], w => RaceModCatalog.Find(ofGame, w) == null);
            reason = unknown.Length == 0 ? null : RaceSetupReasons.With(RaceSetupReasons.ModsMissing, RaceSetupText.Few(unknown));
            return reason == null;
        }

        /// <summary>Null once the race names its own table, which is known from here on; else why there is none.</summary>
        private static string TryBuildTable(RaceManifest race, RaceInstall install, List<RaceGameMod> mods, out byte[] content)
        {
            content = null;
            RaceContentTable shipped;
            if (!RaceContentTables.TryGet(race.ContentTableId, out shipped))
                return RaceSetupReasons.ContentTableUnknown;
            try
            {
                content = RaceGameTable.Build(shipped, install.ReadContent(), install.ReadWorld(), mods);
            }
            catch (Exception ex)
            {
                // Every config a mod changed is read here.
                ParsekLog.Error("Race", "Making the content table of the game: " + ex);
                return RaceSetupReasons.With(RaceSetupReasons.InstallUnreadable, ex.GetType().Name);
            }
            string id = RaceGameTable.IdOf(content), why = content.Length > RaceGameTable.MaxBytes ? RaceReadReasons.TooLarge : null;
            // It has to read back as every player's game will read it.
            if (why != null || !RaceContentTables.AddGame(id, content, out why))
                return NotReadable(RaceGameTable.FileName, why);
            race.ContentTableId = id;
            return null;
        }
    }
}
