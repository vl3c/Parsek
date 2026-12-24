using System;
using System.Runtime.CompilerServices;

namespace Parsek
{
    /// <summary>
    /// The check of the gameplay mods (R1-28), the tree and the parts before a race save's first scene (multiplayer plan R1-20), part of
    /// <see cref="ParsekRaceBoot.AllowsStart"/>. A race that allows play without scoring asks the player
    /// in stock's confirmation dialog, which answers later: the start is turned back meanwhile and
    /// asked again on Continue. An install that could not be read is asked about whatever the race allows,
    /// and refuses no save.
    ///
    /// <para>Decompiled KSP 1.12.5: F9 and the pause menu's Load do not go through <c>Game.Start</c>, so
    /// they never come here; and the race that runs already has its answer: mods do not change before a restart.</para>
    /// </summary>
    internal static class ParsekRaceContentGate
    {
        internal const string SourceDialog = "dialog";
        internal const string SourceSeam = "seam";
        internal const string LockId = "ParsekRaceContent";
        private const string QuestionName = "ContentWarning";
        private const string Tag = "Race";

        // The game whose start goes on without a question, and the automation seam's answer: each only
        // for as long as the one call of Game.Start runs.
        private static Game passFor;
        private static bool seamContinues;

        /// <summary>Set once, by the automation seam as it arms: nobody is there to click a dialog.</summary>
        private static bool seamArmed;

        /// <summary>Test seam: replaces stock's dialog; gets the text, and what Continue and Cancel do.</summary>
        internal static Action<string, Action, Action> ShowForTesting;

        internal static void ArmForSeam()
        {
            seamArmed = true;
        }

        internal static void ResetForTesting()
        {
            passFor = null;
            seamContinues = false;
            seamArmed = false;
            ShowForTesting = null;
        }

        /// <summary>Starts <paramref name="game"/>, whose player has already chosen to play without scoring.</summary>
        internal static void StartAccepted(Game game, Action start)
        {
            passFor = game;
            try
            {
                start();
            }
            finally
            {
                passFor = null;
            }
        }

        /// <summary>Starts a game with the seam's answer to the question it may bring up.</summary>
        internal static void StartForSeam(bool goOn, Action start)
        {
            seamContinues = goOn;
            try
            {
                start();
            }
            finally
            {
                seamContinues = false;
            }
        }

        /// <summary>
        /// Null when nothing of the mods, the tree and the parts keeps the game from starting, else the reason.
        /// <paramref name="waits"/>: it is no refusal yet, the player has been asked.
        /// </summary>
        /// <param name="askAgain">What Continue does.</param>
        /// <param name="folder">The save's race folder.</param>
        /// <param name="openShared"><see cref="RaceSharedFolder.Open"/>, or a test's own.</param>
        internal static string Judge(Game game, RaceLink link, bool bypassEntryCost, bool atMainMenu, Action askAgain, IRaceFolder folder,
            Func<string, IRaceSharedFolder> openShared, out bool waits)
        {
            waits = false;
            if ((passFor != null && ReferenceEquals(passFor, game))
                || (RaceGate.HasRaceMark && RaceGate.SameLink(RaceGate.CurrentLink, link)))
                return null;
            string missing = RaceGameTableFile.MakeKnown(link.ContentTableId, folder, openShared);
            if (missing != null)
                return RaceSetupReasons.With(RaceSetupReasons.ContentTableMissing, missing);
            if (link.ContentTableId != null && !RaceContentTables.IsKnown(link.ContentTableId))
                return RaceSetupReasons.ContentTableUnknown;
            string mods = JudgeMods(link.ContentTableId);
            if (mods != null || link.ContentTableId == null)
                return mods;
            bool asked = false;
            RaceContentDiff diff = ContentProbe.DiffFor(link, bypassEntryCost);
            string reason = RaceContentCheck.Ask(link.ContentTableId, diff, link.AllowUnscoredPlay, text =>
            {
                if (seamArmed)
                {
                    RaceContentCheck.LogChoice(seamContinues, SourceSeam);
                    return seamContinues;
                }
                // Nowhere else: the scene the player is in belongs to a game that is gone.
                if (!atMainMenu)
                    return diff.OnlyUnread && Say(text);
                asked = Show(text, askAgain);
                // Without a window nobody could ever start the save.
                return !asked;
            }, hasSave: true);
            waits = asked;
            return reason;
        }

        /// <summary>
        /// The gameplay mods have to be the game's, whatever it allows to be played without scoring. What cannot
        /// be read keeps no player out of his save.
        /// </summary>
        private static string JudgeMods(string tableId)
        {
            string reason;
            try
            {
                reason = RaceModCheck.CheckTable(tableId, RaceModProbe.Read());
            }
            catch (Exception ex)
            {
                ParsekLog.Error(Tag, "Reading the mods of this install: " + ex);
                return null;
            }
            ParsekLog.Info(Tag, "Mod check: result=" + (reason == null ? "pass" : "refuse") + " table=" + (tableId ?? "none"));
            return reason;
        }

        private static bool Show(string text, Action askAgain)
        {
            Action goOn = () =>
            {
                Unlock();
                RaceContentCheck.LogChoice(true, SourceDialog);
                askAgain();
            }, cancel = () =>
            {
                Unlock();
                RaceContentCheck.LogChoice(false, SourceDialog);
            };
            try
            {
                if (ShowForTesting != null)
                    ShowForTesting(text, goOn, cancel);
                else
                    ShowDialog(text, goOn, cancel);
                return true;
            }
            catch (Exception ex)
            {
                Unlock();
                ParsekLog.Error(Tag, "Content warning: no window, the game starts without the question: " + ex);
                Say(text);
                return false;
            }
        }

        /// <summary>The text where no window can be; the game starts.</summary>
        private static bool Say(string text)
        {
            ParsekLog.ScreenMessage(text, RaceLoadRefusal.MessageSeconds);
            return true;
        }

        [MethodImpl(MethodImplOptions.NoInlining)]
        private static void ShowDialog(string text, Action goOn, Action cancel)
        {
            InputLockManager.SetControlLock(ControlTypes.MAIN_MENU, LockId);
            PopupDialog window = RaceSetupDialog.SpawnQuestion(QuestionName, text, RaceSetupText.UnscoredTitle, RaceSetupText.UnscoredYes,
                goOn, cancel, RaceSetupDialog.Width);
            // A lock left behind by a window that a mod closed would keep the menu dead.
            window.onDestroy.AddListener(Unlock);
        }

        [MethodImpl(MethodImplOptions.NoInlining)]
        private static void Unlock()
        {
            InputLockManager.RemoveControlLock(LockId);
        }
    }
}
