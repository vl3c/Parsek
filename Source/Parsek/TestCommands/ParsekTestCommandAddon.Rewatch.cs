using System.Collections.Generic;
using System.Globalization;

namespace Parsek.TestCommands
{
    /// <summary>
    /// The thin applier for the <c>Rewatch</c> verb; the contract is on
    /// <see cref="TestCommandRewatch"/>. Start presses the mission's Rewatch (the Missions
    /// window's press, past the player's confirm dialog, which a lane never sees) and answers once the far watch adopted the drone; stop
    /// leaves (reason Seam) and answers once the cold return's Space Center is up.
    /// </summary>
    public partial class ParsekTestCommandAddon
    {
        // Re-armed at the start of every RewatchImpl, so a stale value is never read.
        private RewatchOp rewatchPendingOp;
        private string rewatchPendingTree;
        private int rewatchReturnFrames;
        private int rewatchStartAttemptsBefore;

        private void RewatchImpl(ParsedCommand cmd)
        {
            rewatchPendingTree = null;
            rewatchReturnFrames = 0;
            string opArg = ArgOrNull(cmd, TestCommandRewatch.OpKey);
            string treeArg = ArgOrNull(cmd, TestCommandRewatch.TreeKey);
            string argReason = TestCommandRewatch.TryParseArgs(opArg, treeArg, out TestCommandRewatch.Args args);
            if (argReason != null)
            {
                RejectRewatch(argReason, "op=" + (opArg ?? string.Empty) + " tree=" + (treeArg ?? string.Empty));
                return;
            }

            switch (args.Op)
            {
                case RewatchOp.Status:
                {
                    List<KeyValuePair<string, string>> payload = BuildRewatchStatusPayload();
                    ParsekLog.Info(Tag, "rewatch status " + TestCommandRewatch.FormatPayload(payload));
                    SetExecResult("OK", payload, null);
                    return;
                }
                case RewatchOp.Stop:
                {
                    if (!RewatchSession.IsInVisitFlight)
                    {
                        RejectRewatch(TestCommandRewatch.NotWatchingReason, "state=" + RewatchSession.State);
                        return;
                    }
                    ParsekLog.Info(Tag, "rewatch stop requested state=" + RewatchSession.State);
                    rewatchPendingOp = RewatchOp.Stop;
                    RewatchSession.Leave(RewatchLeaveReason.Seam);
                    SetExecResult(PendingVerdict, null, null);
                    return;
                }
                case RewatchOp.Abandon:
                {
                    if (!RewatchSession.IsInVisitFlight)
                    {
                        RejectRewatch(TestCommandRewatch.NotWatchingReason, "state=" + RewatchSession.State);
                        return;
                    }
                    ParsekLog.Warn(Tag, "rewatch abandon: OK, then the game quits mid-rewatch (test-only)");
                    // The quit's own restore (6.1 Quit) must not run: the next start's recovery is under test.
                    RewatchSession.ArmAbandonQuit();
                    pendingQuit = true;
                    quitId = cmd.Id;
                    SetExecResult("OK", BuildRewatchStatusPayload(), null);
                    return;
                }
            }

            // op=start
            if (RewatchSession.IsActive)
            {
                RejectRewatch(RewatchDecisions.TokenSessionActive, "state=" + RewatchSession.State);
                return;
            }
            if (!RewatchSession.IsSpaceCenterScene())
            {
                RejectRewatch(TestCommandRewatch.WrongSceneReason, "scene=" + HighLogic.LoadedScene);
                return;
            }
            if (!TryResolveTreeHandleArg("rewatch", args.Tree, out string treeId))
                return;
            Mission mission = MissionStore.FindOriginalMission(treeId);
            RewatchEntryVerdict verdict = RewatchSession.EvaluateEntryForTree(treeId, out Recording _);
            if (!verdict.Allowed)
            {
                ParsekLog.Warn(Tag, "rewatch start refused reason=" + verdict.Token + " tree=" + treeId);
                SetExecResult("ERROR", null, TestCommandRewatch.EntryRefusedReasonPrefix + verdict.Token);
                return;
            }
            ParsekLog.Info(Tag, "rewatch start tree=" + treeId + " mission='" + (mission?.Name ?? "(none)") + "'");
            // The Missions window's press (it queues the start for the next Update), never the
            // row's confirm dialog: the seam bypasses it (MissionRewatchConfirmDialogTests).
            if (mission != null)
                MissionsWindowUI.PressMissionRewatch(mission);
            else
                RewatchSession.RequestStart(treeId);
            rewatchPendingOp = RewatchOp.Start;
            rewatchPendingTree = treeId;
            rewatchStartAttemptsBefore = RewatchSession.StartAttempts;
            SetExecResult(PendingVerdict, null, null);
        }

        private List<KeyValuePair<string, string>> BuildRewatchStatusPayload()
        {
            ParsekFlight flight = ParsekFlight.Instance;
            bool adopted = flight != null && flight.IsRewatchAdopted;
            return TestCommandRewatch.BuildStatusPayload(RewatchSession.State, RewatchSession.MissionTreeId,
                RewatchSession.RootRecordingId, adopted, RewatchSession.RootStartUT);
        }

        private void TryCompleteRewatch(double now)
        {
            double elapsed = now - completionStartedAt;
            double budget = DeferralBudget.BudgetSeconds(TestCommandRewatch.Verb);
            RewatchState state = RewatchSession.State;
            RewatchCompletion decision;
            if (rewatchPendingOp == RewatchOp.Start)
            {
                ParsekFlight flight = ParsekFlight.Instance;
                bool adopted = flight != null && flight.IsRewatchAdopted;
                // The start was queued for the session's next tick: Idle before it ran is a wait.
                bool started = RewatchSession.StartAttempts > rewatchStartAttemptsBefore;
                decision = started ? TestCommandRewatch.DecideStartCompletion(state, adopted)
                    : RewatchCompletion.KeepWaiting;
                if (!started && elapsed > 10.0)
                    decision = RewatchCompletion.CompleteFailed;
            }
            else
            {
                bool ksc = RewatchSession.IsSpaceCenterScene();
                if (state == RewatchState.Idle && ksc)
                    rewatchReturnFrames++;
                decision = TestCommandRewatch.DecideStopCompletion(state, RewatchSession.HasLastReturn, ksc,
                    rewatchReturnFrames);
            }
            if (decision == RewatchCompletion.KeepWaiting && elapsed < budget)
                return;

            string id = completionId; long seq = completionSeq; string verb = completionVerb;
            RewatchOp op = rewatchPendingOp;
            ClearTwoPhase();
            string opName = op == RewatchOp.Start ? "start" : "stop";
            string elapsedText = elapsed.ToString("F1", CultureInfo.InvariantCulture);

            if (decision == RewatchCompletion.CompleteOk)
            {
                List<KeyValuePair<string, string>> payload = op == RewatchOp.Start
                    ? TestCommandRewatch.BuildStartPayload(state, RewatchSession.MissionTreeId, RewatchSession.RootRecordingId)
                    : TestCommandRewatch.BuildStopPayload(state, HighLogic.LoadedScene.ToString(),
                        RewatchSession.LastRestored, RewatchSession.LastDeleted, RewatchSession.LastVerified);
                if (op == RewatchOp.Start)
                    payload.Add(new KeyValuePair<string, string>("startUT",
                        double.IsNaN(RewatchSession.RootStartUT) ? string.Empty
                            : RewatchSession.RootStartUT.ToString("R", CultureInfo.InvariantCulture)));
                ParsekLog.Info(Tag, "rewatch " + opName + " complete " + TestCommandRewatch.FormatPayload(payload)
                    + (op == RewatchOp.Stop
                        ? " leave=" + RewatchSession.LastLeaveReason + " coldReturn=" + RewatchSession.LastReturnColdLoaded
                        : string.Empty)
                    + " elapsed=" + elapsedText + "s");
                EmitExecutedTerminal(id, seq, verb, "OK", payload, null, dequeueHead: true);
                return;
            }
            if (decision == RewatchCompletion.CompleteFailed)
            {
                ParsekLog.Error(Tag, "rewatch " + opName + " error reason=" + TestCommandRewatch.AbortedReason
                    + " state=" + state + " tree=" + (rewatchPendingTree ?? string.Empty) + " elapsed=" + elapsedText + "s");
                EmitExecutedTerminal(id, seq, verb, "ERROR", null, TestCommandRewatch.AbortedReason, dequeueHead: true);
                return;
            }
            TestCommandDiagnostics.Timeout(id, verb, elapsed, TestCommandRewatch.TimeoutReason);
            ParsekLog.Error(Tag, "rewatch " + opName + " timeout state=" + state + " elapsed=" + elapsedText + "s");
            EmitExecutedTerminal(id, seq, verb, "ERROR", null, TestCommandRewatch.TimeoutReason, dequeueHead: true);
        }

        private void RejectRewatch(string reason, string detail)
        {
            ParsekLog.Warn(Tag, "rewatch rejected reason=" + reason + " " + detail);
            SetExecResult("REJECTED", null, reason);
        }
    }
}
