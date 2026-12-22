using System;
using System.Globalization;
using Object = UnityEngine.Object;

namespace Parsek.TestCommands
{
    /// <summary>
    /// The shared-boot half of <c>FlushAndQuit</c>: <c>stay=menu</c> unloads the finished
    /// lane's game to the main menu and hands the command channel to the next lane, so the
    /// harness can fly several lanes in one KSP process (<c>run.py --shared-boot</c>,
    /// docs/dev/plans/plan-harness-shared-boot.md). Every decision is in the pure
    /// <see cref="TestCommandFlushAndQuit"/>.
    ///
    /// <para>It saves nothing: <c>stay=flush</c> did, and the harness has copied the save away
    /// by now. The unload goes past Parsek's scene-exit interceptor, so no merge dialog can
    /// hold it. What a fresh process would give the next lane and no save load resets is
    /// reset here: the log's rate-limit memory and the settings sidecar's in-memory copy.</para>
    /// </summary>
    public partial class ParsekTestCommandAddon
    {
        private int sharedBootMenuPolls;
        private bool sharedBootChannelRestartArmed;

        private void StartSharedBootMenuReturn()
        {
            sharedBootMenuPolls = 0;
            ParsekLog.Info(Tag,
                $"flushandquit stay=menu: unloading scene={HighLogic.LoadedScene} " +
                $"game-loaded={Bool(HighLogic.CurrentGame != null)}, nothing saved");
            ClearGuiMockSessionOnExit("shared-boot");
            ClearDetachedBatchRelaxation("shared-boot");
            if (HighLogic.LoadedScene != GameScenes.MAINMENU)
            {
                if (TimeWarp.fetch != null)
                    TimeWarp.SetRate(0, true, false);
                ParsekFlight.LoadScenePastTheSceneExitInterceptor(GameScenes.MAINMENU, "shared-boot-lane-end");
            }
            SetExecResult(PendingVerdict, null, null);
        }

        private void TryCompleteSharedBootMenuReturn(double now)
        {
            TestCommandScene scene = MapScene(HighLogic.LoadedScene);
            bool menuPresent = scene == TestCommandScene.MainMenu && Object.FindObjectOfType<MainMenu>() != null;
            sharedBootMenuPolls = TestCommandExitToMainMenu.IsMainMenuUp(
                scene, HighLogic.CurrentGame != null, menuPresent) ? sharedBootMenuPolls + 1 : 0;
            double elapsed = now - completionStartedAt;
            MainMenuExitCompletion decision = TestCommandExitToMainMenu.DecideCompletion(
                elapsed, TestCommandFlushAndQuit.BoundaryBudgetSeconds, sharedBootMenuPolls);
            if (decision == MainMenuExitCompletion.StillWaiting) return;

            string id = completionId; long seq = completionSeq; string verb = completionVerb;
            string elapsedText = elapsed.ToString("F1", CultureInfo.InvariantCulture);
            ClearTwoPhase();
            if (decision != MainMenuExitCompletion.CompleteOk)
            {
                ParsekLog.Error(Tag, $"flushandquit stay=menu timeout scene={scene} elapsed={elapsedText}s");
                EmitExecutedTerminal(id, seq, verb, "ERROR", null,
                    TestCommandFlushAndQuit.BoundaryTimeoutReason, dequeueHead: true);
                return;
            }
            // The harness cuts the lanes apart at this line in KSP.log. Stock flushes that file only
            // every few lines (KSPLog.LogToFile, flushEvery) and a settled menu logs nothing more, so
            // the line would sit in the buffer until the harness gives up.
            bool instantFlush = GameSettings.LOG_INSTANT_FLUSH;
            GameSettings.LOG_INSTANT_FLUSH = true;
            try
            {
                ParsekLog.Info(Tag, $"flushandquit stay=menu: main menu settled elapsed={elapsedText}s, "
                    + "waiting for the next lane's command channel");
            }
            finally
            {
                GameSettings.LOG_INSTANT_FLUSH = instantFlush;
            }
            sharedBootChannelRestartArmed = true;
            // In a game mode Parsek stays out of, the prefix never took the one-shot token.
            SceneExitInterceptor.s_AllowNextLoadScene = false;
            EmitExecutedTerminal(id, seq, verb, "OK", TestCommandFlushAndQuit.BuildMenuPayload(), null, dequeueHead: true);
        }

        /// <summary>
        /// The next lane's channel files replaced the last lane's: forget the read cursor and
        /// every id, exactly as a new process starts. Until then the finished lane's file is
        /// fully read, so nothing is replayed.
        /// </summary>
        private void TakeRestartedChannel(long fileLength)
        {
            if (!TestCommandFlushAndQuit.ChannelRestarted(
                    sharedBootChannelRestartArmed, fileLength, commandByteOffset))
                return;
            sharedBootChannelRestartArmed = false;
            commandByteOffset = 0;
            lineCounter = 0;
            processedIds.Clear();
            queuedIds.Clear();
            journalPhases.Clear();
            ParsekSettingsPersistence.ForgetLoadedState();
            ParsekLog.ResetRateLimits();
        }
    }
}
