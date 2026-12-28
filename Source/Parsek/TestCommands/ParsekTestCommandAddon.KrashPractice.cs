using System;
using System.Collections.Generic;
using System.Reflection;
using HarmonyLib;
using Parsek.Patches;
using UnityEngine;

namespace Parsek.TestCommands
{
    /// <summary>
    /// The thin applier for the automation-only <c>KrashPractice</c> verb; the contract and every
    /// decision are on <see cref="TestCommandKrashPractice"/>. KRASH is reached by name, and only
    /// through the calls its own buttons make: <c>LaunchGUI.GUIToggle</c> (the toolbar button),
    /// <c>LaunchSim</c> with <c>SetVisible(false)</c> (Start simulation),
    /// <c>FlightDriver.RevertToLaunch</c> with <c>KRASH.DestroyModules</c> (Restart Simulation) and
    /// <c>SimulationPauseMenu.TerminateSimNoDialog</c>, the same coroutine as Terminate Simulation.
    /// </summary>
    public partial class ParsekTestCommandAddon
    {
        private KrashPracticeOp krashPracticeOp;
        private bool krashPracticeLaunchPressed;
        private int krashPracticeStartFrame;
        private int krashPracticeResultsFrames;
        private int krashPracticeSettledFrames;
        private int krashPracticeLastPollFrame;
        private int krashPracticeFromVesselInstanceId;

        /// <summary>What the verb calls on KRASH; null members mean another shape.</summary>
        private sealed class KrashHandles
        {
            internal FieldInfo Window;
            internal MethodInfo Toggle;
            internal MethodInfo Launch;
            internal MethodInfo SetVisible;
            internal FieldInfo Main;
            internal FieldInfo PauseWindow;
            internal MethodInfo Terminate;
            internal MethodInfo DestroyModules;

            internal bool Complete => Window != null && Toggle != null && Launch != null && SetVisible != null
                && Main != null && PauseWindow != null && Terminate != null && DestroyModules != null;
        }

        private static KrashHandles ResolveKrashHandles(Type main)
        {
            Type window = AccessTools.TypeByName("KRASH.LaunchGUI");
            Type state = AccessTools.TypeByName(KrashCompat.StateTypeName);
            var h = new KrashHandles();
            if (window == null || state == null)
                return h;
            h.Window = AccessTools.Field(window, "LaunchGuiInstance");
            h.Toggle = AccessTools.Method(window, "GUIToggle", Type.EmptyTypes);
            h.Launch = AccessTools.Method(window, "LaunchSim", Type.EmptyTypes);
            h.SetVisible = AccessTools.Method(window, "SetVisible", new[] { typeof(bool) });
            h.Main = AccessTools.Field(state, "instance");
            h.PauseWindow = AccessTools.Field(main, "simPauseMenuInstance");
            h.Terminate = h.PauseWindow != null
                ? AccessTools.Method(h.PauseWindow.FieldType, "TerminateSimNoDialog", Type.EmptyTypes) : null;
            h.DestroyModules = AccessTools.Method(main, "DestroyModules", Type.EmptyTypes);
            return h;
        }

        private void KrashPracticeImpl(ParsedCommand cmd)
        {
            string opArg = ArgOrNull(cmd, TestCommandKrashPractice.OpKey);
            string reason = TestCommandKrashPractice.ParseOp(opArg, out KrashPracticeOp op);
            if (reason != null)
            {
                RejectKrashPractice(reason, "op=" + (opArg ?? string.Empty));
                return;
            }
            Type main = AccessTools.TypeByName(KrashCompat.MainTypeName);
            if (main == null)
            {
                RejectKrashPractice(TestCommandKrashPractice.NotInstalledReason, "op=" + opArg);
                return;
            }
            KrashHandles krash = ResolveKrashHandles(main);
            if (!krash.Complete)
            {
                RejectKrashPractice(TestCommandKrashPractice.ShapeUnknownReason, "op=" + opArg);
                return;
            }
            TestCommandScene scene = MapScene(HighLogic.LoadedScene);
            EditorLogic editor = scene == TestCommandScene.Editor ? EditorLogic.fetch : null;
            int parts = editor != null && editor.ship != null ? editor.ship.parts.Count : 0;
            bool running = KrashPractice.IsRunningInLoadedGame();
            reason = TestCommandKrashPractice.DecideGate(op, scene, running, parts);
            if (reason != null)
            {
                RejectKrashPractice(reason, "op=" + opArg + " scene=" + HighLogic.LoadedScene
                    + " running=" + Bool(running) + " parts=" + Int(parts));
                return;
            }

            Vessel active = scene == TestCommandScene.Flight ? FlightGlobals.ActiveVessel : null;
            krashPracticeOp = op;
            krashPracticeLaunchPressed = false;
            krashPracticeStartFrame = Time.frameCount;
            krashPracticeResultsFrames = 0;
            krashPracticeSettledFrames = 0;
            krashPracticeLastPollFrame = Time.frameCount;
            krashPracticeFromVesselInstanceId = active != null ? active.GetInstanceID() : 0;
            ParsekLog.Info(Tag, TestCommandKrashPractice.FormatStartLine(op, HighLogic.LoadedScene.ToString(),
                editor != null ? editor.ship.shipName : active != null ? active.vesselName : null,
                Planetarium.GetUniversalTime(), TestCommandKrashPractice.FormatFunds(CareerFundsOrNull())));
            try
            {
                switch (op)
                {
                    case KrashPracticeOp.Start:
                        krash.Toggle.Invoke(krash.Window.GetValue(null), null);
                        break;
                    case KrashPracticeOp.Restart:
                        FlightDriver.RevertToLaunch();
                        krash.DestroyModules.Invoke(krash.Main.GetValue(null), null);
                        break;
                    case KrashPracticeOp.End:
                        krash.Terminate.Invoke(krash.PauseWindow.GetValue(krash.Main.GetValue(null)), null);
                        break;
                }
            }
            catch (Exception ex)
            {
                FailKrashPracticeCall(ex);
                SetExecResult("ERROR", null, TestCommandKrashPractice.ThrewReason);
                return;
            }
            SetExecResult(PendingVerdict, null, null);
        }

        private void TryCompleteKrashPractice(double now)
        {
            double elapsed = now - completionStartedAt;
            bool expired = DeferralBudget.ShouldTimeout(completionStartedAt, now,
                DeferralBudget.BudgetSeconds(TestCommandKrashPractice.Verb));
            TestCommandScene scene = MapScene(HighLogic.LoadedScene);
            bool running = KrashPractice.IsRunningInLoadedGame();
            bool settled = TestCommandKrashPractice.IsSettled(krashPracticeOp, scene, running,
                IsKrashPracticeSceneReady(scene));
            // A scene load in between skips polls, so a gap starts the count again.
            bool consecutive = Time.frameCount - krashPracticeLastPollFrame <= 1;
            krashPracticeLastPollFrame = Time.frameCount;
            krashPracticeSettledFrames = settled ? (consecutive ? krashPracticeSettledFrames + 1 : 1) : 0;
            krashPracticeResultsFrames = scene == TestCommandScene.Flight && KSP.UI.Dialogs.FlightResultsDialog.isDisplaying
                ? krashPracticeResultsFrames + 1 : 0;

            switch (TestCommandKrashPractice.DecidePoll(krashPracticeOp, scene, krashPracticeLaunchPressed,
                Time.frameCount - krashPracticeStartFrame, krashPracticeResultsFrames,
                krashPracticeSettledFrames, expired))
            {
                case KrashPracticePollAction.NotYet:
                    return;
                case KrashPracticePollAction.PressLaunch:
                    krashPracticeLaunchPressed = true;
                    try
                    {
                        KrashHandles krash = ResolveKrashHandles(AccessTools.TypeByName(KrashCompat.MainTypeName));
                        object window = krash.Window.GetValue(null);
                        krash.Launch.Invoke(window, null);
                        krash.SetVisible.Invoke(window, new object[] { false });
                    }
                    catch (Exception ex)
                    {
                        FailKrashPracticeCall(ex);
                        FinishKrashPractice("ERROR", null, TestCommandKrashPractice.ThrewReason);
                    }
                    return;
                case KrashPracticePollAction.CloseResults:
                    // The results window's own close button; KRASH waits for it.
                    KSP.UI.Dialogs.FlightResultsDialog.Close();
                    krashPracticeResultsFrames = 0;
                    ParsekLog.Info(Tag, "krashpractice results window closed");
                    return;
                case KrashPracticePollAction.ReturnedToMenu:
                    ParsekLog.Error(Tag, "krashpractice failed: returned to the main menu op="
                        + TestCommandKrashPractice.Token(krashPracticeOp));
                    FinishKrashPractice("ERROR", null, TestCommandKrashPractice.ReturnedToMenuReason);
                    return;
                case KrashPracticePollAction.Timeout:
                    TestCommandDiagnostics.Timeout(completionId, completionVerb, elapsed,
                        TestCommandKrashPractice.TimeoutReason);
                    ParsekLog.Error(Tag, "krashpractice timeout op="
                        + TestCommandKrashPractice.Token(krashPracticeOp) + " scene=" + HighLogic.LoadedScene
                        + " running=" + Bool(running) + " settledFrames=" + Int(krashPracticeSettledFrames));
                    FinishKrashPractice("ERROR", null, TestCommandKrashPractice.TimeoutReason);
                    return;
                default:
                {
                    string sceneName = HighLogic.LoadedScene.ToString();
                    bool off = ParsekGameModeGate.IsInertForCurrentGame;
                    double ut = Planetarium.GetUniversalTime();
                    string funds = TestCommandKrashPractice.FormatFunds(CareerFundsOrNull());
                    ParsekLog.Info(Tag, TestCommandKrashPractice.FormatCompleteLine(krashPracticeOp, sceneName,
                        running, off, ut, funds, elapsed));
                    FinishKrashPractice("OK", TestCommandKrashPractice.BuildOkPayload(krashPracticeOp, sceneName,
                        running, off, ut, funds), null);
                    return;
                }
            }
        }

        private bool IsKrashPracticeSceneReady(TestCommandScene scene)
        {
            switch (scene)
            {
                case TestCommandScene.Flight:
                {
                    Vessel active = FlightGlobals.ActiveVessel;
                    return FlightGlobals.ready && active != null && active.loaded && !active.packed
                        && (krashPracticeOp != KrashPracticeOp.Restart
                            || active.GetInstanceID() != krashPracticeFromVesselInstanceId);
                }
                case TestCommandScene.Editor:
                    return EditorLogic.fetch != null && EditorLogic.fetch.ship != null && EditorDriver.fetch != null
                        && !EditorPanelsTransitioning();
                default:
                    return HighLogic.CurrentGame != null;
            }
        }

        private static double? CareerFundsOrNull()
        {
            return Funding.Instance != null ? Funding.Instance.Funds : (double?)null;
        }

        private static void FailKrashPracticeCall(Exception ex)
        {
            Exception inner = ex is TargetInvocationException && ex.InnerException != null ? ex.InnerException : ex;
            ParsekLog.Error(Tag, "krashpractice error reason=" + TestCommandKrashPractice.ThrewReason + " "
                + inner.GetType().Name + ": " + inner.Message);
        }

        private void FinishKrashPractice(string verdict, List<KeyValuePair<string, string>> payload, string reason)
        {
            string id = completionId; long seq = completionSeq; string verb = completionVerb;
            ClearTwoPhase();
            EmitExecutedTerminal(id, seq, verb, verdict, payload, reason, dequeueHead: true);
        }

        private void RejectKrashPractice(string reason, string detail)
        {
            ParsekLog.Warn(Tag, "krashpractice rejected reason=" + reason + " " + detail);
            SetExecResult("REJECTED", null, reason);
        }
    }
}
