using System;
using System.Collections.Generic;
using System.Globalization;
using UnityEngine;

namespace Parsek
{
    /// <summary>
    /// The log-table window, in two instances owned by <see cref="ParsekUI"/>, each with
    /// its own window id, rect, input lock and open state, so both can be open at once:
    /// <list type="bullet">
    ///   <item>The Mission Log ("Parsek - Log: &lt;mission&gt;"): a flat, chronological
    ///   step list of one mission (launch, staging, dock / undock, terminal), opened from a
    ///   mission's "Log" button on the Missions tab. Its first row carries the date, later
    ///   rows the elapsed "T+" from it. Rows from the pure
    ///   <see cref="MissionStructureListBuilder"/>.</item>
    ///   <item>The Route History ("Parsek - Route History: &lt;route&gt;"): one supply
    ///   route's runs and state changes from its route events, opened from the route's
    ///   "Log" button in the Logistics window. Every row carries its own date. Rows from the
    ///   pure <see cref="RouteHistoryBuilder"/> over the route event log.</item>
    /// </list>
    /// Both draw the same table (Time | Event | Location | Vessel), hover strip and Close;
    /// reopening an instance retargets it. Read-only.
    /// </summary>
    internal class StructureListWindowUI : IStructureLogWindow
    {
        /// <summary>Internal rather than private because the gallery snapshot below
        /// carries one, and an internal struct cannot have a private-typed field.</summary>
        internal enum TargetMode { None, Mission, Route }

        private readonly ParsekUI parentUI;

        private bool isOpen;
        /// <summary>
        /// The live window rect, readable and writable from outside the draw pass.
        /// <para>Two consumers: an in-game test that needs the measured rect, and the
        /// automation-only <c>UiAction op=rect</c> seam op, which places and enlarges a
        /// window so one capture shows more rows than the default size fits. Writing it is
        /// safe before the first draw as well as after: the chrome only seeds its default
        /// when <c>width &lt; 1</c>, so a commanded rect suppresses the seed rather than
        /// being overwritten by it.</para>
        /// </summary>
        internal Rect WindowRectForTesting
        {
            get { return chrome.WindowRect; }
            set { chrome.WindowRect = value; }
        }

        // The window frame: placement, resize, scaled window call, position log, input lock,
        // hover strip, Close, resize handle and drag (UI/TableWindowChrome.cs).
        private readonly TableWindowChrome chrome;
        // The body drawer handed to the chrome each draw, built once.
        private readonly Action drawBodyAction;
        private Vector2 scrollPos;

        private const string InputLockId = "Parsek_StructureListWindow";

        /// <summary>The Route History instance's window-id key (see <see cref="WindowIdKey"/>).</summary>
        internal const string RouteHistoryWindowIdKey = "ParsekRouteHistory";
        private const string RouteHistoryInputLockId = "Parsek_RouteHistoryWindow";

        /// <summary>The Route History instance's fixed title part.</summary>
        internal const string RouteHistoryTitlePrefix = "Parsek - Route History";

        // This instance's identity: which of the two windows it is.
        private readonly bool isRouteHistory;
        private readonly string instanceWindowIdKey;
        private readonly string instanceInputLockId;
        private readonly string instanceTitlePrefix;
        private readonly string logName;

        /// <summary>This instance's window-id key (the seam scopes a captured GUI tree by
        /// it).</summary>
        internal string InstanceWindowIdKey => instanceWindowIdKey;

        /// <summary>True for the Route History instance.</summary>
        internal bool IsRouteHistory => isRouteHistory;

        // Current target + cached built step list (rebuilt when the target changes). `title`
        // is the TARGET's name (the mission); the window title is built from it by
        // BuildWindowTitle.
        private TargetMode mode = TargetMode.None;
        private string targetId;
        // The viewed Mission (a mission Log follows ITS include set, so two missions over one
        // tree read two Logs). Null for a gallery mock or a tree with no Mission.
        private string missionId;
        // The mission-Log change signature the current `steps` were built against
        // (ComputeChangeSignature); re-read on Layout events only, never rebuilt per frame.
        private int changeSignature;
        private string title = "";
        private List<StructureStep> steps = new List<StructureStep>();
        // Time cells, derived once whenever `steps` is (re)assigned, never per frame: the
        // first row's date, then each later row's elapsed time from it.
        private string[] timeCells = new string[0];
        // The expander lines' Time cells (null for a row with none) and every row's hover
        // text (the Mission Log leads it with the game date), derived with timeCells.
        private string[][] subTimeCells = new string[0][];
        private string[] hoverTexts = new string[0];
        // Rows whose expander the player opened (every expander starts closed), by
        // ExpanderKey, so an open expander survives a rebuild of the same Log.
        private readonly HashSet<string> expandedRows = new HashSet<string>(StringComparer.Ordinal);
        private GUIStyle caretStyle;
        private GUIStyle caretStyleSource;
        /// <summary>The width of an expander's caret, and the indent of its lines.</summary>
        internal const float CaretSlotWidth = MissionProfileWindowUI.CaretSlotWidth;

        // Bottom hover-help strip: the Event cell carries the FULL piece list as its
        // tooltip when the cell had to shorten it. Single-line (see TooltipEchoBox). The
        // chrome draws it; it is constructed here so the strip height stays in this file.
        private readonly TooltipEchoBox tooltipEcho =
            new TooltipEchoBox(TooltipEchoBox.DefaultSpacing, TooltipEchoBox.SingleLine);

        // Row-cell label: the shared table cell style (the boxed column header's own
        // horizontal padding, so body text starts at the header text's x) with the
        // vertical padding dropped, which keeps this log's compact row pitch. Built
        // lazily in OnGUI from the shared style, rebuilt when that style is rebuilt.
        private GUIStyle bodyCellLabel;
        private GUIStyle bodyCellLabelSource;
        // The empty table's one body row: the row-cell label in the house muted grey.
        private GUIStyle emptyBodyCellLabel;

        // Column widths (match the recordings / spawn window conventions).
        /// <summary>
        /// The key this window's IMGUI window id is hashed from. Named once and used at
        /// BOTH the <c>ClickThruBlocker.GUILayoutWindow</c> call below and
        /// <c>UiWindowHandle.GetWindowId</c> (wired by
        /// <c>ParsekTestCommandAddon.ResolveWindowHandle</c>), which the <c>UiAction op=find</c>
        /// seam uses to scope a captured GUI tree to THIS window's subtree. Two copies of
        /// the literal would let the seam search the wrong window's children and answer a
        /// plausible rect for a control in another window.
        /// </summary>
        internal const string WindowIdKey = "ParsekStructureList";

        private const float ColW_Time = 130f;    // first row: date; later rows: "T+2y 371d 1:51:18"
        private const float ColW_Event = 0f;     // expand
        private const float ColW_Location = 185f; // "Kerbin, Launch Pad" / "Kerbin orbit"
        private const float ColW_Vessel = 160f;

        /// <summary>First-open width. The Event column gets what the three fixed columns
        /// leave, which holds <see cref="MissionStructureListBuilder.EventCellCharBudget"/>
        /// characters unshortened.</summary>
        internal const float DefaultWindowWidth = 900f;
        private const float DefaultWindowHeight = 320f;

        /// <summary>The empty-state line of a mission Log.</summary>
        internal const string EmptyMissionText = "This mission has no recorded flight.";
        /// <summary>The empty-state line before any target was given (the bare seam open).</summary>
        internal const string EmptyNoTargetText = LogTableWindowFrame.EmptyNoTargetText;

        /// <summary>The empty-state line for a target mode. Pure.</summary>
        internal static string EmptyText(TargetMode targetMode)
        {
            if (targetMode == TargetMode.Mission) return EmptyMissionText;
            if (targetMode == TargetMode.Route) return RouteHistoryBuilder.EmptyText;
            return EmptyNoTargetText;
        }

        internal const float MinWindowWidth = 420f;
        internal const float MinWindowHeight = 160f;

        /// <summary>The window title's fixed part: this window is the Log both the Missions
        /// "Log" button and the Logistics route "Log" button open. (Its seam token stays
        /// <c>structure</c>, the name of the class it draws from.)</summary>
        internal const string WindowTitlePrefix = "Parsek - Log";

        /// <summary>
        /// The window title for a target name: <c>"Parsek - Log: Kerbal X"</c> for a mission,
        /// the bare <c>"Parsek - Log"</c> when there is no name. Pure.
        /// </summary>
        internal static string BuildWindowTitle(string targetName)
        {
            return BuildWindowTitle(WindowTitlePrefix, targetName);
        }

        /// <summary>A window title from a fixed part and a target name. Pure.</summary>
        internal static string BuildWindowTitle(string prefix, string targetName)
        {
            return LogTableWindowFrame.BuildWindowTitle(prefix, targetName);
        }

        /// <summary>The title the window draws right now, for tests and the census.</summary>
        internal string WindowTitleForTesting => BuildWindowTitle(instanceTitlePrefix, title);

        public bool IsOpen
        {
            get { return isOpen; }
            set { isOpen = value; }
        }

        internal StructureListWindowUI(ParsekUI parentUI, bool routeHistory = false)
        {
            this.parentUI = parentUI;
            isRouteHistory = routeHistory;
            instanceWindowIdKey = routeHistory ? RouteHistoryWindowIdKey : WindowIdKey;
            instanceInputLockId = routeHistory ? RouteHistoryInputLockId : InputLockId;
            instanceTitlePrefix = routeHistory ? RouteHistoryTitlePrefix : WindowTitlePrefix;
            logName = routeHistory ? "Route History window" : "Structure window";
            drawBodyAction = DrawWindowBody;
            chrome = new TableWindowChrome(
                parentUI,
                instanceWindowIdKey,
                instanceInputLockId,
                routeHistory ? "RouteHistory" : "StructureList",
                logName,
                MinWindowWidth,
                MinWindowHeight,
                mainWindowRect => DefaultWindowRect(mainWindowRect, routeHistory),
                tooltipEcho,
                Close);
        }

        /// <summary>
        /// Opens the Route History on one supply route: its runs and state changes from the
        /// route's events. While open it rebuilds when the route event log or the
        /// route's name moves (<see cref="RefreshIfChanged"/>).
        /// </summary>
        public void OpenForRoute(string routeId, string displayTitle)
        {
            mode = TargetMode.Route;
            targetId = routeId;
            missionId = null;
            title = displayTitle ?? "";
            expandedRows.Clear();
            Rebuild();
            isOpen = true;
            ParsekLog.Info("UI",
                $"{logName} opened: mode=Route route={routeId ?? "<null>"} steps={steps.Count} " +
                $"title='{BuildWindowTitle(instanceTitlePrefix, title)}'");
        }

        /// <summary>
        /// How many rows the last <c>OpenFor*</c> rebuilt. The difference between the empty
        /// chrome the first census photographed and a populated Log: <c>op=target</c>
        /// reports it so a lane can tell "opened on a target that resolved to nothing" from
        /// "opened on a target with 14 steps" without reading the PNG.
        /// </summary>
        internal int StepCountForTesting => steps != null ? steps.Count : 0;

        /// <summary>Which target mode the window is in, for the same report. Empty when it
        /// has never been opened on a target.</summary>
        internal string TargetModeForTesting => mode.ToString();

        /// <summary>
        /// Opens the Log on one Mission: its tree's events, minus the rows of intervals the
        /// mission excludes. <paramref name="missionIdOrNull"/> null opens the whole tree (a
        /// tree with no Mission). While open, the Log rebuilds when the mission's include set,
        /// its name or the committed recordings move (<see cref="RefreshIfChanged"/>).
        /// </summary>
        public void OpenForMission(string treeId, string missionIdOrNull, string displayTitle)
        {
            mode = TargetMode.Mission;
            targetId = treeId;
            missionId = missionIdOrNull;
            title = displayTitle ?? "";
            expandedRows.Clear();
            Rebuild();
            isOpen = true;
            ParsekLog.Info("UI",
                $"Structure window opened: mode=Mission tree={treeId ?? "<null>"} " +
                $"mission={missionId ?? "<none>"} steps={steps.Count} " +
                $"title='{BuildWindowTitle(title)}'");
        }

        // ------------------------- the window layout memory -------------------------

        /// <summary>What this window shows, for the layout a hide remembers.</summary>
        internal WindowLayoutTarget CaptureLayoutTarget()
        {
            return new WindowLayoutTarget
            {
                Kind = mode == TargetMode.None ? null : mode.ToString(),
                TargetId = targetId,
                MissionId = missionId,
                Title = title,
            };
        }

        /// <summary>
        /// Opens the window again on a remembered target (a show after a hide): raised as it is
        /// when it still shows that target, opened on it again when it does not (a new
        /// scene's window), left closed when the mission or route is gone. Null when it
        /// opened, else the reason.
        /// </summary>
        internal string ReopenFromLayout(WindowLayoutTarget remembered)
        {
            bool exists = false;
            if (remembered.Kind == TargetMode.Route.ToString())
                exists = !string.IsNullOrEmpty(remembered.TargetId)
                    && Logistics.RouteStore.TryGetRoute(remembered.TargetId, out Logistics.Route live) && live != null;
            else if (remembered.Kind == TargetMode.Mission.ToString())
                exists = FindTree(remembered.TargetId) != null;
            return ParsekWindowLayout.ApplyReopen(remembered, CaptureLayoutTarget(), exists,
                () => isOpen = true,
                () =>
                {
                    if (remembered.Kind == TargetMode.Route.ToString())
                        OpenForRoute(remembered.TargetId, remembered.Title);
                    else
                        OpenForMission(remembered.TargetId, remembered.MissionId, remembered.Title);
                });
        }

        // ------------------------- the GUI state gallery seam -------------------------
        //
        // A mocked step list carries no target (targetId null), and the only invalidation
        // this window has - the mission-Log change signature, RefreshIfChanged - skips a
        // window with no target, so a mocked step list survives indefinitely and needs no
        // cache suppression. What it does need is a way IN that does not resolve
        // a target out of the store, which is what these three give the automation-only
        // `UiAction op=mock` applier. They are unreachable in a player build: nothing
        // calls them but that applier, which is inert unless PARSEK_TEST_COMMANDS=1.

        /// <summary>Everything the target state consists of, so a mock's restore is a
        /// complete inverse rather than a guess.</summary>
        internal struct GalleryTargetSnapshot
        {
            internal TargetMode Mode;
            internal string TargetId;
            internal string MissionId;
            internal int ChangeSignature;
            internal string Title;
            internal List<StructureStep> Steps;
            internal bool IsOpen;
        }

        /// <summary>Captures the current target BEFORE a mock overwrites it.</summary>
        internal GalleryTargetSnapshot CaptureGalleryTarget()
            => new GalleryTargetSnapshot
            {
                Mode = mode,
                TargetId = targetId,
                MissionId = missionId,
                ChangeSignature = changeSignature,
                Title = title,
                Steps = steps,
                IsOpen = isOpen,
            };

        /// <summary>Puts a captured target back.</summary>
        internal void RestoreGalleryTarget(GalleryTargetSnapshot snapshot)
        {
            mode = snapshot.Mode;
            targetId = snapshot.TargetId;
            missionId = snapshot.MissionId;
            changeSignature = snapshot.ChangeSignature;
            title = snapshot.Title ?? "";
            SetSteps(snapshot.Steps ?? new List<StructureStep>());
            isOpen = snapshot.IsOpen;
        }

        /// <summary>
        /// Opens the window on a supplied step list, bypassing <see cref="Rebuild"/>.
        ///
        /// <para>It sets <c>targetId</c> to null on purpose: there is no real target, and
        /// a fabricated id would be a token some later reader could try to resolve. Every
        /// other field the draw method reads - the mode (which picks the empty-list
        /// wording), the title and the steps - is supplied.</para>
        /// </summary>
        internal void OpenWithGallerySteps(string displayTitle, List<StructureStep> mockedSteps)
        {
            mode = TargetMode.Mission;
            targetId = null;
            missionId = null;
            title = displayTitle ?? "";
            SetSteps(mockedSteps ?? new List<StructureStep>());
            isOpen = true;
        }

        private void SetSteps(List<StructureStep> newSteps)
        {
            steps = newSteps ?? new List<StructureStep>();
            GameCalendar calendar = ParsekTimeFormat.Calendar;
            // The Mission Log dates its first row and counts "T+" from it; a route's runs
            // are days to years apart, so the Route History dates every row.
            timeCells = mode == TargetMode.Route
                ? RouteHistoryBuilder.FormatRowTimes(steps, FormatDate)
                : StructureTimeFormatter.FormatStepTimes(steps, FormatDate, calendar);
            subTimeCells = StructureTimeFormatter.FormatSubStepTimes(steps, calendar);
            hoverTexts = new string[steps.Count];
            for (int i = 0; i < steps.Count; i++)
            {
                string text = steps[i].Tooltip ?? steps[i].Label ?? "";
                // A Route History row already shows its date; it keeps its shortened-cell tooltip.
                hoverTexts[i] = mode == TargetMode.Route
                    ? steps[i].Tooltip ?? ""
                    : StructureTimeFormatter.GameTimeHover(FormatGameTime(steps[i].UT), text);
            }
        }

        /// <summary>The key a row's expander state is kept under: its recording, start, first
        /// part and label, so two groups starting together on one recording stay apart. Pure.</summary>
        internal static string ExpanderKey(StructureStep step)
            => (step.RecordingId ?? "") + "|" + step.UT.ToString("R", CultureInfo.InvariantCulture)
               + "|" + step.SortPid.ToString(CultureInfo.InvariantCulture) + "|" + (step.Label ?? "");

        /// <summary>Opens or closes one row's expander, as its caret click does. Returns the new
        /// open state.</summary>
        internal bool ToggleExpanded(int stepIndex)
        {
            if (stepIndex < 0 || stepIndex >= steps.Count) return false;
            string key = ExpanderKey(steps[stepIndex]);
            bool nowOpen = !expandedRows.Remove(key);
            if (nowOpen) expandedRows.Add(key);
            ParsekLog.Verbose("UI",
                $"{logName} expander: target={targetId ?? "<null>"} row={stepIndex} " +
                $"lines={(steps[stepIndex].SubSteps != null ? steps[stepIndex].SubSteps.Count : 0)} open={nowOpen}");
            return nowOpen;
        }

        /// <summary>The hover texts the window draws right now, for tests and the census.</summary>
        internal string[] HoverTextsForTesting => hoverTexts;

        /// <summary>The Time cells the window draws right now, for tests and the census.</summary>
        internal string[] TimeCellsForTesting => timeCells;

        // Resolves the target's data and (re)builds the step list. Kept off the per-frame
        // path: called on open (reopening retargets and rebuilds) and by RefreshIfChanged
        // when the mission-Log change signature moved.
        private void Rebuild()
        {
            var built = new List<StructureStep>();
            if (mode == TargetMode.Route)
            {
                changeSignature = LogisticsWindowUI.RouteHistorySignature(targetId, out _);
                built = LogisticsWindowUI.BuildRouteHistorySteps(targetId);
            }
            else if (mode == TargetMode.Mission)
            {
                Mission mission = FindMission(missionId);
                changeSignature = ComputeChangeSignature(
                    LogInputsVersion(), mission != null, mission?.Name,
                    mission?.ExcludedIntervalKeys, DisplayNames.Version, ParsekTimeFormat.Calendar);
                RecordingTree tree = FindTree(targetId);
                if (tree != null)
                {
                    MissionStructure structure = MissionStructureBuilder.Build(tree, KerbalsModule.WhoSatInSeatOf);
                    string treeId = tree.Id;
                    // The names the Missions vessel rows use (numbered same-named vessels,
                    // another mission's vessel as its partner phrase), one helper for both;
                    // its partner legs let a Dock / Undock row name this mission's own ship.
                    var partnerLegIds = new HashSet<string>(StringComparer.Ordinal);
                    Dictionary<string, string> vesselNames = MissionVesselNaming.Build(
                        tree, structure,
                        MissionVesselNaming.LaunchIndex.Build(RecordingStore.CommittedTrees),
                        otherTreeId => MissionsWindowUI.ResolvePartnerMissionName(otherTreeId, null),
                        out MissionVesselNaming.Tally naming, null, partnerLegIds);
                    MissionCountingFlight counting = MissionCountingFlight.Of(
                        tree, structure, EffectiveState.CurrentSupersedesOrEmpty());
                    built = MissionStructureListBuilder.Build(
                        tree, structure, ResolvePartTitle,
                        (bp, viewerId) => ResolveMergePartner(treeId, bp, viewerId),
                        mission?.ExcludedIntervalKeys, vesselNames, partnerLegIds,
                        BuildLogDetail(), counting);
                    ParsekLog.Verbose("UI",
                        $"Structure window vessel names: tree={treeId} legs={naming.Legs} " +
                        $"partners={naming.Partners} numbered={naming.Numbered} " +
                        $"continuations={naming.Continuations} replaced={counting.ReplacedIds.Count} " +
                        $"reflights={counting.Reflights.Count}");
                }
            }
            SetSteps(built);
        }

        /// <summary>
        /// Rebuilds a mission Log whose inputs moved: the committed recordings
        /// (<see cref="RecordingStore.StateVersion"/>), the mission's name (the title follows a
        /// rename) or its include set (an include toggle on the Missions tab). Called on Layout
        /// events only, so the Layout and Repaint passes of one frame draw the same rows. Inert
        /// for a gallery mock (no target).
        /// </summary>
        private void RefreshIfChanged()
        {
            if (mode == TargetMode.Route && !string.IsNullOrEmpty(targetId))
            {
                bool routeFound = Logistics.RouteStore.TryGetRoute(targetId, out Logistics.Route live) && live != null;
                if (ShouldCloseForDeletedRoute(mode, targetId, routeFound))
                {
                    ParsekLog.Info("UI",
                        $"{logName} closed: route={targetId} no longer exists (deleted) " +
                        $"title='{BuildWindowTitle(instanceTitlePrefix, title)}'");
                    Close();
                    return;
                }
                int routeSignature = LogisticsWindowUI.RouteHistorySignature(targetId, out string routeName);
                if (routeSignature == changeSignature)
                    return;
                int stepsBefore = steps.Count;
                if (!string.IsNullOrEmpty(routeName))
                    title = routeName;
                Rebuild();
                ParsekLog.Info("UI",
                    $"{logName} rebuilt on change: route={targetId} steps={stepsBefore}->{steps.Count} " +
                    $"title='{BuildWindowTitle(instanceTitlePrefix, title)}'");
                return;
            }
            if (mode != TargetMode.Mission || string.IsNullOrEmpty(targetId))
                return;
            Mission mission = FindMission(missionId);
            int signature = ComputeChangeSignature(
                LogInputsVersion(), mission != null, mission?.Name,
                mission?.ExcludedIntervalKeys, DisplayNames.Version, ParsekTimeFormat.Calendar);
            if (signature == changeSignature)
                return;
            int before = steps.Count;
            if (mission != null && !string.IsNullOrEmpty(mission.Name))
                title = mission.Name;
            Rebuild();
            ParsekLog.Info("UI",
                $"Structure window rebuilt on change: tree={targetId} mission={missionId ?? "<none>"} " +
                $"found={(mission != null ? "yes" : "no")} " +
                $"excludedKeys={(mission != null ? mission.ExcludedIntervalKeys.Count : 0)} " +
                $"steps={before}->{steps.Count} title='{BuildWindowTitle(title)}'");
        }

        /// <summary>
        /// A Route History whose route is gone (deleted, or removed by a rewind past its
        /// creation) closes rather than titling a route that no longer exists. Pure.
        /// </summary>
        internal static bool ShouldCloseForDeletedRoute(TargetMode targetMode, string routeId, bool routeFound)
        {
            return targetMode == TargetMode.Route && !string.IsNullOrEmpty(routeId) && !routeFound;
        }

        /// <summary>How far the Route History's first-open position sits from the Mission
        /// Log's, down and right, so the two windows never open exactly stacked.</summary>
        internal const float RouteHistoryCascadeOffset = 40f;

        /// <summary>
        /// First-open rect: right of the main window, top-aligned with it; the Route History
        /// instance is offset by <see cref="RouteHistoryCascadeOffset"/> on both axes. Pure.
        /// </summary>
        internal static Rect DefaultWindowRect(Rect mainWindowRect, bool routeHistory)
        {
            return LogTableWindowFrame.DefaultRect(mainWindowRect,
                routeHistory ? RouteHistoryCascadeOffset : 0f, DefaultWindowWidth, DefaultWindowHeight);
        }

        /// <summary>
        /// The mission-Log change signature: the committed-recordings version, whether the
        /// mission still resolves, its name, its excluded interval keys as an
        /// order-independent set hash, <see cref="DisplayNames.Version"/> (a vessel rename
        /// moves no StateVersion) and the calendar's day length. Pure; an in-memory compare value, never persisted.
        /// </summary>
        internal static int ComputeChangeSignature(
            int stateVersion, bool missionFound, string missionName,
            ICollection<string> excludedIntervalKeys, int displayNamesVersion = 0, GameCalendar calendar = default(GameCalendar))
        {
            return LogTableWindowFrame.ComputeChangeSignature(stateVersion, missionFound,
                missionName, excludedIntervalKeys, displayNamesVersion, calendar);
        }

        private static Mission FindMission(string id)
            => string.IsNullOrEmpty(id) ? null : MissionStore.FindById(id);

        // The committed recordings, the ledger (a science payout booked after the recordings
        // were committed, by a later recovery, moves only it) and the calendar the Time cells
        // are printed in.
        private static int LogInputsVersion()
        {
            unchecked
            {
                return ((RecordingStore.StateVersion * 397 + Ledger.StateVersion) * 397
                        + EffectiveState.CurrentSupersedeStateVersion()) * 397
                    + ParsekTimeFormat.Calendar.GetHashCode();
            }
        }

        /// <summary>The live lookups the Log's part-action and science rows read: experiment
        /// titles through the part prefabs and R&amp;D, and the effective ledger's science
        /// payouts.</summary>
        internal static StructureLogDetail BuildLogDetail()
        {
            return new StructureLogDetail
            {
                ExperimentOfPart = ResolveExperimentOfPart,
                ExperimentTitle = ResolveExperimentTitle,
                LedgerActions = EffectiveState.ComputeELS()
            };
        }

        internal static string ResolveExperimentOfPart(string partName, int moduleIndex)
        {
            if (string.IsNullOrEmpty(partName) || moduleIndex < 0) return null;
            AvailablePart info = PartLoader.getPartInfoByName(partName.Replace('_', '.'));
            Part prefab = info?.partPrefab;
            if (prefab == null || prefab.Modules == null || moduleIndex >= prefab.Modules.Count) return null;
            return (prefab.Modules[moduleIndex] as ModuleScienceExperiment)?.experimentID;
        }

        internal static string ResolveExperimentTitle(string experimentId)
        {
            if (string.IsNullOrEmpty(experimentId)) return null;
            ScienceExperiment experiment = ResearchAndDevelopment.GetExperiment(experimentId);
            return experiment != null && !string.IsNullOrEmpty(experiment.experimentTitle)
                ? experiment.experimentTitle
                : null;
        }

        // Internal part name -> the player-facing part title. Part names in recordings are
        // already the runtime dot-form; the replace keeps a cfg-form name resolving too.
        // Called once per distinct name per build (the builder caches), never per frame;
        // the Route History names a held row's stored part through it too.
        internal static string ResolvePartTitle(string partName)
        {
            if (string.IsNullOrEmpty(partName)) return null;
            AvailablePart info = PartLoader.getPartInfoByName(partName.Replace('_', '.'));
            return info != null && !string.IsNullOrEmpty(info.title) ? info.title : null;
        }

        // The other side of a Dock branch point, through the dock-event graph (ERS-scoped by
        // its host cache, which rebuilds only when the committed topology moved).
        internal static string ResolveMergePartner(string treeId, BranchPoint bp, string viewerId)
        {
            return MissionStructureListBuilder.DescribeMergePartnerFromGraph(
                DockEventGraphCache.GetOrBuild(), treeId, bp, viewerId,
                MissionsWindowUI.ResolvePartnerMissionName);
        }

        /// <summary>
        /// The Mission Profile's builder request, filled the way the Log fills its own build: the
        /// vessel names and partner legs from <see cref="MissionVesselNaming"/>, the part titles
        /// and dock partners through the resolvers above, plus the Profile's own inputs (effective
        /// ids, supersede rows, live body facts, career totals). Handed to the Profile window by
        /// <see cref="ParsekWindowSet"/>.
        /// </summary>
        internal static MissionProfileRequest BuildProfileRequest(Mission mission, RecordingTree tree)
        {
            MissionProfileRequest request = BuildProfileRequestCore(mission, tree);
            if (tree != null)
                request.Career = MissionProfileWindowUI.SumCareer(EffectiveState.ComputeELS(), request.EffectiveRecordingIds);
            return request;
        }

        /// <summary>
        /// The request the recording-to-sections lookup builds a tree's plans from
        /// (<see cref="RecordingSections.BuildForTree"/>, design-mission-profile.md 4.9): the
        /// Profile's own request for the WHOLE tree (no mission, so no include set clips the
        /// plan: the Recordings table lists every recording), without the career sums, which
        /// no section reads. Null when the tree is not committed.
        /// </summary>
        internal static MissionProfileRequest BuildSectionRequest(string treeId)
        {
            RecordingTree tree = FindTree(treeId);
            return tree == null ? null : BuildProfileRequestCore(null, tree);
        }

        private static MissionProfileRequest BuildProfileRequestCore(Mission mission, RecordingTree tree)
        {
            var request = new MissionProfileRequest
            {
                Mission = mission,
                Tree = tree,
                BodyFacts = RecordingOptimizer.ResolveBodyFacts,
                DateFormatter = MissionProfileWindowUI.FormatDate,
                GameTimeFormatter = FormatGameTime,
                Calendar = ParsekTimeFormat.Calendar,
                PartTitleResolver = ResolvePartTitle,
                CommittedTrees = RecordingStore.CommittedTrees,
                TreeMissionName = otherTreeId => MissionsWindowUI.ResolvePartnerMissionName(otherTreeId, null),
                CrewEndStateNow = KerbalsModule.CrewEndStateNow,
            };
            if (tree == null)
                return request;

            IReadOnlyList<RecordingSupersedeRelation> supersedes = EffectiveState.CurrentSupersedesOrEmpty();
            MissionStructure structure = MissionStructureBuilder.Build(tree, KerbalsModule.WhoSatInSeatOf);
            var partnerLegIds = new HashSet<string>(StringComparer.Ordinal);
            request.Structure = structure;
            request.VesselNames = MissionVesselNaming.Build(tree, structure,
                MissionVesselNaming.LaunchIndex.Build(RecordingStore.CommittedTrees),
                request.TreeMissionName, out MissionVesselNaming.Tally _, null, partnerLegIds);
            request.PartnerLegIds = partnerLegIds;
            request.SupersedeRelations = supersedes;
            request.EffectiveRecordingIds = MissionProfileWindowUI.EffectiveRecordingIdsOf(tree, supersedes);
            string id = tree.Id;
            request.MergePartnerResolver = (bp, viewerId) =>
                ResolveMergePartner(id, bp, viewerId);
            return request;
        }

        private static RecordingTree FindTree(string treeId)
        {
            if (string.IsNullOrEmpty(treeId)) return null;
            var trees = RecordingStore.CommittedTrees;
            for (int i = 0; i < trees.Count; i++)
                if (trees[i] != null && string.Equals(trees[i].Id, treeId, StringComparison.Ordinal))
                    return trees[i];
            return null;
        }

        public void DrawIfOpen(Rect mainWindowRect)
        {
            if (!isOpen)
            {
                ReleaseInputLock();
                return;
            }

            if (Event.current != null && Event.current.type == EventType.Layout)
                RefreshIfChanged();

            chrome.Draw(mainWindowRect, BuildWindowTitle(instanceTitlePrefix, title), drawBodyAction);
        }

        public void ReleaseInputLock()
        {
            chrome.ReleaseInputLock();
        }

        // The body inside the chrome; the chrome draws the hover strip, Close, the resize
        // handle and the drag area after it.
        private void DrawWindowBody()
        {
            GUIStyle sharedCell = parentUI.GetTableCellStyle();
            if (bodyCellLabel == null || !ReferenceEquals(bodyCellLabelSource, sharedCell))
            {
                bodyCellLabel = new GUIStyle(sharedCell)
                {
                    padding = new RectOffset(
                        sharedCell.padding.left, sharedCell.padding.right, 0, 0)
                };
                bodyCellLabelSource = sharedCell;
                emptyBodyCellLabel = new GUIStyle(bodyCellLabel)
                {
                    normal = { textColor = ParsekUI.MutedTextColor }
                };
            }
            if (caretStyle == null || !ReferenceEquals(caretStyleSource, bodyCellLabel))
            {
                // The Profile's caret style: the body cell's font and vertical metrics, so an
                // expandable row keeps the row pitch of every other row, and never wrapped, so
                // the glyph cannot drop to a second line under the label.
                caretStyle = TreeCaret.BuildSlotStyle(bodyCellLabel);
                caretStyleSource = bodyCellLabel;
            }

            GUILayout.Space(5);

            // Both instances draw the same shape whether or not there are steps: the
            // column headers stay up, an empty list reads its one grey sentence as the
            // body row, and Close sits at the bottom.
            DrawStepTable();
        }

        /// <summary>
        /// The step table: ONE dark body box holding the pinned column-header row and the
        /// scroll view of step rows, so the header and the rows share one container and
        /// the box frames both. The header row reserves the vertical-scrollbar gutter the
        /// scroll view below it forces on, so the fixed column edges AND the expanding
        /// Event column line up with the scrolled rows, and the body cells take the shared
        /// table cell style, so every cell's text starts at its header's text x.
        /// Contract: ParsekUI.TableRowHorizontalInsetPx / GetTableCellStyle.
        /// </summary>
        private void DrawStepTable()
        {
            GUILayout.BeginVertical(parentUI.GetTableBodyBoxStyle(), GUILayout.ExpandHeight(true));
            DrawColumnHeader();
            // The vertical scrollbar is FORCED (alwaysShowVertical: true) so the gutter the
            // header reserved above is always actually taken; with auto scrollbars a short
            // list would show none and the rows would sit 16px right of the headers. The
            // scroll view's own style carries no horizontal margin, so inside the
            // zero-padding box it starts at the box's edge as the header row does.
            scrollPos = GUILayout.BeginScrollView(scrollPos, false, true,
                GUI.skin.horizontalScrollbar, GUI.skin.verticalScrollbar,
                parentUI.GetTableScrollViewStyle(), GUILayout.ExpandHeight(true));
            if (steps.Count == 0)
                DrawEmptyBodyRow();
            else
                DrawStepRows();
            GUILayout.EndScrollView();
            GUILayout.EndVertical();
        }

        private void DrawColumnHeader()
        {
            GUILayout.BeginHorizontal(parentUI.GetTableHeaderRowStyle());
            GUILayout.Label("Time", parentUI.GetColumnHeaderStyle(), GUILayout.Width(ColW_Time));
            GUILayout.Label("Event", parentUI.GetColumnHeaderStyle(), GUILayout.ExpandWidth(true));
            GUILayout.Label("Location", parentUI.GetColumnHeaderStyle(), GUILayout.Width(ColW_Location));
            GUILayout.Label("Vessel", parentUI.GetColumnHeaderStyle(), GUILayout.Width(ColW_Vessel));
            GUILayout.EndHorizontal();
        }

        // The empty table's one body row, under the column headers: one grey sentence.
        private void DrawEmptyBodyRow()
        {
            GUILayout.BeginHorizontal(parentUI.GetTableRowStyle());
            GUILayout.Label(EmptyText(mode), emptyBodyCellLabel);
            GUILayout.EndHorizontal();
        }

        private void DrawStepRows()
        {
            GUIStyle cellStyle = bodyCellLabel;
            // While any row has an expander, every row keeps a caret slot, so all Event labels
            // start at one x (TreeCaret); a list with none keeps its labels under the header.
            bool anyExpandable = false;
            for (int i = 0; i < steps.Count && !anyExpandable; i++)
                anyExpandable = steps[i].SubSteps != null && steps[i].SubSteps.Count > 0;
            for (int i = 0; i < steps.Count; i++)
            {
                StructureStep step = steps[i];
                string hover = i < hoverTexts.Length ? hoverTexts[i] ?? "" : step.Tooltip ?? "";
                bool expandable = step.SubSteps != null && step.SubSteps.Count > 0;
                bool open = expandable && expandedRows.Contains(ExpanderKey(step));
                // Same shared row container as the header row above (one inset).
                GUILayout.BeginHorizontal(parentUI.GetTableRowStyle());
                string time = i < timeCells.Length ? timeCells[i] : "";
                GUILayout.Label(new GUIContent(time, hover), cellStyle, GUILayout.Width(ColW_Time));
                // MinWidth(0) on the cell and its label, as the Profile's Element cell: a long
                // non-wrapping label must not widen the rows past the header row.
                GUILayout.BeginHorizontal(GUILayout.MinWidth(0f), GUILayout.ExpandWidth(true));
                if (anyExpandable)
                {
                    GUIContent caret = expandable
                        ? new GUIContent(TreeCaret.Glyph(open),
                            open ? MissionProfileWindowUI.CaretExpandedTooltip : MissionProfileWindowUI.CaretCollapsedTooltip)
                        : null;
                    // The new state draws from the next frame on: this event's layout was
                    // measured with the rows as they were.
                    if (TreeCaret.DrawSlot(expandable, caret, caretStyle, CaretSlotWidth))
                        ToggleExpanded(i);
                }
                GUILayout.Label(new GUIContent(step.Label ?? "", hover), cellStyle, GUILayout.MinWidth(0f));
                GUILayout.EndHorizontal();
                GUILayout.Label(new GUIContent(step.Location ?? "", hover), cellStyle, GUILayout.Width(ColW_Location));
                GUILayout.Label(new GUIContent(step.VesselName ?? "", hover), cellStyle, GUILayout.Width(ColW_Vessel));
                GUILayout.EndHorizontal();
                if (open)
                    DrawSubStepRows(i, step, cellStyle);
            }
        }

        // An open expander's lines: each burn's start time and length, indented under the
        // row's label.
        private void DrawSubStepRows(int stepIndex, StructureStep step, GUIStyle cellStyle)
        {
            string[] cells = stepIndex < subTimeCells.Length ? subTimeCells[stepIndex] : null;
            for (int j = 0; j < step.SubSteps.Count; j++)
            {
                StructureSubStep sub = step.SubSteps[j];
                string hover = StructureTimeFormatter.GameTimeHover(FormatGameTime(sub.UT), sub.Label);
                GUILayout.BeginHorizontal(parentUI.GetTableRowStyle());
                string time = cells != null && j < cells.Length ? cells[j] : "";
                GUILayout.Label(new GUIContent(time, hover), cellStyle, GUILayout.Width(ColW_Time));
                GUILayout.BeginHorizontal(GUILayout.MinWidth(0f), GUILayout.ExpandWidth(true));
                // One level in from the row's label: a level's indent, then the caret slot.
                GUILayout.Space(CaretSlotWidth);
                TreeCaret.ReserveSlot(caretStyle, CaretSlotWidth);
                GUILayout.Label(new GUIContent(sub.Label ?? "", hover), cellStyle, GUILayout.MinWidth(0f));
                GUILayout.EndHorizontal();
                GUILayout.Label("", cellStyle, GUILayout.Width(ColW_Location));
                GUILayout.Label("", cellStyle, GUILayout.Width(ColW_Vessel));
                GUILayout.EndHorizontal();
            }
        }

        private void Close()
        {
            isOpen = false;
            ReleaseInputLock();
            ParsekLog.Verbose("UI", $"{logName} closed: mode={mode} target={targetId ?? "<null>"}");
        }

        // The first row's date: the Missions start-time cell's formatter.
        private static string FormatDate(double ut)
        {
            return KSPUtil.PrintDateCompact(ut, true);
        }

        /// <summary>A row's game date and time to the second, for the hover strip: the
        /// Timeline's formatter with seconds. Empty with no time, or headless.</summary>
        internal static string FormatGameTime(double ut)
        {
            if (double.IsNaN(ut) || double.IsInfinity(ut)) return "";
            try { return KSPUtil.PrintDateCompact(ut, true, true); }
            catch { return ""; }
        }
    }
}
