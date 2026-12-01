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
    /// refuses, <c>rewatch-aborted</c> when the session fell back to Idle first.
    /// <c>Rewatch op=stop</c> (the visit's flight): leaves (reason Seam), TWO-PHASE, answers
    /// <c>OK state=Idle scene=SPACECENTER restored=&lt;n&gt; deleted=&lt;m&gt; verified=&lt;bool&gt;</c>
    /// once the cold return's Space Center is up. <c>Rewatch op=status</c> answers at once.
    /// <c>Rewatch op=abandon</c> (test-only) answers OK, then quits the game without leaving.
    /// </summary>
    internal static class TestCommandRewatch
    {
        internal const string Verb = "Rewatch";
        internal const string OpKey = "op";
        internal const string TreeKey = "tree";
        internal const string CheckKey = "check";
        internal const string TargetKey = "target";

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

        internal static readonly string[] OpValues = { "start", "stop", "status", "abandon", "probe" };
        internal static readonly string[] ArgKeys = { OpKey, TreeKey, CheckKey, TargetKey };
        internal static readonly string[] CheckValues = { "cycle", "mapfocus", "mapmenu", "switch", "exitwatch", "gates" };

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
        }

        /// <summary>The checks that name a target (a body name, or a vessel's persistent id).</summary>
        internal static bool CheckNeedsTarget(RewatchProbeCheck check)
        {
            return check == RewatchProbeCheck.MapFocus || check == RewatchProbeCheck.MapMenu
                || check == RewatchProbeCheck.Switch;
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
            args = default(Args);
            if (string.IsNullOrEmpty(op))
                return OpMissingReason;
            switch (op)
            {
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
