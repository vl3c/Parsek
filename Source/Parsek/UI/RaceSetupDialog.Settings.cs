using System;
using System.Collections.Generic;
using UnityEngine;

namespace Parsek
{
    /// <summary>
    /// The two pages the Multiplayer section of Settings opens in a running race (multiplayer plan
    /// R1-18): the shared folder, and the player's name and look. What may be saved is
    /// <see cref="RacePlayerSettings"/>'s to say.
    /// </summary>
    internal partial class RaceSetupDialog
    {
        private const string MoveName = "ParsekRaceSetupMove";

        // Null at the main menu, where the host is there instead.
        private readonly RaceSession session;
        private readonly IRaceFolder ownFiles;
        private readonly Func<string, IRaceSharedFolder> openFolder;
        private readonly Func<RaceSetupArt> readArtInGame;

        private string newFolder, newName, changeAnswer = " ";
        private int newLook;
        private RaceStatus others;

        internal RaceSetupDialog(RaceSession session, IRaceFolder ownFiles,
            Func<string, IRaceSharedFolder> openFolder, Func<RaceSetupArt> readArtInGame)
        {
            this.session = session;
            this.ownFiles = ownFiles;
            this.openFolder = openFolder;
            this.readArtInGame = readArtInGame;
        }

        internal static RaceSetupDialog InGame(RaceSession session)
        {
            // What stock's own save list wears in a running game (decompiled KSP 1.12.5, KSCPauseMenu),
            // so a page looks there as it does at the main menu, whose own skin object is gone.
            return new RaceSetupDialog(session, RaceFolder.ForCurrentSave(), RaceSharedFolder.Open,
                () => new RaceSetupArt { Skin = UISkinManager.GetSkin("MainMenuSkin") });
        }

        internal void ChangeFolder()
        {
            newFolder = session.Local != null ? session.Local.SharedFolderPath ?? "" : "";
            Press(RaceSetupAct.ChangeFolder);
        }

        /// <summary>
        /// Opens nothing when the folder cannot say who has which look; the section's status line then
        /// says why (<see cref="RaceSession.FolderSeen"/>).
        /// </summary>
        internal void ChangePlayer()
        {
            others = RacePlayerSettings.ReadPlayers(session, openFolder, out _);
            if (others == null)
                return;
            newName = session.DisplayName ?? "";
            // A look somebody else had first is not his any more, and its tile is greyed.
            newLook = others.Clash != null ? others.Clash.Look : session.Look;
            Press(RaceSetupAct.ChangePlayer);
        }

        private List<DialogGUIBase> ChangeFolderPage()
        {
            var parts = new List<DialogGUIBase> { WhiteLabel("Type or paste the path of the folder this game is shared in.") };
            parts.AddRange(FolderParts(newFolder, text => newFolder = text, () => newFolder,
                () => CheckNewFolder() != RaceFolderUse.None, () => changeAnswer));
            parts.Add(BottomRow(Button(CancelText, RaceSetupAct.Cancel), CallButton("Save", () =>
            {
                RaceFolderUse use = CheckNewFolder();
                if (use == RaceFolderUse.MoveHere)
                    AskToMove();
                else if (use != RaceFolderUse.None)
                    SaveFolder(false);
            })));
            return parts;
        }

        private List<DialogGUIBase> ChangePlayerPage()
        {
            if (art.Suits == null)
                art.Suits = RaceSuitPictures.Read();
            var parts = new List<DialogGUIBase>
            {
                FieldRow("Your name:", newName, null, RaceText.MaxNameLength, text => newName = text),
                new DialogGUILabel("Your color and suit:", true),
                SuitRow(newLook, look => newLook = look, WhoHas),
                WhiteLabel("The others see it once your game has been shared again."),
            };
            if (others.StillArriving)
                parts.Add(WhiteLabel(Problem("The files of a player are still on their way, so a color here can be taken.")));
            parts.Add(WhiteLabel(() => changeAnswer));
            parts.Add(BottomRow(Button(CancelText, RaceSetupAct.Cancel), CallButton("Save", () => SavePlayer(newName, newLook))));
            return parts;
        }

        private string WhoHas(int look)
        {
            PlayerManifest player = RaceSlots.WhoHasLook(others.Seats, look, session.Link.PlayerId);
            return player == null ? null : RaceText.CleanName(player.DisplayName);
        }

        private RaceFolderUse CheckNewFolder()
        {
            string reason;
            RaceFolderUse use = RacePlayerSettings.CheckFolder(session, newFolder, openFolder, out reason);
            changeAnswer = reason != null ? Problem(RaceSettingsText.ForReason(reason)) : RaceSettingsText.FoundIn(use);
            return use;
        }

        internal void SaveFolder(bool moveHere)
        {
            string reason;
            if (RacePlayerSettings.TrySetFolder(session, newFolder, moveHere, ownFiles, openFolder, out reason))
            {
                Press(RaceSetupAct.Saved);
                return;
            }
            changeAnswer = Problem(RaceSettingsText.ForReason(reason));
            ShowOrStock(Popup);
        }

        internal void SavePlayer(string name, int look)
        {
            string reason;
            if (RacePlayerSettings.TrySetPlayer(session, name, look, ownFiles, openFolder, out reason))
            {
                Press(RaceSetupAct.Saved);
                return;
            }
            // Somebody can have taken the look since, so the tiles are drawn again from the folder.
            others = RacePlayerSettings.ReadPlayers(session, openFolder, out _) ?? others;
            changeAnswer = Problem(RaceSettingsText.ForReason(reason));
            ShowOrStock(Popup);
        }

        /// <summary>Stock's confirmation dialog in the page's place; anything but yes comes back to the page.</summary>
        private void AskToMove()
        {
            var centre = new Vector2(0.5f, 0.5f);
            PopupDialog question = PopupDialog.SpawnPopupDialog(centre, centre,
                new MultiOptionDialog(MoveName, RaceSettingsText.MoveWarning, "Move the game to this folder?", null,
                    new DialogGUIButton("Move it", () => SaveFolder(true), true),
                    new DialogGUIButton(CancelText, () => ShowOrStock(null), true)),
                false, null);
            PopupDialog page = Popup;
            Popup = question;
            question.OnDismiss = () => ShowOrStock(null);
            question.onDestroy.AddListener(() => OnWindowGone(question));
            MenuNavigation.SpawnMenuNavigation(question.gameObject, UnityEngine.UI.Navigation.Mode.Vertical, true);
            Dismiss(page);
        }
    }
}
