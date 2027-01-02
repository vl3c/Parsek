using System.Collections;
using UnityEngine;

namespace Parsek.TestCommands
{
    /// <summary>
    /// GUI-seam partial: the applier for <c>UiAction op=warp</c>, in its two forms.
    ///
    /// <para><c>window=spawncontrol</c> presses the Real Spawn Control table's FIRST row
    /// warp button. <b>THE BUTTON'S OWN BODY, NOT A SECOND SPELLING OF IT.</b> The row
    /// button's click handler is one method, <c>SpawnControlUI.ExecuteRowWarp</c>, and this
    /// op reaches it through <c>SpawnControlUI.TryPressFirstRowWarpForTesting</c>, which
    /// builds the row from the same sort and the same <c>SpawnControlPresentation</c> row
    /// model the draw pass uses. So the <c>Real Spawn Control: warp to ...</c> line and the
    /// flight-controller warp it triggers are exactly the ones a player's click produces.
    /// No synthesised input and no new player-facing surface.</para>
    ///
    /// <para><c>window=timeline year= day= hour= minute= confirm=warp|cancel</c> enters the
    /// Timeline's warp date and presses "Warp to time" through
    /// <c>TimelineWindowUI.TryPressWarpToTimeForTesting</c>, which resolves the button state
    /// with the draw's own resolver and runs the click body the drawn button runs
    /// (<c>WarpToTimeController.RequestWarp</c>). That click spawns the confirm dialog
    /// synchronously (<c>PopupDialog.SpawnPopupDialog</c> builds the buttons in the call),
    /// and the chosen button is answered through its own <c>OptionSelected</c>, which runs
    /// its callback and the dismiss a click runs. Pure half:
    /// <see cref="TestCommandUiWarpTime"/>.</para>
    ///
    /// <para><b>A GREYED BUTTON IS NOT PRESSED.</b> Either form answers REJECTED
    /// <c>warp-button-disabled</c> with the button's own disabled-hover text rather than
    /// warping anyway. REJECTED rather than ERROR because nothing was acted on.</para>
    ///
    /// <para><b>PRESSED WHEN A MOUSE PRESSES.</b> Unity hands a window its clicks after the frame's physics
    /// steps and before any <c>Update</c>: the clock is a step ahead of the orbits stock measured. The
    /// <c>spawncontrol</c> form presses there (the step waits for it), not in the seam's own <c>Update</c>,
    /// where the two agree and a fault that needs the difference stays hidden (todo
    /// WARP-TO-REAL-ONE-STEP-OFF). <c>slow=</c> presses there in a frame of several physics steps
    /// (<see cref="TestCommandUiWarpSlow"/>).</para>
    ///
    /// <para><b>THE TIMELINE FORM IS ONE-PHASE.</b> Every warp is decided synchronously inside the click (or the
    /// confirm callback); what follows - a spawn at recording end, the Space Center load a
    /// rewind requests and the pending forward warp it runs - belongs to the playback loop
    /// and the consumer, which a lane observes through its own log contracts.</para>
    /// </summary>
    public partial class ParsekTestCommandAddon
    {
        private void UiActionWarpOp(ParsedCommand cmd, ParsekUI ui, UiWindowSpec spec)
        {
            if (!TestCommandUiAction.WindowHasWarpButton(spec.Name))
            {
                ParsekLog.Warn(Tag, "uiaction rejected reason="
                    + TestCommandUiAction.WarpUnsupportedWindowReason
                    + $" window={spec.Name}");
                SetExecResult("REJECTED", null,
                    $"{TestCommandUiAction.WarpUnsupportedWindowReason} window={spec.Name} "
                    + $"valid={TestCommandUiAction.WarpWindowNames}");
                return;
            }

            if (spec.Name == TestCommandUiAction.TimelineWindow)
            {
                UiActionTimelineWarpOp(cmd, ui, spec);
                return;
            }

            string stray = TestCommandUiWarpTime.FirstTimelineOnlyArg(cmd.Args);
            if (stray != null)
            {
                ParsekLog.Warn(Tag, "uiaction rejected reason="
                    + TestCommandUiWarpTime.ArgUnsupportedReason
                    + $" window={spec.Name} arg={stray}");
                SetExecResult("REJECTED", null,
                    $"{TestCommandUiWarpTime.ArgUnsupportedReason} window={spec.Name} arg={stray}");
                return;
            }

            if (!TestCommandUiWarpSlow.TryParse(cmd.Args, out int slowMs))
            {
                ParsekLog.Warn(Tag, "uiaction rejected reason=" + TestCommandUiWarpSlow.SlowArgInvalidReason
                    + $" window={spec.Name} slow={ArgOrNull(cmd, TestCommandUiWarpSlow.SlowArg)}");
                SetExecResult("REJECTED", null, $"{TestCommandUiWarpSlow.SlowArgInvalidReason} window={spec.Name}");
                return;
            }

            ParsekFlight flight = ParsekFlight.Instance;
            SpawnControlUI window = ParsekWindowSet.Of(ui).GetSpawnControlUI();
            if (flight == null || window == null)
            {
                ParsekLog.Warn(Tag, "uiaction rejected reason="
                    + TestCommandUiAction.HostUnavailableReason
                    + $" op={TestCommandUiAction.WarpOpToken} window={spec.Name} "
                    + $"flight={Bool(flight != null)} window={Bool(window != null)}");
                SetExecResult("REJECTED", null,
                    $"{TestCommandUiAction.HostUnavailableReason} window={spec.Name}");
                return;
            }

            uiActionPending = new UiActionPending
            {
                Op = UiActionOp.Warp,
                Window = spec.Name,
                StartFrame = Time.frameCount,
            };
            uiWarpPressed = false;
            StartCoroutine(slowMs > 0
                ? PressRowWarpInASlowFrame(flight, window, spec.Name, slowMs)
                : PressRowWarpAtClickTime(flight, window, spec.Name));
            SetExecResult(PendingVerdict, null, null);
        }

        private bool uiWarpPressed;

        private IEnumerator PressRowWarpAtClickTime(ParsekFlight flight, SpawnControlUI window, string windowName)
        {
            yield return new WaitForFixedUpdate();
            PressPendingRowWarp(flight, window, windowName);
        }

        private IEnumerator PressRowWarpInASlowFrame(ParsekFlight flight, SpawnControlUI window, string windowName, int slowMs)
        {
            float maxDeltaBefore = Time.maximumDeltaTime;
            Time.maximumDeltaTime = Mathf.Max(maxDeltaBefore, TestCommandUiWarpSlow.MaxDeltaSeconds);
            bool pressed = false;
            // Stock's first Update of the frame: all of the frame's physics steps are done and stock has not
            // measured the ships again yet (Timing0 against VesselPrecalculate).
            TimingManager.UpdateAction press = null;
            try
            {
                float until = Time.realtimeSinceStartup + (float)TestCommandUiWarpSlow.SlowSeconds;
                int frames = 0;
                while (Time.realtimeSinceStartup < until)
                {
                    frames++;
                    System.Threading.Thread.Sleep(slowMs);
                    yield return null;
                }
                float fixedBefore = Time.fixedTime;
                double utBefore = Planetarium.GetUniversalTime();
                press = () =>
                {
                    if (pressed) return;
                    pressed = true;
                    ParsekLog.Info(Tag, TestCommandUiWarpSlow.FormatLine(slowMs, frames,
                        Mathf.RoundToInt((Time.fixedTime - fixedBefore) / Time.fixedDeltaTime),
                        utBefore, Planetarium.GetUniversalTime()));
                    PressPendingRowWarp(flight, window, windowName);
                };
                TimingManager.UpdateAdd(TimingManager.TimingStage.ObscenelyEarly, press);
                System.Threading.Thread.Sleep(slowMs);
                yield return null;
                yield return null;
            }
            finally
            {
                if (press != null)
                    TimingManager.UpdateRemove(TimingManager.TimingStage.ObscenelyEarly, press);
                Time.maximumDeltaTime = maxDeltaBefore;
            }
        }

        private void PressPendingRowWarp(ParsekFlight flight, SpawnControlUI window, string windowName)
        {
            if (!awaitingCompletion || uiActionPending.Op != UiActionOp.Warp || flight == null)
                return;
            try
            {
                PressRowWarp(flight, window, windowName);
            }
            catch (System.Exception ex)
            {
                ParsekLog.Error(Tag, $"uiaction warp threw window={windowName}: {ex.GetType().Name}: {ex.Message}");
                SetExecResult("ERROR", null, "threw-" + ex.GetType().Name);
            }
            uiWarpPressed = true;
        }

        private void TryCompleteUiActionWarp(double now)
        {
            bool expired = DeferralBudget.ShouldTimeout(
                completionStartedAt, now, DeferralBudget.BudgetSeconds("UiAction"));
            if (!uiWarpPressed && !expired)
                return;
            string id = completionId;
            long seq = completionSeq;
            string verb = completionVerb;
            string windowName = uiActionPending.Window;
            bool pressed = uiWarpPressed;
            ClearTwoPhase();
            uiActionPending = default(UiActionPending);
            if (!pressed)
            {
                ParsekLog.Error(Tag, $"uiaction error reason={TestCommandUiAction.NotSettledReason} "
                    + $"op={TestCommandUiAction.WarpOpToken} window={windowName} (no physics step came)");
                SetExecResult("ERROR", null, $"{TestCommandUiAction.NotSettledReason} window={windowName}");
            }
            EmitExecutedTerminal(id, seq, verb, execVerdict ?? "ERROR", execPayload, execMsg, dequeueHead: true);
        }

        private void PressRowWarp(ParsekFlight flight, SpawnControlUI window, string windowName)
        {
            if (!window.TryPressFirstRowWarpForTesting(flight,
                    out NearbySpawnCandidate cand, out SpawnCandidateRowPresentation row,
                    out string refusal, out string disabledReason))
            {
                string detail = refusal == SpawnControlUI.WarpRefusalButtonDisabled
                    ? $" vessel={cand.vesselName} recording={cand.recordingIndex} "
                      + $"disabledReason={disabledReason ?? string.Empty}"
                    : string.Empty;
                ParsekLog.Warn(Tag, $"uiaction rejected reason={refusal} "
                    + $"window={windowName}{detail}");
                SetExecResult("REJECTED", null, $"{refusal} window={windowName}{detail}");
                return;
            }

            ParsekLog.Info(Tag, $"uiaction warp window={windowName} vessel={cand.vesselName} "
                + $"recording={cand.recordingIndex} departure={Bool(row.UsesDepartureWarp)}");
            SetExecResult("OK",
                TestCommandUiAction.BuildWarpPayload(
                    windowName, cand.vesselName, cand.recordingIndex, row.UsesDepartureWarp),
                null);
        }

        // ----- op=warp window=timeline -----

        private void UiActionTimelineWarpOp(ParsedCommand cmd, ParsekUI ui, UiWindowSpec spec)
        {
            if (ArgOrNull(cmd, TestCommandUiWarpSlow.SlowArg) != null)
            {
                ParsekLog.Warn(Tag, "uiaction rejected reason=" + TestCommandUiWarpTime.ArgUnsupportedReason
                    + $" window={spec.Name} arg={TestCommandUiWarpSlow.SlowArg}");
                SetExecResult("REJECTED", null,
                    $"{TestCommandUiWarpTime.ArgUnsupportedReason} window={spec.Name} arg={TestCommandUiWarpSlow.SlowArg}");
                return;
            }
            if (!TestCommandUiWarpTime.TryParseDate(
                    ArgOrNull(cmd, TestCommandUiWarpTime.YearArg),
                    ArgOrNull(cmd, TestCommandUiWarpTime.DayArg),
                    ArgOrNull(cmd, TestCommandUiWarpTime.HourArg),
                    ArgOrNull(cmd, TestCommandUiWarpTime.MinuteArg),
                    out UiWarpDate date, out string dateReject))
            {
                ParsekLog.Warn(Tag, $"uiaction rejected reason={dateReject} window={spec.Name}");
                SetExecResult("REJECTED", null, $"{dateReject} window={spec.Name}");
                return;
            }
            if (!TestCommandUiWarpTime.TryParseConfirm(
                    ArgOrNull(cmd, TestCommandUiWarpTime.ConfirmArg),
                    out bool confirmWarp, out string confirmReject))
            {
                ParsekLog.Warn(Tag, $"uiaction rejected reason={confirmReject} window={spec.Name}");
                SetExecResult("REJECTED", null, $"{confirmReject} window={spec.Name}");
                return;
            }

            TimelineWindowUI window = ParsekWindowSet.Of(ui).GetTimelineUI();
            if (window == null)
            {
                ParsekLog.Warn(Tag, "uiaction rejected reason="
                    + TestCommandUiAction.HostUnavailableReason
                    + $" op={TestCommandUiAction.WarpOpToken} window={spec.Name} window=false");
                SetExecResult("REJECTED", null,
                    $"{TestCommandUiAction.HostUnavailableReason} window={spec.Name}");
                return;
            }

            string dateText = string.Format(System.Globalization.CultureInfo.InvariantCulture,
                "Y{0} D{1} {2}:{3:00}", date.Year, date.Day, date.Hour, date.Minute);
            if (!window.TryPressWarpToTimeForTesting(date.Year, date.Day, date.Hour, date.Minute,
                    out double targetUT, out WarpToTimeMath.WarpPlan warpPlan,
                    out string disabledReason, out bool inFlight, out string refusal))
            {
                string detail = $" date={dateText} targetUT={WarpUtF1(targetUT)} "
                    + $"plan={TestCommandUiWarpTime.PlanToken(warpPlan.Kind)} "
                    + $"disabledReason={disabledReason ?? string.Empty}";
                ParsekLog.Warn(Tag, $"uiaction rejected reason={refusal} window={spec.Name}{detail}");
                SetExecResult("REJECTED", null, $"{refusal} window={spec.Name}{detail}");
                return;
            }

            WarpToTimeMath.WarpPlanKind planKind = warpPlan.Kind;
            string plan = TestCommandUiWarpTime.PlanToken(planKind);
            // Reported, not acted on: the click already resolved the same target through
            // this same call (WarpToTimeController.RequestWarp), so the payload names it.
            string rewindKind = TimelineWarpRewindKindToken(
                WarpToTimeController.ResolveRewindTarget(targetUT, out _).Kind);
            ParsekLog.Info(Tag, $"uiaction warp pressed window={spec.Name} date={dateText} "
                + $"targetUT={WarpUtF1(targetUT)} plan={plan} rewindKind={rewindKind} "
                + $"inFlight={Bool(inFlight)}");

            // The click body spawned the confirm synchronously; answer it the way a click on
            // the chosen button does (its own callback plus its dismiss-on-select).
            PopupDialog popup = FindPopupByName(WarpToTimeController.ConfirmDialogName);
            if (popup == null)
            {
                ParsekLog.Error(Tag, "uiaction error reason="
                    + TestCommandUiWarpTime.ConfirmNotShownReason
                    + $" window={spec.Name} date={dateText} plan={plan}");
                SetExecResult("ERROR", null,
                    $"{TestCommandUiWarpTime.ConfirmNotShownReason} window={spec.Name} plan={plan}");
                return;
            }

            string label = TimelineWarpConfirmButtonLabel(confirmWarp);
            DialogGUIButton button = FindButtonByText(popup, label);
            if (button == null || DialogGuiButtonOptionSelectedMethod == null)
            {
                DialogGUIButton cancel = FindButtonByText(popup,
                    WarpToTimeController.ConfirmCancelButtonText);
                if (cancel != null && DialogGuiButtonOptionSelectedMethod != null)
                    DialogGuiButtonOptionSelectedMethod.Invoke(cancel, null);
                else
                    PopupDialog.DismissPopup(WarpToTimeController.ConfirmDialogName);
                ParsekLog.Error(Tag, "uiaction error reason="
                    + TestCommandUiWarpTime.ConfirmButtonMissingReason
                    + $" window={spec.Name} button={label} buttons={Int(GetDialogButtons(popup).Count)}");
                SetExecResult("ERROR", null,
                    $"{TestCommandUiWarpTime.ConfirmButtonMissingReason} window={spec.Name} button={label}");
                return;
            }

            ParsekLog.Info(Tag, $"uiaction warp confirm press={label} window={spec.Name} "
                + $"date={dateText} plan={plan}");
            DialogGuiButtonOptionSelectedMethod.Invoke(button, null);

            bool pendingAfter = WarpToTimeRequest.HasPending;
            bool deferredAfter = WarpToTimeRequest.HasDeferredKscWarp;
            double utAfter = ReadUniversalTimeForWarpSeam();
            string outcome = TestCommandUiWarpTime.DecideConfirmOutcome(
                planKind, inFlight, confirmWarp, pendingAfter, deferredAfter,
                utAfter, targetUT);
            if (outcome != null)
            {
                ParsekLog.Error(Tag, $"uiaction error reason={outcome} window={spec.Name} "
                    + $"date={dateText} plan={plan} rewindKind={rewindKind} "
                    + $"pending={Bool(pendingAfter)} deferredKsc={Bool(deferredAfter)} "
                    + $"utAfter={WarpUtF1(utAfter)} targetUT={WarpUtF1(targetUT)}");
                SetExecResult("ERROR", null,
                    $"{outcome} window={spec.Name} plan={plan} utAfter={WarpUtF1(utAfter)} "
                    + $"targetUT={WarpUtF1(targetUT)}");
                return;
            }

            ParsekLog.Info(Tag, $"uiaction warp window={spec.Name} date={dateText} "
                + $"targetUT={WarpUtF1(targetUT)} plan={plan} rewindKind={rewindKind} "
                + $"confirm={(confirmWarp ? TestCommandUiWarpTime.ConfirmWarpToken : TestCommandUiWarpTime.ConfirmCancelToken)} "
                + $"pending={Bool(pendingAfter)} deferredKsc={Bool(deferredAfter)} "
                + $"utAfter={WarpUtF1(utAfter)}");
            SetExecResult("OK",
                TestCommandUiWarpTime.BuildPayload(date, targetUT, planKind,
                    rewindKind, confirmWarp, pendingAfter, deferredAfter),
                null);
        }

        /// <summary>The payload's <c>rewindKind=</c> token for a resolved rewind target.</summary>
        internal static string TimelineWarpRewindKindToken(WarpToTimeController.RewindTargetKind kind)
        {
            switch (kind)
            {
                case WarpToTimeController.RewindTargetKind.CareerStart:
                    return TestCommandUiWarpTime.RewindKindCareerStartToken;
                case WarpToTimeController.RewindTargetKind.Launch:
                    return TestCommandUiWarpTime.RewindKindLaunchToken;
                default:
                    return TestCommandUiWarpTime.RewindKindNoneToken;
            }
        }

        /// <summary>The confirm dialog's button label a <c>confirm=</c> token presses.</summary>
        internal static string TimelineWarpConfirmButtonLabel(bool confirmWarp)
            => confirmWarp
                ? WarpToTimeController.ConfirmWarpButtonText
                : WarpToTimeController.ConfirmCancelButtonText;

        [System.Runtime.CompilerServices.MethodImpl(
            System.Runtime.CompilerServices.MethodImplOptions.NoInlining)]
        private static double ReadUniversalTimeForWarpSeam()
        {
            try { return Planetarium.GetUniversalTime(); }
            catch { return 0; }
        }

        private static string WarpUtF1(double v)
            => v.ToString("F1", System.Globalization.CultureInfo.InvariantCulture);
    }
}
