using System.Collections.Generic;
using System.Globalization;
using Parsek.Patches;

namespace Parsek.TestCommands
{
    /// <summary>
    /// The thin Unity applier for the automation-only <c>CheatTeleport</c> verb; the contract and
    /// every decision are on <see cref="TestCommandCheatTeleport"/>.
    ///
    /// <para><b>STOCK CALL.</b> The Set Orbit page's own call, <c>FlightGlobals.SetShipOrbit</c>,
    /// made inside the teleport test mode's player scope (<see cref="CheatTeleportPlayerScope"/>),
    /// which the Set Orbit button's own scope patch opens around its body: the intercept skips the
    /// call and opens the confirm dialog exactly as for the player's click. <c>confirm=1</c>
    /// presses the dialog's Teleport button through its own callback. <c>op=orbit-direct</c>
    /// makes the same call outside the scope (another mod's direct call), which stock runs.</para>
    /// </summary>
    public partial class ParsekTestCommandAddon
    {
        private string cheatTeleportBody;
        private double cheatTeleportSma;
        private int cheatTeleportPressSeq;

        private void CheatTeleportImpl(ParsedCommand cmd)
        {
            string opArg = ArgOrNull(cmd, TestCommandCheatTeleport.OpKey);
            if (TestCommandCheatTeleportPosition.IsPosition(opArg))
            {
                CheatTeleportPositionImpl(cmd);
                return;
            }
            string bodyArg = ArgOrNull(cmd, TestCommandCheatTeleport.BodyKey);
            string smaArg = ArgOrNull(cmd, TestCommandCheatTeleport.SmaKey);
            string confirmArg = ArgOrNull(cmd, TestCommandCheatTeleport.ConfirmKey);
            string argReason = TestCommandCheatTeleport.ParseArgs(opArg, bodyArg, smaArg, confirmArg,
                out string body, out double sma, out bool confirm);
            string axisArg = ArgOrNull(cmd, TestCommandCheatTeleport.AxisUtKey);
            double? axisUT = null;
            if (argReason == null)
                argReason = TestCommandCheatTeleport.ParseAxisUT(opArg, axisArg, out axisUT);
            string incArg = ArgOrNull(cmd, TestCommandCheatTeleport.IncKey), lanArg = ArgOrNull(cmd, TestCommandCheatTeleport.LanKey);
            double inc = 0.0, lan = 0.0;
            if (argReason == null)
                argReason = TestCommandCheatTeleport.ParseAngles(opArg, incArg, lanArg, out inc, out lan);
            if (argReason != null)
            {
                RejectCheatTeleport(argReason, "op=" + (opArg ?? string.Empty) + " body=" + (bodyArg ?? string.Empty)
                    + " sma=" + (smaArg ?? string.Empty) + " confirm=" + (confirmArg ?? string.Empty)
                    + " axisUT=" + (axisArg ?? string.Empty) + " inc=" + (incArg ?? string.Empty) + " lan=" + (lanArg ?? string.Empty));
                return;
            }

            Vessel active = FlightGlobals.ActiveVessel;
            if (active == null)
            {
                RejectCheatTeleport(TestCommandCheatTeleport.NoActiveVesselReason, "scene=" + HighLogic.LoadedScene);
                return;
            }
            int bodyIndex = FindBodyIndexForCheatTeleport(body, out CelestialBody cb);
            if (bodyIndex < 0)
            {
                RejectCheatTeleport(TestCommandCheatTeleport.BodyNotFoundReason, "body=" + body);
                return;
            }
            double atmosphere = cb.atmosphere ? cb.atmosphereDepth : 0.0;
            if (!TestCommandCheatTeleport.OrbitClearsBody(sma, cb.Radius, atmosphere))
            {
                RejectCheatTeleport(TestCommandCheatTeleport.SmaBelowSurfaceReason, "body=" + body
                    + " sma=" + sma.ToString("R", CultureInfo.InvariantCulture)
                    + " radius=" + cb.Radius.ToString("R", CultureInfo.InvariantCulture)
                    + " atmosphere=" + atmosphere.ToString("R", CultureInfo.InvariantCulture));
                return;
            }
            if (TestCommandCheatTeleport.IsDirect(opArg))
            {
                // Outside the player scope: no intercept, stock runs the call itself, as for
                // another mod's direct call, and the PostOrbitSet postfix (CheatTeleportPatch)
                // hands it to the recorder.
                string fromBody = active.mainBody != null ? active.mainBody.name : null;
                double meanAnomaly = TestCommandCheatTeleport.MeanAnomaly(axisUT, Planetarium.GetUniversalTime(), sma, cb.gravParameter);
                double ecc = TestCommandCheatTeleport.DirectEccentricity(opArg);
                double stockSma = TestCommandCheatTeleport.DirectSma(opArg, sma);
                FlightGlobals.fetch.SetShipOrbit(bodyIndex, ecc, stockSma, inc, lan, meanAnomaly, 0.0, 0.0);
                // Stock moves the active vessel it read itself; it never switches vessels.
                string toBody = active.mainBody != null ? active.mainBody.name : null;
                string vesselName = active.vesselName;
                double directUt = Planetarium.GetUniversalTime();
                ParsekLog.Info(Tag, TestCommandCheatTeleport.FormatDirectLine(vesselName, fromBody, toBody,
                    bodyIndex, stockSma, directUt));
                SetExecResult("OK", TestCommandCheatTeleport.BuildDirectOkPayload(opArg, body, sma, vesselName,
                    fromBody, toBody, directUt), null);
                return;
            }
            // Parsek inert here (already off the timeline, a non-Parsek mode, a held save): the
            // intercept would let stock teleport at once, so the seam never makes the call.
            if (ParsekGameModeGate.IsInertForCurrentGame)
            {
                RejectCheatTeleport(TestCommandCheatTeleport.NotInterceptedReason, "parsek inert in this game");
                return;
            }

            int dialogsBefore = CheatTeleportTestMode.DialogsShown;
            int seqBefore = CheatTeleportTestMode.OutcomeSeq;
            CheatTeleportPlayerScope.Open(TestCommandCheatTeleport.ScopeLabel);
            try
            {
                // The Set Orbit page with eccentricity, inclination and the angles 0.
                FlightGlobals.fetch.SetShipOrbit(bodyIndex, 0.0, sma, 0.0, 0.0, 0.0, 0.0, 0.0);
            }
            finally
            {
                CheatTeleportPlayerScope.Close();
            }
            if (CheatTeleportTestMode.OutcomeSeq != seqBefore && CheatTeleportTestMode.LastOutcome != null
                && CheatTeleportTestMode.LastOutcome.StartsWith(CheatTeleportTestMode.OutcomeRefusedPrefix,
                    System.StringComparison.Ordinal))
            {
                RejectCheatTeleport(TestCommandCheatTeleport.RefusedReason, "outcome=" + CheatTeleportTestMode.LastOutcome);
                return;
            }
            if (CheatTeleportTestMode.DialogsShown == dialogsBefore)
            {
                RejectCheatTeleport(TestCommandCheatTeleport.NotInterceptedReason, "no confirm dialog opened");
                return;
            }
            double ut = Planetarium.GetUniversalTime();
            ParsekLog.Info(Tag, TestCommandCheatTeleport.FormatInterceptedLine(active.vesselName, body, bodyIndex,
                sma, confirm, ut));
            if (!confirm)
            {
                SetExecResult("OK", TestCommandCheatTeleport.BuildOkPayload(body, sma, false, null, null, double.NaN),
                    null);
                return;
            }

            PopupDialog popup = FindPopupByName(CheatTeleportTestMode.ConfirmDialogName);
            DialogGUIButton button = popup != null ? FindButtonByText(popup, CheatTeleportTestMode.ConfirmButton) : null;
            if (button == null || DialogGuiButtonOptionSelectedMethod == null)
            {
                if (popup != null)
                    PopupDialog.DismissPopup(CheatTeleportTestMode.ConfirmDialogName);
                ParsekLog.Error(Tag, "cheatteleport error reason=" + TestCommandCheatTeleport.DialogMissingReason
                    + " popup=" + (popup != null ? "found" : "missing") + " button="
                    + (button != null ? "found" : "missing"));
                SetExecResult("ERROR", null, TestCommandCheatTeleport.DialogMissingReason);
                return;
            }
            cheatTeleportBody = body;
            cheatTeleportSma = sma;
            cheatTeleportPressSeq = CheatTeleportTestMode.OutcomeSeq;
            ParsekLog.Info(Tag, TestCommandCheatTeleport.FormatPressedLine(button.OptionText, cheatTeleportPressSeq));
            // The button's own callback plus its dismiss-on-select: the entry runs on the
            // scenario's next Update, then the reload, then the replay.
            DialogGuiButtonOptionSelectedMethod.Invoke(button, null);
            SetExecResult(PendingVerdict, null, null);
        }

        private void TryCompleteCheatTeleport(double now)
        {
            double elapsed = now - completionStartedAt;
            double budget = DeferralBudget.BudgetSeconds(TestCommandCheatTeleport.Verb);
            bool expired = DeferralBudget.ShouldTimeout(completionStartedAt, now, budget);
            TestCommandScene scene = MapScene(HighLogic.LoadedScene);
            bool advanced = CheatTeleportTestMode.OutcomeSeq != cheatTeleportPressSeq;
            string outcome = advanced ? CheatTeleportTestMode.LastOutcome : null;
            CheatTeleportPollAction action = TestCommandCheatTeleport.DecidePoll(scene, advanced, outcome, expired);
            switch (action)
            {
                case CheatTeleportPollAction.NotYet:
                    return;
                case CheatTeleportPollAction.Ok:
                {
                    Vessel active = HighLogic.LoadedSceneIsFlight ? FlightGlobals.ActiveVessel : null;
                    string name = active != null ? active.vesselName : null;
                    double ut = Planetarium.GetUniversalTime();
                    FinishCheatTeleport("OK", TestCommandCheatTeleport.BuildOkPayload(cheatTeleportBody,
                        cheatTeleportSma, true, outcome, name, ut), null, outcome, name, ut, elapsed);
                    return;
                }
                case CheatTeleportPollAction.EntryRefused:
                    FinishCheatTeleport("ERROR", null, TestCommandCheatTeleport.EntryRefusedReason, outcome, null,
                        double.NaN, elapsed);
                    return;
                case CheatTeleportPollAction.EntryFailed:
                    FinishCheatTeleport("ERROR", null, TestCommandCheatTeleport.EntryFailedReason, outcome, null,
                        double.NaN, elapsed);
                    return;
                case CheatTeleportPollAction.ReplayFailed:
                    FinishCheatTeleport("ERROR", null, TestCommandCheatTeleport.ReplayFailedReason, outcome, null,
                        double.NaN, elapsed);
                    return;
                case CheatTeleportPollAction.ReturnedToMenu:
                    FinishCheatTeleport("ERROR", null, TestCommandCheatTeleport.ReturnedToMenuReason, outcome, null,
                        double.NaN, elapsed);
                    return;
                case CheatTeleportPollAction.Timeout:
                    TestCommandDiagnostics.Timeout(completionId, completionVerb, elapsed,
                        TestCommandCheatTeleport.TimeoutReason);
                    FinishCheatTeleport("ERROR", null, TestCommandCheatTeleport.TimeoutReason, outcome, null,
                        double.NaN, elapsed);
                    return;
            }
        }

        private void FinishCheatTeleport(string verdict, List<KeyValuePair<string, string>> payload, string reason,
            string outcome, string vesselName, double ut, double elapsed)
        {
            string id = completionId; long seq = completionSeq; string verb = completionVerb;
            ClearTwoPhase();
            bool ok = verdict == "OK";
            string line = TestCommandCheatTeleport.FormatTerminalLine(ok, outcome, reason, vesselName, ut, elapsed);
            if (ok)
                ParsekLog.Info(Tag, line);
            else
                ParsekLog.Error(Tag, line);
            EmitExecutedTerminal(id, seq, verb, verdict, payload, ok ? null : reason, dequeueHead: true);
        }

        private static int FindBodyIndexForCheatTeleport(string name, out CelestialBody body)
        {
            body = null;
            List<CelestialBody> bodies = FlightGlobals.Bodies;
            if (bodies == null) return -1;
            for (int i = 0; i < bodies.Count; i++)
            {
                CelestialBody b = bodies[i];
                if (b != null && (b.bodyName == name || b.name == name))
                {
                    body = b;
                    return i;
                }
            }
            return -1;
        }

        private void RejectCheatTeleport(string reason, string detail)
        {
            ParsekLog.Warn(Tag, "cheatteleport rejected reason=" + reason + " " + detail);
            SetExecResult("REJECTED", null, reason);
        }
    }
}
