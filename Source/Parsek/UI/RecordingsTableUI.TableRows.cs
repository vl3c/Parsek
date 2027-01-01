using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using ClickThroughFix;
using Parsek.Logistics;
using UnityEngine;

namespace Parsek
{
    // The column header and the row drawers: leaf rows, the name cell and tree connectors, chain / grouped recording blocks, the row hover, the centred cell buttons and the alignment debug capture.
    internal partial class RecordingsTableUI
    {
        internal void ArmAlignmentDebug()
        {
            alignmentDebugArmed = true;
            alignmentDebugHeaderCaptured = false;
            alignmentDebugRowCaptured = false;
            alignmentDebugHeaderLog.Length = 0;
            alignmentDebugRowLog.Length = 0;
            ParsekLog.Info("UI", "Rec table alignment debug armed (will capture next header + first row)");
        }

        private void AlignDebugLogLastRect(System.Text.StringBuilder sb, string tag)
        {
            if (Event.current.type != EventType.Repaint) return;
            var r = GUILayoutUtility.GetLastRect();
            sb.Append($"{tag}[x={r.x:F1},w={r.width:F1},r={r.x + r.width:F1}] ");
        }

        // Wraps a single body button in BeginHorizontal(Width=cellWidth) with a fixed
        // leading Space so the button is shifted right (not centered). The button uses
        // RowButtonFlush (margin=0) and Width=cellWidth-BodyCellButtonLeftInset so
        // the inner layout exactly fills the cell. Net effect: button visible rect runs
        // from [cell + BodyCellButtonLeftInset, cell + cellWidth]; text stays centered
        // inside the button.
        private bool DrawBodyCenteredButton(GUIContent content, float cellWidth)
        {
            return DrawBodyCenteredButton(content, cellWidth, RowButtonFlush);
        }

        // The body rows' buttons: the skin's size with the body cell's vertical margins, except
        // while the Missions tab draws the shared Re-Fly cell (rowButtonsKeepSkinHeight), whose
        // buttons keep the skin's own style like every other Missions tab button.
        private GUIStyle RowButtonFlush => rowButtonsKeepSkinHeight ? bodyCellButtonFlush : rowButtonFlush;
        private GUIStyle RowButtonCompact => rowButtonsKeepSkinHeight ? bodyCellButtonCompact : rowButtonCompact;

        private bool DrawBodyCenteredButton(GUIContent content, float cellWidth, GUIStyle buttonStyle)
        {
            GUILayout.BeginHorizontal(bodyCellWrapStyle, KeptGUILayout.Width(cellWidth));
            GUILayout.Space(BodyCellButtonLeftInset);
            // Read GUI.enabled BEFORE the draw: the Watch / Forward / Rewind call sites all
            // restore it to true immediately after this returns, so reading it afterwards
            // would report every button as enabled.
            bool enabledWhenDrawn = GUI.enabled;
            bool clicked = GUILayout.Button(content, buttonStyle ?? RowButtonFlush,
                KeptGUILayout.Width(cellWidth - BodyCellButtonLeftInset));
            // Every greyed-out button routed through this helper already carries its own
            // reason in content.tooltip (ffReason / rewindReason / GetWatchButtonTooltip).
            // This is what actually gets that text to the window's help strip.
            DisabledHoverEcho.CarryLastControl(
                enabledWhenDrawn, content != null ? content.tooltip : null);
            GUILayout.EndHorizontal();
            return clicked;
        }

        private bool DrawRewindColumnButton(GUIContent content)
        {
            return DrawBodyCenteredButton(content, ColW_Rewind, RowButtonCompact);
        }

        // Twin-button variant used by ghost-only recording rows (G + X) and
        // canDisband group rows (G + X). Uses the same wrap + left inset + flush
        // button margin as DrawBodyCenteredButton so the cell footprint matches
        // the single-button version exactly — otherwise twin-button rows would
        // have a different fixed-width sum from single-button rows and
        // Name.ExpandWidth would absorb the difference unevenly.
        private void DrawBodyCenteredTwoButtons(
            GUIContent firstContent, bool firstEnabled,
            GUIContent secondContent, bool secondEnabled,
            float cellWidth,
            out bool firstClicked, out bool secondClicked,
            float leftInset = BodyCellButtonLeftInset)
        {
            bool priorEnabled = GUI.enabled;
            float innerW = cellWidth - leftInset;
            float halfInner = (innerW - 4f) * 0.5f;
            GUILayout.BeginHorizontal(bodyCellWrapStyle, KeptGUILayout.Width(cellWidth));
            if (leftInset > 0f)
                GUILayout.Space(leftInset);
            bool firstDrawnEnabled = priorEnabled && firstEnabled;
            GUI.enabled = firstDrawnEnabled;
            firstClicked = GUILayout.Button(firstContent, RowButtonCompact, KeptGUILayout.Width(halfInner));
            // Per-half carriers: the Re-Fly cell greys Fly and Seal independently and gives
            // each its own reason, so one carrier for the whole cell would attribute the
            // wrong half's reason to whichever the pointer is actually over.
            DisabledHoverEcho.CarryLastControl(
                firstDrawnEnabled, firstContent != null ? firstContent.tooltip : null);
            GUILayout.Space(4f);
            bool secondDrawnEnabled = priorEnabled && secondEnabled;
            GUI.enabled = secondDrawnEnabled;
            secondClicked = GUILayout.Button(secondContent, RowButtonCompact, KeptGUILayout.Width(halfInner));
            DisabledHoverEcho.CarryLastControl(
                secondDrawnEnabled, secondContent != null ? secondContent.tooltip : null);
            GUI.enabled = priorEnabled;
            GUILayout.EndHorizontal();
        }

        private void DrawRecordingsTableHeader(IReadOnlyList<Recording> committed)
        {
            // Header row: the house pinned-header row container (shared left inset, and the
            // scroll view's scrollbar gutter as its own right padding - see
            // ParsekUI.VerticalScrollbarGutterWidth), so the header ends where the body rows
            // below the forced vertical scrollbar do.
            GUILayout.BeginHorizontal(parentUI.GetTableHeaderRowStyle());

            // Select-all enable toggle + "#" sortable header live in ONE boxed cell
            // so the column reads as a single unit (toggle above column 0's toggles,
            // "#" above column 1's row indices) — each inner widget uses the same
            // individual cell width as its row counterparts so things line up.
            int enableCount = 0;
            for (int i = 0; i < committed.Count; i++)
                if (committed[i].PlaybackEnabled) enableCount++;
            bool allEnabled = enableCount == committed.Count;

            // Width = ColW_Enable + ColW_Index + 8 to absorb the body pair's 8 px of margin
            // budget (Toggle.L=4 + gap(4,4)=4 + Label.R=4 collapsed with Name.L=4 = 4, total
            // 4+20+4+30+4 = 62; container L=0/R=0 + W=58 + next.L=4 collapse = 62 matches).
            // Without the +8, the merged container is 8 px narrower than the body pair, so
            // every column right of # drifts 8 px relative to its header cell.
            GUILayout.BeginHorizontal(colHdrCellContainerStyle,
                GUILayout.Width(HeaderMergedEnableIndexWidth),
                GUILayout.Height(ColHeaderHeight));
            bool newAllEnabled = RewatchEditLock.Toggle("recordings-enable-all", allEnabled,
                new GUIContent("",
                    "Turn ghost playback on or off for every recording at once - including ones "
                    + "hidden by the current filters."),
                KeptGUILayout.Width(ColW_Enable));
            if (newAllEnabled != allEnabled && !RewatchEditLock.RefuseEdit("recordings-enable-all"))
            {
                for (int i = 0; i < committed.Count; i++)
                    RecordingStore.SetRecordingPlaybackEnabled(committed[i], newAllEnabled);
                ParsekLog.Info("UI", $"Set playback enabled for all recordings: enabled={newAllEnabled}");
            }
            // "#" sortable — inline (no outer box because the parent BeginHorizontal
            // already supplies it; otherwise we'd double-box).
            string hashArrow = (sortColumn == SortColumn.Index)
                ? (sortAscending ? " \u25b2" : " \u25bc") : "";
            if (GUILayout.Button(
                    new GUIContent("#" + hashArrow,
                        "Sort by recording number - the order the recordings were captured in. Click again to reverse."),
                    boldHeaderInnerLabel, KeptGUILayout.Width(ColW_Index)))
            {
                if (sortColumn == SortColumn.Index) sortAscending = !sortAscending;
                else { sortColumn = SortColumn.Index; sortAscending = true; }
                InvalidateSort();
                ParsekLog.Verbose("UI", $"Sort column changed: {sortColumn} {(sortAscending ? "asc" : "desc")}");
            }
            GUILayout.EndHorizontal();
            if (alignmentDebugArmed && !alignmentDebugHeaderCaptured) AlignDebugLogLastRect(alignmentDebugHeaderLog, "hdrMerged");

            DrawSortableHeader("Name", SortColumn.Name, 0, true,
                "Sort the list by vessel name. Click again to reverse the order.");
            if (alignmentDebugArmed && !alignmentDebugHeaderCaptured) AlignDebugLogLastRect(alignmentDebugHeaderLog, "hdrName");
            DrawSortableHeader("Phase", SortColumn.Phase, ColW_Phase, false,
                "Sort by flight phase - whether the flight ends in atmosphere, in space, on approach, or on a surface.");
            if (alignmentDebugArmed && !alignmentDebugHeaderCaptured) AlignDebugLogLastRect(alignmentDebugHeaderLog, "hdrPhase");
            DrawSortableHeader("Site", SortColumn.LaunchSite, ColW_Site, false,
                "Sort by launch site - where each flight started from.");
            if (alignmentDebugArmed && !alignmentDebugHeaderCaptured) AlignDebugLogLastRect(alignmentDebugHeaderLog, "hdrSite");
            DrawSortableHeader("Launch", SortColumn.LaunchTime, ColW_Launch, false,
                "Sort by launch date - when each flight started.");
            DrawSortableHeader("Duration", SortColumn.Duration, ColW_Dur, false,
                "Sort by how long each flight lasted.");
            if (alignmentDebugArmed && !alignmentDebugHeaderCaptured) AlignDebugLogLastRect(alignmentDebugHeaderLog, "hdrDur");

            var colHdr = parentUI.GetColumnHeaderStyle();

            DrawSortableHeader("Status", SortColumn.Status, ColW_Status, false,
                "Sort by status - counting down to launch, flying now, or finished.");
            if (alignmentDebugArmed && !alignmentDebugHeaderCaptured) AlignDebugLogLastRect(alignmentDebugHeaderLog, "hdrStatus");

            // Select-all loop header + checkbox. Non-loopable recordings (debris
            // and pure orbital coasts that are not player-viewable) are excluded
            // from both the aggregate and the bulk write; see ComputeLoopAggregate,
            // BulkSetLoopPlayback, and Recording.IsLoopableRecording.
            //
            // Mutual exclusion (design §0.6): the select-all loop greys OFF when ANY
            // committed recording lives on a route-bound tree (safe default: a bulk
            // control spanning a route-bound recording never partially applies). The
            // commit guard below blocks the bulk write even if the wrap is dropped.
            bool headerRouteBound = AnyRecordingRouteBound(committed, indices: null);
            var headerLoopAgg = ComputeLoopAggregate(committed);
            // Label and toggle carry the SAME text: the header cell reads as one control,
            // and the pointer lands on either half depending on where it enters.
            // Scope wording matches BulkSetLoopPlayback(indices: null): every LOOPABLE committed
            // recording, filtered-out rows included - not just what the table is showing.
            const string loopHeaderTooltip =
                "Replay every loopable recording on a repeating schedule, including ones hidden by the current filters. Greyed out when any recording is driven by a supply route.";
            GUILayout.BeginHorizontal(colHdrCellContainerStyle, GUILayout.Width(ColW_Loop), GUILayout.Height(ColHeaderHeight));
            GUILayout.FlexibleSpace();
            GUILayout.Label(new GUIContent("Loop", loopHeaderTooltip), boldHeaderInnerLabel);
            bool prevAllLoopEnabled = GUI.enabled;
            bool headerRewatchLocked = RewatchEditLock.IsLocked;
            if (headerRouteBound || headerRewatchLocked) GUI.enabled = false;
            bool headerLoopDrawnEnabled = GUI.enabled;
            bool newAllLoop = GUILayout.Toggle(headerLoopAgg.AllLoop,
                new GUIContent("", loopHeaderTooltip));
            // The header's own tooltip is the generic what-it-does sentence, so the
            // carrier gets the short aggregate reason instead of echoing 180 characters.
            DisabledHoverEcho.CarryLastControl(
                headerLoopDrawnEnabled,
                RewatchEditLock.ReasonFirst(headerRewatchLocked, LoopToggleDisabledReason(null)));
            GUI.enabled = prevAllLoopEnabled;
            GUILayout.FlexibleSpace();
            GUILayout.EndHorizontal();
            if (alignmentDebugArmed && !alignmentDebugHeaderCaptured) AlignDebugLogLastRect(alignmentDebugHeaderLog, "hdrLoop");
            if (newAllLoop != headerLoopAgg.AllLoop
                && !RewatchEditLock.RefuseEdit("recordings-loop-all"))
            {
                if (headerRouteBound)
                {
                    ParsekLog.Info("RouteGuard",
                        $"Recordings-tab select-all Loop blocked (a committed recording is on a route-bound tree); request={newAllLoop} ignored");
                }
                else
                {
                    int written = BulkSetLoopPlayback(committed, indices: null, value: newAllLoop, applyAutoRange: false);
                    ParsekLog.Info("UI", $"Set loop playback for all recordings: enabled={newAllLoop} ({written} recordings)");
                }
            }

            GUILayout.Label(new GUIContent("Period",
                "Launch-to-launch period: how often the ghost relaunches. Shorter than the flight means launches overlap. Click the unit to cycle sec / min / hr / auto; auto follows Settings > Looping."),
                colHdr, GUILayout.Width(ColW_Period), GUILayout.Height(ColHeaderHeight));
            if (alignmentDebugArmed && !alignmentDebugHeaderCaptured) AlignDebugLogLastRect(alignmentDebugHeaderLog, "hdrPeriod");

            if (parentUI.InFlightMode)
            {
                GUILayout.Label(new GUIContent("Watch",
                    "Follow a ghost with the camera, in flight. Beyond 200 km or at another body, your own craft must be safe to leave."),
                    colHdr, GUILayout.Width(ColW_Watch), GUILayout.Height(ColHeaderHeight));
                if (alignmentDebugArmed && !alignmentDebugHeaderCaptured) AlignDebugLogLastRect(alignmentDebugHeaderLog, "hdrWatch");
            }
            GUILayout.Label(new GUIContent("Rewind",
                "Jump the game clock back to a flight's launch, or forward to a launch that has not happened yet."),
                colHdr, GUILayout.Width(ColW_Rewind), GUILayout.Height(ColHeaderHeight));
            if (alignmentDebugArmed && !alignmentDebugHeaderCaptured) AlignDebugLogLastRect(alignmentDebugHeaderLog, "hdrRewind");
            GUILayout.Label(new GUIContent("Re-Fly",
                "Fly a separated ship again from the moment it separated. A flight that earned something after that, or whose crew has flown again, stays as flown."),
                colHdr, GUILayout.Width(ColW_ReFly), GUILayout.Height(ColHeaderHeight));
            if (alignmentDebugArmed && !alignmentDebugHeaderCaptured) AlignDebugLogLastRect(alignmentDebugHeaderLog, "hdrReFly");

            // Hide column header + toggle. Both halves carry the same text, which says
            // FILTER: this toggle sits where every other header toggle is a select-all,
            // and it is the one that writes nothing to any recording.
            const string archiveHeaderTooltip =
                "Filter: hide archived recordings from this list. It archives nothing - use each row's Archive box for that.";
            GUILayout.BeginHorizontal(colHdrCellContainerStyle, GUILayout.Width(ColW_Hide), GUILayout.Height(ColHeaderHeight));
            GUILayout.FlexibleSpace();
            GUILayout.Label(new GUIContent("Archive", archiveHeaderTooltip), boldHeaderInnerLabel);
            // The filter is saved with the save's folders, so a rewatch greys it too.
            bool newHideActive = RewatchEditLock.Toggle("recordings-archive-filter",
                GroupHierarchyStore.HideActive, new GUIContent("", archiveHeaderTooltip));
            GUILayout.FlexibleSpace();
            GUILayout.EndHorizontal();
            if (alignmentDebugArmed && !alignmentDebugHeaderCaptured) AlignDebugLogLastRect(alignmentDebugHeaderLog, "hdrArchive");
            if (newHideActive != GroupHierarchyStore.HideActive
                && !RewatchEditLock.RefuseEdit("recordings-archive-filter"))
            {
                GroupHierarchyStore.HideActive = newHideActive;
                ParsekLog.Info("UI", $"Hide active toggled: {GroupHierarchyStore.HideActive}");
            }

            // No trailing gutter Space: the header row style above already reserves the
            // scrollbar gutter as its right padding, and its last cell (the Archive container,
            // margin R0) ends exactly there. A Space here as well would reserve it twice.
            GUILayout.EndHorizontal();

            if (alignmentDebugArmed && !alignmentDebugHeaderCaptured && Event.current.type == EventType.Repaint)
            {
                alignmentDebugHeaderCaptured = true;
                ParsekLog.Info("UI", "AlignDbg HEADER: " + alignmentDebugHeaderLog.ToString());
            }
        }

        /// <summary>
        /// Draws a single recording row. Returns true if the list was modified (break iteration).
        /// </summary>
        private bool DrawRecordingRow(int ri, IReadOnlyList<Recording> committed, double now, float indentPx,
            IReadOnlyList<RecordingSupersedeRelation> supersedes = null)
        {
            var rec = committed[ri];
            if (ShouldSkipRecordingRow(rec, supersedes, unfinishedFlightRowDepth > 0)) return false;

            // Cross-link: detect target row during draw pass
            TrackCrossLinkRow(rec);

            if (!rowList.BeginRow(
                    new VisibleRowKey(null, rec.RecordingId,
                        unfinishedFlightRowDepth > 0 ? RowKindStashRecording : RowKindRecording),
                    holdsOpenField: RowHoldsOpenField(rec, ri)))
                return false;

            RecordingVisualKind visualKind = RecordingVisualClassifier.Classify(rec, committed);
            RecordingRowTexts texts = GetRowTexts(rec);

            GUILayout.BeginHorizontal(parentUI.GetTableRowStyle());
            bool captureThisRow = alignmentDebugArmed && !alignmentDebugRowCaptured;

            // Enable checkbox (always at column 0)
            bool enabled = RewatchEditLock.Toggle("recording-enable", rec.PlaybackEnabled,
                new GUIContent("",
                    "Play this recording back as a ghost. Unticked, the flight stays recorded but no ghost appears anywhere - world, map or Tracking Station."),
                rowToggle, KeptGUILayout.Width(ColW_Enable));
            if (captureThisRow) AlignDebugLogLastRect(alignmentDebugRowLog, "rowToggle");
            if (enabled != rec.PlaybackEnabled)
            {
                ApplyRecordingPlaybackEnabledToggle(rec, enabled);
            }

            // #
            GUILayout.Label(rowFigures.Number(ri + 1), indexRowStyle, KeptGUILayout.Width(ColW_Index));
            if (captureThisRow) AlignDebugLogLastRect(alignmentDebugRowLog, "rowIdx");

            // Lead-gap before Name column: shifts body text right to sit under the header
            // "Name" label (which is inset by box padding inside its colHdr cell). Absorbed
            // into Name.ExpandWidth so cells right of Name stay aligned with the header.
            GUILayout.Space(NameColumnLeadGap);

            // Name (double-click to rename, deferred to next frame)
            DrawRecordingNameCell(texts, ri, rec, committed, indentPx);
            if (captureThisRow) AlignDebugLogLastRect(alignmentDebugRowLog, "rowName");

            // Phase label
            string phaseLabel = RowPhaseLabel(texts, rec);
            if (!string.IsNullOrEmpty(phaseLabel))
            {
                GUIStyle phaseStyle;
                string phaseStyleKey = GetPhaseStyleKey(rec);
                if (phaseStyleKey == "atmo") phaseStyle = phaseStyleAtmo;
                else if (phaseStyleKey == "surface") phaseStyle = phaseStyleSurface;
                else if (phaseStyleKey == "approach") phaseStyle = phaseStyleApproach;
                else if (phaseStyleKey == "space") phaseStyle = phaseStyleSpace;
                else phaseStyle = phaseStyleExo;
                GUILayout.Label(phaseLabel, phaseStyle, KeptGUILayout.Width(ColW_Phase));
            }
            else
            {
                GUILayout.Label("", bodyCellLabel, KeptGUILayout.Width(ColW_Phase));
            }
            if (captureThisRow) AlignDebugLogLastRect(alignmentDebugRowLog, "rowPhase");

            GUILayout.Label(rec.LaunchSiteName ?? "", bodyCellLabel, KeptGUILayout.Width(ColW_Site));
            if (captureThisRow) AlignDebugLogLastRect(alignmentDebugRowLog, "rowSite");

            // Launch Time
            string launchTime = rec.Points.Count > 0
                ? rowFigures.Date(rec.StartUT)
                : "-";
            GUILayout.Label(launchTime, bodyCellLabel, KeptGUILayout.Width(ColW_Launch));

            // Duration
            double dur = rec.EndUT - rec.StartUT;
            GUILayout.Label(rowFigures.Duration(dur), bodyCellLabel, KeptGUILayout.Width(ColW_Dur));
            if (captureThisRow) AlignDebugLogLastRect(alignmentDebugRowLog, "rowDur");

            // Status (#98: merged countdown into status column). Debris shows its ending word
            // too (Destroyed, Landed, ...), like every other row.
            int statusOrder;
            bool statusTextIsTerminalState;
            string statusText = ResolveRecordingStatusText(
                rec, now, out statusOrder, out statusTextIsTerminalState);
            GUIStyle statusStyle = statusOrder == 0 ? statusStyleFuture
                : statusOrder == 1 ? statusStyleActive
                : statusStylePast;

            if (ApplyRecordingVisualStatusText(visualKind, ref statusText, statusTextIsTerminalState))
                statusStyle = GetRecordingVisualStatusStyle(visualKind);

            // Phase 6d-3: Chain status tooltip — show ghost chain info on hover
            string chainStatusTooltip = "";
            var flight = parentUI.Flight;
            if (parentUI.InFlightMode && flight != null)
            {
                string chainStatus = ParsekFlight.GetChainStatusForRecording(
                    flight.ActiveGhostChains, rec);
                if (chainStatus != null)
                    chainStatusTooltip = chainStatus;
            }
            // Where the flight came from (an EVA's vessel), where it ended up, and how high
            // and fast it went lead the hover: they were the old Start / End / MaxAlt /
            // MaxSpd columns, which are gone. The stats are cached per recording.
            string parentVesselName = ResolveParentVesselName(rec, committed);
            GUIContent statusContent = RowStatus(texts, rec, parentVesselName, statusText, GetOrComputeStats(rec),
                GetOrComputeManifestSummary(rec), GetRecordingVisualStatusTooltip(visualKind),
                chainStatusTooltip, ResolveDockPartnerTooltip(rec));
            GUILayout.Label(statusContent, statusStyle, KeptGUILayout.Width(ColW_Status));
            if (captureThisRow) AlignDebugLogLastRect(alignmentDebugRowLog, "rowStatus");

            // No row carries a delete: recordings are never player-deletable (a deletion
            // breaks the timeline and the ledger); the per-row Archive checkbox is the only
            // way to stop seeing one. No row moves a recording between folders either: the
            // folders are the missions' own (owner ruling 2026-12-09).

            // Loop checkbox + Period cell are both gated by ShouldSuppressRowLoopUi
            // (Unfinished Flights virtual group, or a non-loopable recording: debris
            // or a pure orbital coast that is not player-viewable). Render width-stable
            // placeholders when suppressed so the grid stays aligned.
            bool suppressRowLoop = ShouldSuppressRowLoopUi(rec, unfinishedFlightRowDepth > 0);
            if (suppressRowLoop)
            {
                GUILayout.Label("", bodyCellLabel, KeptGUILayout.Width(ColW_Loop));
            }
            else
            {
                // Mutual exclusion (design §0.6): grey the per-recording Loop toggle OFF when
                // this recording's tree is bound to a supply route, and block the commit (this
                // toggle writes Recording.LoopPlayback directly, bypassing MissionStore, so the
                // commit guard is the ONLY thing preventing a per-recording loop on a route tree).
                bool rowRouteBound = IsRecordingRouteBound(rec);
                GUILayout.BeginHorizontal(KeptGUILayout.Width(ColW_Loop));
                GUILayout.FlexibleSpace();
                bool prevRowLoopEnabled = GUI.enabled;
                bool rowRewatchLocked = RewatchEditLock.IsLocked;
                if (rowRouteBound || rowRewatchLocked) GUI.enabled = false;
                bool rowLoopDrawnEnabled = GUI.enabled;
                bool loop = GUILayout.Toggle(
                    rec.LoopPlayback,
                    rowRouteBound
                        ? new GUIContent("", $"Looped by route: {RouteBindingTooltipName(rec)}")
                        : new GUIContent("",
                            "Replay this flight on a repeating schedule. Set how often in the Period column."),
                    rowToggle);
                // Named reason: this row knows exactly which route took its loop over.
                DisabledHoverEcho.CarryLastControl(
                    rowLoopDrawnEnabled,
                    RewatchEditLock.ReasonFirst(rowRewatchLocked, LoopToggleDisabledReason(RouteBindingTooltipName(rec))));
                GUI.enabled = prevRowLoopEnabled;
                GUILayout.FlexibleSpace();
                GUILayout.EndHorizontal();
                if (loop != rec.LoopPlayback)
                {
                    ApplyRecordingLoopToggle(rec, ri, loop, rowRouteBound);
                }
            }
            if (captureThisRow) AlignDebugLogLastRect(alignmentDebugRowLog, "rowLoop");

            // Period: wrapped with Space(BodyCellButtonLeftInset) on the left so
            // val+unit start 10 px into the cell, matching the shifted-right
            // treatment applied to single-button body cells (DrawBodyCenteredButton).
            RowPeriodCell periodCell = ResolveRowPeriodCell(suppressRowLoop, rec.LoopPlayback);
            if (periodCell == RowPeriodCell.Blank)
            {
                GUILayout.Label("", bodyCellLabel, KeptGUILayout.Width(ColW_Period));
            }
            else if (periodCell == RowPeriodCell.BlankWithHover)
            {
                // Loop off: the period means nothing yet, so the cell draws blank rather
                // than a greyed value + unit pair. It still explains itself on hover (the
                // cell is never a silent hover), with the same reason the greyed pair
                // carried.
                GUILayout.Label(
                    new GUIContent("", LoopPeriodBlankCellTooltip(rec)),
                    bodyCellLabel, KeptGUILayout.Width(ColW_Period));
            }
            else
            {
                GUILayout.BeginHorizontal(bodyCellWrapStyle, KeptGUILayout.Width(ColW_Period));
                GUILayout.Space(BodyCellButtonLeftInset);
                DrawLoopPeriodCell(rec, ri);
                GUILayout.EndHorizontal();
            }
            if (captureThisRow) AlignDebugLogLastRect(alignmentDebugRowLog, "rowPeriod");

            // Watch button (flight only)
            if (parentUI.InFlightMode)
            {
                bool hasGhost = flight.HasActiveGhost(ri);
                bool sameBody = flight.IsGhostOnWatchableBody(ri);
                string farRefusal;
                bool inRange = flight.IsGhostWatchableAtRange(ri, out farRefusal);
                bool bodyReadingCurrent = flight.IsGhostBodyReadingCurrent(ri);
                bool isWatching = flight.WatchedRecordingIndex == ri;
                bool canWatch = IsWatchButtonEnabled(hasGhost, sameBody, inRange, rec.IsDebris);

                // Bug #279: log enabled/disabled transitions at INFO level so future
                // playtests can distinguish "user didn't try" from "UI was broken".
                // Mirrors the existing FF/R transition pattern, but at Info because
                // the Watch button is the headline user-facing affordance and the
                // 2026-04-09 playtest report had no usable signal in the verbose-only
                // logs covering the impacted window. Keyed by RecordingId (not row
                // index) so a rewound/truncated recording reusing an old row index
                // doesn't inherit the previous occupant's cached canWatch and emit
                // a spurious transition log line.
                string watchKey = rec.RecordingId;
                if (UpdateWatchButtonTransitionCache(lastCanWatchByRecId, watchKey, canWatch))
                {
                    string reason = GetWatchButtonReason(canWatch, hasGhost, sameBody, inRange, rec.IsDebris, bodyReadingCurrent);
                    ParsekLog.Info("UI",
                        $"Watch button #{ri} \"{rec.VesselName}\" {reason} " +
                        $"(hasGhost={hasGhost} sameBody={sameBody} bodyReadingCurrent={bodyReadingCurrent} inRange={inRange} debris={rec.IsDebris}) " +
                        $"{BuildWatchObservabilitySuffix(flight, ri)}");
                }

                GUI.enabled = ShouldEnableWatchButton(canWatch, isWatching);
                string watchLabel = RecordingWatchLabel(isWatching);
                string watchTooltip = GetWatchButtonTooltip(isWatching, hasGhost, sameBody, inRange, rec.IsDebris, bodyReadingCurrent, farRefusal);
                var watchContent = new GUIContent(watchLabel, watchTooltip);
                if (DrawBodyCenteredButton(watchContent, ColW_Watch))
                {
                    string beforeFocus = flight.DescribeWatchFocusForLogs();
                    string beforeEligibility = flight.DescribeWatchEligibilityForLogs(ri);
                    if (isWatching)
                        flight.ExitWatchMode(endReason: WatchEndWarp.ReasonPlayerStop);
                    else
                        flight.EnterWatchMode(ri);
                    ParsekLog.Info("UI",
                        $"Recording #{ri} W button clicked: {(isWatching ? "exit" : "enter")} watch on \"{rec.VesselName}\" " +
                        $"before={beforeEligibility} beforeFocus={beforeFocus} afterFocus={flight.DescribeWatchFocusForLogs()}");
                }
                GUI.enabled = true;
                if (captureThisRow) AlignDebugLogLastRect(alignmentDebugRowLog, "rowWatch");
            }

            DrawLegacyRewindForwardCell(rec, ri, now, flight);
            if (captureThisRow) AlignDebugLogLastRect(alignmentDebugRowLog, "rowRewind");

            DrawReFlyColumnCell(rec, ri, now);
            if (captureThisRow) AlignDebugLogLastRect(alignmentDebugRowLog, "rowReFly");

            // Hide checkbox
            GUILayout.BeginHorizontal(KeptGUILayout.Width(ColW_Hide));
            GUILayout.FlexibleSpace();
            bool hidden = RewatchEditLock.Toggle("recording-archive", rec.Hidden,
                new GUIContent("",
                    "Archive this recording so it drops out of the list while the Archive filter is on. Nothing is deleted."),
                rowToggle);
            GUILayout.FlexibleSpace();
            GUILayout.EndHorizontal();
            if (captureThisRow) AlignDebugLogLastRect(alignmentDebugRowLog, "rowArchive");
            if (hidden != rec.Hidden)
            {
                ApplyRecordingArchiveToggle(rec, hidden);
            }

            GUILayout.EndHorizontal();
            rowList.EndRow();

            if (captureThisRow && Event.current.type == EventType.Repaint)
            {
                FinishAlignmentDebugRowCapture();
            }

            return false;
        }

        /// <summary>
        /// True when a leaf row draws nothing: the recording is inactive for display
        /// (superseded by the given relations, else the scenario's, or rewind-retired), or it
        /// is archived while the Archive filter is on. A row of the Unfinished Flights folder is
        /// never filtered: a safe ship may be archived, and once it crashes it is listed
        /// (rewind design 1.9), so the folder must not count a row it does not draw.
        /// </summary>
        internal static bool ShouldSkipRecordingRow(Recording rec,
            IReadOnlyList<RecordingSupersedeRelation> supersedes, bool inUnfinishedFlights = false)
        {
            if (IsInactiveForDisplay(
                    rec,
                    supersedes ?? CurrentRecordingSupersedesForDisplay(),
                    CurrentRecordingRewindRetirementsForDisplay())) return true;
            if (rec.Hidden && GroupHierarchyStore.HideActive && !inUnfinishedFlights) return true;
            return false;
        }

        /// <summary>
        /// Cross-link: when this row is the one a cross-link asked to scroll to, records its
        /// rendered row index for the deferred scroll and clears the request; every drawn
        /// row advances the rendered-row counter.
        /// </summary>
        internal void TrackCrossLinkRow(Recording rec)
        {
            if (!string.IsNullOrEmpty(pendingScrollToRecordingId) &&
                rec.RecordingId == pendingScrollToRecordingId)
            {
                pendingScrollRowIndex = renderedRowCounter;
                ParsekLog.Verbose("UI",
                    $"Cross-link: found \"{rec.VesselName}\" at rendered row {renderedRowCounter}");
                pendingScrollToRecordingId = null;
            }
            renderedRowCounter++;
        }

        /// <summary>
        /// Writes a row Enable checkbox change through the shared playback writer and logs it,
        /// naming the segment phase when the row has one.
        /// </summary>
        internal static void ApplyRecordingPlaybackEnabledToggle(Recording rec, bool enabled)
        {
            if (RewatchEditLock.RefuseEdit("recording-enable"))
                return;
            // GUI-P1: the sole writer, shared with the select-all / group / chain-block
            // toggles below so all four hide and restore identically.
            RecordingStore.SetRecordingPlaybackEnabled(rec, enabled);
            ParsekLog.Info("UI", $"Recording '{rec.VesselName}' playback {(enabled ? "enabled" : "disabled")}" +
                (!string.IsNullOrEmpty(rec.SegmentPhase) ? $" (segment: {RecordingSegmentLabels.GetSegmentPhaseLabel(rec)})" : ""));
        }

        /// <summary>
        /// Applies the visual-kind wording to a row's Status text. Returns true when the cell
        /// should also take the visual-kind style: the text changed and it is not an ending
        /// word (an ending word keeps its own style with the suffix appended).
        /// </summary>
        internal static bool ApplyRecordingVisualStatusText(RecordingVisualKind visualKind,
            ref string statusText, bool statusTextIsTerminalState)
        {
            string visualStatusText = FormatRecordingVisualStatusText(
                visualKind, statusText, statusTextIsTerminalState);
            if (visualStatusText != statusText)
            {
                statusText = visualStatusText;
                if (!statusTextIsTerminalState)
                    return true;
            }
            return false;
        }

        /// <summary>
        /// The row Status cell's hover: where the flight started and ended, its stats, its
        /// manifest, the visual-kind note, the ghost chain status and the dock partner, in
        /// that order; the column's own explanation when the row composed nothing, so the
        /// cell is never a silent hover.
        /// </summary>
        internal static string ComposeRecordingStatusTooltip(string statusPlaceTooltip,
            string statusStatsTooltip, string manifestSummary, string visualStatusTooltip,
            string chainStatusTooltip, string dockPartnerTooltip)
        {
            string statusTooltip = CombineTooltipText(
                CombineTooltipText(
                    CombineTooltipText(statusPlaceTooltip, statusStatsTooltip),
                    manifestSummary),
                CombineTooltipText(
                    CombineTooltipText(
                        visualStatusTooltip,
                        chainStatusTooltip),
                    dockPartnerTooltip));
            // Fall back to the column's own explanation when this row composed nothing
            // specific, so the cell is never a silent hover.
            if (string.IsNullOrEmpty(statusTooltip))
                statusTooltip = "How this flight is doing: counting down to launch, flying now, or how it ended.";
            return statusTooltip;
        }

        /// <summary>
        /// Writes a row Loop toggle change. A route-bound recording is refused and logged (the
        /// toggle writes Recording.LoopPlayback directly, so this guard is the only thing
        /// keeping a per-recording loop off a route tree); otherwise the flag and its auto loop
        /// range are written and, when looping turns off, a period field focused on this row
        /// is released.
        /// </summary>
        internal void ApplyRecordingLoopToggle(Recording rec, int ri, bool loop, bool rowRouteBound)
        {
            if (RewatchEditLock.RefuseEdit("recording-loop"))
                return;
            if (rowRouteBound)
            {
                ParsekLog.Info("RouteGuard",
                    $"Recordings-tab per-recording Loop blocked for '{rec.VesselName}' " +
                    $"(tree={rec.TreeId} bound by route); request={loop} ignored");
            }
            else
            {
                rec.LoopPlayback = loop;
                ApplyAutoLoopRange(rec, loop);
                if (!loop && loopPeriodFocusedRi == ri)
                    loopPeriodFocusedRi = -1;
                ParsekLog.Info("UI", $"Recording '{rec.VesselName}' loop playback set to {loop}");
            }
        }

        /// <summary>What a row's Period cell draws.</summary>
        internal enum RowPeriodCell
        {
            /// <summary>A blank placeholder: the row has no Loop UI.</summary>
            Blank,
            /// <summary>A blank cell that explains itself on hover: Loop is off.</summary>
            BlankWithHover,
            /// <summary>The period value and unit.</summary>
            Value,
        }

        /// <summary>
        /// A row's Period cell: blank when the row's Loop UI is suppressed, a blank cell with a
        /// hover while Loop is off (the period means nothing yet), else the value and unit.
        /// </summary>
        internal static RowPeriodCell ResolveRowPeriodCell(bool suppressRowLoop, bool loopPlayback)
        {
            if (suppressRowLoop)
                return RowPeriodCell.Blank;
            else if (!loopPlayback)
                return RowPeriodCell.BlankWithHover;
            else
                return RowPeriodCell.Value;
        }

        /// <summary>The row Watch button's label: starred while this row is the one watched.</summary>
        internal static string RecordingWatchLabel(bool isWatching)
        {
            return isWatching ? "W*" : "W";
        }

        /// <summary>
        /// Ends the alignment-debug capture of the first drawn row: marks it captured, logs
        /// its cell rects, and disarms the capture once the header was captured too.
        /// </summary>
        internal void FinishAlignmentDebugRowCapture()
        {
            alignmentDebugRowCaptured = true;
            ParsekLog.Info("UI", "AlignDbg ROW: " + alignmentDebugRowLog.ToString());
            if (alignmentDebugHeaderCaptured) alignmentDebugArmed = false;
        }

        /// <summary>
        /// Writes a row Archive toggle change, or refuses a hide of an Unfinished Flight
        /// (warning plus a screen message); the recording's Hidden flag then stays unchanged.
        /// </summary>
        internal void ApplyRecordingArchiveToggle(Recording rec, bool hidden)
        {
            if (RewatchEditLock.RefuseEdit("recording-archive"))
                return;
            // Phase 14 of Rewind-to-Staging (design §7.33 / §7.30): an
            // Unfinished Flight is a diagnostic of an unresolved split
            // sibling. Hiding would sweep the re-fly opportunity out of
            // the player's view, so we refuse the toggle + toast a clear
            // warning. The recording's Hidden flag stays unchanged.
            // The gate is the classifier alone (no depth check) so normal-
            // list RP-backed rows refuse hide just like the virtual group
            // rows. A safe ship with an open slot is not listed and may be
            // archived (design 1.9). The answer is cheap (single RewindPoints scan)
            // so the accept-side branch tolerates this per-row call.
            //
            // The direction is now part of the gate (finding P17, mirror
            // half): only HIDING is refused. Refusing the un-hide too - which
            // the undirected check did - would keep a flight that is ALREADY
            // buried buried, the exact opposite of "rewind access must remain
            // visible", and it is the only way back for a row an older build's
            // ungated group hide-all wrote Hidden over.
            if (IsArchiveRefusedForUnfinishedFlight(
                    hidden, EffectiveState.IsListedUnfinishedFlight(rec)))
            {
                ParsekLog.Warn("UnfinishedFlights",
                    $"Hide refused for Unfinished Flight rec={rec.RecordingId ?? "<no-id>"} " +
                    $"vessel='{rec.VesselName}': rewind access must remain visible (design §7.33)");
                ParsekLog.ScreenMessage(
                    $"Cannot archive '{rec.VesselName}': it is an Unfinished Flight. " +
                    "Fly it again or press Seal first.",
                    4f);
            }
            else
            {
                rec.Hidden = hidden;
                NotifyTimelineOfArchiveChange();
                ParsekLog.Info("UI", $"Recording '{rec.VesselName}' hidden={hidden}");
            }
        }

        /// <summary>
        /// Draws the Name column cell for a recording row, handling indent,
        /// inline rename text field, double-click-to-rename, and auto-focus.
        /// </summary>
        private void DrawRecordingNameCell(RecordingRowTexts texts, int ri, Recording rec,
            IReadOnlyList<Recording> committed, float indentPx)
        {
            // Indent inside Name column for grouped/chained subitems.
            if (indentPx > 0f) GUILayout.Space(indentPx);
            if (renamingRecordingId != null && renamingRecordingId == rec.RecordingId)
            {
                bool submitRec = Event.current.type == EventType.KeyDown &&
                    (Event.current.keyCode == KeyCode.Return || Event.current.keyCode == KeyCode.KeypadEnter);
                bool cancelRec = Event.current.type == EventType.KeyDown &&
                    Event.current.keyCode == KeyCode.Escape;

                GUI.SetNextControlName("RecRename");
                renamingRecordingText = GUILayout.TextField(renamingRecordingText, rowTextField,
                    KeptGUILayout.Fill);
                EditFieldClickAway.CaptureLastControl(ref activeRenameRect);

                // Auto-focus once on first frame
                if (!renamingRecordingFocused)
                {
                    GUI.FocusControl("RecRename");
                    renamingRecordingFocused = true;
                }

                if (submitRec)
                {
                    CommitRecordingRename(committed);
                    Event.current.Use();
                }
                else if (cancelRec)
                {
                    renamingRecordingId = null;
                    activeRenameRect = default;
                    Event.current.Use();
                }
            }
            else
            {
                // The invisible caret slot, so the name starts where a sibling folder's or
                // block's name starts after its caret (TreeCaret). MinWidth(0): a name that
                // does not wrap would otherwise demand its full width and push the columns.
                bool renameLocked = RewatchEditLock.IsLocked;
                bool nameClicked = GUILayout.Button(
                        RowName(texts, rec),
                        rowNameLabel, KeptGUILayout.Fill);
                // The name stays live; while a rewatch runs its hover says the
                // rename is refused, published over the button's own.
                DisabledHoverEcho.CarryLastControl(!renameLocked, RewatchEditLock.RenameLockedHover);
                if (nameClicked)
                {
                    float now2 = Time.realtimeSinceStartup;
                    bool doubleClick = lastClickedRecordingId != null && lastClickedRecordingId == rec.RecordingId
                        && now2 - lastClickTime < DoubleClickThreshold;
                    if (doubleClick && RewatchEditLock.RefuseEdit("recording-rename"))
                    {
                        lastClickedRecordingId = null;
                    }
                    else if (doubleClick)
                    {
                        // Commit any active rename first
                        if (renamingRecordingId != null)
                            CommitRecordingRename(committed);
                        if (renamingGroup != null)
                            CommitGroupRename(renamingGroup);
                        renamingRecordingId = rec.RecordingId;
                        renamingRecordingText = rec.VesselName ?? "";
                        renamingRecordingFocused = false;
                        lastClickedRecordingId = null;
                    }
                    else
                    {
                        lastClickedRecordingId = rec.RecordingId;
                        lastClickTime = now2;
                    }
                }
            }
        }

        /// <summary>
        /// Tree-branch glyph prefix for a Missions tab subentry (vessel rows, foreign
        /// docks). <paramref name="isLast"/> picks the corner glyph; every other sibling
        /// gets the tee glyph. Mirrors the Kerbals roster window style (see
        /// KerbalsWindowUI.FormatRosterChainMemberText). The Recordings tab draws no
        /// connectors (owner, 2026-12-04); its rows indent by <see cref="RowIndent"/>.
        /// </summary>
        internal static string TreeConnector(bool isLast)
        {
            return isLast ? TreeConnectorLast : TreeConnectorMid;
        }

        internal static float ConnectorWidth()
        {
            if (cachedConnectorWidth > 0f) return cachedConnectorWidth;
            if (GUI.skin == null) return 15f; // skin only valid inside OnGUI
            GUIStyle style = GUI.skin.label;
            float w = style.CalcSize(new GUIContent(TreeConnectorMid)).x
                    - style.CalcSize(GUIContent.none).x;
            if (w <= 0f) return 15f;
            cachedConnectorWidth = w;
            return w;
        }

        // Blank indent before a connector item's OWN label (group / chain /
        // virtual header). A depth-D item leaves D-1 connector-width steps blank;
        // the connector itself fills the Dth step. Depth 0 (top level) has no
        // connector and no indent.
        internal static float SelfConnectorIndent(int depth)
        {
            return Math.Max(0, depth - 1) * ConnectorWidth();
        }

        /// <summary>One tree level of indent in the Recordings tab's Name column: the Mission
        /// Profile window's step (owner, 2026-12-04: indent like the Profile window).</summary>
        internal const float RowIndentPerDepth = MissionProfileWindowUI.IndentPerDepth;

        /// <summary>The blank indent before a Recordings tab row's caret (or its invisible
        /// slot) at tree depth <paramref name="depth"/>; depth 0 is the top level. Pure.</summary>
        internal static float RowIndent(int depth)
        {
            return Math.Max(0, depth) * RowIndentPerDepth;
        }

        /// <summary>
        /// Draws a chain block (header + members). Returns true if the recording list was modified.
        /// </summary>
        private bool DrawChainBlock(string chainId, List<int> members, int depth,
            IReadOnlyList<Recording> committed, double now,
            IReadOnlyList<RecordingSupersedeRelation> supersedes = null)
        {
            string chainName = members.Count > 0 ? committed[members[0]].VesselName : null;
            return DrawRecordingBlock(chainId, chainName, members, depth,
                committed, now, chainId, "Chain", supersedes);
        }

        private bool DrawGroupedRecordingBlock(string blockKey, string blockName, List<int> members, int depth,
            IReadOnlyList<Recording> committed, double now,
            IReadOnlyList<RecordingSupersedeRelation> supersedes = null)
        {
            return DrawRecordingBlock(blockKey, blockName, members, depth,
                committed, now, null, "Block", supersedes);
        }

        private bool DrawRecordingBlock(string blockId, string blockName, List<int> members, int depth,
            IReadOnlyList<Recording> committed, double now, string chainIdForPopup, string logKind,
            IReadOnlyList<RecordingSupersedeRelation> supersedes = null)
        {
            if (members == null || members.Count == 0)
                return false;

            if (GroupHierarchyStore.HideActive)
            {
                bool anyVisible = false;
                for (int m = 0; m < members.Count; m++)
                    if (!committed[members[m]].Hidden) { anyVisible = true; break; }
                if (!anyVisible) return false;
            }

            bool expanded = expandedChains.Contains(blockId);
            bool headerDrawn = rowList.BeginRow(new VisibleRowKey(blockId, null, RowKindBlock));
            if (!headerDrawn && !expanded) return false;

            if (string.IsNullOrEmpty(blockName)) blockName = logKind;
            string logId = !string.IsNullOrEmpty(chainIdForPopup) ? chainIdForPopup : blockName;

            // What the header's Rewind / Forward cell offers; the rows below compare against it.
            int forwardIdx = FindAggregateForwardRecordingIndex(members, committed, now);
            int blockRewindIdx = forwardIdx >= 0
                ? -1
                : FindAggregateLegacyRewindRecordingIndex(members, committed, now);
            // Shown once: the block's target is usually the very launch its mission folder
            // already offers, so under that folder the block draws a blank cell.
            bool blockTimeSuppressed = forwardIdx >= 0
                ? IsTimeTargetShownByEnclosingRow(forwardIdx, enclosingForwardTargetIdx)
                : IsTimeTargetShownByEnclosingRow(blockRewindIdx, enclosingRewindTargetIdx);
            LogEnclosingTimeSuppressionTransition("block:" + blockId, blockTimeSuppressed,
                $"{logKind} '{logId}'");
            if (headerDrawn)
            {
                DrawRecordingBlockHeaderRow(blockId, blockName, members, depth, committed, now, logId, logKind,
                    expanded, forwardIdx, blockRewindIdx, blockTimeSuppressed);
                rowList.EndRow();
            }

            if (expanded)
            {
                int savedEnclosingRewind = enclosingRewindTargetIdx;
                int savedEnclosingForward = enclosingForwardTargetIdx;
                ResolveChildEnclosingTimeTargets(
                    forwardIdx, blockRewindIdx, blockTimeSuppressed,
                    savedEnclosingForward, savedEnclosingRewind,
                    out enclosingForwardTargetIdx, out enclosingRewindTargetIdx);
                try
                {
                    // Section headers (design-mission-profile.md 4.9) go between the block
                    // header and its rows, at the rows' former level; a row under a drawn
                    // header moves one level in, any other row keeps its place.
                    SectionRowGrouping sections = GetBlockSectionGrouping(blockId, members, committed);
                    SectionLayoutStep[] sectionLayout = PlanBlockSectionLayout(sections, members, committed, supersedes);
                    for (int m = 0; m < members.Count; m++)
                    {
                        SectionLayoutStep step = sectionLayout != null ? sectionLayout[m] : default(SectionLayoutStep);
                        if (step.Header != null)
                            DrawSectionHeaderRow(step.Header, RowIndent(depth + 1));
                        if (DrawRecordingRow(members[m], committed, now,
                            RowIndent(step.Nested ? depth + 2 : depth + 1), supersedes))
                            return true;
                    }
                }
                finally
                {
                    enclosingRewindTargetIdx = savedEnclosingRewind;
                    enclosingForwardTargetIdx = savedEnclosingForward;
                }
            }
            return false;
        }

        // A block's header row: the block of one vessel's recordings.
        private void DrawRecordingBlockHeaderRow(string blockId, string blockName, List<int> members, int depth,
            IReadOnlyList<Recording> committed, double now, string logId, string logKind,
            bool expanded, int forwardIdx, int blockRewindIdx, bool blockTimeSuppressed)
        {
            float indent = RowIndent(depth);

            GUILayout.BeginHorizontal(parentUI.GetTableRowStyle());

            int blockEnabledCount = 0;
            for (int m = 0; m < members.Count; m++)
                if (committed[members[m]].PlaybackEnabled) blockEnabledCount++;
            bool blockAllEnabled = members.Count > 0 && blockEnabledCount == members.Count;
            bool blockNewEnabled = RewatchEditLock.Toggle("recordings-block-enable", blockAllEnabled,
                new GUIContent("",
                    "Turn ghost playback on or off for every segment of this flight."),
                rowToggle, KeptGUILayout.Width(ColW_Enable));
            if (blockNewEnabled != blockAllEnabled && !RewatchEditLock.RefuseEdit("recordings-block-enable"))
            {
                for (int m = 0; m < members.Count; m++)
                    RecordingStore.SetRecordingPlaybackEnabled(committed[members[m]], blockNewEnabled);
                ParsekLog.Info("UI", $"{logKind} '{logId}' playback set to {blockNewEnabled} ({members.Count} recordings)");
            }

            // Use the same empty-label spacer as DrawGroupTree (the # cell's style, which is
            // also what subitem rows use) so the triangle's X position in this chain/block
            // header matches sibling group headers and subitems in the column below.
            GUILayout.Label("", indexRowStyle, KeptGUILayout.Width(ColW_Index));

            // Lead-gap before Name column (see DrawRecordingRow for rationale).
            GUILayout.Space(NameColumnLeadGap);

            if (indent > 0f) GUILayout.Space(indent);

            string arrow = expanded ? "\u25bc" : "\u25b6";

            double blockStart = double.MaxValue, blockEnd = double.MinValue;
            for (int m = 0; m < members.Count; m++)
            {
                var mr = committed[members[m]];
                if (mr.StartUT < blockStart) blockStart = mr.StartUT;
                if (mr.EndUT > blockEnd) blockEnd = mr.EndUT;
            }

            if (GUILayout.Button(
                new GUIContent($"{arrow} {blockName} ({members.Count})",
                    "Click to expand or collapse the individual segments of this flight."),
                rowBlockHeaderLabel, KeptGUILayout.Fill))
            {
                if (expanded) expandedChains.Remove(blockId);
                else expandedChains.Add(blockId);
                ParsekLog.Verbose("UI",
                    $"{logKind} '{blockName}' {(expanded ? "collapsed" : "expanded")} ({members.Count} recordings)");
            }

            GUILayout.Label("", bodyCellLabel, KeptGUILayout.Width(ColW_Phase));

            string blockSite = committed[members[0]].LaunchSiteName;
            GUILayout.Label(blockSite ?? "", bodyCellLabel, KeptGUILayout.Width(ColW_Site));

            GUILayout.Label(blockStart < double.MaxValue
                ? rowFigures.Date(blockStart) : "-",
                bodyCellLabel, KeptGUILayout.Width(ColW_Launch));

            GUILayout.Label(rowFigures.Duration(blockEnd - blockStart), bodyCellLabel, KeptGUILayout.Width(ColW_Dur));

            string blockStatusText;
            int blockStatusOrder;
            GetChainStatus(members, committed, now, out blockStatusText, out blockStatusOrder);
            GUIStyle blockStatusStyle = blockStatusOrder == 0 ? statusStyleFuture
                : blockStatusOrder == 1 ? statusStyleActive
                : statusStylePast;
            GUILayout.Label(blockStatusText, blockStatusStyle, KeptGUILayout.Width(ColW_Status));

            // Aggregate Loop toggle. Chain/block writes call ApplyAutoLoopRange
            // (auto-narrow on enable, clear on disable), matching the per-row
            // toggle; see BulkSetLoopPlayback.
            //
            // Mutual exclusion (design §0.6): grey OFF + block the chain/block loop when
            // ANY member lives on a route-bound tree (safe default).
            bool blockRouteBound = AnyRecordingRouteBound(committed, members);
            var blockLoopAgg = ComputeLoopAggregate(committed, members);
            if (blockLoopAgg.SuppressToggle)
            {
                GUILayout.Label("", bodyCellLabel, KeptGUILayout.Width(ColW_Loop));
            }
            else
            {
                GUILayout.BeginHorizontal(KeptGUILayout.Width(ColW_Loop));
                GUILayout.FlexibleSpace();
                bool prevBlockLoopEnabled = GUI.enabled;
                bool blockRewatchLocked = RewatchEditLock.IsLocked;
                if (blockRouteBound || blockRewatchLocked) GUI.enabled = false;
                bool blockLoopDrawnEnabled = GUI.enabled;
                bool blockNewLoop = GUILayout.Toggle(
                    blockLoopAgg.AllLoop,
                    blockRouteBound
                        ? new GUIContent("", "Looped by route")
                        : new GUIContent("",
                            "Replay every segment of this flight together on a repeating schedule."),
                    rowToggle);
                DisabledHoverEcho.CarryLastControl(
                    blockLoopDrawnEnabled,
                    RewatchEditLock.ReasonFirst(blockRewatchLocked, LoopToggleDisabledReason(null)));
                GUI.enabled = prevBlockLoopEnabled;
                GUILayout.FlexibleSpace();
                GUILayout.EndHorizontal();
                if (blockNewLoop != blockLoopAgg.AllLoop
                    && !RewatchEditLock.RefuseEdit("recordings-block-loop"))
                {
                    if (blockRouteBound)
                    {
                        ParsekLog.Info("RouteGuard",
                            $"Recordings-tab {logKind} Loop blocked for '{logId}' (a member is on a route-bound tree); request={blockNewLoop} ignored");
                    }
                    else
                    {
                        int blockWritten = BulkSetLoopPlayback(committed, members, blockNewLoop, applyAutoRange: true);
                        ParsekLog.Info("UI", $"{logKind} '{logId}' loop set to {blockNewLoop} ({blockWritten} recordings)");
                    }
                }
            }
            GUILayout.Label("", bodyCellLabel, KeptGUILayout.Width(ColW_Period));
            if (parentUI.InFlightMode) GUILayout.Label("", bodyCellLabel, KeptGUILayout.Width(ColW_Watch));

            // Rewind / Forward button for chain and grouped recording blocks.
            // These rows aggregate recordings, so surface the same temporal
            // affordance as the recordings they contain.
            bool isRecording = parentUI.InFlightMode && parentUI.Flight.IsRecording;
            if (blockTimeSuppressed)
            {
                GUILayout.Label("", bodyCellLabel, KeptGUILayout.Width(ColW_Rewind));
            }
            else if (forwardIdx >= 0)
            {
                var forwardRec = committed[forwardIdx];
                string ffReason;
                bool canFF = RewindLauncher.CanFastForward(forwardRec, out ffReason, isRecording: isRecording);
                GUI.enabled = canFF;
                string tooltip = canFF ? "Fast-forward to this launch" : ffReason;
                if (DrawRewindColumnButton(new GUIContent(FastForwardActionLabel, tooltip)))
                {
                    ParsekLog.Info("UI", $"{logKind} '{logId}' Forward button: #{forwardIdx} \"{forwardRec.VesselName}\"");
                    ShowFastForwardConfirmation(forwardRec);
                }
                GUI.enabled = true;
            }
            else if (blockRewindIdx >= 0)
            {
                int rewindIdx = blockRewindIdx;
                var rewindRec = committed[rewindIdx];
                string rewindReason;
                bool canRewind = RewindLauncher.CanRewind(rewindRec, out rewindReason, isRecording: isRecording);
                GUI.enabled = canRewind;
                string targetName = string.IsNullOrEmpty(rewindRec.VesselName)
                    ? "this launch"
                    : rewindRec.VesselName;
                string tooltip = canRewind ? $"Rewind to launch: {targetName}" : rewindReason;
                if (DrawRewindColumnButton(new GUIContent(RewindActionLabel, tooltip)))
                {
                    ParsekLog.Info("UI", $"{logKind} '{logId}' Rewind button: #{rewindIdx} \"{rewindRec.VesselName}\"");
                    ShowRewindConfirmation(rewindRec);
                }
                GUI.enabled = true;
            }
            else
            {
                GUILayout.Label("", bodyCellLabel, KeptGUILayout.Width(ColW_Rewind));
            }
            GUILayout.Label("", bodyCellLabel, KeptGUILayout.Width(ColW_ReFly));
            GUILayout.Label("", bodyCellLabel, KeptGUILayout.Width(ColW_Hide));

            GUILayout.EndHorizontal();
        }

        // Per-recording cache of the Status hover's used / carried clause. The six manifests
        // are replaced (never mutated in place) when a recording finalizes or is edited, so a
        // reference compare is enough to notice a change without rebuilding the string for
        // every row on every frame.
        private sealed class ManifestSummaryCacheEntry
        {
            internal object StartResources, EndResources, StartInventory, EndInventory, StartCrew, EndCrew;
            internal int StoreVersion;
            internal string Text;
        }

        private readonly Dictionary<Recording, ManifestSummaryCacheEntry> manifestSummaryCache =
            new Dictionary<Recording, ManifestSummaryCacheEntry>();

        private string GetOrComputeManifestSummary(Recording rec)
        {
            if (rec == null) return null;
            // The start amounts of a flight cut into pieces are on another row, so an answer
            // holds for one state of the committed list.
            if (manifestSummaryCache.TryGetValue(rec, out var cached)
                && cached.StoreVersion == RecordingStore.StateVersion
                && ReferenceEquals(cached.StartResources, rec.StartResources)
                && ReferenceEquals(cached.EndResources, rec.EndResources)
                && ReferenceEquals(cached.StartInventory, rec.StartInventory)
                && ReferenceEquals(cached.EndInventory, rec.EndInventory)
                && ReferenceEquals(cached.StartCrew, rec.StartCrew)
                && ReferenceEquals(cached.EndCrew, rec.EndCrew))
                return cached.Text;

            if (manifestSummaryCache.Count > 4096)
                manifestSummaryCache.Clear();
            Recording start = EndFacts.StartOf(rec, RecordingChainQueries.GetChainPredecessor);
            string text = RecordingsTableFormatters.FormatManifestChangeSummary(
                start?.StartResources, rec.EndResources,
                start?.StartInventory, rec.EndInventory,
                start?.StartCrew, rec.EndCrew,
                ResolveResourceDisplayName, ResolvePartDisplayName);
            manifestSummaryCache[rec] = new ManifestSummaryCacheEntry
            {
                StartResources = rec.StartResources,
                EndResources = rec.EndResources,
                StartInventory = rec.StartInventory,
                EndInventory = rec.EndInventory,
                StartCrew = rec.StartCrew,
                EndCrew = rec.EndCrew,
                StoreVersion = RecordingStore.StateVersion,
                Text = text,
            };
            ParsekLog.VerboseRateLimited("UI", "recordings-manifest-summary",
                $"Recordings: Status hover used/carried clause built rec={rec.RecordingId ?? "<no-id>"} " +
                $"empty={(text == null ? "1" : "0")}");
            return text;
        }

        // Stock display name of a resource ("Liquid Fuel"), or null to keep the internal name.
        private static string ResolveResourceDisplayName(string resourceName)
        {
            try
            {
                var def = PartResourceLibrary.Instance?.GetDefinition(resourceName);
                string name = def?.displayName;
                // An unresolved localization tag reads worse than the internal name.
                return string.IsNullOrEmpty(name) || name.StartsWith("#", StringComparison.Ordinal)
                    ? null : name;
            }
            catch (Exception)
            {
                return null;
            }
        }

        // Stock title of an inventory part ("OX-STAT Photovoltaic Panels"), or null to keep the
        // internal name. Part names are dot-form at runtime.
        private static string ResolvePartDisplayName(string partName)
        {
            try
            {
                if (string.IsNullOrEmpty(partName)) return null;
                return PartLoader.getPartInfoByName(partName.Replace('_', '.'))?.title;
            }
            catch (Exception)
            {
                return null;
            }
        }

        private RecordingStats GetOrComputeStats(Recording rec)
        {
            if (rec.CachedStats.HasValue && rec.CachedStatsPointCount == rec.Points.Count)
                return rec.CachedStats.Value;

            Func<string, double[]> bodyLookup = name =>
            {
                var body = FlightGlobals.GetBodyByName(name);
                if (body == null) return null;
                return new double[] { body.Radius, body.gravParameter };
            };

            var stats = RecordingStatsCalculator.ComputePeakStats(rec, bodyLookup);
            rec.CachedStats = stats;
            rec.CachedStatsPointCount = rec.Points.Count;
            return stats;
        }
    }
}
