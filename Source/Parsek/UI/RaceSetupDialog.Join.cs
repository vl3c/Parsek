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
        private const string StartOverName = "ParsekRaceSetupStartOver";

        private readonly RaceJoinForm join = new RaceJoinForm();
        internal string joinAnswer = " ";

        private List<DialogGUIBase> JoinFolderPage()
        {
            var parts = new List<DialogGUIBase> { WhiteLabel("Type or paste the path of the folder your friend shared with you.") };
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
            DialogGUILabel name = WhiteLabel(join.GameName);
            typedText.Add(name);
            var parts = new List<DialogGUIBase>
            {
                name,
                WhiteLabel(join.Rules(ModeText)),
                FieldRow("Your name:", join.DisplayName, null, RaceText.MaxNameLength, text => join.DisplayName = text),
                new DialogGUILabel("Your color and suit:", true),
                SuitRow(join.Look, join.Pick, join.WhoHasLook),
                WhiteLabel(join.Site()),
                new DialogGUIHorizontalLayout(false, false, 8f, new RectOffset(), TextAnchor.MiddleLeft,
                    CallButton("Check again", () => ReadRaceAgain(null)), WhiteLabel(RaceSetupText.PlayersFound(join.PlayersFound))),
            };
            if (join.StillArriving)
            {
                parts.Add(WhiteLabel(Problem("The files of a player are still on their way, so a color or a space center here can be taken.")));
                parts.Add(new DialogGUIToggle(join.JoinAnyway, "Join anyway", on => join.JoinAnyway = on, RowWidth, ControlHeight));
            }
            foreach (string note in join.Notes())
                parts.Add(WhiteLabel(note));
            if (join.Players.Count > 0)
            {
                parts.Add(new DialogGUILabel("Lost your save? Start over as:", true));
                parts.Add(new DialogGUIHorizontalLayout(false, false, 6f, new RectOffset(), TextAnchor.MiddleLeft,
                    join.Players.ConvertAll(NameButton).ToArray()));
            }
            parts.Add(WhiteLabel(() => joinAnswer));
            DialogGUIButton go = CallButton("Join", () => JoinNow(join.Request()));
            go.OptionInteractableCondition = () => join.CanJoin;
            parts.Add(BottomRow(Button("Back", RaceSetupAct.Back), Button(CancelText, RaceSetupAct.Cancel), go));
            return parts;
        }

        private DialogGUIBase NameButton(PlayerManifest player)
        {
            var button = new DialogGUIButton(RaceText.TypedName(player.DisplayName), () =>
            {
                ReadFields();
                AskStartOver(player.PlayerId);
            }, 104f, -1f, false)
            {
                textLabelOptions = new DialogGUIButton.TextLabelOptions
                {
                    enableWordWrapping = false,
                    OverflowMode = TextOverflowModes.Ellipsis,
                },
            };
            nameButtons.Add(button);
            return button;
        }

        /// <summary>Reads the folder into the form. False when there is no race to join; the form then keeps the last one.</summary>
        private bool ReadRace()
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
        private void ReadRaceAgain(string reason)
        {
            ReadRace();
            if (reason != null)
                joinAnswer = Problem(RaceSetupText.ForReason(reason));
            ShowOrStock(Popup);
        }

        private void JoinNow(RaceJoinRequest request)
        {
            string reason;
            if (host.Join(request, out reason))
                Press(RaceSetupAct.Started);
            else
                ReadRaceAgain(reason);
        }

        /// <summary>
        /// The player as the folder has him now: flights he shared since the page was read are lost too.
        /// Null, with the page's line saying why, when the folder does not give him.
        /// </summary>
        internal PlayerManifest ReadPlayerAgain(string playerId)
        {
            if (!ReadRace())
                return null;
            PlayerManifest player = join.Players.Find(p => p.PlayerId == playerId);
            if (player == null)
                joinAnswer = Problem(RaceSetupText.ForReason(RaceSetupReasons.PlayerUnknown));
            return player;
        }

        /// <summary>Stock's confirmation dialog in the page's place; anything but yes comes back to the page.</summary>
        internal void AskStartOver(string playerId)
        {
            PlayerManifest player = ReadPlayerAgain(playerId);
            if (player == null)
            {
                ShowOrStock(Popup);
                return;
            }
            PopupDialog question = SpawnWhole(
                new MultiOptionDialog(StartOverName, RaceJoinForm.StartOverWarning(player),
                    "Start over as " + RaceText.TypedName(player.DisplayName) + "?", null,
                    new DialogGUIButton("Start over", () => JoinNow(join.StartOverRequest(player)), true),
                    new DialogGUIButton(CancelText, () => ShowOrStock(null), true)),
                null, window =>
                {
                    foreach (TextMeshProUGUI text in window.GetComponentsInChildren<TextMeshProUGUI>(true))
                        text.richText = false;
                });
            PopupDialog page = Popup;
            Popup = question;
            Dismiss(page);
            question.OnDismiss = () => ShowOrStock(null);
            question.onDestroy.AddListener(() => OnWindowGone(question));
            MenuNavigation.SpawnMenuNavigation(question.gameObject, Navigation.Mode.Vertical, true);
        }
    }
}
