using System.Collections.Generic;
using System.Globalization;

namespace Parsek.TestCommands
{
    /// <summary>The Rewatch ops.</summary>
    internal enum RewatchOp
    {
        Start,
        Stop,
        Status,
        /// <summary>Test-only: quit the game mid-rewatch without leaving (the next start's recovery).</summary>
        Abandon,
        /// <summary>
        /// Drives one of the mission-only rule's entry points (design 8 row 2) through its real
        /// code in the visit's flight and answers what it did.
        /// </summary>
        Probe,
        /// <summary>
        /// The jump to a mission moment (design 13): warps to a Profile row (or a UT) the way the
        /// row's `&gt;` does and answers once it arrived at 1x.
        /// </summary>
        Jump,
        /// <summary>
        /// The F key of a rewatch (design 13 item 1): toggles the rewatched mission's Profile
        /// window through the key's own body; <c>show=open|close</c> are its idempotent variants.
        /// </summary>
        Profile,
        /// <summary>
        /// The running jump's row `x` (design 13 item 2): stops the jump through the press's own
        /// call and answers once it reads Cancelled at 1x.
        /// </summary>
        JumpStop,
    }

    /// <summary>What <c>Rewatch op=profile</c> asks of the Profile window.</summary>
    internal enum RewatchProfileShow
    {
        /// <summary>The F key: open it, or close it when it shows the rewatched mission.</summary>
        Toggle,
        /// <summary>Open it; nothing when it is already open on the rewatched mission.</summary>
        Open,
        /// <summary>Close it; nothing when it is not open on the rewatched mission.</summary>
        Close,
    }

    /// <summary>The mission-only rule's entry points a probe drives (design 8 row 2).</summary>
    internal enum RewatchProbeCheck
    {
        /// <summary>The W key's cycle (WatchModeController.CycleToNextWatchable).</summary>
        Cycle,
        /// <summary>The map camera focus on a body or vessel (PlanetariumCamera.SetTarget).</summary>
        MapFocus,
        /// <summary>The stock map menu's Focus entry (FocusObject: its enabled state, then its press).</summary>
        MapMenu,
        /// <summary>A plain active-vessel switch (FlightGlobals.SetActiveVessel).</summary>
        Switch,
        /// <summary>A player's watch exit (Stop Watching, the W* toggle).</summary>
        ExitWatch,
        /// <summary>The greyed Parsek actions' reasons (Rewind, Fast-forward, Warp to, Real Spawn Control).</summary>
        Gates,
        /// <summary>The map Tab recenter on the watched vessel (WatchModeController.RecenterRewatchMapCamera).</summary>
        MapTab,
        /// <summary>The Parsek ghost icon menu on the watched ghost's map vessel (GhostIconClickPatch.OpenGhostIconMenu).</summary>
        GhostMenu,
        /// <summary>The ] key's body in the visit (FarWatchController.OnCycleKey): the next vessel of the mission.</summary>
        NextKey,
        /// <summary>The [ key's body in the visit (FarWatchController.OnCycleKey): the previous vessel of the mission.</summary>
        PrevKey,
        /// <summary>The pause menu's Space Center button pressed (its wrapped click): the leave confirmation.</summary>
        PauseExit,
        /// <summary>The standing leave confirmation's Cancel (RewatchLeaveConfirmDialog.TryPress).</summary>
        LeaveCancel,
        /// <summary>The standing leave confirmation's Leave (RewatchLeaveConfirmDialog.TryPress).</summary>
        LeaveConfirm,
        /// <summary>
        /// The interaction lock (design 15): stock's own <c>SpawnPartActionWindow</c> on a part of
        /// a loaded real vessel, then whether stock's part menu list holds that part.
        /// </summary>
        PartMenuBlocked,
        /// <summary>The V key's body on the watched ghost (WatchModeController.ToggleCameraMode): Free / Horizon.</summary>
        VKey,
        /// <summary>The head's turn in a cabin (IVA) view, as far as it goes: target up, down, left,
        /// right, or ahead (straight again).</summary>
        Look,
        /// <summary>Camera Tools Continued's keys: target flyby, chase or path (its activate
        /// key in that mode), newkey (its path window's New Key) or end (its revert key).</summary>
        CameraTools,
        /// <summary>
        /// The mod notice hiding (design 16): stock's own <c>ScreenMessages.PostScreenMessage</c>
        /// with BetterTimeWarp's "Disabling EC Usage" text, then whether stock handed back a
        /// message (shown) or null (hidden by <c>RewatchModNoticePatch</c>).
        /// </summary>
        ModNotice,
        /// <summary>
        /// The stock notice hiding (design 16): stock's own lab transmission error message (a
        /// listed source, posted off the lab part's prefab, which changes nothing) and a mailbox
        /// message through stock's <c>MessageSystem.AddMessage</c>, then whether each showed.
        /// </summary>
        ScienceNotice,
    }

    /// <summary>What a pending Rewatch step does on this poll.</summary>
    internal enum RewatchCompletion
    {
        KeepWaiting,
        CompleteOk,
        CompleteFailed,
    }

    /// <summary>
    /// The <c>Rewatch</c> seam verb (docs/dev/design-mission-rewatch.md 8 step 1), pure half.
    /// Grammar:
    /// <c>Rewatch op=start tree=&lt;id|first|latest|name:x&gt;</c> (the Space Center only):
    /// presses the mission's Rewatch the way its Missions window button does, TWO-PHASE, answers
    /// <c>OK state=Watching mission=&lt;treeId&gt; member=&lt;recordingId&gt;</c> once the far
    /// watch adopted the drone in the visit's flight (it crosses two loads, so its budget is
    /// <see cref="BudgetSeconds"/>); ERROR <c>entry-refused:&lt;token&gt;</c> when the gate
    /// refuses, <c>rewatch-aborted</c> when the session fell back to Idle first. With
    /// <c>hold=repeat|drop|late|return</c> (test-only) one of the visit's own scene loads is held
    /// back the way another mod may hold it (<see cref="HeldLoadMode"/>); REJECTED
    /// <c>hold-invalid</c>.
    /// <c>Rewatch op=stop</c> (the visit's flight): leaves (reason Seam), TWO-PHASE, answers
    /// <c>OK state=Idle scene=SPACECENTER restored=&lt;n&gt; deleted=&lt;m&gt; verified=&lt;bool&gt;</c>
    /// once the cold return's Space Center is up. <c>Rewatch op=status</c> answers at once.
    /// <c>Rewatch op=abandon</c> (test-only) answers OK, then quits the game without leaving.
    /// <c>Rewatch op=jump to=next|last</c>, <c>row=&lt;key&gt;</c> or <c>ut=&lt;ut&gt;</c> (exactly
    /// one; the visit's flight, Watching): the jump of design 13 through the session's one entry
    /// point (<c>to=next</c> the earliest moment ahead, <c>to=last</c> the latest, a row by its
    /// Profile key, a plain UT with no lead), TWO-PHASE, answers <c>OK row= targetUT= fromUT= ut=
    /// errS= maxRate= seams= watched=</c> once it arrived at 1x; ERROR <c>jump-cancelled:&lt;why&gt;</c>
    /// or <c>jump-refused:&lt;token&gt;</c>; REJECTED for the parse and the row picks. With
    /// <c>await=start</c> (default <c>arrive</c>) the same press answers earlier: <c>OK row= targetUT=
    /// fromUT= ut= rate= seams= started=true outcome=&lt;Running|Arrived&gt;</c> once the session
    /// reads the jump running above 1x (or already arrived); REJECTED <c>await-invalid</c>.
    /// <c>Rewatch op=profile [show=open|close|toggle]</c> (default toggle; the visit's flight,
    /// Watching): what the F key does, through the key's own body
    /// (<c>ParsekFlight.ToggleRewatchProfile</c>) minus the keyboard read and the text-field focus
    /// guard; open and close are no-ops when the window already is so. SINGLE-PHASE, answers
    /// <c>OK open=&lt;bool&gt; toggled=&lt;bool&gt; tree=&lt;id&gt; mission=&lt;name&gt;</c>; REJECTED
    /// <c>rewatch-not-active</c> (no rewatch), <c>rewatch-not-watching</c> (entering or ending),
    /// <c>show-invalid</c>, <c>no-flight</c>; ERROR <c>no-mission</c> when the visit names no tree or
    /// the flight has no UI. <c>Rewatch op=jumpstop</c> (the visit's flight, a jump running or
    /// queued): what the running row's `x` does (<see cref="RewatchJumpRows.PressStop"/>, reason
    /// <c>profile-stop</c>), TWO-PHASE, answers <c>OK reason=&lt;cancel reason&gt;
    /// rateIndex=&lt;i&gt; ut=&lt;ut&gt; started=&lt;bool&gt;</c> once the jump reads Cancelled
    /// and the warp is back at 1x (<c>started=false</c>: the press was still queued and was
    /// dropped before it started); REJECTED <c>no-running-jump</c>; ERROR
    /// <c>jump-stop-failed:&lt;why&gt;</c>.
    /// </summary>
    internal static class TestCommandRewatch
    {
        internal const string Verb = "Rewatch";
        internal const string OpKey = "op";
        internal const string TreeKey = "tree";
        internal const string CheckKey = "check";
        internal const string TargetKey = "target";
        internal const string ToKey = "to";
        internal const string RowKey = "row";
        internal const string UtKey = "ut";
        internal const string ShowKey = "show";
        internal const string AwaitKey = "await";
        /// <summary>op=jump with <c>to</c>: pick the row on this drawn Profile line (its vessel name), not the watched one.</summary>
        internal const string VesselKey = "vessel";

        /// <summary>op=start: hold one of the visit's own scene loads back, as another mod may (<see cref="HeldLoadMode"/>).</summary>
        internal const string HoldKey = "hold";

        /// <summary>Start crosses the rewind's load and the flight start's; stop the cold return.</summary>
        internal const double BudgetSeconds = 240.0;
        /// <summary>Frames the cold return's Space Center runs before stop answers.</summary>
        internal const int SettleFramesAfterReturn = 10;

        internal const string OpMissingReason = "op-missing";
        internal const string OpInvalidReason = "op-invalid";
        internal const string TreeMissingReason = "tree-missing";
        internal const string ArgUnreadReason = "arg-unread";
        internal const string EntryRefusedReasonPrefix = "entry-refused:";
        internal const string NotActiveReason = "rewatch-not-active";
        internal const string NotWatchingReason = "rewatch-not-watching";
        internal const string AbortedReason = "rewatch-aborted";
        internal const string TimeoutReason = "rewatch-timeout";
        internal const string WrongSceneReason = "rewatch-wrong-scene";
        internal const string CheckMissingReason = "check-missing";
        internal const string CheckInvalidReason = "check-invalid";
        internal const string TargetMissingReason = "target-missing";
        internal const string TargetNotFoundReason = "target-not-found";
        internal const string NoFlightReason = "no-flight";
        internal const string JumpTargetMissingReason = "jump-target-missing";
        internal const string JumpTargetAmbiguousReason = "jump-target-ambiguous";
        internal const string ToInvalidReason = "to-invalid";
        internal const string UtInvalidReason = "ut-invalid";
        internal const string RowNotFoundReason = "row-not-found";
        internal const string NoLaterRowReason = "no-later-row";
        internal const string NoProfileReason = "no-profile";
        internal const string JumpRefusedReasonPrefix = "jump-refused:";
        internal const string JumpCancelledReasonPrefix = "jump-cancelled:";
        internal const string ShowInvalidReason = "show-invalid";
        internal const string AwaitInvalidReason = "await-invalid";
        internal const string HoldInvalidReason = "hold-invalid";
        internal const string NoMissionReason = "no-mission";
        internal const string NoRunningJumpReason = "no-running-jump";
        internal const string JumpStopFailedReasonPrefix = "jump-stop-failed:";
        /// <summary>check=part-menu-blocked: no loaded real vessel (not the drone, not a ghost) with a part.</summary>
        internal const string NoRealVesselReason = "no-real-vessel";
        /// <summary>op=jump vessel=: no drawn Profile line has that name.</summary>
        internal const string VesselNotFoundReason = "vessel-not-found";
        /// <summary>op=jump vessel=: more than one drawn Profile line has that name.</summary>
        internal const string VesselAmbiguousReason = "vessel-ambiguous";
        /// <summary>Real seconds a queued jump may wait for the session to start it.</summary>
        internal const double JumpStartWaitSeconds = 10.0;

        internal static readonly string[] OpValues =
            { "start", "stop", "status", "abandon", "probe", "jump", "profile", "jumpstop" };
        internal static readonly string[] ArgKeys =
            { OpKey, TreeKey, CheckKey, TargetKey, ToKey, RowKey, UtKey, ShowKey, AwaitKey, VesselKey, HoldKey };
        internal static readonly string[] ToValues = { "next", "last" };
        internal static readonly string[] ShowValues = { "open", "close", "toggle" };
        internal static readonly string[] AwaitValues = { "arrive", "start" };
        internal static readonly string[] HoldValues = { "repeat", "drop", "late", "return" };
        internal static readonly string[] CheckValues = { "cycle", "mapfocus", "mapmenu", "switch", "exitwatch", "gates", "maptab", "ghostmenu", "nextkey", "prevkey", "pauseexit", "leavecancel", "leaveconfirm", "part-menu-blocked", "vkey", "look", "cameratools", "mod-notice", "science-notice" };

        /// <summary>A gate's answer in the gates probe: greyed with the rewatch's text, greyed for another reason, or open.</summary>
        internal const string GateRewatch = "rewatch";
        internal const string GateOther = "other";
        internal const string GateOpen = "open";

        internal struct Args
        {
            internal RewatchOp Op;
            internal string Tree;
            internal RewatchProbeCheck Check;
            internal string Target;
            /// <summary>op=jump: "next", "last", or null.</summary>
            internal string To;
            /// <summary>op=jump: a Profile row key, or null.</summary>
            internal string Row;
            /// <summary>op=jump: a plain target UT, or NaN.</summary>
            internal double Ut;
            /// <summary>op=profile: what to do with the window (Toggle when <c>show</c> is absent).</summary>
            internal RewatchProfileShow Show;
            /// <summary>op=jump <c>await=start</c>: answer once the jump runs above 1x, not at arrival.</summary>
            internal bool AwaitStart;
            /// <summary>op=jump with <c>to</c>: the drawn Profile line (by vessel name) to pick on, or null for the watched one.</summary>
            internal string Vessel;
        }

        /// <summary>The checks that name a target (a body name, a vessel's persistent id, or a direction to look).</summary>
        internal static bool CheckNeedsTarget(RewatchProbeCheck check)
        {
            return check == RewatchProbeCheck.MapFocus || check == RewatchProbeCheck.MapMenu
                || check == RewatchProbeCheck.Switch || check == RewatchProbeCheck.Look
                || check == RewatchProbeCheck.CameraTools;
        }

        /// <summary>Pure: a gate's reason as the probe's token.</summary>
        internal static string GateToken(bool open, string reason)
        {
            if (open)
                return GateOpen;
            return string.Equals(reason, CameraDroneIdentity.NotWhileRewatchingText, System.StringComparison.Ordinal)
                ? GateRewatch : GateOther;
        }

        /// <summary>
        /// Pure parse: op from its closed set (required); start needs a non-empty tree; every
        /// other op reads no tree. Returns the refusal reason, or null with <paramref name="args"/>.
        /// </summary>
        internal static string TryParseArgs(string op, string tree, out Args args)
        {
            return TryParseArgs(op, tree, null, null, out args);
        }

        /// <summary>
        /// Pure parse with the probe's keys: op=probe needs <c>check</c> from its closed set, and
        /// a <c>target</c> exactly when the check names one; no other op reads either key.
        /// </summary>
        internal static string TryParseArgs(string op, string tree, string check, string target, out Args args)
        {
            return TryParseArgs(op, tree, check, target, null, null, null, out args);
        }

        /// <summary>
        /// Pure parse with the jump's keys: op=jump needs exactly one of <c>to</c> (next or last),
        /// <c>row</c> (a non-empty key) and <c>ut</c> (a finite number); no other op reads them.
        /// </summary>
        internal static string TryParseArgs(string op, string tree, string check, string target,
            string to, string row, string ut, out Args args)
        {
            return TryParseArgs(op, tree, check, target, to, row, ut, null, out args);
        }

        /// <summary>
        /// Pure parse with the profile's key: op=profile reads only <c>show</c> (open, close or
        /// toggle; absent = toggle), op=jumpstop reads no key; no other op reads <c>show</c>.
        /// </summary>
        internal static string TryParseArgs(string op, string tree, string check, string target,
            string to, string row, string ut, string show, out Args args)
        {
            return TryParseArgs(op, tree, check, target, to, row, ut, show, null, out args);
        }

        /// <summary>
        /// Pure parse with the jump's reply timing: op=jump reads <c>await</c> (arrive, the default,
        /// or start); no other op reads it.
        /// </summary>
        internal static string TryParseArgs(string op, string tree, string check, string target,
            string to, string row, string ut, string show, string awaitArg, out Args args)
        {
            return TryParseArgs(op, tree, check, target, to, row, ut, show, awaitArg, null, out args);
        }

        /// <summary>
        /// Pure parse with the jump's line: op=jump reads <c>vessel</c> (a drawn Profile line's
        /// name, non-empty) only beside <c>to</c>; no other op reads it.
        /// </summary>
        internal static string TryParseArgs(string op, string tree, string check, string target,
            string to, string row, string ut, string show, string awaitArg, string vessel, out Args args)
        {
            args = default(Args);
            args.Ut = double.NaN;
            if (string.IsNullOrEmpty(op))
                return OpMissingReason;
            if (op != "jump" && (to != null || row != null || ut != null))
                return System.Array.IndexOf(OpValues, op) >= 0 ? ArgUnreadReason : OpInvalidReason;
            if (op != "profile" && show != null)
                return System.Array.IndexOf(OpValues, op) >= 0 ? ArgUnreadReason : OpInvalidReason;
            if (op != "jump" && (awaitArg != null || vessel != null))
                return System.Array.IndexOf(OpValues, op) >= 0 ? ArgUnreadReason : OpInvalidReason;
            switch (op)
            {
                case "jump":
                {
                    string jumpReason = TryParseJump(tree, check, target, to, row, ut, out args);
                    if (jumpReason != null)
                        return jumpReason;
                    if (vessel != null)
                    {
                        if (args.To == null)
                            return ArgUnreadReason;
                        if (vessel.Trim().Length == 0)
                            return VesselNotFoundReason;
                        args.Vessel = vessel;
                    }
                    if (awaitArg == null || awaitArg == "arrive")
                        return null;
                    if (awaitArg != "start")
                        return AwaitInvalidReason;
                    args.AwaitStart = true;
                    return null;
                }
                case "profile": return TryParseProfile(tree, check, target, show, out args);
                case "jumpstop":
                    args.Op = RewatchOp.JumpStop;
                    return tree != null || check != null || target != null ? ArgUnreadReason : null;
                case "start": args.Op = RewatchOp.Start; break;
                case "stop": args.Op = RewatchOp.Stop; break;
                case "status": args.Op = RewatchOp.Status; break;
                case "abandon": args.Op = RewatchOp.Abandon; break;
                case "probe": return TryParseProbe(tree, check, target, out args);
                default: return OpInvalidReason;
            }
            string reason = null;
            if (args.Op == RewatchOp.Start)
            {
                if (string.IsNullOrEmpty(tree) || tree.Trim().Length == 0 || tree == "name:")
                    reason = TreeMissingReason;
                else
                    args.Tree = tree;
            }
            else if (tree != null)
            {
                reason = ArgUnreadReason;
            }
            if (reason == null && (check != null || target != null))
                reason = ArgUnreadReason;
            return reason;
        }

        /// <summary>
        /// Pure parse of <c>hold</c>, after the other keys passed: only op=start reads it, from its
        /// closed set; absent = <see cref="HeldLoadMode.None"/>.
        /// </summary>
        internal static string TryParseHold(RewatchOp op, string hold, out HeldLoadMode mode)
        {
            mode = HeldLoadMode.None;
            if (hold == null)
                return null;
            if (op != RewatchOp.Start)
                return ArgUnreadReason;
            switch (hold)
            {
                case "repeat": mode = HeldLoadMode.Repeat; return null;
                case "drop": mode = HeldLoadMode.Drop; return null;
                case "late": mode = HeldLoadMode.Late; return null;
                case "return": mode = HeldLoadMode.Return; return null;
                default: return HoldInvalidReason;
            }
        }

        private static string TryParseProfile(string tree, string check, string target, string show,
            out Args args)
        {
            args = default(Args);
            args.Op = RewatchOp.Profile;
            args.Ut = double.NaN;
            if (tree != null || check != null || target != null)
                return ArgUnreadReason;
            switch (show)
            {
                case null:
                case "toggle": args.Show = RewatchProfileShow.Toggle; return null;
                case "open": args.Show = RewatchProfileShow.Open; return null;
                case "close": args.Show = RewatchProfileShow.Close; return null;
                default: return ShowInvalidReason;
            }
        }

        /// <summary>
        /// Pure: op=profile's state gate, the F key's own predicate
        /// (<see cref="RewatchJumpDrive.FKeyTogglesProfile"/>) with no text field focused, since the
        /// seam types nothing. Null when the key would act, else the refusal.
        /// </summary>
        internal static string ProfileRefusal(RewatchState state)
        {
            if (RewatchJumpDrive.FKeyTogglesProfile(state, false))
                return null;
            return state == RewatchState.Idle ? NotActiveReason : NotWatchingReason;
        }

        /// <summary>
        /// Pure: whether op=profile presses the F key's toggle: always for toggle, for open only
        /// while the window is not open on the rewatched mission, for close only while it is.
        /// </summary>
        internal static bool ProfileShowNeedsToggle(RewatchProfileShow show, bool openNow)
        {
            switch (show)
            {
                case RewatchProfileShow.Open: return !openNow;
                case RewatchProfileShow.Close: return openNow;
                default: return true;
            }
        }

        /// <summary>The profile's OK payload (the mission's name raw; the wire percent-encodes it).</summary>
        internal static List<KeyValuePair<string, string>> BuildProfilePayload(bool open, bool toggled,
            string treeId, string missionName)
        {
            return new List<KeyValuePair<string, string>>
            {
                new KeyValuePair<string, string>("open", open ? "true" : "false"),
                new KeyValuePair<string, string>("toggled", toggled ? "true" : "false"),
                new KeyValuePair<string, string>("tree", treeId ?? string.Empty),
                new KeyValuePair<string, string>("mission", missionName ?? string.Empty),
            };
        }

        /// <summary>
        /// op=jumpstop's press: the running row's `x` (<see cref="RewatchJumpRows.PressStop"/>)
        /// only when the Profile window would draw that `x`: Watching, a jump running or queued,
        /// and the jump names a row (<see cref="RewatchJumpRows.DecideRowState"/>'s Target case;
        /// a seam-only <c>ut=</c> jump has no row, so no `x`). Null when pressed, else
        /// <see cref="NoRunningJumpReason"/>.
        /// </summary>
        internal static string TryPressJumpStop(RewatchJumpFacts facts)
        {
            if (!facts.InVisit || !facts.Watching || !facts.Running || string.IsNullOrEmpty(facts.TargetRowKey))
                return NoRunningJumpReason;
            RewatchJumpRows.PressStop();
            return null;
        }

        /// <summary>
        /// Pure: the pending jumpstop's poll. Wait until the session consumed the stop (no cancel,
        /// press or jump left); then OK once the warp is at 1x and the jump reads Cancelled, or,
        /// when the press was still queued (<paramref name="wasRunning"/> false), once nothing
        /// started; failed when the visit ended or another outcome stands.
        /// </summary>
        internal static RewatchCompletion DecideJumpStopCompletion(bool settled, bool wasRunning,
            RewatchJumpOutcome outcome, int rateIndex, bool inVisit)
        {
            if (!inVisit)
                return RewatchCompletion.CompleteFailed;
            if (!settled)
                return RewatchCompletion.KeepWaiting;
            if (wasRunning && outcome != RewatchJumpOutcome.Cancelled)
                return RewatchCompletion.CompleteFailed;
            return rateIndex == 0 ? RewatchCompletion.CompleteOk : RewatchCompletion.KeepWaiting;
        }

        /// <summary>The jumpstop's OK payload.</summary>
        internal static List<KeyValuePair<string, string>> BuildJumpStopPayload(string reason, int rateIndex,
            double ut, bool started)
        {
            var ic = CultureInfo.InvariantCulture;
            return new List<KeyValuePair<string, string>>
            {
                new KeyValuePair<string, string>("reason", reason ?? string.Empty),
                new KeyValuePair<string, string>("rateIndex", rateIndex.ToString(ic)),
                new KeyValuePair<string, string>("ut", ut.ToString("R", ic)),
                new KeyValuePair<string, string>("started", started ? "true" : "false"),
            };
        }

        private static string TryParseJump(string tree, string check, string target, string to, string row,
            string ut, out Args args)
        {
            args = default(Args);
            args.Op = RewatchOp.Jump;
            args.Ut = double.NaN;
            if (tree != null || check != null || target != null)
                return ArgUnreadReason;
            int named = (to != null ? 1 : 0) + (row != null ? 1 : 0) + (ut != null ? 1 : 0);
            if (named == 0)
                return JumpTargetMissingReason;
            if (named > 1)
                return JumpTargetAmbiguousReason;
            if (to != null)
            {
                if (System.Array.IndexOf(ToValues, to) < 0)
                    return ToInvalidReason;
                args.To = to;
                return null;
            }
            if (row != null)
            {
                if (row.Trim().Length == 0)
                    return RowNotFoundReason;
                args.Row = row;
                return null;
            }
            double v;
            if (!double.TryParse(ut, NumberStyles.Float, CultureInfo.InvariantCulture, out v)
                || double.IsNaN(v) || double.IsInfinity(v))
                return UtInvalidReason;
            args.Ut = v;
            return null;
        }

        /// <summary>
        /// Pure: the seam's pick of the jump's row from the built Profile rows (to=next, to=last,
        /// row=), or a plain-UT request (ut=, no lead). Returns the refusal, or null with the request.
        /// </summary>
        internal static string ResolveJump(Args args, IList<MissionProfileRow> rows, double nowUT,
            out RewatchJumpRequest request)
        {
            return ResolveJump(args, rows, nowUT, null, out request);
        }

        /// <summary>
        /// <see cref="ResolveJump(Args, IList{MissionProfileRow}, double, out RewatchJumpRequest)"/>
        /// with the watched vessel's line: to=next and to=last pick on that line only (a debris
        /// line's later moments are no moment of the vessel the watch follows).
        /// </summary>
        internal static string ResolveJump(Args args, IList<MissionProfileRow> rows, double nowUT, string lineId,
            out RewatchJumpRequest request)
        {
            request = default(RewatchJumpRequest);
            if (args.Op != RewatchOp.Jump)
                return OpInvalidReason;
            if (!double.IsNaN(args.Ut))
            {
                request = new RewatchJumpRequest
                {
                    RowKey = null,
                    Label = "UT " + args.Ut.ToString("F1", CultureInfo.InvariantCulture),
                    RowUT = args.Ut,
                    TargetUT = args.Ut,
                    LeadSeconds = 0.0,
                    Source = "seam",
                };
                return null;
            }
            if (rows == null)
                return NoProfileReason;
            MissionProfileRow row;
            if (args.To == "next")
                row = RewatchJumpRows.FindNextMoment(rows, nowUT, lineId);
            else if (args.To == "last")
                row = RewatchJumpRows.FindLastMoment(rows, nowUT, lineId);
            else
            {
                row = RewatchJumpRows.FindByKey(rows, args.Row);
                if (row == null || !RewatchJumpRows.IsMoment(row))
                    return RowNotFoundReason;
            }
            if (row == null)
                return NoLaterRowReason;
            request = RewatchJumpRows.BuildRequest(rows, row, "seam");
            return null;
        }

        /// <summary>
        /// Pure: the line a <c>vessel=</c> jump picks on: the one drawn Profile line (nested
        /// lines included) whose name is <paramref name="vessel"/>, ordinal. Null with
        /// <see cref="VesselNotFoundReason"/> or <see cref="VesselAmbiguousReason"/> otherwise.
        /// </summary>
        internal static string ResolveVesselLineId(MissionProfile profile, string vessel, out string reason)
        {
            reason = null;
            string found = null;
            int matches = 0;
            if (profile != null && !string.IsNullOrEmpty(vessel))
                for (int i = 0; i < profile.Lines.Count; i++)
                    CountNamedLines(profile.Lines[i], vessel, ref found, ref matches, 0);
            if (matches == 1)
                return found;
            reason = matches == 0 ? VesselNotFoundReason : VesselAmbiguousReason;
            return null;
        }

        private static void CountNamedLines(MissionProfileLine line, string vessel, ref string found, ref int matches,
            int depth)
        {
            if (line == null || depth > 64)
                return;
            if (line.IsDrawn && string.Equals(line.Name, vessel, System.StringComparison.Ordinal))
            {
                found = line.LineId;
                matches++;
            }
            for (int i = 0; i < line.Children.Count; i++)
                CountNamedLines(line.Children[i], vessel, ref found, ref matches, depth + 1);
        }

        /// <summary>
        /// Pure: the pending jump's poll. Until the session started a jump after the request (its
        /// count moved), wait while the request is still queued in the visit, at most
        /// <see cref="JumpStartWaitSeconds"/>, else fail; once started, OK on Arrived, failed on
        /// Cancelled or when the visit ended under it.
        /// </summary>
        internal static RewatchCompletion DecideJumpCompletion(bool started, RewatchJumpOutcome outcome,
            bool pending, bool inVisit, double elapsedSeconds)
        {
            if (!started)
                return pending && inVisit && elapsedSeconds <= JumpStartWaitSeconds
                    ? RewatchCompletion.KeepWaiting : RewatchCompletion.CompleteFailed;
            switch (outcome)
            {
                case RewatchJumpOutcome.Arrived: return RewatchCompletion.CompleteOk;
                case RewatchJumpOutcome.Cancelled: return RewatchCompletion.CompleteFailed;
                default: return inVisit ? RewatchCompletion.KeepWaiting : RewatchCompletion.CompleteFailed;
            }
        }

        /// <summary>
        /// Pure: the pending <c>await=start</c> jump's poll. Before the session started it, the
        /// arrival poll's own wait (<see cref="DecideJumpCompletion"/>); once started, OK when it
        /// runs above 1x (<paramref name="rateIndex"/> past 0) or already arrived, failed on
        /// Cancelled or when the visit ended under it.
        /// </summary>
        internal static RewatchCompletion DecideJumpStartCompletion(bool started, RewatchJumpOutcome outcome,
            bool pending, bool inVisit, double elapsedSeconds, int rateIndex)
        {
            if (!started)
                return DecideJumpCompletion(false, outcome, pending, inVisit, elapsedSeconds);
            switch (outcome)
            {
                case RewatchJumpOutcome.Arrived: return RewatchCompletion.CompleteOk;
                case RewatchJumpOutcome.Cancelled: return RewatchCompletion.CompleteFailed;
                case RewatchJumpOutcome.Running:
                    if (!inVisit)
                        return RewatchCompletion.CompleteFailed;
                    return rateIndex > 0 ? RewatchCompletion.CompleteOk : RewatchCompletion.KeepWaiting;
                default: return inVisit ? RewatchCompletion.KeepWaiting : RewatchCompletion.CompleteFailed;
            }
        }

        /// <summary>The <c>await=start</c> jump's OK payload: where it runs now, not where it arrived.</summary>
        internal static List<KeyValuePair<string, string>> BuildJumpStartPayload(string rowKey, double targetUT,
            double fromUT, double nowUT, double rate, int seams, RewatchJumpOutcome outcome)
        {
            var ic = CultureInfo.InvariantCulture;
            return new List<KeyValuePair<string, string>>
            {
                new KeyValuePair<string, string>("row", string.IsNullOrEmpty(rowKey) ? "ut" : rowKey.Replace(' ', '_')),
                new KeyValuePair<string, string>("targetUT", targetUT.ToString("R", ic)),
                new KeyValuePair<string, string>("fromUT", fromUT.ToString("R", ic)),
                new KeyValuePair<string, string>("ut", nowUT.ToString("R", ic)),
                new KeyValuePair<string, string>("rate", rate.ToString("R", ic)),
                new KeyValuePair<string, string>("seams", seams.ToString(ic)),
                new KeyValuePair<string, string>("started", "true"),
                new KeyValuePair<string, string>("outcome", outcome.ToString()),
            };
        }

        /// <summary>The jump's OK payload.</summary>
        internal static List<KeyValuePair<string, string>> BuildJumpPayload(string rowKey, double targetUT,
            double fromUT, double arrivedUT, double errorSeconds, double maxRate, int seams, string watched)
        {
            var ic = CultureInfo.InvariantCulture;
            return new List<KeyValuePair<string, string>>
            {
                new KeyValuePair<string, string>("row", string.IsNullOrEmpty(rowKey) ? "ut" : rowKey.Replace(' ', '_')),
                new KeyValuePair<string, string>("targetUT", targetUT.ToString("R", ic)),
                new KeyValuePair<string, string>("fromUT", fromUT.ToString("R", ic)),
                new KeyValuePair<string, string>("ut", arrivedUT.ToString("R", ic)),
                new KeyValuePair<string, string>("errS", errorSeconds.ToString("0.###", ic)),
                new KeyValuePair<string, string>("maxRate", maxRate.ToString("R", ic)),
                new KeyValuePair<string, string>("seams", seams.ToString(ic)),
                new KeyValuePair<string, string>("watched", watched ?? string.Empty),
            };
        }

        /// <summary>
        /// Pure: the ghost menu probe's entry list token (labels in menu order, spaces as
        /// underscores, comma-separated) and whether Set As Target is among them.
        /// </summary>
        internal static void AddGhostMenuPayload(List<KeyValuePair<string, string>> payload, int recordingIndex,
            IList<string> labels, string setAsTargetLabel)
        {
            var parts = new List<string>();
            bool hasTarget = false;
            if (labels != null)
                for (int i = 0; i < labels.Count; i++)
                {
                    string label = labels[i] ?? string.Empty;
                    if (string.Equals(label, setAsTargetLabel, System.StringComparison.Ordinal))
                        hasTarget = true;
                    parts.Add(label.Replace(' ', '_'));
                }
            payload.Add(new KeyValuePair<string, string>("rec", recordingIndex.ToString(CultureInfo.InvariantCulture)));
            payload.Add(new KeyValuePair<string, string>("entries", string.Join(",", parts.ToArray())));
            payload.Add(new KeyValuePair<string, string>("setAsTarget", hasTarget ? "shown" : "hidden"));
        }

        /// <summary>
        /// Pure: the part menu probe's payload. <c>listedBefore</c> / <c>listedAfter</c> are
        /// stock's <c>ItemListContains(part, false)</c> around the press; <c>blocked</c> is true when
        /// no menu for the part was listed before or after it; <c>lock</c> is what the lock read.
        /// </summary>
        internal static void AddPartMenuPayload(List<KeyValuePair<string, string>> payload, uint vesselPid,
            uint partPid, string partName, bool lockOn, bool listedBefore, bool listedAfter)
        {
            var ic = CultureInfo.InvariantCulture;
            payload.Add(new KeyValuePair<string, string>("vesselPid", vesselPid.ToString(ic)));
            payload.Add(new KeyValuePair<string, string>("partPid", partPid.ToString(ic)));
            payload.Add(new KeyValuePair<string, string>("part",
                string.IsNullOrEmpty(partName) ? "(unknown)" : partName.Replace(' ', '_')));
            payload.Add(new KeyValuePair<string, string>("lock", lockOn ? "on" : "off"));
            payload.Add(new KeyValuePair<string, string>("listedBefore", listedBefore ? "true" : "false"));
            payload.Add(new KeyValuePair<string, string>("listedAfter", listedAfter ? "true" : "false"));
            payload.Add(new KeyValuePair<string, string>("blocked", !listedBefore && !listedAfter ? "true" : "false"));
        }

        /// <summary>
        /// Pure: the mod-notice probe's payload. <c>hidden</c> is true when stock handed back no
        /// message for the posted text.
        /// </summary>
        internal static void AddModNoticePayload(List<KeyValuePair<string, string>> payload, string text,
            bool rewatchRunning, bool shown)
        {
            payload.Add(new KeyValuePair<string, string>("text", (text ?? "").Replace(' ', '_')));
            payload.Add(new KeyValuePair<string, string>("rewatch", rewatchRunning ? "true" : "false"));
            payload.Add(new KeyValuePair<string, string>("hidden", shown ? "false" : "true"));
        }

        /// <summary>The science-notice probe found no science lab prefab or no stock message UI.</summary>
        internal const string NoStockNoticeSourceReason = "no-stock-notice-source";
        /// <summary>The science-notice probe's own text, in the message and in the mail title.</summary>
        internal const string ScienceNoticeProbeText = "PARSEK-SCIENCE-NOTICE-PROBE";

        /// <summary>Pure: the science-notice probe's payload: each half hidden when nothing of it showed.</summary>
        internal static void AddScienceNoticePayload(List<KeyValuePair<string, string>> payload,
            bool inVisitFlight, bool screenShown, bool mailShown)
        {
            payload.Add(new KeyValuePair<string, string>("rewatch", inVisitFlight ? "true" : "false"));
            payload.Add(new KeyValuePair<string, string>("screenHidden", screenShown ? "false" : "true"));
            payload.Add(new KeyValuePair<string, string>("mailHidden", mailShown ? "false" : "true"));
        }

        private static string TryParseProbe(string tree, string check, string target, out Args args)
        {
            args = default(Args);
            args.Op = RewatchOp.Probe;
            if (tree != null)
                return ArgUnreadReason;
            if (string.IsNullOrEmpty(check))
                return CheckMissingReason;
            switch (check)
            {
                case "cycle": args.Check = RewatchProbeCheck.Cycle; break;
                case "mapfocus": args.Check = RewatchProbeCheck.MapFocus; break;
                case "mapmenu": args.Check = RewatchProbeCheck.MapMenu; break;
                case "maptab": args.Check = RewatchProbeCheck.MapTab; break;
                case "ghostmenu": args.Check = RewatchProbeCheck.GhostMenu; break;
                case "nextkey": args.Check = RewatchProbeCheck.NextKey; break;
                case "prevkey": args.Check = RewatchProbeCheck.PrevKey; break;
                case "pauseexit": args.Check = RewatchProbeCheck.PauseExit; break;
                case "leavecancel": args.Check = RewatchProbeCheck.LeaveCancel; break;
                case "leaveconfirm": args.Check = RewatchProbeCheck.LeaveConfirm; break;
                case "part-menu-blocked": args.Check = RewatchProbeCheck.PartMenuBlocked; break;
                case "vkey": args.Check = RewatchProbeCheck.VKey; break;
                case "look": args.Check = RewatchProbeCheck.Look; break;
                case "cameratools": args.Check = RewatchProbeCheck.CameraTools; break;
                case "mod-notice": args.Check = RewatchProbeCheck.ModNotice; break;
                case "science-notice": args.Check = RewatchProbeCheck.ScienceNotice; break;
                case "switch": args.Check = RewatchProbeCheck.Switch; break;
                case "exitwatch": args.Check = RewatchProbeCheck.ExitWatch; break;
                case "gates": args.Check = RewatchProbeCheck.Gates; break;
                default: return CheckInvalidReason;
            }
            if (CheckNeedsTarget(args.Check))
            {
                if (string.IsNullOrEmpty(target) || target.Trim().Length == 0)
                    return TargetMissingReason;
                args.Target = target;
                return null;
            }
            return target != null ? ArgUnreadReason : null;
        }

        /// <summary>
        /// Pure: the pending start's poll. OK once the session is Watching with the far watch's
        /// drone adopted; failed once the session fell back to Idle; otherwise wait.
        /// </summary>
        internal static RewatchCompletion DecideStartCompletion(RewatchState state, bool adopted)
        {
            if (state == RewatchState.Watching && adopted)
                return RewatchCompletion.CompleteOk;
            if (state == RewatchState.Idle)
                return RewatchCompletion.CompleteFailed;
            return RewatchCompletion.KeepWaiting;
        }

        /// <summary>
        /// Pure: the pending stop's poll. OK once the session is Idle after a return, the scene
        /// is the Space Center and it ran its settle frames.
        /// </summary>
        internal static RewatchCompletion DecideStopCompletion(RewatchState state, bool hasReturn,
            bool sceneIsSpaceCenter, int framesInScene)
        {
            if (state != RewatchState.Idle)
                return RewatchCompletion.KeepWaiting;
            if (!hasReturn)
                return RewatchCompletion.CompleteFailed;
            if (!sceneIsSpaceCenter || framesInScene < SettleFramesAfterReturn)
                return RewatchCompletion.KeepWaiting;
            return RewatchCompletion.CompleteOk;
        }

        /// <summary>The start's OK payload.</summary>
        internal static List<KeyValuePair<string, string>> BuildStartPayload(RewatchState state, string treeId,
            string recordingId)
        {
            return new List<KeyValuePair<string, string>>
            {
                new KeyValuePair<string, string>("state", state.ToString()),
                new KeyValuePair<string, string>("mission", treeId ?? string.Empty),
                new KeyValuePair<string, string>("member", recordingId ?? string.Empty),
            };
        }

        /// <summary>The stop's OK payload.</summary>
        internal static List<KeyValuePair<string, string>> BuildStopPayload(RewatchState state, string scene,
            int restored, int deleted, bool verified)
        {
            var ic = CultureInfo.InvariantCulture;
            return new List<KeyValuePair<string, string>>
            {
                new KeyValuePair<string, string>("state", state.ToString()),
                new KeyValuePair<string, string>("scene", scene ?? string.Empty),
                new KeyValuePair<string, string>("restored", restored.ToString(ic)),
                new KeyValuePair<string, string>("deleted", deleted.ToString(ic)),
                new KeyValuePair<string, string>("verified", verified ? "true" : "false"),
            };
        }

        /// <summary>The status payload.</summary>
        internal static List<KeyValuePair<string, string>> BuildStatusPayload(RewatchState state, string treeId,
            string recordingId, bool adopted, double countdownUT)
        {
            return BuildStatusPayload(state, treeId, recordingId, adopted, countdownUT, 0u);
        }

        /// <summary>
        /// The status payload with <c>otherVesselPid</c>: a real vessel of the rewound world in
        /// the visit's flight (not the drone, not a ghost), 0 when there is none; the probes'
        /// switch and map-menu target.
        /// </summary>
        internal static List<KeyValuePair<string, string>> BuildStatusPayload(RewatchState state, string treeId,
            string recordingId, bool adopted, double countdownUT, uint otherVesselPid)
        {
            var ic = CultureInfo.InvariantCulture;
            return new List<KeyValuePair<string, string>>
            {
                new KeyValuePair<string, string>("state", state.ToString()),
                new KeyValuePair<string, string>("mission", treeId ?? string.Empty),
                new KeyValuePair<string, string>("member", recordingId ?? string.Empty),
                new KeyValuePair<string, string>("adopted", adopted ? "true" : "false"),
                new KeyValuePair<string, string>("startUT",
                    double.IsNaN(countdownUT) ? string.Empty : countdownUT.ToString("R", ic)),
                new KeyValuePair<string, string>("otherVesselPid", otherVesselPid.ToString(ic)),
            };
        }

        internal static string FormatPayload(List<KeyValuePair<string, string>> payload)
        {
            var parts = new List<string>();
            if (payload != null)
                for (int i = 0; i < payload.Count; i++)
                    parts.Add(payload[i].Key + "=" + payload[i].Value);
            return string.Join(" ", parts.ToArray());
        }
    }
}
