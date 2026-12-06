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
        private int rewatchJumpCountBefore;

        private void RewatchImpl(ParsedCommand cmd)
        {
            rewatchPendingTree = null;
            rewatchReturnFrames = 0;
            string opArg = ArgOrNull(cmd, TestCommandRewatch.OpKey);
            string treeArg = ArgOrNull(cmd, TestCommandRewatch.TreeKey);
            string checkArg = ArgOrNull(cmd, TestCommandRewatch.CheckKey);
            string targetArg = ArgOrNull(cmd, TestCommandRewatch.TargetKey);
            string toArg = ArgOrNull(cmd, TestCommandRewatch.ToKey);
            string rowArg = ArgOrNull(cmd, TestCommandRewatch.RowKey);
            string utArg = ArgOrNull(cmd, TestCommandRewatch.UtKey);
            string argReason = TestCommandRewatch.TryParseArgs(opArg, treeArg, checkArg, targetArg,
                toArg, rowArg, utArg, out TestCommandRewatch.Args args);
            if (argReason != null)
            {
                RejectRewatch(argReason, "op=" + (opArg ?? string.Empty) + " tree=" + (treeArg ?? string.Empty)
                    + " check=" + (checkArg ?? string.Empty) + " target=" + (targetArg ?? string.Empty)
                    + " to=" + (toArg ?? string.Empty) + " row=" + (rowArg ?? string.Empty)
                    + " ut=" + (utArg ?? string.Empty));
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
                case RewatchOp.Probe:
                {
                    if (!RewatchSession.IsInVisitFlight)
                    {
                        RejectRewatch(TestCommandRewatch.NotWatchingReason, "state=" + RewatchSession.State);
                        return;
                    }
                    RewatchProbe(args);
                    return;
                }
                case RewatchOp.Jump:
                {
                    if (RewatchSession.State != RewatchState.Watching)
                    {
                        RejectRewatch(TestCommandRewatch.NotWatchingReason, "state=" + RewatchSession.State);
                        return;
                    }
                    RewatchJump(args);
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
            List<KeyValuePair<string, string>> payload = TestCommandRewatch.BuildStatusPayload(RewatchSession.State,
                RewatchSession.MissionTreeId, RewatchSession.RootRecordingId, adopted, RewatchSession.RootStartUT,
                FindRewatchOtherVesselPid());
            // The jump (design 13): the last outcome, the recording the far watch follows now, and
            // whether watch mode is on a ghost.
            payload.Add(new KeyValuePair<string, string>("jump", RewatchSession.LastJumpOutcome.ToString()));
            payload.Add(new KeyValuePair<string, string>("following",
                flight != null && flight.FarWatch != null ? (flight.FarWatch.FollowedRecordingId ?? string.Empty)
                    : string.Empty));
            payload.Add(new KeyValuePair<string, string>("watching",
                flight != null && flight.WatchedRecordingIndex >= 0 ? "true" : "false"));
            return payload;
        }

        /// <summary>
        /// op=jump (design 13): picks the row from the rewatched mission's Profile, built the way
        /// the window builds it, and asks the session's one entry point, as the row's `&gt;` does;
        /// answers once the jump arrived at 1x.
        /// </summary>
        private void RewatchJump(TestCommandRewatch.Args args)
        {
            string treeId = RewatchSession.MissionTreeId;
            List<MissionProfileRow> rows = null;
            string lineId = null;
            if (double.IsNaN(args.Ut))
            {
                MissionProfile profile = BuildRewatchProfile(treeId);
                rows = profile != null ? profile.Rows : null;
                ParsekFlight flight = ParsekFlight.Instance;
                lineId = RewatchJumpRows.ResolveWatchedLineId(profile,
                    flight != null && flight.FarWatch != null ? flight.FarWatch.FollowedRecordingId : null);
            }
            double now = Planetarium.GetUniversalTime();
            string reason = TestCommandRewatch.ResolveJump(args, rows, now, lineId, out RewatchJumpRequest request);
            if (reason != null)
            {
                RejectRewatch(reason, "to=" + (args.To ?? "") + " row=" + (args.Row ?? "") + " line="
                    + (lineId ?? "") + " rows=" + (rows != null ? rows.Count : -1)
                    + " now=" + now.ToString("F1", CultureInfo.InvariantCulture));
                return;
            }
            rewatchJumpCountBefore = RewatchSession.JumpCount;
            string refusal = RewatchHooks.CallRequestJump(request);
            if (refusal != null)
            {
                ParsekLog.Warn(Tag, "rewatch jump refused reason=" + refusal + " row=" + (request.RowKey ?? "(ut)"));
                SetExecResult("ERROR", null, TestCommandRewatch.JumpRefusedReasonPrefix + refusal);
                return;
            }
            ParsekLog.Info(Tag, "rewatch jump requested row=" + (request.RowKey ?? "(ut)") + " label='"
                + (request.Label ?? "") + "' targetUT=" + request.TargetUT.ToString("R", CultureInfo.InvariantCulture));
            rewatchPendingOp = RewatchOp.Jump;
            SetExecResult(PendingVerdict, null, null);
        }

        private static MissionProfile BuildRewatchProfile(string treeId)
        {
            if (string.IsNullOrEmpty(treeId))
                return null;
            RecordingTree tree = null;
            List<RecordingTree> trees = RecordingStore.CommittedTrees;
            for (int i = 0; trees != null && i < trees.Count; i++)
                if (trees[i] != null && string.Equals(trees[i].Id, treeId, System.StringComparison.Ordinal))
                    tree = trees[i];
            if (tree == null)
                return null;
            Mission mission = MissionStore.FindOriginalMission(treeId);
            return MissionProfileBuilder.BuildProfile(StructureListWindowUI.BuildProfileRequest(mission, tree));
        }

        /// <summary>A real vessel of the rewound world in the flight (not the drone, not a ghost), or 0.</summary>
        private static uint FindRewatchOtherVesselPid()
        {
            if (!HighLogic.LoadedSceneIsFlight || FlightGlobals.Vessels == null)
                return 0u;
            List<Vessel> all = FlightGlobals.Vessels;
            for (int i = 0; i < all.Count; i++)
            {
                Vessel v = all[i];
                if (v == null || CameraDroneIdentity.IsDrone(v.persistentId, v.id))
                    continue;
                if (GhostMapPresence.IsGhostOrDroneVessel(v.persistentId))
                    continue;
                return v.persistentId;
            }
            return 0u;
        }

        private static Vessel FindRewatchProbeVessel(string target)
        {
            if (!uint.TryParse(target, NumberStyles.None, CultureInfo.InvariantCulture, out uint pid) || pid == 0u)
                return null;
            List<Vessel> all = FlightGlobals.Vessels;
            if (all == null)
                return null;
            for (int i = 0; i < all.Count; i++)
                if (all[i] != null && all[i].persistentId == pid)
                    return all[i];
            return null;
        }

        private static CelestialBody FindRewatchProbeBody(string target)
        {
            List<CelestialBody> bodies = FlightGlobals.Bodies;
            if (bodies == null)
                return null;
            for (int i = 0; i < bodies.Count; i++)
                if (bodies[i] != null && string.Equals(bodies[i].bodyName, target, System.StringComparison.Ordinal))
                    return bodies[i];
            return null;
        }

        /// <summary>
        /// Drives one entry point of the rewatch's mission-only rule (design 8 row 2) through
        /// its real code and answers what happened; the refusal lines are the code's own.
        /// </summary>
        private void RewatchProbe(TestCommandRewatch.Args args)
        {
            var ic = CultureInfo.InvariantCulture;
            ParsekFlight flight = ParsekFlight.Instance;
            if (flight == null || !HighLogic.LoadedSceneIsFlight)
            {
                RejectRewatch(TestCommandRewatch.NoFlightReason, "scene=" + HighLogic.LoadedScene);
                return;
            }
            var payload = new List<KeyValuePair<string, string>>
            {
                new KeyValuePair<string, string>("check", args.Check.ToString()),
            };
            switch (args.Check)
            {
                case RewatchProbeCheck.Cycle:
                {
                    int before = flight.WatchedRecordingIndex;
                    bool ran = flight.CycleWatchLikeTheWKey();
                    payload.Add(new KeyValuePair<string, string>("ran", ran ? "true" : "false"));
                    int after = flight.WatchedRecordingIndex;
                    payload.Add(new KeyValuePair<string, string>("watchedBefore", before.ToString(ic)));
                    payload.Add(new KeyValuePair<string, string>("watchedAfter", after.ToString(ic)));
                    break;
                }
                case RewatchProbeCheck.ExitWatch:
                {
                    int before = flight.WatchedRecordingIndex;
                    flight.ExitWatchMode(endReason: WatchEndWarp.ReasonPlayerStop);
                    payload.Add(new KeyValuePair<string, string>("watchedBefore", before.ToString(ic)));
                    payload.Add(new KeyValuePair<string, string>("watching",
                        flight.WatchedRecordingIndex >= 0 ? "true" : "false"));
                    break;
                }
                case RewatchProbeCheck.MapFocus:
                {
                    PlanetariumCamera cam = PlanetariumCamera.fetch;
                    Vessel v = FindRewatchProbeVessel(args.Target);
                    CelestialBody body = v == null ? FindRewatchProbeBody(args.Target) : null;
                    MapObject tgt = v != null ? v.mapObject : (body != null ? body.MapObject : null);
                    if (cam == null || tgt == null)
                    {
                        RejectRewatch(TestCommandRewatch.TargetNotFoundReason, "target=" + args.Target
                            + " camera=" + (cam != null));
                        return;
                    }
                    string before = RewatchMapFocusGate.Describe(cam.target);
                    cam.SetTarget(tgt);
                    payload.Add(new KeyValuePair<string, string>("focusBefore", before.Replace(' ', '_')));
                    payload.Add(new KeyValuePair<string, string>("focusAfter",
                        RewatchMapFocusGate.Describe(cam.target).Replace(' ', '_')));
                    payload.Add(new KeyValuePair<string, string>("moved", cam.target == tgt ? "true" : "false"));
                    break;
                }
                case RewatchProbeCheck.MapMenu:
                {
                    Vessel v = FindRewatchProbeVessel(args.Target);
                    CelestialBody body = v == null ? FindRewatchProbeBody(args.Target) : null;
                    OrbitDriver driver = v != null ? v.orbitDriver : (body != null ? body.orbitDriver : null);
                    if (driver == null)
                    {
                        RejectRewatch(TestCommandRewatch.TargetNotFoundReason, "target=" + args.Target);
                        return;
                    }
                    var option = new KSP.UI.Screens.Mapview.MapContextMenuOptions.FocusObject(driver);
                    bool enabled = option.OptionInteractableCondition == null || option.OptionInteractableCondition();
                    uint activeBefore = ActiveVesselPidOrZero();
                    // The entry's own press (stock's OnSelect, Harmony-patched).
                    option.onOptionSelected?.Invoke();
                    payload.Add(new KeyValuePair<string, string>("enabled", enabled ? "true" : "false"));
                    payload.Add(new KeyValuePair<string, string>("tooltipRewatch",
                        string.Equals(option.tooltipText, CameraDroneIdentity.NotWhileRewatchingText,
                            System.StringComparison.Ordinal) ? "true" : "false"));
                    payload.Add(new KeyValuePair<string, string>("activeBefore", activeBefore.ToString(ic)));
                    payload.Add(new KeyValuePair<string, string>("activeAfter", ActiveVesselPidOrZero().ToString(ic)));
                    payload.Add(new KeyValuePair<string, string>("scene", HighLogic.LoadedScene.ToString()));
                    break;
                }
                case RewatchProbeCheck.Switch:
                {
                    Vessel v = FindRewatchProbeVessel(args.Target);
                    if (v == null)
                    {
                        RejectRewatch(TestCommandRewatch.TargetNotFoundReason, "target=" + args.Target);
                        return;
                    }
                    uint activeBefore = ActiveVesselPidOrZero();
                    bool switched = FlightGlobals.SetActiveVessel(v);
                    payload.Add(new KeyValuePair<string, string>("switched", switched ? "true" : "false"));
                    payload.Add(new KeyValuePair<string, string>("activeBefore", activeBefore.ToString(ic)));
                    payload.Add(new KeyValuePair<string, string>("activeAfter", ActiveVesselPidOrZero().ToString(ic)));
                    break;
                }
                case RewatchProbeCheck.Gates:
                {
                    Recording root = RewatchSession.ResolveRoot(RewatchSession.MissionTreeId);
                    bool rewindOpen = RewindLauncher.CanRewindPreFileCheck(root != null ? "probe" : null,
                        out string rewindReason, false);
                    bool ffOpen = RewindLauncher.CanFastForwardPreRuntime(root, out string ffReason, false);
                    bool rewatching = RewatchHooks.CallIsRunning();
                    string warpTo = MissionsWindowUI.MissionWarpToDisabledReason(true, true, false, true, true, rewatching);
                    string timeline = TimelineWindowUI.WarpToTimeDisabledReason(true, null, false, false, rewatching);
                    string spawn = CameraDroneIdentity.Exists ? CameraDroneIdentity.BlockedHoverText : null;
                    string watchOther = FarWatchDecisions.WatchRequestHover(
                        FarWatchDecisions.DecideWatchRequest(FarWatchState.Following, true, true, false, true, 1e9,
                            true, rewatch: flight.IsRewatchForWatch, rewatchMember: false), null);
                    var gates = new[]
                    {
                        new KeyValuePair<string, string>("rewind", TestCommandRewatch.GateToken(rewindOpen, rewindReason)),
                        new KeyValuePair<string, string>("fastForward", TestCommandRewatch.GateToken(ffOpen, ffReason)),
                        new KeyValuePair<string, string>("missionWarpTo",
                            TestCommandRewatch.GateToken(string.IsNullOrEmpty(warpTo), warpTo)),
                        new KeyValuePair<string, string>("timelineWarpTo",
                            TestCommandRewatch.GateToken(string.IsNullOrEmpty(timeline), timeline)),
                        new KeyValuePair<string, string>("realSpawn",
                            TestCommandRewatch.GateToken(spawn == null, spawn)),
                        new KeyValuePair<string, string>("watchOtherMission",
                            TestCommandRewatch.GateToken(string.IsNullOrEmpty(watchOther), watchOther)),
                        new KeyValuePair<string, string>("isolatedTests", rewatching
                            ? TestCommandRewatch.GateRewatch : TestCommandRewatch.GateOpen),
                    };
                    for (int i = 0; i < gates.Length; i++)
                    {
                        payload.Add(gates[i]);
                        ParsekLog.Info(RewatchDecisions.Tag, "Gate " + gates[i].Key + "=" + gates[i].Value
                            + (gates[i].Value == TestCommandRewatch.GateRewatch
                                ? ": greyed, " + CameraDroneIdentity.NotWhileRewatchingText : string.Empty));
                    }
                    break;
                }
            }
            ParsekLog.Info(Tag, "rewatch probe " + TestCommandRewatch.FormatPayload(payload));
            SetExecResult("OK", payload, null);
        }

        private void TryCompleteRewatch(double now)
        {
            double elapsed = now - completionStartedAt;
            double budget = DeferralBudget.BudgetSeconds(TestCommandRewatch.Verb);
            RewatchState state = RewatchSession.State;
            RewatchCompletion decision;
            if (rewatchPendingOp == RewatchOp.Jump)
            {
                TryCompleteRewatchJump(elapsed, budget);
                return;
            }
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

        private void TryCompleteRewatchJump(double elapsed, double budget)
        {
            bool started = RewatchSession.JumpCount > rewatchJumpCountBefore;
            RewatchJumpOutcome outcome = RewatchSession.LastJumpOutcome;
            RewatchCompletion decision = TestCommandRewatch.DecideJumpCompletion(started, outcome,
                RewatchSession.IsJumpPending, RewatchSession.IsInVisitFlight, elapsed);
            if (decision == RewatchCompletion.KeepWaiting && elapsed < budget)
                return;
            string id = completionId; long seq = completionSeq; string verb = completionVerb;
            ClearTwoPhase();
            string elapsedText = elapsed.ToString("F1", CultureInfo.InvariantCulture);
            if (decision == RewatchCompletion.CompleteOk)
            {
                RewatchJumpRequest req = RewatchSession.RunningJump;
                ParsekFlight flight = ParsekFlight.Instance;
                List<KeyValuePair<string, string>> payload = TestCommandRewatch.BuildJumpPayload(req.RowKey,
                    req.TargetUT, RewatchSession.LastJumpFromUT, RewatchSession.LastJumpArrivedUT,
                    RewatchSession.LastJumpErrorSeconds, RewatchSession.LastJumpMaxRate,
                    RewatchSession.LastJumpSeamsCrossed,
                    flight != null && flight.FarWatch != null ? flight.FarWatch.FollowedRecordingId : null);
                ParsekLog.Info(Tag, "rewatch jump complete " + TestCommandRewatch.FormatPayload(payload)
                    + " elapsed=" + elapsedText + "s");
                EmitExecutedTerminal(id, seq, verb, "OK", payload, null, dequeueHead: true);
                return;
            }
            if (decision == RewatchCompletion.CompleteFailed)
            {
                string why = TestCommandRewatch.JumpCancelledReasonPrefix
                    + (started && outcome == RewatchJumpOutcome.Cancelled
                        ? (RewatchSession.LastJumpCancelReason ?? "unknown")
                        : (started ? "visit-ended" : "never-started"));
                ParsekLog.Error(Tag, "rewatch jump error reason=" + why + " state=" + RewatchSession.State
                    + " elapsed=" + elapsedText + "s");
                EmitExecutedTerminal(id, seq, verb, "ERROR", null, why, dequeueHead: true);
                return;
            }
            TestCommandDiagnostics.Timeout(id, verb, elapsed, TestCommandRewatch.TimeoutReason);
            ParsekLog.Error(Tag, "rewatch jump timeout state=" + RewatchSession.State + " elapsed=" + elapsedText + "s");
            EmitExecutedTerminal(id, seq, verb, "ERROR", null, TestCommandRewatch.TimeoutReason, dequeueHead: true);
        }

        private void RejectRewatch(string reason, string detail)
        {
            ParsekLog.Warn(Tag, "rewatch rejected reason=" + reason + " " + detail);
            SetExecResult("REJECTED", null, reason);
        }
    }
}
