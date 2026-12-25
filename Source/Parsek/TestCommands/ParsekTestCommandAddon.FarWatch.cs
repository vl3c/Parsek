// [ERS-exempt] The FarWatch seam verb reads PlaybackRows.All (the raw
// RecordingStore.CommittedRecordings, then the rows of further ships of looped flights) to
// resolve the watched ghost by ROW index (the index the playback engine keys its ghost slots by
// and FarWatchController.TryStart takes), the EnterWatchMode rationale; see
// scripts/ers-els-audit-allowlist.txt.
using System;
using System.Collections.Generic;
using System.Globalization;
using HarmonyLib;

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
        // op=markermenu: the committed index whose marker the armed seam click opens.
        private int farWatchMarkerMenuIndex = -1;
        // op=autosave: persistent.sfs's write time before the loop ran, and the intervals to restore.
        private DateTime farWatchAutosaveMtime;
        private float farWatchAutosaveOldLong, farWatchAutosaveOldShort;
        // op=pausemenu press=true on a scene exit: the button, what it read at the press, the
        // destination scene and the frame the destination was first seen (-1 before).
        private string farWatchPauseMenuButton;
        private int farWatchPauseMenuLabelIndex = -1;
        private FarWatchState farWatchPauseMenuStateAtPress;
        private TestCommandScene farWatchPauseMenuDestination;
        private int farWatchPauseMenuDestinationFrame = -1;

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
            string recArg = ArgOrNull(cmd, TestCommandFarWatch.RecKey);
            string dtArg = ArgOrNull(cmd, TestCommandFarWatch.DtKey);
            string buttonArg = ArgOrNull(cmd, TestCommandFarWatch.ButtonKey);
            string pressArg = ArgOrNull(cmd, TestCommandFarWatch.PressKey);
            string argReason = TestCommandFarWatch.TryParseArgs(opArg, indexArg, treeArg, modeArg, viaArg,
                recArg, dtArg, buttonArg, pressArg, out TestCommandFarWatch.Args args);
            if (argReason != null)
            {
                RejectFarWatch(argReason, $"op={opArg ?? string.Empty} index={indexArg ?? string.Empty} "
                    + $"tree={treeArg ?? string.Empty} mode={modeArg ?? string.Empty} via={viaArg ?? string.Empty} "
                    + $"rec={recArg ?? string.Empty} dt={dtArg ?? string.Empty} "
                    + $"button={buttonArg ?? string.Empty} press={pressArg ?? string.Empty}");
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

            if (args.Op == FarWatchOp.Cycle)
            {
                FarWatchCycle(flight, fw);
                return;
            }

            if (args.Op == FarWatchOp.VKey)
            {
                FarWatchVKey(flight, fw);
                return;
            }

            if (args.Op == FarWatchOp.Autosave)
            {
                FarWatchAutosave(fw);
                return;
            }

            if (args.Op == FarWatchOp.LoseShip)
            {
                FarWatchLoseShip(fw);
                return;
            }

            if (args.Op == FarWatchOp.CleanShip)
            {
                FarWatchCleanShip(fw);
                return;
            }

            if (args.Op == FarWatchOp.OrbitContract)
            {
                FarWatchOrbitContract(fw);
                return;
            }

            if (args.Op == FarWatchOp.MarkerWatch)
            {
                FarWatchPressMarkerWatch(flight, fw);
                return;
            }

            if (args.Op == FarWatchOp.IconWatch)
            {
                FarWatchPressIconWatch(flight, fw);
                return;
            }

            if (args.Op == FarWatchOp.PauseMenu)
            {
                // The pause menu is the player's own: it opens whatever the watch state, and
                // the button reads that state through the far watch's draw postfix.
                FarWatchPauseMenu(fw, args.Button, args.Press);
                return;
            }

            if (args.Op == FarWatchOp.MarkerMenu)
            {
                // The marker menu is the player's click, so it opens whatever the watch state;
                // its Watch entry then reads that state (Stop Watching on the watched ghost).
                if (!TryResolveTreeHandleArg("farwatch", args.Tree, out string menuTreeId))
                    return;
                if (!TryResolveFarWatchTargetIndex(flight, args, menuTreeId, out int menuIndex))
                    return;
                FarWatchOpenMarkerMenu(flight, menuIndex, menuTreeId);
                return;
            }

            if (args.Op == FarWatchOp.IconMenu)
            {
                // The icon menu is the player's click on the stock icon, so it opens whatever
                // the watch state; its Watch entry then reads that state.
                if (!TryResolveTreeHandleArg("farwatch", args.Tree, out string iconTreeId))
                    return;
                if (!TryResolveFarWatchTargetIndex(flight, args, iconTreeId, out int iconIndex))
                    return;
                FarWatchOpenIconMenu(iconIndex, iconTreeId);
                return;
            }

            bool pressDuringWatch = TestCommandFarWatch.IsButtonPressDuringFarWatch(
                args.Op, args.ViaButton, fw.IsRunning);
            if ((fw.IsRunning || CameraDroneIdentity.Exists) && !pressDuringWatch)
            {
                RejectFarWatch(TestCommandFarWatch.AlreadyRunningReason, "state=" + fw.State);
                return;
            }
            if (pressDuringWatch)
                ParsekLog.Info(Tag, $"farwatch button press during a running far watch via={args.ViaButton} "
                    + $"state={fw.State} watched={flight.WatchedRecordingIndex.ToString(CultureInfo.InvariantCulture)}");

            if (args.Op == FarWatchOp.Node || args.Op == FarWatchOp.Alarm)
            {
                FarWatchPlantReturnPoint(args.Op, args.Dt);
                return;
            }

            if (!TryResolveTreeHandleArg("farwatch", args.Tree, out string treeId))
                return;

            if (args.ViaButton == "missions")
            {
                ParsekLog.Info(Tag, $"farwatch start via=missions tree={treeId ?? string.Empty} mode=follow");
                StartFarWatchViaMissionsButton(flight, fw, treeId);
                return;
            }
            if (!TryResolveFarWatchTargetIndex(flight, args, treeId, out int index))
                return;

            string via = args.ViaMap ? "map" : (args.ViaButton ?? "seam");
            ParsekLog.Info(Tag, $"farwatch start index={index.ToString(CultureInfo.InvariantCulture)} "
                + $"mode={(args.Follow ? "follow" : "hold")} via={via} tree={treeId ?? string.Empty}");
            if (args.ViaMap)
            {
                StartFarWatchViaMap(flight, fw, index);
                return;
            }
            if (args.ViaButton != null)
            {
                StartFarWatchViaRowButton(flight, fw, index, args.ViaButton);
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
        /// The row index a start or a marker menu names: <c>index=</c> as given (checked
        /// against the list), <c>rec=</c> by recording id (<c>&lt;id&gt;#ship&lt;n&gt;</c> for a further
        /// ship of a looped flight), or <c>tree=</c>'s lowest in-scope live ghost. Rejects (and returns false) when none resolves.
        /// </summary>
        private bool TryResolveFarWatchTargetIndex(ParsekFlight flight, TestCommandFarWatch.Args args,
            string treeId, out int index)
        {
            index = args.Index;
            // [ERS-exempt] - row indices, the same contract EnterWatchMode reads.
            IReadOnlyList<Recording> committed = PlaybackRows.All;
            int count = committed != null ? committed.Count : 0;
            if (args.Rec != null)
            {
                for (int i = 0; i < count && index < 0; i++)
                {
                    if (committed[i] != null && committed[i].RecordingId == args.Rec)
                        index = i;
                }
                if (index < 0)
                {
                    RejectFarWatch(TestCommandFarWatch.RecMissingReason, "rec=" + args.Rec);
                    return false;
                }
            }
            if (index < 0)
            {
                RecordingTree scope = FindCommittedTreeById(treeId);
                if (scope == null)
                {
                    RejectFarWatch(TestCommandFarWatch.UnknownTreeReason, "tree=" + (treeId ?? string.Empty));
                    return false;
                }
                var candidates = new List<TestCommandFarWatch.GhostCandidate>(count);
                for (int i = 0; i < count; i++)
                {
                    Recording rec = committed[i];
                    bool inScope = TestCommandEnterWatchMode.RowIsOfTree(rec, scope);
                    candidates.Add(new TestCommandFarWatch.GhostCandidate
                    {
                        Index = i,
                        InScope = inScope,
                        HasActiveGhost = inScope && flight.HasActiveGhost(i),
                        IsDebris = rec != null && rec.IsDebris,
                    });
                }
                index = TestCommandFarWatch.ResolveTargetIndex(candidates, args.Follow);
                if (index < 0)
                {
                    RejectFarWatch(TestCommandFarWatch.NoGhostReason,
                        $"tree={treeId} committed={count} mode={(args.Follow ? "follow" : "hold")}");
                    return false;
                }
            }
            else if (index >= count)
            {
                RejectFarWatch(TestCommandFarWatch.IndexInvalidReason,
                    $"index={index.ToString(CultureInfo.InvariantCulture)} committed={count.ToString(CultureInfo.InvariantCulture)}");
                return false;
            }
            return true;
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

        /// <summary>
        /// <c>via=recordings|timeline</c>: the row's W button, read with the inputs the row draws
        /// it from (<c>RecordingsTableUI.IsWatchButtonEnabled</c>; the Timeline's in
        /// <see cref="StartFarWatchViaTimelineButton"/>) and pressed through its click body
        /// (<c>ParsekFlight.EnterWatchMode</c>), design-far-watch.md 12.2. The window need not be
        /// open: the seam presses the button's logic, not its pixels.
        /// </summary>
        private void StartFarWatchViaRowButton(ParsekFlight flight, FarWatchController fw, int index, string window)
        {
            // The tables list recordings: a further ship has no row there to press.
            if (PlaybackRows.IsShipRow(index))
            {
                RejectFarWatch(TestCommandFarWatch.IndexInvalidReason,
                    $"index={index.ToString(CultureInfo.InvariantCulture)} via={window} ship-row");
                return;
            }
            // [ERS-exempt] - committed-LIST index, the row buttons' own key.
            Recording rec = RecordingStore.CommittedRecordings[index];
            if (window == "timeline")
            {
                StartFarWatchViaTimelineButton(flight, fw, index, rec);
                return;
            }
            bool hasGhost = flight.HasActiveGhost(index);
            bool sameBody = flight.IsGhostOnWatchableBody(index);
            string farRefusal;
            bool inRange = flight.IsGhostWatchableAtRange(index, out farRefusal);
            bool bodyReadingCurrent = flight.IsGhostBodyReadingCurrent(index);
            bool isWatching = flight.WatchedRecordingIndex == index;
            bool canWatch = RecordingsTableUI.IsWatchButtonEnabled(hasGhost, sameBody, inRange, rec.IsDebris);
            bool enabled = RecordingsTableUI.ShouldEnableWatchButton(canWatch, isWatching);
            string label = RecordingsTableUI.RecordingWatchLabel(isWatching);
            string reason = enabled ? null : RecordingsTableUI.GetWatchButtonReason(
                false, hasGhost, sameBody, inRange, rec.IsDebris, bodyReadingCurrent);
            LogAndPressButtonEntry(flight, fw, index, window, label, enabled, isWatching,
                reason ?? farRefusal, () => flight.EnterWatchMode(index));
        }

        /// <summary>
        /// <c>via=timeline</c>: the Timeline row's W button for the row recording at
        /// <paramref name="index"/>, read over the vessel's flight line the way the row reads it
        /// (<c>TimelineWindowUI.ResolveWatchButtonState</c>) and pressed on the piece it resolved
        /// to, so a launch row whose ghost moved on to a later optimizer piece starts the watch
        /// on that piece.
        /// </summary>
        private void StartFarWatchViaTimelineButton(ParsekFlight flight, FarWatchController fw, int index, Recording rec)
        {
            // [ERS-exempt] - committed-LIST indices, the row button's own key.
            IReadOnlyList<Recording> committed = RecordingStore.CommittedRecordings;
            List<int> line = TimelineWindowUI.BuildWatchLineIndices(
                rec, index, TimelineWindowUI.BuildRecordingIndexLookup(committed), committed);
            TimelineWindowUI.TimelineWatchButtonState state = TimelineWindowUI.ResolveWatchButtonState(flight, rec, line);
            TimelineWindowUI.TimelineWatchLinePick pick = state.Pick;
            ParsekLog.Info(Tag, $"farwatch timeline row index={index.ToString(CultureInfo.InvariantCulture)} "
                + TimelineWindowUI.DescribeWatchLinePick(pick, line, committed));
            bool enabled = state.Descriptor.Enabled;
            string reason = enabled ? null : RecordingsTableUI.GetWatchButtonReason(
                false, pick.DisplayHasGhost, pick.DisplaySameBody, pick.DisplayInRange, rec.IsDebris,
                state.BodyReadingCurrent);
            int target = pick.TargetIndex;
            LogAndPressButtonEntry(flight, fw, target >= 0 ? target : index, "timeline", state.Descriptor.Label,
                enabled, pick.IsWatchingLine, reason ?? pick.FarRefusal, () => flight.EnterWatchMode(target));
        }

        /// <summary>
        /// <c>via=missions</c>: the mission row's Watch button for the tree's original mission,
        /// its target picked by <c>MissionsWindowUI.PickMissionWatchTarget</c> as the row picks
        /// it and pressed through the row's click body (<c>PressMissionWatch</c>).
        /// </summary>
        private void StartFarWatchViaMissionsButton(ParsekFlight flight, FarWatchController fw, string treeId)
        {
            ParsekUI ui = ParsekUI.ActiveInstance;
            MissionsWindowUI missions = ui != null ? ParsekWindowSet.Of(ui).GetMissionsUI() : null;
            Mission mission = null;
            bool isWatching = false;
            string farRefusal = null;
            int target = missions != null
                ? missions.ResolveMissionWatchTargetForTree(treeId, flight, out mission, out isWatching, out farRefusal)
                : -1;
            if (mission == null)
            {
                RejectFarWatch(TestCommandFarWatch.UnknownTreeReason, "tree=" + (treeId ?? string.Empty) + " mission=(none)");
                return;
            }
            bool canWatch = target >= 0 || isWatching;
            string reason = canWatch ? null : MissionsWindowUI.MissionWatchDisabledReason(true, false, farRefusal);
            Mission pressed = mission;
            LogAndPressButtonEntry(flight, fw, target, "missions", isWatching ? "W*" : "Watch", canWatch, isWatching,
                reason, () => MissionsWindowUI.PressMissionWatch(pressed, target, false, flight));
        }

        private void LogAndPressButtonEntry(ParsekFlight flight, FarWatchController fw, int index, string window,
            string label, bool enabled, bool isWatching, string reason, Action press)
        {
            ParsekLog.Info(Tag, $"farwatch button entry via={window} index={index.ToString(CultureInfo.InvariantCulture)} "
                + $"label={label} enabled={enabled} watching={isWatching} "
                + $"reason={(string.IsNullOrEmpty(reason) ? "(none)" : reason)}");
            string refusal = TestCommandFarWatch.ButtonEntryRefusal(enabled, isWatching, reason);
            if (refusal != null)
            {
                RejectFarWatch(refusal, "via=" + window + " index=" + index.ToString(CultureInfo.InvariantCulture));
                return;
            }
            press();
            if (!fw.IsRunning)
            {
                RejectFarWatch(TestCommandFarWatch.ButtonEntryNotFarReason,
                    $"via={window} index={index.ToString(CultureInfo.InvariantCulture)} watched={flight.WatchedRecordingIndex.ToString(CultureInfo.InvariantCulture)}");
                return;
            }
            farWatchPendingOp = FarWatchOp.Start;
            farWatchPendingFollow = true;
            farWatchPendingIndex = index;
            SetExecResult(PendingVerdict, null, null);
        }

        /// <summary>
        /// <c>op=loseship</c>: the player ship destroyed during a far watch (design 7.6) by stock's
        /// own <c>Vessel.Die</c>, so the watch's loss path (OnVesselWillDestroy) runs as on a real
        /// loss. Single-phase: the loss is synchronous; the status after it is the answer.
        /// </summary>
        private void FarWatchLoseShip(FarWatchController fw)
        {
            if (!fw.IsRunning)
            {
                RejectFarWatch(TestCommandFarWatch.NotRunningReason, "state=" + fw.State);
                return;
            }
            Vessel ship = fw.Ship;
            if (ship == null)
            {
                RejectFarWatch(TestCommandFarWatch.NoShipReason, "state=" + fw.State);
                return;
            }
            ParsekLog.Info(Tag, "farwatch loseship destroying the player ship pid="
                + ship.persistentId.ToString(CultureInfo.InvariantCulture)
                + " loaded=" + ship.loaded + " state=" + fw.State);
            ship.Die();
            List<KeyValuePair<string, string>> payload = BuildFarWatchPayload(fw);
            ParsekLog.Info(Tag, "farwatch loseship complete " + TestCommandFarWatch.FormatPayload(payload));
            SetExecResult("OK", payload, null);
        }

        /// <summary>
        /// <c>op=cleanship</c>: the player ship removed during a far watch the way stock's KSC
        /// debris cleanup removes it (todo FAR-WATCH-SHIP-REMOVED-AS-KSC-DEBRIS): stock's own
        /// <c>Vessel.Clean</c>, which fires no onVesselWillDestroy, so the far watch's liveness
        /// check sees the ship gone on its next frame or tick. Answers at once with the status.
        /// </summary>
        private void FarWatchCleanShip(FarWatchController fw)
        {
            if (!fw.IsRunning)
            {
                RejectFarWatch(TestCommandFarWatch.NotRunningReason, "state=" + fw.State);
                return;
            }
            Vessel ship = fw.Ship;
            if (ship == null)
            {
                RejectFarWatch(TestCommandFarWatch.NoShipReason, "state=" + fw.State);
                return;
            }
            ParsekLog.Info(Tag, "farwatch cleanship removing the player ship the way stock's KSC debris cleanup does pid="
                + ship.persistentId.ToString(CultureInfo.InvariantCulture)
                + " loaded=" + ship.loaded + " state=" + fw.State);
            ship.Clean("far-watch lane FW-35, stock's KSC debris cleanup path");
            List<KeyValuePair<string, string>> payload = BuildFarWatchPayload(fw);
            ParsekLog.Info(Tag, "farwatch cleanship complete " + TestCommandFarWatch.FormatPayload(payload));
            SetExecResult("OK", payload, null);
        }

        /// <summary>
        /// <c>op=cycle</c>: the W key's body during a watch (13 #16): watch mode's own cycle to
        /// the next watchable ghost. Single-phase; the far watch re-keys on its next tick.
        /// </summary>
        private void FarWatchCycle(ParsekFlight flight, FarWatchController fw)
        {
            int before = flight.WatchedRecordingIndex;
            if (!flight.CycleWatchLikeTheWKey())
            {
                RejectFarWatch(TestCommandFarWatch.NotWatchingReason, "state=" + fw.State);
                return;
            }
            int after = flight.WatchedRecordingIndex;
            ParsekLog.Info(Tag, $"farwatch cycle state={fw.State} watched={before.ToString(CultureInfo.InvariantCulture)}"
                + $"->{after.ToString(CultureInfo.InvariantCulture)} advanced={(before != after)}");
            var payload = BuildFarWatchPayload(fw);
            payload.Add(new KeyValuePair<string, string>("watchedBefore", before.ToString(CultureInfo.InvariantCulture)));
            payload.Add(new KeyValuePair<string, string>("watchedAfter", after.ToString(CultureInfo.InvariantCulture)));
            SetExecResult("OK", payload, null);
        }

        /// <summary>
        /// <c>op=vkey</c>: the V key's body on the watched ghost, Free / Horizon, as
        /// <c>Rewatch op=probe check=vkey</c> runs it in a rewatch. Single-phase.
        /// </summary>
        private void FarWatchVKey(ParsekFlight flight, FarWatchController fw)
        {
            string modeBefore = flight.WatchCameraModeNameForFarWatch;
            if (modeBefore == "none")
            {
                RejectFarWatch(TestCommandFarWatch.NotWatchingReason, "state=" + fw.State);
                return;
            }
            flight.PressWatchCameraModeKeyForSeam();
            string modeAfter = flight.WatchCameraModeNameForFarWatch;
            ParsekLog.Info(Tag, $"farwatch vkey state={fw.State} modeBefore={modeBefore} modeAfter={modeAfter}");
            var payload = BuildFarWatchPayload(fw);
            payload.Add(new KeyValuePair<string, string>("modeBefore", modeBefore));
            payload.Add(new KeyValuePair<string, string>("modeAfter", modeAfter));
            SetExecResult("OK", payload, null);
        }

        /// <summary>
        /// <c>op=node|alarm dt=</c>: a maneuver node (zero delta-v) on the active ship's live
        /// solver, or a stock alarm bound to it with no message and no warp action, <c>dt</c>
        /// seconds ahead, so the next start reads the return point of 8.5.
        /// </summary>
        private void FarWatchPlantReturnPoint(FarWatchOp op, double dt)
        {
            Vessel v = FlightGlobals.ActiveVessel;
            if (v == null)
            {
                RejectFarWatch(TestCommandFarWatch.NoActiveVesselReason, "op=" + op);
                return;
            }
            double ut = Planetarium.GetUniversalTime() + dt;
            string utText = ut.ToString("F1", CultureInfo.InvariantCulture);
            if (op == FarWatchOp.Node)
            {
                if (v.patchedConicSolver == null)
                {
                    RejectFarWatch(TestCommandFarWatch.NoNodeSolverReason, "vessel=" + v.persistentId);
                    return;
                }
                try
                {
                    ManeuverNode node = v.patchedConicSolver.AddManeuverNode(ut);
                    node.DeltaV = Vector3d.zero;
                    v.patchedConicSolver.UpdateFlightPlan();
                }
                catch (Exception ex)
                {
                    RejectFarWatch(TestCommandFarWatch.NodeAddFailedReason, ex.GetType().Name + ": " + ex.Message);
                    return;
                }
                int nodes = v.patchedConicSolver.maneuverNodes != null ? v.patchedConicSolver.maneuverNodes.Count : 0;
                ParsekLog.Info(Tag, $"farwatch node added ut={utText} dt={dt.ToString("F1", CultureInfo.InvariantCulture)} "
                    + $"vessel={v.persistentId} nodes={nodes.ToString(CultureInfo.InvariantCulture)}");
                SetExecResult("OK", new List<KeyValuePair<string, string>>
                {
                    new KeyValuePair<string, string>("ut", utText),
                    new KeyValuePair<string, string>("nodes", nodes.ToString(CultureInfo.InvariantCulture)),
                }, null);
                return;
            }
            if (AlarmClockScenario.Instance == null)
            {
                RejectFarWatch(TestCommandFarWatch.NoAlarmClockReason, "vessel=" + v.persistentId);
                return;
            }
            var alarm = new AlarmTypeRaw
            {
                title = "Parsek far watch return point",
                description = "Automation-only alarm on " + v.vesselName,
                ut = ut,
                vesselId = v.persistentId,
                vesselName = v.vesselName,
                actions = new AlarmActions(AlarmActions.WarpEnum.DoNothing, AlarmActions.MessageEnum.No, false, true),
            };
            bool added;
            try { added = AlarmClockScenario.AddAlarm(alarm); }
            catch (Exception ex)
            {
                ParsekLog.Warn(Tag, $"farwatch AddAlarm threw: {ex.GetType().Name}: {ex.Message}");
                added = false;
            }
            if (!added)
            {
                RejectFarWatch(TestCommandFarWatch.AlarmAddFailedReason, "vessel=" + v.persistentId);
                return;
            }
            ParsekLog.Info(Tag, $"farwatch alarm added ut={utText} dt={dt.ToString("F1", CultureInfo.InvariantCulture)} "
                + $"vessel={v.persistentId} alarmId={alarm.Id}");
            SetExecResult("OK", new List<KeyValuePair<string, string>>
            {
                new KeyValuePair<string, string>("ut", utText),
                new KeyValuePair<string, string>("alarmId", alarm.Id.ToString(CultureInfo.InvariantCulture)),
            }, null);
        }

        /// <summary>
        /// <c>op=autosave</c>: stock's own autosave loop (<c>FlightAutoSave</c>, which the far
        /// watch stopped at the hand-over out, 9.2) restarted with a short interval while the
        /// drone exists, until persistent.sfs is written (13 #23); two-phase. The completion
        /// restores the intervals and stops the loop again, as the watch keeps it.
        /// </summary>
        private void FarWatchAutosave(FarWatchController fw)
        {
            if (!fw.IsRunning || !CameraDroneIdentity.Exists)
            {
                RejectFarWatch(TestCommandFarWatch.NotRunningReason, "state=" + fw.State);
                return;
            }
            FlightAutoSave fas = FlightAutoSave.fetch;
            if (fas == null)
            {
                RejectFarWatch(TestCommandFarWatch.NoAutosaveReason, "state=" + fw.State);
                return;
            }
            farWatchAutosaveMtime = PersistentSfsWriteTime();
            farWatchAutosaveOldLong = GameSettings.AUTOSAVE_INTERVAL;
            farWatchAutosaveOldShort = GameSettings.AUTOSAVE_SHORT_INTERVAL;
            GameSettings.AUTOSAVE_INTERVAL = TestCommandFarWatch.AutosaveIntervalSeconds;
            GameSettings.AUTOSAVE_SHORT_INTERVAL = TestCommandFarWatch.AutosaveIntervalSeconds;
            fas.StopAllCoroutines();
            fas.Start();
            ParsekLog.Info(Tag, $"farwatch autosave loop restarted interval={TestCommandFarWatch.AutosaveIntervalSeconds.ToString("F0", CultureInfo.InvariantCulture)}s "
                + $"state={fw.State} clearToSave={FlightGlobals.ClearToSave(false)}");
            farWatchPendingOp = FarWatchOp.Autosave;
            SetExecResult(PendingVerdict, null, null);
        }

        private static DateTime PersistentSfsWriteTime()
        {
            try
            {
                string path = System.IO.Path.Combine(KSPUtil.ApplicationRootPath, "saves", HighLogic.SaveFolder, "persistent.sfs");
                return System.IO.File.Exists(path) ? System.IO.File.GetLastWriteTimeUtc(path) : DateTime.MinValue;
            }
            catch (Exception)
            {
                return DateTime.MinValue;
            }
        }

        private void TryCompleteFarWatchAutosave(double elapsed)
        {
            bool written = PersistentSfsWriteTime() != farWatchAutosaveMtime;
            FarWatchCompletionDecision d = TestCommandFarWatch.DecideAutosaveCompletion(
                written, elapsed, TestCommandFarWatch.AutosaveBudgetSeconds);
            if (d == FarWatchCompletionDecision.KeepWaiting)
                return;
            string id = completionId; long seq = completionSeq; string verb = completionVerb;
            ClearTwoPhase();
            GameSettings.AUTOSAVE_INTERVAL = farWatchAutosaveOldLong;
            GameSettings.AUTOSAVE_SHORT_INTERVAL = farWatchAutosaveOldShort;
            FlightAutoSave fas = FlightAutoSave.fetch;
            ParsekFlight flight = ParsekFlight.Instance;
            FarWatchController fw = flight != null ? flight.farWatch : null;
            // The watch keeps the loop stopped (9.2); after an Idle the teardown restarted it.
            if (fas != null && fw != null && fw.IsRunning)
                fas.StopAllCoroutines();
            ParsekLog.Info(Tag, $"farwatch autosave {(written ? "complete" : "error")} written={written} "
                + $"droneExists={CameraDroneIdentity.Exists} elapsed={elapsed.ToString("F1", CultureInfo.InvariantCulture)}s");
            if (d == FarWatchCompletionDecision.CompleteOk)
                EmitExecutedTerminal(id, seq, verb, "OK", BuildFarWatchPayload(fw), null, dequeueHead: true);
            else
                EmitExecutedTerminal(id, seq, verb, "ERROR", null, TestCommandFarWatch.AutosaveNotWrittenReason, dequeueHead: true);
        }

        private void TryCompleteFarWatch(double now)
        {
            double elapsed = now - completionStartedAt;
            if (farWatchPendingOp == FarWatchOp.Autosave)
            {
                TryCompleteFarWatchAutosave(elapsed);
                return;
            }
            if (farWatchPendingOp == FarWatchOp.OrbitContract)
            {
                TryCompleteFarWatchOrbitContract(elapsed);
                return;
            }
            if (farWatchPendingOp == FarWatchOp.MarkerMenu)
            {
                TryCompleteFarWatchMarkerMenu(elapsed);
                return;
            }
            if (farWatchPendingOp == FarWatchOp.PauseMenu)
            {
                TryCompleteFarWatchPauseMenu(elapsed);
                return;
            }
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

        /// <summary>
        /// <c>op=markermenu</c>: the flight map ghost marker menu, opened by one left click on the
        /// ghost's marker (todo MAP-MARKER-GHOST-MENU). The click is armed on the marker pass and
        /// runs the next time the map draws that marker on screen, through the marker's own click
        /// handler; two-phase, answered once the menu stands for the ghost.
        /// </summary>
        private void FarWatchOpenMarkerMenu(ParsekFlight flight, int index, string treeId)
        {
            ParsekFlightMapMarkers markers = flight.MapMarkers;
            if (markers == null)
            {
                RejectFarWatch(TestCommandFarWatch.NoMarkerHostReason, "index=" + index.ToString(CultureInfo.InvariantCulture));
                return;
            }
            if (!MapView.MapIsEnabled)
            {
                RejectFarWatch(TestCommandFarWatch.MapClosedReason, "index=" + index.ToString(CultureInfo.InvariantCulture));
                return;
            }
            // [ERS-exempt] - row index, the marker pass's own key.
            string recId = PlaybackRows.All[index]?.RecordingId;
            ParsekLog.Info(Tag, $"farwatch marker menu requested index={index.ToString(CultureInfo.InvariantCulture)} "
                + $"recId={recId ?? "(none)"} tree={treeId ?? string.Empty} "
                + $"open={markers.GhostMarkerMenuRecordingIndex.ToString(CultureInfo.InvariantCulture)}");
            markers.ArmSeamGhostMarkerClick(index);
            farWatchPendingOp = FarWatchOp.MarkerMenu;
            farWatchMarkerMenuIndex = index;
            SetExecResult(PendingVerdict, null, null);
        }

        private void TryCompleteFarWatchMarkerMenu(double elapsed)
        {
            ParsekFlight flight = ParsekFlight.Instance;
            ParsekFlightMapMarkers markers = flight != null ? flight.MapMarkers : null;
            int index = farWatchMarkerMenuIndex;
            bool armed = markers != null && markers.IsSeamGhostMarkerClickArmed;
            bool openForTarget = markers != null && index >= 0 && markers.GhostMarkerMenuRecordingIndex == index;
            MarkerMenuCompletion d = TestCommandFarWatch.DecideMarkerMenuCompletion(
                MapView.MapIsEnabled, armed, openForTarget, elapsed, TestCommandFarWatch.MarkerMenuBudgetSeconds);
            if (d == MarkerMenuCompletion.KeepWaiting)
                return;

            string id = completionId; long seq = completionSeq; string verb = completionVerb;
            ClearTwoPhase();
            farWatchMarkerMenuIndex = -1;
            string indexText = index.ToString(CultureInfo.InvariantCulture);
            string elapsedText = elapsed.ToString("F1", CultureInfo.InvariantCulture);
            if (d != MarkerMenuCompletion.Opened)
            {
                if (markers != null)
                    markers.DisarmSeamGhostMarkerClick("seam-" + d);
                string reason = d == MarkerMenuCompletion.MapClosed ? TestCommandFarWatch.MapClosedReason
                    : d == MarkerMenuCompletion.NotDrawn ? TestCommandFarWatch.MarkerNotDrawnReason
                    : TestCommandFarWatch.MarkerMenuNotOpenedReason;
                ParsekLog.Warn(Tag, $"farwatch marker menu error reason={reason} index={indexText} "
                    + $"open={(markers != null ? markers.GhostMarkerMenuRecordingIndex : -1).ToString(CultureInfo.InvariantCulture)} "
                    + $"elapsed={elapsedText}s");
                EmitExecutedTerminal(id, seq, verb, "ERROR", null, reason, dequeueHead: true);
                return;
            }

            ReadMarkerMenuWatchEntry(markers, out DialogGUIButton _, out string label, out bool enabled, out string entryReason);
            ParsekLog.Info(Tag, $"farwatch marker menu opened index={indexText} recId={markers.GhostMarkerMenuRecordingId ?? "(none)"} "
                + $"ghost='{markers.GhostMarkerMenuGhostName ?? "(none)"}' label={label ?? "(none)"} enabled={enabled} "
                + $"reason={(string.IsNullOrEmpty(entryReason) ? "(none)" : entryReason)} elapsed={elapsedText}s");
            EmitExecutedTerminal(id, seq, verb, "OK", TestCommandFarWatch.BuildMarkerMenuPayload(
                index, markers.GhostMarkerMenuRecordingId, markers.GhostMarkerMenuGhostName, label, enabled, entryReason),
                null, dequeueHead: true);
        }

        /// <summary>
        /// The open menu's Watch entry as the live button draws it: its label (the button's own
        /// label function), its interactable state (stock's source for the greyed state) and
        /// its hover reason (the tooltip text the label function refreshes).
        /// </summary>
        private static bool ReadMarkerMenuWatchEntry(ParsekFlightMapMarkers markers, out DialogGUIButton button,
            out string label, out bool enabled, out string reason)
        {
            button = null;
            label = null;
            enabled = false;
            reason = null;
            List<DialogGUIButton> buttons = GetDialogButtons(markers != null ? markers.GhostMarkerMenuDialog : null);
            if (buttons.Count == 0 || buttons[0] == null)
                return false;
            button = buttons[0];
            try
            {
                label = button.GetString != null ? button.GetString() : button.OptionText;
                enabled = button.OptionInteractableCondition == null || button.OptionInteractableCondition();
            }
            catch (Exception ex)
            {
                ParsekLog.Warn(Tag, $"farwatch marker entry read threw: {ex.GetType().Name}: {ex.Message}");
                return false;
            }
            reason = button.tooltipText;
            return true;
        }

        /// <summary>
        /// <c>op=markerwatch</c>: the open ghost marker menu's Watch entry, pressed through the
        /// live button's own callback (the menu's press body, then stock's dismiss on select).
        /// Single-phase: a near watch is entered inside the press and a far start begun, so a
        /// far start is read with <c>op=status</c> afterwards.
        /// </summary>
        private void FarWatchPressMarkerWatch(ParsekFlight flight, FarWatchController fw)
        {
            ParsekFlightMapMarkers markers = flight.MapMarkers;
            int index = markers != null ? markers.GhostMarkerMenuRecordingIndex : -1;
            if (index < 0)
            {
                RejectFarWatch(TestCommandFarWatch.MarkerMenuNotOpenReason,
                    "armed=" + (markers != null && markers.IsSeamGhostMarkerClickArmed));
                return;
            }
            string recId = markers.GhostMarkerMenuRecordingId;
            string ghostName = markers.GhostMarkerMenuGhostName;
            string indexText = index.ToString(CultureInfo.InvariantCulture);
            if (!ReadMarkerMenuWatchEntry(markers, out DialogGUIButton button, out string label, out bool enabled,
                    out string entryReason) || DialogGuiButtonOptionSelectedMethod == null)
            {
                RejectFarWatch(TestCommandFarWatch.MarkerEntryMissingReason, "index=" + indexText);
                return;
            }
            ParsekLog.Info(Tag, $"farwatch marker entry index={indexText} recId={recId ?? "(none)"} label={label ?? "(none)"} "
                + $"enabled={enabled} reason={(string.IsNullOrEmpty(entryReason) ? "(none)" : entryReason)}");
            string refusal = TestCommandFarWatch.MarkerEntryRefusal(enabled, label, entryReason);
            if (refusal != null)
            {
                RejectFarWatch(refusal, "index=" + indexText);
                return;
            }
            int watchedBefore = flight.WatchedRecordingIndex;
            DialogGuiButtonOptionSelectedMethod.Invoke(button, null);
            int watchedAfter = flight.WatchedRecordingIndex;
            ParsekLog.Info(Tag, $"farwatch marker watch pressed index={indexText} label={label ?? "(none)"} "
                + $"watched={watchedBefore.ToString(CultureInfo.InvariantCulture)}->{watchedAfter.ToString(CultureInfo.InvariantCulture)} "
                + $"farState={fw.State} menuOpen={(markers.GhostMarkerMenuRecordingIndex >= 0)}");
            List<KeyValuePair<string, string>> payload = TestCommandFarWatch.BuildMarkerMenuPayload(
                index, recId, ghostName, label, enabled, entryReason);
            payload.Add(new KeyValuePair<string, string>("watchedBefore", watchedBefore.ToString(CultureInfo.InvariantCulture)));
            payload.Add(new KeyValuePair<string, string>("watchedAfter", watchedAfter.ToString(CultureInfo.InvariantCulture)));
            payload.Add(new KeyValuePair<string, string>("state", fw.State.ToString()));
            SetExecResult("OK", payload, null);
        }

        // OrbitRendererBase.objectNode_OnClick(MapNode, Mouse.Buttons): the stock map icon's
        // click. GhostIconClickPatch's Prefix is patched into it, so invoking it runs the
        // player's left click from the patch's own gates on.
        private static readonly System.Reflection.MethodInfo OrbitRendererObjectNodeOnClickMethod =
            AccessTools.Method(typeof(OrbitRendererBase), "objectNode_OnClick");

        /// <summary>
        /// <c>op=iconmenu</c>: the ghost icon menu (Focus / Set As Target / Watch), opened by a
        /// left click on the stock map icon of the ghost's map vessel. The click is the icon's
        /// own handler, <c>OrbitRendererBase.objectNode_OnClick</c> with the left button, so the
        /// Harmony prefix <c>GhostIconClickPatch</c> takes it as it takes the player's click
        /// (only the pointer hit test is left out). Single-phase: the menu opens inside the call.
        /// </summary>
        private void FarWatchOpenIconMenu(int index, string treeId)
        {
            string indexText = index.ToString(CultureInfo.InvariantCulture);
            if (!MapView.MapIsEnabled)
            {
                RejectFarWatch(TestCommandFarWatch.MapClosedReason, "index=" + indexText);
                return;
            }
            if (!GhostMapPresence.TryGetGhostMapVesselForRecording(index, out Vessel ghost) || ghost == null)
            {
                RejectFarWatch(TestCommandFarWatch.IconMapVesselMissingReason, "index=" + indexText);
                return;
            }
            OrbitRendererBase renderer = ghost.orbitRenderer;
            if (renderer == null || OrbitRendererObjectNodeOnClickMethod == null)
            {
                RejectFarWatch(TestCommandFarWatch.IconClickMissingReason, "index=" + indexText
                    + " renderer=" + (renderer != null) + " method=" + (OrbitRendererObjectNodeOnClickMethod != null));
                return;
            }
            // [ERS-exempt] - row index, the icon menu's own key.
            string recId = PlaybackRows.All[index]?.RecordingId;
            ParsekLog.Info(Tag, $"farwatch icon menu requested index={indexText} recId={recId ?? "(none)"} "
                + $"tree={treeId ?? string.Empty} pid={ghost.persistentId.ToString(CultureInfo.InvariantCulture)} "
                + $"ghost='{ghost.vesselName ?? "(none)"}' mapObject={ghost.mapObject != null} "
                + $"open={Parsek.Patches.GhostIconClickPatch.CurrentGhostMenuRecordingIndex.ToString(CultureInfo.InvariantCulture)}");
            try
            {
                OrbitRendererObjectNodeOnClickMethod.Invoke(renderer, new object[] { null, Mouse.Buttons.Left });
            }
            catch (Exception ex)
            {
                Exception inner = ex.InnerException ?? ex;
                ParsekLog.Warn(Tag, $"farwatch icon click threw: {inner.GetType().Name}: {inner.Message}");
                RejectFarWatch(TestCommandFarWatch.IconMenuNotOpenedReason, "index=" + indexText + " threw=" + inner.GetType().Name);
                return;
            }
            int openFor = Parsek.Patches.GhostIconClickPatch.CurrentGhostMenuRecordingIndex;
            if (openFor != index)
            {
                ParsekLog.Warn(Tag, $"farwatch icon menu error reason={TestCommandFarWatch.IconMenuNotOpenedReason} "
                    + $"index={indexText} open={openFor.ToString(CultureInfo.InvariantCulture)}");
                RejectFarWatch(TestCommandFarWatch.IconMenuNotOpenedReason, "index=" + indexText);
                return;
            }
            ReadIconMenuWatchEntry(out DialogGUIButton _, out string label, out bool enabled, out string entryReason);
            ParsekLog.Info(Tag, $"farwatch icon menu opened index={indexText} recId={recId ?? "(none)"} "
                + $"ghost='{ghost.vesselName ?? "(none)"}' label={label ?? "(none)"} enabled={enabled} "
                + $"reason={(string.IsNullOrEmpty(entryReason) ? "(none)" : entryReason)}");
            SetExecResult("OK", TestCommandFarWatch.BuildMarkerMenuPayload(
                index, recId, ghost.vesselName, label, enabled, entryReason), null);
        }

        /// <summary>
        /// The open icon menu's Watch entry as the live button draws it (the marker menu's
        /// reading: label function, interactable condition, the tooltip the label refreshes).
        /// </summary>
        private static bool ReadIconMenuWatchEntry(out DialogGUIButton button, out string label,
            out bool enabled, out string reason)
        {
            button = Parsek.Patches.GhostIconClickPatch.CurrentGhostMenuWatchButton;
            label = null;
            enabled = false;
            reason = null;
            if (button == null)
                return false;
            try
            {
                label = button.GetString != null ? button.GetString() : button.OptionText;
                enabled = button.OptionInteractableCondition == null || button.OptionInteractableCondition();
            }
            catch (Exception ex)
            {
                ParsekLog.Warn(Tag, $"farwatch icon entry read threw: {ex.GetType().Name}: {ex.Message}");
                return false;
            }
            reason = button.tooltipText;
            return true;
        }

        /// <summary>
        /// <c>op=iconwatch</c>: the open ghost icon menu's Watch entry, pressed through the live
        /// button's own callback (the menu's press body, <c>HandleWatchRequest</c> via "icon
        /// menu", then stock's dismiss on select). Single-phase, like <c>op=markerwatch</c>.
        /// </summary>
        private void FarWatchPressIconWatch(ParsekFlight flight, FarWatchController fw)
        {
            int index = Parsek.Patches.GhostIconClickPatch.CurrentGhostMenuRecordingIndex;
            if (index < 0)
            {
                RejectFarWatch(TestCommandFarWatch.IconMenuNotOpenReason, "open=-1");
                return;
            }
            string indexText = index.ToString(CultureInfo.InvariantCulture);
            if (!ReadIconMenuWatchEntry(out DialogGUIButton button, out string label, out bool enabled,
                    out string entryReason) || DialogGuiButtonOptionSelectedMethod == null)
            {
                RejectFarWatch(TestCommandFarWatch.IconEntryMissingReason, "index=" + indexText);
                return;
            }
            ParsekLog.Info(Tag, $"farwatch icon entry index={indexText} label={label ?? "(none)"} "
                + $"enabled={enabled} reason={(string.IsNullOrEmpty(entryReason) ? "(none)" : entryReason)}");
            string refusal = TestCommandFarWatch.IconEntryRefusal(enabled, label, entryReason);
            if (refusal != null)
            {
                RejectFarWatch(refusal, "index=" + indexText);
                return;
            }
            int watchedBefore = flight.WatchedRecordingIndex;
            DialogGuiButtonOptionSelectedMethod.Invoke(button, null);
            int watchedAfter = flight.WatchedRecordingIndex;
            int openAfter = Parsek.Patches.GhostIconClickPatch.CurrentGhostMenuRecordingIndex;
            ParsekLog.Info(Tag, $"farwatch icon watch pressed index={indexText} label={label ?? "(none)"} "
                + $"watched={watchedBefore.ToString(CultureInfo.InvariantCulture)}->{watchedAfter.ToString(CultureInfo.InvariantCulture)} "
                + $"farState={fw.State} menuOpen={(openAfter >= 0)}");
            // [ERS-exempt] - row index, the icon menu's own key.
            string recId = index < PlaybackRows.All.Count
                ? PlaybackRows.All[index]?.RecordingId : null;
            List<KeyValuePair<string, string>> payload = TestCommandFarWatch.BuildMarkerMenuPayload(
                index, recId, null, label, enabled, entryReason);
            payload.Add(new KeyValuePair<string, string>("watchedBefore", watchedBefore.ToString(CultureInfo.InvariantCulture)));
            payload.Add(new KeyValuePair<string, string>("watchedAfter", watchedAfter.ToString(CultureInfo.InvariantCulture)));
            payload.Add(new KeyValuePair<string, string>("state", fw.State.ToString()));
            SetExecResult("OK", payload, null);
        }

        /// <summary>
        /// <c>op=pausemenu</c>: stock's pause menu opened through <c>PauseMenu.Display()</c> (the
        /// far watch's draw postfix wraps its buttons), the named button found by its label key
        /// and its interactable condition read. Without press the menu closes again (when this
        /// op opened it) and the answer is at once. With press the button's own
        /// <c>onOptionSelected</c> runs (the click body: during a far watch the wrapped one closes
        /// the menu and ends the watch, then stock's button runs, 9.3); a scene exit answers once
        /// its scene settled, any other button at once.
        /// </summary>
        private void FarWatchPauseMenu(FarWatchController fw, string buttonName, bool press)
        {
            if (!PauseMenu.exists)
            {
                RejectFarWatch(TestCommandFarWatch.NoPauseMenuReason, "button=" + buttonName);
                return;
            }
            bool wasOpen = PauseMenu.isOpen;
            if (!wasOpen)
                PauseMenu.Display();
            if (!TryFindPauseMenuButton(buttonName, out DialogGUIButton button, out int labelIndex))
            {
                if (!wasOpen) ClosePauseMenuQuietly();
                RejectFarWatch(TestCommandFarWatch.PauseMenuButtonMissingReason,
                    "button=" + buttonName + " wasOpen=" + wasOpen);
                return;
            }
            bool interactable;
            try
            {
                interactable = button.OptionInteractableCondition == null || button.OptionInteractableCondition();
            }
            catch (Exception ex)
            {
                ParsekLog.Warn(Tag, $"farwatch pausemenu interactable read threw: {ex.GetType().Name}: {ex.Message}");
                interactable = false;
            }
            FarWatchState state = fw.State;
            string labelIndexText = labelIndex.ToString(CultureInfo.InvariantCulture);
            ParsekLog.Info(Tag, $"farwatch pausemenu button={buttonName} labelIndex={labelIndexText} "
                + $"label=\"{button.OptionText ?? "(none)"}\" interactable={interactable} farWatch={state} "
                + $"press={press} wasOpen={wasOpen} tooltip=\"{button.tooltipText ?? string.Empty}\"");
            if (!press)
            {
                if (!wasOpen) ClosePauseMenuQuietly();
                SetExecResult("OK", TestCommandFarWatch.BuildPauseMenuPayload(buttonName, labelIndex, interactable,
                    state, false), null);
                return;
            }
            if (!interactable)
            {
                if (!wasOpen) ClosePauseMenuQuietly();
                RejectFarWatch(TestCommandFarWatch.PauseMenuButtonDisabledReason,
                    "button=" + buttonName + " farWatch=" + state);
                return;
            }
            bool awaitsScene = TestCommandFarWatch.TryGetPauseMenuDestination(buttonName, out TestCommandScene destination);
            button.onOptionSelected?.Invoke();
            ParsekLog.Info(Tag, $"farwatch pausemenu press button={buttonName} labelIndex={labelIndexText} "
                + $"farWatchBefore={state} farWatchAfter={fw.State} menuOpen={PauseMenu.isOpen} "
                + $"awaitScene={(awaitsScene ? destination.ToString() : "none")}");
            if (!awaitsScene)
            {
                SetExecResult("OK", TestCommandFarWatch.BuildPauseMenuPayload(buttonName, labelIndex, interactable,
                    state, true), null);
                return;
            }
            farWatchPendingOp = FarWatchOp.PauseMenu;
            farWatchPauseMenuButton = buttonName;
            farWatchPauseMenuLabelIndex = labelIndex;
            farWatchPauseMenuStateAtPress = state;
            farWatchPauseMenuDestination = destination;
            farWatchPauseMenuDestinationFrame = -1;
            SetExecResult(PendingVerdict, null, null);
        }

        private void TryCompleteFarWatchPauseMenu(double elapsed)
        {
            TestCommandScene scene = MapScene(HighLogic.LoadedScene);
            if (scene == farWatchPauseMenuDestination)
            {
                if (farWatchPauseMenuDestinationFrame < 0)
                    farWatchPauseMenuDestinationFrame = UnityEngine.Time.frameCount;
            }
            else
            {
                farWatchPauseMenuDestinationFrame = -1;
            }
            int frames = farWatchPauseMenuDestinationFrame < 0 ? 0 : UnityEngine.Time.frameCount - farWatchPauseMenuDestinationFrame;
            double budget = DeferralBudget.BudgetSeconds(TestCommandFarWatch.Verb);
            FarWatchCompletionDecision d = TestCommandFarWatch.DecidePauseMenuPressCompletion(
                farWatchPauseMenuDestination, scene, frames, elapsed, budget);
            if (d == FarWatchCompletionDecision.KeepWaiting)
                return;

            string id = completionId; long seq = completionSeq; string verb = completionVerb;
            string buttonName = farWatchPauseMenuButton;
            int labelIndex = farWatchPauseMenuLabelIndex;
            FarWatchState stateAtPress = farWatchPauseMenuStateAtPress;
            TestCommandScene destination = farWatchPauseMenuDestination;
            ClearTwoPhase();
            farWatchPauseMenuButton = null;
            farWatchPauseMenuLabelIndex = -1;
            farWatchPauseMenuDestinationFrame = -1;
            string elapsedText = elapsed.ToString("F1", CultureInfo.InvariantCulture);
            if (d == FarWatchCompletionDecision.CompleteOk)
            {
                List<KeyValuePair<string, string>> payload = TestCommandFarWatch.BuildPauseMenuPayload(
                    buttonName, labelIndex, true, stateAtPress, true);
                payload.Add(new KeyValuePair<string, string>("scene", scene.ToString()));
                ParsekLog.Info(Tag, $"farwatch pausemenu complete button={buttonName} scene={scene} "
                    + $"farWatchAtPress={stateAtPress} elapsed={elapsedText}s");
                EmitExecutedTerminal(id, seq, verb, "OK", payload, null, dequeueHead: true);
                return;
            }
            TestCommandDiagnostics.Timeout(id, verb, elapsed, TestCommandFarWatch.PauseMenuTimeoutReason);
            ParsekLog.Error(Tag, $"farwatch pausemenu timeout button={buttonName} destination={destination} "
                + $"scene={scene} elapsed={elapsedText}s");
            EmitExecutedTerminal(id, seq, verb, "ERROR", null, TestCommandFarWatch.PauseMenuTimeoutReason, dequeueHead: true);
        }

        /// <summary>
        /// The open pause menu's button named <paramref name="buttonName"/>: the dialog stock's
        /// <c>Display</c> spawned (private <c>fetch.dialog</c>), walked to the first
        /// <c>DialogGUIButton</c> whose label carries that button's label key.
        /// </summary>
        private static bool TryFindPauseMenuButton(string buttonName, out DialogGUIButton button, out int labelIndex)
        {
            button = null;
            labelIndex = -1;
            PauseMenu menu = Traverse.Create(typeof(PauseMenu)).Field("fetch").GetValue<PauseMenu>();
            PopupDialog dialog = menu != null ? Traverse.Create(menu).Field("dialog").GetValue<PopupDialog>() : null;
            DialogGUIBase[] options = dialog != null && dialog.dialogToDisplay != null
                ? dialog.dialogToDisplay.Options : null;
            if (options == null)
                return false;
            string[] labels = FarWatchPauseMenuButtons.ResolveLabels();
            for (int i = 0; i < options.Length; i++)
            {
                button = FindPauseMenuButton(options[i], labels, buttonName, 0, out labelIndex);
                if (button != null)
                    return true;
            }
            return false;
        }

        private static DialogGUIButton FindPauseMenuButton(DialogGUIBase node, string[] labels, string buttonName,
            int depth, out int labelIndex)
        {
            labelIndex = -1;
            if (node == null || depth > 8)
                return null;
            var b = node as DialogGUIButton;
            if (b != null)
            {
                int idx = FarWatchPauseMenuButtons.IndexOfLabel(b.OptionText, labels);
                if (TestCommandFarWatch.IsPauseMenuButtonLabelIndex(buttonName, idx))
                {
                    labelIndex = idx;
                    return b;
                }
            }
            if (node.children == null)
                return null;
            for (int k = 0; k < node.children.Count; k++)
            {
                DialogGUIButton found = FindPauseMenuButton(node.children[k], labels, buttonName, depth + 1, out labelIndex);
                if (found != null)
                    return found;
            }
            return null;
        }

        private static void ClosePauseMenuQuietly()
        {
            try
            {
                if (PauseMenu.exists && PauseMenu.isOpen)
                    PauseMenu.Close();
            }
            catch (Exception ex)
            {
                ParsekLog.Warn(Tag, $"farwatch pausemenu close threw: {ex.GetType().Name}: {ex.Message}");
            }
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
