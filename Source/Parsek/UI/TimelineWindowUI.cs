using System;
using System.Collections.Generic;
using ClickThroughFix;
using UnityEngine;

namespace Parsek
{
    /// <summary>
    /// Timeline window — replaces ActionsWindowUI.
    /// Shows a chronological, read-only view of all committed career events
    /// from recordings and game actions, with current-UT divider, tier filtering,
    /// resource budget, and rewind access.
    /// </summary>
    internal class TimelineWindowUI : ITimelineWindow
    {
        internal enum TimelineWatchButtonAction
        {
            Enter,
            Exit
        }

        /// <summary>
        /// Identifies the timeline row actions that share the button-width contract.
        /// </summary>
        internal enum TimelineRowActionButtonKind
        {
            Watch,
            FastForward,
            Rewind,
            GoTo
        }

        /// <summary>
        /// The one-at-a-time view of the list (filter row 1). The five career-category
        /// members are the Career view, one category each, and are APPENDED after ReFly so
        /// the index order stays 1:1 with the seam's timeline tab vocabulary
        /// (<c>TestCommandUiAction</c>: overview, details, rewindff, refly, contracts,
        /// strategies, facilities, milestones, tech).
        /// </summary>
        internal enum TimelineTierFilterMode
        {
            Overview,
            Details,
            RewindOrFastForward,
            ReFly,
            Contracts,
            Strategies,
            Facilities,
            Milestones,
            Tech
        }

        /// <summary>The rows of the filter area, top to bottom. Row 2 takes no line in a
        /// view without a context row.</summary>
        internal enum TimelineFilterRow
        {
            /// <summary>Row 1: Overview, Details, Rewind/FF, Re-Fly, Career.</summary>
            View,
            /// <summary>Row 2: the context row of the selected view, drawn only when that
            /// view has one (<see cref="ShouldDrawContextRow"/>).</summary>
            Context,
            /// <summary>Row 3: the time-range presets, All and Custom.</summary>
            TimeRange
        }

        /// <summary>What filter row 2 holds for the selected view.</summary>
        internal enum TimelineContextRow
        {
            /// <summary>Overview / Details: Recordings, Actions, Events.</summary>
            Sources,
            /// <summary>Rewind/FF / Re-Fly: no buttons (the sources are forced or inert
            /// there, so they are hidden rather than greyed). No line is drawn: the
            /// time-range row moves up under the view row.</summary>
            Empty,
            /// <summary>Career: the category buttons the game mode shows.</summary>
            Categories
        }

        private readonly ParsekUI parentUI;

        // Window state
        private bool showTimelineWindow;
        private Rect timelineWindowRect;
        /// <summary>
        /// The live window rect, readable and writable from outside the draw pass.
        /// <para>Two consumers: an in-game test that needs the measured rect, and the
        /// automation-only <c>UiAction op=rect</c> seam op, which places and enlarges a
        /// window so one capture shows more rows than the default size fits. Writing it is
        /// safe before the first draw as well as after: <c>DrawIfOpen</c> only seeds its
        /// default when <c>width &lt; 1</c>, so a commanded rect suppresses the seed rather
        /// than being overwritten by it.</para>
        /// </summary>
        internal Rect WindowRectForTesting
        {
            get { return timelineWindowRect; }
            set { timelineWindowRect = value; }
        }

        private Vector2 timelineScrollPos;
        private bool isResizingTimelineWindow;
        private bool timelineWindowHasInputLock;
        private const string TimelineInputLockId = "Parsek_TimelineWindow";
        private Rect lastTimelineWindowRect;
        /// <summary>
        /// The key this window's IMGUI window id is hashed from. Named once and used at
        /// BOTH the <c>ClickThruBlocker.GUILayoutWindow</c> call below and
        /// <c>UiWindowHandle.GetWindowId</c> (wired by
        /// <c>ParsekTestCommandAddon.ResolveWindowHandle</c>), which the <c>UiAction op=find</c>
        /// seam uses to scope a captured GUI tree to THIS window's subtree. Two copies of
        /// the literal would let the seam search the wrong window's children and answer a
        /// plausible rect for a control in another window.
        /// </summary>
        internal const string WindowIdKey = "ParsekTimeline";

        /// <summary>The three source toggles of the filter bar.</summary>
        internal enum TimelineSourceToggle
        {
            Recordings,
            Actions,
            Events
        }

        // Each tooltip names the rows its toggle governs per ResolveSourceToggle: every
        // recording-sourced row (a crew death included) is Recordings; a ledger or legacy
        // row is Actions when TimelineEntryDisplay.IsPlayerAction says so, else Events
        // (contract completions and failures included). Pinned by TimelineCareerNamesTests.
        internal const string RecordingsToggleTooltip =
            "Shows or hides rows from your recorded flights: launches, separations, spawns and crew deaths.";
        internal const string ActionsToggleTooltip =
            "Shows or hides your choices: builds, hires, tech, upgrades, repairs, strategies, contract accepts/cancels.";
        internal const string EventsToggleTooltip =
            "Shows or hides outcomes: milestones, completed or failed contracts, earnings, recoveries, destroyed buildings.";

        /// <summary>
        /// Which source toggle governs a row: recording rows by Recordings, ledger and
        /// legacy rows by Actions when they are a player action, else by Events.
        /// </summary>
        internal static TimelineSourceToggle ResolveSourceToggle(TimelineSource source, bool isPlayerAction)
        {
            if (source == TimelineSource.Recording) return TimelineSourceToggle.Recordings;
            return isPlayerAction ? TimelineSourceToggle.Actions : TimelineSourceToggle.Events;
        }

        // 820 before the Funds / Science columns (owner request 2026-12-12) added two
        // ResourceColumnFallbackWidth-wide columns and their gaps after the time column.
        internal const float DefaultWindowWidth = 940f;
        // The filter area is three rows (DrawFilterBar, DrawTimeRangeFilterBar). Every
        // button in them has one width, the cell of a six-cell grid over the window
        // (FilterRowCellWidth), and every row is left-aligned: a row of fewer than six
        // buttons leaves its unused cells empty on the right, room for later filters.
        // The widest labels are ten characters ("Recordings", "Strategies", "Milestones"),
        // about 75 px in the button style, well inside the 93 px cell floor. Six floor
        // cells plus the 28 px margin budget and 22 px window chrome is 608, so the window
        // floor would be 610; the Funds / Science columns take about 120 px more of every
        // row, so the floor is 730, which keeps the event text as much room at the minimum
        // as it had before the columns.
        internal const float MinWindowWidth = 730f;
        internal const float MinWindowHeight = 150f;
        // The time column fits the widest label the list actually draws (owner request
        // 2026-12-12: KSP's compact date without its commas, sized by the longest date in
        // the list, so the event text gains the room; the window keeps its width): the widest
        // entry date, measured when the cell texts are refreshed, and the countdown row's
        // "T- ..." label, measured when its text changes. A fixed 160 px, then a width for
        // the longest possible date, used to leave a wide gap before the event text.
        private const float TimeColumnFallbackWidth = 120f;
        private float timeColumnWidth = TimeColumnFallbackWidth;
        private float listDateLabelWidth;
        private string countdownLabelText;
        private float countdownLabelWidth;

        // Funds / Science columns (TimelineResourceColumns): what the player could spend at
        // each row's time, from the ledger's SpendableCurve. Each column is as wide as the
        // widest cell the list holds or its header, measured when the cell texts are computed
        // (the cached timeline or a curve changed), never per frame, so it never moves on a
        // scroll. Tight gaps (owner request 2026-12-12: "too much empty space").
        internal const float ResourceColumnFallbackWidth = 52f;
        internal const float ResourceColumnGap = 6f;
        // The gap between the last left column and the event text: 14 px with no resource
        // column (the room the row buttons leave on the right), 8 px after one.
        internal const float DescriptionGap = 14f;
        internal const float DescriptionGapAfterResourceColumns = 8f;
        private float fundsColumnWidth = ResourceColumnFallbackWidth;
        private float scienceColumnWidth = ResourceColumnFallbackWidth;
        private List<TimelineEntry> resourceCellsTimeline;
        private SpendableCurve resourceCellsFundsCurve;
        private SpendableCurve resourceCellsScienceCurve;
        private double resourceCellsHeldThroughUT = double.NaN;
        private string[] fundsCellText;
        private string[] scienceCellText;
        private bool drawFundsColumn;
        private bool drawScienceColumn;
        private string previousFundsCell;
        private string previousScienceCell;
        private readonly Dictionary<GUIStyle, GUIStyle> rightAlignedStyles =
            new Dictionary<GUIStyle, GUIStyle>();
        // Every row action (W, FF, R, Fly, Seal, Go to) is one Missions Interact pair
        // button wide, so the Timeline's actions line up with the Missions tab's.
        private const float RowActionButtonWidth = MissionsWindowUI.InteractPairButtonWidth;

        // Floor of the cell width for the top zone: the view row, the context row (sources
        // or the career categories) and the time-range preset row. All three rows share one
        // width so their columns align.
        private const float FilterButtonWidth = 93f;

        // Bottom "hovered control help text" strip. See TooltipEchoBox for why it is a
        // permanently visible box of constant height. This window already authored a
        // tooltip on nearly every filter toggle and row action; before the strip landed
        // none of them were reachable, because KSP draws no tooltip layer of its own.
        // Single-line: at this window's 820px first-open width every help text fits one
        // wrapped line (pinned by TooltipEchoBudgetTests); overflow marquee-scrolls.
        private readonly TooltipEchoBox tooltipEcho =
            new TooltipEchoBox(TooltipEchoBox.DefaultSpacing, TooltipEchoBox.SingleLine);

        // Cached timeline data (invalidated on triggers)
        private List<TimelineEntry> cachedTimeline;
        private bool timelineDirty = true;

        // The calendar the cached rows' durations were written in.
        private GameCalendar cachedTimelineCalendar;

        // The ERS recordings the cached timeline was built from (the launch hover walks a
        // launch's chain and tree over them).
        private IReadOnlyList<Recording> cachedTimelineRecordings;

        // Row hover: which row the help strip explains and the memoized text per entry.
        // Reset whenever the cached timeline rebuilds.
        private readonly TimelineRowHoverTracker rowHover = new TimelineRowHoverTracker();
        private Func<TimelineEntry, bool, string> rowHoverBuilder;

        /// <summary>The "now" divider's hover (the rows under it are the future).</summary>
        internal const string NowDividerTooltip =
            "Rows below happen on their date and hold stock controls until then.";

        // The Career-mode slot counts the Contracts and Strategies category buttons append
        // to their hover (CareerSlotSummary). Rebuilt on ledger invalidation, time moving
        // backwards, or a new game minute (the counts move when a recorded accept /
        // activation or a deadline passes), and only while the Career category row draws.
        private CareerSlotSummary.Snapshot? careerSlotSnapshot;
        private double careerSlotSnapshotUT;
        private bool careerSlotSnapshotDirty = true;
        private string contractsToggleTooltip = ContractsToggleTooltip;
        private string strategiesToggleTooltip = StrategiesToggleTooltip;

        // Filter state
        private TimelineTierFilterMode tierFilterMode = TimelineTierFilterMode.Overview;

        // The context row (filter row 2) latched on this frame's Layout pass
        // (LatchContextRow). Every later pass of the frame draws this row, never one
        // re-resolved from tierFilterMode, which a view click can change mid-frame.
        private TimelineContextRow drawnContextRow = TimelineContextRow.Sources;
        private bool contextRowLatched;

        // The category the Career button reopens. Written whenever a category view is
        // selected (button, seam or cross-link), so returning to Career lands on it.
        private TimelineCareerCategory lastCareerCategory = TimelineCareerCategory.Contracts;

        /// <summary>
        /// The tier filter selection as an INDEX into <c>TimelineTierFilterMode</c>'s
        /// declaration order (Overview, Details, RewindOrFastForward, ReFly, then the five
        /// career categories). A category index also becomes the remembered category.
        /// <para>An int rather than the enum so the enum itself stays private: the one
        /// consumer outside this class is the automation-only <c>UiAction op=tab</c> seam op,
        /// whose wire vocabulary is a string table it maps to an index, and widening the
        /// enum's accessibility for that would be a bigger change than the caller needs.
        /// An out-of-range write is ignored rather than throwing - the seam validates the
        /// index against its own table first, and a silently clamped filter is better than
        /// an exception inside a draw-adjacent field.</para>
        /// </summary>
        internal int TierFilterModeIndexForTesting
        {
            get { return (int)tierFilterMode; }
            set
            {
                if (value < (int)TimelineTierFilterMode.Overview
                    || value > (int)TimelineTierFilterMode.Tech)
                    return;
                SelectView((TimelineTierFilterMode)value);
            }
        }

        /// <summary>The Career button's remembered category (for tests and the seam).</summary>
        internal TimelineCareerCategory LastCareerCategoryForTesting => lastCareerCategory;

        /// <summary>Selects a view; a category view also becomes the remembered category.</summary>
        private void SelectView(TimelineTierFilterMode mode)
        {
            tierFilterMode = mode;
            TimelineCareerCategory category = CategoryOfView(mode);
            if (category != TimelineCareerCategory.None)
                lastCareerCategory = category;
        }

        private bool showRecordingEntries = true;
        private bool showActionEntries = true;
        private bool showEventEntries = true;

        /// <summary>
        /// The three source toggles, the Custom range and the entry list's scroll
        /// offset, readable and writable from outside the draw pass for the automation-only
        /// <c>UiAction op=state</c> seam op.
        ///
        /// <para>Plain properties over the same private fields the toggles write, for the
        /// <c>TierFilterModeIndexForTesting</c> reason: every one of these is a bool whose
        /// only other writer is a <c>GUILayout.Toggle</c> handler in this file, so the seam
        /// does the same write and reads it back after a drawn frame.</para>
        ///
        /// <para>Writing <see cref="ShowRecordingEntriesForTesting"/> false is legal here and
        /// REFUSED at the seam while the tier filter is Rewind/FF or Re-Fly: those tabs'
        /// draw pass forces it back on, so the seam names that rather than letting a lane
        /// photograph an unchanged window. This property does not carry the gate, because
        /// the production draw is its own authority on it.</para>
        /// </summary>
        internal bool ShowRecordingEntriesForTesting
        {
            get { return showRecordingEntries; }
            set { showRecordingEntries = value; }
        }

        internal bool ShowActionEntriesForTesting
        {
            get { return showActionEntries; }
            set { showActionEntries = value; }
        }

        internal bool ShowEventEntriesForTesting
        {
            get { return showEventEntries; }
            set { showEventEntries = value; }
        }

        /// <summary>Whether Custom is the lit time-range button, which is exactly when the
        /// From / To sliders draw. The seam's <c>customRange</c> key maps onto it; a write
        /// runs the Custom toggle's own click body (<see cref="SetCustomRangeSelected"/>),
        /// so turning it off lands on All like the button does.</summary>
        internal bool ShowCustomRangeForTesting
        {
            get
            {
                TimeRangeFilterState filter = parentUI?.TimeRangeFilter;
                return IsCustomRangeLit(filter);
            }
            set { SetCustomRangeSelected(parentUI?.TimeRangeFilter, value); }
        }

        /// <summary>The Custom selection flag alone (tests; the draw reads it through
        /// <see cref="ResolveLitTimeRangeButton"/>).</summary>
        internal bool IsCustomRangeSelectedForTesting => customRangeSelected;

        /// <summary>The entry list's vertical scroll offset in pixels. Read back AFTER a
        /// drawn frame it carries the value the scroll view CLAMPED to its own content, which
        /// is why the seam reports the observed number rather than echoing the commanded
        /// one.</summary>
        internal float EntryScrollYForTesting
        {
            get { return timelineScrollPos.y; }
            set { timelineScrollPos.y = value; }
        }

        /// <summary>The lit preset button's name (<c>All</c> included), or null while Custom
        /// is lit. Reads the shared filter <see cref="ParsekUI"/> owns, so it agrees with the
        /// Recordings tab's view of the same filter.</summary>
        internal string ActiveTimeRangePresetForTesting
        {
            get
            {
                TimeRangeFilterState filter = parentUI?.TimeRangeFilter;
                if (filter == null) return null;
                string lit = LitTimeRangeButton(filter);
                return lit == CustomRangeButtonName ? null : lit;
            }
        }

        /// <summary>
        /// Runs the preset row's own click body for a named preset, from outside the draw
        /// pass, for <c>UiAction op=state key=preset</c>.
        ///
        /// <para>Goes through <see cref="ApplyTimeRangePreset"/> - the SAME method the button
        /// calls - so the range and the stored preset name are the production ones.</para>
        /// </summary>
        internal void ApplyTimeRangePresetForTesting(string presetName, double currentUT)
            => ApplyTimeRangePreset(parentUI?.TimeRangeFilter, presetName, currentUT);

        /// <summary>
        /// A cross-link scroll target: a recording's RecordingStart row, or the first row
        /// of a career subject (category + subject id, e.g. a contract's accept row).
        /// </summary>
        internal readonly struct TimelineScrollTarget
        {
            private TimelineScrollTarget(string recordingId,
                TimelineCareerCategory category, string subjectId)
            {
                RecordingId = recordingId;
                Category = category;
                SubjectId = subjectId;
            }

            internal string RecordingId { get; }
            internal TimelineCareerCategory Category { get; }
            internal string SubjectId { get; }

            internal bool IsEmpty =>
                string.IsNullOrEmpty(RecordingId)
                && (Category == TimelineCareerCategory.None || string.IsNullOrEmpty(SubjectId));

            internal static TimelineScrollTarget ForRecording(string recordingId)
                => new TimelineScrollTarget(recordingId, TimelineCareerCategory.None, null);

            internal static TimelineScrollTarget ForCareerSubject(
                TimelineCareerCategory category, string subjectId)
                => new TimelineScrollTarget(null, category,
                    // Facility rows carry the folded facility id; a caller holding a raw
                    // building id (SpaceCenter/LaunchPad/Facility/...) must still match.
                    category == TimelineCareerCategory.Facilities && !string.IsNullOrEmpty(subjectId)
                        ? FacilityDisplayNames.FacilityIdForBuilding(subjectId)
                        : subjectId);

            internal bool Matches(TimelineEntry entry)
            {
                if (entry == null || IsEmpty) return false;
                if (!string.IsNullOrEmpty(RecordingId))
                    return entry.Type == TimelineEntryType.RecordingStart
                        && entry.RecordingId == RecordingId;
                return entry.CareerCategory == Category
                    && string.Equals(entry.CareerSubjectId, SubjectId, StringComparison.Ordinal);
            }

            internal string Describe()
                => !string.IsNullOrEmpty(RecordingId)
                    ? "recordingId=" + RecordingId
                    : "category=" + Category + " subject=" + (SubjectId ?? "");
        }

        // Cross-link: the target last set externally, consumed by the next draw.
        private TimelineScrollTarget pendingScrollTarget;

        // Open scroll: armed when the window goes from closed to open, consumed by the first
        // Repaint of a non-empty entry list, which measures where the "now" divider landed
        // and scrolls so it shows with OpenScrollContextRows rows above it. Once only per
        // open, so the player's own scrolling afterwards is never overridden.
        internal const int OpenScrollContextRows = 2;
        private bool openScrollPending;
        private readonly List<float> openScrollRowTops = new List<float>();

        // The rows DrawEntryList draws this pass (entry index + "(xN)" count), reused per
        // frame; the last folded-repeat total is logged only when it changes.
        private readonly List<int> drawRowIndices = new List<int>();
        private readonly List<int> drawRowCounts = new List<int>();
        private int lastLoggedRepeatsHidden = -1;
        // The entries the two lists above were made from.
        private List<TimelineEntry> drawRowsSource;

        // Only the rows in view are drawn: the list grows with the whole career.
        private readonly VisibleRowList entryRows =
            new VisibleRowList("timeline-list-draw", "Timeline list");
        private const int NowDividerRowKind = -1;

        internal bool OpenScrollPendingForTesting => openScrollPending;

        // Styles
        private GUIStyle timelineGrayStyle;
        private GUIStyle timelineWhiteStyle;
        private GUIStyle timelineGreenStyle;
        private GUIStyle timelineRedStyle;
        private GUIStyle timelineDimStyle;
        private GUIStyle timelineStrikethroughStyle;
        private GUIStyle timelineBlueStyle;
        private GUIStyle timelinePinkStyle;
        // The next row's countdown time label, in the house countdown amber.
        private GUIStyle timelineCountdownStyle;
        private GUIStyle toggleButtonStyle;
        // Thin gray rule for the "now" divider's second column (expands with window width).
        private GUIStyle nowDividerLineStyle;
        private Texture2D nowDividerLineTex;

        // Warp-to-time row state. Committed Year/Day/Hour/Minute (KSP calendar; Year 1 /
        // Day 1 = game start). One draft buffer + focused-field sentinel drive the
        // commit-on-Enter / commit-on-click-away idiom (mirrors loop-period editing).
        private enum WarpField { None, Year, Day, Hour, Minute }
        private WarpField warpFocusedField = WarpField.None;
        private string warpEditDraft = "";
        private Rect warpEditRect;
        // The boxes are drawn after the list, whose drawn rows change with the scroll position.
        private MovingFieldFocus warpFieldFocus;
        private int warpYear = 1, warpDay = 1, warpHour = 0, warpMinute = 0;
        private bool warpValuesLoaded;
        private const float WarpInputWidth = 36f;
        // Cached rewind-target resolution (ERS enumeration is the expensive part). Depends
        // only on the entered date + the ERS set, NOT on current UT, so we recompute it only
        // when the date changes or the timeline cache is invalidated. The cheap, UT-dependent
        // DecideWarpPlan still runs every frame.
        private double warpCachedTargetUT = double.NaN;
        private bool warpCachedHasRewindTarget;
        private bool warpCachedLandsAtStart;
        private bool warpResolveDirty = true;

        // Time-range filter UI state. The preset row (Last Day ... All, Custom) is always
        // drawn; the From / To sliders only while Custom is the lit button.
        private bool customRangeSelected;
        private float sliderMin;
        private float sliderMax;
        private float sliderBoundMin;
        private float sliderBoundMax;
        private double sliderBoundMinUT;
        private double sliderBoundMaxUT;
        private bool sliderBoundsInitialized;
        private bool sliderBoundsStale; // the rows were rebuilt after the last bounds pass

        // Cached recording lookup by ID — refreshed on cache rebuild
        private Dictionary<string, Recording> recordingById;
        // [ERS-exempt] Watch button code path needs RAW CommittedRecordings
        // indices to feed ghost-engine APIs (HasActiveGhost, EnterWatchMode, …)
        // which are keyed on the raw committed list. ERS indices diverge from
        // committed indices after a Re-Fly creates supersedes, so this lookup
        // exists to avoid silently disabling the W button (or, worse, watching
        // the wrong recording). See cache-rebuild rationale below and the
        // matching allowlist entry.
        private Dictionary<string, int> committedIndexById;
        private Dictionary<string, bool> rewindSaveExistsByRecordingId;
        private readonly Dictionary<string, bool> lastCanWatchByRecId = new Dictionary<string, bool>();
        private readonly Dictionary<string, int> lastWatchTargetByRecId = new Dictionary<string, int>();
        // Row recording id -> committed indices of the vessel's flight line, own piece first.
        // Raw committed indices like committedIndexById, so it is dropped with it.
        private Dictionary<string, List<int>> watchLineById;

        internal readonly struct TimelineWatchButtonDescriptor
        {
            internal TimelineWatchButtonDescriptor(
                string label,
                string tooltip,
                bool enabled,
                bool canWatch,
                TimelineWatchButtonAction action)
            {
                Label = label;
                Tooltip = tooltip;
                Enabled = enabled;
                CanWatch = canWatch;
                Action = action;
            }

            internal string Label { get; }
            internal string Tooltip { get; }
            internal bool Enabled { get; }
            internal bool CanWatch { get; }
            internal TimelineWatchButtonAction Action { get; }
        }

        internal readonly struct TimelineFlySealButtonDescriptor
        {
            internal TimelineFlySealButtonDescriptor(
                bool flyEnabled,
                string flyTooltip,
                bool sealEnabled,
                string sealTooltip)
            {
                FlyEnabled = flyEnabled;
                FlyTooltip = flyTooltip;
                SealEnabled = sealEnabled;
                SealTooltip = sealTooltip;
            }

            internal bool FlyEnabled { get; }
            internal string FlyTooltip { get; }
            internal bool SealEnabled { get; }
            internal string SealTooltip { get; }
        }

        public bool IsOpen
        {
            get { return showTimelineWindow; }
            set
            {
                if (!value)
                {
                    if (showTimelineWindow) CloseWindow();
                }
                else if (!showTimelineWindow)
                {
                    showTimelineWindow = true;
                    openScrollPending = true;
                    ParsekLog.Verbose("Timeline",
                        "Open scroll: armed (window opened, scroll to the now divider on first draw)");
                }
            }
        }

        internal TimelineWindowUI(ParsekUI parentUI)
        {
            this.parentUI = parentUI;
        }

        public void DrawIfOpen(Rect mainWindowRect)
        {
            if (!showTimelineWindow)
            {
                ReleaseInputLock();
                return;
            }

            // Position to the left of main window on first open. Keep Timeline's
            // default width aligned with Career State so both wide data windows
            // have the same footprint once the row action buttons share one width.
            if (timelineWindowRect.width < 1f)
            {
                float x = mainWindowRect.x - (DefaultWindowWidth + 10f);
                if (x < 0) x = mainWindowRect.x + mainWindowRect.width + 10;
                float height = WideWindowLayout.CapFirstOpenHeight(
                    Math.Max(600f, mainWindowRect.height), mainWindowRect.y,
                    ParsekUiScale.ScaledScreenHeight, MinWindowHeight);
                timelineWindowRect = new Rect(x, mainWindowRect.y, DefaultWindowWidth, height);
                var ic = System.Globalization.CultureInfo.InvariantCulture;
                ParsekLog.Verbose("UI",
                    $"Timeline window initial position: x={x.ToString("F0", ic)} y={mainWindowRect.y.ToString("F0", ic)} h={height.ToString("F0", ic)} (mainWindow.x={mainWindowRect.x.ToString("F0", ic)})");
            }

            ParsekUI.HandleResizeDrag(ref timelineWindowRect, ref isResizingTimelineWindow,
                MinWindowWidth, MinWindowHeight, "Timeline window");

            var opaqueWindowStyle = parentUI.GetOpaqueWindowStyle();
            if (opaqueWindowStyle == null)
                return;
            ParsekUI.ResetWindowGuiColors(out Color prevColor, out Color prevBackgroundColor, out Color prevContentColor);
            try
            {
                timelineWindowRect = ParsekUiScale.Window(
                    WindowIdKey.GetHashCode(),
                    timelineWindowRect,
                    DrawTimelineWindow,
                    "Parsek - Timeline",
                    opaqueWindowStyle,
                    GUILayout.Width(timelineWindowRect.width),
                    GUILayout.Height(timelineWindowRect.height)
                );
            }
            finally
            {
                ParsekUI.RestoreWindowGuiColors(prevColor, prevBackgroundColor, prevContentColor);
            }
            parentUI.LogWindowPosition("Timeline", ref lastTimelineWindowRect, timelineWindowRect);

            if (timelineWindowRect.Contains(Event.current.mousePosition))
            {
                if (!timelineWindowHasInputLock)
                {
                    InputLockManager.SetControlLock(ControlTypes.CAMERACONTROLS, TimelineInputLockId);
                    timelineWindowHasInputLock = true;
                }
            }
            else
            {
                ReleaseInputLock();
            }
        }

        public void ReleaseInputLock()
        {
            if (!timelineWindowHasInputLock) return;
            InputLockManager.RemoveControlLock(TimelineInputLockId);
            timelineWindowHasInputLock = false;
        }

        /// <summary>
        /// The cross-link target: scrolls this window to a recording's RecordingStart entry.
        /// Sole caller is the Kerbals window's Mission Outcomes row
        /// (<c>UI/KerbalsWindowUI.cs</c>), whose tooltip promises exactly this.
        /// <para>OPENS the window when it is closed (finding P6). The pending id is consumed
        /// inside the draw path (<c>DrawWindow</c>, the scroll-target search), which runs only
        /// while <c>showTimelineWindow</c> is true - so with the Timeline shut the click used
        /// to do nothing the player could see, and then scrolled unexpectedly whenever they
        /// next opened the window for some unrelated reason. Opening here matches the sibling
        /// cross-link <see cref="RecordingsTableUI.ShowMissionForRecording"/>, which sets
        /// <c>showRecordingsWindow = true</c> for the same reason.</para>
        /// </summary>
        internal void ScrollToRecording(string recordingId)
        {
            bool windowWasOpen = showTimelineWindow;
            if (!windowWasOpen)
                showTimelineWindow = true;
            // [ERS-routed] The rows come from the same set (BuildFromLiveState).
            Recording row = TimelineRecordingJump.Resolve(
                recordingId, EffectiveState.ComputeERS(), out TimelineRecordingJump.Match match);
            string opened = row != null ? ShowStartRow(row) : "none";
            pendingScrollTarget = TimelineScrollTarget.ForRecording(
                row != null ? row.RecordingId : recordingId);
            // The cross-link names its own row, so it wins over the open scroll.
            bool droppedOpenScroll = openScrollPending;
            openScrollPending = false;
            ParsekLog.Verbose("Timeline",
                $"Cross-link: scroll requested for recordingId={recordingId} "
                + $"(windowWasOpen={windowWasOpen}, row={row?.RecordingId ?? "<none>"}, match={match}, "
                + $"filtersOpened={opened}, droppedOpenScroll={droppedOpenScroll})");
        }

        /// <summary>
        /// Opens whichever filter hides <paramref name="row"/>'s start row and leaves the others:
        /// the player asked for that row by name. Returns what it opened, for the log.
        /// </summary>
        private string ShowStartRow(Recording row)
        {
            var opened = new List<string>();
            TimelineTierFilterMode view = ResolveViewForStartRow(
                tierFilterMode, TimelineRecordingJump.IsEvaRecording(row));
            if (view != tierFilterMode)
            {
                opened.Add("view:" + tierFilterMode + "->" + view);
                SelectView(view);
            }
            if (!showRecordingEntries)
            {
                opened.Add("Recordings");
                showRecordingEntries = true;
            }
            TimeRangeFilterState range = parentUI?.TimeRangeFilter;
            if (range != null && range.IsActive
                && !TimeRangeFilterLogic.IsUTInRange(row.StartUT, range.MinUT, range.MaxUT))
            {
                opened.Add("range:" + (range.ActivePresetName ?? CustomRangeButtonName));
                range.Clear();
                ResetTimeRangeSliders();
            }
            return opened.Count > 0 ? string.Join("+", opened.ToArray()) : "none";
        }

        /// <summary>
        /// The view a jump to a flight's start row draws in: the one on screen when it lists every
        /// start row, else Overview; an EVA's start row is listed by Details only.
        /// </summary>
        internal static TimelineTierFilterMode ResolveViewForStartRow(
            TimelineTierFilterMode current, bool isEva)
        {
            if (current == TimelineTierFilterMode.Details || isEva)
                return TimelineTierFilterMode.Details;
            return TimelineTierFilterMode.Overview;
        }

        /// <summary>
        /// Resets the time-range filter slider positions to full bounds.
        /// Called when the filter is cleared from another window (e.g. Recordings table).
        /// </summary>
        internal void ResetTimeRangeSliders()
        {
            sliderMin = sliderBoundMin;
            sliderMax = sliderBoundMax;
            // A cleared filter is "All" (the Recordings window's Clear calls this after
            // clearing the shared filter), so Custom goes off and its sliders hide.
            customRangeSelected = false;
        }

        /// <summary>
        /// Marks the cached timeline as stale so it rebuilds on next draw.
        /// Called by ParsekUI on cache invalidation triggers.
        /// </summary>
        public void InvalidateCache()
        {
            timelineDirty = true;
            recordingById = null;
            committedIndexById = null;
            watchLineById = null;
            rewindSaveExistsByRecordingId = null;
            warpResolveDirty = true;
            careerSlotSnapshotDirty = true;
            ParsekLog.Verbose("Timeline", "Cache invalidated");
        }

        /// <summary>
        /// Hooks <see cref="InvalidateCache"/> to <c>LedgerTimelineSignal.OnTimelineDataChanged</c>
        /// (every ledger-side change). Called from both <see cref="ParsekUI"/> constructors,
        /// before the Kerbals window's hook so a ledger change drops this cache first, and undone by <see cref="UnsubscribeTimelineDataChanged"/> from
        /// <c>ParsekUI.Cleanup</c>, so the hook lives and dies with the scene's ParsekUI.
        /// </summary>
        public void SubscribeTimelineDataChanged()
        {
            LedgerTimelineSignal.OnTimelineDataChanged += InvalidateCache;
        }

        public void UnsubscribeTimelineDataChanged()
        {
            LedgerTimelineSignal.OnTimelineDataChanged -= InvalidateCache;
        }

        private void EnsureStyles()
        {
            if (timelineGrayStyle != null) return;

            timelineGrayStyle = new GUIStyle(GUI.skin.label);
            timelineGrayStyle.normal.textColor = Color.gray;

            timelineWhiteStyle = new GUIStyle(GUI.skin.label);
            timelineWhiteStyle.normal.textColor = Color.white;

            timelineGreenStyle = new GUIStyle(GUI.skin.label);
            timelineGreenStyle.normal.textColor = ParsekUI.StatusColor(ParsekUI.StatusColorKind.Green);

            timelineRedStyle = new GUIStyle(GUI.skin.label);
            timelineRedStyle.normal.textColor = ParsekUI.StatusColor(ParsekUI.StatusColorKind.Red);

            timelineDimStyle = new GUIStyle(GUI.skin.label);
            timelineDimStyle.normal.textColor = ParsekUI.DimTextColor;

            timelineStrikethroughStyle = new GUIStyle(GUI.skin.label);
            timelineStrikethroughStyle.normal.textColor = Color.gray;

            timelineBlueStyle = new GUIStyle(GUI.skin.label);
            timelineBlueStyle.normal.textColor = ParsekUI.StatusColor(ParsekUI.StatusColorKind.Cyan);

            timelinePinkStyle = new GUIStyle(GUI.skin.label);
            timelinePinkStyle.normal.textColor = TimelineEntryDisplay.CheatColor;

            timelineCountdownStyle = new GUIStyle(GUI.skin.label);
            timelineCountdownStyle.normal.textColor = ParsekUI.CountdownTextColor;

            // A restyle re-measures the date and resource columns at the next refresh.
            resourceCellsTimeline = null;
            countdownLabelText = null;

            // Toggle button: "on" state reuses the button's own rounded-corner texture
            // but tints it darker via the on-state background color trick. Explicit
            // 4px horizontal margin gives adjacent buttons a visible gap (inter-button
            // gap = 4px after IMGUI's max-collapse); the ComputeFilterCellWidth math
            // below accounts for this exact margin budget. Vertical margin inherits
            // from GUI.skin.button so the L toggle vertically aligns with the R /
            // FF / Go to buttons (which use plain GUI.skin.button) in entry rows.
            toggleButtonStyle = new GUIStyle(GUI.skin.button);
            toggleButtonStyle.margin = new RectOffset(4, 4,
                GUI.skin.button.margin.top, GUI.skin.button.margin.bottom);
            toggleButtonStyle.onNormal.background = GUI.skin.button.active.background;
            toggleButtonStyle.onHover.background = GUI.skin.button.active.background;
            toggleButtonStyle.onNormal.textColor = Color.white;
            toggleButtonStyle.onHover.textColor = Color.white;

            // "Now" divider rule: a 1x1 gray texture stretched by an ExpandWidth box, so the
            // current-time line shows a separator filling the description column that grows
            // with the window. Top margin nudges the 2px bar down to roughly center it on the
            // adjacent date label's row. Created once (EnsureStyles is guarded).
            // A bit darker than the divider's gray label text (Color.gray = 0.5).
            nowDividerLineStyle = ParsekUI.CreateRuleLineStyle(ParsekUI.RuleLineColor);
            nowDividerLineTex = nowDividerLineStyle.normal.background;
            nowDividerLineStyle.margin = new RectOffset(0, 0, 12, 0);
        }

        /// <summary>
        /// Width of every button in filter row <paramref name="row"/>, computed each frame
        /// from the current window width.
        /// </summary>
        private float GetFilterCellWidth(TimelineFilterRow row)
            => FilterRowCellWidth(row, timelineWindowRect.width);

        /// <summary>Cells in the filter grid: a full row spans the window width.</summary>
        internal const int GridCells = 6;

        /// <summary>
        /// Button width of a filter row. Every row answers the same six-cell grid width,
        /// so all filter buttons are one size and their columns line up; a row with fewer
        /// buttons is left-aligned and leaves the rest of the grid empty rather than
        /// stretching. Floored at FilterButtonWidth so buttons never shrink below the
        /// legibility width.
        /// </summary>
        internal static float FilterRowCellWidth(TimelineFilterRow row, float windowWidth)
            => ComputeFilterCellWidth(windowWidth, GridCells);

        /// <summary>
        /// Cell width of an n-cell grid that spans the window. The toggle style's
        /// margin is (4,4) and IMGUI collapses adjacent margins to the larger one, so a row
        /// of n cells spends 4 px outside each end plus 4 px per gap: 4 * (n + 1). That and
        /// the window chrome come off before dividing, so a full row spans the width exactly.
        /// </summary>
        internal static float ComputeFilterCellWidth(float windowWidth, int cells)
        {
            const float horizontalChromePx = 22f;      // approx left+right window padding
            if (cells < 1) cells = 1;
            float marginBudget = 4f * (cells + 1);
            float avail = windowWidth - horizontalChromePx - marginBudget;
            return Math.Max(FilterButtonWidth, avail / cells);
        }

        private void DrawTimelineWindow(int windowID)
        {
            EnsureStyles();

            if (!warpValuesLoaded)
                LoadWarpInputs();

            // Commit an in-progress warp field edit when the user clicks outside its box.
            if (warpFocusedField != WarpField.None
                && EditFieldClickAway.IsPressOutside(warpEditRect))
            {
                CommitWarpField();
            }

            // Zone 2: Filter Bar
            DrawFilterBar();

            // Zone 2b: Time-Range Filter
            DrawTimeRangeFilterBar();

            // Rebuild cache if dirty. Archived recordings contribute no rows here
            // (TimelineBuilder skips Recording.Hidden, a listed Unfinished Flight apart), and an archive or un-archive in
            // the Recordings tab invalidates this cache (NotifyTimelineOfArchiveChange).
            GameCalendar calendar = ParsekTimeFormat.Calendar;
            if (!calendar.Equals(cachedTimelineCalendar))
            {
                cachedTimelineCalendar = calendar;
                timelineDirty = true;
            }
            if (timelineDirty || cachedTimeline == null)
            {
                // [Phase 3] ERS+ELS-routed: timeline view feeds from visible
                // recordings and non-tombstoned ledger actions only (design §3.4).
                var recordings = EffectiveState.ComputeERS();
                cachedTimeline = BuildFromLiveState(recordings);
                cachedTimelineRecordings = recordings;
                timelineDirty = false;
                sliderBoundsStale = true;
                int droppedHovers = rowHover.MemoCount;
                rowHover.Reset();
                if (droppedHovers > 0)
                    ParsekLog.Verbose("Timeline",
                        $"Row hover memo cleared on rebuild: dropped={droppedHovers}");

                // Rebuild recording lookup cache (ERS-scoped so cross-link
                // navigation only resolves to visible recordings).
                recordingById = new Dictionary<string, Recording>(recordings.Count);
                // [ERS-exempt] Watch button code path needs RAW CommittedRecordings
                // positions: GhostPlaybackEngine.ghostStates and every
                // WatchModeController API (HasActiveGhost / IsGhostOnSameBody /
                // IsGhostWithinVisualRange / WatchedRecordingIndex / EnterWatchMode /
                // DescribeWatchEligibilityForLogs) is keyed on the raw committed
                // index. After a Re-Fly emits RecordingSupersedeRelation rows ERS
                // skips superseded entries, which shifts every following recording's
                // position. Passing the ERS index to the engine would either disable
                // the W button (when the wrong slot has no ghost) or watch the wrong
                // vessel (when it does). Same physical-visibility consumer
                // rationale as RecordingsTableUI.cs.
                committedIndexById = BuildRecordingIndexLookup(RecordingStore.CommittedRecordings);
                watchLineById = null;
                PruneStaleWatchTargets(lastWatchTargetByRecId, committedIndexById);
                rewindSaveExistsByRecordingId = new Dictionary<string, bool>(recordings.Count);
                RecordingsTableUI.PruneStaleWatchEntries(lastCanWatchByRecId, null, recordings);
                for (int i = 0; i < recordings.Count; i++)
                {
                    var r = recordings[i];
                    if (!string.IsNullOrEmpty(r.RecordingId))
                        recordingById[r.RecordingId] = r;
                }

                ParsekLog.Verbose("Timeline",
                    $"Cache rebuilt: {cachedTimeline.Count} entries, " +
                    $"{recordingById.Count} recordings indexed");
            }

            // The Funds / Science columns follow the game mode (Career both, Science mode
            // science only, Sandbox none); one read per pass, so Layout and Repaint agree.
            Game.Modes? columnsMode = GetCurrentGameMode();
            drawFundsColumn = TimelineResourceColumns.ShowsFunds(columnsMode);
            drawScienceColumn = TimelineResourceColumns.ShowsScience(columnsMode);
            RefreshResourceCellsIfStale();

            // Zone 3: Entry List
            DrawEntryList();

            GUILayout.FlexibleSpace();

            // Warp-to-time row (above Close).
            DrawWarpRow();

            // Bottom "hovered control help text" strip (shared house helper), drawn after
            // every filter, row and the warp row (so the live GUI.tooltip read sees a
            // hovered control) and directly above the Close button - the house ordering
            // every Parsek window uses. Fixed single-line height here, always present.
            tooltipEcho.Draw();

            if (GUILayout.Button("Close"))
            {
                CloseWindow();
            }

            ParsekUI.DrawResizeHandle(timelineWindowRect, ref isResizingTimelineWindow,
                "Timeline window");

            GUI.DragWindow();
        }

        /// <summary>
        /// Draws the "Warp to time" button (2x the filter-button width) plus the four
        /// integer inputs (Year/Day/Hour/Minute). The button's enabled state and tooltip
        /// reflect the resolved warp plan; the inputs commit on Enter / click-away.
        /// </summary>
        private void DrawWarpRow()
        {
            GUILayout.Space(2);
            GUILayout.BeginHorizontal();

            var flight = parentUI.Flight;
            bool inFlight = parentUI.InFlightMode && flight != null;

            bool warpButtonEnabled = ResolveWarpToTimeButtonState(inFlight,
                out string tooltip, out string disabledReason, out _, out _);
            GUI.enabled = warpButtonEnabled;
            bool warpToTimeClicked = GUILayout.Button(new GUIContent("Warp to time", tooltip),
                GUILayout.Width(FilterButtonWidth * 2f));
            // The GUIContent tooltip only covers the not-actionable case; the two
            // already-warping gates grey the button with the ENABLED wording still
            // attached, so the carrier has to resolve the reason itself.
            DisabledHoverEcho.CarryLastControl(warpButtonEnabled, disabledReason);
            if (warpToTimeClicked)
                ExecuteWarpToTimeClick(flight, inFlight);
            GUI.enabled = true;

            GUILayout.Space(8f);
            DrawWarpField(WarpField.Year, "Year", warpYear);
            DrawWarpField(WarpField.Day, "Day", warpDay);
            DrawWarpField(WarpField.Hour, "Hour", warpHour);
            DrawWarpField(WarpField.Minute, "Minute", warpMinute);

            GUILayout.FlexibleSpace();
            GUILayout.EndHorizontal();
        }

        /// <summary>
        /// Resolves the "Warp to time" button's drawn state from the committed Year / Day /
        /// Hour / Minute: returns whether it is clickable, with its hover text, the greyed
        /// reason, the target UT and the plan a click would run. ONE resolver for the draw
        /// and for the <c>UiAction op=warp window=timeline</c> seam op, so the seam presses
        /// only a button the frame would have drawn enabled. The ERS-enumerating
        /// rewind-target resolution is recomputed only when the entered date changes or the
        /// timeline cache is invalidated (it does not depend on current UT); the cheap plan
        /// decision runs every call. Out parameters rather than a result struct: a nested
        /// type here would join the dependency knot with its host.
        /// </summary>
        private bool ResolveWarpToTimeButtonState(bool inFlight, out string tooltip,
            out string disabledReason, out double targetUT, out WarpToTimeMath.WarpPlan plan)
        {
            targetUT = WarpToTimeMath.ComputeTargetUT(warpYear, warpDay, warpHour, warpMinute);
            if (warpResolveDirty || targetUT != warpCachedTargetUT)
            {
                var target = WarpToTimeController.ResolveRewindTarget(targetUT, out bool landsAtStart);
                warpCachedTargetUT = targetUT;
                warpCachedHasRewindTarget = target.Kind != WarpToTimeController.RewindTargetKind.None;
                warpCachedLandsAtStart = landsAtStart;
                warpResolveDirty = false;
            }
            double currentUT = ReadCurrentUTForWarpRow();
            plan = WarpToTimeMath.DecideWarpPlan(
                targetUT, currentUT, inFlight, warpCachedHasRewindTarget, warpCachedLandsAtStart,
                Ledger.LatestReinstallUT);

            bool actionable = plan.Kind == WarpToTimeMath.WarpPlanKind.ForwardOnly
                || plan.Kind == WarpToTimeMath.WarpPlanKind.RewindThenForward;
            tooltip = actionable
                ? "Rewind or fast-forward the game clock to the entered date"
                : plan.Reason;

            // Disabled while a warp is already in flight (pending forward jump) or a flight
            // warp has been deferred to the Space Center, so a second click can't double-arm
            // it during the one frame before the scene exit takes over.
            bool warpPending = WarpToTimeRequest.HasPending;
            bool warpDeferredKsc = WarpToTimeRequest.HasDeferredKscWarp;
            // Mission Rewatch (design-mission-rewatch.md 2): a warp rewinds or loads the Space
            // Center, which would leave the rewatch's world behind with the session running.
            bool rewatching = RewatchHooks.CallIsRunning();
            disabledReason = WarpToTimeDisabledReason(actionable, tooltip, warpPending, warpDeferredKsc, rewatching);
            return actionable && !warpPending && !warpDeferredKsc && !rewatching;
        }

        [System.Runtime.CompilerServices.MethodImpl(
            System.Runtime.CompilerServices.MethodImplOptions.NoInlining)]
        private static double ReadCurrentUTForWarpRow()
        {
            try { return Planetarium.GetUniversalTime(); }
            catch { return 0; }
        }

        /// <summary>
        /// The "Warp to time" button's click body: flush any in-progress field edit, then
        /// hand the committed date to the controller (which shows the confirm dialog). The
        /// drawn button and the seam op both call this one method.
        /// </summary>
        private void ExecuteWarpToTimeClick(ParsekFlight flight, bool inFlight)
        {
            CommitWarpField();
            WarpToTimeController.RequestWarp(warpYear, warpDay, warpHour, warpMinute, flight, inFlight);
        }

        bool ITimelineWindow.CanAskForWarp =>
            !WarpToTimeRequest.HasPending && !WarpToTimeRequest.HasDeferredKscWarp && !RewatchHooks.CallIsRunning();

        void ITimelineWindow.AskForWarp(double ut)
        {
            int day, hour, minute;
            WarpToTimeMath.SplitFromFirstYear(ParsekTimeFormat.Calendar, ut, out day, out hour, out minute);
            ParsekFlight flight = parentUI.Flight;
            WarpToTimeController.RequestWarp(1, day, hour, minute, flight, parentUI.InFlightMode && flight != null);
        }

        /// <summary>The seam press refusal: the button would be drawn greyed, so a player
        /// could not click it. Same spelling as the Real Spawn Control row refusal.</summary>
        internal const string WarpToTimeRefusalButtonDisabled = "warp-button-disabled";

        /// <summary>
        /// Automation-only (<c>UiAction op=warp window=timeline</c>): enter the four fields
        /// the way a player commits them (Enter on each box: the same parse floors already
        /// applied by the caller through <see cref="WarpToTimeMath.TryParseField"/>), then
        /// press the button through <see cref="ExecuteWarpToTimeClick"/> when the resolved
        /// state draws it enabled. A greyed button is not pressed: answers false with
        /// <see cref="WarpToTimeRefusalButtonDisabled"/> and the button's own greyed reason.
        /// </summary>
        internal bool TryPressWarpToTimeForTesting(int year, int day, int hour, int minute,
            out double targetUT, out WarpToTimeMath.WarpPlan plan,
            out string disabledReason, out bool inFlight, out string refusal)
        {
            refusal = null;
            if (!warpValuesLoaded)
                LoadWarpInputs();
            // A field the player left mid-edit would be committed by the click itself and
            // overwrite the date entered here; drop it the way Escape does first.
            if (warpFocusedField != WarpField.None)
                CancelWarpField();
            warpYear = year;
            warpDay = day;
            warpHour = hour;
            warpMinute = minute;
            ParsekLog.Verbose("WarpTime", string.Format(System.Globalization.CultureInfo.InvariantCulture,
                "Warp fields committed by automation: Y{0} D{1} {2}:{3:00}", year, day, hour, minute));

            var flight = parentUI.Flight;
            inFlight = parentUI.InFlightMode && flight != null;
            bool enabled = ResolveWarpToTimeButtonState(inFlight,
                out _, out disabledReason, out targetUT, out plan);
            if (!enabled)
            {
                refusal = WarpToTimeRefusalButtonDisabled;
                ParsekLog.Info("WarpTime", string.Format(System.Globalization.CultureInfo.InvariantCulture,
                    "Warp to time not pressed: button disabled (targetUT={0:F1} reason={1})",
                    targetUT, disabledReason));
                return false;
            }
            ExecuteWarpToTimeClick(flight, inFlight);
            return true;
        }

        private void DrawWarpField(WarpField kind, string label, int committedValue)
        {
            string controlName = "WarpField_" + kind;
            var ic = System.Globalization.CultureInfo.InvariantCulture;

            if (warpFocusedField != kind)
            {
                GUI.SetNextControlName(controlName);
                GUILayout.TextField(committedValue.ToString(ic), GUILayout.Width(WarpInputWidth));
                if (GUI.GetNameOfFocusedControl() == controlName)
                {
                    // This field just gained focus: seed the draft from the committed value.
                    warpFocusedField = kind;
                    warpEditDraft = committedValue.ToString(ic);
                    warpEditRect = default;
                    warpFieldFocus.Seen(controlName);
                }
            }
            else
            {
                // Enter -> commit, Escape -> cancel (check before TextField consumes KeyDown).
                bool submit = Event.current.type == EventType.KeyDown
                    && (Event.current.keyCode == KeyCode.Return || Event.current.keyCode == KeyCode.KeypadEnter);
                bool cancel = Event.current.type == EventType.KeyDown
                    && Event.current.keyCode == KeyCode.Escape;

                GUI.SetNextControlName(controlName);
                string newText = GUILayout.TextField(warpEditDraft, GUILayout.Width(WarpInputWidth));
                EditFieldClickAway.CaptureLastControl(ref warpEditRect);
                warpFieldFocus.GiveBack(controlName);
                warpFieldFocus.Seen(controlName);
                if (newText != warpEditDraft) warpEditDraft = newText;

                if (submit) { CommitWarpField(); Event.current.Use(); }
                else if (cancel) { CancelWarpField(); Event.current.Use(); }
            }

            GUILayout.Label(label);
            GUILayout.Space(6f);
        }

        private void CommitWarpField()
        {
            if (warpFocusedField == WarpField.None) return;

            WarpToTimeMath.WarpFieldKind kind = MapWarpField(warpFocusedField);
            if (WarpToTimeMath.TryParseField(kind, warpEditDraft, out int value))
            {
                AssignWarpField(warpFocusedField, value);
                ParsekLog.Verbose("WarpTime", $"Warp field {warpFocusedField} committed: {value}");
            }
            else
            {
                ParsekLog.Verbose("WarpTime",
                    $"Warp field {warpFocusedField} edit rejected: '{warpEditDraft}'");
            }
            warpFocusedField = WarpField.None;
            warpEditRect = default;
            GUIUtility.keyboardControl = 0;
        }

        private void CancelWarpField()
        {
            if (warpFocusedField != WarpField.None)
                ParsekLog.Verbose("WarpTime", $"Warp field {warpFocusedField} edit cancelled (Escape)");
            warpFocusedField = WarpField.None;
            warpEditRect = default;
            GUIUtility.keyboardControl = 0;
        }

        private void AssignWarpField(WarpField field, int value)
        {
            switch (field)
            {
                case WarpField.Year: warpYear = value; break;
                case WarpField.Day: warpDay = value; break;
                case WarpField.Hour: warpHour = value; break;
                case WarpField.Minute: warpMinute = value; break;
            }
        }

        private static WarpToTimeMath.WarpFieldKind MapWarpField(WarpField field)
        {
            switch (field)
            {
                case WarpField.Day: return WarpToTimeMath.WarpFieldKind.Day;
                case WarpField.Hour: return WarpToTimeMath.WarpFieldKind.Hour;
                case WarpField.Minute: return WarpToTimeMath.WarpFieldKind.Minute;
                default: return WarpToTimeMath.WarpFieldKind.Year;
            }
        }

        private void LoadWarpInputs()
        {
            warpYear = ParsekSettingsPersistence.GetStoredWarpYear() ?? 1;
            warpDay = ParsekSettingsPersistence.GetStoredWarpDay() ?? 1;
            warpHour = ParsekSettingsPersistence.GetStoredWarpHour() ?? 0;
            warpMinute = ParsekSettingsPersistence.GetStoredWarpMinute() ?? 0;
            if (warpYear < 1) warpYear = 1;
            if (warpDay < 1) warpDay = 1;
            if (warpHour < 0) warpHour = 0;
            if (warpMinute < 0) warpMinute = 0;
            warpValuesLoaded = true;
            ParsekLog.Verbose("WarpTime",
                $"Loaded warp inputs Y{warpYear} D{warpDay} {warpHour}:{warpMinute:00}");
        }

        /// <summary>
        /// Closes the window: flush any in-progress field edit, persist the warp inputs so a
        /// special date survives across sessions, then hide. Routed through here from both
        /// the Close button and the IsOpen setter.
        /// </summary>
        private void CloseWindow()
        {
            CommitWarpField();
            ParsekSettingsPersistence.RecordWarpDate(warpYear, warpDay, warpHour, warpMinute);
            showTimelineWindow = false;
            ParsekLog.Verbose("UI", "Timeline window closed");
        }

        /// <summary>
        /// The Timeline's row set over the live stores, exactly as this window builds it:
        /// <paramref name="recordings"/> (the ERS), the ELS, the milestone store, the
        /// current-timeline event visibility, the game mode and the tombstoned ledger rows.
        /// The <c>ListHandles kind=timeline</c> read-back calls this too, so what it counts
        /// is what the window would draw.
        /// </summary>
        internal static List<TimelineEntry> BuildFromLiveState(IReadOnlyList<Recording> recordings)
        {
            return TimelineBuilder.Build(
                recordings,
                EffectiveState.ComputeELS(),
                MilestoneStore.Milestones,
                GameStateStore.IsEventVisibleToCurrentTimeline,
                GetCurrentGameMode(),
                EffectiveState.ComputeRetiredLedgerActions(),
                BuildLaunchRowMissionNameResolver(RecordingStore.CommittedTrees),
                TimelineBuilder.BuildBranchPointTypeResolver(RecordingStore.CommittedTrees));
        }

        /// <summary>
        /// The Launch row's mission name source: a recording's tree's mission display name
        /// (<see cref="MissionStore.DisplayNameForTree(RecordingTree)"/>, design
        /// design-vessel-and-mission-names.md 7.10), read through the committed trees; a
        /// recording whose tree is not committed falls back to its tree id's original
        /// mission. Null for a recording with no tree. A mission rename bumps
        /// <see cref="DisplayNames"/>, which drops this window's cache, so the row follows it.
        /// </summary>
        internal static Func<Recording, string> BuildLaunchRowMissionNameResolver(
            IReadOnlyList<RecordingTree> trees)
        {
            Dictionary<string, RecordingTree> byId = null;
            return rec =>
            {
                if (rec == null || string.IsNullOrEmpty(rec.TreeId))
                    return null;
                if (byId == null)
                {
                    byId = new Dictionary<string, RecordingTree>(StringComparer.Ordinal);
                    if (trees != null)
                        for (int i = 0; i < trees.Count; i++)
                            if (trees[i] != null && !string.IsNullOrEmpty(trees[i].Id))
                                byId[trees[i].Id] = trees[i];
                }
                return byId.TryGetValue(rec.TreeId, out RecordingTree tree)
                    ? MissionStore.DisplayNameForTree(tree)
                    : MissionStore.DisplayNameForTree(rec.TreeId, null, null);
            };
        }

        private static Game.Modes? GetCurrentGameMode()
        {
            try
            {
                var currentGame = HighLogic.CurrentGame;
                if (currentGame != null)
                    return currentGame.Mode;
            }
            catch (NullReferenceException) { }

            return null;
        }

        private void DrawFilterBar()
        {
            GUILayout.Space(5);

            // Rows 1 and 2 of the filter area (row 3, the time-range presets, is
            // DrawTimeRangeFilterBar).
            //   Row 1: the one-at-a-time view group (Overview, Details, Rewind/FF, Re-Fly,
            //          Career).
            //   Row 2: the context row for the selected view (ResolveContextRow). Rewind/FF
            //          and Re-Fly have none, and then no row is drawn at all: the time-range
            //          row moves up under row 1 rather than leaving an empty line. Which
            //          row draws is latched on the Layout pass (LatchContextRow), so a view
            //          click later in the frame cannot change the control count between
            //          that frame's Layout and Repaint passes.
            // Both rows sit on the shared six-cell grid (FilterRowCellWidth), left-aligned.
            // Nothing here reads the UI complexity mode: Basic and Advanced draw the same
            // controls. The Career cell reads the GAME mode (absent in Sandbox; Science
            // shows only Facilities, Milestones and Tech).
            Game.Modes? gameMode = GetCurrentGameMode();
            EnsureViewAvailableInMode(gameMode);
            bool drawCareer = ShouldDrawCareerViewButton(gameMode);
            float viewW = GetFilterCellWidth(TimelineFilterRow.View);
            float btnW = GetFilterCellWidth(TimelineFilterRow.Context);

            GUILayout.BeginHorizontal();
            DrawViewToggle(TimelineTierFilterMode.Overview,
                new GUIContent("Overview",
                    "Shows only the headline rows: launches, endings and career events."),
                viewW);
            DrawViewToggle(TimelineTierFilterMode.Details,
                new GUIContent("Details",
                    "Adds the fine-grained rows Overview hides, such as staging and docking."),
                viewW);
            DrawViewToggle(TimelineTierFilterMode.RewindOrFastForward,
                new GUIContent("Rewind/FF",
                    "Shows only the flights you can rewind to or fast-forward to."),
                viewW);
            DrawViewToggle(TimelineTierFilterMode.ReFly,
                new GUIContent("Re-Fly",
                    "Shows only the flights you can fly again or seal as final."),
                viewW);

            if (drawCareer)
            {
                bool careerActive = IsCareerCategoryView(tierFilterMode);
                if (GUILayout.Toggle(careerActive,
                        new GUIContent("Career",
                            "Shows one career subject at a time: contracts, strategies, facilities, milestones or tech."),
                        toggleButtonStyle, GUILayout.Width(viewW)) && !careerActive)
                {
                    TimelineCareerCategory category =
                        TimelineCareerCategories.ResolveRemembered(lastCareerCategory, gameMode);
                    SelectView(ViewOfCategory(category));
                    ParsekLog.Verbose("UI", $"Timeline filter: Career ({category})");
                }
            }
            // Sandbox: no Career cell; the four remaining views keep their width.
            GUILayout.EndHorizontal();

            bool actionFilterMode = tierFilterMode == TimelineTierFilterMode.RewindOrFastForward
                || tierFilterMode == TimelineTierFilterMode.ReFly;
            if (actionFilterMode && !showRecordingEntries)
            {
                // Rewind/FF and Re-Fly list only recording rows, so the (hidden) Recordings
                // toggle is forced on while they are selected.
                showRecordingEntries = true;
            }

            bool layoutPass = Event.current == null || Event.current.type == EventType.Layout;
            TimelineContextRow previousContextRow = drawnContextRow;
            drawnContextRow = LatchContextRow(
                layoutPass, contextRowLatched, drawnContextRow, tierFilterMode);
            contextRowLatched = true;
            if (layoutPass && drawnContextRow != previousContextRow)
                ParsekLog.Verbose("UI",
                    $"Timeline context row: {previousContextRow} -> {drawnContextRow} "
                    + $"(view={tierFilterMode} drawn={ShouldDrawContextRow(drawnContextRow)})");
            if (!ShouldDrawContextRow(drawnContextRow))
                return;

            GUILayout.BeginHorizontal();
            if (drawnContextRow == TimelineContextRow.Sources)
                DrawSourceToggles(btnW);
            else
                DrawCategoryToggles(gameMode, btnW);
            GUILayout.EndHorizontal();
        }

        /// <summary>One cell of the view group: selects its view when clicked.</summary>
        private void DrawViewToggle(TimelineTierFilterMode mode, GUIContent content, float btnW)
        {
            bool active = tierFilterMode == mode;
            if (GUILayout.Toggle(active, content, toggleButtonStyle, GUILayout.Width(btnW))
                && !active)
            {
                SelectView(mode);
                if (mode == TimelineTierFilterMode.RewindOrFastForward
                    || mode == TimelineTierFilterMode.ReFly)
                    showRecordingEntries = true;
                ParsekLog.Verbose("UI", $"Timeline filter: {content.text}");
            }
        }

        private void DrawSourceToggles(float btnW)
        {
            bool newShowRec = GUILayout.Toggle(showRecordingEntries,
                new GUIContent("Recordings", RecordingsToggleTooltip),
                toggleButtonStyle, GUILayout.Width(btnW));
            if (newShowRec != showRecordingEntries)
            {
                showRecordingEntries = newShowRec;
                ParsekLog.Verbose("UI", $"Timeline source toggle: Recordings={showRecordingEntries}");
            }
            bool newShowAct = GUILayout.Toggle(showActionEntries,
                new GUIContent("Actions", ActionsToggleTooltip),
                toggleButtonStyle, GUILayout.Width(btnW));
            if (newShowAct != showActionEntries)
            {
                showActionEntries = newShowAct;
                ParsekLog.Verbose("UI", $"Timeline source toggle: Actions={showActionEntries}");
            }
            bool newShowEvt = GUILayout.Toggle(showEventEntries,
                new GUIContent("Events", EventsToggleTooltip),
                toggleButtonStyle, GUILayout.Width(btnW));
            if (newShowEvt != showEventEntries)
            {
                showEventEntries = newShowEvt;
                ParsekLog.Verbose("UI", $"Timeline source toggle: Events={showEventEntries}");
            }
        }

        /// <summary>Row 2 of the Career view: one single-select button per category the
        /// game mode shows, in <see cref="TimelineCareerCategories.Ordered"/> order.</summary>
        private void DrawCategoryToggles(Game.Modes? gameMode, float btnW)
        {
            RefreshCareerSlotTooltips(gameMode);
            if (TimelineCareerCategories.IsAvailableInMode(TimelineCareerCategory.Contracts, gameMode))
                DrawCategoryToggle(TimelineCareerCategory.Contracts,
                    new GUIContent("Contracts", contractsToggleTooltip),
                    btnW);
            if (TimelineCareerCategories.IsAvailableInMode(TimelineCareerCategory.Strategies, gameMode))
                DrawCategoryToggle(TimelineCareerCategory.Strategies,
                    new GUIContent("Strategies", strategiesToggleTooltip),
                    btnW);
            if (TimelineCareerCategories.IsAvailableInMode(TimelineCareerCategory.Facilities, gameMode))
                DrawCategoryToggle(TimelineCareerCategory.Facilities,
                    new GUIContent("Facilities",
                        "Only facility rows: building upgrades, destructions and repairs, past and future."),
                    btnW);
            if (TimelineCareerCategories.IsAvailableInMode(TimelineCareerCategory.Milestones, gameMode))
                DrawCategoryToggle(TimelineCareerCategory.Milestones,
                    new GUIContent("Milestones",
                        "Only milestone rows: every milestone and record credited, past and future."),
                    btnW);
            if (TimelineCareerCategories.IsAvailableInMode(TimelineCareerCategory.Tech, gameMode))
                DrawCategoryToggle(TimelineCareerCategory.Tech,
                    new GUIContent("Tech",
                        "Only tech rows: each technology you unlocked, past and future."),
                    btnW);
        }

        /// <summary>The Contracts button's hover before its slot sentence.</summary>
        internal const string ContractsToggleTooltip = "Only contract rows, past and future.";

        /// <summary>The Strategies button's hover before its slot sentence.</summary>
        internal const string StrategiesToggleTooltip = "Only strategy rows, past and future.";

        /// <summary>Game seconds per slot-count refresh: the counts move only when a
        /// recorded accept / activation or a deadline passes, and a minute is the finest
        /// unit the player's clock shows.</summary>
        internal const double CareerSlotRefreshSeconds = 60.0;

        /// <summary>
        /// A category button's hover: its own sentence, then the slot sentence when there
        /// is one. A null or empty <paramref name="slotSentence"/> leaves the base text.
        /// </summary>
        internal static string BuildCategoryTooltip(string baseTooltip, string slotSentence)
        {
            if (string.IsNullOrEmpty(slotSentence)) return baseTooltip;
            return baseTooltip + " " + slotSentence;
        }

        /// <summary>
        /// Whether the cached slot counts must be rebuilt: never built, invalidated by a
        /// ledger change, the clock moved backwards (a rewind), or a new game minute began.
        /// </summary>
        internal static bool ShouldRebuildCareerSlots(bool dirty, bool missing,
                                                      double builtUT, double liveUT)
        {
            if (dirty || missing) return true;
            if (liveUT < builtUT) return true;
            return Math.Floor(liveUT / CareerSlotRefreshSeconds)
                != Math.Floor(builtUT / CareerSlotRefreshSeconds);
        }

        /// <summary>
        /// The two hover texts for a game mode and a snapshot: Career gets the slot
        /// sentences (<see cref="CareerSlotSummary.FormatSlotSentence"/>); any other mode,
        /// or no snapshot, the bare base texts.
        /// </summary>
        internal static void ComposeCareerSlotTooltips(Game.Modes? gameMode,
            CareerSlotSummary.Snapshot? snapshot,
            out string contractsTooltip, out string strategiesTooltip)
        {
            if (gameMode != Game.Modes.CAREER || !snapshot.HasValue)
            {
                contractsTooltip = ContractsToggleTooltip;
                strategiesTooltip = StrategiesToggleTooltip;
                return;
            }
            contractsTooltip = BuildCategoryTooltip(ContractsToggleTooltip,
                CareerSlotSummary.FormatSlotSentence(
                    CareerSlotSummary.SlotKind.Contracts, snapshot.Value.Contracts));
            strategiesTooltip = BuildCategoryTooltip(StrategiesToggleTooltip,
                CareerSlotSummary.FormatSlotSentence(
                    CareerSlotSummary.SlotKind.Strategies, snapshot.Value.Strategies));
        }

        // Career mode only: contracts and strategies exist nowhere else. Reads the
        // effective ledger and the live Mission Control forecast (the one the accept block
        // reads), so the hover and the block agree.
        private void RefreshCareerSlotTooltips(Game.Modes? gameMode)
        {
            if (gameMode != Game.Modes.CAREER)
            {
                ComposeCareerSlotTooltips(gameMode, null,
                    out contractsToggleTooltip, out strategiesToggleTooltip);
                return;
            }
            double liveUT = Planetarium.GetUniversalTime();
            if (!ShouldRebuildCareerSlots(careerSlotSnapshotDirty, !careerSlotSnapshot.HasValue,
                    careerSlotSnapshotUT, liveUT))
                return;

            careerSlotSnapshot = CareerSlotSummary.Build(
                EffectiveState.ComputeELS(),
                liveUT,
                CommittedFutureIndexCache.IsAutoAcceptContractSnapshot,
                ContractSlotReservation.ForecastNow(),
                LedgerOrchestrator.FacilityInstallLevels);
            careerSlotSnapshotUT = liveUT;
            careerSlotSnapshotDirty = false;
            ComposeCareerSlotTooltips(gameMode, careerSlotSnapshot,
                out contractsToggleTooltip, out strategiesToggleTooltip);
            // The counts are in the key, so a CHANGED count logs at once and only an
            // unchanged rebuild (a new game minute) is throttled.
            ParsekLog.VerboseRateLimited("Timeline",
                "career-slot-hover|" + contractsToggleTooltip + "|" + strategiesToggleTooltip,
                "Career slot hover rebuilt "
                + CareerSlotSummary.FormatSnapshotForLog(careerSlotSnapshot.Value, liveUT)
                + " contractsHover='" + contractsToggleTooltip + "'"
                + " strategiesHover='" + strategiesToggleTooltip + "'");
        }

        private void DrawCategoryToggle(TimelineCareerCategory category, GUIContent content, float btnW)
        {
            TimelineTierFilterMode view = ViewOfCategory(category);
            bool active = tierFilterMode == view;
            if (GUILayout.Toggle(active, content, toggleButtonStyle, GUILayout.Width(btnW))
                && !active)
            {
                SelectView(view);
                ParsekLog.Verbose("UI", $"Timeline filter: Career category {category}");
            }
        }

        /// <summary>
        /// Falls back when the selected category view does not exist in the loaded game's
        /// mode (a Career save's Contracts view carried into a Science or Sandbox save): the
        /// first category the mode shows, else Overview. Logged once per fallback.
        /// </summary>
        private void EnsureViewAvailableInMode(Game.Modes? gameMode)
        {
            TimelineTierFilterMode resolved =
                ResolveViewForMode(tierFilterMode, gameMode, lastCareerCategory);
            if (resolved == tierFilterMode) return;
            ParsekLog.Info("UI",
                $"Timeline filter: view {tierFilterMode} is not shown in game mode "
                + $"{TimelineCareerCategories.ModeToken(gameMode)} - falling back to {resolved}");
            tierFilterMode = resolved;
        }

        // ----- pure view decisions -----

        /// <summary>The category a view shows, or None for the four non-career views.</summary>
        internal static TimelineCareerCategory CategoryOfView(TimelineTierFilterMode mode)
        {
            switch (mode)
            {
                case TimelineTierFilterMode.Contracts: return TimelineCareerCategory.Contracts;
                case TimelineTierFilterMode.Strategies: return TimelineCareerCategory.Strategies;
                case TimelineTierFilterMode.Facilities: return TimelineCareerCategory.Facilities;
                case TimelineTierFilterMode.Milestones: return TimelineCareerCategory.Milestones;
                case TimelineTierFilterMode.Tech: return TimelineCareerCategory.Tech;
                default: return TimelineCareerCategory.None;
            }
        }

        /// <summary>The Career view of a category; Overview for None.</summary>
        internal static TimelineTierFilterMode ViewOfCategory(TimelineCareerCategory category)
        {
            switch (category)
            {
                case TimelineCareerCategory.Contracts: return TimelineTierFilterMode.Contracts;
                case TimelineCareerCategory.Strategies: return TimelineTierFilterMode.Strategies;
                case TimelineCareerCategory.Facilities: return TimelineTierFilterMode.Facilities;
                case TimelineCareerCategory.Milestones: return TimelineTierFilterMode.Milestones;
                case TimelineCareerCategory.Tech: return TimelineTierFilterMode.Tech;
                default: return TimelineTierFilterMode.Overview;
            }
        }

        internal static bool IsCareerCategoryView(TimelineTierFilterMode mode)
            => CategoryOfView(mode) != TimelineCareerCategory.None;

        /// <summary>What filter row 2 draws for a view.</summary>
        internal static TimelineContextRow ResolveContextRow(TimelineTierFilterMode mode)
        {
            if (IsCareerCategoryView(mode)) return TimelineContextRow.Categories;
            if (mode == TimelineTierFilterMode.RewindOrFastForward
                || mode == TimelineTierFilterMode.ReFly)
                return TimelineContextRow.Empty;
            return TimelineContextRow.Sources;
        }

        /// <summary>Whether a context row takes a line in the filter area. An Empty row
        /// draws nothing, so the time-range row sits directly under the view row.</summary>
        internal static bool ShouldDrawContextRow(TimelineContextRow row)
            => row != TimelineContextRow.Empty;

        /// <summary>
        /// The context row this pass draws. Re-resolved from the selected view on the
        /// Layout pass (or when nothing was latched yet); every other pass of the frame
        /// keeps the Layout pass's answer. A view button clicked earlier in the same pass
        /// changes <paramref name="mode"/> but not the row, so the Layout and the following
        /// passes emit the same controls; the new row appears from the next frame's Layout.
        /// </summary>
        internal static TimelineContextRow LatchContextRow(
            bool isLayoutPass, bool hasLatched, TimelineContextRow latched,
            TimelineTierFilterMode mode)
        {
            if (isLayoutPass || !hasLatched) return ResolveContextRow(mode);
            return latched;
        }

        /// <summary>Whether row 1 draws the Career cell: false in Sandbox and the mission
        /// modes, where no career category exists.</summary>
        internal static bool ShouldDrawCareerViewButton(Game.Modes? gameMode)
            => TimelineCareerCategories.AnyAvailableInMode(gameMode);

        /// <summary>Whether a view exists in a game mode: the four non-career views always,
        /// a category view only where <see cref="TimelineCareerCategories.IsAvailableInMode"/>
        /// says so.</summary>
        internal static bool IsViewAvailableInMode(TimelineTierFilterMode mode, Game.Modes? gameMode)
        {
            TimelineCareerCategory category = CategoryOfView(mode);
            return category == TimelineCareerCategory.None
                || TimelineCareerCategories.IsAvailableInMode(category, gameMode);
        }

        /// <summary>The seam's form of <see cref="IsViewAvailableInMode"/>, over the tab
        /// INDEX; an out-of-range index answers false.</summary>
        internal static bool IsViewIndexAvailableInMode(int index, Game.Modes? gameMode)
        {
            if (index < (int)TimelineTierFilterMode.Overview || index > (int)TimelineTierFilterMode.Tech)
                return false;
            return IsViewAvailableInMode((TimelineTierFilterMode)index, gameMode);
        }

        /// <summary>The view to draw: the selected one when the mode shows it, else the
        /// remembered category resolved for the mode, else Overview.</summary>
        internal static TimelineTierFilterMode ResolveViewForMode(TimelineTierFilterMode mode,
            Game.Modes? gameMode, TimelineCareerCategory lastCategory)
        {
            if (IsViewAvailableInMode(mode, gameMode)) return mode;
            TimelineCareerCategory fallback =
                TimelineCareerCategories.ResolveRemembered(lastCategory, gameMode);
            return fallback == TimelineCareerCategory.None
                ? TimelineTierFilterMode.Overview
                : ViewOfCategory(fallback);
        }

        /// <summary>The Custom button's label in the time-range preset row.</summary>
        internal const string CustomRangeButtonName = "Custom";

        /// <summary>
        /// Which one of the six time-range buttons draws lit: <c>Custom</c> while it is
        /// selected or the filter holds a range no preset names (a slider drag); otherwise
        /// the active preset's name; otherwise <c>All</c>. Exactly one answer, so the row
        /// never lights two buttons and always names the range in force.
        /// </summary>
        internal static string ResolveLitTimeRangeButton(bool customSelected, bool rangeActive,
            string activePresetName)
        {
            if (customSelected) return CustomRangeButtonName;
            if (!rangeActive) return TestCommands.TestCommandUiWindowState.PresetAllToken;
            return string.IsNullOrEmpty(activePresetName)
                ? CustomRangeButtonName
                : activePresetName;
        }

        private string LitTimeRangeButton(TimeRangeFilterState filter)
            => ResolveLitTimeRangeButton(customRangeSelected,
                filter != null && filter.IsActive, filter?.ActivePresetName);

        private bool IsCustomRangeLit(TimeRangeFilterState filter)
            => LitTimeRangeButton(filter) == CustomRangeButtonName;

        /// <summary>
        /// The Custom toggle's click body (and the seam's <c>customRange</c> write).
        /// <para>On: Custom lights and the sliders show. A preset range in force is kept
        /// as the same range without its preset name, so the list does not change and the
        /// thumbs start where the preset left them; with no range the list stays whole
        /// until a thumb moves.</para>
        /// <para>Off: back to All - the filter clears and the thumbs return to the ends -
        /// because a row with nothing lit would hide which range applies.</para>
        /// </summary>
        internal void SetCustomRangeSelected(TimeRangeFilterState filter, bool on)
        {
            if (on)
            {
                customRangeSelected = true;
                if (filter != null && filter.IsActive && filter.ActivePresetName != null)
                {
                    string from = filter.ActivePresetName;
                    filter.SetRange(filter.MinUT ?? sliderBoundMin, filter.MaxUT ?? sliderBoundMax);
                    ParsekLog.Verbose("UI",
                        $"Time-range filter: Custom selected, keeping the '{from}' range as a custom range");
                }
                else
                {
                    ParsekLog.Verbose("UI", "Time-range filter: Custom selected, sliders shown");
                }
                return;
            }

            customRangeSelected = false;
            filter?.Clear();
            sliderMin = sliderBoundMin;
            sliderMax = sliderBoundMax;
            ParsekLog.Verbose("UI", "Time-range filter: Custom off, cleared (All)");
        }

        /// <summary>
        /// A slider drag's body: the thumbs define the range, stored with no preset name,
        /// and Custom becomes the lit button. A thumb at its end stores the bound itself, not
        /// its float: the bound is a row's own time, and a float rounded past it would drop
        /// that row.
        /// </summary>
        internal void ApplyCustomSliderRange(TimeRangeFilterState filter, float min, float max)
        {
            if (min > max) min = max;
            sliderMin = min;
            sliderMax = max;
            customRangeSelected = true;
            filter?.SetRange(
                min <= sliderBoundMin && sliderBoundsInitialized ? sliderBoundMinUT : min,
                max >= sliderBoundMax && sliderBoundsInitialized ? sliderBoundMaxUT : max);
        }

        /// <summary>
        /// Recomputes the sliders' bounds and puts the thumbs where the filter says: at the
        /// ends with no range in force, else at the range's own ends held inside the bounds.
        /// </summary>
        internal void RefreshSliderBounds(TimeRangeFilterState filter,
            IReadOnlyList<Recording> committed, IReadOnlyList<TimelineEntry> rows, double currentUT)
        {
            TimeRangeFilterLogic.ComputeSliderBounds(committed, rows, currentUT,
                out sliderBoundMinUT, out sliderBoundMaxUT);
            sliderBoundMin = (float)sliderBoundMinUT;
            sliderBoundMax = (float)sliderBoundMaxUT;
            sliderBoundsInitialized = true;
            bool ranged = filter != null && filter.IsActive;
            sliderMin = ranged && filter.MinUT.HasValue
                ? ClampToSliderBounds(filter.MinUT.Value) : sliderBoundMin;
            sliderMax = ranged && filter.MaxUT.HasValue
                ? ClampToSliderBounds(filter.MaxUT.Value) : sliderBoundMax;
        }

        private void DrawTimeRangeFilterBar()
        {
            var filter = parentUI.TimeRangeFilter;
            // [Phase 3] ERS-routed: time-range slider bounds are computed from
            // visible recordings only.
            var committed = EffectiveState.ComputeERS();
            double currentUT = 0;
            try { currentUT = Planetarium.GetUniversalTime(); } catch { }

            // Recompute slider bounds when timeline data changes. Runs with the sliders
            // hidden too: a preset applied by the seam clamps against these bounds. The rows
            // are rebuilt after this bar draws, so a rebuild asks for one more pass, taken on
            // a Layout event: a bound that moved between Layout and Repaint could change
            // whether the sliders draw.
            if (!sliderBoundsInitialized || timelineDirty
                || (sliderBoundsStale && Event.current.type == EventType.Layout))
            {
                sliderBoundsStale = false;
                RefreshSliderBounds(filter, committed, cachedTimeline, currentUT);
            }

            bool hasRange = sliderBoundMax - sliderBoundMin > 1f;

            // Row 3, always drawn: the four presets, All and Custom on the six-cell grid
            // shared with rows 1 and 2, exactly one of them lit (ResolveLitTimeRangeButton),
            // so the range in force is always on screen.
            float btnW = GetFilterCellWidth(TimelineFilterRow.TimeRange);
            string lit = LitTimeRangeButton(filter);
            GUILayout.Space(2);
            GUILayout.BeginHorizontal();

            // The four preset ranges come from the shared pure resolver
            // (TimeRangeFilterLogic.TryResolvePresetRange) rather than from expressions
            // here, so the automation-only `UiAction op=state key=preset` applier drives
            // the SAME arithmetic instead of a second copy of it.
            DrawPresetButton(filter,
                new GUIContent("Last Day",
                    "Narrows the list to rows from the last day of game time."),
                lit, currentUT, btnW);
            DrawPresetButton(filter,
                new GUIContent("Last 7d",
                    "Narrows the list to rows from the last seven days of game time."),
                lit, currentUT, btnW);
            DrawPresetButton(filter,
                new GUIContent("Last 30d",
                    "Narrows the list to rows from the last thirty days of game time."),
                lit, currentUT, btnW);
            DrawPresetButton(filter,
                new GUIContent("This Year",
                    "Narrows the list to rows from the current game year."),
                lit, currentUT, btnW);
            // "All" clears the filter; ApplyTimeRangePreset's no-range arm is its body.
            DrawPresetButton(filter,
                new GUIContent("All", "Clears the time filter and shows the whole timeline."),
                lit, currentUT, btnW);

            // "Custom" toggles the From / To sliders underneath. Disabled while the data
            // spans no range to slide over, unless it is already the lit button.
            bool customLit = lit == CustomRangeButtonName;
            bool prevEnabled = GUI.enabled;
            GUI.enabled = prevEnabled && (hasRange || customLit);
            bool newCustom = GUILayout.Toggle(customLit,
                new GUIContent(CustomRangeButtonName,
                    "Shows From / To sliders for picking your own start and end time."),
                toggleButtonStyle, GUILayout.Width(btnW));
            GUI.enabled = prevEnabled;
            if (newCustom != customLit)
                SetCustomRangeSelected(filter, newCustom);

            GUILayout.EndHorizontal();

            // The From / To sliders draw only while Custom is lit (read after the click
            // above, so a click shows or hides them in the same frame).
            if (!hasRange || !IsCustomRangeLit(filter)) return;

            // No range readout line above the sliders: each slider prints its own value on
            // its right, so the pair already reads as the whole range.

            // From slider - slider gets a vertical nudge so the track aligns
            // with the label baselines (IMGUI's default slider renders a few px
            // higher than the adjacent labels in a horizontal row).
            GUILayout.BeginHorizontal();
            string fromLabel = TimeRangeFilterLogic.FormatSliderLabel(sliderMin);
            GUILayout.Label("From:", GUILayout.Width(38));
            GUILayout.BeginVertical();
            GUILayout.Space(9f);
            float newMin = GUILayout.HorizontalSlider(sliderMin, sliderBoundMin, sliderBoundMax);
            GUILayout.EndVertical();
            GUILayout.Label(fromLabel, GUILayout.Width(120));
            GUILayout.EndHorizontal();

            // To slider
            GUILayout.BeginHorizontal();
            string toLabel = TimeRangeFilterLogic.FormatSliderLabel(sliderMax);
            GUILayout.Label("To:", GUILayout.Width(38));
            GUILayout.BeginVertical();
            GUILayout.Space(9f);
            float newMax = GUILayout.HorizontalSlider(sliderMax, sliderBoundMin, sliderBoundMax);
            GUILayout.EndVertical();
            GUILayout.Label(toLabel, GUILayout.Width(120));
            GUILayout.EndHorizontal();

            // Apply immediately on slider change (ApplyCustomSliderRange clamps From <= To).
            if (System.Math.Abs(newMin - sliderMin) > 0.5f || System.Math.Abs(newMax - sliderMax) > 0.5f)
                ApplyCustomSliderRange(filter, newMin, newMax);
        }

        /// <summary>
        /// One time-range preset toggle. Takes the whole <see cref="GUIContent"/> rather
        /// than a name plus a tooltip string so the caller's tooltip is a literal
        /// <c>new GUIContent(...)</c> argument, which is the shape the help-strip budget
        /// gate (TooltipEchoBudgetTests) can actually scan. The preset key is
        /// <c>content.text</c>, so label and stored preset name cannot drift apart.
        /// </summary>
        private void DrawPresetButton(TimeRangeFilterState filter, GUIContent content,
            string litButton, double currentUT, float width)
        {
            string name = content.text;
            bool isActive = litButton == name;
            if (GUILayout.Toggle(isActive, content, toggleButtonStyle,
                    GUILayout.Width(width)) && !isActive)
            {
                ApplyTimeRangePreset(filter, name, currentUT);
            }
        }

        /// <summary>
        /// The preset button's own click body: resolve the named range, store it under the
        /// preset name and move the thumbs.
        ///
        /// <para>The filter holds the range as named. Only the thumbs are clamped to the slider
        /// bounds, which span every flight and every row up to now or later, so a drag of one
        /// thumb after a preset drops no row at the other end.</para>
        ///
        /// <para>Extracted from <see cref="DrawPresetButton"/> so the automation-only
        /// <c>UiAction op=state key=preset</c> applier runs THIS body rather than a copy:
        /// a seam that re-implemented it would photograph a filter no button can produce. Callable
        /// outside the draw pass - it touches the filter state and two floats, nothing
        /// IMGUI.</para>
        /// </summary>
        internal void ApplyTimeRangePreset(TimeRangeFilterState filter, string name,
                                           double currentUT)
        {
            if (filter == null) return;
            // Any preset (All included) is the lit button from here on; Custom goes dark
            // and its sliders hide.
            customRangeSelected = false;
            if (!TimeRangeFilterLogic.TryResolvePresetRange(name, currentUT,
                                                            out double minUT, out double maxUT))
            {
                // "All": no range. Clears the filter and returns the thumbs to the ends.
                filter.Clear();
                sliderMin = sliderBoundMin;
                sliderMax = sliderBoundMax;
                ParsekLog.Verbose("UI", "Time-range filter: cleared (All)");
                return;
            }
            filter.SetRange(minUT, maxUT, name);
            sliderMin = ClampToSliderBounds(minUT);
            sliderMax = ClampToSliderBounds(maxUT);
            ParsekLog.Verbose("UI", $"Time-range filter: preset '{name}' " +
                $"[{TimeRangeFilterLogic.FormatSliderLabel(minUT)} - " +
                $"{TimeRangeFilterLogic.FormatSliderLabel(maxUT)}]");
        }

        private float ClampToSliderBounds(double ut)
        {
            if (ut < sliderBoundMin) return sliderBoundMin;
            return ut > sliderBoundMax ? sliderBoundMax : (float)ut;
        }

        private void DrawEntryList()
        {
            entryRows.BeginTiming();
            if (cachedTimeline == null || cachedTimeline.Count == 0)
            {
                if (openScrollPending)
                {
                    // Nothing to scroll; never fire later on a list the player is already using.
                    openScrollPending = false;
                    ParsekLog.Verbose("Timeline", "Open scroll: skipped, no timeline entries");
                }
                GUILayout.Space(5);
                GUILayout.Label("No timeline entries.", parentUI.GetEmptyStateStyle());
                return;
            }

            double currentUT = 0;
            try { currentUT = Planetarium.GetUniversalTime(); } catch { }

            GUILayout.Space(5);

            // Pending cross-link scroll: the target's index among the drawn rows, found on the
            // Repaint that then measures that row's top (Layout hands out dummy rects).
            int crossLinkRow = -1;
            float crossLinkRowTop = float.NaN;
            TimelineScrollTarget target = pendingScrollTarget;
            // A pending jump makes the next Layout draw every row, so that the row it wants is measured.
            if (!target.IsEmpty && Event.current.type == EventType.Repaint && entryRows.DrewEveryRow)
            {
                crossLinkRow = FindScrollTargetRow(
                    cachedTimeline, e => IsEntryVisible(e, currentUT), target, currentUT);
                if (crossLinkRow < 0)
                {
                    // E14: stale id (recording purged, subject outside the time range or
                    // visibility filter, etc.). The pending target is still cleared below,
                    // but the click trail is not silent.
                    ParsekLog.Verbose("Timeline",
                        $"Timeline scroll target not found: {target.Describe()}");
                }
                pendingScrollTarget = default;
                openScrollPending = false;
            }

            // Row rects are real only on Repaint (Layout hands out dummy rects), so the open
            // scroll measures on the first Repaint and applies the offset for the next frame.
            bool measureOpenScroll = openScrollPending && Event.current.type == EventType.Repaint
                && entryRows.DrewEveryRow;
            if (measureOpenScroll)
                openScrollRowTops.Clear();

            // Identical visible rows at the same time draw as one row with an "(xN)" count.
            // Folded before the header so the time column can fit the countdown row's label.
            // The Layout picks them and the frame's other passes keep them.
            if (Event.current.type == EventType.Layout || !ReferenceEquals(drawRowsSource, cachedTimeline))
            {
                drawRowsSource = cachedTimeline;
                int repeatsHidden = CollapseRepeatedRows(cachedTimeline, e => IsEntryVisible(e, currentUT),
                    currentUT, drawRowIndices, drawRowCounts);
                if (repeatsHidden != lastLoggedRepeatsHidden)
                {
                    lastLoggedRepeatsHidden = repeatsHidden;
                    ParsekLog.Verbose("Timeline",
                        "Repeated rows: " + repeatsHidden.ToString(System.Globalization.CultureInfo.InvariantCulture)
                        + " identical same-time row(s) folded into an (xN) count");
                }
            }
            UpdateTimeColumnWidth(currentUT);

            DrawResourceColumnHeader();

            previousFundsCell = null;
            previousScienceCell = null;

            timelineScrollPos = GUILayout.BeginScrollView(timelineScrollPos, GUILayout.ExpandHeight(true));

            // Dark list-area background (matches Career State / Recordings body look).
            GUILayout.BeginVertical(GUI.skin.box);

            bool dividerDrawn = false;
            bool countdownRowDrawn = false;
            rowHover.BeginList(Event.current.type == EventType.Repaint);
            // While a warp box is open every row is drawn, so its control number moves once and
            // not with every scroll; while the press that opened it is held, not at all.
            bool warpBoxOpen = warpFocusedField != WarpField.None;
            bool mouseHeld = GUIUtility.hotControl != 0;
            bool drawAllRows = openScrollPending || !pendingScrollTarget.IsEmpty || (warpBoxOpen && !mouseHeld);
            warpFieldFocus.BeginPass();
            if (warpBoxOpen && drawAllRows && !entryRows.DrewEveryRow && Event.current.type == EventType.Layout)
                warpFieldFocus.Take();
            entryRows.BeginRows(timelineScrollPos.y, timelineWindowRect.height, EntryRowHeightSignature(), drawAllRows,
                holdRows: warpBoxOpen && mouseHeld);

            for (int r = 0; r < drawRowIndices.Count; r++)
            {
                int i = drawRowIndices[r];
                var entry = cachedTimeline[i];
                bool showCountdownTime = TryConsumeCountdownTimeLabel(
                    entry.UT, currentUT, true, ref countdownRowDrawn);

                // Draw divider before the first future entry
                if (!dividerDrawn && entry.UT > currentUT)
                {
                    DrawNowDivider(currentUT);
                    dividerDrawn = true;
                    // The first row after the divider prints its numbers.
                    previousFundsCell = null;
                    previousScienceCell = null;
                }

                bool isFuture = entry.UT > currentUT;
                if (!entryRows.BeginRow(EntryRowKey(entry)))
                {
                    PassOverResourceCells(i);
                    continue;
                }
                DrawEntryRow(entry, i, isFuture, currentUT, showCountdownTime, drawRowCounts[r],
                    entryRows.AtFirstRowInView);
                entryRows.EndRow();
                if (r == crossLinkRow)
                    crossLinkRowTop = GUILayoutUtility.GetLastRect().y;
                if (measureOpenScroll && !dividerDrawn)
                    openScrollRowTops.Add(GUILayoutUtility.GetLastRect().y);
            }

            // Draw divider at the end if all entries are in the past
            if (!dividerDrawn)
            {
                DrawNowDivider(currentUT);
            }

            entryRows.EndRows();
            rowHover.EndList();

            GUILayout.EndVertical();
            GUILayout.EndScrollView();
            entryRows.CaptureListView();
            entryRows.LogDraw(() => $"entries={cachedTimeline.Count} rows={drawRowIndices.Count}");

            if (!float.IsNaN(crossLinkRowTop))
            {
                timelineScrollPos.y = crossLinkRowTop;
                ParsekLog.Verbose("Timeline",
                    $"Cross-link: scrolled to row {crossLinkRow} for {target.Describe()} scrollY="
                    + crossLinkRowTop.ToString("F0", System.Globalization.CultureInfo.InvariantCulture));
            }

            if (measureOpenScroll)
            {
                float openScrollY = ResolveOpenScrollY(openScrollRowTops, OpenScrollContextRows);
                timelineScrollPos.y = openScrollY;
                openScrollPending = false;
                ParsekLog.Verbose("Timeline",
                    "Open scroll: now divider after rowsAbove=" + openScrollRowTops.Count
                    + " scrollY=" + openScrollY.ToString("F0", System.Globalization.CultureInfo.InvariantCulture)
                    + " contextRows=" + OpenScrollContextRows);
                openScrollRowTops.Clear();
            }
        }

        /// <summary>
        /// Pure: the scroll offset that shows the "now" divider with
        /// <paramref name="contextRows"/> rows above it. <paramref name="rowTopsAboveDivider"/>
        /// holds the content-space top of every visible row drawn before the divider, in draw
        /// order. With no more rows than the context above the divider the list stays at the
        /// top; otherwise the row <paramref name="contextRows"/> above the divider becomes the
        /// first one in view. The scroll view clamps the offset to its own content, so a
        /// divider near the end of a short list still lands in view.
        /// </summary>
        internal static float ResolveOpenScrollY(IReadOnlyList<float> rowTopsAboveDivider, int contextRows)
        {
            if (rowTopsAboveDivider == null) return 0f;
            if (contextRows < 1) contextRows = 1;
            int count = rowTopsAboveDivider.Count;
            if (count <= contextRows) return 0f;
            float y = rowTopsAboveDivider[count - contextRows];
            if (float.IsNaN(y) || float.IsInfinity(y) || y < 0f) return 0f;
            return y;
        }

        private bool IsEntryVisible(TimelineEntry entry, double currentUT)
        {
            if (entry == null) return false;
            bool actionable = true;
            if (tierFilterMode == TimelineTierFilterMode.RewindOrFastForward)
            {
                var rec = FindRecordingById(entry.RecordingId);
                bool canFastForward = false;
                if (ShouldShowFastForwardButton(rec, entry.UT > currentUT))
                    canFastForward = CanFastForwardAtCurrentUT(rec, currentUT);

                bool canRewind = false;
                if (ShouldShowRewindButton(rec, entry.UT > currentUT))
                    canRewind = CanRewindWithResolvedSaveState(rec);

                actionable = HasActionableRewindOrFastForwardButton(
                    entry, rec, currentUT, canFastForward, canRewind);
            }
            else if (tierFilterMode == TimelineTierFilterMode.ReFly)
            {
                var rec = FindRecordingById(entry.RecordingId);
                RewindPoint rp;
                int slotListIndex;
                string routeReason;
                var route = RecordingsTableUI.ResolveUnfinishedFlightRewindRoute(
                    rec, out rp, out slotListIndex, out routeReason);
                actionable = HasActionableFlyOrSealButton(entry, rec, route, rp, slotListIndex);
            }

            var filter = parentUI.TimeRangeFilter;
            bool rangeActive = filter != null && filter.IsActive;
            return IsEntryVisibleInView(tierFilterMode, entry, actionable,
                showRecordingEntries, showActionEntries, showEventEntries,
                rangeActive ? filter.MinUT : null, rangeActive ? filter.MaxUT : null);
        }

        /// <summary>
        /// Pure row filter for one view.
        /// <list type="bullet">
        /// <item>Overview: T1 rows only; Details: both tiers. Both apply the three source
        /// toggles.</item>
        /// <item>Rewind/FF and Re-Fly: only rows whose R / FF or Fly / Seal button is
        /// actionable (<paramref name="actionableInActionView"/>, resolved by the caller
        /// against live recordings), any tier, then the source toggles (Recordings is
        /// forced on there).</item>
        /// <item>A Career category: every row of that category, both tiers, player actions
        /// and events alike; the source toggles are ignored.</item>
        /// </list>
        /// The time range applies in EVERY view, a category view included: a "Last N" range
        /// ends at now and so hides the future rows, which the lit preset button names.
        /// </summary>
        internal static bool IsEntryVisibleInView(TimelineTierFilterMode mode, TimelineEntry entry,
            bool actionableInActionView, bool showRecordings, bool showActions, bool showEvents,
            double? rangeMinUT, double? rangeMaxUT)
        {
            if (entry == null) return false;

            TimelineCareerCategory viewCategory = CategoryOfView(mode);
            if (viewCategory != TimelineCareerCategory.None)
            {
                if (entry.CareerCategory != viewCategory) return false;
            }
            else
            {
                if (mode == TimelineTierFilterMode.RewindOrFastForward
                    || mode == TimelineTierFilterMode.ReFly)
                {
                    if (!actionableInActionView) return false;
                }
                else if (entry.Tier == SignificanceTier.T2 && mode == TimelineTierFilterMode.Overview)
                {
                    return false;
                }

                switch (ResolveSourceToggle(entry.Source, entry.IsPlayerAction))
                {
                    case TimelineSourceToggle.Recordings:
                        if (!showRecordings) return false;
                        break;
                    case TimelineSourceToggle.Actions:
                        if (!showActions) return false;
                        break;
                    case TimelineSourceToggle.Events:
                        if (!showEvents) return false;
                        break;
                }
            }

            return TimeRangeFilterLogic.IsUTInRange(entry.UT, rangeMinUT, rangeMaxUT);
        }

        /// <summary>
        /// Pure: the index among VISIBLE rows of the first row the target matches, or -1.
        /// The index is what the scroll offset is computed from, so hidden rows do not
        /// count.
        /// </summary>
        internal static int FindScrollTargetRow(IReadOnlyList<TimelineEntry> entries,
            Func<TimelineEntry, bool> isVisible, TimelineScrollTarget target)
        {
            return FindScrollTargetRow(entries, isVisible, target, double.NaN);
        }

        /// <summary>
        /// Pure: as above, counting drawn rows, so a repeat folded into its row's "(xN)"
        /// count (<see cref="CollapseRepeatedRows"/>) is not a row of its own; a target that
        /// matches only a folded repeat scrolls to the row that carries it.
        /// </summary>
        internal static int FindScrollTargetRow(IReadOnlyList<TimelineEntry> entries,
            Func<TimelineEntry, bool> isVisible, TimelineScrollTarget target, double currentUT)
        {
            if (entries == null || isVisible == null || target.IsEmpty) return -1;
            int visibleRow = -1;
            TimelineEntry anchor = null;
            for (int i = 0; i < entries.Count; i++)
            {
                TimelineEntry e = entries[i];
                if (!isVisible(e)) continue;
                if (anchor == null || !IsRepeatedRow(anchor, e, currentUT))
                {
                    anchor = e;
                    visibleRow++;
                }
                if (target.Matches(e)) return visibleRow;
            }
            return -1;
        }

        /// <summary>
        /// Two rows read as one event shown twice when they are less than this far apart in
        /// UT: one capture writes its sibling rows at the same frame, so the bound only keeps
        /// float noise from splitting them, never folds rows a player would see as separate.
        /// </summary>
        internal const double RepeatedRowUtToleranceSeconds = 1.0;

        /// <summary>
        /// Pure: true when <paramref name="candidate"/> draws exactly like
        /// <paramref name="anchor"/> at the same time, so the Timeline shows it as the
        /// anchor's "(xN)" count instead of a second identical line (owner request
        /// 2026-12-04: a tourism contract's per-tourist objectives read four times). Same
        /// source, type, text, color and strike / player-action style, UTs within
        /// <see cref="RepeatedRowUtToleranceSeconds"/> and on the same side of now
        /// (<paramref name="currentUT"/>; NaN skips that check). Recording rows also need
        /// the same recording, because their buttons act on it.
        /// </summary>
        internal static bool IsRepeatedRow(TimelineEntry anchor, TimelineEntry candidate, double currentUT)
        {
            if (anchor == null || candidate == null || ReferenceEquals(anchor, candidate)) return false;
            if (anchor.Source != candidate.Source || anchor.Type != candidate.Type) return false;
            if (string.IsNullOrEmpty(anchor.DisplayText)
                || !string.Equals(anchor.DisplayText, candidate.DisplayText, StringComparison.Ordinal))
                return false;
            if (anchor.IsEffective != candidate.IsEffective
                || anchor.IsPlayerAction != candidate.IsPlayerAction
                || anchor.DisplayColor != candidate.DisplayColor)
                return false;
            if (!(Math.Abs(candidate.UT - anchor.UT) < RepeatedRowUtToleranceSeconds)) return false;
            if (!double.IsNaN(currentUT) && (anchor.UT > currentUT) != (candidate.UT > currentUT))
                return false;
            if (anchor.Source == TimelineSource.Recording
                && !string.Equals(anchor.RecordingId, candidate.RecordingId, StringComparison.Ordinal))
                return false;
            return true;
        }

        /// <summary>
        /// Pure: the rows the Timeline draws, in order. Each visible entry either starts a
        /// row or, when it repeats the row's first entry (<see cref="IsRepeatedRow"/>) and
        /// only hidden entries lie between them, adds one to that row's count.
        /// <paramref name="rowIndices"/> receives each row's entry index and
        /// <paramref name="rowCounts"/> its count (1 = no repeats); both are cleared first.
        /// Returns how many entries were folded into a count.
        /// </summary>
        internal static int CollapseRepeatedRows(IReadOnlyList<TimelineEntry> entries,
            Func<TimelineEntry, bool> isVisible, double currentUT,
            List<int> rowIndices, List<int> rowCounts)
        {
            rowIndices.Clear();
            rowCounts.Clear();
            if (entries == null || isVisible == null) return 0;
            int folded = 0;
            TimelineEntry anchor = null;
            for (int i = 0; i < entries.Count; i++)
            {
                TimelineEntry e = entries[i];
                if (!isVisible(e)) continue;
                if (anchor != null && IsRepeatedRow(anchor, e, currentUT))
                {
                    rowCounts[rowCounts.Count - 1]++;
                    folded++;
                    continue;
                }
                anchor = e;
                rowIndices.Add(i);
                rowCounts.Add(1);
            }
            return folded;
        }

        /// <summary>Pure: a row's text with its repeat count, "text (x2)"; count 1 leaves it as is.</summary>
        internal static string FormatRepeatedRowText(string text, int count)
        {
            if (count <= 1) return text;
            return (text ?? "") + " (x" + count.ToString(System.Globalization.CultureInfo.InvariantCulture) + ")";
        }

        // Two entries that read the same are the same row to the list, whatever build of the
        // cached timeline they come from; the ones left equal are told apart by their order.
        private static VisibleRowKey EntryRowKey(TimelineEntry entry)
            => new VisibleRowKey(entry.RecordingId, entry.DisplayText,
                unchecked((((int)entry.Type * 397) ^ entry.UT.GetHashCode()) & int.MaxValue));

        // The columns left of the description decide where its text wraps.
        private int EntryRowHeightSignature()
        {
            unchecked
            {
                int h = (int)ParsekUI.AppliedUiComplexityMode;
                h = h * 397 + timeColumnWidth.GetHashCode();
                h = h * 397 + (drawFundsColumn ? fundsColumnWidth.GetHashCode() : 0);
                return h * 397 + (drawScienceColumn ? scienceColumnWidth.GetHashCode() : 0);
            }
        }

        // The "now" line is one row of the list, like the entries around it.
        private void DrawNowDivider(double currentUT)
        {
            if (!entryRows.BeginRow(new VisibleRowKey(null, null, NowDividerRowKind)))
                return;
            GUILayout.BeginVertical();
            string utText = FormatTimelineEntryTimeLabel(
                currentUT, currentUT, showCountdownTime: false);

            GUILayout.Space(3);
            GUILayout.BeginHorizontal();
            // First column: the current-time label, sized to the UT column so the rule starts
            // where the entry rows' description column does.
            // The label is wider than the column ("(now)" and the rule glyphs), so it keeps its
            // own width rather than widening the column for every row.
            string nowLabel = $"\u2500\u2500 {utText} (now)";
            GUILayout.Label(new GUIContent(nowLabel, NowDividerTooltip), timelineGrayStyle,
                GUILayout.ExpandWidth(false));
            GUILayout.Space(14f);
            // Second column: a thin rule that fills the remaining width and grows on resize,
            // so the "now" line is unmistakable across the whole window.
            GUILayout.Box(GUIContent.none, nowDividerLineStyle,
                GUILayout.ExpandWidth(true), GUILayout.Height(2f));
            GUILayout.EndHorizontal();
            GUILayout.Space(3);
            GUILayout.EndVertical();
            entryRows.EndRow();
        }

        /// <summary>Pure: the time column width from the measured width of its widest
        /// label, rounded up with a few pixels of slack; the fallback when the measure is
        /// not usable.</summary>
        internal static float ResolveTimeColumnWidth(float measuredWidestLabel)
        {
            if (float.IsNaN(measuredWidestLabel) || float.IsInfinity(measuredWidestLabel)
                || measuredWidestLabel <= 0f)
                return TimeColumnFallbackWidth;
            return (float)System.Math.Ceiling(measuredWidestLabel) + 3f;
        }

        internal static bool TryConsumeCountdownTimeLabel(
            double entryUT, double currentUT, bool entryVisible, ref bool countdownRowAlreadyDrawn)
        {
            // The present line is before the first visible row strictly after now,
            // so equal-UT rows keep the compact date label.
            if (!entryVisible || countdownRowAlreadyDrawn || entryUT <= currentUT)
                return false;

            countdownRowAlreadyDrawn = true;
            return true;
        }

        internal static string FormatTimelineEntryTimeLabel(
            double entryUT, double currentUT, bool showCountdownTime)
        {
            if (showCountdownTime)
                return ParsekTimeFormat.FormatCountdown(entryUT - currentUT);

            try { return DropDateCommas(KSPUtil.PrintDateCompact(entryUT, true)); }
            catch { return entryUT.ToString("F0", System.Globalization.CultureInfo.InvariantCulture); }
        }

        /// <summary>Pure: KSP's compact date "Y4, D20, 01:01" as "Y4 D20 01:01" (owner request
        /// 2026-12-12: narrower, no commas). Stock writes ", " between the parts
        /// (decompiled <c>KSPUtil.DefaultDateTimeFormatter.PrintDateCompact</c>, KSP 1.12.5).</summary>
        internal static string DropDateCommas(string stockCompactDate)
        {
            if (string.IsNullOrEmpty(stockCompactDate)) return stockCompactDate ?? "";
            return stockCompactDate.Replace(", ", " ");
        }

        /// <summary>Pure: a resource column's width from its widest cell and header, with
        /// a few pixels of slack; the fallback when the measure is unusable.</summary>
        internal static float ResolveResourceColumnWidth(float measuredWidestCell, float measuredWidestHeader)
        {
            float w = Math.Max(measuredWidestCell, measuredWidestHeader);
            if (float.IsNaN(w) || float.IsInfinity(w) || w <= 0f)
                return ResourceColumnFallbackWidth;
            return (float)System.Math.Ceiling(w) + 2f;
        }

        /// <summary>
        /// Pure: the Science column's width (owner request 2026-12-12, "1 more character
        /// width"): the widest cell or header plus one digit, and never narrower than a
        /// four-character value, so 4-character values always fit with room to spare.
        /// </summary>
        internal static float ResolveScienceColumnWidth(
            float measuredWidestCell, float measuredWidestHeader, float oneCharWidth, float fourCharWidth)
        {
            float w = Math.Max(measuredWidestCell, measuredWidestHeader);
            if (float.IsNaN(w) || float.IsInfinity(w) || w <= 0f)
                return ResourceColumnFallbackWidth;
            float extra = float.IsNaN(oneCharWidth) || float.IsInfinity(oneCharWidth) || oneCharWidth < 0f
                ? 0f : oneCharWidth;
            float floor = float.IsNaN(fourCharWidth) || float.IsInfinity(fourCharWidth) || fourCharWidth < 0f
                ? 0f : fourCharWidth;
            return ResolveResourceColumnWidth(Math.Max(w + extra, floor), 0f);
        }

        /// <summary>
        /// Pure: the UT a row's Funds / Science cell reads the curve at (todo
        /// TIMELINE-SPENDABLE-LEAD-WINDOW). A row ahead of the clock but inside the ledger's
        /// held window (<see cref="LedgerHeldWindow"/>: the seconds a Rewind to Launch winds the
        /// clock back, whose rows the loaded world already holds) reads at the held-through UT,
        /// the point the ledger and the stock hover count as now, so every such row shows what
        /// the player has; any other row reads at its own UT.
        /// </summary>
        internal static double ResolveCellReadUT(double entryUT, double clockUT, double heldThroughUT)
        {
            if (double.IsNaN(entryUT) || double.IsNaN(clockUT) || double.IsInfinity(clockUT)
                || entryUT <= clockUT)
                return entryUT;
            return LedgerHeldWindow.ApplyHeldFloor(entryUT, heldThroughUT);
        }

        /// <summary>Pure: a row's cell text, empty when the array does not cover it.</summary>
        internal static string CellText(string[] cells, int entryIndex)
        {
            if (cells == null || entryIndex < 0 || entryIndex >= cells.Length) return "";
            return cells[entryIndex] ?? "";
        }

        /// <summary>
        /// Pure: the Funds / Science cell text of every entry, from the curves (null when a
        /// curve is missing, so the column stays blank). With the clock and the ledger's
        /// held-through UT, a row inside the held window reads the curve where the ledger's
        /// now is (<see cref="ResolveCellReadUT"/>); NaN for either reads every row at its own UT.
        /// </summary>
        internal static string[] ComputeResourceCells(
            IReadOnlyList<TimelineEntry> entries, SpendableCurve curve, double clockUT, double heldThroughUT)
        {
            if (entries == null || curve == null) return null;
            var cells = new string[entries.Count];
            for (int i = 0; i < entries.Count; i++)
            {
                TimelineEntry e = entries[i];
                cells[i] = e == null
                    ? ""
                    : TimelineResourceColumns.FormatCompact(
                        curve.SpendableAt(ResolveCellReadUT(e.UT, clockUT, heldThroughUT)));
            }
            return cells;
        }

        /// <summary>Recomputes the cell texts when the cached timeline or a ledger curve
        /// changed (each recalculation installs a new curve object).</summary>
        private void RefreshResourceCellsIfStale()
        {
            SpendableCurve funds = LedgerOrchestrator.Funds?.SpendableCurve;
            SpendableCurve science = LedgerOrchestrator.Science?.SpendableCurve;
            double heldThroughUT = LedgerHeldWindow.HeldThroughUT;
            if (ReferenceEquals(resourceCellsTimeline, cachedTimeline)
                && ReferenceEquals(resourceCellsFundsCurve, funds)
                && ReferenceEquals(resourceCellsScienceCurve, science)
                && SameHeldThroughUT(resourceCellsHeldThroughUT, heldThroughUT))
                return;
            resourceCellsTimeline = cachedTimeline;
            resourceCellsFundsCurve = funds;
            resourceCellsScienceCurve = science;
            resourceCellsHeldThroughUT = heldThroughUT;

            double nowUT = double.NaN;
            try { nowUT = Planetarium.GetUniversalTime(); } catch { }
            // The ledger's now: the clock, or the held-through UT while a Rewind to Launch's
            // lead window holds rows the loaded world already has (what the hover counts).
            double ledgerNowUT = LedgerHeldWindow.ApplyHeldFloor(nowUT, heldThroughUT);

            fundsCellText = ComputeResourceCells(cachedTimeline, funds, nowUT, heldThroughUT);
            scienceCellText = ComputeResourceCells(cachedTimeline, science, nowUT, heldThroughUT);
            listDateLabelWidth = MeasureWidestDateLabel(cachedTimeline);
            fundsColumnWidth = MeasureResourceColumn(fundsCellText, TimelineResourceColumns.FundsHeader);
            scienceColumnWidth = MeasureScienceColumn(scienceCellText);

            var ic = System.Globalization.CultureInfo.InvariantCulture;
            ParsekLog.Verbose("Timeline",
                "Resource columns refreshed: entries=" + (cachedTimeline?.Count ?? 0).ToString(ic)
                + " fundsCurve=" + (funds != null) + " scienceCurve=" + (science != null)
                + " fundsColumn=" + drawFundsColumn + " scienceColumn=" + drawScienceColumn
                + " " + DescribeNowAgreement("funds", funds, LedgerOrchestrator.Funds?.GetAvailableFunds(), ledgerNowUT)
                + " " + DescribeNowAgreement("science", science, LedgerOrchestrator.Science?.GetAvailableScience(), ledgerNowUT)
                + " heldThroughUT=" + (LedgerHeldWindow.IsUsableHeldUT(heldThroughUT)
                    ? heldThroughUT.ToString("F1", ic) : "none")
                + " dateColumn=" + listDateLabelWidth.ToString("F0", ic)
                + " " + DescribeScienceColumnFit(scienceColumnWidth, MeasureGray(ScienceColumnFourCharSample)));
        }

        /// <summary>The four-character value the Science column always fits.</summary>
        internal const string ScienceColumnFourCharSample = "9999";

        /// <summary>Pure: "scienceColumnWidth=W fourCharWidth=F fourCharFits=True" for the
        /// refresh line (lane TL-3 pins the fit).</summary>
        internal static string DescribeScienceColumnFit(float columnWidth, float fourCharWidth)
        {
            var ic = System.Globalization.CultureInfo.InvariantCulture;
            return "scienceColumnWidth=" + columnWidth.ToString("F0", ic)
                + " fourCharWidth=" + fourCharWidth.ToString("F0", ic)
                + " fourCharFits=" + (fourCharWidth > 0f && columnWidth >= fourCharWidth);
        }

        private static bool SameHeldThroughUT(double a, double b)
            => (double.IsNaN(a) && double.IsNaN(b)) || a == b;

        private float MeasureGray(string text)
        {
            if (timelineGrayStyle == null || string.IsNullOrEmpty(text)) return 0f;
            return timelineGrayStyle.CalcSize(new GUIContent(text)).x;
        }

        /// <summary>The Science column: <see cref="ResolveScienceColumnWidth"/> over the
        /// widest cell, the header, one digit and a four-character value.</summary>
        private float MeasureScienceColumn(string[] cells)
        {
            if (timelineGrayStyle == null) return ResourceColumnFallbackWidth;
            float widest = 0f;
            var seen = new HashSet<string>(StringComparer.Ordinal);
            if (cells != null)
            {
                for (int i = 0; i < cells.Length; i++)
                {
                    string c = cells[i];
                    if (string.IsNullOrEmpty(c) || !seen.Add(c)) continue;
                    widest = Math.Max(widest, MeasureGray(c));
                }
            }
            return ResolveScienceColumnWidth(widest,
                MeasureGray(TimelineResourceColumns.ScienceHeader),
                MeasureGray("0"), MeasureGray(ScienceColumnFourCharSample));
        }

        /// <summary>The widest date label the list draws (each distinct text measured once),
        /// 0 for an empty list.</summary>
        private float MeasureWidestDateLabel(IReadOnlyList<TimelineEntry> entries)
        {
            if (timelineGrayStyle == null || entries == null) return 0f;
            float widest = 0f;
            var seen = new HashSet<string>(StringComparer.Ordinal);
            for (int i = 0; i < entries.Count; i++)
            {
                TimelineEntry e = entries[i];
                if (e == null) continue;
                string label = FormatTimelineEntryTimeLabel(e.UT, e.UT, showCountdownTime: false);
                if (string.IsNullOrEmpty(label) || !seen.Add(label)) continue;
                widest = Math.Max(widest, timelineGrayStyle.CalcSize(new GUIContent(label)).x);
            }
            return widest;
        }

        /// <summary>Sets the time column for this frame: the widest list date or the
        /// countdown row's label, whichever is wider. The countdown text is re-measured
        /// only when it changes; it is the same for the Layout and Repaint passes of one
        /// frame (one clock).</summary>
        private void UpdateTimeColumnWidth(double currentUT)
        {
            float countdown = 0f;
            int row = FirstFutureDrawRow(cachedTimeline, drawRowIndices, currentUT);
            if (row >= 0 && timelineCountdownStyle != null)
            {
                string text = FormatTimelineEntryTimeLabel(
                    cachedTimeline[drawRowIndices[row]].UT, currentUT, showCountdownTime: true);
                if (!string.Equals(text, countdownLabelText, StringComparison.Ordinal))
                {
                    countdownLabelText = text;
                    countdownLabelWidth = timelineCountdownStyle.CalcSize(new GUIContent(text)).x;
                }
                countdown = countdownLabelWidth;
            }
            timeColumnWidth = ResolveTimeColumnWidth(Math.Max(listDateLabelWidth, countdown));
        }

        /// <summary>Pure: the first drawn row strictly after now (the countdown row,
        /// <see cref="TryConsumeCountdownTimeLabel"/>), -1 when every drawn row is past.</summary>
        internal static int FirstFutureDrawRow(
            IReadOnlyList<TimelineEntry> entries, List<int> drawRowIndices, double currentUT)
        {
            if (entries == null || drawRowIndices == null) return -1;
            for (int r = 0; r < drawRowIndices.Count; r++)
            {
                int i = drawRowIndices[r];
                if (i >= 0 && i < entries.Count && entries[i] != null && entries[i].UT > currentUT)
                    return r;
            }
            return -1;
        }

        /// <summary>
        /// Pure: "fundsNow=X fundsAvailable=Y fundsMatch=True" - the column's value at the clock next to
        /// the module's own available (the stock widget hover's Total less Reserved), so a log
        /// shows the two agree. match is within half a unit (the cell floors to whole units).
        /// </summary>
        internal static string DescribeNowAgreement(string pool, SpendableCurve curve, double? available, double nowUT)
        {
            var ic = System.Globalization.CultureInfo.InvariantCulture;
            if (curve == null || !available.HasValue || double.IsNaN(nowUT))
                return pool + "Now=n/a";
            double atNow = curve.SpendableAt(nowUT);
            bool match = Math.Abs(atNow - available.Value) < 0.5;
            return pool + "Now=" + atNow.ToString("F1", ic)
                + " " + pool + "Available=" + available.Value.ToString("F1", ic)
                + " " + pool + "Match=" + match;
        }

        /// <summary>A resource column's width: its header or the widest cell the list holds,
        /// whichever is wider. Measured once per refresh, each distinct text once.</summary>
        private float MeasureResourceColumn(string[] cells, string header)
        {
            if (timelineGrayStyle == null) return ResourceColumnFallbackWidth;
            float widest = 0f;
            var seen = new HashSet<string>(StringComparer.Ordinal);
            if (cells != null)
            {
                for (int i = 0; i < cells.Length; i++)
                {
                    string c = cells[i];
                    if (string.IsNullOrEmpty(c) || !seen.Add(c)) continue;
                    widest = Math.Max(widest, timelineGrayStyle.CalcSize(new GUIContent(c)).x);
                }
            }
            return ResolveResourceColumnWidth(widest,
                timelineGrayStyle.CalcSize(new GUIContent(header)).x);
        }

        private GUIStyle RightAligned(GUIStyle style)
        {
            GUIStyle right;
            if (style == null) return null;
            if (!rightAlignedStyles.TryGetValue(style, out right))
            {
                right = new GUIStyle(style) { alignment = TextAnchor.UpperRight };
                rightAlignedStyles[style] = right;
            }
            return right;
        }

        /// <summary>One Funds / Science cell: always one Label (Layout and Repaint draw the
        /// same controls), its text blank while it repeats the row above.</summary>
        private void DrawResourceCell(string text, ref string previous, bool force, GUIStyle style, float width)
        {
            bool print = TimelineResourceColumns.ShouldPrint(text, previous, force);
            GUILayout.Space(ResourceColumnGap);
            GUILayout.Label(print ? text : "", RightAligned(style), GUILayout.Width(width));
            if (!string.IsNullOrEmpty(text))
                previous = text;
        }

        // A row out of view still counts as "the row above" for the next one.
        private void PassOverResourceCells(int rowIndex)
        {
            string funds = CellText(fundsCellText, rowIndex);
            if (!string.IsNullOrEmpty(funds)) previousFundsCell = funds;
            string science = CellText(scienceCellText, rowIndex);
            if (!string.IsNullOrEmpty(science)) previousScienceCell = science;
        }

        /// <summary>The Funds / Science header above the list, aligned with the columns.
        /// Drawn outside the scroll view so it stays in sight.</summary>
        private void DrawResourceColumnHeader()
        {
            if (!drawFundsColumn && !drawScienceColumn) return;
            GUILayout.BeginHorizontal();
            // The rows sit inside the scroll view's box: start the header where they do.
            RectOffset boxPad = GUI.skin.box.padding;
            RectOffset boxMargin = GUI.skin.box.margin;
            GUILayout.Space(boxPad.left + boxMargin.left);
            GUILayout.Label("", timelineGrayStyle, GUILayout.Width(timeColumnWidth));
            if (drawFundsColumn)
            {
                GUILayout.Space(ResourceColumnGap);
                GUILayout.Label(new GUIContent(TimelineResourceColumns.FundsHeader,
                    TimelineResourceColumns.FundsHeaderTooltip),
                    RightAligned(timelineGrayStyle), GUILayout.Width(fundsColumnWidth));
            }
            if (drawScienceColumn)
            {
                GUILayout.Space(ResourceColumnGap);
                GUILayout.Label(new GUIContent(TimelineResourceColumns.ScienceHeader,
                    TimelineResourceColumns.ScienceHeaderTooltip),
                    RightAligned(timelineGrayStyle), GUILayout.Width(scienceColumnWidth));
            }
            GUILayout.FlexibleSpace();
            GUILayout.EndHorizontal();
        }

        private void DrawEntryRow(
            TimelineEntry entry, int rowIndex, bool isFuture, double currentUT, bool showCountdownTime,
            int repeatCount, bool forcePrint)
        {
            GUILayout.BeginHorizontal();

            // Basic / Advanced gating (design 4.1a). The Go to cross-link navigates to the
            // MISSIONS tab, so it is gated by that TARGET surface's key, not by its host
            // window's (Timeline itself is visible in both modes). Missions is a surface Basic
            // KEEPS, so this reads true in both modes - the gate stays for the invariant it
            // states, not to hide anything: it is what makes "Go to can never point at a hidden
            // destination" mechanical rather than a comment. Retargeting the button at a hidden
            // surface would flip it back to hiding, which is the correct failure.
            // Read the FRAME-LATCHED mode, never the settings field: Go to is a control, and
            // the Layout and Repaint passes of one frame must agree on the control count.
            bool showMissionCrossLink = UiSurfaceVisibility.IsVisible(
                UiSurface.TabMissions, ParsekUI.AppliedUiComplexityMode);

            // Pick style based on entry state
            GUIStyle style;
            if (!entry.IsEffective)
                style = timelineStrikethroughStyle;
            else if (isFuture)
                style = timelineDimStyle;
            else if (entry.IsCheat)
                style = timelinePinkStyle;
            else if (entry.IsPlayerAction)
                style = timelineBlueStyle;
            else
                style = GetStyleForColor(entry.DisplayColor);

            // UT column
            string time = FormatTimelineEntryTimeLabel(entry.UT, currentUT, showCountdownTime);
            GUILayout.Label(time, showCountdownTime ? timelineCountdownStyle : style,
                GUILayout.Width(timeColumnWidth));

            // Funds / Science columns, right-aligned, blank while they repeat the row above,
            // but the first row that can be read always prints them.
            if (drawFundsColumn)
                DrawResourceCell(CellText(fundsCellText, rowIndex), ref previousFundsCell, forcePrint, style, fundsColumnWidth);
            if (drawScienceColumn)
                DrawResourceCell(CellText(scienceCellText, rowIndex), ref previousScienceCell, forcePrint, style, scienceColumnWidth);

            // Visual spacer between the left columns and the description: the breathing room
            // before the R / FF / L / Go to buttons on the far right, tighter after a
            // resource column.
            GUILayout.Space(drawFundsColumn || drawScienceColumn
                ? DescriptionGapAfterResourceColumns : DescriptionGap);

            // Description text.
            string description = FormatRepeatedRowText(entry.DisplayText, repeatCount);
            // Row hover: only the row hovered on the last Repaint gets a tooltip (its text is
            // memoized per entry), so no hover string is built per row per frame. Either way
            // this is ONE Label, so the Layout and Repaint control counts stay identical.
            string hover = rowHover.WantsTooltip(rowIndex)
                ? rowHover.GetText(entry, isFuture, rowHoverBuilder ?? (rowHoverBuilder = BuildRowHover))
                : null;
            if (hover != null)
                GUILayout.Label(new GUIContent(description, hover), style, GUILayout.ExpandWidth(true));
            else
                GUILayout.Label(description, style, GUILayout.ExpandWidth(true));
            if (Event.current.type == EventType.Repaint)
                rowHover.ObserveRow(rowIndex, GUILayoutUtility.GetLastRect().Contains(Event.current.mousePosition));

            // R/FF + Go to for RecordingStart entries (R/FF first, Go to last for alignment)
            if (entry.Type == TimelineEntryType.RecordingStart && !string.IsNullOrEmpty(entry.RecordingId))
            {
                var rec = FindRecordingById(entry.RecordingId);
                if (rec != null)
                {
                    var tableUI = ParsekWindowSet.Of(parentUI).GetRecordingsTableUI();
                    var flight = parentUI.Flight;
                    // Use the CommittedRecordings index here: every ghost-engine /
                    // watch-mode API below keys on that raw list, not on ERS. Same
                    // index would happen to work for the very first launch of a
                    // session, but for any recording sitting after a supersede the
                    // ERS index points at the wrong ghostStates[] slot.
                    int recIndex = FindCommittedRecordingIndexById(committedIndexById, entry.RecordingId);

                    // Watch button - flight only. Shown disabled for entries that
                    // are not currently watchable so the action layout stays stable.
                    if (ShouldShowWatchButton(parentUI.InFlightMode && flight != null, rec))
                        DrawWatchButton(rec, recIndex, flight);

                    bool showFastForward = ShouldShowFastForwardButton(rec, isFuture);
                    bool showRewind = ShouldShowRewindButton(rec, isFuture);

                    if (showFastForward)
                    {
                        // Future recording: FF button
                        string ffReason;
                        bool canFF = CanFastForwardNow(rec, out ffReason);
                        GUI.enabled = canFF;
                        bool ffClicked = GUILayout.Button(new GUIContent("FF", canFF ? "Fast-forward to this launch" : ffReason),
                            GUILayout.Width(GetRowActionButtonWidth(TimelineRowActionButtonKind.FastForward)));
                        DisabledHoverEcho.CarryLastControl(canFF, ffReason);
                        if (ffClicked)
                        {
                            ParsekLog.Info("UI",
                                $"Timeline FF button clicked: \"{rec.VesselName}\" id={rec.RecordingId}");
                            tableUI.ShowFastForwardConfirmation(rec);
                        }
                        GUI.enabled = true;
                    }
                    else if (showRewind)
                    {
                        // Past/active recording: Rewind button
                        string rewindReason;
                        bool canRewind = CanRewindWithResolvedSaveState(rec, out rewindReason);
                        GUI.enabled = canRewind;
                        bool rewindClicked = GUILayout.Button(new GUIContent("R", canRewind ? "Rewind to this launch" : rewindReason),
                            GUILayout.Width(GetRowActionButtonWidth(TimelineRowActionButtonKind.Rewind)));
                        DisabledHoverEcho.CarryLastControl(canRewind, rewindReason);
                        if (rewindClicked)
                        {
                            ParsekLog.Info("UI",
                                $"Timeline rewind button clicked: \"{rec.VesselName}\" id={rec.RecordingId}");
                            tableUI.ShowRewindConfirmation(rec);
                        }
                        GUI.enabled = true;
                    }

                    // Go to button - always last, right-aligned. Shown in both modes (design 4.1a).
                    if (showMissionCrossLink)
                    {
                        // Shown DISABLED rather than dropped when the row has no mission to go
                        // to (mirrors the Watch button above, and keeps the row layout stable).
                        GUI.enabled = CanGoToMission(rec);
                        bool goToClicked = GUILayout.Button(
                                new GUIContent(GoToButtonLabel, GetGoToMissionTooltip(rec)),
                                GUILayout.Width(GetRowActionButtonWidth(TimelineRowActionButtonKind.GoTo)));
                        // GUI.enabled is still the button's own value here - it is restored
                        // to true only after the click block below. Kept in this shape so the
                        // TimelineGoToMissionTests source gate still reads the predicate
                        // straight off the assignment.
                        DisabledHoverEcho.CarryLastControl(GUI.enabled, GetGoToMissionTooltip(rec));
                        if (goToClicked)
                        {
                            tableUI.ShowMissionForRecording(entry.RecordingId);
                            ParsekLog.Verbose("Timeline",
                                $"GoTo: \"{rec.VesselName}\" id={entry.RecordingId}");
                        }
                        GUI.enabled = true;
                    }
                }
            }
            else if ((entry.Type == TimelineEntryType.UnfinishedFlightSeparation
                      || entry.Type == TimelineEntryType.Separation)
                     && !string.IsNullOrEmpty(entry.RecordingId))
            {
                // Separation row: tree-child split point. UF flavour gets
                // Fly/Seal actions, and so does a ship left safely in orbit whose
                // flight is open; the plain post-merge / non-UF flavour just
                // gets Go to. No Watch / R / FF - those are
                // launch-playback affordances, not split affordances.
                var rec = FindRecordingById(entry.RecordingId);
                if (rec != null)
                {
                    var tableUI = ParsekWindowSet.Of(parentUI).GetRecordingsTableUI();

                    if (IsReFlyRow(entry))
                    {
                        DrawTimelineFlySealButtons(rec);
                    }

                    // Same gate as the RecordingStart row above (design 4.1a).
                    if (showMissionCrossLink)
                    {
                        // Shown DISABLED rather than dropped when the row has no mission to go
                        // to (mirrors the Watch button above, and keeps the row layout stable).
                        GUI.enabled = CanGoToMission(rec);
                        bool goToClicked = GUILayout.Button(
                                new GUIContent(GoToButtonLabel, GetGoToMissionTooltip(rec)),
                                GUILayout.Width(GetRowActionButtonWidth(TimelineRowActionButtonKind.GoTo)));
                        // GUI.enabled is still the button's own value here - it is restored
                        // to true only after the click block below. Kept in this shape so the
                        // TimelineGoToMissionTests source gate still reads the predicate
                        // straight off the assignment.
                        DisabledHoverEcho.CarryLastControl(GUI.enabled, GetGoToMissionTooltip(rec));
                        if (goToClicked)
                        {
                            tableUI.ShowMissionForRecording(entry.RecordingId);
                            ParsekLog.Verbose("Timeline",
                                $"GoTo: \"{rec.VesselName}\" id={entry.RecordingId} " +
                                $"(separation entry, type={entry.Type})");
                        }
                        GUI.enabled = true;
                    }
                }
            }

            GUILayout.EndHorizontal();
        }

        /// <summary>
        /// Draw the timeline-row "Fly" and "Seal" buttons for an Unfinished
        /// Flight separation entry. Resolves the RP slot via the shared
        /// <see cref="RecordingsTableUI.ResolveUnfinishedFlightRewindRoute"/>
        /// so the timeline and the Recordings table dispatch through the
        /// same code path. Fly opens <see cref="RewindInvoker.ShowDialog"/>;
        /// Seal uses the same slot-close path as the Recordings table.
        /// </summary>
        private void DrawTimelineFlySealButtons(Recording rec)
        {
            float width = GetRowActionButtonWidth(TimelineRowActionButtonKind.Rewind);

            RewindPoint rp;
            int slotListIndex;
            string routeReason;
            var route = RecordingsTableUI.ResolveUnfinishedFlightRewindRoute(
                rec, out rp, out slotListIndex, out routeReason);

            bool resolvable = IsResolvedFlySealRoute(route, rp, slotListIndex);

            if (!resolvable)
            {
                var descriptor = BuildFlySealButtonDescriptor(
                    resolvable: false, canInvoke: false, unavailableReason: routeReason,
                    rewatching: RewatchEditLock.IsLocked);
                DrawTimelineFlySealButtons(width, descriptor, out _, out _);
                return;
            }

            string reason;
            bool canInvoke = RecordingsTableUI.CanInvokeRewindPointSlot(
                rp, slotListIndex, out reason);
            var buttonState = BuildFlySealButtonDescriptor(
                resolvable: true, canInvoke: canInvoke, unavailableReason: reason,
                rewatching: RewatchEditLock.IsLocked);
            bool flyClicked;
            bool sealClicked;
            DrawTimelineFlySealButtons(width, buttonState, out flyClicked, out sealClicked);
            if (flyClicked)
            {
                ParsekLog.Info("UI",
                    $"Timeline Fly button clicked: \"{rec.VesselName}\" id={rec.RecordingId} " +
                    $"rp={rp.RewindPointId ?? "<no-id>"} slot={slotListIndex}");
                RewindInvoker.ShowDialog(rp, slotListIndex);
            }

            if (sealClicked && !RewatchEditLock.RefuseEdit("timeline-seal"))
            {
                ParsekLog.Info("UI",
                    $"Timeline Seal button clicked: \"{rec.VesselName}\" id={rec.RecordingId} " +
                    $"rp={rp.RewindPointId ?? "<no-id>"} slot={slotListIndex}");
                RecordingsTableUI.HandleSealUnfinishedFlightClick(rec, rp, slotListIndex);
            }
        }

        private static void DrawTimelineFlySealButtons(
            float width,
            TimelineFlySealButtonDescriptor descriptor,
            out bool flyClicked,
            out bool sealClicked)
        {
            GUI.enabled = descriptor.FlyEnabled;
            flyClicked = GUILayout.Button(
                new GUIContent("Fly", descriptor.FlyTooltip),
                GUILayout.Width(width));
            DisabledHoverEcho.CarryLastControl(descriptor.FlyEnabled, descriptor.FlyTooltip);
            GUI.enabled = descriptor.SealEnabled;
            sealClicked = GUILayout.Button(
                new GUIContent("Seal", descriptor.SealTooltip),
                GUILayout.Width(width));
            DisabledHoverEcho.CarryLastControl(descriptor.SealEnabled, descriptor.SealTooltip);
            GUI.enabled = true;
        }

        /// <summary>
        /// Why "Warp to time" is greyed out. Three separate gates share the one button:
        /// the entered time may not be reachable (the planner already words that), or a
        /// warp may already be running, or one may be waiting to resume at the Space
        /// Center. Only the first is covered by the button's own tooltip, which still
        /// holds the ENABLED wording in the other two. Pure for unit testing.
        /// </summary>
        /// <param name="planReason">
        /// The warp planner's own refusal wording, already player-facing.
        /// </param>
        // A running rewatch comes first: it greys the button whatever the date.
        internal static string WarpToTimeDisabledReason(
            bool actionable, string planReason, bool hasPendingWarp, bool hasDeferredKscWarp, bool rewatching = false)
        {
            if (rewatching)
                return RewatchHooks.NotWhileRewatchingText;
            if (!actionable)
                return string.IsNullOrEmpty(planReason) ? "Enter a time to warp to" : planReason;
            if (hasPendingWarp)
                return "A warp is already running";
            if (hasDeferredKscWarp)
                return "This warp continues at the Space Center";
            return string.Empty;
        }

        internal static bool ShouldShowFastForwardButton(Recording rec, bool isFuture)
        {
            return isFuture && rec != null;
        }

        /// <summary>
        /// Whether a past/active RecordingStart row draws the "R" (Rewind to this launch)
        /// button. The row must be the LAUNCH row of its rewind save, not merely a row from
        /// which one resolves.
        /// <para>Finding P12: `GetRewindSaveFileName` walks to the TREE ROOT, so every
        /// branch of a tree answered non-empty and got its own R - and an EVA row's R
        /// rewound the PARENT launch, with only the confirm dialog's "(from branch ...)"
        /// line hinting at it. The Recordings table has suppressed exactly this since the
        /// multi-segment-chain fix; the launch-row half of its predicate is shared here as
        /// <see cref="RecordingsTableUI.IsLaunchRewindRow"/>.</para>
        /// <para>Deliberately NOT the whole of
        /// <c>RecordingsTableUI.ShouldShowLegacyRewindButton</c>: that also suppresses a row
        /// which is ITSELF an unfinished flight, because the table gives such a row a
        /// dedicated Re-Fly-column button instead. The Timeline has no such column on a
        /// RecordingStart row (its Fly / Seal buttons live on the separate
        /// UnfinishedFlightSeparation entries), so suppressing here would strand the
        /// crashed-parent row with no rewind at all - the case
        /// `ShouldShowRewindButton_ActiveParentUnfinishedFlightWithLaunchSave_ReturnsTrue`
        /// pins.</para>
        /// </summary>
        internal static bool ShouldShowRewindButton(Recording rec, bool isFuture)
        {
            return !isFuture
                && rec != null
                && !string.IsNullOrEmpty(RecordingStore.GetRewindSaveFileName(rec))
                && RecordingsTableUI.IsLaunchRewindRow(rec);
        }

        internal static bool HasActionableRewindOrFastForwardButton(
            TimelineEntry entry, Recording rec, double currentUT, bool canFastForward, bool canRewind)
        {
            if (entry == null || entry.Type != TimelineEntryType.RecordingStart)
                return false;

            bool isFuture = entry.UT > currentUT;
            return (ShouldShowFastForwardButton(rec, isFuture) && canFastForward)
                || (ShouldShowRewindButton(rec, isFuture) && canRewind);
        }

        internal static bool HasActionableFlyOrSealButton(
            TimelineEntry entry,
            Recording rec,
            RecordingsTableUI.UnfinishedFlightRewindRoute route,
            RewindPoint rp,
            int slotListIndex)
        {
            return IsReFlyRow(entry)
                && rec != null
                && IsResolvedFlySealRoute(route, rp, slotListIndex);
        }

        /// <summary>Whether a Timeline row carries Fly and Seal: a listed unfinished flight, or
        /// the Separation row of a safe ship whose flight is still open.</summary>
        internal static bool IsReFlyRow(TimelineEntry entry)
        {
            return entry != null
                && (entry.Type == TimelineEntryType.UnfinishedFlightSeparation
                    || (entry.Type == TimelineEntryType.Separation && entry.OffersReFly));
        }

        internal static bool IsResolvedFlySealRoute(
            RecordingsTableUI.UnfinishedFlightRewindRoute route,
            RewindPoint rp,
            int slotListIndex)
        {
            return route == RecordingsTableUI.UnfinishedFlightRewindRoute.Resolved
                && rp != null
                && slotListIndex >= 0
                && rp.ChildSlots != null
                && slotListIndex < rp.ChildSlots.Count;
        }

        /// <summary>
        /// The hover text of one row, composed from the pure builders: the walk's not-counted
        /// reason on a greyed row, the stock control a future row holds
        /// (<see cref="ReservationExplanation.ForTimelineRow"/>, the click-blocks' own
        /// predicates over the committed-future index), then the row kind's details. Called
        /// through the memo only, for the hovered row.
        /// </summary>
        private string BuildRowHover(TimelineEntry entry, bool isFuture)
        {
            if (entry == null) return null;
            var ic = System.Globalization.CultureInfo.InvariantCulture;
            string notCounted = null;
            string hold = null;
            string details = null;
            try
            {
                if (!entry.IsEffective && entry.Action != null)
                    notCounted = TimelineRowHover.NotCounted(entry.Action.NotCountedReason);
                if (isFuture && entry.Action != null)
                    hold = ReservationExplanation.ForTimelineRow(
                        entry,
                        CommittedFutureIndexCache.Current,
                        CommittedFutureIndexCache.CurrentUT(),
                        ReservationExplanation.DefaultDateFormatter,
                        IsPartPurchaseBlockedLive,
                        IsStrategyActiveNowLive,
                        IsUpgradePurchaseBlockedLive);
                details = BuildRowHoverDetails(entry);
            }
            catch (Exception ex)
            {
                ParsekLog.Warn("Timeline",
                    $"Row hover build failed: type={entry.Type} ut={entry.UT.ToString("F1", ic)} " +
                    $"({ex.GetType().Name}: {ex.Message})");
            }
            string text = TimelineRowHover.Compose(notCounted, hold, details);
            ParsekLog.Verbose("Timeline",
                $"Row hover built: type={entry.Type} ut={entry.UT.ToString("F1", ic)} " +
                $"future={isFuture} effective={entry.IsEffective} notCounted={notCounted != null} " +
                $"hold={hold != null} details={details != null} len={(text != null ? text.Length : 0)}");
            return text;
        }

        private string BuildRowHoverDetails(TimelineEntry entry)
        {
            switch (entry.Type)
            {
                case TimelineEntryType.ContractAccept:
                    return TimelineRowHover.ContractAccept(
                        entry.Action,
                        entry.PairedContractComplete,
                        entry.Action != null
                            ? CommittedFutureIndexCache.ContractAgentTitleFromSnapshot(entry.Action.ContractId)
                            : null,
                        ReservationExplanation.DefaultDateFormatter);
                case TimelineEntryType.ContractComplete:
                case TimelineEntryType.ContractFail:
                case TimelineEntryType.ContractCancel:
                    return TimelineRowHover.ContractOutcome(entry.Action, entry.VesselName);
                case TimelineEntryType.MilestoneAchievement:
                    return TimelineRowHover.RecordPartlyCounted(entry.Action);
                case TimelineEntryType.RecordingStart:
                    return LaunchDetails(FindRecordingById(entry.RecordingId), cachedTimelineRecordings);
                default:
                    return null;
            }
        }

        /// <summary>The hover of a launch row: who flew, how the flight ended, its mission.</summary>
        internal static string LaunchDetails(Recording rec, IReadOnlyList<Recording> recordings)
        {
            if (rec == null) return null;
            var crew = new List<string>();
            foreach (KerbalsModule.CrewSeat seat in KerbalsModule.ReadCrewSeats(rec))
                crew.Add(seat.Flier);
            Recording end = TimelineRowHover.ResolveLaunchEnd(rec, recordings);
            Mission mission = string.IsNullOrEmpty(rec.TreeId)
                ? null
                : MissionFlight.RowOfTree(rec.TreeId);
            return TimelineRowHover.Launch(
                crew, TimelineRowHover.LaunchEnd(end), mission != null ? mission.Name : null);
        }

        /// <summary>Whether stock has the strategy active now (the Administration gate's own
        /// read, <c>StrategyReservationGate.ActiveStrategyIds</c>).</summary>
        private static bool IsStrategyActiveNowLive(string strategyId)
        {
            if (string.IsNullOrEmpty(strategyId)) return false;
            try
            {
                foreach (string id in Parsek.Patches.StrategyReservationGate.ActiveStrategyIds())
                    if (string.Equals(id, strategyId, StringComparison.Ordinal)) return true;
            }
            catch (Exception)
            {
            }
            return false;
        }

        /// <summary>The live part-upgrade purchase decision (<c>StockUiPartUpgradePurchase.DecideLive</c>).</summary>
        private static bool IsUpgradePurchaseBlockedLive(string upgradeName)
        {
            if (string.IsNullOrEmpty(upgradeName)) return false;
            try
            {
                PartUpgradeHandler.Upgrade up = PartUpgradeManager.Handler.GetUpgrade(upgradeName);
                return up != null && StockUiPartUpgradePurchase.DecideLive(up).Blocked;
            }
            catch (Exception)
            {
                return false;
            }
        }

        /// <summary>The live part-purchase decision (<c>StockUiPartPurchase.DecideLive</c>).</summary>
        private static bool IsPartPurchaseBlockedLive(string partName)
        {
            if (string.IsNullOrEmpty(partName)) return false;
            try
            {
                AvailablePart ap = PartLoader.getPartInfoByName(partName);
                return ap != null && StockUiPartPurchase.DecideLive(ap).Blocked;
            }
            catch (Exception)
            {
                return false;
            }
        }

        /// <summary>
        /// True when <paramref name="rec"/> belongs to a mission the Go to cross-link can reach.
        /// <para>Missions are keyed on recording TREES, so a recording with no
        /// <see cref="Recording.TreeId"/> belongs to no mission and there is nothing to navigate
        /// to. A treeless committed recording still produces timeline rows, so without this the
        /// button would be live on those rows and do nothing when clicked. Same argument the design
        /// makes for the Basic-mode message wording (section 9.1) - an affordance that cannot
        /// act is worse than no affordance.</para>
        /// </summary>
        internal static bool CanGoToMission(Recording rec)
        {
            return rec != null && !string.IsNullOrEmpty(rec.TreeId);
        }

        /// <summary>
        /// Go to tooltip: the destination when there is one, otherwise the reason there is not.
        /// </summary>
        internal static string GetGoToMissionTooltip(Recording rec)
        {
            return CanGoToMission(rec)
                ? "Show this recording's mission"
                : "This recording is not part of a mission";
        }

        /// <summary>The cross-link button's label, spelled as the Missions tab spells it.</summary>
        internal const string GoToButtonLabel = "Go to";

        /// <summary>
        /// Every row action is one Missions Interact pair button wide
        /// (<see cref="MissionsWindowUI.InteractPairButtonWidth"/>).
        /// </summary>
        internal static float GetRowActionButtonWidth(TimelineRowActionButtonKind actionKind)
        {
            return RowActionButtonWidth;
        }

        internal static bool ShouldShowWatchButton(bool inFlightMode, Recording rec)
        {
            return inFlightMode && rec != null;
        }

        internal static TimelineWatchButtonAction GetWatchButtonAction(bool isWatching)
        {
            return isWatching ? TimelineWatchButtonAction.Exit : TimelineWatchButtonAction.Enter;
        }

        /// <inheritdoc cref="RecordingsTableUI.GetWatchButtonReason"/>
        internal static TimelineWatchButtonDescriptor BuildWatchButtonDescriptor(
            bool isWatching, bool hasGhost, bool sameBody, bool inRange, bool isDebris,
            bool bodyReadingCurrent = true, string rangeRefusal = null)
        {
            bool canWatch = RecordingsTableUI.IsWatchButtonEnabled(
                hasGhost, sameBody, inRange, isDebris);
            return new TimelineWatchButtonDescriptor(
                isWatching ? "W*" : "W",
                RecordingsTableUI.GetWatchButtonTooltip(
                    isWatching, hasGhost, sameBody, inRange, isDebris, bodyReadingCurrent, rangeRefusal),
                RecordingsTableUI.ShouldEnableWatchButton(canWatch, isWatching),
                canWatch,
                GetWatchButtonAction(isWatching));
        }

        internal static TimelineFlySealButtonDescriptor BuildFlySealButtonDescriptor(
            bool resolvable, bool canInvoke, string unavailableReason, bool rewatching = false)
        {
            string unavailable = string.IsNullOrEmpty(unavailableReason)
                ? RecordingsTableUI.ReFlyUnavailableText
                : unavailableReason;
            // A running rewatch greys Seal first: its save is put back when the rewatch ends,
            // so a seal made now would be lost.
            return new TimelineFlySealButtonDescriptor(
                flyEnabled: resolvable && canInvoke,
                flyTooltip: resolvable && canInvoke
                    ? "Re-fly from the separation moment."
                    : unavailable,
                sealEnabled: resolvable && !rewatching,
                sealTooltip: rewatching
                    ? RewatchHooks.NotWhileRewatchingText
                    : resolvable
                        ? RecordingsTableUI.SealFlightTooltip
                        : unavailable);
        }

        internal static void ApplyWatchButtonAction(
            TimelineWatchButtonAction watchAction,
            int recIndex,
            Action exitWatchMode,
            Action<int> enterWatchMode)
        {
            if (watchAction == TimelineWatchButtonAction.Exit)
                exitWatchMode?.Invoke();
            else
                enterWatchMode?.Invoke(recIndex);
        }

        /// <summary>
        /// The Timeline W button's pick over the row vessel's flight line
        /// (<see cref="BuildWatchLineIndices"/>): the optimizer cuts one flight into
        /// pieces (ascent, injection, transfer, ...), the launch row names only the
        /// first, and its ghost moves on to the later pieces. The button watches the
        /// flight, not the piece.
        /// </summary>
        internal readonly struct TimelineWatchLinePick
        {
            internal TimelineWatchLinePick(
                int targetIndex, int displayIndex, bool displayHasGhost, bool displaySameBody,
                bool displayInRange, bool isWatchingLine, string farRefusal, int targetPiece, int lineCount)
            {
                TargetIndex = targetIndex;
                DisplayIndex = displayIndex;
                DisplayHasGhost = displayHasGhost;
                DisplaySameBody = displaySameBody;
                DisplayInRange = displayInRange;
                IsWatchingLine = isWatchingLine;
                FarRefusal = farRefusal;
                TargetPiece = targetPiece;
                LineCount = lineCount;
            }

            /// <summary>The committed index a press enters, or -1 when no piece is watchable.</summary>
            internal int TargetIndex { get; }
            /// <summary>The piece whose state the button shows: the target, else the first
            /// piece with a live ghost, else the row's own piece; -1 for an empty line.</summary>
            internal int DisplayIndex { get; }
            internal bool DisplayHasGhost { get; }
            internal bool DisplaySameBody { get; }
            internal bool DisplayInRange { get; }
            /// <summary>The watched recording is a piece of this line (the button reads W*).</summary>
            internal bool IsWatchingLine { get; }
            /// <summary>The first range-refused piece's reason, the greyed button's hover.</summary>
            internal string FarRefusal { get; }
            /// <summary>The target's 1-based position in the line, 0 when there is none.</summary>
            internal int TargetPiece { get; }
            internal int LineCount { get; }
        }

        /// <summary>
        /// Picks the Timeline row's Watch target over the vessel's flight line, own piece
        /// first: the first piece with a live ghost at a watchable body that is watchable at
        /// its range (the near watch or a far start), the same conjunction and order of
        /// probes as <see cref="MissionsWindowUI.PickMissionWatchTarget"/>. Pure for unit
        /// testing.
        /// </summary>
        internal static TimelineWatchLinePick PickTimelineWatchTarget(
            IReadOnlyList<int> lineIndices, int watchedIdx,
            Func<int, bool> hasGhost, Func<int, bool> onWatchableBody,
            MissionsWindowUI.MissionMemberWatchableAtRange atRange)
        {
            int count = lineIndices != null ? lineIndices.Count : 0;
            bool isWatchingLine = false;
            string farRefusal = null;
            int target = -1;
            int targetPiece = 0;
            int firstGhost = -1;
            bool firstGhostSameBody = false;
            for (int p = 0; p < count; p++)
            {
                int i = lineIndices[p];
                if (i < 0)
                    continue;
                if (i == watchedIdx)
                    isWatchingLine = true;
                if (target >= 0 || !hasGhost(i))
                    continue;
                bool sameBody = onWatchableBody(i);
                if (firstGhost < 0)
                {
                    firstGhost = i;
                    firstGhostSameBody = sameBody;
                }
                if (!sameBody)
                    continue;
                string pieceRefusal;
                if (atRange(i, out pieceRefusal))
                {
                    target = i;
                    targetPiece = p + 1;
                }
                else if (farRefusal == null && !string.IsNullOrEmpty(pieceRefusal))
                {
                    farRefusal = pieceRefusal;
                }
            }

            if (target >= 0)
                return new TimelineWatchLinePick(target, target, true, true, true,
                    isWatchingLine, farRefusal, targetPiece, count);
            if (firstGhost >= 0)
                return new TimelineWatchLinePick(-1, firstGhost, true, firstGhostSameBody, false,
                    isWatchingLine, farRefusal, 0, count);
            int own = count > 0 ? lineIndices[0] : -1;
            return new TimelineWatchLinePick(-1, own, false, false, false,
                isWatchingLine, farRefusal, 0, count);
        }

        /// <summary>
        /// Orders a flight line's committed indices: the row's own piece first, then the
        /// other pieces by start UT (index as the tie break). Drops negative and repeated
        /// indices. Pure for unit testing.
        /// </summary>
        internal static List<int> OrderWatchLine(int ownIndex, IEnumerable<int> pieceIndices,
            Func<int, double> startUt)
        {
            var rest = new List<int>();
            if (pieceIndices != null)
            {
                foreach (int i in pieceIndices)
                {
                    if (i < 0 || i == ownIndex || rest.Contains(i))
                        continue;
                    rest.Add(i);
                }
            }
            rest.Sort((a, b) =>
            {
                int byUt = startUt(a).CompareTo(startUt(b));
                return byUt != 0 ? byUt : a.CompareTo(b);
            });
            var line = new List<int>(rest.Count + 1);
            if (ownIndex >= 0)
                line.Add(ownIndex);
            line.AddRange(rest);
            return line;
        }

        /// <summary>
        /// The recording ids of <paramref name="rec"/>'s own vessel flight, the row's own id
        /// first: the slot-vessel walk (<see cref="EffectiveState.WalkSlotVessel"/>), which
        /// covers the vessel's optimizer chain pieces, its switch continuations and its
        /// continuation past its own EVA / same-vessel Board, and never another vessel of
        /// the tree (debris, a decoupled probe, a kerbal).
        /// </summary>
        internal static List<string> CollectWatchLineRecordingIds(Recording rec, RecordingTree treeContext)
        {
            var ids = new List<string>();
            if (rec == null)
                return ids;
            if (!string.IsNullOrEmpty(rec.RecordingId))
                ids.Add(rec.RecordingId);
            SlotVesselWalk walk = EffectiveState.WalkSlotVessel(
                rec, treeContext, followOwnEvaBoard: true, collectDetail: true);
            if (walk == null)
                return ids;
            IReadOnlyList<string> walked = walk.VesselRecordingIds;
            for (int i = 0; i < walked.Count; i++)
            {
                if (!string.IsNullOrEmpty(walked[i]) && !ids.Contains(walked[i]))
                    ids.Add(walked[i]);
            }
            return ids;
        }

        /// <summary>
        /// The committed indices of <paramref name="rec"/>'s flight line, own piece first
        /// (<see cref="CollectWatchLineRecordingIds"/> through the committed-index lookup,
        /// ordered by <see cref="OrderWatchLine"/>). Pieces missing from the committed list
        /// are dropped.
        /// </summary>
        internal static List<int> BuildWatchLineIndices(Recording rec, int ownIndex,
            IReadOnlyDictionary<string, int> committedIndexLookup, IReadOnlyList<Recording> committed,
            RecordingTree treeContext = null)
        {
            List<string> ids = CollectWatchLineRecordingIds(rec, treeContext);
            var pieces = new List<int>(ids.Count);
            for (int i = 0; i < ids.Count; i++)
            {
                int index = FindCommittedRecordingIndexById(committedIndexLookup, ids[i]);
                if (index >= 0)
                    pieces.Add(index);
            }
            return OrderWatchLine(ownIndex, pieces, idx =>
                committed != null && idx < committed.Count && committed[idx] != null
                    ? committed[idx].StartUT
                    : double.MaxValue);
        }

        /// <summary>The Timeline W button as the row draws it: the line pick, the
        /// descriptor built from the displayed piece, and that piece's body reading.</summary>
        internal readonly struct TimelineWatchButtonState
        {
            internal TimelineWatchButtonState(TimelineWatchLinePick pick,
                TimelineWatchButtonDescriptor descriptor, bool bodyReadingCurrent)
            {
                Pick = pick;
                Descriptor = descriptor;
                BodyReadingCurrent = bodyReadingCurrent;
            }

            internal TimelineWatchLinePick Pick { get; }
            internal TimelineWatchButtonDescriptor Descriptor { get; }
            internal bool BodyReadingCurrent { get; }
        }

        /// <summary>
        /// Reads the Timeline row's W button over its flight line from the live ghost
        /// probes. Shared by the row draw and the seam's <c>FarWatch op=start via=timeline</c>.
        /// </summary>
        internal static TimelineWatchButtonState ResolveWatchButtonState(
            ParsekFlight flight, Recording rec, IReadOnlyList<int> lineIndices)
        {
            TimelineWatchLinePick pick = PickTimelineWatchTarget(
                lineIndices, flight.WatchedRecordingIndex,
                flight.HasActiveGhost, flight.IsGhostOnWatchableBody, flight.IsGhostWatchableAtRange);
            bool bodyReadingCurrent = pick.DisplayIndex < 0
                || flight.IsGhostBodyReadingCurrent(pick.DisplayIndex);
            TimelineWatchButtonDescriptor descriptor = BuildWatchButtonDescriptor(
                pick.IsWatchingLine, pick.DisplayHasGhost, pick.DisplaySameBody, pick.DisplayInRange,
                rec != null && rec.IsDebris, bodyReadingCurrent, pick.FarRefusal);
            return new TimelineWatchButtonState(pick, descriptor, bodyReadingCurrent);
        }

        /// <summary>The line pick's part of the transition log line, naming the piece it
        /// resolved to.</summary>
        internal static string DescribeWatchLinePick(TimelineWatchLinePick pick, IReadOnlyList<int> lineIndices,
            IReadOnlyList<Recording> committed)
        {
            var sb = new System.Text.StringBuilder();
            sb.Append("watchLine=[");
            int count = lineIndices != null ? lineIndices.Count : 0;
            for (int p = 0; p < count; p++)
            {
                if (p > 0) sb.Append(',');
                sb.Append('#').Append(lineIndices[p].ToString(System.Globalization.CultureInfo.InvariantCulture));
            }
            sb.Append("] resolved=");
            if (pick.TargetIndex < 0)
            {
                sb.Append("<none>");
            }
            else
            {
                Recording target = committed != null && pick.TargetIndex < committed.Count
                    ? committed[pick.TargetIndex] : null;
                sb.Append('#').Append(pick.TargetIndex.ToString(System.Globalization.CultureInfo.InvariantCulture))
                    .Append(" id=").Append(target?.RecordingId ?? "<missing>")
                    .Append(" piece=").Append(pick.TargetPiece.ToString(System.Globalization.CultureInfo.InvariantCulture))
                    .Append('/').Append(pick.LineCount.ToString(System.Globalization.CultureInfo.InvariantCulture))
                    .Append(" role=").Append(string.IsNullOrEmpty(target?.SegmentRole) ? "<none>" : target.SegmentRole);
            }
            sb.Append(" watchingLine=").Append(pick.IsWatchingLine ? "True" : "False");
            return sb.ToString();
        }

        /// <summary>
        /// Records the row's resolved watch target; true when it changed (or is new), so the
        /// transition line also names a target that moved to the next piece while the button
        /// stayed enabled.
        /// </summary>
        internal static bool UpdateWatchTargetTransitionCache(
            Dictionary<string, int> lastWatchTargetByRecId, string watchKey, int targetIndex)
        {
            if (lastWatchTargetByRecId == null || string.IsNullOrEmpty(watchKey))
                return false;
            int previous;
            if (lastWatchTargetByRecId.TryGetValue(watchKey, out previous) && previous == targetIndex)
                return false;
            lastWatchTargetByRecId[watchKey] = targetIndex;
            return true;
        }

        /// <summary>Drops resolved-target entries whose row recording left the committed list.</summary>
        internal static void PruneStaleWatchTargets(
            Dictionary<string, int> lastWatchTargetByRecId, IReadOnlyDictionary<string, int> committedIndexLookup)
        {
            if (lastWatchTargetByRecId == null || lastWatchTargetByRecId.Count == 0)
                return;
            var stale = new List<string>();
            foreach (var kv in lastWatchTargetByRecId)
            {
                if (committedIndexLookup == null || !committedIndexLookup.ContainsKey(kv.Key))
                    stale.Add(kv.Key);
            }
            for (int i = 0; i < stale.Count; i++)
                lastWatchTargetByRecId.Remove(stale[i]);
        }

        private List<int> GetWatchLine(Recording rec, int recIndex)
        {
            if (watchLineById == null)
                watchLineById = new Dictionary<string, List<int>>(StringComparer.Ordinal);
            List<int> line;
            if (rec.RecordingId != null && watchLineById.TryGetValue(rec.RecordingId, out line))
                return line;
            // [ERS-exempt] the line's pieces are raw committed indices, the ghost engine's key
            // (same rationale as committedIndexById).
            line = BuildWatchLineIndices(rec, recIndex, committedIndexById, RecordingStore.CommittedRecordings);
            if (rec.RecordingId != null)
                watchLineById[rec.RecordingId] = line;
            return line;
        }

        private void DrawWatchButton(Recording rec, int recIndex, ParsekFlight flight)
        {
            List<int> line = GetWatchLine(rec, recIndex);
            TimelineWatchButtonState state = ResolveWatchButtonState(flight, rec, line);
            TimelineWatchLinePick pick = state.Pick;
            TimelineWatchButtonDescriptor watchButton = state.Descriptor;

            bool canWatchChanged = RecordingsTableUI.UpdateWatchButtonTransitionCache(
                lastCanWatchByRecId, rec.RecordingId, watchButton.CanWatch);
            bool targetChanged = UpdateWatchTargetTransitionCache(
                lastWatchTargetByRecId, rec.RecordingId, pick.TargetIndex);
            if (canWatchChanged || targetChanged)
            {
                string reason = RecordingsTableUI.GetWatchButtonReason(
                    watchButton.CanWatch, pick.DisplayHasGhost, pick.DisplaySameBody, pick.DisplayInRange,
                    rec.IsDebris, state.BodyReadingCurrent);
                string eligibility = pick.DisplayIndex >= 0
                    ? flight.DescribeWatchEligibilityForLogs(pick.DisplayIndex)
                    : "watchEval(rec=<missing-index>)";
                ParsekLog.Info("UI",
                    $"Timeline watch button \"{rec.VesselName}\" id={rec.RecordingId} {reason} " +
                    $"(hasGhost={pick.DisplayHasGhost} sameBody={pick.DisplaySameBody} " +
                    $"bodyReadingCurrent={state.BodyReadingCurrent} " +
                    $"inRange={pick.DisplayInRange} debris={rec.IsDebris}) " +
                    $"row=#{recIndex} {DescribeWatchLinePick(pick, line, RecordingStore.CommittedRecordings)} " +
                    $"{eligibility} {flight.DescribeWatchFocusForLogs()}");
            }

            GUI.enabled = watchButton.Enabled;
            bool watchClicked = GUILayout.Button(
                new GUIContent(watchButton.Label, watchButton.Tooltip),
                GUILayout.Width(GetRowActionButtonWidth(TimelineRowActionButtonKind.Watch)));
            DisabledHoverEcho.CarryLastControl(watchButton.Enabled, watchButton.Tooltip);
            if (watchClicked)
            {
                string beforeFocus = flight.DescribeWatchFocusForLogs();
                string beforeEligibility = flight.DescribeWatchEligibilityForLogs(
                    pick.TargetIndex >= 0 ? pick.TargetIndex : recIndex);
                ApplyWatchButtonAction(
                    watchButton.Action,
                    pick.TargetIndex,
                    () => flight.ExitWatchMode(endReason: WatchEndWarp.ReasonPlayerStop),
                    index => flight.EnterWatchMode(index));
                ParsekLog.Info("UI",
                    $"Timeline W button clicked: {(pick.IsWatchingLine ? "exit" : "enter")} watch on " +
                    $"\"{rec.VesselName}\" id={rec.RecordingId} target=#{pick.TargetIndex} " +
                    $"piece={pick.TargetPiece}/{pick.LineCount} before={beforeEligibility} " +
                    $"beforeFocus={beforeFocus} afterFocus={flight.DescribeWatchFocusForLogs()}");
            }
            GUI.enabled = true;
        }

        internal static Dictionary<string, int> BuildRecordingIndexLookup(IReadOnlyList<Recording> recordings)
        {
            var result = new Dictionary<string, int>(recordings != null ? recordings.Count : 0);
            if (recordings == null)
                return result;

            for (int i = 0; i < recordings.Count; i++)
            {
                var recording = recordings[i];
                if (recording != null && !string.IsNullOrEmpty(recording.RecordingId))
                    result[recording.RecordingId] = i;
            }

            return result;
        }

        private bool CanFastForwardAtCurrentUT(Recording rec, double currentUT)
        {
            string unusedReason;
            return CanFastForwardAtCurrentUT(rec, currentUT, out unusedReason);
        }

        private bool CanFastForwardNow(Recording rec, out string reason)
        {
            double currentUT = 0;
            try { currentUT = Planetarium.GetUniversalTime(); } catch { }
            return CanFastForwardAtCurrentUT(rec, currentUT, out reason);
        }

        private bool CanFastForwardAtCurrentUT(Recording rec, double currentUT, out string reason)
        {
            bool isRecording = parentUI.InFlightMode && parentUI.Flight != null && parentUI.Flight.IsRecording;
            return RewindLauncher.CanFastForwardAtUT(rec, currentUT, out reason, isRecording: isRecording);
        }

        private bool CanRewindWithResolvedSaveState(Recording rec)
        {
            string unusedReason;
            return CanRewindWithResolvedSaveState(rec, out unusedReason);
        }

        private bool CanRewindWithResolvedSaveState(Recording rec, out string reason)
        {
            bool isRecording = parentUI.InFlightMode && parentUI.Flight != null && parentUI.Flight.IsRecording;
            string resolvedSave = RecordingStore.GetRewindSaveFileName(rec);
            bool saveExists = DoesRewindSaveExist(rec, resolvedSave);
            // A launch save dated before the latest reinstall is refused (owner ruling 7).
            bool beforeReinstall = !string.IsNullOrEmpty(resolvedSave)
                && RewindLauncher.IsLaunchRewindBeforeReinstall(rec);
            return RewindLauncher.CanRewindWithResolvedSaveState(
                resolvedSave, saveExists, out reason, isRecording: isRecording,
                beforeReinstall: beforeReinstall);
        }

        private bool DoesRewindSaveExist(Recording rec, string resolvedSave)
        {
            if (string.IsNullOrEmpty(resolvedSave))
                return false;

            string recordingId = rec?.RecordingId;
            if (string.IsNullOrEmpty(recordingId))
                return DoesRewindSaveExistUncached(resolvedSave);

            if (rewindSaveExistsByRecordingId == null)
                rewindSaveExistsByRecordingId = new Dictionary<string, bool>(StringComparer.Ordinal);

            bool saveExists;
            if (rewindSaveExistsByRecordingId.TryGetValue(recordingId, out saveExists))
                return saveExists;

            saveExists = DoesRewindSaveExistUncached(resolvedSave);
            rewindSaveExistsByRecordingId[recordingId] = saveExists;
            return saveExists;
        }

        /// <summary>The launch save exists, compressed or plain (the resolver's order).</summary>
        internal static bool DoesRewindSaveExistUncached(string resolvedSave)
        {
            return RecordingPaths.ResolveRewindSavePath(resolvedSave) != null;
        }

        private GUIStyle GetStyleForColor(Color color)
        {
            if (color.g > 0.9f && color.r < 0.6f) return timelineGreenStyle;
            if (color.r > 0.9f && color.g < 0.6f) return timelineRedStyle;
            return timelineWhiteStyle;
        }

        private Recording FindRecordingById(string recordingId)
        {
            if (recordingById == null || string.IsNullOrEmpty(recordingId))
                return null;
            Recording rec;
            recordingById.TryGetValue(recordingId, out rec);
            return rec;
        }

        // Resolves a recording id to its position in RecordingStore.CommittedRecordings
        // via the cached lookup. This index is the one ghost-engine APIs expect
        // (WatchModeController.* / GhostPlaybackEngine.ghostStates) because they
        // are keyed on the raw committed list. ERS indices diverge from committed
        // indices after a Re-Fly creates supersedes — never substitute one for the
        // other. Static so the helper can be unit-tested without exposing the
        // private cache field.
        internal static int FindCommittedRecordingIndexById(
            IReadOnlyDictionary<string, int> lookup, string recordingId)
        {
            if (lookup == null || string.IsNullOrEmpty(recordingId))
                return -1;
            int index;
            return lookup.TryGetValue(recordingId, out index) ? index : -1;
        }
    }
}
