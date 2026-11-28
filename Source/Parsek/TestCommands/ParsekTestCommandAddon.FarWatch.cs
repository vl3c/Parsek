// [ERS-exempt] The FarWatch seam verb reads RecordingStore.CommittedRecordings to resolve the
// watched ghost by COMMITTED-LIST index (the index the playback engine keys its ghost slots by
// and FarWatchController.TryStart takes), the EnterWatchMode rationale; see
// scripts/ers-els-audit-allowlist.txt.
using System;
using System.Collections.Generic;
using System.Globalization;

namespace Parsek.TestCommands
{
    /// <summary>
    /// The thin applier for the <c>FarWatch</c> verb; the contract is on
    /// <see cref="TestCommandFarWatch"/>. Start and stop are two-phase: start answers once the
    /// controller reaches Following (ERROR <c>far-watch-ended:&lt;reason&gt;</c> when it fell
    /// back to Idle first), stop once it is Idle again. Status answers at once.
    /// </summary>
    public partial class ParsekTestCommandAddon
    {
        // Re-armed at the start of every FarWatchImpl, so a stale value is never read.
        private FarWatchOp farWatchPendingOp;
        private bool farWatchPendingFollow;
        private int farWatchPendingIndex = -1;

        // The physics-hold defer of a start head: which head first saw the ship's hold, and
        // when (wall seconds), so the dispatcher's bound is measured per head.
        private string farWatchHoldHeadId;
        private double farWatchHoldFirstSeenAt;

        /// <summary>
        /// Samples the dispatch bits for a <c>FarWatch op=start</c> head waiting out the ship's
        /// post-load physics hold. Reads the ship only for that head. The first frame a head sees
        /// the hold logs one Info line (once per head); the dispatcher decides from the outputs.
        /// </summary>
        private void SampleFarWatchPhysicsHold(ParsedCommand head, out bool shipHold, out double heldSeconds)
        {
            shipHold = false;
            heldSeconds = 0.0;
            if (head.Verb != TestCommandFarWatch.Verb) return;
            if (!string.Equals(ArgOrNull(head, TestCommandFarWatch.OpKey), "start", StringComparison.Ordinal)) return;
            ParsekFlight flight = ParsekFlight.Instance;
            if (flight == null || flight.farWatch == null || flight.farWatch.IsRunning) return;
            shipHold = flight.BuildFarWatchEntryInputs(-1, false, true).ShipPhysicsHold;
            if (!shipHold) return;

            double now = WallClockSeconds();
            if (farWatchHoldHeadId != head.Id)
            {
                farWatchHoldHeadId = head.Id;
                farWatchHoldFirstSeenAt = now;
                ParsekLog.Info(Tag,
                    $"farwatch start waiting out the ship's post-load physics hold id={head.Id} "
                    + $"maxWait={TestCommandWarpToUT.PhysicsHoldDeferMaxSeconds.ToString("F0", CultureInfo.InvariantCulture)}s");
            }
            heldSeconds = now - farWatchHoldFirstSeenAt;
        }

        private void FarWatchImpl(ParsedCommand cmd)
        {
            farWatchPendingIndex = -1;
            string opArg = ArgOrNull(cmd, TestCommandFarWatch.OpKey);
            string indexArg = ArgOrNull(cmd, TestCommandFarWatch.IndexKey);
            string treeArg = ArgOrNull(cmd, TestCommandFarWatch.TreeKey);
            string modeArg = ArgOrNull(cmd, TestCommandFarWatch.ModeKey);
            string viaArg = ArgOrNull(cmd, TestCommandFarWatch.ViaKey);
            string argReason = TestCommandFarWatch.TryParseArgs(opArg, indexArg, treeArg, modeArg, viaArg,
                out TestCommandFarWatch.Args args);
            if (argReason != null)
            {
                RejectFarWatch(argReason, $"op={opArg ?? string.Empty} index={indexArg ?? string.Empty} "
                    + $"tree={treeArg ?? string.Empty} mode={modeArg ?? string.Empty} via={viaArg ?? string.Empty}");
                return;
            }

            ParsekFlight flight = ParsekFlight.Instance;
            FarWatchController fw = flight != null ? flight.farWatch : null;
            if (fw == null)
            {
                ParsekLog.Warn(Tag, "farwatch error reason=" + TestCommandFarWatch.NoControllerReason);
                SetExecResult("ERROR", null, TestCommandFarWatch.NoControllerReason);
                return;
            }

            if (args.Op == FarWatchOp.Status)
            {
                List<KeyValuePair<string, string>> payload = BuildFarWatchPayload(fw);
                ParsekLog.Info(Tag, "farwatch status " + TestCommandFarWatch.FormatPayload(payload));
                SetExecResult("OK", payload, null);
                return;
            }

            if (args.Op == FarWatchOp.Stop)
            {
                if (!fw.IsRunning)
                {
                    RejectFarWatch(TestCommandFarWatch.NotRunningReason, "state=" + fw.State);
                    return;
                }
                ParsekLog.Info(Tag, "farwatch stop requested state=" + fw.State);
                farWatchPendingOp = FarWatchOp.Stop;
                fw.RequestEnd(FarWatchEndReason.SeamStop);
                SetExecResult(PendingVerdict, null, null);
                return;
            }

            if (fw.IsRunning || CameraDroneIdentity.Exists)
            {
                RejectFarWatch(TestCommandFarWatch.AlreadyRunningReason, "state=" + fw.State);
                return;
            }
            if (!TryResolveTreeHandleArg("farwatch", args.Tree, out string treeId))
                return;

            int index = args.Index;
            // [ERS-exempt] - committed-LIST indices, the same contract EnterWatchMode reads.
            IReadOnlyList<Recording> committed = RecordingStore.CommittedRecordings;
            int count = committed != null ? committed.Count : 0;
            if (index < 0)
            {
                RecordingTree scope = FindCommittedTreeById(treeId);
                if (scope == null)
                {
                    RejectFarWatch(TestCommandFarWatch.UnknownTreeReason, "tree=" + (treeId ?? string.Empty));
                    return;
                }
                var candidates = new List<TestCommandFarWatch.GhostCandidate>(count);
                for (int i = 0; i < count; i++)
                {
                    Recording rec = committed[i];
                    bool inScope = rec != null && !string.IsNullOrEmpty(rec.RecordingId)
                        && scope.Recordings != null && scope.Recordings.ContainsKey(rec.RecordingId);
                    candidates.Add(new TestCommandFarWatch.GhostCandidate
                    {
                        Index = i,
                        InScope = inScope,
                        HasActiveGhost = inScope && flight.HasActiveGhost(i),
                    });
                }
                index = TestCommandFarWatch.ResolveTargetIndex(candidates, args.Follow);
                if (index < 0)
                {
                    RejectFarWatch(TestCommandFarWatch.NoGhostReason,
                        $"tree={treeId} committed={count} mode={(args.Follow ? "follow" : "hold")}");
                    return;
                }
            }
            else if (index >= count)
            {
                RejectFarWatch(TestCommandFarWatch.IndexInvalidReason,
                    $"index={index.ToString(CultureInfo.InvariantCulture)} committed={count.ToString(CultureInfo.InvariantCulture)}");
                return;
            }

            ParsekLog.Info(Tag, $"farwatch start index={index.ToString(CultureInfo.InvariantCulture)} "
                + $"mode={(args.Follow ? "follow" : "hold")} via={(args.ViaMap ? "map" : "seam")} tree={treeId ?? string.Empty}");
            if (args.ViaMap)
            {
                StartFarWatchViaMap(flight, fw, index);
                return;
            }
            // A follow start on a ghost past the near-watch range or at another body starts the
            // far watch directly (design-far-watch.md 12.2): watch mode is entered once the drone
            // has focus.
            bool direct = FarWatchDecisions.IsDirectFarStart(args.Follow, flight.IsGhostOnShipBody(index),
                flight.IsGhostWithinVisualRange(index));
            string refusal;
            if (!fw.TryStart(index, args.Follow, direct, out refusal))
            {
                RejectFarWatch(refusal ?? "start-refused", "index=" + index.ToString(CultureInfo.InvariantCulture));
                return;
            }
            farWatchPendingOp = FarWatchOp.Start;
            farWatchPendingFollow = args.Follow;
            farWatchPendingIndex = index;
            SetExecResult(PendingVerdict, null, null);
        }

        /// <summary>
        /// <c>via=map</c>: the map ghost menu's Watch entry, pressed the way the player presses it
        /// (design-far-watch.md 12.2, step 4). The entry must read a plain enabled "Watch" and
        /// the press must start the far watch; the start then completes as any other.
        /// </summary>
        private void StartFarWatchViaMap(ParsekFlight flight, FarWatchController fw, int index)
        {
            Vessel mapVessel;
            if (!GhostMapPresence.TryGetGhostMapVesselForRecording(index, out mapVessel) || mapVessel == null)
            {
                RejectFarWatch(TestCommandFarWatch.MapVesselMissingReason, "index=" + index.ToString(CultureInfo.InvariantCulture));
                return;
            }
            string farRefusal;
            Parsek.Patches.GhostMapWatchAction action = Parsek.Patches.GhostMapWatchHelper.ResolveLiveWatchAction(
                flight, index, toggleIfAlreadyWatching: true, out farRefusal);
            string label = Parsek.Patches.GhostMapWatchHelper.GetWatchButtonLabel(action);
            bool enabled = Parsek.Patches.GhostMapWatchHelper.IsWatchActionEnabled(action);
            string reason = Parsek.Patches.GhostMapWatchHelper.GetWatchButtonReason(action, farRefusal);
            ParsekLog.Info(Tag, $"farwatch map entry index={index.ToString(CultureInfo.InvariantCulture)} "
                + $"action={action} label={label} enabled={enabled} reason={(string.IsNullOrEmpty(reason) ? "(none)" : reason)}");
            string refusal = TestCommandFarWatch.MapEntryRefusal(label, enabled, reason);
            if (refusal != null)
            {
                RejectFarWatch(refusal, "index=" + index.ToString(CultureInfo.InvariantCulture));
                return;
            }
            Parsek.Patches.GhostMapWatchHelper.HandleWatchRequest(mapVessel, index, "seam map entry",
                toggleIfAlreadyWatching: true);
            if (!fw.IsRunning)
            {
                RejectFarWatch(TestCommandFarWatch.MapEntryNotFarReason,
                    $"index={index.ToString(CultureInfo.InvariantCulture)} watched={flight.WatchedRecordingIndex.ToString(CultureInfo.InvariantCulture)}");
                return;
            }
            farWatchPendingOp = FarWatchOp.Start;
            farWatchPendingFollow = true;
            farWatchPendingIndex = index;
            SetExecResult(PendingVerdict, null, null);
        }

        private void TryCompleteFarWatch(double now)
        {
            double elapsed = now - completionStartedAt;
            double budget = DeferralBudget.BudgetSeconds(TestCommandFarWatch.Verb);
            ParsekFlight flight = ParsekFlight.Instance;
            FarWatchController fw = flight != null ? flight.farWatch : null;
            FarWatchState state = fw != null ? fw.State : FarWatchState.Idle;
            FarWatchCompletionDecision decision = TestCommandFarWatch.DecideCompletion(farWatchPendingOp, state);
            if (decision == FarWatchCompletionDecision.KeepWaiting && elapsed < budget)
                return;

            string id = completionId; long seq = completionSeq; string verb = completionVerb;
            FarWatchOp op = farWatchPendingOp;
            ClearTwoPhase();

            if (decision == FarWatchCompletionDecision.CompleteOk)
            {
                List<KeyValuePair<string, string>> payload = BuildFarWatchPayload(fw);
                ParsekLog.Info(Tag, $"farwatch {(op == FarWatchOp.Start ? "start" : "stop")} complete "
                    + TestCommandFarWatch.FormatPayload(payload)
                    + $" elapsed={elapsed.ToString("F1", CultureInfo.InvariantCulture)}s");
                EmitExecutedTerminal(id, seq, verb, "OK", payload, null, dequeueHead: true);
                return;
            }

            if (decision == FarWatchCompletionDecision.CompleteEnded)
            {
                string ended = TestCommandFarWatch.EndedReason(fw != null ? fw.LastEndReason : FarWatchEndReason.None);
                ParsekLog.Error(Tag, "farwatch start error reason=" + ended
                    + $" index={farWatchPendingIndex.ToString(CultureInfo.InvariantCulture)}"
                    + $" mode={(farWatchPendingFollow ? "follow" : "hold")}"
                    + $" elapsed={elapsed.ToString("F1", CultureInfo.InvariantCulture)}s");
                EmitExecutedTerminal(id, seq, verb, "ERROR", null, ended, dequeueHead: true);
                return;
            }

            string timeoutReason = TestCommandFarWatch.TimeoutReason;
            TestCommandDiagnostics.Timeout(id, verb, elapsed, timeoutReason);
            ParsekLog.Error(Tag, $"farwatch {(op == FarWatchOp.Start ? "start" : "stop")} timeout state={state} "
                + $"elapsed={elapsed.ToString("F1", CultureInfo.InvariantCulture)}s");
            EmitExecutedTerminal(id, seq, verb, "ERROR", null, timeoutReason, dequeueHead: true);
        }

        private static List<KeyValuePair<string, string>> BuildFarWatchPayload(FarWatchController fw)
        {
            if (fw == null)
                return TestCommandFarWatch.BuildPayload(FarWatchState.Idle, 0, 0, -1, true, FarWatchEndReason.None,
                    double.NaN, FarWatchReturnCause.None, "none");
            return TestCommandFarWatch.BuildPayload(fw.State, CameraDroneIdentity.DronePid, CameraDroneIdentity.ShipPid,
                fw.IsRunning ? fw.GhostIndex : -1, fw.IsFollowingGhost, fw.LastEndReason,
                fw.IsRunning ? fw.ReturnUT : double.NaN, fw.IsRunning ? fw.ReturnCause : FarWatchReturnCause.None,
                fw.IsRunning ? fw.WarpLimitCause : "none");
        }

        private void RejectFarWatch(string reason, string detail)
        {
            ParsekLog.Warn(Tag, $"farwatch rejected reason={reason} {detail}");
            SetExecResult("REJECTED", null, reason);
        }
    }
}
