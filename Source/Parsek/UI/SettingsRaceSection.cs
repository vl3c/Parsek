using UnityEngine;

namespace Parsek
{
    /// <summary>
    /// The Multiplayer section of the Settings window (multiplayer plan R1-18; design 7.2): where the
    /// shared folder is and what the last look at it found, and the player's name and look. It is there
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
        private const float ButtonWidth = 58f, SwatchSize = 14f;

        private string lastShown;

        /// <summary>Whether what the section says has changed since the last pass, and with it perhaps its height.</summary>
        internal bool Draw(GUIStyle header)
        {
            RaceSession session = RaceSession.Current;
            if (session == null)
                return false;
            string path = session.HasFolder ? session.Local.SharedFolderPath : null, freeze;
            string status = RaceSettingsText.Status(session.HasFolder, session.FolderSeen);
            string name = "You: " + RaceText.CleanName(session.DisplayName);
            string blocked = RaceFreeze.WritesAllowed(out freeze) ? null : RaceSettingsText.WhyBlocked(freeze);
            string blockedHere = blocked ?? (path == null ? RaceSettingsText.SetFolderFirst : null);

            GUILayout.Label(Header, header);
            GUILayout.BeginHorizontal();
            GUILayout.Label("Shared folder");
            bool check = Button("Check", RaceSettingsText.CheckHover, blockedHere);
            bool changeFolder = Button("Change", RaceSettingsText.ChangeFolderHover, blocked);
            GUILayout.EndHorizontal();
            GUILayout.Label(path == null ? new GUIContent(RaceSettingsText.NoFolder)
                : new GUIContent(RaceSetupText.EndOfPath(path, PathShown), RaceSetupText.EndOfPath(path, HoverMost)));
            GUILayout.Label(status);

            GUILayout.BeginHorizontal();
            GUILayout.Label(name);
            bool changePlayer = Button("Change", RaceSettingsText.ChangePlayerHover, blockedHere);
            GUILayout.EndHorizontal();
            GUILayout.BeginHorizontal();
            DrawLook(session.Look);
            GUILayout.EndHorizontal();

            if (check)
                RacePlayerSettings.CheckOwnFolder(session, RaceSharedFolder.Open);
            else if (changeFolder)
                RaceSetupDialog.InGame(session).ChangeFolder();
            else if (changePlayer)
                RaceSetupDialog.InGame(session).ChangePlayer();

            string shown = path + "|" + status + "|" + name;
            bool changed = shown != lastShown;
            lastShown = shown;
            return changed;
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

        private static bool Button(string text, string hover, string blocked)
        {
            bool enabled = GUI.enabled;
            GUI.enabled = enabled && blocked == null;
            bool pressed = GUILayout.Button(new GUIContent(text, blocked ?? hover), GUILayout.Width(ButtonWidth));
            DisabledHoverEcho.CarryLastControl(blocked == null, blocked);
            GUI.enabled = enabled;
            return pressed && blocked == null;
        }
    }
}
