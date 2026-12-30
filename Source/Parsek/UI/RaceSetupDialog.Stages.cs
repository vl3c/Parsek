using System;
using System.Collections.Generic;
using System.Runtime.CompilerServices;

namespace Parsek
{
    /// <summary>
    /// The dialog at the end of a stage (design 7.10; owner, 2026-12-28): who won, and play another stage, play on
    /// without points, or stop. It opens once for an end (<c>ParsekRaceStageEnd</c>) and from "What next..." in the
    /// Space Race window. What can be chosen follows the shares that come in while it stands.
    /// </summary>
    internal partial class RaceSetupDialog
    {
        /// <summary>What the page says now; another text makes it anew.</summary>
        private string stageText;
        private RaceBoard stageBoard;
        private bool stageCanChoose;
        private string newEnd;

        internal void AskWhatNext()
        {
            // Without a finished stage there is nothing to say.
            if (ReadStage() != null)
                Press(RaceSetupAct.WhatNext);
        }

        /// <summary>What the shares say now; null while a stage runs, or without a board.</summary>
        private SpaceRaceView ReadStage()
        {
            stageBoard = session.Sync.Board;
            stageCanChoose = session.Sync.CanChoose;
            SpaceRaceView view = session.Runtime.View();
            return view?.Winners == null ? null : view;
        }

        /// <param name="about">What the first button does, or why it does nothing yet.</param>
        private string StageText(SpaceRaceView view, out string about)
        {
            RaceSyncDriver sync = session.Sync;
            about = sync.CanChoose ? SpaceRaceText.PlayStageDoes(sync.OwnChoice, sync.Offered) : SpaceRaceText.OwnFirst;
            string choices = SpaceRaceText.Choices(view, sync.OwnChoice, sync.Offered, sync.Now);
            return SpaceRaceText.AtTheEnd(view, sync.WaitsFor) + (choices.Length > 0 ? "\n" + choices : "");
        }

        private List<DialogGUIBase> StageEndPage()
        {
            string does, text = StageText(ReadStage(), out does);
            stageText = text + "|" + does;
            bool hasChosen = session.Sync.OwnChoice.HasValue;
            // Names stand as they were typed.
            DialogGUILabel said = WhiteLabel(RaceText.ForDialog(text)), about = WhiteLabel(RaceText.ForDialog(does));
            typedText.Add(said);
            typedText.Add(about);
            return new List<DialogGUIBase>
            {
                said,
                Choice(SpaceRaceText.PlayStage, PlayAnotherStage, about, session.Sync.CanChoose),
                Choice(SpaceRaceText.PlayOn, PlayOn, WhiteLabel((hasChosen ? SpaceRaceText.PlayOnTakesBack : "") + SpaceRaceText.PlayOnAbout), true),
                Choice(SpaceRaceText.StopHere, RaceSetupAct.Stop, WhiteLabel(SpaceRaceText.StopHereAbout), true),
            };
        }

        /// <summary>Accepts the end that a rival chose, or asks for one.</summary>
        internal void PlayAnotherStage()
        {
            DateTime? to = session.Sync.Offered?.To;
            Press(to.HasValue && session.Sync.Choose(to) ? RaceSetupAct.Saved : RaceSetupAct.NewStage);
        }

        internal void PlayOn()
        {
            if (session.Sync.OwnChoice.HasValue)
                session.Sync.Choose(null);
            Press(RaceSetupAct.Cancel);
        }

        private List<DialogGUIBase> NewStagePage()
        {
            DateTime? own = session.Sync.OwnChoice;
            newEnd = newEnd ?? (own.HasValue && RaceStages.IsFarEnough(own.Value, session.Sync.Now) ? RaceSetupText.EndToType(own.Value.ToLocalTime())
                : RaceSetupText.EndToOffer(session.Sync.Now.ToLocalTime()));
            return new List<DialogGUIBase>
            {
                WhiteLabel(SpaceRaceText.StageLength),
                FieldRow("Ends on (your time):", newEnd, "2027-01-31 20:00", 16, text => newEnd = text),
                EndButtonRow(false, text => newEnd = text),
                WhiteLabel(() => changeAnswer),
                BottomRow(Button("Back", RaceSetupAct.Back), Button(CancelText, RaceSetupAct.Cancel), CallButton("Choose", () => StartStage(newEnd))),
            };
        }

        internal void StartStage(string typed)
        {
            DateTime? end;
            string problem = !RaceSetupText.TryReadEnd(typed, out end) || end == null ? SpaceRaceText.StageEndUnreadable
                : !RaceStages.IsStageLength(end.Value, session.Sync.Now) ? SpaceRaceText.StageLength
                : !session.Sync.Choose(end.Value) ? SpaceRaceText.StageNotNow : null;
            if (problem == null)
                Press(RaceSetupAct.Saved);
            else
                changeAnswer = Problem(problem);
        }

        private List<DialogGUIBase> StoppingPage()
        {
            return new List<DialogGUIBase> { WhiteLabel(SpaceRaceText.Stopping), BottomRow(Button(CancelText, RaceSetupAct.Cancel)) };
        }

        /// <summary>A page of the stages came up or went.</summary>
        private void OnStagePage(RaceSetupPage from, RaceSetupPage to, RaceSetupAct act)
        {
            if (to == RaceSetupPage.Stopping)
                session.Sync.StopPlaying(true);
            else if (from == RaceSetupPage.Stopping && act != RaceSetupAct.Stopped)
                session.Sync.StopPlaying(false);
        }

        /// <summary>Runs in the window's own update, as <see cref="Search"/>.</summary>
        internal void WatchStages()
        {
            if (opening)
                return;
            if (Page == RaceSetupPage.Stopping)
            {
                if (session.Sync.IsStopDone)
                    LeaveGame();
                return;
            }
            if (session.Sync.Board == stageBoard && session.Sync.CanChoose == stageCanChoose)
                return;
            SpaceRaceView view = ReadStage();
            if (view == null)
            {
                // Another player started the next stage.
                Press(RaceSetupAct.Cancel);
                return;
            }
            string does;
            if (Page == RaceSetupPage.StageEnd && StageText(view, out does) + "|" + does != stageText)
                ShowOrStock(Popup);
        }

        private void LeaveGame()
        {
            if (!TrySaveGame())
            {
                Press(RaceSetupAct.Cancel);
                ParsekLog.ScreenMessage(SpaceRaceText.NotSaved, 6f);
                return;
            }
            Press(RaceSetupAct.Stopped);
            ParsekLog.Info(Tag, "The player stopped: to the main menu");
            GoToMainMenu();
        }

        // What stock's own Quit to Main Menu does at the Space Center (decompiled KSP 1.12.5, KSCPauseMenu): it saves, then loads the menu.

        [MethodImpl(MethodImplOptions.NoInlining)]
        protected virtual bool TrySaveGame()
        {
            try
            {
                return !string.IsNullOrEmpty(GamePersistence.SaveGame("persistent", HighLogic.SaveFolder, SaveMode.OVERWRITE));
            }
            catch (Exception ex)
            {
                ParsekLog.Error(Tag, "The game was not saved before leaving: " + ex);
                return false;
            }
        }

        [MethodImpl(MethodImplOptions.NoInlining)]
        protected virtual void GoToMainMenu()
        {
            HighLogic.LoadScene(GameScenes.MAINMENU);
        }
    }
}
