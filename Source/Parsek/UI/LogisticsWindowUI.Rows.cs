using System.Collections.Generic;
using System.Globalization;
using System.Text;
using ClickThroughFix;
using Parsek.Logistics;
using UnityEngine;

namespace Parsek
{
    // The table rows: column headers and route sorting, the route row and its interact and Go To cells, the armed Send / Link button states, and the candidate row.
    internal partial class LogisticsWindowUI
    {
        // L3: purpose-built static header for the Candidates section. A candidate is a
        // sealed-but-not-yet-promoted Supply Run, so the route-only columns (Runs /
        // Next / Status) do not apply and used to render literal "-" /
        // "eligible" placeholders. This header carries only the columns that mean
        // something for a candidate: # / Name / Origin / Destination / Would deliver /
        // Transit / Actions. The "eligible" / sealed explanation that used to live in
        // the dropped Status cell is relocated to the section-header "Would deliver"
        // tooltip so the copy is not lost. The Candidates section is now INDEPENDENT of
        // the route DrawRouteSortableHeader / DrawRouteRow pair; DrawCandidateRow must add /
        // drop the SAME cells in the SAME order as this header to stay column-aligned.
        private void DrawCandidateColumnHeader()
        {
            GUIStyle h = parentUI.GetColumnHeaderStyle();
            GUILayout.BeginHorizontal();
            GUILayout.Label("#", h, GUILayout.Width(ColW_Num));
            GUILayout.Label(new GUIContent("Route",
                    "A finished supply run that can become a route: its name over where it runs from and to."),
                h, GUILayout.ExpandWidth(true));
            GUILayout.Label(
                new GUIContent("Would deliver",
                    "What each run would deliver or pick up. Create route makes it a Paused route you can Send or Activate."),
                h, GUILayout.Width(ColW_WouldDeliver));
            GUILayout.Label(new GUIContent("Transit", LogisticsRoutePresentation.CandidateTransitTooltip),
                h, GUILayout.Width(ColW_Transit));
            DrawInteractHeaderCell();
            GUILayout.EndHorizontal();
        }

        // The centred "Interact" header cell: a zero-margin dark box exactly the measured
        // Interact column wide (the Missions header shape), shared by the route tables and
        // the candidates table so both columns line up.
        private void DrawInteractHeaderCell()
        {
            GUILayout.BeginHorizontal(interactHeaderContainerStyle,
                GUILayout.Width(interactColumnWidth));
            GUILayout.FlexibleSpace();
            GUILayout.Label("Interact", interactHeaderLabelStyle);
            GUILayout.FlexibleSpace();
            GUILayout.EndHorizontal();
        }

        // L2: the clickable sort header for the Active / Paused route tables. Each
        // sortable column routes through parentUI.DrawSortableHeaderCore (the shared
        // generic header used by SpawnControlUI / RecordingsTableUI / Missions), toggling
        // the shared routeSortColumn / routeSortAscending and invalidating the cached-sorted
        // lists on change. The "#" index, Delivers and Interact are not sortable. Cell
        // order and widths match DrawRouteRow exactly, and both read the same latched
        // drawTuning, so the Advanced-only Runs column is added or dropped in both.
        private void DrawRouteSortableHeader()
        {
            GUIStyle h = parentUI.GetColumnHeaderStyle();
            GUILayout.BeginHorizontal();
            GUILayout.Label("#", h, GUILayout.Width(ColW_Num));
            DrawRouteSortColumn("Route", LogisticsRouteSortColumn.Name, 0f, true,
                LogisticsRoutePresentation.RouteHeaderTooltip);
            GUILayout.Label(new GUIContent("Delivers",
                    "What each run delivers. The detail below the row names the destination."),
                h, GUILayout.Width(ColW_Delivers));
            if (drawTuning)
                DrawRouteSortColumn("Runs", LogisticsRouteSortColumn.Cycles, ColW_Runs, false,
                    LogisticsRoutePresentation.RunsTooltip);
            DrawRouteSortColumn("Next", LogisticsRouteSortColumn.NextDelivery, ColW_NextDelivery, false,
                LogisticsRoutePresentation.NextHeaderTooltip);
            DrawRouteSortColumn("Status", LogisticsRouteSortColumn.Status, ColW_Status, false,
                LogisticsRoutePresentation.StatusHeaderTooltip);
            // Interact: a centred label exactly the measured column wide, like each row's
            // zero-margin Interact cell below it.
            DrawInteractHeaderCell();
            GUILayout.EndHorizontal();
        }

        // Thin per-window wrapper around the shared sortable-header helper (mirrors
        // SpawnControlUI.DrawSpawnSortableHeader). The arrow follows the EFFECTIVE sort
        // column (a Runs sort reads as a Route sort in Basic, where Runs has no header), and
        // a click writes the new column back into the stored routeSortColumn. The onChanged
        // callback logs the decision (once, on the click) and dirties the cached sort tuple
        // so both sections re-sort on the next draw.
        private void DrawRouteSortColumn(string label, LogisticsRouteSortColumn col, float width, bool expand,
            string tooltip)
        {
            LogisticsRouteSortColumn shown =
                LogisticsRoutePresentation.EffectiveSortColumn(routeSortColumn, drawTuning);
            parentUI.DrawSortableHeaderCore(
                label, col, ref shown, ref routeSortAscending, width, expand,
                () =>
                {
                    routeSortColumn = shown;
                    // Force a re-sort next draw: clearing the cached counts guarantees
                    // both section caches miss even if the row count is unchanged.
                    cachedActiveCount = -1;
                    cachedPausedCount = -1;
                    ParsekLog.Verbose("UI",
                        $"Logistics route sort changed column={routeSortColumn} ascending={routeSortAscending}");
                },
                tooltip: tooltip);
        }

        private enum RouteSection { Active, Paused }

        private void DrawRouteRow(Route route, RouteSection section, int rowNum, double currentUT)
        {
            if (route == null) return;
            string rowKey = route.Id ?? "<no-id>";
            bool expanded = expandedRows.Contains(rowKey);

            // Read the throttled per-route legibility values once for this row; the draw
            // path never recomputes them.
            RouteLegibility leg = GetLegibility(route);
            bool sendingOnce = IsSendingOnce(route);
            bool pausingAfterRun = IsPausingAfterRun(route);

            rowClicks.Begin(rowKey);
            GUILayout.BeginHorizontal();

            GUILayout.Label(rowNum.ToString(CultureInfo.InvariantCulture), GUILayout.Width(ColW_Num));

            // Route: line 1 the caret + name (a click anywhere on the row outside its buttons
            // expands it, rowClicks), line 2 the grey
            // "KSC [U+2192] Depot Station Duna I" at the same font size; the hover carries the
            // full origin and destination including coordinates.
            GUILayout.BeginVertical(GUILayout.ExpandWidth(true));
            string arrow = expanded ? "▼" : "▶";
            if (GUILayout.Button($"{arrow} {route.Name ?? "<unnamed>"}", routeNameStyle, GUILayout.ExpandWidth(true)))
                ToggleExpanded(rowKey, route.Name);
            GUILayout.Label(new GUIContent("   " + (leg.FromToText ?? "-"), leg.FromToTooltip ?? string.Empty),
                routeFromToStyle, GUILayout.ExpandWidth(true));
            GUILayout.EndVertical();

            GUILayout.Label(
                new GUIContent(leg.DeliversCellText ?? "-", leg.DeliversLine ?? string.Empty),
                wrapCellStyle, GUILayout.Width(ColW_Delivers));

            if (drawTuning)
                GUILayout.Label(
                    new GUIContent(LogisticsRoutePresentation.FormatRunsCell(route.CompletedCycles, route.SkippedCycles),
                        LogisticsRoutePresentation.RunsTooltip),
                    GUILayout.Width(ColW_Runs));

            // Next: the Missions countdown exactly (amber "T- " + two units, " (!)" when
            // warned); "-" in grey when no run is scheduled. The exact date is the hover.
            bool hasCountdown = leg.NextCellText != null && leg.NextCellText != "-";
            GUILayout.Label(new GUIContent(leg.NextCellText ?? "-", leg.NextTooltip ?? string.Empty),
                hasCountdown ? nextAmberStyle : statusStyleGrey, GUILayout.Width(ColW_NextDelivery));

            // Status: ONE colour-coded word + a short reason (merges the old Status and
            // Delivery columns); the hover is the full dated sentence.
            GUILayout.Label(new GUIContent(leg.Status.Text ?? "-", leg.StatusTooltip ?? string.Empty),
                WrapStatusStyleFor(leg.Status.Color), GUILayout.Width(ColW_Status));

            DrawRouteInteractCell(route, section, sendingOnce, pausingAfterRun,
                RouteStatusPolicy.Broken(route.Status)
                    ? LogisticsRoutePresentation.BrokenShortReason(leg.Status) : null, leg);
            rowClicks.Exclude();

            GUILayout.EndHorizontal();
            CaptureRevealRow(route);
            if (rowClicks.End(rowKey))
                ToggleExpanded(rowKey, route.Name);

            if (expanded)
                DrawRouteDetail(route, currentUT);
        }

        /// <summary>
        /// The Interact column: a 2x2 grid of pair buttons, every cell the same measured
        /// width (<see cref="interactPairWidth"/>, the widest label in the skin's button
        /// style) and the column exactly two cells, a gap and the two insets wide
        /// (<see cref="interactColumnWidth"/>).
        /// <list type="bullet">
        ///   <item>Line 1, the state and Send: [Activate][Send] on a paused route,
        ///   [Pause][Send] on an active one, [Cancel][Send] while a Send counts down to its
        ///   window, greyed [Delivering...][Send] while it is in flight, greyed
        ///   [Pausing...][Send] for a Pause armed in flight. Send is live only on an
        ///   unarmed Paused route; otherwise it is greyed with its reason (running,
        ///   sending, armed, or "Stopped: ..." on a broken route).</item>
        ///   <item>Line 2: [Go to] (the mission the route repeats, on the Missions tab)
        ///   and [Watch] (owner request 2026-12-12: follows the route's ghost; live in flight
        ///   while it flies, greyed with its reason otherwise). The Log moved to the detail
        ///   block.</item>
        /// </list>
        /// Every cell is exactly one button in every state, so a state change never
        /// changes the control count between a frame's Layout and Repaint passes; every
        /// greyed button carries its reason to the hover strip (DisabledHoverEcho).
        /// </summary>
        private void DrawRouteInteractCell(Route route, RouteSection section, bool sendingOnce, bool pausingAfterRun,
            string brokenReason, RouteLegibility leg)
        {
            bool armed = sendingOnce || pausingAfterRun;
            float pair = interactPairWidth;
            GUILayout.BeginVertical(GUILayout.Width(interactColumnWidth));

            // ---- line 1: the state button, then Send ----
            GUILayout.BeginHorizontal();
            GUILayout.Space(MissionsWindowUI.InteractCellInset);
            LogisticsRoutePresentation.ArmedLine1 line1 =
                LogisticsRoutePresentation.ResolveArmedLine1(
                    sendingOnce, pausingAfterRun, RouteOrchestrator.IsSendRunLaunched(route));
            switch (line1)
            {
                case LogisticsRoutePresentation.ArmedLine1.Cancel:
                    // The countdown phase: nothing has launched, so the arm can be taken
                    // back. RouteOrchestrator.TryCancelSendOnce returns the route to Paused
                    // and writes no route event (the arm wrote none).
                    if (RewatchEditLock.Button("logistics-cancel-send", new GUIContent(LogisticsRoutePresentation.CancelButtonLabel,
                            LogisticsRoutePresentation.CancelButtonTooltip),
                            interactPairButtonStyle, GUILayout.Width(pair)))
                        pendingCancelSend = route;
                    break;
                case LogisticsRoutePresentation.ArmedLine1.Delivering:
                case LogisticsRoutePresentation.ArmedLine1.Pausing:
                {
                    // A launched run is paid for and on the timeline, and the backend has
                    // no abort path, so the in-flight states are greyed with their reason.
                    string reason = line1 == LogisticsRoutePresentation.ArmedLine1.Delivering
                        ? (leg.DeliveringTooltip ?? TooltipForArmedState(ArmedSendKind.SendOnce))
                        : TooltipForArmedState(ArmedSendKind.PauseAfterCycle);
                    string label = line1 == LogisticsRoutePresentation.ArmedLine1.Delivering
                        ? LogisticsRoutePresentation.DeliveringButtonLabel
                        : LogisticsRoutePresentation.PausingButtonLabel;
                    bool prevEnabled = GUI.enabled;
                    GUI.enabled = false;
                    GUILayout.Button(new GUIContent(label, reason),
                        interactPairButtonStyle, GUILayout.Width(pair));
                    DisabledHoverEcho.CarryLastControl(false, reason);
                    GUI.enabled = prevEnabled;
                    break;
                }
                default:
                    if (section == RouteSection.Active)
                    {
                        if (RewatchEditLock.Button("logistics-pause", new GUIContent(LogisticsRoutePresentation.PauseButtonLabel,
                                "Stop running this route on its schedule. A run already in flight finishes first."),
                                interactPairButtonStyle, GUILayout.Width(pair)))
                            pendingPause = route;
                    }
                    else if (RewatchEditLock.Button("logistics-activate", new GUIContent(LogisticsRoutePresentation.ActivateButtonLabel,
                                 "Run this route on its schedule."),
                                 interactPairButtonStyle, GUILayout.Width(pair)))
                        pendingActivate = route;
                    break;
            }
            GUILayout.Space(MissionsWindowUI.InteractButtonGap);
            // A rewatch greys Send first (its save is put back when it ends).
            string sendReason = RewatchEditLock.ReasonFirst(RewatchEditLock.IsLocked,
                LogisticsRoutePresentation.SendDisabledReason(
                    section == RouteSection.Active, armed, brokenReason, sendingOnce));
            bool sendEnabled = string.IsNullOrEmpty(sendReason);
            bool prev = GUI.enabled;
            GUI.enabled = sendEnabled;
            bool sendClicked = GUILayout.Button(new GUIContent(LogisticsRoutePresentation.SendButtonLabel,
                    sendEnabled
                        ? "Make one run at the next moment conditions allow (cargo, destination, launch window), then stay Paused."
                        : sendReason),
                interactPairButtonStyle, GUILayout.Width(pair));
            DisabledHoverEcho.CarryLastControl(sendEnabled, sendReason);
            GUI.enabled = prev;
            if (sendClicked && sendEnabled)
                pendingSendOnce = route;
            GUILayout.FlexibleSpace();
            GUILayout.EndHorizontal();

            // ---- line 2: Go to, then Watch (the route's ghost) ----
            GUILayout.BeginHorizontal();
            GUILayout.Space(MissionsWindowUI.InteractCellInset);
            DrawRouteGoToButton(route, leg, pair);
            GUILayout.Space(MissionsWindowUI.InteractButtonGap);
            DrawRouteWatchButton(route, pair);
            GUILayout.FlexibleSpace();
            GUILayout.EndHorizontal();

            GUILayout.EndVertical();
        }

        /// <summary>
        /// Go to: opens the Missions tab on the mission the route repeats, through the same
        /// cross-link the Timeline and the Missions partner rows use
        /// (<see cref="RecordingsTableUI.ShowMissionForRecording"/> ->
        /// <see cref="MissionsWindowUI.RevealMissionForRecording"/>, which resolves a
        /// recording to its tree's ORIGINAL mission). The recording it names and the
        /// greyed reason are resolved on the ~1 Hz refresh, never here.
        /// </summary>
        private void DrawRouteGoToButton(Route route, RouteLegibility leg, float width)
        {
            string reason = LogisticsRoutePresentation.GoToDisabledReason(leg.GoToRecordingId != null);
            bool enabled = string.IsNullOrEmpty(reason);
            bool prevEnabled = GUI.enabled;
            GUI.enabled = enabled;
            bool clicked = GUILayout.Button(new GUIContent(LogisticsRoutePresentation.GoToButtonLabel,
                    enabled ? "Show the mission this route repeats on the Missions tab." : reason),
                interactPairButtonStyle, GUILayout.Width(width));
            DisabledHoverEcho.CarryLastControl(enabled, reason);
            GUI.enabled = prevEnabled;
            if (clicked && enabled)
                PressRouteGoTo(route, leg.GoToRecordingId);
        }

        private void PressRouteGoTo(Route route, string recordingId)
        {
            ParsekLog.Info("UI", $"Route Go to: route={ShortId(route.Id)} recording={recordingId}");
            ParsekWindowSet.Of(parentUI).GetRecordingsTableUI().ShowMissionForRecording(recordingId);
        }

        /// <summary>The Go to press for the command seam: refused with the greyed reason where
        /// the row draws the button greyed.</summary>
        internal bool TryPressRouteGoTo(Route route, out string recordingId, out string greyedReason)
        {
            recordingId = GetLegibility(route).GoToRecordingId;
            greyedReason = LogisticsRoutePresentation.GoToDisabledReason(recordingId != null);
            if (!string.IsNullOrEmpty(greyedReason))
                return false;
            PressRouteGoTo(route, recordingId);
            return true;
        }

        /// <summary>
        /// True when a route's action cell should show the disabled "Sending..."
        /// affordance instead of a live action button. A route carrying
        /// <see cref="Route.PauseAfterCurrentCycle"/> has a one-shot / in-flight
        /// cycle committed (armed by Send Once, which un-pauses the route to
        /// Active, or by a Pause while a run is under way): it will dispatch one cycle at the
        /// next dispatch window, then return to Paused. While it is armed and has
        /// not yet landed back in Paused (and is not in a hard-broken
        /// endpoint/source state that cannot send), the player should see that the
        /// click registered and the route is waiting for its dispatch window
        /// rather than idle. Pure for unit testing.
        /// </summary>
        internal static bool ShouldShowSendingButton(Route route)
        {
            if (route == null || !route.PauseAfterCurrentCycle)
                return false;
            switch (route.Status)
            {
                case RouteStatus.Active:
                case RouteStatus.InTransit:
                case RouteStatus.WaitingForResources:
                case RouteStatus.DestinationFull:
                    return true;
                default:
                    // Paused (the cycle landed / the route is idle) or a
                    // hard-broken endpoint/source state: not actively sending,
                    // so show the normal action buttons.
                    return false;
            }
        }

        /// <summary>
        /// Which action armed a route's <see cref="Route.PauseAfterCurrentCycle"/>
        /// flag (M6). There is no separately tracked armedBy field; both arming
        /// paths set the same bool, so the armer is inferred from the send-once flag and from
        /// whether a run is under way at the moment the disabled affordance is shown.
        /// </summary>
        internal enum ArmedSendKind
        {
            /// <summary>Armed by Send Once.</summary>
            SendOnce = 0,

            /// <summary>Armed by Pause pressed while a run was under way.</summary>
            PauseAfterCycle = 1,
        }

        /// <summary>
        /// Which action armed the route's <see cref="Route.PauseAfterCurrentCycle"/>, for the
        /// Status word and the greyed button (M6). A route known to have been armed by Send Once
        /// (<paramref name="sendOnceArmed"/>) stays <see cref="ArmedSendKind.SendOnce"/> while
        /// its run flies. Otherwise a Pause arms only while a run is under way
        /// (<paramref name="runUnderWay"/>, <see cref="RouteOrchestrator.IsRunUnderWay"/>: in
        /// transit, or a multi-stop loop run between two stops). Pure.
        /// </summary>
        internal static ArmedSendKind ResolveArmedKind(bool sendOnceArmed, bool runUnderWay)
        {
            return !sendOnceArmed && runUnderWay ? ArmedSendKind.PauseAfterCycle : ArmedSendKind.SendOnce;
        }

        /// <summary>
        /// The hover tooltip for an armed state (M6). The Send-Once branch reuses the
        /// existing Send-Once "Sending..." tooltip text verbatim so the prior
        /// behavior is preserved; the Pause branch explains the finish-current-cycle
        /// -then-stop semantics. Plain ASCII.
        /// </summary>
        internal static string TooltipForArmedState(ArmedSendKind kind)
        {
            switch (kind)
            {
                case ArmedSendKind.PauseAfterCycle:
                    return "Pause requested: this route finishes the run in flight, "
                        + "then stops running on its schedule.";
                case ArmedSendKind.SendOnce:
                default:
                    return "Sending one run at the next window (cargo, destination "
                        + "and launch window permitting), then pausing again.";
            }
        }

        private void DrawCandidateRow(RouteCandidate candidate, int rowNum)
        {
            if (candidate?.Analysis == null) return;
            string treeId = candidate.Tree?.Id ?? "<no-tree>";
            string rowKey = CandidateRowKey(candidate);
            bool expanded = expandedRows.Contains(rowKey);

            candidateDisplayCache.TryGetValue(treeId, out CandidateDisplay display);
            string name = display?.Name
                ?? RouteCreationFormatters.GenerateDefaultRouteName(candidate.Analysis, candidate.Tree);

            rowClicks.Begin(rowKey);
            GUILayout.BeginHorizontal();

            GUILayout.Label(rowNum.ToString(CultureInfo.InvariantCulture), GUILayout.Width(ColW_Num));

            // Route: line 1 the caret + name, line 2 the grey "KSC [U+2192] Depot" in the
            // route rows' styles; the hover names the full origin and destination.
            GUILayout.BeginVertical(GUILayout.ExpandWidth(true));
            string arrow = expanded ? "\u25bc" : "\u25b6";
            if (GUILayout.Button($"{arrow} {name}", routeNameStyle, GUILayout.ExpandWidth(true)))
                ToggleExpanded(rowKey, name);
            GUILayout.Label(new GUIContent("   " + (display?.FromTo ?? "-"), display?.FromToTooltip ?? string.Empty),
                routeFromToStyle, GUILayout.ExpandWidth(true));
            GUILayout.EndVertical();

            // Would deliver: the per-run manifest (pickups named) from the cached display.
            string wouldDeliverText = display?.Cargo
                ?? LogisticsDeliveryPresentation.FormatWouldDeliver(
                    candidate.Analysis.ResourceDeliveryManifest,
                    candidate.Analysis.InventoryDeliveryManifest);
            string wouldDeliverTip = candidate.OfferedTrim != null
                ? LogisticsRoutePresentation.PartOfFlightTooltip
                : "A finished supply run: what it would deliver each run. Create route makes it a Paused route you can Send or Activate.";
            GUILayout.Label(
                new GUIContent(wouldDeliverText, wouldDeliverTip),
                wrapCellStyle, GUILayout.Width(ColW_WouldDeliver));

            // Transit: read-only.
            GUILayout.Label(new GUIContent(FormatDuration(display?.RunSeconds ?? CandidateTransit(candidate)),
                    candidate.OfferedTrim != null
                        ? LogisticsRoutePresentation.PartOfFlightTransitTooltip
                        : LogisticsRoutePresentation.CandidateTransitTooltip),
                GUILayout.Width(ColW_Transit));

            DrawCandidateInteractCell(candidate, name);
            rowClicks.Exclude();

            GUILayout.EndHorizontal();
            if (rowClicks.End(rowKey))
                ToggleExpanded(rowKey, name);

            if (expanded)
                DrawCandidateDetail(candidate);
        }

        /// <summary>
        /// The candidates' Interact column, on the route tables' grid: the same measured
        /// width and inset, line 1 [Create route] and line 2 [Dismiss], each a single as wide
        /// as two grid cells and the gap (the detail block's Rename / Delete width). Exactly
        /// two buttons on every row, so the control count never depends on state.
        /// </summary>
        private void DrawCandidateInteractCell(RouteCandidate candidate, string name)
        {
            float single = InteractSingleWidth;
            GUILayout.BeginVertical(GUILayout.Width(interactColumnWidth));

            GUILayout.BeginHorizontal();
            GUILayout.Space(MissionsWindowUI.InteractCellInset);
            if (RewatchEditLock.Button("logistics-create-route", new GUIContent(LogisticsRoutePresentation.CreateRouteButtonLabel,
                    LogisticsRoutePresentation.CreateRouteButtonTooltip),
                    detailSlotButtonStyle, GUILayout.Width(single)))
                pendingCreate = candidate;
            GUILayout.FlexibleSpace();
            GUILayout.EndHorizontal();

            // Dismiss hides a tree the player never intends as a route, deferred through
            // pendingDismissTreeId; Restore in Hidden missions takes it back.
            GUILayout.BeginHorizontal();
            GUILayout.Space(MissionsWindowUI.InteractCellInset);
            if (RewatchEditLock.Button("logistics-dismiss-candidate", new GUIContent(LogisticsRoutePresentation.DismissButtonLabel,
                    LogisticsRoutePresentation.DismissButtonTooltip),
                    detailSlotButtonStyle, GUILayout.Width(single)))
            {
                pendingDismissTreeId = candidate.Tree?.Id;
                pendingDismissLabel = name;
            }
            GUILayout.FlexibleSpace();
            GUILayout.EndHorizontal();

            GUILayout.EndVertical();
        }
    }
}
