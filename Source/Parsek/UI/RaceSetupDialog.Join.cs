using System;
using System.Collections.Generic;
using TMPro;
using UnityEngine;
using UnityEngine.UI;

namespace Parsek
{
    /// <summary>The Join pages (multiplayer plan R1-17).</summary>
    internal partial class RaceSetupDialog
    {
        private readonly RaceJoinForm join = new RaceJoinForm();
        internal string joinAnswer = " ";

        private List<DialogGUIBase> JoinFolderPage()
        {
            var parts = new List<DialogGUIBase> { WhiteLabel(RaceSetupText.ConnectJoin), WhiteLabel(RaceSetupText.HowToWin) };
            parts.AddRange(FolderParts(join.SharedFolder, text => join.SharedFolder = text, () => join.SharedFolder,
                () => ReadRace(), () => joinAnswer));
            parts.Add(BottomRow(Button("Back", RaceSetupAct.Back), Button(CancelText, RaceSetupAct.Cancel),
                CallButton("Next", () =>
                {
                    if (ReadRace())
                        Press(RaceSetupAct.Next);
                })));
            return parts;
        }

        private List<DialogGUIBase> JoinSeatPage()
        {
            DialogGUILabel name = WhiteLabel(RaceText.ForDialog(join.GameName));
            typedText.Add(name);
            var parts = new List<DialogGUIBase>
            {
                name,
                WhiteLabel(join.Rules(ModeText)),
                PlayerNameRow(join.DisplayName, text => join.DisplayName = text),
                new DialogGUILabel("Your color:", true),
                ColorRow(join.Look, join.Pick, join.WhoHasLook),
                new DialogGUILabel("Your suit:", true),
                SuitRow(join.Suit, suit => join.Suit = suit),
                new DialogGUIHorizontalLayout(false, false, 8f, new RectOffset(), TextAnchor.MiddleLeft,
                    CallButton("Check again", () => ReadRaceAgain(null)), WhiteLabel(RaceSetupText.PlayersFound(join.PlayersFound))),
            };
            if (join.NoRoom != null)
                parts.Insert(parts.Count - 1, WhiteLabel(join.NoRoom));
            if (join.StillArriving)
            {
                parts.Add(WhiteLabel(Problem("The files of a player are still on their way, so a color or a space center here can be taken.")));
                parts.Add(new DialogGUIToggle(join.JoinAnyway, "Join anyway", on => join.JoinAnyway = on, RowWidth, ControlHeight));
            }
            foreach (string note in join.Notes())
                parts.Add(WhiteLabel(note));
            DialogGUIButton go = CallButton("Join", () => JoinNow(join.Request(), null));
            go.OptionInteractableCondition = () => join.CanJoin;
            parts.Add(BottomRow(Button("Back", RaceSetupAct.Back), Button(CancelText, RaceSetupAct.Cancel), go));
            return parts;
        }

        /// <summary>Reads the folder into the form. False when there is no race to join; the form then keeps the last one.</summary>
        internal bool ReadRace()
        {
            RaceJoinView view;
            RaceInstall install;
            string reason;
            if (!host.ReadRace(join.SharedFolder, out view, out install, out reason))
            {
                joinAnswer = Problem(RaceSetupText.ForReason(reason));
                return false;
            }
            join.Show(view, install);
            joinAnswer = Page == RaceSetupPage.JoinFolder ? RaceSetupText.PlayersFound(join.PlayersFound) : " ";
            return true;
        }

        /// <summary>The second page over what the folder holds now, with <paramref name="reason"/>'s line when a join was refused.</summary>
        internal void ReadRaceAgain(string reason)
        {
            ReadRace();
            if (reason != null)
                joinAnswer = Problem(RaceSetupText.ForReason(reason));
            ShowOrStock(Popup);
        }

        /// <param name="accepted">The warning the player has answered with Continue; null at first.</param>
        internal void JoinNow(RaceJoinRequest request, string accepted)
        {
            string reason, warning = null;
            if (host.Join(request, text => (warning = text) == accepted, out reason))
                Press(RaceSetupAct.Started);
            else if (reason == RaceSetupReasons.ContentNotConfirmed)
            {
                joinAnswer = " ";
                AskUnscored(warning, () => JoinNow(request, warning));
            }
            else
                ReadRaceAgain(reason);
        }
    }
}
