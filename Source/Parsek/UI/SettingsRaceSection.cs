using System;
using UnityEngine;

namespace Parsek
{
    internal enum SettingsRaceButton { ChangeFolder, ChangePlayer, SyncNow }

    /// <summary>
    /// The Multiplayer section of the Settings window (multiplayer plan R1-18; design 7.2): the player on one
    /// line, where the shared folder is and how the sharing stands. It is there in a running
    /// race only, in both interface modes.
    ///
    /// <para>The window is too narrow for a path or for the pictures to pick from, so both are changed in the race setup
    /// dialog. The shared folder is read by the exchange and when a button is pressed and never while drawing: a folder a
    /// sync program keeps online can hold a read for seconds.</para>
    /// </summary>
    internal sealed class SettingsRaceSection
    {
        internal const string Header = "Multiplayer";
        private const int PathShown = 36;
        /// <summary>The Settings window's two-line hover strip.</summary>
        internal const int HoverMost = 71;
        private const float PlayerHeight = 42f, ColorWidth = 16f;
        private const float PictureWidth = PlayerHeight * RaceSuitPictures.ShownWidth / RaceSuitPictures.ShownHeight;

        private Texture[] pictures;
        private GUIStyle nameStyle;
        private string lastShown;

        /// <summary>What the last pass drew: whether a folder is set, what the last look at it found, and the player.</summary>
        internal bool FolderShown { get; private set; }
        internal string StatusShown { get; private set; }
        internal string PlayerShown { get; private set; }
        /// <summary>The line on the exchange; empty without a folder.</summary>
        internal string SyncShown { get; private set; }

        /// <summary>Whether what the section says has changed since the last pass, and with it perhaps its height.</summary>
        /// <param name="sectionWidth">The width the window's sections have.</param>
        internal bool Draw(GUIStyle header, float sectionWidth)
        {
            RaceSession session = RaceSession.Current;
            if (session == null)
                return false;
            string path = session.HasFolder ? session.Local.SharedFolderPath : null;
            string status = RaceSettingsText.Status(session.HasFolder, session.FolderSeen);
            string sync = !session.HasFolder ? ""
                : session.FolderWaitsForNextScene ? RaceSettingsText.NextScene : RaceSettingsText.Sync(session.Sync.Report, DateTime.UtcNow);
            string name = RaceText.TypedName(session.DisplayName);
            SettingsRaceButton? pressed = null;

            GUILayout.Label(Header, header);
            float half = SettingsWindowPresentation.OptionCellWidth(sectionWidth, 2);
            GUILayout.BeginHorizontal();
            DrawPlayer(session.Look, session.Suit, name);
            Button(session, SettingsRaceButton.ChangePlayer, "Change player", RaceSettingsText.ChangePlayerHover, half, ref pressed, PlayerHeight);
            GUILayout.EndHorizontal();
            GUILayout.BeginHorizontal();
            GUILayout.Label("Shared folder:", GUILayout.ExpandWidth(true));
            Button(session, SettingsRaceButton.ChangeFolder, "Change folder", RaceSettingsText.ChangeFolderHover, half, ref pressed);
            GUILayout.EndHorizontal();
            GUILayout.Label(path == null ? new GUIContent(RaceSettingsText.NoFolder)
                : new GUIContent(RaceSetupText.EndOfPath(path, PathShown), RaceSetupText.EndOfPath(path, HoverMost)));
            if (RaceSettingsText.IsProblem(status))
                GUILayout.Label(status);
            if (sync.Length > 0)
                GUILayout.Label(sync);
            // Parsek syncs by itself, except where the line asks for this press (owner, 2026-12-29).
            if (RaceSettingsText.AsksForSyncNow(sync))
                Button(session, SettingsRaceButton.SyncNow, "Sync now", RaceSettingsText.SyncHover, half, ref pressed);

            if (pressed != null)
                Press(session, pressed.Value);

            FolderShown = path != null;
            StatusShown = status;
            PlayerShown = "You: " + name;
            SyncShown = sync;
            string shown = path + "|" + status + "|" + sync + "|" + name;
            bool changed = shown != lastShown;
            lastShown = shown;
            return changed;
        }

        /// <summary>The hover of a greyed button; null for a live one.</summary>
        internal static string WhyGreyed(RaceSession session, SettingsRaceButton button)
        {
            string freeze;
            if (!RaceFreeze.WritesAllowed(out freeze))
                return RaceSettingsText.WhyBlocked(freeze);
            return button != SettingsRaceButton.ChangeFolder && !session.HasFolder ? RaceSettingsText.SetFolderFirst
                : button == SettingsRaceButton.SyncNow && session.FolderWaitsForNextScene ? RaceSettingsText.NextScene : null;
        }

        internal static void Press(RaceSession session, SettingsRaceButton button)
        {
            if (button == SettingsRaceButton.SyncNow)
                session.Sync.RequestSyncNow();
            else if (button == SettingsRaceButton.ChangeFolder)
                RaceSetupDialog.InGame(session).ChangeFolder();
            else
                RaceSetupDialog.InGame(session).ChangePlayer();
        }

        /// <summary>The player on one line: a kerbal in his suit, his color as high as the kerbal, his name.</summary>
        private void DrawPlayer(int look, int suit, string name)
        {
            if (look >= 0)
            {
                Texture picture = PictureOf(suit);
                if (picture != null)
                    GUI.DrawTexture(Place(PictureWidth), picture, ScaleMode.ScaleToFit);
                int rgb = RaceLookTable.LookAt(look).UiRgb;
                Color before = GUI.color;
                GUI.color = new Color32((byte)(rgb >> 16), (byte)(rgb >> 8), (byte)rgb, 255);
                GUI.DrawTexture(Place(ColorWidth), Texture2D.whiteTexture);
                GUI.color = before;
            }
            // A name shows as it was typed, never read as a text style.
            if (nameStyle == null)
                nameStyle = new GUIStyle(GUI.skin.label)
                {
                    richText = false, wordWrap = false, clipping = TextClipping.Clip, fontStyle = FontStyle.Bold, alignment = TextAnchor.MiddleLeft,
                };
            // The name takes what the button leaves, whatever its own width.
            GUILayout.Label(name, nameStyle, GUILayout.MinWidth(0f), GUILayout.ExpandWidth(true), GUILayout.Height(PlayerHeight));
        }

        private static Rect Place(float width)
        {
            return GUILayoutUtility.GetRect(width, PlayerHeight, GUILayout.Width(width), GUILayout.Height(PlayerHeight));
        }

        /// <summary>The setup dialog's photograph of the suit; null where none could be taken.</summary>
        private Texture PictureOf(int suit)
        {
            // This section lives as long as its scene, and so do the pictures.
            if (pictures == null)
                pictures = RaceSuitPictures.OfThisScene();
            return pictures[suit];
        }

        /// <param name="rowHeight">Of a row higher than the button, which then stands in its middle.</param>
        private static void Button(RaceSession session, SettingsRaceButton button, string text, string hover,
            float width, ref SettingsRaceButton? pressed, float rowHeight = 0f)
        {
            string blocked = WhyGreyed(session, button);
            bool enabled = GUI.enabled;
            if (rowHeight > 0f)
            {
                GUILayout.BeginVertical(GUILayout.Width(width), GUILayout.Height(rowHeight));
                GUILayout.FlexibleSpace();
            }
            GUI.enabled = enabled && blocked == null;
            bool clicked = GUILayout.Button(new GUIContent(text, blocked ?? hover), GUILayout.Width(width));
            DisabledHoverEcho.CarryLastControl(blocked == null, blocked);
            GUI.enabled = enabled;
            if (rowHeight > 0f)
            {
                GUILayout.FlexibleSpace();
                GUILayout.EndVertical();
            }
            if (clicked && blocked == null)
                pressed = button;
        }
    }
}
