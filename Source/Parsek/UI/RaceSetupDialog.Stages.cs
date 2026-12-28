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
        private bool stageCanExtend;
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
            stageCanExtend = session.Sync.CanExtend;
            SpaceRaceView view = session.Runtime.View();
            return view?.Winners == null ? null : view;
        }

        private static string StageText(SpaceRaceView view, List<string> waitsFor, bool canExtend, out string blocked)
        {
            blocked = canExtend ? null : SpaceRaceText.WaitingFor(view, waitsFor);
            return SpaceRaceText.AtTheEnd(view, waitsFor);
        }

        private List<DialogGUIBase> StageEndPage()
        {
            string blocked, text = StageText(ReadStage(), session.Sync.WaitsFor, session.Sync.CanExtend, out blocked);
            stageText = text + "|" + blocked;
            // Names stand as they were typed.
            DialogGUILabel said = WhiteLabel(text), about = WhiteLabel(blocked ?? SpaceRaceText.PlayStageAbout);
            typedText.Add(said);
            typedText.Add(about);
            return new List<DialogGUIBase>
            {
                said,
                Choice(SpaceRaceText.PlayStage, RaceSetupAct.NewStage, about, blocked == null),
                Choice(SpaceRaceText.PlayOn, RaceSetupAct.Cancel, WhiteLabel(SpaceRaceText.PlayOnAbout), true),
                Choice(SpaceRaceText.StopHere, RaceSetupAct.Stop, WhiteLabel(SpaceRaceText.StopHereAbout), true),
            };
        }

        private List<DialogGUIBase> NewStagePage()
        {
            newEnd = newEnd ?? RaceSetupText.EndToOffer(DateTime.Now);
            return new List<DialogGUIBase>
            {
                WhiteLabel(SpaceRaceText.StageLength),
                FieldRow("Ends on (your time):", newEnd, "2027-01-31 20:00", 16, text => newEnd = text),
                WhiteLabel(() => changeAnswer),
                BottomRow(Button("Back", RaceSetupAct.Back), Button(CancelText, RaceSetupAct.Cancel), CallButton("Start", () => StartStage(newEnd))),
            };
        }

        internal void StartStage(string typed)
        {
            DateTime? end;
            string problem = !RaceSetupText.TryReadEnd(typed, out end) || end == null ? SpaceRaceText.StageEndUnreadable
                : !RaceSync.IsStageLength(end.Value, DateTime.UtcNow) ? SpaceRaceText.StageLength
                : !session.Sync.Extend(end.Value) ? SpaceRaceText.StageNotNow : null;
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
            if (session.Sync.Board == stageBoard && session.Sync.CanExtend == stageCanExtend)
                return;
            SpaceRaceView view = ReadStage();
            if (view == null)
            {
                // Another player started the next stage.
                Press(RaceSetupAct.Cancel);
                return;
            }
            string blocked;
            if (Page == RaceSetupPage.StageEnd && StageText(view, session.Sync.WaitsFor, session.Sync.CanExtend, out blocked) + "|" + blocked != stageText)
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
