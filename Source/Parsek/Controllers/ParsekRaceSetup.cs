using System;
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

        void Start();

        /// <summary>Removes the save again. False when some of it is still there.</summary>
        bool Discard();
    }

    /// <summary>
    /// Makes a race (design 7.2, plan R1-10): the creator's save and the race's files in the shared
    /// folder. Called at the main menu. The setup dialog and the automation seam both come through
    /// here, so both are refused for the same reasons.
    ///
    /// <para>The order is the save first and the shared folder last, <c>race.cfg</c> at the very end:
    /// that file is what makes the folder a race, so a crash at any point leaves no race nobody can
    /// play. It can leave a save whose race is not in the folder, and this player's record there. A
    /// step that fails undoes the ones before it.</para>
    /// </summary>
    internal static class ParsekRaceSetup
    {
        private const string Tag = "Race";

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
            if (reason == null)
                return true;
            ParsekLog.Info(Tag, "Create refused: reason=" + reason);
            return false;
        }

        /// <summary>
        /// Makes the race and starts its game. False with a <see cref="RaceSetupReasons"/> reason, and
        /// then neither a save nor a race is left behind; except <see cref="RaceSetupReasons.StartFailed"/>,
        /// when both are whole and the save opens from the menu.
        /// </summary>
        internal static bool Create(RaceCreateRequest request, Game.Modes mode, GameParameters parameters,
            string flagUrl, out RaceCreatePlan plan, out string reason)
        {
            IRaceSharedFolder shared;
            return TryPrepare(request, mode, parameters, out plan, out shared, out reason)
                && Run(plan, new NewRaceSave(plan.SaveName, mode, parameters, flagUrl), shared, out reason);
        }

        /// <summary>The writes, in order, and their undoing.</summary>
        internal static bool Run(RaceCreatePlan plan, IRaceNewSave save, IRaceSharedFolder shared, out string reason)
        {
            // Asked here and not trusted from the check: from the next line on the folder is ours to remove.
            if (save.Exists)
            {
                reason = RaceSetupReasons.SaveExists;
                ParsekLog.Info(Tag, "Create refused: reason=" + reason);
                return false;
            }
            string detail = null, step = RaceSetupReasons.SaveNotCreated;
            bool made = false;
            try
            {
                if (save.Create(out detail))
                {
                    step = RaceSetupReasons.SaveNotWritten;
                    if (save.RaceFolder.SafeWriteNew(RaceManifestCodec.LocalFileName, plan.LocalFile, out detail)
                        && save.RaceFolder.SafeWriteNew(RaceManifestCodec.RaceFileName, plan.RaceFile, out detail)
                        && save.RaceFolder.SafeWriteNew(RaceSession.OwnPlayerPath, plan.PlayerFile, out detail)
                        && save.Mark(plan.Link, out detail))
                    {
                        step = RaceSetupReasons.FolderNotWritten;
                        made = shared.SafeWriteNew(plan.SharedPlayerPath, plan.PlayerFile, out detail)
                            && shared.SafeWriteNew(RaceManifestCodec.RaceFileName, plan.RaceFile, out detail);
                        if (detail == RaceReadReasons.AlreadyExists)
                            step = RaceSetupReasons.FolderHasRace;
                    }
                }
            }
            catch (Exception ex)
            {
                detail = ex.GetType().Name;
                ParsekLog.Error(Tag, "Create: " + ex);
            }
            if (!made)
            {
                // Both, whatever the first one answers.
                bool folderClean = shared.UndoWrites(), saveClean = save.Discard();
                reason = RaceSetupReasons.With(RaceSetupReasons.With(step, detail),
                    folderClean && saveClean ? null : RaceSetupReasons.LeftBehind);
                ParsekLog.Warn(Tag, "Create undone: reason=" + reason + " folderClean=" + folderClean
                    + " saveClean=" + saveClean);
                return false;
            }

            ParsekLog.Info(Tag, string.Format(CultureInfo.InvariantCulture,
                "Create: raceId={0} playerId={1} save={2} slot={3} look={4} mode={5} partSets={6}",
                plan.Link.RaceId, plan.Link.PlayerId, plan.SaveName, plan.Link.SiteSlot, plan.Look,
                plan.Link.GameMode, plan.Link.PartSets.Length > 0 ? string.Join(",", plan.Link.PartSets) : "none"));
            try
            {
                save.Start();
            }
            catch (Exception ex)
            {
                reason = RaceSetupReasons.With(RaceSetupReasons.StartFailed, ex.GetType().Name);
                ParsekLog.Error(Tag, "Create: the race is made but its game did not start: " + ex);
                return false;
            }
            reason = null;
            return true;
        }

        private static RaceInstall ReadInstall(Game.Modes mode, GameParameters parameters, out string reason)
        {
            try
            {
                reason = null;
                return RaceInstallFacts.Read(mode, parameters);
            }
            catch (Exception ex)
            {
                // The reads go through the expansions and every loaded plugin.
                ParsekLog.Error(Tag, "Create: " + ex);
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

            public void Start()
            {
                NewSaveStarter.StartGame(game);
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
                    ParsekLog.Error(Tag, "Create: the unfinished save could not be removed: " + ex.GetType().Name);
                    return false;
                }
            }
        }
    }
}
