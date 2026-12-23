using System;
using System.Collections.Generic;
using System.Linq;
using TMPro;
using UnityEngine;
using UnityEngine.UI;
using Object = UnityEngine.Object;

namespace Parsek.TestCommands
{
    /// <summary>
    /// The applier of <c>UiAction op=setup</c>; what it accepts and answers is
    /// <see cref="TestCommandUiSetup"/>'s. It works on the live window alone, not on the dialog object
    /// behind it, so what a lane reads is what a player sees, and every press goes through the control's
    /// own handler. It outlives the scene, so a step that starts a game is answered in that game.
    /// </summary>
    public partial class ParsekTestCommandAddon
    {
        private sealed class UiSetupPending
        {
            internal UiSetupRequest Request;
            /// <summary>-1 while Start New is not Parsek's yet: it is taken a few frames into the menu.</summary>
            internal int StartFrame = -1;
            internal int GamePolls;
        }

        private UiSetupPending uiSetupPending;

        private void UiActionSetupOp(ParsedCommand cmd)
        {
            UiSetupRequest request;
            string reason;
            if (!TestCommandUiSetup.TryParse(key => ArgOrNull(cmd, key), out request, out reason))
            {
                ParsekLog.Warn(Tag, "uiaction setup rejected reason=" + reason);
                SetExecResult("REJECTED", null, reason);
                return;
            }
            PopupDialog window;
            UiSetupSight sight = ReadSetup(out window);
            var pending = new UiSetupPending { Request = request };
            UiSetupPart part = null;
            if (request.Act == UiSetupAct.Open)
                reason = sight.Page != TestCommandUiSetup.PageClosed ? TestCommandUiSetup.PageDiffersReason : OpenSetup(request.From, pending);
            else if (request.Act == UiSetupAct.Escape)
                reason = window == null ? TestCommandUiSetup.NoPageReason : null;
            else if (request.Act != UiSetupAct.Read)
                TestCommandUiSetup.TryFind(sight, request, out part, out reason);
            if (reason != null)
            {
                ParsekLog.Warn(Tag, TestCommandUiSetup.FormatRejected(request, sight.Page, reason));
                SetExecResult("REJECTED", null, reason + " page=" + sight.Page);
                return;
            }
            if (request.Act != UiSetupAct.Open)
            {
                pending.StartFrame = Time.frameCount;
                Apply(request, part, window);
            }
            uiSetupPending = pending;
            uiActionPending = new UiActionPending { Op = UiActionOp.Setup };
            SetExecResult(PendingVerdict, null, null);
        }

        /// <summary>A Settings button is pressed at once, Start New by the poll once Parsek has it. A REJECTED reason, or null.</summary>
        private static string OpenSetup(string from, UiSetupPending pending)
        {
            if (from == TestCommandUiSetup.FromStartNew)
                return HighLogic.LoadedScene == GameScenes.MAINMENU ? null : TestCommandUiSetup.WrongSceneReason;
            RaceSession session = RaceSession.Current;
            if (session == null)
                return TestCommandUiSetup.NoRaceReason;
            SettingsRaceButton button = from == TestCommandUiSetup.FromCheck ? SettingsRaceButton.Check
                : from == TestCommandUiSetup.FromSync ? SettingsRaceButton.SyncNow
                : from == TestCommandUiSetup.FromFolder ? SettingsRaceButton.ChangeFolder : SettingsRaceButton.ChangePlayer;
            if (SettingsRaceSection.WhyGreyed(session, button) != null)
                return TestCommandUiSetup.GreyedReason;
            pending.StartFrame = Time.frameCount;
            SettingsRaceSection.Press(session, button);
            return null;
        }

        private static void Apply(UiSetupRequest request, UiSetupPart part, PopupDialog window)
        {
            switch (request.Act)
            {
                case UiSetupAct.Type:
                    ((TMP_InputField)part.Handle).text = request.Text;
                    break;
                case UiSetupAct.Pick:
                    ((Toggle)part.Handle).isOn = true;
                    break;
                case UiSetupAct.Press:
                    ((Button)part.Handle).onClick.Invoke();
                    break;
                case UiSetupAct.Escape:
                    // As PopupDialog.Update answers the key (decompiled KSP 1.12.5).
                    window.OnDismiss();
                    window.Dismiss();
                    break;
            }
        }

        private void TryCompleteUiActionSetup(double now)
        {
            UiSetupPending pending = uiSetupPending;
            double seconds = now - completionStartedAt;
            if (pending.StartFrame < 0 && seconds < TestCommandUiSetup.PageSeconds)
            {
                ParsekRaceMenu ours = Object.FindObjectOfType<ParsekRaceMenu>();
                MainMenu menu = Object.FindObjectOfType<MainMenu>();
                if (ours == null || !ours.Installed || menu == null || SetupMenuDead(menu))
                    return;
                pending.StartFrame = Time.frameCount;
                menu.newGameBtn.onTap();
                return;
            }
            UiSetupSight sight = ReadSetup(out _);
            pending.GamePolls = SetupGameStands() ? pending.GamePolls + 1 : 0;
            sight.GameRuns = pending.GamePolls >= TestCommandUiSetup.GamePolls;
            string problem = TestCommandUiSetup.TimeoutReason;
            int frames = Time.frameCount - pending.StartFrame;
            if (pending.StartFrame >= 0
                && !TestCommandUiSetup.IsOver(sight, pending.Request.Then, frames, seconds, out problem))
                return;

            string id = completionId, verb = completionVerb;
            long seq = completionSeq;
            uiSetupPending = null;
            ClearTwoPhase();
            List<KeyValuePair<string, string>> payload = TestCommandUiSetup.BuildPayload(pending.Request, sight);
            string line = TestCommandUiSetup.FormatLine(pending.Request, payload, problem, frames);
            if (problem == null)
            {
                ParsekLog.Info(Tag, line);
                EmitExecutedTerminal(id, seq, verb, "OK", payload, null, dequeueHead: true);
                return;
            }
            ParsekLog.Error(Tag, line);
            EmitExecutedTerminal(id, seq, verb, "ERROR", null, problem + " page=" + sight.Page, dequeueHead: true);
        }

        private static bool SetupGameStands()
        {
            return HighLogic.LoadedScene == GameScenes.SPACECENTER && HighLogic.CurrentGame != null
                && RaceSession.Current != null && ParsekScenario.Instance != null && ParsekUI.ActiveInstance != null;
        }

        /// <summary>Without the focus stock itself keeps the whole menu locked (<c>MainMenu.OnApplicationFocus</c>).</summary>
        private static bool SetupMenuDead(MainMenu menu)
        {
            return menu.newGameBtn.IsButtonLocked() && InputLockManager.GetControlLock("applicationFocus") == ControlTypes.None;
        }

        // ---- what stands on the screen ----

        private static UiSetupSight ReadSetup(out PopupDialog window)
        {
            var sight = new UiSetupSight
            {
                OurLock = InputLockManager.GetControlLock(RaceSetupDialog.LockId) != ControlTypes.None,
                StockLock = InputLockManager.GetControlLock(TestCommandUiSetup.StockLock) != ControlTypes.None,
            };
            MainMenu menu = HighLogic.LoadedScene == GameScenes.MAINMENU ? Object.FindObjectOfType<MainMenu>() : null;
            sight.MenuDead = menu != null && SetupMenuDead(menu);
            window = null;
            foreach (PopupDialog popup in Object.FindObjectsOfType<PopupDialog>())
            {
                string page = TestCommandUiSetup.PageOf(popup.dialogToDisplay?.name);
                if (page == null)
                    continue;
                sight.Windows++;
                if (window != null && page == TestCommandUiSetup.PageStock)
                    continue;
                window = popup;
                sight.Page = page;
            }
            if (window != null)
            {
                foreach (DialogGUIBase part in window.dialogToDisplay.Options)
                    ReadSetupPart(part, null, sight.Parts);
            }
            return sight;
        }

        private static void ReadSetupPart(DialogGUIBase part, DialogGUIBase row, List<UiSetupPart> parts)
        {
            // A hidden part is not there for a player, and nothing in it is. A group may have no object of its own.
            if (part == null || (part.uiItem != null && !part.uiItem.activeInHierarchy))
                return;
            UiSetupPart seen = part.uiItem == null ? null : ReadSetupControl(part, row);
            if (seen != null)
                parts.Add(seen);
            // The lines on a tile are its label, not texts of the page.
            if (seen != null && seen.Kind == UiSetupPartKind.Choice)
                return;
            foreach (DialogGUIBase child in part.children)
                ReadSetupPart(child, part, parts);
        }

        /// <summary>Null for a part that is only layout.</summary>
        private static UiSetupPart ReadSetupControl(DialogGUIBase part, DialogGUIBase row)
        {
            if (part is DialogGUITextInput)
            {
                TMP_InputField input = part.uiItem.GetComponent<TMP_InputField>();
                return new UiSetupPart
                {
                    Kind = UiSetupPartKind.Field, Label = SetupText(row?.children.OfType<DialogGUILabel>().FirstOrDefault()),
                    Value = input.text, Live = input.interactable, Handle = input,
                };
            }
            var toggle = part as DialogGUIToggle;
            if (toggle != null)
                return new UiSetupPart
                {
                    Kind = UiSetupPartKind.Choice, Label = SetupChoiceText(toggle), Live = toggle.toggle.interactable,
                    On = toggle.toggle.isOn, Handle = toggle.toggle,
                };
            var button = part as DialogGUIButton;
            if (button != null)
            {
                Button control = part.uiItem.GetComponent<Button>();
                return new UiSetupPart
                {
                    Kind = UiSetupPartKind.Button,
                    Label = button.OptionText == RaceSetupDialog.CancelText ? TestCommandUiSetup.CancelLabel
                        : TestCommandUiSetup.Clean(button.OptionText),
                    Live = control != null && control.interactable, Handle = control,
                };
            }
            var text = part as DialogGUILabel;
            return text == null ? null : new UiSetupPart { Kind = UiSetupPartKind.Text, Label = SetupText(text) };
        }

        /// <summary>What the label shows now, without the end of a folder's path.</summary>
        private static string SetupText(DialogGUILabel label)
        {
            if (label == null)
                return "";
            string text = label.text != null ? label.text.text : label.OptionText;
            int path = text == null ? -1 : text.IndexOf(RaceSetupDialog.PathEndsIn, StringComparison.Ordinal);
            return TestCommandUiSetup.Clean(path < 0 ? text : text.Substring(0, path));
        }

        /// <summary>A plain switch has a text of its own, a suit or a save the lines on its tile.</summary>
        private static string SetupChoiceText(DialogGUIToggle toggle)
        {
            string[] lines = toggle.uiItem.GetComponentsInChildren<TextMeshProUGUI>()
                .Select(line => TestCommandUiSetup.Clean(line.text)).Where(line => line.Length > 0).ToArray();
            return lines.Length > 0 ? string.Join(" / ", lines) : TestCommandUiSetup.Clean(toggle.label);
        }
    }
}
