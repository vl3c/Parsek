using System.Collections.Generic;
using ClickThroughFix;
using Parsek.InGameTests;
using UnityEngine;

namespace Parsek
{
    /// <summary>
    /// Test runner window extracted from ParsekUI.
    /// Displays in-game tests by category with run/reset/cancel controls.
    /// </summary>
    internal class TestRunnerUI : ITestRunnerWindow
    {
        private readonly ParsekUI parentUI;

        private bool showTestRunnerWindow;
        private Rect testRunnerWindowRect;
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
            get { return testRunnerWindowRect; }
            set { testRunnerWindowRect = value; }
        }

        private Vector2 testRunnerScrollPos;
        private bool testRunnerWindowHasInputLock;
        // Internal so the design-7.2 close set (ParsekUI.BuildGatedWindowCloseSet) can name it.
        // This is the SETTINGS-launched runner window; the global Ctrl+Shift+T
        // `ParsekTestRunnerGlobal` window is a separate window with a separate lock and is
        // never gated (design 6.3, edge case 13).
        internal const string TestRunnerInputLockId = "Parsek_TestRunnerWindow";
        private Rect lastTestRunnerWindowRect;
        private InGameTestRunner testRunner;
        private readonly HashSet<string> expandedTestCategories = new HashSet<string>();
        private List<KeyValuePair<string, List<InGameTestInfo>>> cachedTestGroups;
        // Incremental search box. Filters the DISPLAYED category/test list only;
        // the runner's actual run sets are never touched (Run All / Run category
        // ignore the filter). The filtered view is cached and rebuilt only when
        // the query text or the source group cache changes, not every frame.
        private string testSearchQuery = string.Empty;
        private string lastFilteredQuery;
        private List<KeyValuePair<string, List<InGameTestInfo>>> cachedFilteredGroups;
        private List<KeyValuePair<string, List<InGameTestInfo>>> filteredSourceGroups;
        // Full (unfiltered) tests per category, so a category header can show the
        // whole category's pass/total count even when a test-name filter has
        // narrowed the visible rows. Memoized off cachedTestGroups.
        private Dictionary<string, List<InGameTestInfo>> fullTestsByCategory;
        private List<KeyValuePair<string, List<InGameTestInfo>>> fullTestsByCategorySource;
        private const string TestSearchFieldName = "Parsek_TestRunnerSearchField";
        private bool testRunnerWasRunning;
        private bool isResizingTestRunnerWindow;
        private GUIStyle zeroHeightLabelStyle;
        private GUIStyle wrappedErrorLabelStyle;

        // Bottom "hovered control help text" strip. See TooltipEchoBox for why it is a
        // permanently visible box of constant height.
        private readonly TooltipEchoBox tooltipEcho = new TooltipEchoBox(SpacingSmall);

        /// <summary>
        /// The key this window's IMGUI window id is hashed from. Named once and used at
        /// BOTH the <c>ClickThruBlocker.GUILayoutWindow</c> call below and
        /// <c>UiWindowHandle.GetWindowId</c> (wired by
        /// <c>ParsekTestCommandAddon.ResolveWindowHandle</c>), which the <c>UiAction op=find</c>
        /// seam uses to scope a captured GUI tree to THIS window's subtree. Two copies of
        /// the literal would let the seam search the wrong window's children and answer a
        /// plausible rect for a control in another window.
        /// </summary>
        internal const string WindowIdKey = "ParsekTestRunner";

        private const float SpacingSmall = 3f;
        private const float DefaultWindowWidth = 440f;
        private const float DefaultWindowHeight = 600f;
        internal const float MinWindowWidth = 320f;
        // Default height is also the minimum: the window opens at this height
        // and will not shrink below it (matches the Logistics window).
        internal const float MinWindowHeight = DefaultWindowHeight;
        private const float ErrorIndent = 40f;
        private const float ErrorMaxWidth = 380f;

        public bool IsOpen
        {
            get { return showTestRunnerWindow; }
            set { showTestRunnerWindow = value; }
        }

        internal TestRunnerUI(ParsekUI parentUI)
        {
            this.parentUI = parentUI;
        }

        public void DrawIfOpen(Rect mainWindowRect, MonoBehaviour host)
        {
            if (!showTestRunnerWindow)
            {
                ReleaseInputLock();
                return;
            }

            // Lazy-init the test runner
            if (testRunner == null)
            {
                testRunner = new InGameTestRunner(host);
                foreach (var t in testRunner.Tests)
                    expandedTestCategories.Add(t.Category);
                RebuildTestGroupCache();
            }

            if (testRunnerWindowRect.width < 1f)
            {
                testRunnerWindowRect = new Rect(
                    mainWindowRect.x + mainWindowRect.width + 10,
                    mainWindowRect.y,
                    DefaultWindowWidth, DefaultWindowHeight);
            }

            ParsekUI.HandleResizeDrag(ref testRunnerWindowRect, ref isResizingTestRunnerWindow,
                MinWindowWidth, MinWindowHeight, "TestRunner window");

            var opaqueWindowStyle = parentUI.GetOpaqueWindowStyle();
            if (opaqueWindowStyle == null)
                return;
            ParsekUI.ResetWindowGuiColors(out Color prevColor, out Color prevBackgroundColor, out Color prevContentColor);
            try
            {
                testRunnerWindowRect = ParsekUiScale.Window(
                    WindowIdKey.GetHashCode(),
                    testRunnerWindowRect,
                    DrawTestRunnerWindow,
                    "Parsek - Test Runner",
                    opaqueWindowStyle,
                    GUILayout.Width(testRunnerWindowRect.width),
                    GUILayout.Height(testRunnerWindowRect.height)
                );
            }
            finally
            {
                ParsekUI.RestoreWindowGuiColors(prevColor, prevBackgroundColor, prevContentColor);
            }
            parentUI.LogWindowPosition("TestRunner", ref lastTestRunnerWindowRect, testRunnerWindowRect);

            if (testRunnerWindowRect.Contains(Event.current.mousePosition))
            {
                if (!testRunnerWindowHasInputLock)
                {
                    InputLockManager.SetControlLock(ControlTypes.CAMERACONTROLS, TestRunnerInputLockId);
                    testRunnerWindowHasInputLock = true;
                }
            }
            else
            {
                ReleaseInputLock();
            }
        }

        /// <summary>
        /// Whether this window currently holds its KSP input lock (diagnostic read for the
        /// design-7.2 close handler; see ParsekUI.BuildGatedWindowCloseSet).
        /// </summary>
        public bool HasInputLock => testRunnerWindowHasInputLock;

        /// <summary>
        /// Internal (was private) so the design-7.2 mode-change close handler can release
        /// this window's lock explicitly. The Settings-launched runner has no reopen path in
        /// Basic, so it is in the close set even though it maps to no `UiSurface`.
        /// </summary>
        public void ReleaseInputLock()
        {
            if (!testRunnerWindowHasInputLock) return;
            InputLockManager.RemoveControlLock(TestRunnerInputLockId);
            testRunnerWindowHasInputLock = false;
        }

        /// <summary>
        /// The runner this window owns, or null before its first draw (created lazily in
        /// <see cref="DrawIfOpen"/>). Two automation-only readers: the addon's safe-point
        /// gate ORs its batch state into <c>IsBatchRunning</c> (a command must never run
        /// mid-batch, whoever started the batch), and <c>UiAction op=run
        /// window=testrunner</c> runs a category through it - the only way a capture shows
        /// THIS window's results table populated, since the addon's <c>RunTests</c> runner
        /// is a separate instance holding its own <c>InGameTestInfo</c> objects.
        /// </summary>
        internal InGameTestRunner RunnerForTesting => testRunner;

        /// <summary>
        /// Every category key this window's fold set can carry, in the window's own drawn
        /// order (the UNFILTERED cache, so a live search query cannot narrow what
        /// <c>key=all</c> reaches), for <c>UiAction op=expand window=testrunner
        /// key=category:&lt;name&gt;</c>. Empty before the first draw, when the runner and
        /// therefore the discovery do not exist yet.
        /// </summary>
        internal List<string> EnumerateCategoryExpandKeysForTesting()
        {
            var keys = new List<string>();
            if (cachedTestGroups == null) return keys;
            foreach (var group in cachedTestGroups) keys.Add(group.Key);
            return keys;
        }

        /// <summary>
        /// Expands or collapses one category fold, the category header button's own body.
        /// Returns whether the set CHANGED (the op's <c>changed=</c>).
        /// </summary>
        internal bool SetCategoryExpandedForTesting(string category, bool expanded)
        {
            if (string.IsNullOrEmpty(category)) return false;
            return expanded
                ? expandedTestCategories.Add(category)
                : expandedTestCategories.Remove(category);
        }

        /// <summary>How many category folds are open (the op's <c>expanded=</c>).</summary>
        internal int ExpandedCategoryCountForTesting => expandedTestCategories.Count;

        public bool IsMouseOverOpenWindow(Vector2 mousePosition)
        {
            return ParsekUI.IsPointerOverOpenWindow(
                showTestRunnerWindow,
                testRunnerWindowRect,
                mousePosition);
        }

        private void RebuildTestGroupCache()
        {
            var groups = new Dictionary<string, List<InGameTestInfo>>();
            foreach (var t in testRunner.Tests)
            {
                if (!groups.TryGetValue(t.Category, out var list))
                {
                    list = new List<InGameTestInfo>();
                    groups[t.Category] = list;
                }
                list.Add(t);
            }
            var sorted = new List<KeyValuePair<string, List<InGameTestInfo>>>(groups);
            sorted.Sort((a, b) => string.Compare(a.Key, b.Key, System.StringComparison.Ordinal));
            cachedTestGroups = sorted;
        }

        // Returns the category/test groups to DISPLAY for the current search
        // query. Empty query -> the full cached list (byte-identical to no
        // filter). The result is memoized and rebuilt only when the query or the
        // source cache changes, so the common (idle) case allocates nothing.
        private List<KeyValuePair<string, List<InGameTestInfo>>> GetGroupsForDisplay()
        {
            if (cachedFilteredGroups == null
                || !ReferenceEquals(filteredSourceGroups, cachedTestGroups)
                || !string.Equals(lastFilteredQuery, testSearchQuery, System.StringComparison.Ordinal))
            {
                cachedFilteredGroups = TestRunnerSearchFilter.FilterCategories(cachedTestGroups, testSearchQuery);
                lastFilteredQuery = testSearchQuery;
                filteredSourceGroups = cachedTestGroups;
            }
            return cachedFilteredGroups;
        }

        // Full (unfiltered) test list for a category, memoized off cachedTestGroups.
        // The category header's pass/total count uses this so it describes the whole
        // category (what Run / Run+ execute) even when a test-name filter has
        // narrowed the visible rows to a subset.
        private List<InGameTestInfo> GetFullCategoryTests(string category)
        {
            if (fullTestsByCategory == null || !ReferenceEquals(fullTestsByCategorySource, cachedTestGroups))
            {
                var map = new Dictionary<string, List<InGameTestInfo>>();
                if (cachedTestGroups != null)
                {
                    foreach (var g in cachedTestGroups)
                        map[g.Key] = g.Value;
                }
                fullTestsByCategory = map;
                fullTestsByCategorySource = cachedTestGroups;
            }
            return fullTestsByCategory.TryGetValue(category, out var list) ? list : null;
        }

        private void DrawTestCategoryList()
        {
            EnsureLayoutStyles();

            var groupsForDisplay = GetGroupsForDisplay();
            if (groupsForDisplay.Count == 0)
            {
                // Only show the no-match message for an active query. An empty
                // query with zero discovered tests just renders nothing, matching
                // the pre-filter behavior (an empty foreach).
                if (!string.IsNullOrWhiteSpace(testSearchQuery))
                    GUILayout.Label(
                        $"No categories or tests match \"{testSearchQuery}\".",
                        GUI.skin.label);
                return;
            }

            foreach (var group in groupsForDisplay)
            {
                var category = group.Key;
                var testsInCategory = group.Value;

                bool expanded = expandedTestCategories.Contains(category);

                // Category header. The count reflects the FULL category (what
                // Run / Run+ execute), not the filtered subset of rows shown below,
                // so a test-name filter never makes the count disagree with Run.
                GUILayout.BeginHorizontal();
                string categoryLabel = TestRunnerPresentation.BuildCategoryButtonLabel(
                    category,
                    GetFullCategoryTests(category) ?? testsInCategory,
                    expanded);
                if (GUILayout.Button(categoryLabel, GUI.skin.label))
                {
                    if (expanded) expandedTestCategories.Remove(category);
                    else expandedTestCategories.Add(category);
                }
                // Run category button
                GUI.enabled = !testRunner.IsRunning;
                if (GUILayout.Button("Run", GUILayout.Width(40)))
                {
                    testRunner.ResetCategory(category);
                    testRunner.RunCategory(category);
                    ParsekLog.Verbose("UI", $"Test runner: Run category '{category}'");
                }
                // Mission Rewatch (design-mission-rewatch.md 2): an isolated run writes its
                // baseline into the save and reverts it with a real load, which the rewatch
                // would turn into its leave.
                bool rewatchingRow = RewatchHooks.CallIsRunning();
                GUI.enabled = !testRunner.IsRunning && !rewatchingRow;
                bool runPlusClicked = GUILayout.Button(new GUIContent("Run+",
                    "Runs this category plus any [isolated] FLIGHT tests by restoring a temporary baseline between destructive tests."),
                    GUILayout.Width(44));
                DisabledHoverEcho.CarryLastControl(!rewatchingRow, rewatchingRow ? RewatchHooks.NotWhileRewatchingText : null);
                if (runPlusClicked)
                {
                    testRunner.ResetCategory(category);
                    testRunner.RunCategoryIncludingFlightRestore(category);
                    ParsekLog.Verbose("UI", $"Test runner: Run+ category '{category}'");
                }
                GUI.enabled = true;
                GUILayout.EndHorizontal();

                if (!expanded) continue;

                // Individual tests
                foreach (var test in testsInCategory)
                {
                    bool eligible = TestRunnerPresentation.IsEligibleForScene(
                        test,
                        HighLogic.LoadedScene);

                    GUILayout.BeginHorizontal();
                    GUILayout.Space(16);

                    // Status indicator
                    string icon = GetTestStatusIcon(test.Status);
                    var prevColor = GUI.contentColor;
                    GUI.contentColor = GetTestStatusColor(test.Status);
                    GUILayout.Label(icon, GUILayout.Width(20));
                    GUI.contentColor = prevColor;

                    // Test name (dimmed if wrong scene). Manual-only [single]
                    // scenarios are tinted blue so they are easy to find.
                    // The house informational cyan (Color.blue is too dark on KSP's dark window).
                    if (!eligible) GUI.enabled = false;
                    string testLabel = TestRunnerPresentation.BuildTestLabel(test);
                    var prevLabelColor = GUI.contentColor;
                    if (TestRunnerPresentation.IsManualOnly(test))
                        GUI.contentColor = ParsekUI.StatusColor(ParsekUI.StatusColorKind.Cyan);
                    GUILayout.Label(
                        new GUIContent(testLabel,
                            TestRunnerPresentation.BuildTestTooltip(test, eligible)),
                        GUILayout.ExpandWidth(true));
                    GUI.contentColor = prevLabelColor;
                    GUI.enabled = true;

                    // Run single button
                    GUI.enabled = !testRunner.IsRunning && eligible;
                    if (GUILayout.Button("\u25b6", GUILayout.Width(24)))
                    {
                        test.Status = TestStatus.NotRun;
                        test.ErrorMessage = null;
                        testRunner.RunSingle(test);
                    }
                    GUI.enabled = true;

                    GUILayout.EndHorizontal();

                    // Always render error row — conditional begin/end causes
                    // Layout/Repaint control count mismatch when status changes mid-frame.
                    bool showError = test.Status == TestStatus.Failed && !string.IsNullOrEmpty(test.ErrorMessage);
                    GUILayout.BeginHorizontal();
                    GUILayout.Space(ErrorIndent);
                    var prevCol = GUI.contentColor;
                    GUI.contentColor = ParsekUI.StatusColor(ParsekUI.StatusColorKind.Red);
                    GUILayout.Label(
                        showError ? test.ErrorMessage : string.Empty,
                        showError ? wrappedErrorLabelStyle : zeroHeightLabelStyle,
                        showError ? GUILayout.MaxWidth(ErrorMaxWidth) : GUILayout.Height(0f));
                    GUI.contentColor = prevCol;
                    GUILayout.EndHorizontal();
                }
            }
        }

        private void EnsureLayoutStyles()
        {
            if (zeroHeightLabelStyle == null)
            {
                zeroHeightLabelStyle = new GUIStyle(GUI.skin.label)
                {
                    fixedHeight = 0f,
                    stretchHeight = false,
                    wordWrap = false
                };
                zeroHeightLabelStyle.margin = new RectOffset(0, 0, 0, 0);
                zeroHeightLabelStyle.padding = new RectOffset(0, 0, 0, 0);
            }

            if (wrappedErrorLabelStyle == null)
            {
                wrappedErrorLabelStyle = new GUIStyle(GUI.skin.label)
                {
                    wordWrap = true
                };
                wrappedErrorLabelStyle.margin = new RectOffset(0, 0, 0, 0);
            }
        }

        private void DrawTestRunnerWindow(int windowID)
        {
            if (testRunner == null)
            {
                GUILayout.Label("Test runner not initialized.");
                GUI.DragWindow();
                return;
            }

            EnsureLayoutStyles();

            // --- Controls bar ---
            GUILayout.BeginHorizontal();
            GUI.enabled = !testRunner.IsRunning;
            if (GUILayout.Button("Run All"))
            {
                testRunner.ResetResults();
                testRunner.RunAll();
                ParsekLog.Info("UI", "Test runner: Run All clicked");
            }
            // Mission Rewatch (design-mission-rewatch.md 2): the isolated run's baseline save and
            // revert load, and Reset's history wipe, are greyed while a rewatch runs.
            bool rewatching = RewatchHooks.CallIsRunning();
            GUI.enabled = !testRunner.IsRunning && !rewatching;
            bool isolatedClicked = GUILayout.Button(new GUIContent("Run All + Isolated",
                "Runs batch-safe plus [isolated] FLIGHT tests, quickloading a baseline after each destructive test."));
            DisabledHoverEcho.CarryLastControl(!rewatching, rewatching ? RewatchHooks.NotWhileRewatchingText : null);
            if (isolatedClicked)
            {
                testRunner.ResetResults();
                testRunner.RunAllIncludingFlightRestore();
                ParsekLog.Info("UI", "Test runner: Run All + Isolated clicked");
            }
            bool resetClicked = GUILayout.Button(new GUIContent("Reset",
                "Clears the table AND per-scene history used by the auto-exported results file."));
            DisabledHoverEcho.CarryLastControl(!rewatching, rewatching ? RewatchHooks.NotWhileRewatchingText : null);
            if (resetClicked)
            {
                // Explicit Reset wipes per-scene history so the auto-export on the
                // next run produces a clean report. The implicit pre-run ResetResults
                // used by Run All preserves history for cross-scene accumulation.
                testRunner.ClearAllSceneHistory();
                ParsekLog.Verbose("UI", "Test runner: Reset clicked (full history wipe)");
            }
            GUI.enabled = testRunner.IsRunning;
            if (GUILayout.Button("Cancel"))
            {
                testRunner.Cancel();
            }
            GUI.enabled = true;
            GUILayout.EndHorizontal();

            // --- Summary ---
            GUILayout.Space(SpacingSmall);
            GUILayout.Label(
                TestRunnerPresentation.BuildRunSummary(
                    testRunner.IsRunning,
                    testRunner.Passed,
                    testRunner.Failed,
                    testRunner.Skipped,
                    testRunner.Tests.Count),
                GUI.skin.box);

            // --- Scene filter note ---
            GUILayout.Label($"Scene: {HighLogic.LoadedScene}", GUI.skin.label);
            string batchModeNotice = TestRunnerPresentation.BuildBatchModeNotice(
                testRunner.Tests,
                HighLogic.LoadedScene);
            if (!string.IsNullOrEmpty(batchModeNotice))
            {
                GUILayout.Label(batchModeNotice, GUI.skin.label);
            }

            // --- Search / filter bar ---
            // Filters the displayed list live on each keystroke (IMGUI re-runs
            // this method every frame, so reading the field value each pass is
            // the update). Case-insensitive substring on category + test names.
            // Does NOT change what Run All / Run category execute.
            GUILayout.Space(SpacingSmall);
            GUILayout.BeginHorizontal();
            GUILayout.Label("Search:", GUILayout.Width(48));
            GUI.SetNextControlName(TestSearchFieldName);
            testSearchQuery = GUILayout.TextField(testSearchQuery ?? string.Empty, GUILayout.ExpandWidth(true));
            GUI.enabled = !string.IsNullOrEmpty(testSearchQuery);
            if (GUILayout.Button(new GUIContent("x", "Clear the search filter."), GUILayout.Width(24)))
            {
                testSearchQuery = string.Empty;
                // Drop focus so the cleared field re-renders empty immediately:
                // an active IMGUI TextEditor otherwise keeps showing the old text.
                if (GUI.GetNameOfFocusedControl() == TestSearchFieldName)
                    GUIUtility.keyboardControl = 0;
            }
            GUI.enabled = true;
            GUILayout.EndHorizontal();

            // --- Rebuild cached groups when run state changes ---
            bool running = testRunner.IsRunning;
            if (cachedTestGroups == null || (testRunnerWasRunning && !running))
                RebuildTestGroupCache();
            testRunnerWasRunning = running;

            // --- Test list (fills the resizable window) ---
            GUILayout.Space(SpacingSmall);
            // Bare ExpandHeight (no MinHeight) so the scroll view stretches to
            // fill the fixed-height window, pinning the Close button + info
            // labels to the bottom. A MinHeight option clears stretchHeight and
            // leaves the footer floating with dead space below it. Matches the
            // Kerbals / Real Spawn Control / Logistics windows.
            testRunnerScrollPos = GUILayout.BeginScrollView(testRunnerScrollPos,
                GUILayout.ExpandHeight(true));

            DrawTestCategoryList();

            GUILayout.EndScrollView();

            // --- Bottom bar ---
            // Bottom "hovered control help text" strip (shared house helper), drawn
            // after the test list (so the live GUI.tooltip read sees a hovered row) and
            // directly above the Close button - the house ordering every Parsek window
            // uses. Fixed two-line height, always present, house box style.
            tooltipEcho.Draw();

            // Results auto-export after every run, so there is no manual export
            // button (the file always reflects the latest run). Full-width Close
            // (matches the Logistics / Kerbals / Settings windows).
            GUILayout.Space(SpacingSmall);
            if (GUILayout.Button("Close"))
            {
                showTestRunnerWindow = false;
                ParsekLog.Verbose("UI", "Test runner window closed");
            }
            // Ctrl+Shift+T does NOT toggle THIS window: the shortcut lives on
            // InGameTests/TestRunnerShortcut, a separate MonoBehaviour whose window
            // ("ParsekTestRunnerGlobal") carries the same title, so pressing it while this
            // one is open puts a SECOND identically-titled runner on screen. The old label
            // claimed the shortcut as this window's own (finding P16).
            // Both runners auto-export (InGameTestRunner.ExportResultsFile runs on every
            // batch completion), so this window says where the results go, as the global one does.
            GUILayout.Label("Results file auto-updates after each run. Multi-scene runs accumulate.",
                GUI.skin.label);
            GUILayout.Label("Ctrl+Shift+T opens a separate runner window, in any scene",
                GUI.skin.label);

            ParsekUI.DrawResizeHandle(testRunnerWindowRect, ref isResizingTestRunnerWindow,
                "TestRunner window");

            GUI.DragWindow();
        }

        private static string GetTestStatusIcon(TestStatus status)
        {
            switch (status)
            {
                case TestStatus.Passed:  return "\u2713"; // checkmark
                case TestStatus.Failed:  return "\u2717"; // X
                case TestStatus.Running: return "\u25cb"; // circle
                case TestStatus.Skipped: return "\u2013"; // dash
                default:                 return "\u00b7"; // dot
            }
        }

        private static Color GetTestStatusColor(TestStatus status)
        {
            switch (status)
            {
                case TestStatus.Passed:  return ParsekUI.StatusColor(ParsekUI.StatusColorKind.Green);
                case TestStatus.Failed:  return ParsekUI.StatusColor(ParsekUI.StatusColorKind.Red);
                case TestStatus.Running: return ParsekUI.StatusColor(ParsekUI.StatusColorKind.Yellow);
                case TestStatus.Skipped: return ParsekUI.StatusColor(ParsekUI.StatusColorKind.Grey);
                default:                 return Color.white;
            }
        }
    }
}
