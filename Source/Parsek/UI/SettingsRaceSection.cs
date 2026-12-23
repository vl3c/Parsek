using System;
using UnityEngine;

namespace Parsek
{
    internal enum SettingsRaceButton { Check, ChangeFolder, ChangePlayer, SyncNow }

    /// <summary>
    /// The Multiplayer section of the Settings window (multiplayer plan R1-18; design 7.2): where the
    /// shared folder is and what the last look at it found, how far the exchange is, and the player's name and look. It is there
    /// in a running race only, in both interface modes.
    ///
    /// <para>The window is too narrow for a path or for pictures, so both are changed in the race setup
    /// dialog. The shared folder is read when a button is pressed and never while drawing: a folder a
    /// sync program keeps online can hold a read for seconds.</para>
    /// </summary>
    internal sealed class SettingsRaceSection
    {
        internal const string Header = "Multiplayer";
        private const int PathShown = 36;
        /// <summary>The Settings window's two-line hover strip.</summary>
        internal const int HoverMost = 71;
        private const float ButtonWidth = 58f, SyncButtonWidth = 78f, SwatchSize = 14f;

        private string lastShown;

        /// <summary>What the last pass drew: whether a folder is set, the line under it, and the player's.</summary>
        internal bool FolderShown { get; private set; }
        internal string StatusShown { get; private set; }
        internal string PlayerShown { get; private set; }
        /// <summary>The line on the exchange; empty without a folder.</summary>
        internal string SyncShown { get; private set; }

        /// <summary>Whether what the section says has changed since the last pass, and with it perhaps its height.</summary>
        internal bool Draw(GUIStyle header)
        {
            RaceSession session = RaceSession.Current;
            if (session == null)
                return false;
            string path = session.HasFolder ? session.Local.SharedFolderPath : null;
            string status = RaceSettingsText.Status(session.HasFolder, session.FolderSeen);
            string name = "You: " + RaceText.TypedName(session.DisplayName);
            SettingsRaceButton? pressed = null;

            GUILayout.Label(Header, header);
            GUILayout.BeginHorizontal();
            GUILayout.Label("Shared folder");
            Button(session, SettingsRaceButton.Check, "Check", RaceSettingsText.CheckHover, ref pressed);
            Button(session, SettingsRaceButton.ChangeFolder, "Change", RaceSettingsText.ChangeFolderHover, ref pressed);
            GUILayout.EndHorizontal();
            GUILayout.Label(path == null ? new GUIContent(RaceSettingsText.NoFolder)
                : new GUIContent(RaceSetupText.EndOfPath(path, PathShown), RaceSetupText.EndOfPath(path, HoverMost)));
            GUILayout.Label(status);

            string sync = !session.HasFolder ? ""
                : session.FolderWaitsForNextScene ? RaceSettingsText.NextScene : RaceSettingsText.Sync(session.Sync.Report, DateTime.UtcNow);
            GUILayout.BeginHorizontal();
            GUILayout.Label(sync);
            Button(session, SettingsRaceButton.SyncNow, "Sync now", RaceSettingsText.SyncHover, ref pressed, SyncButtonWidth);
            GUILayout.EndHorizontal();

            GUILayout.BeginHorizontal();
            TypedLabel(name);
            Button(session, SettingsRaceButton.ChangePlayer, "Change", RaceSettingsText.ChangePlayerHover, ref pressed);
            GUILayout.EndHorizontal();
            GUILayout.BeginHorizontal();
            DrawLook(session.Look);
            GUILayout.EndHorizontal();

            if (pressed != null)
                Press(session, pressed.Value);

            FolderShown = path != null;
            StatusShown = status;
            PlayerShown = name;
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
            if (button == SettingsRaceButton.Check)
                RacePlayerSettings.CheckOwnFolder(session, RaceSharedFolder.Open);
            else if (button == SettingsRaceButton.SyncNow)
                session.Sync.RequestSyncNow();
            else if (button == SettingsRaceButton.ChangeFolder)
                RaceSetupDialog.InGame(session).ChangeFolder();
            else
                RaceSetupDialog.InGame(session).ChangePlayer();
        }

        /// <summary>A name shows as it was typed, never read as a text style.</summary>
        private static void TypedLabel(string text)
        {
            GUIStyle label = GUI.skin.label;
            bool rich = label.richText;
            label.richText = false;
            GUILayout.Label(text);
            label.richText = rich;
        }

        private static void DrawLook(int look)
        {
            Rect swatch = GUILayoutUtility.GetRect(SwatchSize, SwatchSize, GUILayout.Width(SwatchSize));
            if (look < 0)
            {
                GUILayout.Label("No color and suit yet.");
                return;
            }
            RaceLook row = RaceLookTable.LookAt(look);
            Color before = GUI.color;
            GUI.color = new Color32((byte)(row.UiRgb >> 16), (byte)(row.UiRgb >> 8), (byte)row.UiRgb, 255);
            GUI.DrawTexture(new Rect(swatch.x, swatch.y + 4f, SwatchSize, SwatchSize), Texture2D.whiteTexture);
            GUI.color = before;
            GUILayout.Label("Suit: " + RaceSetupDialog.SuitName(row.Suit));
        }

        private static void Button(RaceSession session, SettingsRaceButton button, string text, string hover,
            ref SettingsRaceButton? pressed, float width = ButtonWidth)
        {
            string blocked = WhyGreyed(session, button);
            bool enabled = GUI.enabled;
            GUI.enabled = enabled && blocked == null;
            bool clicked = GUILayout.Button(new GUIContent(text, blocked ?? hover), GUILayout.Width(width));
            DisabledHoverEcho.CarryLastControl(blocked == null, blocked);
            GUI.enabled = enabled;
            if (clicked && blocked == null)
                pressed = button;
        }
    }
}
