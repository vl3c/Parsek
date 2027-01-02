using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Runtime.CompilerServices;
using KSP.Localization;

namespace Parsek
{
    /// <summary>The save a race is played in, while it is being made: the steps of <see cref="ParsekRaceSetup.Run"/> that need the game.</summary>
    internal interface IRaceNewSave
    {
        /// <summary>A save, or anything else, already has the name.</summary>
        bool Exists { get; }

        /// <summary>The new save's race directory.</summary>
        IRaceFolder RaceFolder { get; }

        /// <summary>Stock's own new game under the name; it writes the save file. False with a detail.</summary>
        bool Create(out string detail);

        /// <summary>Puts the race mark in the game and writes the save file again. False with a detail when the file does not hold it.</summary>
        bool Mark(RaceLink link, out string detail);

        /// <summary>False when the start was turned back (<see cref="ParsekRaceBoot.AllowsStart"/>).</summary>
        /// <param name="unscoredAccepted">The player has accepted to play without scoring, so the start does not ask him again.</param>
        bool Start(bool unscoredAccepted);

        /// <summary>Removes the save again. False when some of it is still there.</summary>
        bool Discard();
    }

    /// <summary>
    /// Makes a race, or takes a seat in one (design 7.2, plan R1-10 and R1-11): the player's save and
    /// the files in the shared folder. Called at the main menu. The setup dialog and the automation
    /// seam both come through here, so both are refused for the same reasons.
    ///
    /// <para>The order is the save first and the shared folder last, <c>race.cfg</c> at the very end:
    /// that file is what makes the folder a race, and a player's record is what takes a seat, so a
    /// crash at any point leaves neither a race nor a seat nobody can play. A crash of a create can
    /// leave a save whose race is not in the folder, and its creator's record there. A step that fails
    /// undoes the ones before it.</para>
    /// </summary>
    internal static class ParsekRaceSetup
    {
        private const string Tag = "Race";

        /// <summary>A race has three seats for joiners, so nobody can lose one more often.</summary>
        internal const int SeatAttempts = 3;

        /// <summary>
        /// Every check, with nothing made: the plan of the race and its shared folder. Sets the
        /// panel's own launch site switch to the race's: the two are one setting (design 7.2).
        /// </summary>
        internal static bool TryPrepare(RaceCreateRequest request, Game.Modes mode, GameParameters parameters,
            out RaceCreatePlan plan, out IRaceSharedFolder shared, out string reason)
        {
            plan = null;
            shared = null;
            string frozen;
            if (!RaceFreeze.WritesAllowed(out frozen))
                reason = RaceSetupReasons.With(RaceSetupReasons.Frozen, frozen);
            else if (mode != Game.Modes.SANDBOX && mode != Game.Modes.SCIENCE_SANDBOX && mode != Game.Modes.CAREER)
                reason = RaceSetupReasons.ModeUnsupported;
            else
            {
                parameters.Difficulty.AllowOtherLaunchSites = request.AlternateSites;
                RaceInstall install = ReadInstall(mode, parameters, out reason);
                if (install != null && RaceCreatePlan.TryBuild(request, install, out plan, out reason))
                {
                    shared = RaceSharedFolder.Open(plan.SharedFolderPath);
                    reason = RaceFolderCheck.CheckForCreate(shared, plan.SharedFolderPath.Length)
                        ?? CheckSaveName(plan.SaveName);
                }
            }
            return Accept("Create", reason);
        }

        private static bool Accept(string action, string reason)
        {
            if (reason != null)
                ParsekLog.Info(Tag, action + " refused: reason=" + reason);
            return reason == null;
        }

        /// <summary>
        /// Makes the race and starts its game. False with a <see cref="RaceSetupReasons"/> reason, and
        /// then neither a save nor a race is left behind; except <see cref="RaceSetupReasons.StartFailed"/>,
        /// when both are whole and the save opens from the menu.
        /// </summary>
        /// <param name="confirmUnscored">
        /// Given the text of the warning when this install's tree or parts are not the race's
        /// (<see cref="RaceContentCheck"/>): whether to play without scoring. Asked before anything is made.
        /// </param>
        internal static bool Create(RaceCreateRequest request, Game.Modes mode, GameParameters parameters,
            string flagUrl, Func<string, bool> confirmUnscored, out RaceCreatePlan plan, out string reason)
        {
            IRaceSharedFolder shared;
            return TryPrepare(request, mode, parameters, out plan, out shared, out reason)
                && Run(plan, new NewRaceSave(plan.SaveName, mode, parameters, flagUrl), shared, out reason,
                    DiffOf(plan, parameters), confirmUnscored);
        }

        /// <summary>
        /// Every check of a join or a start over, with nothing made, the tree and the parts included.
        /// </summary>
        internal static bool TryPrepareJoin(RaceJoinRequest request, Func<string, bool> confirmUnscored, out RaceJoinPlan plan,
            out string reason)
        {
            GameParameters parameters;
            return TryPrepareJoin(request, out plan, out parameters, out _, out reason)
                && CheckContent(plan, parameters, confirmUnscored, out reason);
        }

        /// <summary>
        /// The check of the tree and the parts alone, as the first step of <see cref="Run"/> makes it.
        /// Not one of <see cref="TryPrepare"/>'s: the Create page asks those before the player has said
        /// which mods his game has and whether it allows play without scoring.
        /// </summary>
        internal static bool CheckContent(RaceSavePlan plan, GameParameters parameters, Func<string, bool> confirmUnscored,
            out string reason)
        {
            reason = AskContent(plan, DiffOf(plan, parameters), confirmUnscored);
            return Accept(plan.Action, reason);
        }

        private static string AskContent(RaceSavePlan plan, RaceContentDiff content, Func<string, bool> confirmUnscored)
        {
            return RaceContentCheck.Ask(plan.Link.ContentTableId, content, plan.Link.AllowUnscoredPlay, confirmUnscored);
        }

        private static RaceContentDiff DiffOf(RaceSavePlan plan, GameParameters parameters)
        {
            return ContentProbe.DiffFor(plan.Link, parameters.Difficulty.BypassEntryPurchaseAfterResearch);
        }

        private static bool TryPrepareJoin(RaceJoinRequest request, out RaceJoinPlan plan,
            out GameParameters parameters, out IRaceSharedFolder shared, out string reason)
        {
            plan = null;
            RaceJoinView view;
            RaceInstall install;
            reason = ReadRace(request.SharedFolderPath, out view, out install, out parameters, out shared);
            if (reason == null && RaceJoinPlan.TryBuild(request, view, install, NewRaceSave.IsTaken, out plan, out reason))
                reason = CheckSaveName(plan.SaveName);
            return Accept(request.StartOverPlayerId != null ? "StartOver" : "Join", reason);
        }

        /// <summary>
        /// The race in a folder and this install, for a player who has not chosen a seat yet. False for
        /// a folder or a race nobody can join from here.
        /// </summary>
        internal static bool TryReadRace(string folder, out RaceJoinView view, out RaceInstall install, out string reason)
        {
            GameParameters parameters;
            reason = ReadRace(folder, out view, out install, out parameters, out _)
                ?? RaceInstallCheck.Check(view.Race, install);
            if (reason == null)
            {
                RaceManifest race = view.Race;
                // Only the refusal: a race that may be played anyway asks when the player joins.
                reason = RaceContentCheck.Ask(race.ContentTableId, ContentProbe.DiffFor(race.ContentTableId, race.GameMode,
                    race.PartSets, parameters.Difficulty.BypassEntryPurchaseAfterResearch), race.AllowUnscoredPlay, text => true);
            }
            return Accept("Join", reason);
        }

        private static string ReadRace(string typed, out RaceJoinView view, out RaceInstall install,
            out GameParameters parameters, out IRaceSharedFolder shared)
        {
            view = null;
            install = null;
            parameters = null;
            shared = null;
            string reason, folder;
            if (!RaceFreeze.WritesAllowed(out reason))
                return RaceSetupReasons.With(RaceSetupReasons.Frozen, reason);
            reason = RaceSavePlan.CheckFolderPath(typed, out folder);
            if (reason != null)
                return reason;
            shared = RaceSharedFolder.Open(folder);
            reason = RaceFolderCheck.CheckUsable(shared, folder.Length);
            if (reason == null && RaceJoinView.TryRead(shared, out view, out reason))
                install = ReadInstallForRace(view.Race, out parameters, out reason);
            return reason;
        }

        /// <summary>
        /// Takes a seat and starts its game, or gives an existing player a fresh save. False with a
        /// reason, and then nothing is left behind, as for <see cref="Create"/>. When somebody else took
        /// the seat meanwhile, the join is undone and made again with the next free one.
        /// </summary>
        internal static bool Join(RaceJoinRequest request, string flagUrl, Func<string, bool> confirmUnscored,
            out RaceJoinPlan plan, out string reason)
        {
            RaceJoinPlan joined = null;
            reason = TryForASeat(() =>
            {
                GameParameters parameters;
                IRaceSharedFolder shared;
                string why;
                if (TryPrepareJoin(request, out joined, out parameters, out shared, out why))
                    Run(joined, new NewRaceSave(joined.SaveName, ModeOf(joined.Link.GameMode), parameters, flagUrl), shared, out why,
                        DiffOf(joined, parameters), confirmUnscored);
                return why;
            });
            plan = joined;
            return reason == null;
        }

        /// <summary>Runs <paramref name="join"/> again while its whole answer is <see cref="RaceSetupReasons.SeatTaken"/>.</summary>
        internal static string TryForASeat(Func<string> join)
        {
            string reason = null;
            for (int attempt = 0; attempt < SeatAttempts; attempt++)
            {
                reason = join();
                if (reason != RaceSetupReasons.SeatTaken)
                    break;
            }
            return reason;
        }

        private static Game.Modes ModeOf(string gameMode)
        {
            return (Game.Modes)Enum.Parse(typeof(Game.Modes), gameMode);
        }

        /// <summary>The writes, in order, and their undoing.</summary>
        /// <param name="content">How this install differs from the race's tree and parts; null: it does not.</param>
        /// <param name="confirmUnscored">As <see cref="Create"/>'s; only asked when something differs.</param>
        internal static bool Run(RaceSavePlan plan, IRaceNewSave save, IRaceSharedFolder shared, out string reason,
            RaceContentDiff content = null, Func<string, bool> confirmUnscored = null)
        {
            content = content ?? RaceContentDiff.None;
            // Asked here and not trusted from the check: from the next line on the folder is ours to remove.
            reason = save.Exists ? RaceSetupReasons.SaveExists : AskContent(plan, content, confirmUnscored);
            if (!Accept(plan.Action, reason))
                return false;
            string detail = null, step = RaceSetupReasons.SaveNotCreated, wrote = "save";
            bool made = false;
            try
            {
                if (save.Create(out detail))
                {
                    step = RaceSetupReasons.SaveNotWritten;
                    if (save.RaceFolder.SafeWriteNew(RaceManifestCodec.LocalFileName, plan.LocalFile, out detail)
                        && (plan.ContentFile == null || save.RaceFolder.SafeWriteNew(RaceGameTable.FileName, plan.ContentFile, out detail))
                        && save.RaceFolder.SafeWriteNew(RaceManifestCodec.RaceFileName, plan.RaceFile, out detail)
                        && save.RaceFolder.SafeWriteNew(RaceSession.OwnPlayerPath, plan.PlayerFile, out detail)
                        && save.Mark(plan.Link, out detail))
                    {
                        step = RaceSetupReasons.FolderNotWritten;
                        made = true;
                        foreach (KeyValuePair<string, byte[]> file in plan.SharedFiles)
                        {
                            made = made && shared.SafeWriteNew(file.Key, file.Value, out detail);
                            if (made)
                                wrote += "," + file.Key;
                        }
                        if (detail == RaceReadReasons.AlreadyExists)
                            step = RaceSetupReasons.FolderHasRace;
                        if (made && !plan.HasSeat(shared))
                        {
                            made = false;
                            step = RaceSetupReasons.SeatTaken;
                        }
                    }
                }
            }
            catch (Exception ex)
            {
                detail = ex.GetType().Name;
                made = false;
                ParsekLog.Error(Tag, plan.Action + ": " + ex);
            }
            if (!made)
            {
                // Both, whatever the first one answers.
                bool folderClean = shared.UndoWrites(), saveClean = save.Discard();
                reason = RaceSetupReasons.With(RaceSetupReasons.With(step, detail),
                    folderClean && saveClean ? null : RaceSetupReasons.LeftBehind);
                ParsekLog.Warn(Tag, plan.Action + " undone: reason=" + reason + " folderClean=" + folderClean
                    + " saveClean=" + saveClean);
                return false;
            }

            ParsekLog.Info(Tag, string.Format(CultureInfo.InvariantCulture,
                "{0}: raceId={1} playerId={2} save={3} slot={4} look={5} mode={6} partSets={7} contentTable={8} unscored={9} wrote={10}{11}",
                plan.Action, plan.Link.RaceId, plan.Link.PlayerId, plan.SaveName, plan.Link.SiteSlot, plan.Look,
                plan.Link.GameMode, plan.Link.PartSets.Length > 0 ? string.Join(",", plan.Link.PartSets) : "none",
                plan.Link.ContentTableId ?? "none", plan.Link.AllowUnscoredPlay ? "on" : "off",
                wrote, plan.LogTail));
            try
            {
                if (!save.Start(content.Any))
                {
                    // The refusal has told the player and the log why.
                    reason = RaceSetupReasons.StartFailed;
                    return false;
                }
            }
            catch (Exception ex)
            {
                reason = RaceSetupReasons.With(RaceSetupReasons.StartFailed, ex.GetType().Name);
                ParsekLog.Error(Tag, plan.Action + ": the save is made but its game did not start: " + ex);
                return false;
            }
            reason = null;
            return true;
        }

        /// <summary>This install, and the settings a game of the race starts with; null with a reason.</summary>
        private static RaceInstall ReadInstallForRace(RaceManifest race, out GameParameters parameters, out string reason)
        {
            parameters = null;
            string problem;
            Game.Modes mode = ModeOf(race.GameMode);
            try
            {
                parameters = RaceInstallFacts.BuildParameters(mode, race, out problem);
            }
            catch (Exception ex)
            {
                // Every mod with difficulty settings of its own runs in it.
                ParsekLog.Error(Tag, "Join: " + ex);
                reason = RaceSetupReasons.With(RaceSetupReasons.InstallUnreadable, ex.GetType().Name);
                return null;
            }
            if (problem == null)
                return ReadInstall(mode, parameters, out reason);
            reason = RaceSetupReasons.With(RaceSetupReasons.DifficultyUnreadable, problem);
            return null;
        }

        internal static RaceInstall ReadInstall(Game.Modes mode, GameParameters parameters, out string reason)
        {
            try
            {
                reason = null;
                // Kerbin is read as KSP has it, not as a cheat left it.
                GravityHackDetector.RestoreActiveHack("RaceSetup");
                return RaceInstallFacts.Read(mode, parameters, ParsekTimeFormat.Calendar);
            }
            catch (Exception ex)
            {
                // The reads go through the expansions and every loaded plugin.
                ParsekLog.Error(Tag, "Reading this install: " + ex);
                reason = RaceSetupReasons.With(RaceSetupReasons.InstallUnreadable, ex.GetType().Name);
                return null;
            }
        }

        [MethodImpl(MethodImplOptions.NoInlining)]
        private static string CheckSaveName(string saveName)
        {
            // GamePersistence.CreateNewGame names the folder Localizer.Format(name) and writes its
            // persistent.sfs without asking. A name that changes there could be another save's.
            if (Localizer.Format(saveName) != saveName)
                return RaceSetupReasons.SaveNameUnusable;
            return NewRaceSave.IsTaken(saveName) ? RaceSetupReasons.SaveExists : null;
        }

        /// <summary>The live new save, made by <see cref="NewSaveStarter"/>'s steps.</summary>
        private sealed class NewRaceSave : IRaceNewSave
        {
            private const string SaveFile = "persistent";

            private readonly string saveName;
            private readonly string directory;
            private readonly Game.Modes mode;
            private readonly GameParameters parameters;
            private readonly string flagUrl;
            private readonly Game previousGame;
            private readonly string previousFolder;
            private Game game;

            internal NewRaceSave(string saveName, Game.Modes mode, GameParameters parameters, string flagUrl)
            {
                this.saveName = saveName;
                this.mode = mode;
                this.parameters = parameters;
                this.flagUrl = flagUrl;
                directory = NewSaveStarter.ResolveSaveDirectory(saveName);
                RaceFolder = Parsek.RaceFolder.ForSave(directory);
                previousGame = HighLogic.CurrentGame;
                previousFolder = HighLogic.SaveFolder;
            }

            public bool Exists => IsTaken(saveName);

            public IRaceFolder RaceFolder { get; }

            internal static bool IsTaken(string saveName)
            {
                string path = NewSaveStarter.ResolveSaveDirectory(saveName);
                return Directory.Exists(path) || File.Exists(path);
            }

            public bool Create(out string detail)
            {
                game = NewSaveStarter.CreateGame(saveName, mode, parameters, flagUrl);
                detail = game == null ? "no-game" : null;
                return game != null;
            }

            /// <summary>
            /// Decompiled KSP 1.12.5: <c>Game.AddProtoScenarioModule</c> writes the module's name and
            /// scene list, without which the module never runs, and adds it whatever its create
            /// options; <c>ProtoScenarioModule.GetData</c> is the node the save file is written from.
            /// The Space Center reads that file back, so the mark must be in it before the start.
            /// </summary>
            public bool Mark(RaceLink link, out string detail)
            {
                var attribute = (KSPScenario)Attribute.GetCustomAttribute(typeof(ParsekRaceScenario), typeof(KSPScenario));
                ProtoScenarioModule proto = game.AddProtoScenarioModule(typeof(ParsekRaceScenario), attribute.TargetScenes);
                if (proto == null)
                {
                    detail = "no-mark-node";
                    return false;
                }
                RaceLinkCodec.Write(proto.GetData(), link);
                game.Seed = RaceIds.GameSeed(link.RaceId);
                bool hasOre = SeedOre(link.RaceId);
                ParsekLog.Info(Tag, "Mark: seed=" + game.Seed.ToString(CultureInfo.InvariantCulture) + " ore=" + (hasOre ? "1" : "0") + " raceId=" + link.RaceId);
                GamePersistence.SaveGame(game, SaveFile, saveName, SaveMode.OVERWRITE);

                // SaveGame answers the same whether or not the file is whole.
                ConfigNode root = ConfigNode.Load(Path.Combine(directory, SaveFile + ".sfs"));
                RaceLink written;
                if (!RaceLinkCodec.TryRead(
                        ScenarioNodeLookup.FindInGameNode(root?.GetNode("GAME"), RaceFormat.ScenarioModuleName),
                        out written, out detail))
                    return false;
                detail = RaceGate.SameLink(written, link) ? null : "mark-differs";
                return detail == null;
            }

            /// <summary>The static form answers the module that is there already too. Without it the game can be played all the same.</summary>
            private bool SeedOre(string raceId)
            {
                var attribute = (KSPScenario)Attribute.GetCustomAttribute(typeof(ResourceScenario), typeof(KSPScenario));
                ProtoScenarioModule proto = attribute == null ? null : Game.AddProtoScenarioModule(game.scenarios, false, true, typeof(ResourceScenario), attribute.TargetScenes);
                if (proto == null)
                    return false;
                RaceOreMap.Write(proto.GetData(), raceId);
                return true;
            }

            public bool Start(bool unscoredAccepted)
            {
                bool started = false;
                Action start = () => started = NewSaveStarter.StartGame(game);
                if (unscoredAccepted)
                    ParsekRaceContentGate.StartAccepted(game, start);
                else
                    start();
                return started;
            }

            public bool Discard()
            {
                HighLogic.CurrentGame = previousGame;
                HighLogic.SaveFolder = previousFolder;
                try
                {
                    NewSaveStarter.DeleteSaveFolderLikeStockOverwrite(directory, null, new NewSaveStarter.DeleteResult());
                    return true;
                }
                catch (Exception ex)
                {
                    ParsekLog.Error(Tag, "The unfinished race save could not be removed: " + ex.GetType().Name);
                    return false;
                }
            }
        }
    }
}
