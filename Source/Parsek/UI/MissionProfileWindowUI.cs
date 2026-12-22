using System;
using System.Collections.Generic;
using System.Globalization;
using System.Runtime.CompilerServices;
using UnityEngine;

namespace Parsek
{
    /// <summary>
    /// The Mission Profile window ("Parsek - Profile: &lt;mission&gt;",
    /// docs/dev/design-mission-profile.md sections 2.2 to 2.5 and 6): what one mission's
    /// flight did as a tree of phases, burns and events, opened from a mission's Profile
    /// button on the Missions tab. Rows come from the pure
    /// <see cref="MissionProfileBuilder.BuildProfile"/> over the request its handed-in
    /// request builder fills (<c>StructureListWindowUI.BuildProfileRequest</c>); this window
    /// draws the rows the builder formatted and keeps the collapse state. Read-only.
    ///
    /// <para>The frame (rect, resize, scaled draw, input lock) is the Log's
    /// (<see cref="LogTableWindowFrame"/>), and the body follows the Log's table: boxed
    /// header row, forced-scrollbar scroll view, the single-line hover strip, Close. One
    /// instance: reopening it from another mission retargets it. Not in the Basic close set,
    /// like the Log: it is reachable in both modes.</para>
    /// </summary>
    internal class MissionProfileWindowUI : IMissionProfileWindow
    {
        private readonly ParsekUI parentUI;
        private readonly LogTableWindowFrame frame;
        private bool isOpen;
        private Vector2 scrollPos;

        /// <summary>The window-id key, named once for the window call and the seam's
        /// window handle (<c>UiAction op=find</c> scopes a captured tree by it).</summary>
        internal const string WindowIdKey = "ParsekMissionProfile";
        private const string InputLockId = "Parsek_MissionProfileWindow";
        private const string LogName = "Profile window";

        internal const float DefaultWindowWidth = 1160f;
        internal const float DefaultWindowHeight = 640f;
        internal const float MinWindowWidth = 480f;
        internal const float MinWindowHeight = 160f;

        /// <summary>How far the first-open rect sits from the Mission Log's, down and right,
        /// so both can be open without covering each other.</summary>
        internal const float CascadeOffset = 80f;

        // Column widths (design 2.3). Element expands.
        internal const float ColW_Time = 130f; // "T+12y 371d 1:51:18"
        internal const float ColW_Location = 150f;
        internal const float ColW_Duration = 80f;
        internal const float ColW_Spent = 80f;
        internal const float ColW_Left = 80f;
        internal const float ColW_Result = 190f;
        // One tree level of indent in the Element cell, and the caret's slot.
        internal const float IndentPerDepth = 14f;
        internal const float CaretSlotWidth = 18f;
        // The rewatch's jump column (design-mission-rewatch.md 13), drawn first, only in a rewatch
        // of this window's mission. The drawn width is the widest of the header, the warp button
        // and the stop button as the styles measure them, never below this floor.
        internal const float ColW_JumpMin = 64f;
        internal const string JumpColumnHeader = "Warp to...";
        // Horizontal space around the measured content, so a button never touches its neighbour.
        internal const float JumpColumnSlackPx = 6f;

        internal const string CaretExpandedTooltip = "Collapse this element.";
        internal const string CaretCollapsedTooltip = "Expand this element.";

        // Current target and the built profile (rebuilt on open and when the change
        // signature moves, never per frame).
        private string treeId;
        private string missionId;
        private string title = "";
        private int changeSignature;
        private MissionProfile profile;
        private List<MissionProfileRow> rows = new List<MissionProfileRow>();
        // Indices into `rows` of the rows no collapsed ancestor hides, re-derived when the
        // rows or the collapse set change.
        private List<int> visibleRows = new List<int>();
        // The carets the player flipped from their starting state, for the session, keyed by
        // mission id + element key (design 2.5): a row is collapsed when it is listed here
        // XOR it starts collapsed (a burn group, MissionProfileRow.StartsCollapsed).
        private readonly HashSet<string> collapsedKeys = new HashSet<string>(StringComparer.Ordinal);
        // The keys of the current rows whose caret starts closed.
        private HashSet<string> startsCollapsedKeys = new HashSet<string>(StringComparer.Ordinal);

        private readonly TooltipEchoBox tooltipEcho =
            new TooltipEchoBox(TooltipEchoBox.DefaultSpacing, TooltipEchoBox.SingleLine);

        private GUIStyle bodyCellLabel;
        private GUIStyle bodyCellLabelSource;
        private GUIStyle emptyBodyCellLabel;
        private GUIStyle strongCellLabel;
        private GUIStyle currentRowCellLabel;
        private GUIStyle spentCellLabel;
        private GUIStyle caretStyle;
        // The jump cell's button: the skin button at its default height, horizontal margin zeroed.
        private GUIStyle jumpButtonStyle;
        private float jumpColumnWidth = ColW_JumpMin;

        private readonly Func<Mission, RecordingTree, MissionProfileRequest> requestBuilder;

        /// <summary><paramref name="requestBuilder"/> fills the builder's request from live
        /// data (<c>StructureListWindowUI.BuildProfileRequest</c>, beside the Log's resolvers
        /// it reads). Handed in by <see cref="ParsekWindowSet"/>, so this window names neither
        /// the Missions tab nor the Log and stays out of the window set's dependency cycle.</summary>
        internal MissionProfileWindowUI(ParsekUI parentUI,
            Func<Mission, RecordingTree, MissionProfileRequest> requestBuilder)
        {
            this.parentUI = parentUI;
            this.requestBuilder = requestBuilder;
            frame = new LogTableWindowFrame(WindowIdKey, InputLockId, LogName, "MissionProfile",
                MinWindowWidth, MinWindowHeight);
        }

        public bool IsOpen
        {
            get { return isOpen; }
            set { isOpen = value; }
        }

        /// <summary>The live window rect (the seam's <c>op=rect</c> and an in-game test).</summary>
        internal Rect WindowRectForTesting
        {
            get { return frame.WindowRect; }
            set { frame.WindowRect = value; }
        }

        /// <summary>How many rows the last open or rebuild produced, Summary included (the
        /// seam's <c>op=target</c> reports it as <c>steps=</c>).</summary>
        internal int StepCountForTesting => rows != null ? rows.Count : 0;

        /// <summary>The target kind for the same report: Mission once opened on one.</summary>
        internal string TargetModeForTesting => profile != null ? "Mission" : "None";

        /// <summary>The window title: <c>"Parsek - Profile: Kerbal X"</c>, the bare prefix
        /// with no name. Pure; the Log's title builder.</summary>
        internal static string BuildWindowTitle(string missionName)
            => LogTableWindowFrame.BuildWindowTitle(ProfileLabels.WindowTitlePrefix, missionName);

        /// <summary>First-open rect: the Mission Log's first-open position moved
        /// <see cref="CascadeOffset"/> down and right, at the Profile's own size. Pure.</summary>
        internal static Rect DefaultWindowRect(Rect mainWindowRect)
        {
            return LogTableWindowFrame.DefaultRect(mainWindowRect, CascadeOffset,
                DefaultWindowWidth, DefaultWindowHeight);
        }

        // ------------------------------------------------------------------ open / rebuild

        /// <summary>
        /// Opens the Profile on one Mission (the Missions tab's Profile button and the seam's
        /// <c>op=target window=profile</c>). Retargets an open window; everything but a burn group starts
        /// expanded (design 2.5).
        /// </summary>
        public void OpenForMission(string targetTreeId, string targetMissionId, string displayTitle)
        {
            treeId = targetTreeId;
            missionId = targetMissionId;
            title = displayTitle ?? "";
            ClearCollapsedFor(missionId);
            Rebuild();
            isOpen = true;
            ParsekLog.Info("UI",
                $"Profile window opened: tree={treeId ?? "<null>"} mission={missionId ?? "<none>"} " +
                $"lines={(profile != null ? profile.LineCount : 0)} rows={rows.Count} " +
                $"title='{BuildWindowTitle(title)}'");
        }

        /// <summary>What this window shows, for the layout a hide remembers.</summary>
        internal WindowLayoutTarget CaptureLayoutTarget()
        {
            return new WindowLayoutTarget
            {
                Kind = string.IsNullOrEmpty(treeId) ? null : "Mission",
                TargetId = treeId,
                MissionId = missionId,
                Title = title,
            };
        }

        /// <summary>
        /// Opens the Profile again on a remembered mission (a show after a hide): raised as it
        /// is when it still shows that mission, opened on it again when it does not, left
        /// closed when the mission's tree is gone. Null when it opened, else the reason.
        /// </summary>
        internal string ReopenFromLayout(WindowLayoutTarget remembered)
        {
            bool exists = remembered.Kind == "Mission" && FindTree(remembered.TargetId) != null;
            return ParsekWindowLayout.ApplyReopen(remembered, CaptureLayoutTarget(), exists,
                () => isOpen = true,
                () => OpenForMission(remembered.TargetId, remembered.MissionId, remembered.Title));
        }

        private void Rebuild()
        {
            Mission mission = FindMission(missionId);
            changeSignature = CurrentSignature(mission);
            RecordingTree tree = FindTree(treeId);
            MissionProfile built = MissionProfileBuilder.BuildProfile(requestBuilder(mission, tree));
            SetProfile(built);
        }

        private void SetProfile(MissionProfile built)
        {
            profile = built;
            rows = built != null ? built.Rows : new List<MissionProfileRow>();
            startsCollapsedKeys = StartsCollapsedKeysOf(rows);
            RecomputeVisibleRows();
        }

        private static int CurrentSignature(Mission mission)
        {
            return ComputeChangeSignature(RecordingStore.StateVersion,
                EffectiveState.CurrentSupersedeStateVersion(),
                mission != null, mission?.Name, mission?.ExcludedIntervalKeys, DisplayNames.Version,
                ReadSecondsPerDay());
        }

        /// <summary>
        /// The rebuild signature (design 6): the Log's signature (committed recordings, the
        /// mission's presence, name and include set, display names) plus the supersede
        /// version the effective id set reads and the calendar (its day length tells Kerbin's
        /// from Earth's). Pure; an in-memory compare value.
        /// </summary>
        internal static int ComputeChangeSignature(int stateVersion, int supersedeVersion,
            bool missionFound, string missionName, ICollection<string> excludedIntervalKeys,
            int displayNamesVersion, int secondsPerDay)
        {
            unchecked
            {
                int h = LogTableWindowFrame.ComputeChangeSignature(stateVersion, missionFound,
                    missionName, excludedIntervalKeys, displayNamesVersion, secondsPerDay);
                return h * 31 + supersedeVersion;
            }
        }

        /// <summary>
        /// Re-reads the signature on Layout events only and rebuilds when it moved; closes the
        /// window when its tree is gone (the Route History's deleted-route rule). Inert for a
        /// gallery mock (no target).
        /// </summary>
        private void RefreshIfChanged()
        {
            if (string.IsNullOrEmpty(treeId))
                return;
            if (ShouldCloseForDeletedTree(treeId, FindTree(treeId) != null))
            {
                ParsekLog.Info("UI",
                    $"Profile window closed: tree={treeId} no longer exists (deleted) " +
                    $"title='{BuildWindowTitle(title)}'");
                Close();
                return;
            }
            Mission mission = FindMission(missionId);
            if (CurrentSignature(mission) == changeSignature)
                return;
            int before = rows.Count;
            if (mission != null && !string.IsNullOrEmpty(mission.Name))
                title = mission.Name;
            Rebuild();
            ParsekLog.Info("UI",
                $"Profile window rebuilt on change: tree={treeId} mission={missionId ?? "<none>"} " +
                $"found={(mission != null ? "yes" : "no")} rows={before}->{rows.Count} " +
                $"title='{BuildWindowTitle(title)}'");
        }

        /// <summary>A Profile whose tree is gone closes rather than titling a mission that
        /// no longer exists. Pure.</summary>
        internal static bool ShouldCloseForDeletedTree(string targetTreeId, bool treeFound)
            => !string.IsNullOrEmpty(targetTreeId) && !treeFound;

        // ------------------------------------------------------------------ the request inputs

        /// <summary>
        /// The tree's effective recording ids for the Profile (design 5): committed and not
        /// superseded, with the active Re-Fly's session suppression IGNORED, so the Profile
        /// follows the Log during a session and shows the flown-again path after the merge.
        /// Pure over the tree and the supersede rows.
        /// </summary>
        internal static HashSet<string> EffectiveRecordingIdsOf(RecordingTree tree,
            IReadOnlyList<RecordingSupersedeRelation> supersedes)
        {
            var ids = new HashSet<string>(StringComparer.Ordinal);
            if (tree?.Recordings == null)
                return ids;
            foreach (KeyValuePair<string, Recording> kv in tree.Recordings)
            {
                if (EffectiveState.IsVisible(kv.Value, supersedes))
                    ids.Add(kv.Value.RecordingId);
            }
            return ids;
        }

        /// <summary>
        /// The career results the mission's ledger rows carry (the Summary's career fact):
        /// science, funds and reputation of every effective ledger action tagged to one of
        /// <paramref name="recordingIds"/>. Known only when at least one row matched. Pure.
        /// </summary>
        internal static MissionProfileCareerTotals SumCareer(IReadOnlyList<GameAction> actions,
            ICollection<string> recordingIds)
        {
            var totals = new MissionProfileCareerTotals();
            if (actions == null || recordingIds == null || recordingIds.Count == 0)
                return totals;
            for (int i = 0; i < actions.Count; i++)
            {
                GameAction a = actions[i];
                if (a == null || string.IsNullOrEmpty(a.RecordingId) || !recordingIds.Contains(a.RecordingId))
                    continue;
                if (AddCareerAction(ref totals, a))
                    totals.Known = true;
            }
            return totals;
        }

        private static bool AddCareerAction(ref MissionProfileCareerTotals t, GameAction a)
        {
            switch (a.Type)
            {
                case GameActionType.ScienceEarning: t.Science += a.ScienceAwarded; return true;
                case GameActionType.FundsEarning: t.Funds += a.FundsAwarded; return true;
                case GameActionType.FundsSpending: t.Funds -= a.FundsSpent; return true;
                case GameActionType.ReputationEarning: t.Reputation += a.NominalRep; return true;
                case GameActionType.ReputationPenalty: t.Reputation -= a.NominalPenalty; return true;
                case GameActionType.MilestoneAchievement:
                    t.Funds += a.CreditedMilestoneFunds;
                    t.Reputation += a.CreditedMilestoneRep;
                    t.Science += a.CreditedMilestoneScience;
                    return true;
                case GameActionType.ContractComplete:
                    t.Funds += a.FundsReward;
                    t.Reputation += a.RepReward;
                    t.Science += a.ScienceReward;
                    return true;
                case GameActionType.ContractFail:
                    t.Funds -= a.FundsPenalty;
                    t.Reputation -= a.RepPenalty;
                    return true;
                default:
                    return false;
            }
        }

        // ------------------------------------------------------------------ collapse

        /// <summary>The collapse-set key of one row of one mission. Pure.</summary>
        internal static string CollapseKey(string forMissionId, string rowKey)
            => (forMissionId ?? "") + "\n" + (rowKey ?? "");

        private void ClearCollapsedFor(string forMissionId)
        {
            string prefix = CollapseKey(forMissionId, "");
            collapsedKeys.RemoveWhere(k => k.StartsWith(prefix, StringComparison.Ordinal));
        }

        /// <summary>The keys of the rows whose caret starts closed. Pure.</summary>
        internal static HashSet<string> StartsCollapsedKeysOf(IList<MissionProfileRow> all)
        {
            var keys = new HashSet<string>(StringComparer.Ordinal);
            if (all == null) return keys;
            foreach (MissionProfileRow r in all)
                if (r != null && r.StartsCollapsed && !string.IsNullOrEmpty(r.Key)) keys.Add(r.Key);
            return keys;
        }

        /// <summary>A row's caret state: its starting state, flipped by each click. Pure.</summary>
        internal static bool IsCollapsed(bool flipped, bool startsCollapsed) => flipped != startsCollapsed;

        private bool IsRowCollapsed(string forMission, string rowKey)
            => IsCollapsed(collapsedKeys.Contains(CollapseKey(forMission, rowKey)),
                startsCollapsedKeys.Contains(rowKey ?? ""));

        /// <summary>Flips one row's caret, as its click does. Returns the new collapsed state.</summary>
        internal bool ToggleCollapsed(string rowKey)
        {
            string key = CollapseKey(missionId, rowKey);
            bool flipped = !collapsedKeys.Remove(key);
            if (flipped) collapsedKeys.Add(key);
            bool nowCollapsed = IsCollapsed(flipped, startsCollapsedKeys.Contains(rowKey ?? ""));
            RecomputeVisibleRows();
            ParsekLog.Verbose("UI",
                $"Profile window caret: mission={missionId ?? "<none>"} key={rowKey} " +
                $"collapsed={nowCollapsed} visibleRows={visibleRows.Count}/{rows.Count}");
            return nowCollapsed;
        }

        private void RecomputeVisibleRows()
        {
            string forMission = missionId;
            visibleRows = VisibleRowIndices(rows, key => IsRowCollapsed(forMission, key));
            visibleRowKeys.Clear();
            for (int v = 0; v < visibleRows.Count; v++)
            {
                string key = rows[visibleRows[v]]?.Key;
                if (!string.IsNullOrEmpty(key))
                    visibleRowKeys.Add(key);
            }
        }

        /// <summary>
        /// The rows no collapsed ancestor hides, as indices into <paramref name="all"/>. A row
        /// is hidden when any row up its ParentKey chain is collapsed; a collapsed row itself
        /// stays drawn (its caret is how it opens again). Pure.
        /// </summary>
        internal static List<int> VisibleRowIndices(IList<MissionProfileRow> all, Func<string, bool> isCollapsed)
        {
            var visible = new List<int>();
            if (all == null)
                return visible;
            var parentOf = new Dictionary<string, string>(StringComparer.Ordinal);
            foreach (MissionProfileRow r in all)
                if (r != null && !string.IsNullOrEmpty(r.Key) && !parentOf.ContainsKey(r.Key))
                    parentOf[r.Key] = r.ParentKey;
            for (int i = 0; i < all.Count; i++)
            {
                if (all[i] != null && !HiddenByAncestor(all[i].ParentKey, parentOf, isCollapsed))
                    visible.Add(i);
            }
            return visible;
        }

        private static bool HiddenByAncestor(string parentKey, Dictionary<string, string> parentOf,
            Func<string, bool> isCollapsed)
        {
            // Bounded by the row count, so a malformed cycle cannot spin. A parent key that
            // names no row hides nothing: there would be no caret to open it again.
            for (int guard = 0; !string.IsNullOrEmpty(parentKey) && guard <= parentOf.Count; guard++)
            {
                if (!parentOf.TryGetValue(parentKey, out string grandParent))
                    return false;
                if (isCollapsed != null && isCollapsed(parentKey))
                    return true;
                parentKey = grandParent;
            }
            return false;
        }

        // ------------------------------------------------------------------ gallery seam

        /// <summary>Everything the target state consists of, so a mock's restore is a
        /// complete inverse.</summary>
        internal struct GalleryTargetSnapshot
        {
            internal string TreeId;
            internal string MissionId;
            internal string Title;
            internal int ChangeSignature;
            internal MissionProfile Profile;
            internal bool IsOpen;
        }

        internal GalleryTargetSnapshot CaptureGalleryTarget()
            => new GalleryTargetSnapshot
            {
                TreeId = treeId,
                MissionId = missionId,
                Title = title,
                ChangeSignature = changeSignature,
                Profile = profile,
                IsOpen = isOpen,
            };

        internal void RestoreGalleryTarget(GalleryTargetSnapshot snapshot)
        {
            treeId = snapshot.TreeId;
            missionId = snapshot.MissionId;
            title = snapshot.Title ?? "";
            changeSignature = snapshot.ChangeSignature;
            SetProfile(snapshot.Profile);
            isOpen = snapshot.IsOpen;
        }

        /// <summary>
        /// Opens the window on a supplied, already built profile, bypassing the store. The
        /// tree id is null on purpose, so <see cref="RefreshIfChanged"/> leaves it alone and
        /// no fabricated id can be resolved later. Reached only from the automation-only
        /// <c>UiAction op=mock</c> applier.
        /// </summary>
        internal void OpenWithGalleryProfile(string displayTitle, MissionProfile mocked)
        {
            treeId = null;
            missionId = mocked?.MissionId;
            title = displayTitle ?? "";
            ClearCollapsedFor(missionId);
            SetProfile(mocked);
            isOpen = true;
        }

        // ------------------------------------------------------------------ draw

        public void DrawIfOpen(Rect mainWindowRect)
        {
            if (!isOpen)
            {
                ReleaseInputLock();
                return;
            }
            if (Event.current != null && Event.current.type == EventType.Layout)
                RefreshIfChanged();
            if (!isOpen)
                return;
            frame.Draw(parentUI, DefaultWindowRect(mainWindowRect), BuildWindowTitle(title), DrawWindow);
        }

        public void ReleaseInputLock()
        {
            frame.ReleaseInputLock();
        }

        private void EnsureStyles()
        {
            GUIStyle sharedCell = parentUI.GetTableCellStyle();
            if (bodyCellLabel != null && ReferenceEquals(bodyCellLabelSource, sharedCell))
                return;
            bodyCellLabel = new GUIStyle(sharedCell)
            {
                padding = new RectOffset(sharedCell.padding.left, sharedCell.padding.right, 0, 0),
                wordWrap = false,
                clipping = TextClipping.Clip,
            };
            bodyCellLabelSource = sharedCell;
            emptyBodyCellLabel = new GUIStyle(bodyCellLabel) { normal = { textColor = ParsekUI.MutedTextColor } };
            strongCellLabel = new GUIStyle(bodyCellLabel) { fontStyle = FontStyle.Bold };
            // Every main phase is bold, so the row a rewatch is at needs a mark of its own.
            currentRowCellLabel = new GUIStyle(strongCellLabel)
            {
                normal = { textColor = ParsekUI.StatusColor(ParsekUI.StatusColorKind.Green) }
            };
            spentCellLabel = new GUIStyle(bodyCellLabel)
            {
                normal = { textColor = ParsekUI.StatusColor(ParsekUI.StatusColorKind.Orange) }
            };
            // The caret is drawn in the body cell's own style (font, size, vertical padding and
            // margins), so its glyph shares the text's line box and baseline, and every row is one
            // height: a horizontal group takes the smallest vertical margin among its cells, so a
            // caret with other margins makes caret rows a different height from leaf rows.
            caretStyle = TreeCaret.BuildSlotStyle(bodyCellLabel);
            // The jump button keeps the skin's own button height (font, vertical padding and
            // margins), like the Missions window's Watch and Warp to... buttons (owner,
            // 2026-12-02 20:43Z: "use the default button height for >>> for consistency");
            // only the horizontal margin is zeroed, as there, so the column is its width.
            // The label sits in the middle of the button (owner, 2026-12-10): MiddleCenter
            // centres it inside the padded rect, so the horizontal padding is made even and
            // the horizontal content offset zeroed; a skin with uneven sides would push it off.
            GUIStyle skinButton = GUI.skin.button;
            int sidePadding = CenteredSidePadding(skinButton.padding.left, skinButton.padding.right);
            jumpButtonStyle = new GUIStyle(skinButton)
            {
                alignment = TextAnchor.MiddleCenter,
                wordWrap = false,
                clipping = TextClipping.Clip,
                margin = new RectOffset(0, 0, skinButton.margin.top, skinButton.margin.bottom),
                padding = new RectOffset(sidePadding, sidePadding,
                    skinButton.padding.top, skinButton.padding.bottom),
                contentOffset = new Vector2(0f, skinButton.contentOffset.y),
            };
            jumpColumnWidth = MeasureJumpColumnWidth(parentUI.GetColumnHeaderStyle(), jumpButtonStyle);
        }

        /// <summary>
        /// The jump column's width: the widest of the "Warp to..." header and the two button
        /// labels as their styles measure them, plus slack, never below <see cref="ColW_JumpMin"/>.
        /// </summary>
        private static float MeasureJumpColumnWidth(GUIStyle header, GUIStyle button)
        {
            float widest = 0f;
            if (header != null)
                widest = Mathf.Max(widest, header.CalcSize(new GUIContent(JumpColumnHeader)).x);
            if (button != null)
            {
                widest = Mathf.Max(widest, button.CalcSize(new GUIContent(RewatchJumpRows.CellAheadLabel)).x);
                widest = Mathf.Max(widest, button.CalcSize(new GUIContent(RewatchJumpRows.CellTargetLabel)).x);
            }
            return ResolveJumpColumnWidth(widest);
        }

        /// <summary>The jump button's padding on each side: the larger of the skin's left and
        /// right padding, never negative, so the label's centre is the button's (pure).</summary>
        internal static int CenteredSidePadding(int skinLeft, int skinRight)
        {
            return Math.Max(0, Math.Max(skinLeft, skinRight));
        }

        /// <summary>The column width for a measured content width (pure: the floor and the slack).</summary>
        internal static float ResolveJumpColumnWidth(float measuredContentWidth)
        {
            if (float.IsNaN(measuredContentWidth) || measuredContentWidth < 0f)
                measuredContentWidth = 0f;
            return Math.Max(ColW_JumpMin, (float)Math.Ceiling(measuredContentWidth + JumpColumnSlackPx));
        }

        private void DrawWindow(int windowID)
        {
            EnsureStyles();
            GUILayout.Space(ParsekUI.WindowContentTopGapPx);
            DrawProfileTable();
            // Drawn after the rows so the live GUI.tooltip read sees a hovered cell, and
            // directly above Close (the house ordering).
            tooltipEcho.Draw();
            if (GUILayout.Button("Close"))
                Close();
            frame.DrawResizeHandleAndDrag();
        }

        /// <summary>
        /// The table: ONE dark body box holding the pinned column-header row and the scroll
        /// view of rows. The vertical scrollbar is forced so the gutter the header reserves
        /// is always taken (the Log's contract, ParsekUI.TableRowHorizontalInsetPx).
        /// </summary>
        // The rewatch's jump facts for this draw (design-mission-rewatch.md 13): read once per
        // event, so a Layout and its Repaint see the same cells.
        private RewatchJumpFacts jumpFacts;
        // The row the mission is at now (RewatchJumpRows.FindCurrentRowKey), and the row that
        // shows it: itself, or its nearest drawn ancestor when a closed caret hides it.
        private string currentRowKey;
        private string shownCurrentRowKey;
        private readonly HashSet<string> visibleRowKeys = new HashSet<string>(StringComparer.Ordinal);

        private void ReadJumpFacts()
        {
            jumpFacts = RewatchHooks.CallJumpFacts(treeId);
            string lineId = null;
            string key = null;
            if (jumpFacts.InVisit)
            {
                lineId = RewatchJumpRows.ResolveMarkedLineId(profile, jumpFacts.WatchedRecordingId);
                key = lineId == null ? null : RewatchJumpRows.FindCurrentRowKey(rows, lineId, jumpFacts.NowUT);
            }
            string shown = RewatchJumpRows.ShownRowKey(rows, key, visibleRowKeys.Contains);
            if (string.Equals(key, currentRowKey, StringComparison.Ordinal)
                && string.Equals(shown, shownCurrentRowKey, StringComparison.Ordinal))
                return;
            currentRowKey = key;
            shownCurrentRowKey = shown;
            LogCurrentRowChange(lineId);
        }

        private void LogCurrentRowChange(string lineId)
        {
            MissionProfileRow row = RewatchJumpRows.FindByKey(rows, currentRowKey);
            ParsekLog.Verbose("UI", string.Format(CultureInfo.InvariantCulture,
                "Profile window current row: key={0} kind={1} event={2} depth={3} line={4} shown={5} nowUT={6:F1} mission={7}",
                currentRowKey ?? "<none>",
                row != null ? row.Kind.ToString() : "<none>",
                row != null && row.EventKind.HasValue ? row.EventKind.Value.ToString() : "-",
                row != null ? row.Depth.ToString(CultureInfo.InvariantCulture) : "-",
                lineId ?? "<none>",
                shownCurrentRowKey ?? "<none>",
                jumpFacts.NowUT,
                missionId ?? "<none>"));
        }

        private void DrawProfileTable()
        {
            ReadJumpFacts();
            GUILayout.BeginVertical(parentUI.GetTableBodyBoxStyle(), GUILayout.ExpandHeight(true));
            DrawColumnHeader();
            scrollPos = GUILayout.BeginScrollView(scrollPos, false, true,
                GUI.skin.horizontalScrollbar, GUI.skin.verticalScrollbar,
                parentUI.GetTableScrollViewStyle(), GUILayout.ExpandHeight(true));
            if (rows.Count == 0)
                DrawEmptyBodyRow();
            else
                DrawProfileRows();
            GUILayout.EndScrollView();
            GUILayout.EndVertical();
        }

        private void DrawColumnHeader()
        {
            GUIStyle header = parentUI.GetColumnHeaderStyle();
            GUILayout.BeginHorizontal(parentUI.GetTableHeaderRowStyle());
            if (jumpFacts.InVisit)
                GUILayout.Label(JumpColumnHeader, header, GUILayout.Width(jumpColumnWidth));
            GUILayout.Label("Time", header, GUILayout.Width(ColW_Time));
            GUILayout.Label("Element", header, GUILayout.ExpandWidth(true));
            GUILayout.Label("Location", header, GUILayout.Width(ColW_Location));
            GUILayout.Label("Duration", header, GUILayout.Width(ColW_Duration));
            GUILayout.Label("Spent \u0394v", header, GUILayout.Width(ColW_Spent));
            GUILayout.Label("Left \u0394v", header, GUILayout.Width(ColW_Left));
            GUILayout.Label("Orbit / result", header, GUILayout.Width(ColW_Result));
            GUILayout.EndHorizontal();
        }

        // The empty table's one body row (design 2.2): the builder's empty sentence in the
        // house muted grey; before any target, the Log's bare-open sentence.
        private void DrawEmptyBodyRow()
        {
            GUILayout.BeginHorizontal(parentUI.GetTableRowStyle());
            GUILayout.Label(LogTableWindowFrame.EmptyNoTargetText, emptyBodyCellLabel);
            GUILayout.EndHorizontal();
        }

        private void DrawProfileRows()
        {
            GUIStyle cellStyle = bodyCellLabel;
            for (int v = 0; v < visibleRows.Count; v++)
            {
                MissionProfileRow row = rows[visibleRows[v]];
                // A clipped cell (a long Summary fact, a long label) still reads in full in the
                // hover strip: a row with no hover of its own shows its element text there.
                string hover = !string.IsNullOrEmpty(row.Hover) ? row.Hover : (row.Element ?? "");
                // Same shared row container as the header row above (one inset).
                GUILayout.BeginHorizontal(parentUI.GetTableRowStyle());
                bool current = false;
                if (jumpFacts.InVisit)
                {
                    RewatchJumpRowState jump = RewatchJumpRows.DecideRowState(row, jumpFacts, shownCurrentRowKey);
                    current = jump == RewatchJumpRowState.Current;
                    DrawJumpCell(row, jump, jumpColumnWidth);
                }
                GUILayout.Label(new GUIContent(row.Time ?? "", hover), cellStyle, GUILayout.Width(ColW_Time));
                // The Element cell expands like the Log's Event cell: the tree indent, the
                // caret (phases and line headers) or its empty slot, then the label.
                // MinWidth(0) on the cell and its label: a non-wrapping label otherwise demands its
                // full text width, which widens the scroll view's content past the header row and
                // pushes every column right of the Element heading out of line.
                GUILayout.BeginHorizontal(GUILayout.MinWidth(0f), GUILayout.ExpandWidth(true));
                GUILayout.Space(Mathf.Max(0, row.Depth) * IndentPerDepth);
                DrawCaretSlot(row);
                GUILayout.Label(new GUIContent(row.Element ?? "", hover),
                    current ? currentRowCellLabel : ElementStyleFor(row, cellStyle),
                    GUILayout.MinWidth(0f));
                GUILayout.EndHorizontal();
                GUILayout.Label(new GUIContent(row.Location ?? "", hover), cellStyle, GUILayout.Width(ColW_Location));
                GUILayout.Label(new GUIContent(row.Duration ?? "", hover), cellStyle, GUILayout.Width(ColW_Duration));
                GUILayout.Label(new GUIContent(row.Spent ?? "", hover),
                    DrawsSpentInOrange(row) ? spentCellLabel : cellStyle, GUILayout.Width(ColW_Spent));
                GUILayout.Label(new GUIContent(row.Left ?? "", hover), cellStyle, GUILayout.Width(ColW_Left));
                GUILayout.Label(new GUIContent(row.Result ?? "", hover), cellStyle, GUILayout.Width(ColW_Result));
                GUILayout.EndHorizontal();
            }
        }

        /// <summary>
        /// One row's jump cell (design-mission-rewatch.md 13): a `&gt;&gt;&gt;` button ahead of the clock,
        /// `x` on the running jump's row, a greyed `&gt;&gt;&gt;` behind the clock and while the rewatch enters or
        /// ends (the reason in the hover strip), nothing on a row that is no moment. A press is
        /// queued for the session's next Update.
        /// </summary>
        private void DrawJumpCell(MissionProfileRow row, RewatchJumpRowState state, float width)
        {
            if (state == RewatchJumpRowState.None)
            {
                GUILayout.Space(width);
                return;
            }
            bool live = state == RewatchJumpRowState.Ahead || state == RewatchJumpRowState.Target;
            string tip = RewatchJumpRows.TooltipFor(state, row);
            string label = state == RewatchJumpRowState.Target
                ? RewatchJumpRows.CellTargetLabel : RewatchJumpRows.CellAheadLabel;
            bool wasEnabled = GUI.enabled;
            GUI.enabled = wasEnabled && live;
            bool pressed = GUILayout.Button(new GUIContent(label, live ? tip : null), jumpButtonStyle,
                GUILayout.Width(width));
            GUI.enabled = wasEnabled;
            DisabledHoverEcho.CarryLastControl(live, tip);
            if (pressed && live)
                PressJumpCell(row, state);
        }

        private void PressJumpCell(MissionProfileRow row, RewatchJumpRowState state)
        {
            if (state == RewatchJumpRowState.Target)
            {
                ParsekLog.Info("UI", $"Profile window jump stop pressed: row={row.Key} mission={missionId ?? "<none>"}");
                RewatchJumpRows.PressStop();
                return;
            }
            RewatchJumpRequest request = RewatchJumpRows.BuildRequest(rows, row, "profile");
            string refusal = RewatchHooks.CallRequestJump(request);
            ParsekLog.Info("UI", $"Profile window jump pressed: row={row.Key} label=\"{request.Label}\" " +
                $"mission={missionId ?? "<none>"} {(refusal == null ? "queued" : "refused=" + refusal)}");
        }

        // A row with no caret reserves the caret's slot in the caret's own style, so its label
        // starts where a caret sibling's label does (TreeCaret).
        private void DrawCaretSlot(MissionProfileRow row)
        {
            bool collapsed = row.HasCaret && IsRowCollapsed(missionId, row.Key);
            GUIContent caret = row.HasCaret
                ? new GUIContent(TreeCaret.Glyph(!collapsed),
                    collapsed ? CaretCollapsedTooltip : CaretExpandedTooltip)
                : null;
            if (TreeCaret.DrawSlot(row.HasCaret, caret, caretStyle, CaretSlotWidth))
                ToggleCollapsed(row.Key);
        }

        // The Empty row reads in the house muted grey, the Summary, the line headers and the
        // main phases bold, every other element in the body cell style.
        private GUIStyle ElementStyleFor(MissionProfileRow row, GUIStyle cellStyle)
        {
            if (row.Kind == MissionProfileRowKind.Empty) return emptyBodyCellLabel;
            return IsStrongRow(row) ? strongCellLabel : cellStyle;
        }

        /// <summary>The Summary block, the vessel-line headers and each line's main phases
        /// read bold (owner, 2026-12-03: "all main profile sections should be in bold text").
        /// A sub-phase (a flyby inside a transfer, a drive inside a surface stay) hangs under
        /// a phase row, not under its line, and stays in the body style. Pure.</summary>
        internal static bool IsStrongRow(MissionProfileRow row)
        {
            if (row == null) return false;
            if (row.Kind == MissionProfileRowKind.Summary || row.Kind == MissionProfileRowKind.Line) return true;
            return row.Kind == MissionProfileRowKind.Phase && IsLineKey(row.ParentKey);
        }

        // A vessel line's row key, as MissionProfileBuilder.EmitLineTree writes it.
        private static bool IsLineKey(string key)
            => key != null && key.StartsWith(MissionProfileBuilder.LineKeyPrefix, StringComparison.Ordinal);

        /// <summary>Spent holds a figure (recorded, or the <c>~</c> estimate): the house
        /// orange; an empty or <c>-</c> cell keeps the normal colour (design 2.3). Pure.</summary>
        internal static bool DrawsSpentInOrange(MissionProfileRow row)
            => row != null && row.HasSpent && !string.IsNullOrEmpty(row.Spent);

        private void Close()
        {
            isOpen = false;
            ReleaseInputLock();
            ParsekLog.Verbose("UI",
                $"Profile window closed: tree={treeId ?? "<null>"} mission={missionId ?? "<none>"}");
        }

        /// <summary>The window is open on this tree (the rewatch's F key toggles it).</summary>
        public bool IsOpenOnTree(string targetTreeId)
            => isOpen && !string.IsNullOrEmpty(targetTreeId)
                && string.Equals(treeId, targetTreeId, StringComparison.Ordinal);

        /// <summary>Closes the window from a key (the rewatch's F), with one Info line.</summary>
        public void CloseFromKey(string why)
        {
            if (!isOpen)
                return;
            Close();
            ParsekLog.Info("UI", $"Profile window closed by {why ?? "key"}: tree={treeId ?? "<null>"} " +
                $"mission={missionId ?? "<none>"}");
        }

        // ------------------------------------------------------------------ lookups

        private static Mission FindMission(string id)
            => string.IsNullOrEmpty(id) ? null : MissionStore.FindById(id);

        private static RecordingTree FindTree(string id)
        {
            if (string.IsNullOrEmpty(id)) return null;
            var trees = RecordingStore.CommittedTrees;
            for (int i = 0; i < trees.Count; i++)
                if (trees[i] != null && string.Equals(trees[i].Id, id, StringComparison.Ordinal))
                    return trees[i];
            return null;
        }

        // The first row's date: the Log's formatter.
        // The window's date cell. The gallery's mock profiles use it too, so a mocked capture
        // prints the calendar string the game would; the headless unit suite (no KSP runtime)
        // gets the invariant UT number instead.
        internal static string FormatDate(double ut)
        {
            try { return KSPUtil.PrintDateCompact(ut, true); }
            catch
            {
                return ut.ToString("F0", System.Globalization.CultureInfo.InvariantCulture);
            }
        }

        /// <summary>Seconds in a day of the player's calendar (Kerbin's headless): what both
        /// windows hand to the pure row formatters, which read no game settings.</summary>
        [MethodImpl(MethodImplOptions.NoInlining)]
        internal static int ReadSecondsPerDay()
        {
            try { return ParsekTimeFormat.SecsPerDay; }
            catch (Exception) { return ElapsedCalendar.KerbinSecondsPerDay; }
        }

        /// <summary>Days in a year of the player's calendar (Kerbin's headless).</summary>
        [MethodImpl(MethodImplOptions.NoInlining)]
        internal static int ReadDaysPerYear()
        {
            try { return ParsekTimeFormat.DaysPerYear; }
            catch (Exception) { return ElapsedCalendar.KerbinDaysPerYear; }
        }
    }
}
