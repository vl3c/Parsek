using System;
using System.Collections.Generic;
using System.Globalization;
using UnityEngine;
using Object = UnityEngine.Object;

namespace Parsek.TestCommands
{
    /// <summary>
    /// The thin Unity applier for the two-phase <c>NewGame</c> verb. Every decision is in the
    /// pure <see cref="TestCommandNewGame"/>; this file samples live state, runs stock's own
    /// quit-to-main-menu and new-game calls in the order stock runs them, and polls the settled
    /// scenes.
    ///
    /// <para>The addon itself survives both scene loads: it is a
    /// <c>KSPAddon(Startup.Instantly, once: true)</c> object that calls
    /// <c>DontDestroyOnLoad</c> in <c>Awake</c>, and its pump runs at any settled non-LOADING
    /// scene, the main menu included (the <c>LoadGame</c> boot verb runs from there). The
    /// two-phase state below lives on the addon, so it crosses the main menu with it.</para>
    /// </summary>
    public partial class ParsekTestCommandAddon
    {
        private sealed class NewGamePending
        {
            internal NewGameMode Mode;
            internal NewGamePreset Preset;
            internal string Save;
            internal NewGamePhase Phase;
            internal int MenuPolls;
            internal int ReadyPolls;
            internal string FlagUrl;
            /// <summary>Makes the race save instead of a plain new game (<c>RaceSetup</c>); null for <c>NewGame</c>.</summary>
            internal RaceSetupStep Race;
            /// <summary>What <see cref="Race"/> made.</summary>
            internal RaceSavePlan RacePlan;
        }

        private NewGamePending newGamePending;

        private void ResetNewGameState() => newGamePending = null;

        private static Game.Modes ToStockMode(NewGameMode mode)
        {
            switch (mode)
            {
                case NewGameMode.Career: return Game.Modes.CAREER;
                case NewGameMode.ScienceSandbox: return Game.Modes.SCIENCE_SANDBOX;
                default: return Game.Modes.SANDBOX;
            }
        }

        private static GameParameters.Preset ToStockPreset(NewGamePreset preset)
        {
            switch (preset)
            {
                case NewGamePreset.Easy: return GameParameters.Preset.Easy;
                case NewGamePreset.Moderate: return GameParameters.Preset.Moderate;
                case NewGamePreset.Hard: return GameParameters.Preset.Hard;
                default: return GameParameters.Preset.Normal;
            }
        }

        // ----- NewGame (two-phase) -----

        // GUI state gallery: the SaveGame / LoadGame rule, uniform across every verb that
        // saves or loads (a mock scope cannot survive the scene loads this verb drives).
        private bool RefuseNewGameInGuiMock()
        {
            if (!Parsek.UI.Gallery.GuiMockSession.IsLive)
                return false;
            ParsekLog.Warn(Tag,
                "newgame refused reason=" + TestCommandSaveGame.RefusedGuiMockReason
                + " mockState=" + Parsek.UI.Gallery.GuiMockSession.StateId);
            SetExecResult("REJECTED", null,
                TestCommandSaveGame.RefusedGuiMockReason
                + " mockState=" + Parsek.UI.Gallery.GuiMockSession.StateId
                + " (clear it with UiAction op=mock mockState=none first)");
            return true;
        }

        private void NewGameImpl(ParsedCommand cmd)
        {
            if (RefuseNewGameInGuiMock())
                return;

            if (!TestCommandNewGame.TryParse(
                    ArgOrNull(cmd, TestCommandNewGame.ModeArg),
                    ArgOrNull(cmd, TestCommandNewGame.PresetArg),
                    ArgOrNull(cmd, TestCommandNewGame.SaveArg),
                    out NewGameMode mode, out NewGamePreset preset, out string save,
                    out string parseReject, out string parseDetail))
            {
                ParsekLog.Warn(Tag, $"newgame rejected reason={parseReject} {parseDetail}");
                SetExecResult("REJECTED", null, parseReject + " " + parseDetail);
                return;
            }

            string asReject = TestCommandNewGame.ParseAs(
                ArgOrNull(cmd, TestCommandNewGame.AsArg), save, out string target);
            if (asReject != null)
            {
                ParsekLog.Warn(Tag, $"newgame rejected reason={asReject} as={ArgOrNull(cmd, TestCommandNewGame.AsArg)} save={save}");
                SetExecResult("REJECTED", null, asReject + " as=" + ArgOrNull(cmd, TestCommandNewGame.AsArg));
                return;
            }
            // as=: the game is created (and its folder overwritten) in the other folder; the loaded
            // save is persisted on the way out and is left as it is.
            LeaveForNewGame(new NewGamePending
            {
                Mode = mode,
                Preset = preset,
                Save = target,
                Phase = NewGamePhase.Exiting,
            }, save);
        }

        // The gate, then stock's quit to the main menu; the rest runs in TryCompleteNewGame.
        // save: the loaded save, as the command names it.
        private void LeaveForNewGame(NewGamePending pending, string save)
        {
            bool switchesSave = !string.Equals(pending.Save, save, StringComparison.Ordinal);
            string sceneName = HighLogic.LoadedScene.ToString(), why;
            string gate = DecideLeaveSpaceCenter(save, out why);
            if (gate != null)
            {
                ParsekLog.Warn(Tag, $"newgame rejected reason={gate} {why}");
                SetExecResult("REJECTED", null, gate + " scene=" + sceneName);
                return;
            }

            ParsekLog.Info(Tag, TestCommandNewGame.FormatStartLine(pending.Mode, pending.Preset, save, sceneName,
                switchesSave ? pending.Save : null));

            bool saved = SaveBeforeLeavingSpaceCenter("newgame");
            ParsekLog.Info(Tag,
                $"newgame quit to main menu: persisted={Bool(saved)} save={HighLogic.SaveFolder} " +
                "analytics=skipped(internal) - requesting MAINMENU");

            newGamePending = pending;
            HighLogic.LoadScene(GameScenes.MAINMENU);
            SetExecResult(PendingVerdict, null, null);
        }

        /// <summary>
        /// Whether the Space Center can be left for the main menu now: the REJECTED reason, null to go.
        /// Shared by the verbs that do it; <paramref name="save"/> is the save the command names.
        /// </summary>
        private static string DecideLeaveSpaceCenter(string save, out string why)
        {
            ParsekScenario scenario = ParsekScenario.Instance;
            ParsekFlight flight = ParsekFlight.Instance;
            string sceneName = HighLogic.LoadedScene.ToString();
            string loadedSave = HighLogic.SaveFolder;
            bool canLeave = HighLogic.CurrentGame != null
                && HighLogic.CurrentGame.Parameters != null
                && HighLogic.CurrentGame.Parameters.SpaceCenter.CanLeaveToMainMenu;
            bool recorderLive = ParsekFlight.HasLiveRecorderForTagging();
            bool hasActiveTree = flight != null && flight.HasActiveTree;
            bool hasPendingTree = PendingTreeSlot.HasPendingTree;
            bool mergeDialogPending = ParsekScenario.MergeDialogPending;
            bool reFlySession = scenario != null && scenario.ActiveReFlySessionMarker != null;
            bool switchSession = scenario != null && scenario.ActiveSwitchSegmentSession != null;
            bool mergeJournal = scenario != null && scenario.ActiveMergeJournal != null;

            string gate = TestCommandNewGame.DecideGate(
                MapScene(HighLogic.LoadedScene), loadedSave, save, canLeave, recorderLive,
                hasActiveTree, hasPendingTree, mergeDialogPending, reFlySession, switchSession,
                mergeJournal);
            why = "scene=" + sceneName + " save=" + save + " loadedSave=" + (loadedSave ?? string.Empty)
                + " canLeaveToMainMenu=" + Bool(canLeave) + " recorderLive=" + Bool(recorderLive)
                + " activeTree=" + Bool(hasActiveTree) + " pendingTree=" + Bool(hasPendingTree)
                + " mergeDialogPending=" + Bool(mergeDialogPending) + " reFlySession=" + Bool(reFlySession)
                + " switchSegmentSession=" + Bool(switchSession) + " mergeJournal=" + Bool(mergeJournal);
            return gate;
        }

        /// <summary>
        /// The save of stock's Space Center "Quit to Main Menu" (decompiled KSP 1.12.5,
        /// <c>KSCPauseMenu</c>), before its MAINMENU load. Stock's analytics call between the two is
        /// internal to Assembly-CSharp and has no gameplay effect. The interceptor's LoadScene prefix
        /// passes a request made outside FLIGHT straight through.
        /// </summary>
        private static bool SaveBeforeLeavingSpaceCenter(string verb)
        {
            try
            {
                string saved = GamePersistence.SaveGame("persistent", HighLogic.SaveFolder, SaveMode.OVERWRITE);
                return !string.IsNullOrEmpty(saved);
            }
            catch (Exception ex)
            {
                ParsekLog.Warn(Tag, $"{verb} quit-save threw {ex.GetType().Name}: {ex.Message}");
                return false;
            }
        }

        private void TryCompleteNewGame(double now)
        {
            NewGamePending p = newGamePending;
            double elapsed = now - completionStartedAt;
            double budget = DeferralBudget.BudgetSeconds(completionVerb);
            bool expired = DeferralBudget.ShouldTimeout(completionStartedAt, now, budget);
            if (p == null)
            {
                FinishNewGame("ERROR", null, TestCommandNewGame.StartTimeoutReason + " no-pending-state", elapsed);
                return;
            }

            TestCommandScene scene = MapScene(HighLogic.LoadedScene);
            Game game = HighLogic.CurrentGame;

            bool mainMenuUp = false;
            bool scenarioPresent = false, saveMatches = false, modeMatches = false, presetMatches = false,
                poolsReady = false;
            if (p.Phase == NewGamePhase.Exiting)
            {
                mainMenuUp = HighLogic.LoadedScene == GameScenes.MAINMENU
                    && game == null && Object.FindObjectOfType<MainMenu>() != null;
                if (mainMenuUp) p.MenuPolls++;
            }
            else
            {
                scenarioPresent = ParsekScenario.Instance != null;
                saveMatches = string.Equals(HighLogic.SaveFolder, p.Save, StringComparison.Ordinal);
                modeMatches = game != null
                    && TestCommandNewGame.ModeFromStockName(game.Mode.ToString()) == p.Mode;
                presetMatches = game != null && game.Parameters != null
                    && TestCommandNewGame.PresetFromStockName(game.Parameters.preset.ToString()) == p.Preset;
                poolsReady = TestCommandNewGame.PoolsReady(p.Mode, Funding.Instance != null,
                    ResearchAndDevelopment.Instance != null, Reputation.Instance != null);
                bool allReady = scene == TestCommandScene.SpaceCenter && game != null && scenarioPresent
                    && saveMatches && modeMatches && presetMatches && poolsReady;
                p.ReadyPolls = allReady ? p.ReadyPolls + 1 : 0;
            }

            NewGamePollOutcome outcome = TestCommandNewGame.DecidePoll(
                p.Phase, scene, mainMenuUp, p.MenuPolls, game != null, scenarioPresent, saveMatches,
                modeMatches, presetMatches, poolsReady, p.ReadyPolls, expired,
                loadSceneChangeSeen);

            switch (outcome)
            {
                case NewGamePollOutcome.NotYet:
                    // A stalled exit or start must be readable from the log without a re-run.
                    ParsekLog.VerboseRateLimited(Tag, "newgame-wait",
                        $"newgame wait phase={p.Phase} elapsed={elapsed.ToString("F1", CultureInfo.InvariantCulture)}s " +
                        $"scene={HighLogic.LoadedScene} gameLoaded={Bool(game != null)} mainMenuUp={Bool(mainMenuUp)} " +
                        $"menuPolls={Int(p.MenuPolls)} scenario={Bool(scenarioPresent)} saveMatches={Bool(saveMatches)} " +
                        $"modeMatches={Bool(modeMatches)} presetMatches={Bool(presetMatches)} pools={Bool(poolsReady)} " +
                        $"readyPolls={Int(p.ReadyPolls)}");
                    return;
                case NewGamePollOutcome.CreateNow:
                    if (p.Race != null)
                        StartRaceGame(p, elapsed);
                    else
                        CreateAndStartNewGame(p, elapsed);
                    return;
                case NewGamePollOutcome.Ready:
                    string raceProblem = p.Race != null ? CheckRaceRuns(p.RacePlan.Link) : null;
                    FinishNewGame(raceProblem == null ? "OK" : "ERROR", p, raceProblem, elapsed);
                    return;
                case NewGamePollOutcome.Mismatch:
                    FinishNewGame("ERROR", p, TestCommandNewGame.MismatchReason
                        + " mode=" + (game != null ? game.Mode.ToString() : "-")
                        + " preset=" + (game != null && game.Parameters != null ? game.Parameters.preset.ToString() : "-")
                        + " expectedMode=" + TestCommandNewGame.ModeToken(p.Mode)
                        + " expectedPreset=" + TestCommandNewGame.PresetToken(p.Preset), elapsed);
                    return;
                case NewGamePollOutcome.ReturnedToMenu:
                    FinishNewGame("ERROR", p, TestCommandNewGame.ReturnedToMenuReason, elapsed);
                    return;
                case NewGamePollOutcome.ExitTimedOut:
                    TestCommandDiagnostics.Timeout(completionId, completionVerb, elapsed, TestCommandNewGame.ExitTimeoutReason);
                    FinishNewGame("ERROR", p, TestCommandNewGame.ExitTimeoutReason
                        + " scene=" + HighLogic.LoadedScene + " gameLoaded=" + Bool(game != null)
                        + " menuPolls=" + Int(p.MenuPolls), elapsed);
                    return;
                default:
                    TestCommandDiagnostics.Timeout(completionId, completionVerb, elapsed, TestCommandNewGame.StartTimeoutReason);
                    FinishNewGame("ERROR", p, TestCommandNewGame.StartTimeoutReason
                        + " scene=" + HighLogic.LoadedScene + " gameLoaded=" + Bool(game != null)
                        + " scenario=" + Bool(scenarioPresent) + " saveMatches=" + Bool(saveMatches)
                        + " pools=" + Bool(poolsReady) + " readyPolls=" + Int(p.ReadyPolls), elapsed);
                    return;
            }
        }

        // At the settled main menu: stock's overwrite (delete saves/<save>, keeping Ships/) and
        // then MainMenu.CreateAndStartGame's calls, with the menu's own default flag and
        // GameParameters.GetDefaultParameters(mode, preset). The stock calls are
        // NewSaveStarter's three steps; this verb runs nothing between create and start.
        private void CreateAndStartNewGame(NewGamePending p, double elapsed)
        {
            string saveDir = NewSaveStarter.ResolveSaveDirectory(p.Save);
            var deleted = new NewSaveStarter.DeleteResult();
            try
            {
                NewSaveStarter.DeleteSaveFolderLikeStockOverwrite(
                    saveDir, TestCommandNewGame.ShouldPreserveSaveEntry, deleted);
            }
            catch (Exception ex)
            {
                ParsekLog.Error(Tag, $"newgame delete failed path={saveDir} deletedFiles={Int(deleted.Files)} " +
                    $"deletedDirs={Int(deleted.Dirs)}: {ex.GetType().Name}: {ex.Message}");
                FinishNewGame("ERROR", p, TestCommandNewGame.DeleteFailedReason + " " + ex.GetType().Name, elapsed);
                return;
            }

            MainMenu menu = Object.FindObjectOfType<MainMenu>();
            p.FlagUrl = TestCommandNewGame.ResolveFlagUrl(menu != null ? menu.DefaultFlagURL : null);
            ParsekLog.Info(Tag, TestCommandNewGame.FormatCreateLine(
                p.Mode, p.Preset, p.Save, p.FlagUrl, deleted.Files, deleted.Dirs, deleted.Preserved));

            try
            {
                Game.Modes stockMode = ToStockMode(p.Mode);
                GameParameters parameters = GameParameters.GetDefaultParameters(stockMode, ToStockPreset(p.Preset));
                // CreateNewGame, then onGameNewStart when a game came back, in stock's order.
                Game game = NewSaveStarter.CreateGame(p.Save, stockMode, parameters, p.FlagUrl);
                if (game == null)
                {
                    FinishNewGame("ERROR", p, TestCommandNewGame.CreateFailedReason + " null-game", elapsed);
                    return;
                }
                ParsekLog.Info(Tag,
                    $"newgame created title='{HighLogic.CurrentGame.Title}' saveFolder={HighLogic.SaveFolder} " +
                    $"seed={HighLogic.CurrentGame.Seed.ToString(CultureInfo.InvariantCulture)} " +
                    "onGameNewStart=fired - starting the game (Game.Start -> SPACECENTER)");
                p.Phase = NewGamePhase.Starting;
                p.ReadyPolls = 0;
                loadSceneChangeSeen = false;
                // The game stock now holds (CreateGame stored it there), as stock starts it.
                NewSaveStarter.StartGame(HighLogic.CurrentGame);
            }
            catch (Exception ex)
            {
                ParsekLog.Error(Tag, $"newgame create failed save={p.Save}: {ex.GetType().Name}: {ex.Message}");
                FinishNewGame("ERROR", p, TestCommandNewGame.CreateFailedReason + " " + ex.GetType().Name, elapsed);
            }
        }

        private void FinishNewGame(string verdict, NewGamePending p, string msg, double elapsed)
        {
            string id = completionId; long seq = completionSeq; string verb = completionVerb;
            newGamePending = null;
            ClearTwoPhase();
            if (verdict != "OK" || p == null)
            {
                ParsekLog.Error(Tag, $"newgame error {msg} elapsed={elapsed.ToString("F1", CultureInfo.InvariantCulture)}s");
                EmitExecutedTerminal(id, seq, verb, "ERROR", null, msg, dequeueHead: true);
                return;
            }

            Game game = HighLogic.CurrentGame;
            double? funds = Funding.Instance != null ? Funding.Instance.Funds : (double?)null;
            double? science = ResearchAndDevelopment.Instance != null
                ? (double)ResearchAndDevelopment.Instance.Science : (double?)null;
            double? rep = Reputation.Instance != null ? (double)Reputation.Instance.reputation : (double?)null;
            List<KeyValuePair<string, string>> payload = TestCommandNewGame.BuildCompletePayload(
                p.Mode, p.Preset, p.Save, HighLogic.LoadedScene.ToString(),
                game != null ? game.Seed : -1, funds, science, rep);
            if (p.RacePlan != null)
                payload = TestCommandRaceSetup.BuildCompletePayload(p.RacePlan, payload);
            ParsekLog.Info(Tag, TestCommandNewGame.FormatCompleteLine(payload, elapsed));
            EmitExecutedTerminal(id, seq, verb, "OK", payload, null, dequeueHead: true);
        }
    }
}
