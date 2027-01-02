using System;
using System.Collections.Generic;
using System.Globalization;

namespace Parsek.TestCommands
{
    /// <summary>The three FarWatch ops.</summary>
    internal enum FarWatchOp
    {
        Start,
        Stop,
        Status,
        /// <summary>The W key during a watch: watch mode's own cycle to the next watchable ghost.</summary>
        Cycle,
        /// <summary>Setup: a maneuver node on the active ship <c>dt</c> seconds ahead (8.5).</summary>
        Node,
        /// <summary>Setup: a stock Alarm Clock alarm for the active ship <c>dt</c> seconds ahead (8.5).</summary>
        Alarm,
        /// <summary>Stock's autosave loop run once while the drone exists (9.2, 13 #23).</summary>
        Autosave,
        /// <summary>The flight map ghost marker menu opened by a left click on a ghost's marker.</summary>
        MarkerMenu,
        /// <summary>The open ghost marker menu's Watch entry pressed.</summary>
        MarkerWatch,
        /// <summary>
        /// The ghost icon menu (Focus / Set As Target / Watch) opened by a left click on the stock
        /// map icon of a ghost's map vessel, through the click's own Harmony prefix.
        /// </summary>
        IconMenu,
        /// <summary>The open ghost icon menu's Watch entry pressed.</summary>
        IconWatch,
        /// <summary>
        /// The player ship destroyed while a far watch runs (design 7.6, the ship-lost screen):
        /// a real <c>Vessel.Die</c> on the packed ship, so the watch's own loss path runs.
        /// </summary>
        LoseShip,
        /// <summary>
        /// The fence proof's contract (FW-28): an Active Satellite contract whose one goal is the
        /// orbit the drone is on, accepted through stock while a far watch follows.
        /// </summary>
        OrbitContract,
        /// <summary>
        /// Stock's pause menu (design-far-watch.md 9.3): opened through <c>PauseMenu.Display()</c>,
        /// one button read (its interactable condition), and pressed through its own
        /// <c>onOptionSelected</c> when asked.
        /// </summary>
        PauseMenu,
        /// <summary>
        /// The player ship removed while a far watch runs the way stock's KSC debris cleanup
        /// removes it (todo FAR-WATCH-SHIP-REMOVED-AS-KSC-DEBRIS): stock's own
        /// <c>Vessel.Clean</c> (<c>ProtoVessel.Clean</c>: onVesselRecovered, the proto vessel
        /// dropped, the vessel DestroyImmediate'd, no onVesselWillDestroy), so the watch's
        /// per-frame liveness check is what sees it.
        /// </summary>
        CleanShip,
        /// <summary>The V key's body on the watched ghost: Free / Horizon.</summary>
        VKey,
    }

    /// <summary>What a pending <c>op=markermenu</c> does on this poll.</summary>
    internal enum MarkerMenuCompletion
    {
        KeepWaiting,
        Opened,
        MapClosed,
        NotDrawn,
        NotOpened,
    }

    /// <summary>What a pending <c>op=orbitcontract</c> does on this poll.</summary>
    internal enum OrbitContractSettle
    {
        KeepWaiting,
        /// <summary>The drone's situation is the one stock derives where it is: build the contract.</summary>
        Settled,
        /// <summary>The budget ran out first: build the contract anyway, logged <c>settled=False</c>.</summary>
        TimedOut,
    }

    /// <summary>What a pending FarWatch step does on this poll.</summary>
    internal enum FarWatchCompletionDecision
    {
        KeepWaiting,
        CompleteOk,
        CompleteEnded,
    }

    /// <summary>
    /// The <c>FarWatch</c> seam verb (docs/dev/design-far-watch.md 17.4, H7), pure half.
    /// <c>FarWatch op=pausemenu button=&lt;revert|load|save|spacecenter|tracking|quit|mainmenu&gt;
    /// [press=true|false]</c> opens stock's pause menu (<c>PauseMenu.Display()</c>, so the far
    /// watch's draw postfix wraps the buttons), finds the button by its label key
    /// (<c>FarWatchPauseMenuButtons.LabelKeys</c>) and reads its
    /// <c>OptionInteractableCondition</c>. Without press it closes the menu again and answers OK
    /// <c>button= labelIndex= interactable= farWatch= pressed=false</c> at once. With
    /// <c>press=true</c> it runs the button's <c>onOptionSelected</c> (the real click body;
    /// REJECTED <c>pausemenu-button-disabled</c> on a greyed button, as a click cannot land);
    /// Space Center, Tracking Station and Main Menu answer once that scene settled
    /// (<see cref="PauseMenuSceneSettleFrames"/> frames; ERROR <c>pausemenu-timeout</c> past the
    /// budget), the other buttons at once. It reads no other key (<c>pausemenu-arg-unread</c>),
    /// and no other op reads button or press.
    /// Grammar:
    /// <c>FarWatch op=start (index=&lt;n&gt; | tree=&lt;id|handle&gt;) [mode=follow|hold] [via=seam|map]</c>,
    /// <c>FarWatch op=stop</c>, <c>FarWatch op=status</c>, <c>FarWatch op=cycle</c>,
    /// <c>FarWatch op=node|alarm dt=&lt;s&gt;</c>, <c>FarWatch op=autosave</c>. Start also takes
    /// <c>rec=&lt;recordingId&gt;</c> (exactly one of index / tree / rec) and
    /// <c>via=recordings|timeline|missions</c>, which reads that window's W / Watch button the
    /// way its row draws it and runs the button's click body (recordings and timeline take an
    /// index or rec, missions a tree). Cycle runs the W key's body during a watch (13 #16);
    /// node and alarm are setup steps (no watch may run) that put a maneuver node, or a stock
    /// alarm, on the active ship <c>dt</c> seconds ahead, so a start reads the return point of
    /// 8.5; autosave (a watch must run) restarts stock's own autosave loop with a short
    /// interval until persistent.sfs is written, then stops it again as the watch keeps it
    /// (9.2, 13 #23). <c>op=markermenu (index | tree | rec)</c> opens the flight map ghost marker
    /// menu (todo MAP-MARKER-GHOST-MENU) by one left click on the ghost's marker the next time the
    /// map draws it, through the marker's own click handler (the menu's open decision and open
    /// path; only the pointer hit test is left out); map view must be open, and it answers once
    /// the menu stands for that ghost (<c>marker-not-drawn</c> when the marker never draws within
    /// <see cref="MarkerMenuBudgetSeconds"/>). <c>op=markerwatch</c> presses the open menu's Watch
    /// entry through the live button's own callback, refused when the entry is greyed
    /// (<c>marker-entry-refused:&lt;reason&gt;</c>); it answers at once, a near watch entered or
    /// a far start begun, so a far start is read with <c>op=status</c>.
    /// <c>op=iconmenu (index | tree | rec)</c> opens the ghost icon menu of a ghost that has a
    /// map vessel (the stock map icon's left click, <c>OrbitRendererBase.objectNode_OnClick</c>,
    /// invoked so its Harmony prefix <c>GhostIconClickPatch</c> runs; only the pointer hit test
    /// is left out); map view must be open and the ghost must have a map vessel
    /// (<c>icon-map-vessel-missing</c>), and it answers at once once the menu stands for that
    /// ghost (<c>icon-menu-not-opened</c> otherwise). <c>op=iconwatch</c> presses the open icon
    /// menu's Watch entry through the live button's own callback (<c>icon-menu-not-open</c>,
    /// <c>icon-entry-refused:&lt;reason&gt;</c>), at once. Both read the marker ops' args.
    /// A window button start (<c>via=recordings|timeline|missions</c>) is also taken while a far
    /// watch runs: it is the W press during the watch, and the far watch acts on it as it does on
    /// the player's click (<see cref="IsButtonPressDuringFarWatch"/>). <c>op=loseship</c> (a watch
    /// must run; it reads no other key) destroys the player ship through stock's
    /// <c>Vessel.Die</c>, so the far watch's own loss path runs (design 7.6: the abort, the
    /// drone left active, stock's flight-ended screen); it answers at once with the status.
    /// <c>op=cleanship</c> (the same rules) removes it through stock's <c>Vessel.Clean</c>, the
    /// KSC debris cleanup's own removal, which fires no onVesselWillDestroy, so the far watch's
    /// per-frame liveness check sees it the next frame (todo FAR-WATCH-SHIP-REMOVED-AS-KSC-DEBRIS).
    /// <c>op=vkey</c> (a ghost must be watched; it reads no other key) runs the V key's body and
    /// answers at once with <c>modeBefore=</c> and <c>modeAfter=</c>.
    /// FLIGHT, TWO-PHASE for start, stop, markermenu, autosave and orbitcontract
    /// stop (120 s): start answers OK once the watch reaches Following, stop once it is back
    /// to Idle, orbitcontract once stock has re-derived the drone's situation where it is
    /// (<see cref="DecideOrbitContractSettle"/>); status answers at once (with the return point and the warp limit). Follow moves
    /// the drone with the ghost at any body (step 4), starting the far watch directly on a
    /// ghost past the near-watch range or at another body; hold keeps it beside the ship and
    /// needs no ghost camera. <c>via=map</c> (follow only) presses the map ghost menu's Watch
    /// entry instead of calling the controller (<c>GhostMapWatchHelper.HandleWatchRequest</c>,
    /// the player's map path, design 12.2), and refuses when that entry is not a plain enabled
    /// Watch or does not start a far watch. Every start passes the ship-safety check (design 8.2): an unsafe ship refuses
    /// with <c>unsafe:&lt;reason&gt;</c>.
    ///
    /// While a far watch runs, the dispatcher refuses every verb that could change a vessel,
    /// the scene or a save other than a named residual save (WarpToUT, the player's own rails
    /// warp, AlarmJump, the stock alarm dialog's Jump the far watch routes, and the map view
    /// toggle EnterMapView / ExitMapView pass), with <c>far-watch-active</c>
    /// (<see cref="IsAllowedDuringFarWatch"/>).
    /// </summary>
    internal static class TestCommandFarWatch
    {
        internal const string Verb = "FarWatch";
        internal const string OpKey = "op";
        internal const string IndexKey = "index";
        internal const string TreeKey = "tree";
        internal const string ModeKey = "mode";
        internal const string ViaKey = "via";
        internal const string RecKey = "rec";
        internal const string DtKey = "dt";
        internal const string ButtonKey = "button";
        internal const string PressKey = "press";

        internal const double BudgetSeconds = 120.0;

        internal const string FarWatchActiveReason = "far-watch-active";
        internal const string OpMissingReason = "op-missing";
        internal const string OpInvalidReason = "op-invalid";
        internal const string TargetMissingReason = "target-missing";
        internal const string TargetAmbiguousReason = "target-ambiguous";
        internal const string IndexInvalidReason = "index-invalid";
        internal const string ModeInvalidReason = "mode-invalid";
        internal const string ViaInvalidReason = "via-invalid";
        internal const string ViaMapNeedsFollowReason = "via-map-needs-follow";
        internal const string MapVesselMissingReason = "map-vessel-missing";
        internal const string MapEntryRefusedReasonPrefix = "map-entry-refused:";
        internal const string MapEntryNotFarReason = "map-entry-not-far";
        internal const string NotRunningReason = "far-watch-not-running";
        internal const string AlreadyRunningReason = "far-watch-already-running";
        internal const string NoGhostReason = "no-far-watch-ghost";
        internal const string UnknownTreeReason = "unknown-tree";
        internal const string NoControllerReason = "no-far-watch-controller";
        internal const string EndedReasonPrefix = "far-watch-ended:";
        internal const string TimeoutReason = "far-watch-timeout";
        internal const string ViaButtonNeedsFollowReason = "via-button-needs-follow";
        internal const string ViaMissionsNeedsTreeReason = "via-missions-needs-tree";
        internal const string DtMissingReason = "dt-missing";
        internal const string DtInvalidReason = "dt-invalid";
        internal const string RecMissingReason = "rec-unknown";
        internal const string ButtonEntryRefusedReasonPrefix = "button-entry-refused:";
        internal const string ButtonEntryNotFarReason = "button-entry-not-far";
        internal const string NotWatchingReason = "not-watching";
        internal const string NoActiveVesselReason = "no-active-vessel";
        internal const string NoNodeSolverReason = "no-maneuver-solver";
        internal const string NodeAddFailedReason = "node-add-failed";
        internal const string NoAlarmClockReason = "no-alarm-clock";
        internal const string AlarmAddFailedReason = "alarm-add-failed";
        internal const string NoAutosaveReason = "no-autosave";
        internal const string AutosaveNotWrittenReason = "autosave-not-written";
        internal const string MapClosedReason = "map-closed";
        internal const string MarkerArgUnreadReason = "marker-arg-unread";
        internal const string LoseShipArgUnreadReason = "loseship-arg-unread";
        internal const string NoShipReason = "no-ship";
        internal const string NotFollowingReason = "far-watch-not-following";
        internal const string NoOrbitContractReason = "orbit-contract-failed";
        internal const string OrbitNotBoundReason = "orbit-not-bound";
        internal const string PauseMenuArgUnreadReason = "pausemenu-arg-unread";
        internal const string ButtonMissingReason = "button-missing";
        internal const string ButtonInvalidReason = "button-invalid";
        internal const string PressInvalidReason = "press-invalid";
        internal const string NoPauseMenuReason = "no-pause-menu";
        internal const string PauseMenuButtonMissingReason = "pausemenu-button-missing";
        internal const string PauseMenuButtonDisabledReason = "pausemenu-button-disabled";
        internal const string PauseMenuTimeoutReason = "pausemenu-timeout";

        /// <summary>Frames the destination scene of a pressed scene exit must have drawn before the press answers.</summary>
        internal const int PauseMenuSceneSettleFrames = 15;

        /// <summary>The goal's deviation window (stock's default for a satellite orbit, percent).</summary>
        internal const double OrbitContractDeviation = 10.0;
        /// <summary>
        /// How long <c>op=orbitcontract</c> waits for stock to re-derive the drone's situation at
        /// the drone's current place (real seconds); past it the contract is built anyway and the
        /// line reads <c>settled=False</c>.
        /// </summary>
        internal const double OrbitContractSettleBudgetSeconds = 5.0;
        internal const string MarkerNotDrawnReason = "marker-not-drawn";
        internal const string MarkerMenuNotOpenedReason = "marker-menu-not-opened";
        internal const string MarkerMenuNotOpenReason = "marker-menu-not-open";
        internal const string MarkerEntryMissingReason = "marker-entry-missing";
        internal const string MarkerEntryRefusedReasonPrefix = "marker-entry-refused:";
        internal const string NoMarkerHostReason = "no-map-markers";
        internal const string IconMapVesselMissingReason = "icon-map-vessel-missing";
        internal const string IconClickMissingReason = "icon-click-missing";
        internal const string IconMenuNotOpenedReason = "icon-menu-not-opened";
        internal const string IconMenuNotOpenReason = "icon-menu-not-open";
        internal const string IconEntryMissingReason = "icon-entry-missing";
        internal const string IconEntryRefusedReasonPrefix = "icon-entry-refused:";

        /// <summary>How long <c>op=markermenu</c> waits for the ghost's marker to draw (real seconds).</summary>
        internal const double MarkerMenuBudgetSeconds = 10.0;

        /// <summary>Upper bound on <c>dt</c> (a day of game time): a setup node or alarm is minutes ahead.</summary>
        internal const double MaxDtSeconds = 21600.0;
        /// <summary>The short autosave interval <c>op=autosave</c> runs stock's loop with.</summary>
        internal const float AutosaveIntervalSeconds = 5f;
        /// <summary>How long <c>op=autosave</c> waits for persistent.sfs (real seconds).</summary>
        internal const double AutosaveBudgetSeconds = 60.0;

        internal static readonly string[] ArgKeys = { "op", "index", "tree", "mode", "via", "rec", "dt", "button", "press" };
        internal static readonly string[] OpValues = { "start", "stop", "status", "cycle", "node", "alarm", "autosave", "markermenu", "markerwatch", "loseship", "orbitcontract", "pausemenu", "cleanship", "iconmenu", "iconwatch", "vkey" };
        /// <summary>The pause-menu buttons <c>op=pausemenu</c> names, in <c>FarWatchPauseMenuButtons.LabelKeys</c> order.</summary>
        internal static readonly string[] PauseMenuButtonValues = { "revert", "load", "save", "spacecenter", "tracking", "quit", "mainmenu" };
        internal static readonly string[] ModeValues = { "follow", "hold" };
        internal static readonly string[] ViaValues = { "seam", "map", "recordings", "timeline", "missions" };

        /// <summary>Save names a far watch never lets the seam write (9.2: quicksave and autosave off).</summary>
        internal static readonly string[] ForbiddenSaveNames = { "persistent", "quicksave" };

        internal struct Args
        {
            internal FarWatchOp Op;
            internal int Index;
            internal string Tree;
            internal bool Follow;
            /// <summary>Started through the map ghost menu's Watch entry (<c>via=map</c>).</summary>
            internal bool ViaMap;
            /// <summary>The window button the start presses (<c>via=recordings|timeline|missions</c>), or null.</summary>
            internal string ViaButton;
            /// <summary>The watched recording by id (<c>rec=</c>), or null.</summary>
            internal string Rec;
            /// <summary>Seconds ahead for <c>op=node</c> / <c>op=alarm</c>.</summary>
            internal double Dt;
            /// <summary>The pause-menu button <c>op=pausemenu</c> reads (one of <see cref="PauseMenuButtonValues"/>), or null.</summary>
            internal string Button;
            /// <summary><c>op=pausemenu press=true</c>: the button's click body runs.</summary>
            internal bool Press;
        }

        /// <summary>Parses the args with no <c>via</c>.</summary>
        internal static string TryParseArgs(string op, string index, string tree, string mode, out Args args)
        {
            return TryParseArgs(op, index, tree, mode, null, out args);
        }

        /// <summary>Parses the args with no <c>rec</c> or <c>dt</c>.</summary>
        internal static string TryParseArgs(string op, string index, string tree, string mode, string via, out Args args)
        {
            return TryParseArgs(op, index, tree, mode, via, null, null, out args);
        }

        /// <summary>Parses the args with no <c>button</c> or <c>press</c>.</summary>
        internal static string TryParseArgs(string op, string index, string tree, string mode, string via,
            string rec, string dt, out Args args)
        {
            return TryParseArgs(op, index, tree, mode, via, rec, dt, null, null, out args);
        }

        /// <summary>Parses the args; returns null and fills <paramref name="args"/>, or a refusal reason.</summary>
        internal static string TryParseArgs(string op, string index, string tree, string mode, string via,
            string rec, string dt, string button, string press, out Args args)
        {
            args = new Args { Index = -1, Follow = true, Dt = double.NaN };
            if (string.IsNullOrEmpty(op))
                return OpMissingReason;
            switch (op)
            {
                case "start": args.Op = FarWatchOp.Start; break;
                case "stop": args.Op = FarWatchOp.Stop; break;
                case "status": args.Op = FarWatchOp.Status; break;
                case "cycle": args.Op = FarWatchOp.Cycle; break;
                case "node": args.Op = FarWatchOp.Node; break;
                case "alarm": args.Op = FarWatchOp.Alarm; break;
                case "autosave": args.Op = FarWatchOp.Autosave; break;
                case "markermenu": args.Op = FarWatchOp.MarkerMenu; break;
                case "markerwatch": args.Op = FarWatchOp.MarkerWatch; break;
                case "loseship": args.Op = FarWatchOp.LoseShip; break;
                case "orbitcontract": args.Op = FarWatchOp.OrbitContract; break;
                case "pausemenu": args.Op = FarWatchOp.PauseMenu; break;
                case "cleanship": args.Op = FarWatchOp.CleanShip; break;
                case "iconmenu": args.Op = FarWatchOp.IconMenu; break;
                case "iconwatch": args.Op = FarWatchOp.IconWatch; break;
                case "vkey": args.Op = FarWatchOp.VKey; break;
                default: return OpInvalidReason;
            }
            if (args.Op == FarWatchOp.PauseMenu)
                return ParsePauseMenuArgs(index, tree, mode, via, rec, dt, button, press, ref args);
            // Only the pause-menu op reads a button or press.
            if (!string.IsNullOrEmpty(button) || !string.IsNullOrEmpty(press))
                return PauseMenuArgUnreadReason;
            if (args.Op == FarWatchOp.LoseShip || args.Op == FarWatchOp.OrbitContract
                || args.Op == FarWatchOp.VKey || args.Op == FarWatchOp.CleanShip)
            {
                // It acts on the running watch: nothing else to read.
                return string.IsNullOrEmpty(index) && string.IsNullOrEmpty(tree) && string.IsNullOrEmpty(mode)
                    && string.IsNullOrEmpty(via) && string.IsNullOrEmpty(rec) && string.IsNullOrEmpty(dt)
                    ? null
                    : LoseShipArgUnreadReason;
            }
            if (args.Op == FarWatchOp.MarkerMenu || args.Op == FarWatchOp.MarkerWatch
                || args.Op == FarWatchOp.IconMenu || args.Op == FarWatchOp.IconWatch)
            {
                // The menu is the player's click: no mode, via or dt applies, and the press
                // acts on the menu that stands, so it names no target.
                if (!string.IsNullOrEmpty(mode) || !string.IsNullOrEmpty(via) || !string.IsNullOrEmpty(dt))
                    return MarkerArgUnreadReason;
                if (args.Op == FarWatchOp.MarkerWatch || args.Op == FarWatchOp.IconWatch)
                {
                    return string.IsNullOrEmpty(index) && string.IsNullOrEmpty(tree) && string.IsNullOrEmpty(rec)
                        ? null
                        : MarkerArgUnreadReason;
                }
            }
            if (args.Op == FarWatchOp.Node || args.Op == FarWatchOp.Alarm)
            {
                if (string.IsNullOrEmpty(dt))
                    return DtMissingReason;
                double d;
                if (!double.TryParse(dt, NumberStyles.Float, CultureInfo.InvariantCulture, out d)
                    || double.IsNaN(d) || double.IsInfinity(d) || d <= 0.0 || d > MaxDtSeconds)
                    return DtInvalidReason;
                args.Dt = d;
                return null;
            }
            if (!string.IsNullOrEmpty(mode))
            {
                if (mode == "follow") args.Follow = true;
                else if (mode == "hold") args.Follow = false;
                else return ModeInvalidReason;
            }
            if (!string.IsNullOrEmpty(via))
            {
                if (via == "map") args.ViaMap = true;
                else if (via == "recordings" || via == "timeline" || via == "missions") args.ViaButton = via;
                else if (via != "seam") return ViaInvalidReason;
            }
            if (args.ViaMap && !args.Follow)
                return ViaMapNeedsFollowReason;
            if (args.ViaButton != null && !args.Follow)
                return ViaButtonNeedsFollowReason;
            if (args.Op != FarWatchOp.Start && args.Op != FarWatchOp.MarkerMenu && args.Op != FarWatchOp.IconMenu)
                return null;
            bool hasIndex = !string.IsNullOrEmpty(index);
            bool hasTree = !string.IsNullOrEmpty(tree);
            bool hasRec = !string.IsNullOrEmpty(rec);
            int targets = (hasIndex ? 1 : 0) + (hasTree ? 1 : 0) + (hasRec ? 1 : 0);
            if (targets > 1)
                return TargetAmbiguousReason;
            if (targets == 0)
                return TargetMissingReason;
            if (args.ViaButton == "missions" && !hasTree)
                return ViaMissionsNeedsTreeReason;
            if (hasRec)
            {
                args.Rec = rec;
                return null;
            }
            if (hasIndex)
            {
                int n;
                if (!int.TryParse(index, NumberStyles.None, CultureInfo.InvariantCulture, out n) || n < 0)
                    return IndexInvalidReason;
                args.Index = n;
            }
            else
            {
                args.Tree = tree;
            }
            return null;
        }

        private static string ParsePauseMenuArgs(string index, string tree, string mode, string via, string rec,
            string dt, string button, string press, ref Args args)
        {
            // The menu is the player's own: no target, mode, via or dt applies.
            if (!string.IsNullOrEmpty(index) || !string.IsNullOrEmpty(tree) || !string.IsNullOrEmpty(mode)
                || !string.IsNullOrEmpty(via) || !string.IsNullOrEmpty(rec) || !string.IsNullOrEmpty(dt))
                return PauseMenuArgUnreadReason;
            if (string.IsNullOrEmpty(button))
                return ButtonMissingReason;
            if (Array.IndexOf(PauseMenuButtonValues, button) < 0)
                return ButtonInvalidReason;
            args.Button = button;
            if (string.IsNullOrEmpty(press) || press == "false")
                args.Press = false;
            else if (press == "true")
                args.Press = true;
            else
                return PressInvalidReason;
            return null;
        }

        /// <summary>
        /// Pure: a label index of <c>FarWatchPauseMenuButtons.LabelKeys</c> is the named
        /// button's (Save carries two label keys, 2 and 3).
        /// </summary>
        internal static bool IsPauseMenuButtonLabelIndex(string button, int labelIndex)
        {
            switch (button)
            {
                case "revert": return labelIndex == 0;
                case "load": return labelIndex == 1;
                case "save": return labelIndex == 2 || labelIndex == 3;
                case "spacecenter": return labelIndex == 4;
                case "tracking": return labelIndex == 5;
                case "quit": return labelIndex == 6;
                case "mainmenu": return labelIndex == 7;
                default: return false;
            }
        }

        /// <summary>
        /// Pure: the scene a pressed button leaves the flight for (Space Center, Tracking
        /// Station, Main Menu); false for the buttons that open a stock dialog in the flight
        /// (Revert, Load, Quit) or do not leave it (Save).
        /// </summary>
        internal static bool TryGetPauseMenuDestination(string button, out TestCommandScene destination)
        {
            switch (button)
            {
                case "spacecenter": destination = TestCommandScene.SpaceCenter; return true;
                case "tracking": destination = TestCommandScene.TrackingStation; return true;
                case "mainmenu": destination = TestCommandScene.MainMenu; return true;
                default: destination = TestCommandScene.Other; return false;
            }
        }

        /// <summary>
        /// What a pending <c>op=pausemenu press=true</c> on a scene exit does on this poll: OK
        /// once the destination scene has drawn <see cref="PauseMenuSceneSettleFrames"/> frames,
        /// ERROR (<see cref="FarWatchCompletionDecision.CompleteEnded"/>) past the budget, else
        /// wait (the far watch hands back first, then stock's button saves and loads the scene).
        /// </summary>
        internal static FarWatchCompletionDecision DecidePauseMenuPressCompletion(TestCommandScene destination,
            TestCommandScene scene, int framesInDestination, double elapsed, double budget)
        {
            if (scene == destination && framesInDestination >= PauseMenuSceneSettleFrames)
                return FarWatchCompletionDecision.CompleteOk;
            if (double.IsNaN(elapsed) || elapsed >= budget)
                return FarWatchCompletionDecision.CompleteEnded;
            return FarWatchCompletionDecision.KeepWaiting;
        }

        /// <summary>The pause-menu payload: the button read, its interactable state and the far watch state at the read.</summary>
        internal static List<KeyValuePair<string, string>> BuildPauseMenuPayload(string button, int labelIndex,
            bool interactable, FarWatchState farWatchState, bool pressed)
        {
            return new List<KeyValuePair<string, string>>
            {
                new KeyValuePair<string, string>("button", string.IsNullOrEmpty(button) ? "none" : button),
                new KeyValuePair<string, string>("labelIndex", labelIndex.ToString(CultureInfo.InvariantCulture)),
                new KeyValuePair<string, string>("interactable", interactable ? "True" : "False"),
                new KeyValuePair<string, string>("farWatch", farWatchState.ToString()),
                new KeyValuePair<string, string>("pressed", pressed ? "True" : "False"),
            };
        }

        internal struct GhostCandidate
        {
            internal int Index;
            internal bool InScope;
            internal bool HasActiveGhost;
            internal bool IsDebris;
        }

        /// <summary>
        /// The lowest in-scope index with a live ghost, a piece of debris only where no ship has one
        /// (as the mission Watch button picks), or -1. Any body in either mode (step 4:
        /// a follow watch moves the drone to the ghost's body).
        /// </summary>
        internal static int ResolveTargetIndex(IList<GhostCandidate> candidates, bool follow)
        {
            if (candidates == null)
                return -1;
            int debris = -1;
            for (int i = 0; i < candidates.Count; i++)
            {
                GhostCandidate c = candidates[i];
                if (!c.InScope || !c.HasActiveGhost)
                    continue;
                if (!c.IsDebris)
                    return c.Index;
                if (debris < 0)
                    debris = c.Index;
            }
            return debris;
        }

        /// <summary>
        /// The map entry's refusal for a <c>via=map</c> start, or null when the press may go
        /// ahead: the entry must read the plain enabled "Watch" (step 4: never "Watch (Too
        /// Far)" / "Watch (Other SOI)") and the press must start a far watch.
        /// </summary>
        internal static string MapEntryRefusal(string label, bool enabled, string reason)
        {
            if (enabled && label == "Watch")
                return null;
            return MapEntryRefusedReasonPrefix + (string.IsNullOrEmpty(reason) ? (label ?? "(none)") : reason);
        }

        /// <summary>
        /// What a pending <c>op=markermenu</c> concludes: OK once the menu stands for the target
        /// ghost; ERROR when the map closed, when the armed click ran and opened no menu for it,
        /// or when the marker never drew within the budget; else wait.
        /// </summary>
        internal static MarkerMenuCompletion DecideMarkerMenuCompletion(bool mapOpen, bool clickArmed,
            bool menuOpenForTarget, double elapsed, double budget)
        {
            if (menuOpenForTarget)
                return MarkerMenuCompletion.Opened;
            if (!mapOpen)
                return MarkerMenuCompletion.MapClosed;
            if (!clickArmed)
                return MarkerMenuCompletion.NotOpened;
            if (elapsed >= budget)
                return MarkerMenuCompletion.NotDrawn;
            return MarkerMenuCompletion.KeepWaiting;
        }

        /// <summary>
        /// The marker menu Watch entry's refusal, or null when the press may go ahead: a greyed
        /// entry cannot be pressed (its reason, or its label when it shows none).
        /// </summary>
        internal static string MarkerEntryRefusal(bool enabled, string label, string reason)
        {
            if (enabled)
                return null;
            return MarkerEntryRefusedReasonPrefix + (string.IsNullOrEmpty(reason) ? (label ?? "(none)") : reason);
        }

        /// <summary>
        /// The icon menu Watch entry's refusal, or null when the press may go ahead: the marker
        /// menu's rule (a greyed entry cannot be pressed) under the icon menu's own prefix.
        /// </summary>
        internal static string IconEntryRefusal(bool enabled, string label, string reason)
        {
            if (enabled)
                return null;
            return IconEntryRefusedReasonPrefix + (string.IsNullOrEmpty(reason) ? (label ?? "(none)") : reason);
        }

        /// <summary>The marker menu's payload: which ghost it stands for and what its Watch entry reads.</summary>
        internal static List<KeyValuePair<string, string>> BuildMarkerMenuPayload(int index, string recordingId,
            string ghostName, string label, bool enabled, string reason)
        {
            return new List<KeyValuePair<string, string>>
            {
                new KeyValuePair<string, string>("index", index.ToString(CultureInfo.InvariantCulture)),
                new KeyValuePair<string, string>("recId", string.IsNullOrEmpty(recordingId) ? "none" : recordingId),
                new KeyValuePair<string, string>("ghost", string.IsNullOrEmpty(ghostName) ? "none" : ghostName),
                new KeyValuePair<string, string>("label", string.IsNullOrEmpty(label) ? "none" : label),
                new KeyValuePair<string, string>("enabled", enabled ? "true" : "false"),
                new KeyValuePair<string, string>("reason", string.IsNullOrEmpty(reason) ? "none" : reason),
            };
        }

        /// <summary>
        /// Pure H7 rule: while a far watch runs, only the FarWatch verb itself, the
        /// non-mutating verbs, a SaveGame to a residual name, AlarmJump, WarpToUT, the map view
        /// verbs (EnterMapView, ExitMapView, MapCamera) and EnterWatchMode's camera framing pass. WarpToUT is a
        /// real rails warp through <c>TimeWarp.SetRate</c>, the player's own warp, so stock's
        /// limit (read at the watched ghost, 8.4) and the return-point ceiling bound it.
        /// </summary>
        internal static bool IsAllowedDuringFarWatch(string verb, string saveName)
        {
            if (string.IsNullOrEmpty(verb))
                return false;
            if (verb == Verb)
                return true;
            // A Mission Rewatch flight is a far watch with no ship; its own verb leaves it.
            if (verb == TestCommandRewatch.Verb)
                return true;
            if (!TestCommandVerbs.IsStateMutatingVerb(verb))
                return true;
            if (verb == "SaveGame")
                return IsResidualSaveName(saveName);
            if (verb == "WarpToUT")
                return true;
            // The stock alarm dialog's Jump is a player's switch the far watch routes itself
            // (8.5, ruled): it hands back first, then today's switch rules run.
            if (verb == "AlarmJump")
                return true;
            // The map view toggle is a player's view change: no vessel, scene or save moves,
            // and the watch camera's map-view rules (design 7.7) need a lane to toggle it mid-watch.
            if (verb == "EnterMapView" || verb == "ExitMapView")
                return true;
            // Turning or zooming the map camera is the player's too, and a lane needs a known
            // distance to see that the watch leaves it alone. A Mission Rewatch still refuses a
            // focus off the mission (RewatchMapFocusPatch).
            if (verb == "MapCamera")
                return true;
            // There it only turns and zooms the camera on the ghost already watched; its executor
            // refuses any other ghost.
            if (verb == "EnterWatchMode")
                return true;
            return false;
        }

        /// <summary>
        /// What a Mission Rewatch's far watch lets through on top of
        /// <see cref="IsAllowedDuringFarWatch"/>: an in-game test batch, which takes no baseline and
        /// skips its cleanup there (<c>InGameTestRunner.IsolationModeDuringRewatch</c>), and whose
        /// save the visit's own return puts back. A plain far watch has neither, so it refuses.
        /// And <c>MenusKey</c>, a key the player can press there too (F2 clears the screen for a
        /// picture).
        /// </summary>
        internal static bool IsAllowedDuringRewatch(string verb)
        {
            return verb == "RunTests" || verb == TestCommandMenusKey.Verb;
        }

        /// <summary>
        /// The dispatch DEFER reason while a <c>FarWatch op=start</c> head waits for the ship's
        /// post-load physics hold (<c>Vessel.HoldPhysics</c>) to lift: the controller refuses a
        /// start inside it (<c>pending-physics-hold</c>, FarWatchTransitions.PhysicsHoldRefusal),
        /// and the hold lifts on its own at the unpack, so the verb waits for it, the way
        /// WarpToUT waits on <c>warp-physics-hold</c>.
        /// </summary>
        internal const string PhysicsHoldDeferReason = "far-watch-physics-hold";

        /// <summary>
        /// The dispatch decision for a FarWatch head: DEFER an <c>op=start</c> while the ship
        /// holds the physics hold, for less than WarpToUT's own bound
        /// (<c>TestCommandWarpToUT.PhysicsHoldDeferMaxSeconds</c>); otherwise execute, and a
        /// hold still standing is the controller's typed refusal.
        /// </summary>
        internal static bool ShouldDeferStartForPhysicsHold(string opArg, bool shipPhysicsHold, double heldSeconds)
        {
            return string.Equals(opArg, "start", StringComparison.Ordinal)
                && shipPhysicsHold
                && !double.IsNaN(heldSeconds)
                && heldSeconds < TestCommandWarpToUT.PhysicsHoldDeferMaxSeconds;
        }

        /// <summary>
        /// A window button start while a far watch runs is the player's W press during the watch
        /// (design-far-watch.md 12.2, 17.6): the row's button is read and pressed as drawn, and its
        /// one W decision acts (a follow switch, a hand-back to the near watch, or a refusal). Every
        /// other start, and every setup op, is refused while a far watch runs.
        /// </summary>
        /// <summary>
        /// A stock orbit goal needs a closed orbit: an ellipse (eccentricity under 1) with a
        /// positive semi-major axis. A flyby's hyperbola is refused.
        /// </summary>
        internal static bool IsOrbitContractShape(double eccentricity, double semiMajorAxis)
        {
            return !double.IsNaN(eccentricity) && eccentricity >= 0.0 && eccentricity < 1.0
                && !double.IsNaN(semiMajorAxis) && !double.IsInfinity(semiMajorAxis) && semiMajorAxis > 0.0;
        }

        /// <summary>
        /// The situation stock's <c>Vessel.updateSituation</c> gives the drone where it is now:
        /// FLYING below the atmosphere top (stock reads <c>staticPressurekPa &gt; 0</c>), else by
        /// its orbit (<see cref="GhostMapSituationPolicy.Resolve"/>, stock's airborne branches).
        /// The drone is never landed or splashed. A non-finite altitude reads as outside.
        /// </summary>
        internal static Vessel.Situations ExpectedDroneSituation(double altitude, double eccentricity,
            double apoapsisRadius, double sphereOfInfluence, double periapsisAltitude,
            bool bodyHasAtmosphere, double atmosphereDepth)
        {
            bool inside = bodyHasAtmosphere && !double.IsNaN(altitude) && !double.IsInfinity(altitude)
                && altitude < atmosphereDepth;
            return GhostMapSituationPolicy.Resolve(inside, eccentricity, apoapsisRadius, sphereOfInfluence,
                periapsisAltitude, bodyHasAtmosphere, atmosphereDepth);
        }

        /// <summary>
        /// What a pending <c>op=orbitcontract</c> does on this poll. Stock re-derives a vessel's
        /// situation only in its <c>LateUpdate</c>, from the static pressure the flight integrator
        /// measures in <c>FixedUpdate</c>, so right after the far watch moves the drone (the first
        /// follow write can jump it hundreds of kilometres) its situation still names the old
        /// place for a frame or two. The contract waits until the situation is the one stock
        /// derives where the drone is, or until the budget runs out.
        /// </summary>
        internal static OrbitContractSettle DecideOrbitContractSettle(Vessel.Situations droneSituation,
            Vessel.Situations expected, double elapsed, double budget)
        {
            if (droneSituation == expected) return OrbitContractSettle.Settled;
            if (double.IsNaN(elapsed) || elapsed >= budget) return OrbitContractSettle.TimedOut;
            return OrbitContractSettle.KeepWaiting;
        }

        /// <summary>
        /// The CONTRACT node of the fence proof's Satellite contract, field for field what
        /// stock's <c>Contract.Load</c> and <c>SpecificOrbitParameter.OnLoad</c> read: Offered (the
        /// caller accepts it through stock), no deadline and no expiry, one goal, the orbit given.
        /// </summary>
        internal static ConfigNode BuildOrbitContractNode(string guid, string agentName, int bodyIndex,
            double inclination, double eccentricity, double sma, double lan, double argumentOfPeriapsis,
            double meanAnomalyAtEpoch, double epoch)
        {
            CultureInfo ic = CultureInfo.InvariantCulture;
            var node = new ConfigNode("CONTRACT");
            node.AddValue("guid", guid);
            node.AddValue("type", "SatelliteContract");
            node.AddValue("prestige", "0");
            node.AddValue("seed", "0");
            node.AddValue("state", "Offered");
            node.AddValue("viewed", "Unseen");
            node.AddValue("agent", agentName ?? string.Empty);
            node.AddValue("agentName", agentName ?? string.Empty);
            node.AddValue("deadlineType", "None");
            node.AddValue("expiryType", "None");
            node.AddValue("ignoresWeight", "True");
            // TimeExpiry, TimeDeadline, FundsAdvance, FundsCompletion, FundsFailure, ScienceCompletion,
            // ReputationCompletion, ReputationFailure, dateExpire, dateAccepted, dateDeadline, dateFinished.
            node.AddValue("values", "0,0,0,1000,0,0,1,0,0,0,0,0");
            node.AddValue("targetBody", bodyIndex.ToString(ic));
            node.AddValue("deviation", OrbitContractDeviation.ToString("R", ic));
            node.AddValue("orbitType", "0");
            node.AddValue("placementMode", "0");
            ConfigNode p = node.AddNode("PARAM");
            p.AddValue("name", "SpecificOrbitParameter");
            p.AddValue("state", "Incomplete");
            p.AddValue("values", "0,0,0,0,0");
            p.AddValue("TargetBody", bodyIndex.ToString(ic));
            p.AddValue("deviationWindow", OrbitContractDeviation.ToString("R", ic));
            p.AddValue("orbitType", "0");
            p.AddValue("inclination", inclination.ToString("R", ic));
            p.AddValue("eccentricity", eccentricity.ToString("R", ic));
            p.AddValue("sma", sma.ToString("R", ic));
            p.AddValue("lan", lan.ToString("R", ic));
            p.AddValue("argumentOfPeriapsis", argumentOfPeriapsis.ToString("R", ic));
            p.AddValue("meanAnomalyAtEpoch", meanAnomalyAtEpoch.ToString("R", ic));
            p.AddValue("epoch", epoch.ToString("R", ic));
            return node;
        }

        internal static bool IsButtonPressDuringFarWatch(FarWatchOp op, string viaButton, bool farWatchRunning)
        {
            return farWatchRunning && op == FarWatchOp.Start && !string.IsNullOrEmpty(viaButton);
        }

        /// <summary>
        /// The window button's refusal for a <c>via=recordings|timeline|missions</c> start, or
        /// null when the press may go ahead: the button must be enabled and not the W* exit.
        /// </summary>
        internal static string ButtonEntryRefusal(bool enabled, bool isWatching, string reason)
        {
            if (enabled && !isWatching)
                return null;
            return ButtonEntryRefusedReasonPrefix + (isWatching ? "already-watching"
                : (string.IsNullOrEmpty(reason) ? "disabled" : reason));
        }

        /// <summary>
        /// What a pending autosave does on this poll: OK once persistent.sfs changed, ERROR
        /// <see cref="AutosaveNotWrittenReason"/> when the budget ran out, else wait.
        /// </summary>
        internal static FarWatchCompletionDecision DecideAutosaveCompletion(bool written, double elapsed, double budget)
        {
            if (written) return FarWatchCompletionDecision.CompleteOk;
            if (elapsed >= budget) return FarWatchCompletionDecision.CompleteEnded;
            return FarWatchCompletionDecision.KeepWaiting;
        }

        /// <summary>A save the far watch allows: named, and neither persistent nor quicksave.</summary>
        internal static bool IsResidualSaveName(string name)
        {
            if (string.IsNullOrEmpty(name))
                return false;
            for (int i = 0; i < ForbiddenSaveNames.Length; i++)
            {
                if (string.Equals(name, ForbiddenSaveNames[i], StringComparison.OrdinalIgnoreCase))
                    return false;
            }
            return true;
        }

        /// <summary>
        /// A pending start completes OK at Following, ends at Idle (the watch aborted); a
        /// pending stop completes OK at Idle. Anything else keeps waiting (the generic
        /// budget converts it to TIMEOUT).
        /// </summary>
        internal static FarWatchCompletionDecision DecideCompletion(FarWatchOp op, FarWatchState state)
        {
            if (op == FarWatchOp.Start)
            {
                if (state == FarWatchState.Following) return FarWatchCompletionDecision.CompleteOk;
                if (state == FarWatchState.Idle) return FarWatchCompletionDecision.CompleteEnded;
                return FarWatchCompletionDecision.KeepWaiting;
            }
            if (op == FarWatchOp.Stop)
                return state == FarWatchState.Idle
                    ? FarWatchCompletionDecision.CompleteOk
                    : FarWatchCompletionDecision.KeepWaiting;
            return FarWatchCompletionDecision.CompleteOk;
        }

        /// <summary>The OK payload: invariant key=value pairs the harness reads.</summary>
        /// <remarks>
        /// <c>returnUT</c> is the far watch's return point (<c>none</c> without one, design 8.5),
        /// <c>returnCause</c> what it is for, and <c>warpLimit</c> what holds warp below the
        /// requested rate (<c>none</c>, <c>stock</c> at the ghost, <c>floor</c> or <c>return</c>,
        /// the Parsek ceiling of 8.4).
        /// </remarks>
        internal static List<KeyValuePair<string, string>> BuildPayload(FarWatchState state, uint dronePid,
            uint shipPid, int ghostIndex, bool follow, FarWatchEndReason lastEnd,
            double returnUT, FarWatchReturnCause returnCause, string warpLimit)
        {
            CultureInfo ic = CultureInfo.InvariantCulture;
            return new List<KeyValuePair<string, string>>
            {
                new KeyValuePair<string, string>("state", state.ToString()),
                new KeyValuePair<string, string>("dronePid", dronePid.ToString(ic)),
                new KeyValuePair<string, string>("shipPid", shipPid.ToString(ic)),
                new KeyValuePair<string, string>("ghostIndex", ghostIndex.ToString(ic)),
                new KeyValuePair<string, string>("mode", follow ? "follow" : "hold"),
                new KeyValuePair<string, string>("lastEnd", lastEnd.ToString()),
                new KeyValuePair<string, string>("returnUT",
                    double.IsNaN(returnUT) || double.IsInfinity(returnUT) ? "none" : returnUT.ToString("F1", ic)),
                new KeyValuePair<string, string>("returnCause", returnCause.ToString()),
                new KeyValuePair<string, string>("warpLimit", string.IsNullOrEmpty(warpLimit) ? "none" : warpLimit),
            };
        }

        /// <summary>The same pairs as one log fragment.</summary>
        internal static string FormatPayload(List<KeyValuePair<string, string>> payload)
        {
            if (payload == null)
                return string.Empty;
            var sb = new System.Text.StringBuilder();
            for (int i = 0; i < payload.Count; i++)
            {
                if (i > 0) sb.Append(' ');
                sb.Append(payload[i].Key).Append('=').Append(payload[i].Value);
            }
            return sb.ToString();
        }

        /// <summary>
        /// RecordingState's far-watch fields: <c>dronePid</c> and <c>playerShipPid</c>, appended
        /// only while a drone exists, so a read without one is byte-identical to before.
        /// </summary>
        internal static void AppendDroneFields(List<KeyValuePair<string, string>> payload, bool droneExists,
            uint dronePid, uint shipPid)
        {
            if (payload == null || !droneExists)
                return;
            payload.Add(new KeyValuePair<string, string>("dronePid", dronePid.ToString(CultureInfo.InvariantCulture)));
            payload.Add(new KeyValuePair<string, string>("playerShipPid", shipPid.ToString(CultureInfo.InvariantCulture)));
        }

        /// <summary>The ERROR reason a start that ended before Following answers with.</summary>
        internal static string EndedReason(FarWatchEndReason reason)
        {
            return EndedReasonPrefix + reason;
        }
    }
}
