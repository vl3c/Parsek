using System;
using System.Collections.Generic;
using Parsek.Logistics;
using UnityEngine;

namespace Parsek
{
    // The interact column and the mission action buttons: Re-Fly, Go To, Watch, Rewind / Forward, the collapse caret, Watch and Warp To with their disabled reasons, the warp confirmation and the watch target resolution.
    internal partial class MissionsWindowUI
    {
        // ---- the Interact column's cells ----
        //
        // Each draws ONE margin-0 container of exactly ColW_Interact (the header's cell is the
        // same width with the same zero horizontal margin, so the column's right edge and the
        // data columns left of it line up with the header), the inset, its buttons, and a
        // FlexibleSpace. A row draws exactly one of them.

        private void BeginInteractCell()
        {
            GUILayout.BeginHorizontal(KeptGUILayout.Width(ColW_Interact));
            GUILayout.Space(InteractCellInset);
        }

        private static void EndInteractCell()
        {
            GUILayout.FlexibleSpace();
            GUILayout.EndHorizontal();
        }

        private void DrawInteractBlank()
        {
            BeginInteractCell();
            EndInteractCell();
        }

        // Fly + Seal for an unfinished flight or a safely ended ship, drawn by the Recordings
        // tab's own Re-Fly cell at the Interact geometry: the pair spans one single button width.
        private void DrawInteractReFly(Recording rec, int committedIndex)
        {
            BeginInteractCell();
            ParsekWindowSet.Of(parentUI).GetRecordingsTableUI().DrawReFlyColumnCell(
                rec, committedIndex, Planetarium.GetUniversalTime(), InteractButtonWidth, 0f);
            EndInteractCell();
        }

        // The Docked partner row's "Go to": opens the Missions tab on the partner's mission
        // through the same call the Timeline's GoTo makes (the Recordings window opens itself on
        // the Missions tab and delegates the scroll to RevealMissionForRecording, which only
        // QUEUES the expand of a collapsed target, so a mid-frame click is safe). Blank when there is
        // nothing to go to.
        private void DrawInteractGoTo(Mission mission, string goToRecordingId,
            string partnerMission, string partnerText, string branchPointId)
        {
            BeginInteractCell();
            if (!string.IsNullOrEmpty(goToRecordingId)
                && GUILayout.Button(
                    new GUIContent("Go to",
                        MissionPresentation.BuildPartnerGoToTooltip(partnerMission, partnerText)),
                    interactButtonStyle, KeptGUILayout.Width(InteractButtonWidth)))
            {
                ParsekLog.Info("UI",
                    $"Mission partner GoTo: mission='{mission?.Name}' " +
                    $"recording={goToRecordingId} partnerMission='{partnerMission ?? "<unresolved>"}' " +
                    $"bp={branchPointId ?? "<none>"}");
                ParsekWindowSet.Of(parentUI).GetRecordingsTableUI().ShowMissionForRecording(goToRecordingId);
            }
            EndInteractCell();
        }

        // A mission's first line: Watch alone, at the single width.
        private void DrawInteractWatch(Mission mission, MissionThroughLineView view)
        {
            BeginInteractCell();
            DrawMissionWatchButton(mission, view, InteractButtonWidth, interactButtonStyle);
            EndInteractCell();
        }

        // A mission's second line: Rewind or Forward at the single width, under Watch, when one
        // applies to the mission's root (launch) recording. When neither applies the same
        // button-sized rect is reserved (GetRect draws nothing and takes no control id), so the
        // line keeps its height and the column its alignment in every state.
        // [ERS-exempt] reason: the rewind/forward path is keyed on the RAW committed index (it
        // takes a committed index + recording and resolves the rewind owner / save by
        // identity), not the ERS index; same rationale as the watch button.
        private void DrawInteractRewindForward(MissionThroughLineView view)
        {
            var rewindCommitted = RecordingStore.CommittedRecordings;
            int rootIdx = ResolveMissionRootRecordingIndex(view, rewindCommitted);
            Recording rootRec = rootIdx >= 0 ? rewindCommitted[rootIdx] : null;
            double now = Planetarium.GetUniversalTime();
            RecordingsTableUI table = ParsekWindowSet.Of(parentUI).GetRecordingsTableUI();

            BeginInteractCell();
            if (RecordingsTableUI.MissionRewindForwardVisible(rootRec, now))
                table.DrawMissionRewindForwardButton(rootRec, rootIdx, now, parentUI.Flight,
                    InteractButtonWidth, interactButtonStyle);
            else
                GUILayoutUtility.GetRect(InteractReservedSlotContent, interactButtonStyle,
                    KeptGUILayout.Width(InteractButtonWidth));
            EndInteractCell();
        }

        // Line 2 of the # column: the mission's collapse caret, a clickable glyph under the index
        // number (down while the mission's rows show, right while they are hidden; the hover says
        // which). `collapsed` is the value the draw loop latched before the bar drew, so the
        // glyph matches the rows this pass draws; the click writes Mission.Collapsed and takes
        // effect next frame. Drawn in both modes and in every state, so the control count is the
        // same on the Layout and Repaint passes.
        private void DrawMissionCollapseCaret(Mission mission, bool collapsed)
        {
            GUIContent content = collapsed ? MissionCaretCollapsedContent : MissionCaretExpandedContent;
            if (GUILayout.Button(content, missionCaretStyle,
                    GUILayout.Width(ColW_Index), GUILayout.MinHeight(CompositionRowMinHeight)))
            {
                bool nowCollapsed = !collapsed;
                mission.Collapsed = nowCollapsed;
                ParsekLog.Info("Mission", $"Mission '{mission.Name}' collapsed={nowCollapsed}");
            }
        }

        // Watch button: follows the whole mission (its currently-watchable member ghost), in
        // flight only. Mirrors the recordings-window Watch button but mission-scoped - it picks
        // the mission's live member and enters watch on it; for a looping mission the engine's
        // unit handoff then carries the camera across stages as the shared clock advances. "W*"
        // when already watching one of this mission's members.
        private void DrawMissionWatchButton(Mission mission, MissionThroughLineView view,
            float width, GUIStyle style)
        {
            if (!parentUI.InFlightMode || parentUI.Flight == null)
            {
                // At the Space Center the same button is the mission's Rewatch
                // (design-mission-rewatch.md 2, owner 2026-12-01 10:42Z).
                if (HighLogic.LoadedScene == GameScenes.SPACECENTER)
                {
                    DrawMissionRewatchButton(mission, width, style);
                    return;
                }
                // Keep the column width stable elsewhere (greyed placeholder).
                GUI.enabled = false;
                GUILayout.Button("Watch", style, KeptGUILayout.Width(width));
                DisabledHoverEcho.CarryLastControl(false, MissionWatchDisabledReason(false, false));
                GUI.enabled = true;
                return;
            }

            // The rewatched mission's button in the visit's flight is a plain Watch for the
            // mission's vessels, never W* and never an exit (owner ruling 2026-12-01 15:34Z:
            // only the pause menu leaves a rewatch). Other missions' buttons are greyed by the far
            // watch's mission-only refusal ("Not available while rewatching").
            bool rewatchedMission = RewatchHooks.CallIsWatchingMission(mission?.TreeId);

            var flight = parentUI.Flight;
            // [ERS-exempt] reason: the watch path feeds ghost-engine APIs (HasActiveGhost /
            // IsGhostOnWatchableBody / IsGhostWatchableAtRange / WatchedRecordingIndex /
            // EnterWatchMode) that are keyed on the RAW committed index, not the ERS index
            // (which shifts after a Re-Fly supersede). Same rationale as TimelineWindowUI. The
            // rows of further ships follow the committed ones (PickMissionShipTarget).
            var committed = RecordingStore.CommittedRecordings;
            int watchTarget = ResolveMissionWatchTarget(mission, view, committed, flight,
                out bool isWatchingThisMission, out string farRefusal);

            if (rewatchedMission)
                isWatchingThisMission = false;
            bool canWatch = watchTarget >= 0 || isWatchingThisMission;
            GUI.enabled = canWatch;
            string label = isWatchingThisMission ? "W*" : "Watch";
            bool missionWatchClicked = GUILayout.Button(label, style, KeptGUILayout.Width(width));
            DisabledHoverEcho.CarryLastControl(canWatch, MissionWatchDisabledReason(true, canWatch, farRefusal));
            if (missionWatchClicked)
                PressMissionWatch(mission, watchTarget, isWatchingThisMission, flight, rewatchedMission);
            GUI.enabled = true;
        }

        /// <summary>
        /// The mission's Watch button at the Space Center: labelled Rewatch, enabled by the
        /// rewatch entry gate (design-mission-rewatch.md 5.1), the first failing reason as its
        /// hover; a click opens the Rewatch confirmation (owner ruling 2026-12-01 16:48Z), whose
        /// Rewatch button asks the session to start (the start itself runs from the next Update).
        /// </summary>
        private void DrawMissionRewatchButton(Mission mission, float width, GUIStyle style)
        {
            RewatchEntryVerdict verdict = RewatchHooks.CallEvaluateEntry(mission?.TreeId);
            GUI.enabled = verdict.Allowed;
            bool clicked = GUILayout.Button("Rewatch", style, KeptGUILayout.Width(width));
            DisabledHoverEcho.CarryLastControl(verdict.Allowed, verdict.Hover ?? string.Empty);
            if (clicked && verdict.Allowed)
                ShowMissionRewatchConfirmation(mission);
            GUI.enabled = true;
        }

        // The Rewatch confirmation (owner ruling 2026-12-01 16:48Z: a rewatch takes time to
        // load and set up, so the player confirms it, which also keeps a misclick from starting
        // one). Only the row's button opens it; the seam's `Rewatch op=start` calls
        // PressMissionRewatch directly and never sees it.
        internal const string RewatchConfirmDialogName = "ParsekMissionRewatchConfirm";
        internal const string RewatchConfirmTitle = "Confirm: Rewatch Mission";
        internal const string RewatchConfirmButton = "Rewatch";
        internal const string RewatchConfirmCancelButton = "Cancel";
        private const string RewatchLogTag = "Rewatch";

        /// <summary>
        /// The Rewatch confirmation's body, the owner's wording (2026-12-01 16:52Z) with the
        /// mission's name filled in. Pure for unit testing.
        /// </summary>
        internal static string BuildMissionRewatchConfirmMessage(string missionName)
        {
            string name = string.IsNullOrEmpty(missionName) ? "this mission" : "\"" + missionName + "\"";
            return "Rewatch " + name + " from its launch?"
                + "\n\nThe game saves now, loads the launch and plays the mission back as a ghost."
                + " Leaving brings you back to current time with your save as it is now.";
        }

        /// <summary>
        /// The confirm press's gate re-check: the entry gate is read again when Rewatch is
        /// pressed, because the state can change while the dialog stands. True starts the
        /// rewatch; false gives the refusal for the log line (the same token and hover the
        /// greyed button shows). Pure for unit testing.
        /// </summary>
        internal static bool ShouldStartRewatchOnConfirm(RewatchEntryVerdict verdict, out string refusal)
        {
            if (verdict.Allowed)
            {
                refusal = null;
                return true;
            }
            refusal = "reason=" + verdict.Token + " hover='" + (verdict.Hover ?? string.Empty) + "'";
            return false;
        }

        private static void ShowMissionRewatchConfirmation(Mission mission)
        {
            string missionName = mission?.Name;
            string treeId = mission?.TreeId;
            ParsekLog.Info(RewatchLogTag,
                $"Confirm dialog shown mission='{missionName}' tree={treeId}");
            var capturedMission = mission;
            PopupDialog.SpawnPopupDialog(
                new Vector2(0.5f, 0.5f), new Vector2(0.5f, 0.5f),
                new MultiOptionDialog(
                    RewatchConfirmDialogName,
                    BuildMissionRewatchConfirmMessage(missionName),
                    RewatchConfirmTitle,
                    HighLogic.UISkin,
                    new DialogGUIButton(RewatchConfirmButton, () =>
                        ConfirmMissionRewatch(capturedMission)),
                    new DialogGUIButton(RewatchConfirmCancelButton, () =>
                        ParsekLog.Info(RewatchLogTag,
                            $"Confirm dialog cancelled mission='{missionName}' tree={treeId}"))
                ),
                false, HighLogic.UISkin);
        }

        // The confirm button's body, run inside the dialog's callback: the gate is read again,
        // then the press queues the start (RewatchSession.RequestStart's field is read by the
        // scenario's Update, not reset by any window draw, so a callback may set it).
        internal static void ConfirmMissionRewatch(Mission mission)
        {
            RewatchEntryVerdict verdict = RewatchHooks.CallEvaluateEntry(mission?.TreeId);
            if (!ShouldStartRewatchOnConfirm(verdict, out string refusal))
            {
                ParsekLog.Info(RewatchLogTag,
                    $"Confirm dialog confirmed but the entry gate now refuses mission='{mission?.Name}' "
                    + $"tree={mission?.TreeId} {refusal}");
                return;
            }
            ParsekLog.Info(RewatchLogTag,
                $"Confirm dialog confirmed mission='{mission?.Name}' tree={mission?.TreeId}");
            PressMissionRewatch(mission);
        }

        /// <summary>
        /// The Rewatch press (the confirm dialog's Rewatch button and the seam's
        /// <c>Rewatch op=start</c>, which bypasses the dialog): queue the start.
        /// </summary>
        internal static void PressMissionRewatch(Mission mission)
        {
            ParsekLog.Info("Mission", $"Rewatch pressed for mission '{mission?.Name}' tree={mission?.TreeId}");
            RewatchHooks.CallRequestStart(mission?.TreeId);
        }


        /// <summary>The mission Watch button's click body (the row's and the seam's press).</summary>
        internal static void PressMissionWatch(Mission mission, int watchTarget, bool isWatchingThisMission,
            ParsekFlight flight, bool rewatchedMission = false)
        {
            switch (RewatchMissionOnly.DecideMissionWatchPress(rewatchedMission, isWatchingThisMission,
                watchTarget, flight.WatchedRecordingIndex))
            {
                case RewatchMissionOnly.MissionWatchPress.Exit:
                    flight.ExitWatchMode(endReason: WatchEndWarp.ReasonPlayerStop);
                    ParsekLog.Info("Mission", $"Watch exited for mission '{mission.Name}'");
                    break;
                case RewatchMissionOnly.MissionWatchPress.Enter:
                    flight.EnterWatchMode(watchTarget);
                    ParsekLog.Info("Mission",
                        $"Watch entered for mission '{mission.Name}' on member recording #{watchTarget}"
                        + (rewatchedMission ? " (the rewatched mission)" : ""));
                    break;
                default:
                    if (rewatchedMission)
                        ParsekLog.Info(RewatchLogTag, $"Watch pressed for the rewatched mission '{mission.Name}': " +
                            $"already on rec=#{flight.WatchedRecordingIndex}, nothing to do (only the pause menu leaves)");
                    break;
            }
        }

        /// <summary>
        /// The mission Watch button's state for the mission whose row shows a tree, read the way the row
        /// reads it (the seam's <c>FarWatch op=start via=missions</c>, design-far-watch.md 12.2):
        /// the target, whether a member is watched, the greyed button's reason. Null mission when
        /// the tree has none.
        /// </summary>
        internal int ResolveMissionWatchTargetForTree(string treeId, ParsekFlight flight, out Mission mission,
            out bool isWatchingThisMission, out string farRefusal)
        {
            isWatchingThisMission = false;
            farRefusal = null;
            mission = MissionFlight.RowOfTree(treeId);
            RecordingTree tree = FindTree(RecordingStore.CommittedTrees, MissionFlight.TreeIdOf(mission));
            if (mission == null || tree == null || flight == null)
                return -1;
            var (_, view) = GetMissionView(tree);
            return ResolveMissionWatchTarget(mission, view, RecordingStore.CommittedRecordings, flight,
                out isWatchingThisMission, out farRefusal);
        }

        /// <summary>The route Watch button's state, read in flight (the Logistics window greys
        /// it outside flight without asking). Lives here, not in the Logistics window, so only
        /// the Missions window touches the flight controller.</summary>
        internal RouteWatchView ReadRouteWatchView(Route route)
        {
            ParsekFlight flight = parentUI.Flight;
            if (flight == null)
                return LogisticsRoutePresentation.DecideRouteWatch(false, false, false, -1, null);
            int target = ResolveRouteWatchTarget(route, flight,
                out bool watching, out bool anyGhost, out string farRefusal);
            return LogisticsRoutePresentation.DecideRouteWatch(true, anyGhost, watching, target, farRefusal);
        }

        /// <summary>A press of the route Watch: the mission Watch's enter / exit over the
        /// route's target.</summary>
        internal void PressRouteWatch(Route route)
        {
            ParsekFlight flight = parentUI.Flight;
            if (flight == null || route == null)
                return;
            int target = ResolveRouteWatchTarget(route, flight,
                out bool watching, out _, out string farRefusal);
            string id = route.Id ?? string.Empty;
            string shortId = id.Length > 8 ? id.Substring(0, 8) : id;
            switch (RewatchMissionOnly.DecideMissionWatchPress(false, watching, target, flight.WatchedRecordingIndex))
            {
                case RewatchMissionOnly.MissionWatchPress.Exit:
                    flight.ExitWatchMode(endReason: WatchEndWarp.ReasonPlayerStop);
                    ParsekLog.Info("UI", $"Logistics: route watch stop pressed route={shortId} '{route.Name}'");
                    break;
                case RewatchMissionOnly.MissionWatchPress.Enter:
                    flight.EnterWatchMode(target);
                    ParsekLog.Info("UI",
                        $"Logistics: route watch entered route={shortId} '{route.Name}' on recording #{target}");
                    break;
                default:
                    ParsekLog.Info("UI",
                        $"Logistics: route watch pressed but nothing to watch route={shortId} " +
                        $"reason='{farRefusal ?? string.Empty}'");
                    break;
            }
        }

        /// <summary>
        /// The supply route Watch (the Logistics window's route detail, owner request
        /// 2026-12-12): a route's ghost is its route-owned backing mission's loop members
        /// (<see cref="RouteBackingMission.BuildMission"/>, the mission
        /// <see cref="RouteGhostDriverSelector"/> hands the engine), so the target is picked the
        /// way the mission Watch picks it, over the route's own interval selection.
        /// <paramref name="anyGhost"/> says whether a member ghost is in the scene at all (it
        /// picks the greyed reason). -1 when the route draws no ghost (paused, broken) or the
        /// tree is gone.
        /// </summary>
        internal int ResolveRouteWatchTarget(Route route, ParsekFlight flight,
            out bool isWatchingThisRoute, out bool anyGhost, out string farRefusal)
        {
            isWatchingThisRoute = false;
            anyGhost = false;
            farRefusal = null;
            if (route == null || flight == null || !RouteStatusPolicy.GhostDriving(route.Status))
                return -1;
            // [ERS-exempt] reason: as the mission Watch, the ghost-engine APIs are keyed on the
            // RAW committed index.
            IReadOnlyList<Recording> committed = RecordingStore.CommittedRecordings;
            RecordingTree tree = FindTree(RecordingStore.CommittedTrees, route.BackingMissionTreeId);
            if (committed == null || tree == null)
                return -1;
            Mission backing = RouteBackingMission.BuildMission(route, Planetarium.GetUniversalTime());
            if (backing == null)
                return -1;
            var (_, view) = GetMissionView(tree);
            if (view == null)
                return -1;
            var windows = ComputeRouteWatchMemberWindows(
                backing, view, GetCompositionRoots(tree), committed, GetCountingIndex(committed));
            int target = PickMissionWatchTarget(committed.Count, windows.ContainsKey, flight.WatchedRecordingIndex,
                flight.HasActiveGhost, flight.IsGhostOnWatchableBody, flight.IsGhostWatchableAtRange,
                out isWatchingThisRoute, out anyGhost, out farRefusal);
            // The recorded ship may stay home while others fly.
            for (int i = committed.Count; !anyGhost && i < PlaybackRows.All.Count; i++)
                anyGhost = windows.ContainsKey(PlaybackRows.RecordedIndexOf(i)) && flight.HasActiveGhost(i);
            return PickShipTarget(target, committed.Count, windows.ContainsKey, flight,
                ref isWatchingThisRoute, ref farRefusal);
        }

        /// <summary>
        /// The route Watch's candidate members: the route-owned backing mission's trimmed
        /// member windows, clipped at its span floor (a mining start) the way
        /// <see cref="MissionLoopUnitBuilder"/> clips the loop unit it draws, so a member that
        /// ends before the floor (the launch of a mining-start route) is never a target, nor a
        /// recording the route hides (<see cref="Mission.RouteHiddenRecordingIds"/>).
        /// <paramref name="countingIndexById"/> is <see cref="MissionCountingFlight.BuildIndexById"/>. Pure.
        /// </summary>
        internal static Dictionary<int, GhostPlaybackLogic.LoopUnit.MemberWindow> ComputeRouteWatchMemberWindows(
            Mission backing, MissionThroughLineView view, List<MissionCompositionNode> compRoots,
            IReadOnlyList<Recording> committed, Dictionary<string, int> countingIndexById)
        {
            return MissionMemberWindows.ComputeTrimmedMemberWindows(
                view, compRoots, committed, backing.ExcludedIntervalKeys,
                countingIndexById, out _, out _, backing.SpanStartFloorUT, backing.RouteHiddenRecordingIds);
        }

        /// <summary>
        /// Why a mission's "Watch" is greyed out. Watching parents the camera to a live
        /// ghost, so it needs a flight scene AND a ghost of this mission actually flying
        /// at the current moment. Pure for unit testing.
        /// </summary>
        internal static string MissionWatchDisabledReason(bool inFlightScene, bool canWatch, string farRefusal = null)
        {
            if (!inFlightScene)
                return "Watching only works while you are flying";
            if (canWatch)
                return string.Empty;
            // A member is flying past the near-watch range or at another body, and the far watch
            // refuses it (design-far-watch.md 12.2): its own reason, as on the W buttons.
            return string.IsNullOrEmpty(farRefusal) ? "Nothing from this mission is flying right now" : farRefusal;
        }

        /// <summary>
        /// Why a mission's "Warp to..." is greyed out. The button draws in every Advanced
        /// state (owner request 2026-10-01), so a mission that does not loop greys it too: the
        /// Loop toggle sits right under it, so "turn Loop on" is a fix the player can make,
        /// except on a route-bound tree, where a supply route owns the repeats and the toggle
        /// is gone. The button's own tooltip describes none of the gates, and they are reported
        /// in the order the player would have to fix them. Pure for unit testing.
        /// </summary>
        internal static string MissionWarpToDisabledReason(
            bool warpScene, bool looping, bool routeBound, bool unitBuilt, bool relaunchAhead, bool rewatching = false,
            bool kerbalOnLadder = false)
        {
            // A running rewatch comes first (design-mission-rewatch.md 2): the jump would move
            // the rewound world's clock under the visit.
            if (rewatching)
                return RewatchHooks.NotWhileRewatchingText;
            if (!warpScene)
                return "Warping works in flight or at the Space Center";
            if (!looping)
                return routeBound
                    ? "A supply route repeats this mission, not Loop"
                    : "Turn Loop on to warp to the next launch";
            if (!unitBuilt)
                return "This mission does not repeat on a schedule yet";
            if (!relaunchAhead)
                return "The next launch is not ahead of you";
            if (kerbalOnLadder)
                return ForwardJumpLadderGate.HoverText;
            return string.Empty;
        }

        // "Warp to..." button: fast-forwards the game clock to this mission's next faithful relaunch
        // (periodicity.NextRelaunchUT, the same UT the "Next launch" countdown targets) using the SAME
        // mechanism as the Recordings/Missions "Forward" button - an IN-PLACE forward jump (no scene
        // change) that lands RewindToLaunchLeadTimeSeconds (15 s) before the launch. In flight it
        // goes through ParsekFlight.FastForwardToEventUT (notifies the recorder, then
        // TimeJumpManager.ExecuteForwardJump); at the Space Center it calls ExecuteForwardJump
        // directly. A confirmation dialog precedes the jump (matching the Forward button). Drawn in
        // every Advanced state (the caller's gate); greyed unless the mission loops, an engine unit
        // was built, the next relaunch is in the future, and we are in a warp-capable scene
        // (flight or Space Center).
        private void DrawMissionWarpToWindowButton(Mission mission, MissionPeriodicityDisplay periodicity)
        {
            bool inFlight = parentUI.InFlightMode;
            bool warpScene = inFlight || HighLogic.LoadedScene == GameScenes.SPACECENTER;
            bool looping = mission != null && mission.LoopPlayback;
            bool routeBound = mission != null
                && RouteTreeGuard.RouteBindingForMission(mission, RecordingStore.CommittedTrees, out _);

            double now = periodicity.Solved ? periodicity.NowUT : Planetarium.GetUniversalTime();
            bool rewatching = RewatchHooks.CallIsRunning();
            bool kerbalOnLadder = inFlight && ForwardJumpLadderGate.KerbalOnLadderNow();
            bool actionable = warpScene && !rewatching && !kerbalOnLadder && ShouldEnableWarpToWindow(
                looping,
                periodicity.UnitBuilt,
                periodicity.NextRelaunchUT,
                now);
            // Reuse the ENABLE gate itself for the clock leg, with the two upstream legs pinned
            // true so only its clock + finiteness checks answer here. Re-deriving it as
            // `NextRelaunchUT > now` left the button greyed but SILENT through the last second
            // before every relaunch (the gate needs now + 1.0) and for a NaN/Inf relaunch UT.
            string disabledReason = MissionWarpToDisabledReason(
                warpScene, looping, routeBound, periodicity.UnitBuilt,
                ShouldEnableWarpToWindow(true, true, periodicity.NextRelaunchUT, now), rewatching,
                kerbalOnLadder);
            LogMissionWarpStateTransition(mission, actionable, disabledReason);

            GUI.enabled = actionable;
            bool warpToClicked = GUILayout.Button(
                new GUIContent("Warp to...", MissionPresentation.WarpToButtonTooltip),
                loopGridButtonStyle, KeptGUILayout.Width(LoopGridColumnBWidth));
            // WarpToButtonTooltip is the generic what-it-does sentence and stays attached
            // while the button is greyed, so the carrier resolves which gate actually closed.
            DisabledHoverEcho.CarryLastControl(actionable, disabledReason);
            if (warpToClicked)
                ShowMissionWarpToWindowConfirmation(mission, periodicity.NextRelaunchUT, inFlight);
            GUI.enabled = true;
        }

        private void LogMissionWarpStateTransition(Mission mission, bool actionable, string disabledReason)
        {
            if (mission == null || string.IsNullOrEmpty(mission.Id))
                return;
            string state = DescribeMissionWarpState(actionable, disabledReason);
            if (lastMissionWarpState.TryGetValue(mission.Id, out string previous)
                && string.Equals(previous, state, System.StringComparison.Ordinal))
                return;
            lastMissionWarpState[mission.Id] = state;
            ParsekLog.Verbose("Mission",
                $"Warp to... for '{mission.Name}' ({mission.Id}): {previous ?? "<first draw>"} -> {state}");
        }

        /// <summary>
        /// The "Warp to..." state the transition log keys on: "enabled", or "greyed: reason"
        /// (a greyed button always has a reason; the reason test pins that). Pure for unit
        /// testing.
        /// </summary>
        internal static string DescribeMissionWarpState(bool actionable, string disabledReason)
        {
            if (actionable)
                return "enabled";
            return "greyed: " + (string.IsNullOrEmpty(disabledReason) ? "<no reason>" : disabledReason);
        }

        // Confirmation dialog for the "Warp to..." button, then the in-place forward jump (the same
        // FF mechanism as the Forward button - NO scene change). On confirm: in flight ->
        // ParsekFlight.FastForwardToEventUT; at the Space Center -> a direct ExecuteForwardJump to
        // RewindToLaunchLeadTimeSeconds before the relaunch. now/lead are recomputed at confirm time.
        private void ShowMissionWarpToWindowConfirmation(Mission mission, double relaunchUT, bool inFlight)
        {
            var ic = System.Globalization.CultureInfo.InvariantCulture;
            string missionName = mission != null ? mission.Name : "mission";
            string label = string.Format(ic, "next launch of \"{0}\"", missionName);
            double previewNow = Planetarium.GetUniversalTime();
            double previewTarget = TimeJumpManager.ApplyJumpLead(relaunchUT, previewNow);
            JumpEnd preview = JumpAlarmStop.Preview(previewNow, previewTarget);
            string message = TimeJumpManager.LossWarningBeforeJump(preview.UT, runsAtSpaceCenter: false) + string.Format(ic,
                "Fast-forward to just before \"{0}\" next launch at {1}?\n\n{2}",
                missionName, KSPUtil.PrintDateCompact(relaunchUT, true),
                JumpAlarmStop.AdvanceSentence(preview, previewNow));

            var flight = parentUI.Flight;
            PopupDialog.SpawnPopupDialog(
                new Vector2(0.5f, 0.5f), new Vector2(0.5f, 0.5f),
                new MultiOptionDialog(
                    "ParsekMissionWarpToWindowConfirm",
                    message,
                    "Confirm: Warp to Launch",
                    HighLogic.UISkin,
                    new DialogGUIButton("Warp", () =>
                    {
                        // The click-block on the greyed button's predicate: a rewatch that
                        // started while the dialog stood refuses the jump.
                        if (RewatchHooks.CallIsRunning())
                        {
                            ParsekLog.Info(RewatchLogTag, "Mission Warp to refused for '" + missionName
                                + "': " + RewatchHooks.NotWhileRewatchingText);
                            return;
                        }
                        ParsekLog.Info("Mission", string.Format(ic,
                            "Warp to next window confirmed for '{0}': relaunchUT={1} inFlight={2}",
                            missionName, relaunchUT.ToString("R", ic), inFlight));
                        if (inFlight && flight != null)
                        {
                            flight.FastForwardToEventUT(relaunchUT, label);
                        }
                        else
                        {
                            // Space Center: advance the clock directly (no recorder notify needed).
                            double curUT = Planetarium.GetUniversalTime();
                            double target = TimeJumpManager.ApplyJumpLead(relaunchUT, curUT);
                            if (!TimeJumpManager.IsValidJump(curUT, target))
                            {
                                ParsekLog.Warn("Mission", string.Format(ic,
                                    "Warp to next window aborted (invalid jump): current={0:F1} target={1:F1} for {2}",
                                    curUT, target, label));
                                return;
                            }
                            JumpEnd end = JumpAlarmStop.ForJump("Mission Warp to", curUT, target);
                            if (end.AlarmDueNow)
                                return;
                            ParsekLog.Info("Mission", string.Format(ic,
                                "Warp to next window (KSC): jumping to UT={0:F1} for {1} (delta={2:F1}s, relaunchUT={3:F1})",
                                end.UT, label, end.UT - curUT, relaunchUT));
                            TimeJumpManager.ExecuteForwardJump(end.UT);
                            if (end.StopsAtAlarm)
                            {
                                JumpAlarmStop.AnnounceStop(end, curUT);
                                return;
                            }
                            ParsekLog.ScreenMessage(string.Format(ic,
                                "Fast-forwarded to {0} ({1})", label,
                                ParsekTimeFormat.FormatSpanShort(target - curUT)), 3f);
                        }
                    }),
                    new DialogGUIButton("Cancel", () =>
                        ParsekLog.Info("Mission", "Warp to next window cancelled"))
                ),
                false, HighLogic.UISkin);
        }

        /// <summary>
        /// Whether the per-mission "Warp to..." button is actionable: the mission must be looping,
        /// have a built engine loop unit, and have a next relaunch UT that is finite and strictly in
        /// the future (more than a second ahead, so an at-or-behind-now relaunch does not offer a
        /// no-op warp). Pure (the scene gate is applied by the caller). The actual warp is the same
        /// in-place forward fast-forward the Forward button uses.
        /// </summary>
        internal static bool ShouldEnableWarpToWindow(
            bool looping, bool unitBuilt, double nextRelaunchUT, double nowUT)
        {
            return looping
                && unitBuilt
                && !double.IsNaN(nextRelaunchUT)
                && !double.IsInfinity(nextRelaunchUT)
                && nextRelaunchUT > nowUT + 1.0;
        }

        // Picks the committed recording index to watch for a mission: the first watchable member
        // (active ghost, same body, in visual range) among the mission's included through-line
        // legs. Also reports whether the currently-watched recording is one of this mission's
        // members (for the "W*" toggle / exit). Returns -1 when nothing is watchable.
        private int ResolveMissionWatchTarget(Mission mission, MissionThroughLineView view,
            IReadOnlyList<Recording> committed, ParsekFlight flight, out bool isWatchingThisMission,
            out string farRefusal)
        {
            isWatchingThisMission = false;
            farRefusal = null;
            if (committed == null || view == null || flight == null)
                return -1;
            RecordingTree tree = FindTree(RecordingStore.CommittedTrees, MissionFlight.TreeIdOf(mission));
            if (tree == null)
                return -1;

            // The TRIMMED loop members keyed by committed index - the SAME set
            // MissionLoopUnitBuilder actually spawns - so a watch target (and the "watching this
            // mission" check) never picks a vessel that the interval-level trim dropped from the
            // loop.
            var windows = MissionMemberWindows.ComputeTrimmedMemberWindows(
                view, GetCompositionRoots(tree), committed, mission.ExcludedIntervalKeys,
                GetCountingIndex(committed), out _, out _);

            int target = PickMissionWatchTarget(committed.Count, windows.ContainsKey, flight.WatchedRecordingIndex,
                flight.HasActiveGhost, flight.IsGhostOnWatchableBody, flight.IsGhostWatchableAtRange,
                out isWatchingThisMission, out farRefusal);
            // A rewatch shows the flight that was flown, never a ship of its loop.
            if (!RewatchHooks.CallIsWatchingMission(mission.TreeId))
                target = PickShipTarget(target, committed.Count, windows.ContainsKey, flight,
                    ref isWatchingThisMission, ref farRefusal);
            return target;
        }

        // The Watch target of a mission or a route among the rows of its further ships.
        private static int PickShipTarget(int recordedTarget, int recordedCount, Func<int, bool> isMember,
            ParsekFlight flight, ref bool isWatching, ref string farRefusal)
        {
            if (!PlaybackRows.HasShipRows)
                return recordedTarget;
            GhostPlaybackLogic.LoopUnitSet units = flight.Engine.CurrentLoopUnits;
            double nowUT = Planetarium.GetUniversalTime();
            return PickMissionShipTarget(recordedTarget, recordedCount, PlaybackRows.All.Count,
                i => isMember(PlaybackRows.RecordedIndexOf(i)), flight.WatchedRecordingIndex,
                flight.HasActiveGhost, flight.IsGhostOnWatchableBody, flight.IsGhostWatchableAtRange,
                i => units != null && units.TryGetUnitForMember(i, out GhostPlaybackLogic.LoopUnit unit)
                    ? GhostPlaybackLogic.LastLoopLaunchUT(unit, nowUT) : double.NaN,
                ref isWatching, ref farRefusal);
        }

        /// <summary>
        /// The mission's Watch target among the ships of a flight that has several under way
        /// (<see cref="PlaybackRows"/>, rows <paramref name="recordedCount"/> and up): the ship already
        /// watched stays, else <paramref name="recordedTarget"/>, the recorded flight's own, else the
        /// watchable ship that launched last, its first watchable member as for the recorded flight.
        /// Pure for unit testing.
        /// </summary>
        internal static int PickMissionShipTarget(int recordedTarget, int recordedCount, int rowCount,
            Func<int, bool> isMemberRow, int watchedIdx, Func<int, bool> hasGhost, Func<int, bool> onWatchableBody,
            MissionMemberWatchableAtRange atRange, Func<int, double> launchUT,
            ref bool isWatchingThisMission, ref string farRefusal)
        {
            if (watchedIdx >= recordedCount && watchedIdx < rowCount && isMemberRow(watchedIdx))
            {
                isWatchingThisMission = true;
                return watchedIdx;
            }
            if (recordedTarget >= 0)
                return recordedTarget;
            int target = -1;
            double lastLaunchUT = double.NaN;
            for (int i = recordedCount; i < rowCount; i++)
            {
                if (!isMemberRow(i) || !hasGhost(i) || !onWatchableBody(i))
                    continue;
                if (!atRange(i, out string refusal))
                {
                    if (farRefusal == null && !string.IsNullOrEmpty(refusal))
                        farRefusal = refusal;
                    continue;
                }
                double launched = launchUT(i);
                if (target >= 0 && !(launched > lastLaunchUT || (double.IsNaN(lastLaunchUT) && !double.IsNaN(launched))))
                    continue;
                target = i;
                lastLaunchUT = launched;
            }
            return target;
        }

        /// <summary>A member's range and safety half (<c>ParsekFlight.IsGhostWatchableAtRange</c>).</summary>
        internal delegate bool MissionMemberWatchableAtRange(int index, out string refusal);

        /// <summary>
        /// The mission's Watch target (design-far-watch.md 12.2, step 4): the first member with a
        /// live ghost at a watchable body (the ship's, or any body while a far watch can run) that
        /// is watchable at its range, the near watch or a far start. <paramref name="farRefusal"/>
        /// is the first refused member's reason, the greyed button's hover. Pure for unit testing.
        /// </summary>
        internal static int PickMissionWatchTarget(int count, Func<int, bool> isMember, int watchedIdx,
            Func<int, bool> hasGhost, Func<int, bool> onWatchableBody, MissionMemberWatchableAtRange atRange,
            out bool isWatchingThisMission, out string farRefusal)
        {
            return PickMissionWatchTarget(count, isMember, watchedIdx, hasGhost, onWatchableBody, atRange,
                out isWatchingThisMission, out _, out farRefusal);
        }

        /// <summary>As above, plus <paramref name="anyGhost"/>: some member has a live ghost,
        /// watchable or not (the supply route Watch shows only then). Pure.</summary>
        internal static int PickMissionWatchTarget(int count, Func<int, bool> isMember, int watchedIdx,
            Func<int, bool> hasGhost, Func<int, bool> onWatchableBody, MissionMemberWatchableAtRange atRange,
            out bool isWatchingThisMission, out bool anyGhost, out string farRefusal)
        {
            isWatchingThisMission = false;
            anyGhost = false;
            farRefusal = null;
            int target = -1;
            for (int i = 0; i < count; i++)
            {
                if (!isMember(i))
                    continue;
                if (i == watchedIdx)
                    isWatchingThisMission = true;
                bool ghost = hasGhost(i);
                if (ghost)
                    anyGhost = true;
                if (target < 0 && ghost && onWatchableBody(i))
                {
                    string memberRefusal;
                    if (atRange(i, out memberRefusal))
                        target = i;
                    else if (farRefusal == null && !string.IsNullOrEmpty(memberRefusal))
                        farRefusal = memberRefusal;
                }
            }
            return target;
        }

        // The committed index of the mission's ROOT (launch) recording = the earliest-StartUT
        // committed member across all of the mission's through-lines. Used by the header's
        // Rewind/Forward cell so it rewinds the game to the mission's launch (or fast-forwards
        // to it). The legacy R/FF path resolves the rewind owner / save by identity from there,
        // so passing the launch member is correct for both directions. Returns -1 when no
        // committed member is found (the R/FF cell then renders blank).
        private static int ResolveMissionRootRecordingIndex(
            MissionThroughLineView view, IReadOnlyList<Recording> committed)
        {
            if (view == null || committed == null)
                return -1;

            var memberIds = new HashSet<string>(System.StringComparer.Ordinal);
            foreach (var kv in view.ByHeadId)
            {
                MissionThroughLine tl = kv.Value;
                if (tl == null) continue;
                for (int m = 0; m < tl.MemberLegIds.Count; m++)
                    if (!string.IsNullOrEmpty(tl.MemberLegIds[m]))
                        memberIds.Add(tl.MemberLegIds[m]);
            }

            int best = -1;
            double bestStart = double.PositiveInfinity;
            for (int i = 0; i < committed.Count; i++)
            {
                Recording rec = committed[i];
                if (rec == null || string.IsNullOrEmpty(rec.RecordingId)
                    || !memberIds.Contains(rec.RecordingId))
                    continue;
                if (rec.StartUT < bestStart)
                {
                    bestStart = rec.StartUT;
                    best = i;
                }
            }
            return best;
        }
    }
}
