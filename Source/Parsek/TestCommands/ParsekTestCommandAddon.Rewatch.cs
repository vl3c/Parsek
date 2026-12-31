using System.Collections.Generic;
using System.Globalization;
using System.Reflection;
using HarmonyLib;
using KSP.UI.Screens;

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
        private bool rewatchJumpStopWasRunning;
        private bool rewatchJumpAwaitStart;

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
            string showArg = ArgOrNull(cmd, TestCommandRewatch.ShowKey);
            string awaitArg = ArgOrNull(cmd, TestCommandRewatch.AwaitKey);
            string vesselArg = ArgOrNull(cmd, TestCommandRewatch.VesselKey);
            string argReason = TestCommandRewatch.TryParseArgs(opArg, treeArg, checkArg, targetArg,
                toArg, rowArg, utArg, showArg, awaitArg, vesselArg, out TestCommandRewatch.Args args);
            string holdArg = ArgOrNull(cmd, TestCommandRewatch.HoldKey);
            HeldLoadMode hold = HeldLoadMode.None;
            if (argReason == null)
                argReason = TestCommandRewatch.TryParseHold(args.Op, holdArg, out hold);
            if (argReason != null)
            {
                RejectRewatch(argReason, "op=" + (opArg ?? string.Empty) + " tree=" + (treeArg ?? string.Empty)
                    + " check=" + (checkArg ?? string.Empty) + " target=" + (targetArg ?? string.Empty)
                    + " to=" + (toArg ?? string.Empty) + " row=" + (rowArg ?? string.Empty)
                    + " ut=" + (utArg ?? string.Empty) + " show=" + (showArg ?? string.Empty)
                    + " await=" + (awaitArg ?? string.Empty) + " vessel=" + (vesselArg ?? string.Empty)
                    + " hold=" + (holdArg ?? string.Empty));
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
                    // V works in every watch: vkey and look also probe a plain one (their bodies
                    // refuse while nothing, or no cabin, is watched), and so do Camera Tools' keys.
                    if (!RewatchSession.IsInVisitFlight && args.Check != RewatchProbeCheck.VKey
                        && args.Check != RewatchProbeCheck.Look && args.Check != RewatchProbeCheck.CameraTools)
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
                case RewatchOp.Profile:
                {
                    RewatchProfile(args);
                    return;
                }
                case RewatchOp.JumpStop:
                {
                    if (!RewatchSession.IsInVisitFlight)
                    {
                        RejectRewatch(TestCommandRewatch.NotWatchingReason, "state=" + RewatchSession.State);
                        return;
                    }
                    RewatchJumpStop();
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
            RewatchEntryVerdict verdict = RewatchSession.EvaluateEntryForTree(treeId, out Recording _, isStart: false);
            if (!verdict.Allowed)
            {
                ParsekLog.Warn(Tag, "rewatch start refused reason=" + verdict.Token + " tree=" + treeId);
                SetExecResult("ERROR", null, TestCommandRewatch.EntryRefusedReasonPrefix + verdict.Token);
                return;
            }
            ParsekLog.Info(Tag, "rewatch start tree=" + treeId + " mission='" + (mission?.Name ?? "(none)") + "'");
            AutomationHeldLoadPatch.Arm(hold);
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
                if (args.Vessel != null)
                {
                    string vesselReason;
                    lineId = TestCommandRewatch.ResolveVesselLineId(profile, args.Vessel, out vesselReason);
                    if (vesselReason != null)
                    {
                        RejectRewatch(vesselReason, "vessel=" + args.Vessel + " rows=" + (rows != null ? rows.Count : -1));
                        return;
                    }
                }
                else
                {
                    ParsekFlight flight = ParsekFlight.Instance;
                    lineId = RewatchJumpRows.ResolveWatchedLineId(profile,
                        flight != null && flight.FarWatch != null ? flight.FarWatch.FollowedRecordingId : null);
                }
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
                + (request.Label ?? "") + "' targetUT=" + request.TargetUT.ToString("R", CultureInfo.InvariantCulture)
                + " await=" + (args.AwaitStart ? "start" : "arrive") + " line=" + (request.LineId ?? "(none)")
                + " vessel=" + (args.Vessel ?? "(watched)"));
            rewatchJumpAwaitStart = args.AwaitStart;
            rewatchPendingOp = RewatchOp.Jump;
            SetExecResult(PendingVerdict, null, null);
        }

        /// <summary>
        /// op=profile (design 13 item 1): the F key, through the key's own body
        /// (<see cref="ParsekFlight.ToggleRewatchProfile"/>) behind the key's own state predicate;
        /// open / close press it only when the window is not already so.
        /// </summary>
        private void RewatchProfile(TestCommandRewatch.Args args)
        {
            string refusal = TestCommandRewatch.ProfileRefusal(RewatchSession.State);
            if (refusal != null)
            {
                RejectRewatch(refusal, "op=profile state=" + RewatchSession.State);
                return;
            }
            ParsekFlight flight = ParsekFlight.Instance;
            if (flight == null || !HighLogic.LoadedSceneIsFlight)
            {
                RejectRewatch(TestCommandRewatch.NoFlightReason, "scene=" + HighLogic.LoadedScene);
                return;
            }
            bool openBefore = flight.IsRewatchProfileOpen();
            bool toggled = TestCommandRewatch.ProfileShowNeedsToggle(args.Show, openBefore);
            bool open = openBefore;
            string treeId;
            string title;
            bool ok = toggled
                ? flight.ToggleRewatchProfile("seam", out open, out treeId, out title)
                : flight.ResolveRewatchProfileTarget(out treeId, out Mission _, out title);
            if (!ok)
            {
                ParsekLog.Warn(Tag, "rewatch profile error reason=" + TestCommandRewatch.NoMissionReason
                    + " show=" + args.Show + " tree=" + (treeId ?? "(none)"));
                SetExecResult("ERROR", null, TestCommandRewatch.NoMissionReason);
                return;
            }
            List<KeyValuePair<string, string>> payload = TestCommandRewatch.BuildProfilePayload(open, toggled,
                treeId, title);
            ParsekLog.Info(Tag, "rewatch profile show=" + args.Show + " openBefore=" + (openBefore ? "true" : "false")
                + " open=" + (open ? "true" : "false") + " toggled=" + (toggled ? "true" : "false")
                + " tree=" + treeId + " mission=\"" + (title ?? "") + "\"");
            SetExecResult("OK", payload, null);
        }

        /// <summary>
        /// op=jumpstop (design 13 item 2): the running row's `x` (<see cref="RewatchJumpRows.PressStop"/>),
        /// pressed only when the Profile window's facts would draw it; answers once the jump reads
        /// Cancelled and the warp is at 1x.
        /// </summary>
        private void RewatchJumpStop()
        {
            RewatchJumpFacts facts = RewatchHooks.CallJumpFacts(RewatchSession.MissionTreeId);
            bool wasRunning = RewatchSession.IsJumpRunning;
            string refusal = TestCommandRewatch.TryPressJumpStop(facts);
            if (refusal != null)
            {
                RejectRewatch(refusal, "inVisit=" + facts.InVisit + " running=" + facts.Running
                    + " last=" + RewatchSession.LastJumpOutcome);
                return;
            }
            rewatchJumpStopWasRunning = wasRunning;
            ParsekLog.Info(Tag, "rewatch jumpstop pressed row=" + (facts.TargetRowKey ?? "(ut)")
                + " running=" + (wasRunning ? "true" : "false") + " queued=" + (RewatchSession.IsJumpPending ? "true" : "false")
                + " rateIndex=" + RewatchSession.CurrentWarpRateIndex.ToString(CultureInfo.InvariantCulture));
            rewatchPendingOp = RewatchOp.JumpStop;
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
                {
                    // The first match, as the Profile window's own lookup takes it.
                    tree = trees[i];
                    break;
                }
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

        /// <summary>
        /// The first part of a loaded real vessel in the flight (not the drone, not a ghost), or
        /// null: the part menu probe's target.
        /// </summary>
        private static Part FindRewatchRealVesselPart(out Vessel owner)
        {
            owner = null;
            if (!HighLogic.LoadedSceneIsFlight || FlightGlobals.Vessels == null)
                return null;
            List<Vessel> all = FlightGlobals.Vessels;
            for (int i = 0; i < all.Count; i++)
            {
                Vessel v = all[i];
                if (v == null || !v.loaded || CameraDroneIdentity.IsDrone(v.persistentId, v.id))
                    continue;
                if (GhostMapPresence.IsGhostOrDroneVessel(v.persistentId))
                    continue;
                Part part = v.rootPart != null ? v.rootPart : (v.parts != null && v.parts.Count > 0 ? v.parts[0] : null);
                if (part == null)
                    continue;
                owner = v;
                return part;
            }
            return null;
        }

        /// <summary>
        /// Posts one message through a listed stock source and one through the stock mailbox, and
        /// says whether each showed; what showed is removed again. False with no lab part or no
        /// stock message UI.
        /// </summary>
        private static bool TryProbeScienceNotice(out bool screenShown, out bool mailShown)
        {
            screenShown = false;
            mailShown = false;
            AvailablePart labPart = PartLoader.getPartInfoByName("Large.Crewed.Lab");
            ModuleScienceLab lab = labPart != null && labPart.partPrefab != null
                ? labPart.partPrefab.FindModuleImplementing<ModuleScienceLab>() : null;
            MethodInfo post = AccessTools.Method(typeof(ModuleScienceLab), "TransmissionErrorScreenMessage");
            MessageSystem mailbox = MessageSystem.Instance;
            ScreenMessages screen = ScreenMessages.Instance;
            if (lab == null || post == null || mailbox == null || screen == null)
                return false;
            const string text = TestCommandRewatch.ScienceNoticeProbeText;
            post.Invoke(lab, new object[] { text });
            ScreenMessage shown = screen.ActiveMessages.Find(m => m != null && m.message != null && m.message.Contains(text));
            screenShown = shown != null;
            if (shown != null)
                ScreenMessages.RemoveMessage(shown);
            mailbox.AddMessage(new MessageSystem.Message(text, text,
                MessageSystemButton.MessageButtonColor.GREEN, MessageSystemButton.ButtonIcons.MESSAGE), false);
            List<MessageSystem.Message> mails = mailbox.FindMessages(m => m.messageTitle == text);
            mailShown = mails.Count > 0;
            foreach (MessageSystem.Message mail in mails)
                if (mail.button != null)
                    mailbox.DiscardMessage(mail.button);
            return true;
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
                case RewatchProbeCheck.MapTab:
                {
                    PlanetariumCamera cam = PlanetariumCamera.fetch;
                    string before = cam != null ? RewatchMapFocusGate.Describe(cam.target) : "(no-camera)";
                    RewatchTabRecenterTarget moved = flight.RecenterRewatchMapCameraLikeTheTabKey();
                    payload.Add(new KeyValuePair<string, string>("target", moved.ToString()));
                    payload.Add(new KeyValuePair<string, string>("focusBefore", before.Replace(' ', '_')));
                    payload.Add(new KeyValuePair<string, string>("focusAfter",
                        (cam != null ? RewatchMapFocusGate.Describe(cam.target) : "(no-camera)").Replace(' ', '_')));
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
                case RewatchProbeCheck.GhostMenu:
                {
                    // The left click's own body on the watched ghost's map icon, then closed.
                    int watched = flight.WatchedRecordingIndex;
                    if (watched < 0 || !GhostMapPresence.TryGetGhostMapVesselForRecording(watched, out Vessel ghost))
                    {
                        RejectRewatch(TestCommandRewatch.TargetNotFoundReason,
                            "watched=" + watched.ToString(ic) + " ghostMapVessel=false");
                        return;
                    }
                    DialogGUIBase[] entries = Parsek.Patches.GhostIconClickPatch.OpenGhostIconMenu(ghost, "seam");
                    var labels = new List<string>();
                    for (int i = 0; entries != null && i < entries.Length; i++)
                    {
                        var button = entries[i] as DialogGUIButton;
                        if (button != null)
                            labels.Add(button.GetString != null ? button.GetString() : button.OptionText);
                    }
                    Parsek.Patches.GhostIconClickPatch.DismissCurrentMenu();
                    TestCommandRewatch.AddGhostMenuPayload(payload, watched, labels, Parsek.Patches.GhostIconClickPatch.SetAsTargetLabel);
                    break;
                }
                case RewatchProbeCheck.NextKey:
                case RewatchProbeCheck.PrevKey:
                {
                    // The ] / [ key's own body (ParsekFlight hands [ ] to the far watch while it runs).
                    FarWatchController fw = flight.FarWatch;
                    if (fw == null || !fw.IsRunning)
                    {
                        RejectRewatch(TestCommandRewatch.NoFlightReason, "farWatchRunning=false");
                        return;
                    }
                    int before = flight.WatchedRecordingIndex;
                    fw.OnCycleKey(args.Check == RewatchProbeCheck.PrevKey);
                    payload.Add(new KeyValuePair<string, string>("watchedBefore", before.ToString(ic)));
                    payload.Add(new KeyValuePair<string, string>("watchedAfter", flight.WatchedRecordingIndex.ToString(ic)));
                    payload.Add(new KeyValuePair<string, string>("dialog", RewatchLeaveConfirmDialog.IsOpen ? "open" : "closed"));
                    payload.Add(new KeyValuePair<string, string>("state", RewatchSession.State.ToString()));
                    break;
                }
                case RewatchProbeCheck.VKey:
                {
                    // The V key's own body (ParsekFlight's input poll calls it while a ghost is watched).
                    string modeBefore = flight.WatchCameraModeNameForFarWatch;
                    if (modeBefore == "none")
                    {
                        RejectRewatch(TestCommandRewatch.NoFlightReason, "watching=false");
                        return;
                    }
                    flight.PressWatchCameraModeKeyForSeam();
                    payload.Add(new KeyValuePair<string, string>("modeBefore", modeBefore));
                    payload.Add(new KeyValuePair<string, string>("modeAfter", flight.WatchCameraModeNameForFarWatch));
                    flight.ReadMountedCameraForSeam(out string camera, out int cameraIndex, out int cameraCount);
                    payload.Add(new KeyValuePair<string, string>("camera", string.IsNullOrEmpty(camera) ? "none" : camera.Replace(' ', '_')));
                    payload.Add(new KeyValuePair<string, string>("cameraIndex", cameraIndex.ToString(ic)));
                    payload.Add(new KeyValuePair<string, string>("cameraCount", cameraCount.ToString(ic)));
                    payload.Add(new KeyValuePair<string, string>("state", RewatchSession.State.ToString()));
                    break;
                }
                case RewatchProbeCheck.Look:
                {
                    if (!flight.TryTurnHeadForSeam(args.Target, out float headPitch, out float headYaw))
                    {
                        RejectRewatch(TestCommandRewatch.TargetNotFoundReason, "look=" + args.Target);
                        return;
                    }
                    payload.Add(new KeyValuePair<string, string>("look", args.Target));
                    payload.Add(new KeyValuePair<string, string>("pitch", headPitch.ToString("F0", ic)));
                    payload.Add(new KeyValuePair<string, string>("yaw", headYaw.ToString("F0", ic)));
                    break;
                }
                case RewatchProbeCheck.CameraTools:
                {
                    if (!flight.PressCameraToolsForSeam(args.Target, out string toolsAnswer))
                    {
                        RejectRewatch(TestCommandRewatch.TargetNotFoundReason, "cameratools=" + args.Target);
                        return;
                    }
                    payload.Add(new KeyValuePair<string, string>("cameratools", args.Target));
                    payload.Add(new KeyValuePair<string, string>("answer", toolsAnswer));
                    break;
                }
                case RewatchProbeCheck.PauseExit:
                {
                    // Stock's pause menu, its Space Center button's own (wrapped) click: in the
                    // visit it asks first and the menu stays open behind the question.
                    if (!PauseMenu.exists)
                    {
                        RejectRewatch(TestCommandRewatch.NoFlightReason, "pauseMenu=false");
                        return;
                    }
                    if (!PauseMenu.isOpen)
                        PauseMenu.Display();
                    if (!TryFindPauseMenuButton("spacecenter", out DialogGUIButton button, out int labelIndex))
                    {
                        RejectRewatch(TestCommandRewatch.TargetNotFoundReason, "button=spacecenter");
                        return;
                    }
                    bool interactable = button.OptionInteractableCondition == null || button.OptionInteractableCondition();
                    if (interactable)
                        button.onOptionSelected?.Invoke();
                    payload.Add(new KeyValuePair<string, string>("labelIndex", labelIndex.ToString(ic)));
                    payload.Add(new KeyValuePair<string, string>("interactable", interactable ? "true" : "false"));
                    payload.Add(new KeyValuePair<string, string>("dialog", RewatchLeaveConfirmDialog.IsOpen ? "open" : "closed"));
                    payload.Add(new KeyValuePair<string, string>("state", RewatchSession.State.ToString()));
                    break;
                }
                case RewatchProbeCheck.LeaveCancel:
                case RewatchProbeCheck.LeaveConfirm:
                {
                    bool pressed = RewatchLeaveConfirmDialog.TryPress(args.Check == RewatchProbeCheck.LeaveConfirm);
                    // A player's Cancel leaves the pause menu standing; they close it with Esc
                    // and the rewatch runs on (a paused game would hold the visit's clock).
                    if (args.Check == RewatchProbeCheck.LeaveCancel && PauseMenu.exists && PauseMenu.isOpen)
                        PauseMenu.Close();
                    payload.Add(new KeyValuePair<string, string>("pressed", pressed ? "true" : "false"));
                    payload.Add(new KeyValuePair<string, string>("pauseMenu", PauseMenu.exists && PauseMenu.isOpen ? "open" : "closed"));
                    payload.Add(new KeyValuePair<string, string>("dialog", RewatchLeaveConfirmDialog.IsOpen ? "open" : "closed"));
                    payload.Add(new KeyValuePair<string, string>("state", RewatchSession.State.ToString()));
                    break;
                }
                case RewatchProbeCheck.PartMenuBlocked:
                {
                    // Stock's own SpawnPartActionWindow (it ends in the SelectPart the lock
                    // patches) on a part of a loaded real vessel, then stock's own list read.
                    UIPartActionController upac = UIPartActionController.Instance;
                    Part part = FindRewatchRealVesselPart(out Vessel owner);
                    if (upac == null || part == null)
                    {
                        RejectRewatch(TestCommandRewatch.NoRealVesselReason,
                            "check=part-menu-blocked controller=" + (upac != null) + " loadedRealVessel=" + (part != null));
                        return;
                    }
                    bool lockOn = RewatchHooks.CallBlocksVesselInteraction();
                    bool listedBefore = upac.ItemListContains(part, false);
                    upac.SpawnPartActionWindow(part);
                    bool listedAfter = upac.ItemListContains(part, false);
                    // A menu the lock let through is closed again, so the probe leaves no window up.
                    if (listedAfter && !listedBefore)
                        upac.Deselect(false);
                    TestCommandRewatch.AddPartMenuPayload(payload, owner.persistentId, part.persistentId,
                        part.partInfo != null ? part.partInfo.name : null, lockOn, listedBefore, listedAfter);
                    break;
                }
                case RewatchProbeCheck.ModNotice:
                {
                    // Stock's own public post with BetterTimeWarp's text: every overload ends in
                    // the private PostMessage the hiding patch prefixes. A message that does show
                    // is removed again at once.
                    string text = RewatchModNotices.BetterTimeWarpDisablingEc;
                    bool rewatching = RewatchHooks.CallIsRunning();
                    ScreenMessage shown = ScreenMessages.PostScreenMessage(text, 0.5f, ScreenMessageStyle.UPPER_CENTER);
                    if (shown != null)
                        ScreenMessages.RemoveMessage(shown);
                    TestCommandRewatch.AddModNoticePayload(payload, text, rewatching, shown != null);
                    break;
                }
                case RewatchProbeCheck.ScienceNotice:
                {
                    if (!TryProbeScienceNotice(out bool screenShown, out bool mailShown))
                    {
                        RejectRewatch(TestCommandRewatch.NoStockNoticeSourceReason, "check=science-notice");
                        return;
                    }
                    TestCommandRewatch.AddScienceNoticePayload(payload, RewatchHooks.CallIsInVisitFlight(),
                        screenShown, mailShown);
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
            if (rewatchPendingOp == RewatchOp.JumpStop)
            {
                TryCompleteRewatchJumpStop(elapsed, budget);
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
            bool awaitStart = rewatchJumpAwaitStart;
            int rateIndex = RewatchSession.CurrentWarpRateIndex;
            RewatchCompletion decision = awaitStart
                ? TestCommandRewatch.DecideJumpStartCompletion(started, outcome, RewatchSession.IsJumpPending,
                    RewatchSession.IsInVisitFlight, elapsed, rateIndex)
                : TestCommandRewatch.DecideJumpCompletion(started, outcome,
                    RewatchSession.IsJumpPending, RewatchSession.IsInVisitFlight, elapsed);
            if (decision == RewatchCompletion.KeepWaiting && elapsed < budget)
                return;
            string id = completionId; long seq = completionSeq; string verb = completionVerb;
            ClearTwoPhase();
            string elapsedText = elapsed.ToString("F1", CultureInfo.InvariantCulture);
            if (decision == RewatchCompletion.CompleteOk && awaitStart)
            {
                RewatchJumpRequest running = RewatchSession.RunningJump;
                List<KeyValuePair<string, string>> payload = TestCommandRewatch.BuildJumpStartPayload(
                    running.RowKey, running.TargetUT, RewatchSession.LastJumpFromUT,
                    Planetarium.GetUniversalTime(), RewatchSession.CurrentWarpRate,
                    RewatchSession.LastJumpSeamsCrossed, outcome);
                ParsekLog.Info(Tag, "rewatch jump started " + TestCommandRewatch.FormatPayload(payload)
                    + " rateIndex=" + rateIndex.ToString(CultureInfo.InvariantCulture) + " elapsed=" + elapsedText + "s");
                EmitExecutedTerminal(id, seq, verb, "OK", payload, null, dequeueHead: true);
                return;
            }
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

        private void TryCompleteRewatchJumpStop(double elapsed, double budget)
        {
            bool settled = !RewatchSession.IsJumpCancelPending && !RewatchSession.IsJumpPending
                && !RewatchSession.IsJumpRunning;
            RewatchJumpOutcome outcome = RewatchSession.LastJumpOutcome;
            int rateIndex = RewatchSession.CurrentWarpRateIndex;
            RewatchCompletion decision = TestCommandRewatch.DecideJumpStopCompletion(settled,
                rewatchJumpStopWasRunning, outcome, rateIndex, RewatchSession.IsInVisitFlight);
            if (decision == RewatchCompletion.KeepWaiting && elapsed < budget)
                return;
            string id = completionId; long seq = completionSeq; string verb = completionVerb;
            ClearTwoPhase();
            string elapsedText = elapsed.ToString("F1", CultureInfo.InvariantCulture);
            if (decision == RewatchCompletion.CompleteOk)
            {
                bool started = rewatchJumpStopWasRunning;
                string reason = started ? RewatchSession.LastJumpCancelReason : RewatchJumpRows.StopReason;
                List<KeyValuePair<string, string>> payload = TestCommandRewatch.BuildJumpStopPayload(reason,
                    rateIndex, Planetarium.GetUniversalTime(), started);
                ParsekLog.Info(Tag, "rewatch jumpstop complete " + TestCommandRewatch.FormatPayload(payload)
                    + " elapsed=" + elapsedText + "s");
                EmitExecutedTerminal(id, seq, verb, "OK", payload, null, dequeueHead: true);
                return;
            }
            if (decision == RewatchCompletion.CompleteFailed)
            {
                string why = TestCommandRewatch.JumpStopFailedReasonPrefix
                    + (RewatchSession.IsInVisitFlight ? "outcome-" + outcome : "visit-ended");
                ParsekLog.Error(Tag, "rewatch jumpstop error reason=" + why + " state=" + RewatchSession.State
                    + " rateIndex=" + rateIndex.ToString(CultureInfo.InvariantCulture) + " elapsed=" + elapsedText + "s");
                EmitExecutedTerminal(id, seq, verb, "ERROR", null, why, dequeueHead: true);
                return;
            }
            TestCommandDiagnostics.Timeout(id, verb, elapsed, TestCommandRewatch.TimeoutReason);
            ParsekLog.Error(Tag, "rewatch jumpstop timeout state=" + RewatchSession.State + " settled=" + settled
                + " outcome=" + outcome + " rateIndex=" + rateIndex.ToString(CultureInfo.InvariantCulture)
                + " elapsed=" + elapsedText + "s");
            EmitExecutedTerminal(id, seq, verb, "ERROR", null, TestCommandRewatch.TimeoutReason, dequeueHead: true);
        }

        /// <summary>
        /// LoadGame at the main menu of a save that waits for a crashed rewatch's put-back: the
        /// verb's own GamePersistence.LoadGame would walk past the gate the player meets, so the
        /// step presses stock's own Load callback instead (<c>MainMenu.OnLoadDialogFinished</c>,
        /// where <see cref="MainMenuLoadRewatchGatePatch"/> sits). True when it handled the step:
        /// refused, or stock is loading the save. Stock's callback sets the current game before it
        /// returns, and the main menu holds none.
        /// </summary>
        private bool TryPressStockLoadOfAWaitingSave(string save, string name)
        {
            if (HighLogic.LoadedScene != GameScenes.MAINMENU || name != "persistent" || !RewatchPutBackGate.IsWaiting(save))
                return false;
            MainMenu menu = FindObjectOfType<MainMenu>();
            MethodInfo load = AccessTools.Method(typeof(MainMenu), "OnLoadDialogFinished", new[] { typeof(string) });
            if (menu == null || load == null)
            {
                ParsekLog.Error(Tag, "loadgame stock-load press impossible menu=" + (menu != null) + " method=" + (load != null));
                SetExecResult("ERROR", null, "load-failed");
                return true;
            }
            HighLogic.CurrentGame = null;
            load.Invoke(menu, new object[] { save });
            Game game = HighLogic.CurrentGame;
            if (game == null)
            {
                ParsekLog.Info(Tag, "loadgame stock-load press refused save=" + save + " stillWaiting=" + RewatchPutBackGate.IsWaiting(save));
                SetExecResult("REJECTED", null, TestCommandLoadGame.RewatchPutBackWaitingReason);
                return true;
            }
            ParsekLog.Info(Tag, "loadgame stock-load press accepted save=" + save + " startScene=" + game.startScene);
            loadInFlight = true;
            loadGameSave = save;
            loadExpectedScene = MapScene(game.startScene);
            SetExecResult(PendingVerdict, null, null);
            return true;
        }

        private void RejectRewatch(string reason, string detail)
        {
            ParsekLog.Warn(Tag, "rewatch rejected reason=" + reason + " " + detail);
            SetExecResult("REJECTED", null, reason);
        }
    }
}
