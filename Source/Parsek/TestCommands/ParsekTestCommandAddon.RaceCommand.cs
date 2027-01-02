using System;
using System.Collections.Generic;

namespace Parsek.TestCommands
{
    /// <summary>
    /// The thin applier for the automation-only <c>RaceCommand</c> verb; the contract is on
    /// <see cref="TestCommandRaceCommand"/>. <c>status</c> reads the race's shared
    /// folder once, inside the call, and writes nothing; <c>set-folder</c> writes this PC's
    /// <c>local.cfg</c>; <c>sync</c> is polled until the exchange is done, gives it its frames while
    /// it waits, as the race's host does, and reads the save's own race directory;
    /// <c>offline</c> and <c>online</c> set one switch of the transport; <c>clock</c> sets the time a multiplayer
    /// game reads; <c>press</c> is polled until the button is there.
    /// </summary>
    public partial class ParsekTestCommandAddon
    {
        /// <summary>The <c>sync</c> that is waited for asked for a poll of its own.</summary>
        private bool raceSyncNow;

        /// <summary>The button that is waited for; null while it is a <c>sync</c>.</summary>
        private string racePressButton;
        /// <summary>The answer for "Stop here", which was pressed; it goes out at the main menu.</summary>
        private List<KeyValuePair<string, string>> raceLeaving;
        private int raceLeftPolls;

        private void RaceCommandImpl(ParsedCommand cmd)
        {
            string action = ArgOrNull(cmd, TestCommandRaceCommand.ActionKey);
            string reason = TestCommandRaceCommand.ParseAction(action);
            if (reason != null)
            {
                ParsekLog.Warn(Tag, $"racecommand rejected reason={reason} action={action ?? string.Empty}");
                SetExecResult("REJECTED", null, reason);
                return;
            }
            if (action == TestCommandRaceCommand.ActionSetFolder)
            {
                SetRaceFolder(ArgOrNull(cmd, TestCommandRaceCommand.PathKey));
                return;
            }
            if (action == TestCommandRaceCommand.ActionSync)
            {
                BeginRaceSync(ArgOrNull(cmd, TestCommandRaceCommand.NowKey));
                return;
            }
            if (action == TestCommandRaceCommand.ActionOffline || action == TestCommandRaceCommand.ActionOnline)
            {
                HoldRaceOffline(action);
                return;
            }
            if (action == TestCommandRaceCommand.ActionClock)
            {
                SetRaceClock(ArgOrNull(cmd, TestCommandRaceCommand.AheadKey));
                return;
            }
            if (action == TestCommandRaceCommand.ActionPress)
            {
                BeginRacePress(ArgOrNull(cmd, TestCommandRaceCommand.ButtonKey));
                return;
            }
            RaceRuntime race = RaceRuntime.Current;
            List<KeyValuePair<string, string>> payload = TestCommandRaceCommand.BuildStatusPayload(
                RaceGate.HasRaceMark, RaceGate.IsRaceActive, RaceGate.CurrentReason, RaceGate.CurrentLink,
                race?.Session, race?.ReadStatus(OwnPlayerHasLaunched()), ParsekRaceBoot.OwnDisclosure(ReadUniversalTimeOrZero()));
            ParsekLog.Info(Tag, TestCommandRaceCommand.FormatLine(payload));
            SetExecResult("OK", payload, null);
        }

        private void SetRaceFolder(string path)
        {
            RaceSession session = RaceSession.Current;
            string reason = path == null ? TestCommandRaceCommand.MissingArgReason + " " + TestCommandRaceCommand.PathKey
                : session == null ? TestCommandRaceCommand.NoRaceReason : null;
            string before = session?.Local?.SharedFolderPath;
            if (reason != null || !RacePlayerSettings.TrySetFolder(session, path, false, RaceFolder.ForCurrentSave(),
                    RaceSharedFolder.Open, out reason))
            {
                string verdict = TestCommandRaceCommand.SetFolderVerdict(reason);
                ParsekLog.Warn(Tag, $"racecommand set-folder {verdict.ToLowerInvariant()} reason={reason}");
                SetExecResult(verdict, null, reason);
                return;
            }
            List<KeyValuePair<string, string>> payload = TestCommandRaceCommand.BuildSetFolderPayload(
                session, before != session.Local.SharedFolderPath);
            ParsekLog.Info(Tag, TestCommandRaceCommand.FormatLine(payload));
            SetExecResult("OK", payload, null);
        }

        private void HoldRaceOffline(string action)
        {
            bool offline = action == TestCommandRaceCommand.ActionOffline;
            List<KeyValuePair<string, string>> payload = TestCommandRaceCommand.BuildHoldPayload(
                action, RaceMainThreadTransport.HeldOffline != offline);
            RaceMainThreadTransport.HeldOffline = offline;
            ParsekLog.Info(Tag, TestCommandRaceCommand.FormatLine(payload));
            SetExecResult("OK", payload, null);
        }

        private void SetRaceClock(string raw)
        {
            TimeSpan ahead = TimeSpan.Zero;
            string reason = raw == null ? TestCommandRaceCommand.MissingArgReason + " " + TestCommandRaceCommand.AheadKey
                : !TestCommandRaceCommand.TryParseAhead(raw, DateTime.UtcNow, out ahead) ? TestCommandRaceCommand.AheadInvalidReason : null;
            if (reason != null)
            {
                ParsekLog.Warn(Tag, "racecommand clock rejected reason=" + reason);
                SetExecResult("REJECTED", null, reason);
                return;
            }
            RaceClock.AheadForTesting = ahead;
            List<KeyValuePair<string, string>> payload = TestCommandRaceCommand.BuildClockPayload(ahead, new RaceClock().UtcNow);
            ParsekLog.Info(Tag, TestCommandRaceCommand.FormatLine(payload));
            SetExecResult("OK", payload, null);
        }

        private void BeginRacePress(string button)
        {
            string reason = string.IsNullOrEmpty(button) ? TestCommandRaceCommand.MissingArgReason + " " + TestCommandRaceCommand.ButtonKey
                : RaceSession.Current == null ? TestCommandRaceCommand.NoRaceReason : null;
            if (reason != null)
            {
                ParsekLog.Warn(Tag, "racecommand press rejected reason=" + reason);
                SetExecResult("REJECTED", null, reason);
                return;
            }
            racePressButton = button;
            raceLeaving = null;
            raceLeftPolls = 0;
            SetExecResult(PendingVerdict, null, null);
        }

        private void TryCompleteRacePress(double now)
        {
            string id = completionId, verb = completionVerb, text = racePressButton, dialog = null;
            long seq = completionSeq;
            DialogGUIButton button = raceLeaving != null ? null : FindRaceButton(text, out dialog);
            List<KeyValuePair<string, string>> payload = null;
            if (button != null)
            {
                payload = TestCommandRaceCommand.BuildPressPayload(dialog, text);
                // Before what the button does, so that the log tells it in the order it happened.
                ParsekLog.Info(Tag, TestCommandRaceCommand.FormatLine(payload));
                DialogGuiButtonOptionSelectedMethod.Invoke(button, null);
                if (text == SpaceRaceText.StopHere)
                {
                    raceLeaving = payload;
                    return;
                }
            }
            else if (raceLeaving != null)
            {
                TestCommandScene scene = MapScene(HighLogic.LoadedScene);
                raceLeftPolls = TestCommandExitToMainMenu.IsMainMenuUp(scene, HighLogic.CurrentGame != null,
                    scene == TestCommandScene.MainMenu && UnityEngine.Object.FindObjectOfType<MainMenu>() != null) ? raceLeftPolls + 1 : 0;
                if (TestCommandExitToMainMenu.DecideCompletion(0, 1, raceLeftPolls) == MainMenuExitCompletion.CompleteOk)
                    payload = raceLeaving;
            }
            if (payload != null)
            {
                racePressButton = null;
                ClearTwoPhase();
                EmitExecutedTerminal(id, seq, verb, "OK", payload, null, dequeueHead: true);
                return;
            }
            if (!DeferralBudget.ShouldTimeout(completionStartedAt, now, DeferralBudget.BudgetSeconds(verb)))
                return;
            racePressButton = null;
            ClearTwoPhase();
            ParsekLog.Warn(Tag, $"racecommand press error reason={TestCommandRaceCommand.PressTimeoutReason} button={text}");
            EmitExecutedTerminal(id, seq, verb, "ERROR", null, TestCommandRaceCommand.PressTimeoutReason, dequeueHead: true);
        }

        /// <summary>The button with this text in an open multiplayer dialog or the welcome window, when it can be pressed; else null.</summary>
        private static DialogGUIButton FindRaceButton(string text, out string dialog)
        {
            dialog = null;
            if (PopupDialogToDisplayField == null || MultiOptionDialogNameField == null || DialogGuiButtonOptionSelectedMethod == null)
                return null;
            foreach (PopupDialog popup in UnityEngine.Object.FindObjectsOfType<PopupDialog>())
            {
                var shown = PopupDialogToDisplayField.GetValue(popup) as MultiOptionDialog;
                dialog = shown == null ? null : MultiOptionDialogNameField.GetValue(shown) as string;
                if (dialog == null || !dialog.StartsWith(RaceSetupDialog.NamePrefix, StringComparison.Ordinal))
                    continue;
                DialogGUIButton button = FindButtonByText(popup, text);
                if (button != null && IsInteractable(button))
                    return button;
            }
            // KSP's welcome window of a new career, which the dialog at the end of a stage waits for.
            DialogGUIButton welcome = FindNewGameIntroButton(out _);
            if (welcome == null || welcome.OptionText != text)
                return null;
            dialog = TestCommandRaceCommand.WelcomeDialog;
            return welcome;
        }

        private void BeginRaceSync(string nowArg)
        {
            RaceSession session = RaceSession.Current;
            string frozen;
            if (RaceFreeze.WritesAllowed(out frozen))
                frozen = null;
            string reason = nowArg != null && nowArg != TestCommandRaceCommand.NowTrue ? TestCommandRaceCommand.NowInvalidReason
                : TestCommandRaceCommand.DecideSyncStart(session != null, session != null && session.HasFolder,
                    HighLogic.LoadedScene == GameScenes.FLIGHT, frozen);
            if (reason != null)
            {
                ParsekLog.Warn(Tag, "racecommand sync rejected reason=" + reason);
                SetExecResult("REJECTED", null, reason);
                return;
            }
            raceSyncNow = nowArg != null;
            racePressButton = null;
            if (raceSyncNow)
                session.Sync.RequestSyncNow();
            SetExecResult(PendingVerdict, null, null);
        }

        private void TryCompleteRaceCommand(double now)
        {
            if (racePressButton != null)
                TryCompleteRacePress(now);
            else
                TryCompleteRaceSync(now);
        }

        private void TryCompleteRaceSync(double now)
        {
            string id = completionId, verb = completionVerb;
            long seq = completionSeq;
            RaceSession session = RaceSession.Current;
            double seconds = now - completionStartedAt;
            // What this player shares is final when it ends: the numbers of a flight go out in a share of their own, after the flight's.
            bool works = session != null && (session.Sync.Step() || session.Sync.HasNumbersToShare);
            string lastSync = session?.Runtime.ReadLastSync();
            if (session != null && (raceSyncNow ? TestCommandRaceCommand.IsRequestedSyncDone(session.Sync.IsSyncRequested, seconds, works)
                    : TestCommandRaceCommand.IsSyncDone(session.Local?.LastSyncRealTime, lastSync, seconds, works)))
            {
                List<KeyValuePair<string, string>> payload = TestCommandRaceCommand.BuildSyncPayload(lastSync,
                    session.Runtime.ReadOwnStanding(), session.Runtime.ReadRivals());
                ClearTwoPhase();
                ParsekLog.Info(Tag, TestCommandRaceCommand.FormatLine(payload));
                EmitExecutedTerminal(id, seq, verb, "OK", payload, null, dequeueHead: true);
                return;
            }
            string reason = session == null ? TestCommandRaceCommand.NoRaceReason
                : DeferralBudget.ShouldTimeout(completionStartedAt, now, DeferralBudget.BudgetSeconds(verb))
                    ? TestCommandRaceCommand.SyncTimeoutReason : null;
            if (reason == null)
                return;
            ClearTwoPhase();
            ParsekLog.Warn(Tag, "racecommand sync error reason=" + reason);
            EmitExecutedTerminal(id, seq, verb, "ERROR", null, reason, dequeueHead: true);
        }

        /// <summary>
        /// The player's first launch is behind him: a flight on the timeline, one being recorded or
        /// waiting for its merge, or a vessel in the world.
        /// </summary>
        private static bool OwnPlayerHasLaunched()
        {
            return EffectiveState.ComputeERS().Count > 0
                || PendingTreeSlot.HasPendingTree
                || ParsekFlight.HasLiveRecorderForTagging()
                || ParsekRaceBoot.HasOwnVessel();
        }
    }
}
