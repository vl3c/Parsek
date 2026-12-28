using System.Collections.Generic;
using System.Globalization;
using System.Reflection;
using KSP.Localization;
using UnityEngine;

namespace Parsek.TestCommands
{
    /// <summary>
    /// The thin Unity applier for the <c>DifficultySettings</c> verb; the contract and every
    /// decision are on <see cref="TestCommandDifficultySettings"/>.
    ///
    /// <para><b>STOCK DIALOG.</b> A change opens stock's own <c>DifficultyOptionsMenu</c> with
    /// the callback the pause menu's Settings page passes, writes the values its slider
    /// callbacks write (the same live <c>GameParameters</c> object), and presses the dialog's
    /// own Accept, so the event Parsek listens to is stock's.</para>
    /// </summary>
    public partial class ParsekTestCommandAddon
    {
        private DifficultySettingsChange difficultyChange;
        private DifficultySettingsValues difficultyExpected;
        private bool difficultyPressed;
        private int difficultyPhaseStartFrame;
        // Non-null only between Create and the press: what ClearTwoPhase must close.
        private DifficultyOptionsMenu difficultyMenu;

        private void DifficultySettingsImpl(ParsedCommand cmd)
        {
            string reason = TestCommandDifficultySettings.ParseChange(
                key => ArgOrNull(cmd, key), out DifficultySettingsChange change, out string badKey);
            if (reason != null)
            {
                RejectDifficultySettings(reason, $"arg={badKey} value={ArgOrNull(cmd, badKey)}");
                return;
            }

            Game game = HighLogic.CurrentGame;
            bool isCareer = game != null && game.Mode == Game.Modes.CAREER && game.Parameters != null;
            bool dialogOpen = FindPopupByName(TestCommandDifficultySettings.DialogName) != null;
            reason = TestCommandDifficultySettings.DecideGate(
                MapScene(HighLogic.LoadedScene), isCareer, !change.IsEmpty, dialogOpen);
            if (reason != null)
            {
                RejectDifficultySettings(reason, $"scene={HighLogic.LoadedScene} "
                    + $"mode={(game != null ? game.Mode.ToString() : "none")} dialogOpen={Bool(dialogOpen)}");
                return;
            }

            DifficultySettingsValues before = ReadDifficultySettings(game.Parameters);
            if (change.IsEmpty)
            {
                ParsekLog.Info(Tag, TestCommandDifficultySettings.FormatLine("read", before));
                SetExecResult("OK", TestCommandDifficultySettings.BuildPayload("read", before), null);
                return;
            }

            difficultyChange = change;
            difficultyExpected = TestCommandDifficultySettings.Expected(before, change);
            difficultyPressed = false;
            difficultyPhaseStartFrame = Time.frameCount;
            ParsekLog.Info(Tag, "difficultysettings open " + TestCommandDifficultySettings.FormatLine("before", before));
            // MiniSettings.OpenDifficultyOptions' call; there is no Settings page to hide here.
            difficultyMenu = DifficultyOptionsMenu.Create(
                game.Mode, game.Parameters, false,
                (pars, changed) => HighLogic.CurrentGame.Parameters = pars, null);
            SetExecResult(PendingVerdict, null, null);
        }

        private void TryCompleteDifficultySettings(double now)
        {
            double elapsed = now - completionStartedAt;
            double budget = DeferralBudget.BudgetSeconds(TestCommandDifficultySettings.Verb);
            bool expired = DeferralBudget.ShouldTimeout(completionStartedAt, now, budget);
            PopupDialog popup = FindPopupByName(TestCommandDifficultySettings.DialogName);
            bool lockHeld = InputLockManager.lockStack.ContainsKey(TestCommandDifficultySettings.ControlLockId);
            int frames = Time.frameCount - difficultyPhaseStartFrame;

            switch (TestCommandDifficultySettings.DecidePoll(
                difficultyPressed, popup != null, lockHeld, frames, expired))
            {
                case DifficultySettingsPollAction.NotYet:
                    return;

                case DifficultySettingsPollAction.ApplyAndAccept:
                {
                    GameParameters pars = HighLogic.CurrentGame.Parameters;
                    if (difficultyChange.AllowNegative.HasValue && !IsAllowNegativeSwitchLive(pars))
                    {
                        difficultyMenu = null;
                        PressDifficultyButton(popup, TestCommandDifficultySettings.CancelLabelTag);
                        FinishDifficultySettings("REJECTED",
                            TestCommandDifficultySettings.AllowNegativeLockedReason,
                            "the dialog's switch is greyed; pressed Cancel, nothing changed", elapsed);
                        return;
                    }
                    WriteDifficultySettings(pars, difficultyChange);
                    if (!PressDifficultyButton(popup, TestCommandDifficultySettings.AcceptLabelTag))
                    {
                        FinishDifficultySettings("ERROR", TestCommandDifficultySettings.ButtonNotFoundReason,
                            "label=" + TestCommandDifficultySettings.AcceptLabelTag, elapsed);
                        return;
                    }
                    difficultyPressed = true;
                    difficultyMenu = null;
                    difficultyPhaseStartFrame = Time.frameCount;
                    return;
                }

                case DifficultySettingsPollAction.Ok:
                {
                    DifficultySettingsValues live = ReadDifficultySettings(HighLogic.CurrentGame.Parameters);
                    if (!TestCommandDifficultySettings.SameSettings(live, difficultyExpected))
                    {
                        FinishDifficultySettings("ERROR", TestCommandDifficultySettings.NotAppliedReason,
                            TestCommandDifficultySettings.FormatLine("live", live), elapsed);
                        return;
                    }
                    string id = completionId; long seq = completionSeq; string verb = completionVerb;
                    ClearTwoPhase();
                    ParsekLog.Info(Tag, TestCommandDifficultySettings.FormatLine("set", live));
                    EmitExecutedTerminal(id, seq, verb, "OK",
                        TestCommandDifficultySettings.BuildPayload("set", live), null, dequeueHead: true);
                    return;
                }

                case DifficultySettingsPollAction.DialogNotFound:
                    FinishDifficultySettings("ERROR", TestCommandDifficultySettings.DialogNotFoundReason,
                        "dialog=" + TestCommandDifficultySettings.DialogName, elapsed);
                    return;

                case DifficultySettingsPollAction.DialogNotClosed:
                    FinishDifficultySettings("ERROR", TestCommandDifficultySettings.DialogNotClosedReason,
                        $"dialog={Bool(popup != null)} lock={Bool(lockHeld)}", elapsed);
                    return;

                case DifficultySettingsPollAction.Timeout:
                    TestCommandDiagnostics.Timeout(completionId, completionVerb, elapsed,
                        TestCommandDifficultySettings.TimeoutReason);
                    FinishDifficultySettings("ERROR", TestCommandDifficultySettings.TimeoutReason,
                        $"pressed={Bool(difficultyPressed)} dialog={Bool(popup != null)}", elapsed);
                    return;
            }
        }

        private void FinishDifficultySettings(string verdict, string reason, string detail, double elapsed)
        {
            string id = completionId; long seq = completionSeq; string verb = completionVerb;
            ClearTwoPhase();
            string line = $"difficultysettings {(verdict == "REJECTED" ? "rejected" : "error")} reason={reason} "
                + $"{detail} elapsed={elapsed.ToString("F1", CultureInfo.InvariantCulture)}s";
            if (verdict == "REJECTED") ParsekLog.Warn(Tag, line);
            else ParsekLog.Error(Tag, line);
            EmitExecutedTerminal(id, seq, verb, verdict, null, reason, dequeueHead: true);
        }

        // The dialog asks CustomParameterNode.Interactible for each switch, every frame.
        private static bool IsAllowNegativeSwitchLive(GameParameters pars)
        {
            var advanced = pars.CustomParams<GameParameters.AdvancedParams>();
            MemberInfo member = typeof(GameParameters.AdvancedParams).GetField(
                nameof(GameParameters.AdvancedParams.AllowNegativeCurrency));
            return advanced != null && member != null && advanced.Interactible(member, pars);
        }

        private static bool PressDifficultyButton(PopupDialog popup, string labelTag)
        {
            if (popup == null || DialogGuiButtonOptionSelectedMethod == null) return false;
            string label = Localizer.Format(labelTag);
            List<DialogGUIButton> buttons = GetDialogButtons(popup);
            for (int i = buttons.Count - 1; i >= 0; i--)
            {
                if (buttons[i] == null || buttons[i].OptionText != label) continue;
                DialogGuiButtonOptionSelectedMethod.Invoke(buttons[i], null);
                return true;
            }
            return false;
        }

        private static DifficultySettingsValues ReadDifficultySettings(GameParameters pars)
        {
            var advanced = pars.CustomParams<GameParameters.AdvancedParams>();
            bool? careerLock = CareerSettingsLock.AllowNegative;
            return new DifficultySettingsValues
            {
                FundsGain = pars.Career.FundsGainMultiplier,
                ScienceGain = pars.Career.ScienceGainMultiplier,
                RepGain = pars.Career.RepGainMultiplier,
                FundsLoss = pars.Career.FundsLossMultiplier,
                RepLoss = pars.Career.RepLossMultiplier,
                CrewRespawn = pars.Difficulty.MissingCrewsRespawn,
                AllowNegative = advanced != null && advanced.AllowNegativeCurrency,
                Preset = pars.preset.ToString(),
                AllowNegativeLock = careerLock.HasValue ? (careerLock.Value ? "on" : "off") : "none",
            };
        }

        private static void WriteDifficultySettings(GameParameters pars, DifficultySettingsChange change)
        {
            pars.Career.FundsGainMultiplier = change.FundsGain ?? pars.Career.FundsGainMultiplier;
            pars.Career.ScienceGainMultiplier = change.ScienceGain ?? pars.Career.ScienceGainMultiplier;
            pars.Career.RepGainMultiplier = change.RepGain ?? pars.Career.RepGainMultiplier;
            pars.Career.FundsLossMultiplier = change.FundsLoss ?? pars.Career.FundsLossMultiplier;
            pars.Career.RepLossMultiplier = change.RepLoss ?? pars.Career.RepLossMultiplier;
            pars.Difficulty.MissingCrewsRespawn = change.CrewRespawn ?? pars.Difficulty.MissingCrewsRespawn;
            if (change.AllowNegative.HasValue)
                pars.CustomParams<GameParameters.AdvancedParams>().AllowNegativeCurrency =
                    change.AllowNegative.Value;
        }

        // Called from ClearTwoPhase: a dialog left open by a timeout or a throw holds every
        // control lock, so it is cancelled.
        private void ResetDifficultySettingsState()
        {
            DifficultyOptionsMenu menu = difficultyMenu;
            difficultyMenu = null;
            difficultyPressed = false;
            if (menu == null) return;
            PressDifficultyButton(FindPopupByName(TestCommandDifficultySettings.DialogName),
                TestCommandDifficultySettings.CancelLabelTag);
        }

        private void RejectDifficultySettings(string reason, string detail)
        {
            ParsekLog.Warn(Tag, $"difficultysettings rejected reason={reason} {detail}");
            SetExecResult("REJECTED", null, reason);
        }
    }
}
