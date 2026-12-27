using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Security;
using System.Text.RegularExpressions;
using Xunit;

namespace Parsek.Tests
{
    /// <summary>
    /// Pins how a scene's <see cref="ParsekUI"/> owns, draws and reaches its sub-windows:
    /// <list type="bullet">
    ///   <item><description>the window set: both constructors build the same windows,
    ///     each once, in one fixed order, before the instance goes live and before the
    ///     signal hooks;</description></item>
    ///   <item><description>the per-scene draw sequence: FLIGHT draws nine windows after
    ///     the main window, the Space Center the same eight without Real Spawn
    ///     Control;</description></item>
    ///   <item><description>dispatch: each draw entry point draws its own window, each
    ///     launcher and toggle flips its own window, and the open, hover and teardown
    ///     calls reach their own windows in their own order.</description></item>
    /// </list>
    ///
    /// <para>Behavioral where headless code can observe it (the set, the toggles, the
    /// opens). Source order otherwise, read from each method's own brace-matched,
    /// comment-stripped body: IMGUI draws in call order, and the order of these calls IS
    /// the frame's window stacking and the teardown's lock release order.</para>
    /// </summary>
    [Collection("Sequential")]
    public class ParsekUIWindowSetCharacterizationTests : IDisposable
    {
        private readonly List<ParsekUI> built = new List<ParsekUI>();
        private readonly Action savedTimelineHook;

        public ParsekUIWindowSetCharacterizationTests()
        {
            ParsekLog.ResetTestOverrides();
            ParsekLog.SuppressLogging = true;
            ParsekSettings.CurrentOverrideForTesting = null;
            ParsekUI.ResetUiComplexityModeForTesting();
            savedTimelineHook = LedgerTimelineSignal.OnTimelineDataChanged;
            LedgerTimelineSignal.OnTimelineDataChanged = null;
            DisplayNames.ResetSubscribersForTesting();
        }

        public void Dispose()
        {
            foreach (ParsekUI ui in built)
                CleanupIgnoringUnityTeardown(ui);
            LedgerTimelineSignal.OnTimelineDataChanged = savedTimelineHook;
            DisplayNames.ResetSubscribersForTesting();
            ParsekUI.ResetUiComplexityModeForTesting();
            ParsekSettings.CurrentOverrideForTesting = null;
            ParsekLog.ResetTestOverrides();
            ParsekLog.SuppressLogging = true;
        }

        // Cleanup resets the cached window styles last, which reads a Unity native:
        // SecurityException on the Windows .NET host, MissingMethodException on mono.
        private static void CleanupIgnoringUnityTeardown(ParsekUI ui)
        {
            try { ui.Cleanup(); }
            catch (SecurityException) { }
            catch (MissingMethodException) { }
        }

        private ParsekUI BuildKsc()
        {
            var ui = ParsekWindowSet.BuildUI(UIMode.KSC);
            built.Add(ui);
            return ui;
        }

        private ParsekUI BuildFlightWithoutHost()
        {
            var ui = ParsekWindowSet.BuildUI((ParsekFlight)null);
            built.Add(ui);
            return ui;
        }

        // Every window a ParsekUI reaches, by the name its accessor gives it.
        private static List<KeyValuePair<string, object>> Windows(ParsekUI ui)
        {
            return new List<KeyValuePair<string, object>>
            {
                new KeyValuePair<string, object>("RecordingsTable", ParsekWindowSet.Of(ui).GetRecordingsTableUI()),
                new KeyValuePair<string, object>("Missions", ParsekWindowSet.Of(ui).GetMissionsUI()),
                new KeyValuePair<string, object>("SpawnControl", ParsekWindowSet.Of(ui).GetSpawnControlUI()),
                new KeyValuePair<string, object>("Timeline", ParsekWindowSet.Of(ui).GetTimelineUI()),
                new KeyValuePair<string, object>("Kerbals", ParsekWindowSet.Of(ui).GetKerbalsUI()),
                new KeyValuePair<string, object>("TestRunner", ParsekWindowSet.Of(ui).GetTestRunnerUI()),
                new KeyValuePair<string, object>("Settings", ParsekWindowSet.Of(ui).GetSettingsWindowUI()),
                new KeyValuePair<string, object>("Logistics", ParsekWindowSet.Of(ui).GetLogisticsUI()),
                new KeyValuePair<string, object>("StructureList", ParsekWindowSet.Of(ui).GetStructureListUI()),
                new KeyValuePair<string, object>("RouteHistory", ParsekWindowSet.Of(ui).GetRouteHistoryUI()),
                new KeyValuePair<string, object>("SpaceRace", ParsekWindowSet.Of(ui).GetSpaceRaceUI()),
            };
        }

        // The open flag of every window that has one, by name.
        private static Dictionary<string, bool> OpenFlags(ParsekUI ui)
        {
            return new Dictionary<string, bool>
            {
                { "RecordingsTable", ParsekWindowSet.Of(ui).GetRecordingsTableUI().IsOpen },
                { "SpawnControl", ParsekWindowSet.Of(ui).GetSpawnControlUI().IsOpen },
                { "Timeline", ParsekWindowSet.Of(ui).GetTimelineUI().IsOpen },
                { "Kerbals", ParsekWindowSet.Of(ui).GetKerbalsUI().IsOpen },
                { "TestRunner", ParsekWindowSet.Of(ui).GetTestRunnerUI().IsOpen },
                { "Settings", ParsekWindowSet.Of(ui).GetSettingsWindowUI().IsOpen },
                { "Logistics", ParsekWindowSet.Of(ui).GetLogisticsUI().IsOpen },
                { "StructureList", ParsekWindowSet.Of(ui).GetStructureListUI().IsOpen },
                { "RouteHistory", ParsekWindowSet.Of(ui).GetRouteHistoryUI().IsOpen },
                { "SpaceRace", ParsekWindowSet.Of(ui).GetSpaceRaceUI().IsOpen },
            };
        }

        private static string OpenSet(ParsekUI ui)
        {
            return string.Join(",", OpenFlags(ui).Where(kv => kv.Value).Select(kv => kv.Key));
        }

        // ------------------------------------------------------------------
        // The window set
        // ------------------------------------------------------------------

        [Fact]
        public void BothConstructors_BuildTheSameWindows_EachItsOwnInstance()
        {
            foreach (ParsekUI ui in new[] { BuildKsc(), BuildFlightWithoutHost() })
            {
                List<KeyValuePair<string, object>> windows = Windows(ui);
                foreach (KeyValuePair<string, object> w in windows)
                    Assert.True(w.Value != null, "no " + w.Key + " window");
                Assert.Equal(windows.Count,
                    windows.Select(w => w.Value).Distinct(ReferenceEqualityComparer.Instance).Count());
                Assert.False(ParsekWindowSet.Of(ui).GetStructureListUI().IsRouteHistory);
                Assert.True(ParsekWindowSet.Of(ui).GetRouteHistoryUI().IsRouteHistory);
            }
        }

        [Fact]
        public void TwoInstances_ShareNoWindow()
        {
            ParsekUI previous = BuildKsc();
            ParsekUI next = BuildKsc();
            List<KeyValuePair<string, object>> a = Windows(previous);
            List<KeyValuePair<string, object>> b = Windows(next);
            for (int i = 0; i < a.Count; i++)
                Assert.False(ReferenceEquals(a[i].Value, b[i].Value), a[i].Key + " is shared");
        }

        [Fact]
        public void Constructed_EveryWindowStartsClosed_AndTheNewestInstanceIsLive()
        {
            ParsekUI previous = BuildKsc();
            Assert.Same(previous, ParsekUI.ActiveInstance);
            ParsekUI next = BuildFlightWithoutHost();
            Assert.Same(next, ParsekUI.ActiveInstance);
            Assert.Equal("", OpenSet(previous));
            Assert.Equal("", OpenSet(next));
        }

        // ------------------------------------------------------------------
        // Toggle and open dispatch
        // ------------------------------------------------------------------

        [Fact]
        public void EachToggle_FlipsOnlyItsOwnWindow()
        {
            ParsekUI ui = BuildKsc();

            ui.ToggleRecordingsWindow();
            Assert.Equal("RecordingsTable", OpenSet(ui));
            ui.ToggleRecordingsWindow();
            Assert.Equal("", OpenSet(ui));

            ui.ToggleSettingsWindow();
            Assert.Equal("Settings", OpenSet(ui));
            ui.ToggleSettingsWindow();
            Assert.Equal("", OpenSet(ui));

            ui.ToggleTestRunner();
            Assert.Equal("TestRunner", OpenSet(ui));
            ui.ToggleTestRunner();
            Assert.Equal("", OpenSet(ui));

            ui.ToggleSpaceRaceWindow();
            Assert.Equal("SpaceRace", OpenSet(ui));
            ui.ToggleSpaceRaceWindow();
            Assert.Equal("", OpenSet(ui));
        }

        [Fact]
        public void TheTwoLogOpens_EachOpenOnlyTheirOwnInstance()
        {
            ParsekUI ui = BuildKsc();

            ui.OpenStructureWindowForMission("tree-1", null, "Mission");
            Assert.Equal("StructureList", OpenSet(ui));

            ui.OpenRouteHistoryWindow("route-1", "Route");
            Assert.Equal("StructureList,RouteHistory", OpenSet(ui));
        }

        // ------------------------------------------------------------------
        // Source order
        // ------------------------------------------------------------------

        private static void AssertCallsInOrder(string where, string text, string[] calls)
        {
            int at = -1;
            string previous = "<start>";
            foreach (string call in calls)
            {
                int first = text.IndexOf(call, StringComparison.Ordinal);
                Assert.True(first >= 0, where + ": no " + call);
                Assert.True(text.IndexOf(call, first + 1, StringComparison.Ordinal) < 0,
                    where + ": " + call + " appears twice");
                Assert.True(first > at, where + ": " + call + " must come after " + previous);
                at = first;
                previous = call;
            }
        }

        private static string Body(string file, string signature)
            => MainWindowLauncherOrderTests.MethodBodyText(file, signature);

        private static readonly string[] SpaceCenterDrawSequence =
        {
            "ui.DrawWindow,",
            "ui.DrawRecordingsWindowIfOpen(windowRect);",
            "ui.DrawTimelineWindowIfOpen(windowRect);",
            "ui.DrawKerbalsWindowIfOpen(windowRect);",
            "ui.DrawLogisticsWindowIfOpen(windowRect);",
            "ui.DrawStructureWindowIfOpen(windowRect);",
            "ui.DrawSpaceRaceWindowIfOpen(windowRect);",
            "ui.DrawSettingsWindowIfOpen(windowRect);",
            "ui.DrawTestRunnerWindowIfOpen(windowRect, this);",
        };

        [Fact]
        public void Flight_DrawsTheMainWindowThenNineWindows_InOrder()
        {
            string text = Body("Controllers/ParsekFlight.cs", "private void DrawFlightWindows()");
            var flight = new List<string>(SpaceCenterDrawSequence);
            flight.Insert(1, "ui.LogMainWindowPosition(windowRect);");
            flight.Insert(flight.Count - 1, "ui.DrawSpawnControlWindowIfOpen(windowRect);");
            AssertCallsInOrder("ParsekFlight.DrawFlightWindows", text, flight.ToArray());
            Assert.Equal(9, CountDrawEntryCalls(text));
        }

        [Fact]
        public void SpaceCenter_DrawsTheSameWindowsWithoutRealSpawnControl_InOrder()
        {
            string text = Body("Controllers/ParsekKSC.cs", "private void DrawKscWindows()");
            AssertCallsInOrder("ParsekKSC.DrawKscWindows", text, SpaceCenterDrawSequence);
            Assert.DoesNotContain("DrawSpawnControlWindowIfOpen", text);
            Assert.Equal(8, CountDrawEntryCalls(text));
        }

        private static int CountDrawEntryCalls(string text)
        {
            int count = 0;
            int at = 0;
            while ((at = text.IndexOf("WindowIfOpen(", at, StringComparison.Ordinal)) >= 0)
            {
                count++;
                at++;
            }
            return count;
        }

        // Each draw entry point's whole body: the one window it draws, with its arguments.
        public static IEnumerable<object[]> DrawEntryBodies => new[]
        {
            new object[] { "public void DrawRecordingsWindowIfOpen(Rect mainWindowRect)",
                new[] { "recordingsTableUI.DrawIfOpen(mainWindowRect);" } },
            new object[] { "public void DrawTimelineWindowIfOpen(Rect mainWindowRect)",
                new[] { "timelineUI.DrawIfOpen(mainWindowRect);" } },
            new object[] { "public void DrawKerbalsWindowIfOpen(Rect mainWindowRect)",
                new[] { "kerbalsUI.DrawIfOpen(mainWindowRect);" } },
            new object[] { "public void DrawLogisticsWindowIfOpen(Rect mainWindowRect)",
                new[] { "logisticsUI.DrawIfOpen(mainWindowRect);" } },
            new object[] { "public void DrawStructureWindowIfOpen(Rect mainWindowRect)",
                new[] { "structureListUI.DrawIfOpen(mainWindowRect);",
                        "routeHistoryUI.DrawIfOpen(mainWindowRect);",
                        "missionProfileUI.DrawIfOpen(mainWindowRect);",
                        "routeTrimUI.DrawIfOpen(mainWindowRect);" } },
            new object[] { "public void DrawSpaceRaceWindowIfOpen(Rect mainWindowRect)",
                new[] { "spaceRaceUI.DrawIfOpen(mainWindowRect);" } },
            new object[] { "public void DrawSettingsWindowIfOpen(Rect mainWindowRect)",
                new[] { "settingsUI.DrawIfOpen(mainWindowRect);" } },
            new object[] { "public void DrawSpawnControlWindowIfOpen(Rect mainWindowRect)",
                new[] { "spawnControlUI.DrawIfOpen(mainWindowRect, flight, InFlight);" } },
            new object[] { "public void DrawTestRunnerWindowIfOpen(Rect mainWindowRect, MonoBehaviour host)",
                new[] { "testRunnerUI.DrawIfOpen(mainWindowRect, host);" } },
        };

        [Theory]
        [MemberData(nameof(DrawEntryBodies))]
        public void EachDrawEntryPoint_DrawsOnlyItsOwnWindow(string signature, string[] calls)
        {
            string body = Body("UI/ParsekUI.cs", signature);
            string expected = "{" + string.Concat(calls) + "}";
            Assert.Equal(string.Concat(expected.Where(c => !char.IsWhiteSpace(c))),
                string.Concat(body.Where(c => !char.IsWhiteSpace(c))));
        }

        // Each main-window launcher flips its own window: the first window toggle after a
        // launcher's label, and before the next launcher, is that launcher's.
        [Fact]
        public void EachMainWindowLauncher_TogglesItsOwnWindow()
        {
            string text = MainWindowLauncherOrderTests.MainWindowDrawText();
            var launchers = new[]
            {
                new[] { "\"Real Spawn Control ({0})\"", "spawnControlUI.IsOpen = !spawnControlUI.IsOpen;" },
                new[] { "\"Timeline\"", "timelineUI.IsOpen = !timelineUI.IsOpen;" },
                new[] { "\"Missions\"", "ToggleRecordingsWindow();" },
                new[] { "\"Logistics\"", "IsOpen = !IsOpen;" },
                new[] { "GetKerbalsMainButtonLabel()", "kerbalsUI.IsOpen = !kerbalsUI.IsOpen;" },
                new[] { "\"Space Race\"", "ToggleSpaceRaceWindow();" },
                new[] { "\"Settings\"", "ToggleSettingsWindow();" },
            };
            for (int i = 0; i < launchers.Length; i++)
            {
                int label = text.IndexOf(launchers[i][0], StringComparison.Ordinal);
                Assert.True(label >= 0, "main window: no launcher " + launchers[i][0]);
                int end = i + 1 < launchers.Length
                    ? text.IndexOf(launchers[i + 1][0], label, StringComparison.Ordinal)
                    : text.IndexOf("\"Close\"", label, StringComparison.Ordinal);
                Assert.True(end > label, "main window: launcher order moved after " + launchers[i][0]);
                string span = text.Substring(label, end - label);
                Assert.True(span.IndexOf(launchers[i][1], StringComparison.Ordinal) >= 0,
                    "main window: " + launchers[i][0] + " no longer toggles via " + launchers[i][1]);
                foreach (string other in launchers.Where((_, j) => j != i).Select(l => l[1]))
                    Assert.True(span.IndexOf(other, StringComparison.Ordinal) < 0,
                        "main window: " + launchers[i][0] + " also toggles via " + other);
            }
        }

        [Fact]
        public void TheToggles_FlipTheirOwnField()
        {
            AssertCallsInOrder("ParsekUI.ToggleRecordingsWindow",
                Body("UI/ParsekUI.cs", "internal void ToggleRecordingsWindow()"),
                new[] { "recordingsTableUI.IsOpen = !recordingsTableUI.IsOpen;" });
            AssertCallsInOrder("ParsekUI.ToggleSettingsWindow",
                Body("UI/ParsekUI.cs", "internal void ToggleSettingsWindow()"),
                new[] { "settingsUI.IsOpen = !settingsUI.IsOpen;" });
            AssertCallsInOrder("ParsekUI.ToggleTestRunner",
                Body("UI/ParsekUI.cs", "internal void ToggleTestRunner()"),
                new[] { "testRunnerUI.IsOpen = !testRunnerUI.IsOpen;" });
            AssertCallsInOrder("ParsekUI.ToggleSpaceRaceWindow",
                Body("UI/ParsekUI.cs", "internal void ToggleSpaceRaceWindow()"),
                new[] { "spaceRaceUI.IsOpen = !spaceRaceUI.IsOpen;" });
        }

        // The click-through hover check reads three windows, in this order, short-circuit.
        [Fact]
        public void HoverCheck_ReadsTheTableThenSettingsThenTheTestRunner()
        {
            string body = Body("UI/ParsekUI.cs",
                "internal bool IsMouseOverOpenAuxiliaryWindows(Vector2 mousePosition)");
            Assert.Equal(
                "{returnrecordingsTableUI.IsMouseOverOpenWindow(mousePosition)"
                + "||settingsUI.IsMouseOverOpenWindow(mousePosition)"
                + "||testRunnerUI.IsMouseOverOpenWindow(mousePosition);}",
                string.Concat(body.Where(c => !char.IsWhiteSpace(c))));
        }

        // Teardown: the signal unhooks first, then each window's input lock in this order,
        // then the style reset.
        [Fact]
        public void Cleanup_UnhooksThenReleasesTheLocksInOrder()
        {
            string body = Body("UI/ParsekUI.cs", "public void Cleanup()");
            AssertCallsInOrder("ParsekUI.Cleanup", body, new[]
            {
                "timelineUI.UnsubscribeTimelineDataChanged();",
                "kerbalsUI.UnsubscribeTimelineDataChanged();",
                "DisplayNames.DisplayNamesChanged -= OnDisplayNamesChanged;",
                "kerbalsUI.UnsubscribeLiveCrewEvents();",
                "recordingsTableUI.ReleaseInputLock();",
                "timelineUI.ReleaseInputLock();",
                "kerbalsUI.ReleaseInputLock();",
                "settingsUI.ReleaseInputLock();",
                "spawnControlUI.ReleaseInputLock();",
                "structureListUI.ReleaseInputLock();",
                "routeHistoryUI.ReleaseInputLock();",
                "missionProfileUI.ReleaseInputLock();",
                "routeTrimUI.ReleaseInputLock();",
                "spaceRaceUI.ReleaseInputLock();",
                "logisticsUI.ReleaseInputLock();",
                "testRunnerUI.ReleaseInputLock();",
                "spaceRaceUI.DropLook();",
                "ResetCachedWindowStylesForSceneChange();",
            });
        }

        // A window left out of Cleanup keeps its camera lock across the scene load (KSP's
        // lock list is static), and the next scene's window starts with its flag false, so
        // nothing removes it. Every window that has a lock to release is named there.
        [Fact]
        public void Cleanup_ReleasesTheLockOfEveryWindowThatHasOne()
        {
            string body = Body("UI/ParsekUI.cs", "public void Cleanup()");
            string[] lockOwners = typeof(ParsekWindowSet)
                .GetFields(BindingFlags.Instance | BindingFlags.NonPublic)
                .Where(f => f.FieldType.GetMethod("ReleaseInputLock",
                    BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic) != null)
                .Select(f => f.Name)
                .ToArray();
            Assert.Equal(12, lockOwners.Length);
            foreach (string owner in lockOwners)
                Assert.Contains(owner + ".ReleaseInputLock();", body);
        }

        // The same over KSP's real lock list: the lock a hover took is gone after Cleanup.
        [Theory]
        [InlineData("timelineUI", "timelineWindowHasInputLock", "Parsek_TimelineWindow")]
        [InlineData("logisticsUI", "windowHasInputLock", "Parsek_LogisticsWindow")]
        [InlineData("testRunnerUI", "testRunnerWindowHasInputLock", "Parsek_TestRunnerWindow")]
        public void Cleanup_RemovesTheHoverCameraLock(string windowField, string heldFlag, string lockId)
        {
            ParsekUI ui = BuildKsc();
            object window = typeof(ParsekWindowSet)
                .GetField(windowField, BindingFlags.Instance | BindingFlags.NonPublic)
                .GetValue(ParsekWindowSet.Of(ui));
            try
            {
                // What the draw does when the pointer enters the window.
                InputLockManager.lockStack[lockId] = (ulong)ControlTypes.CAMERACONTROLS;
                window.GetType().GetField(heldFlag, BindingFlags.Instance | BindingFlags.NonPublic)
                    .SetValue(window, true);

                CleanupIgnoringUnityTeardown(ui);

                Assert.False(InputLockManager.lockStack.ContainsKey(lockId),
                    lockId + " still locks the camera after the scene's ParsekUI was cleaned up");
            }
            finally
            {
                InputLockManager.lockStack.Remove(lockId);
            }
        }

        // Construction: the windows in this order (built by the window set, called back
        // from the ParsekUI constructor at its first step after the scene fields), then the
        // instance goes live, the mode latch seeds, and the signal hooks attach. Both scene
        // constructors chain to this one body (see the next cell).
        private const string SharedConstructorSignature =
            "private ParsekUI(UIMode mode, ParsekFlight flight, Func<ParsekUI, IParsekUIWindows> buildWindows)";

        [Fact]
        public void Constructor_BuildsTheWindowsFirst_BeforeGoingLive()
        {
            string body = Body("UI/ParsekUI.cs", SharedConstructorSignature);
            AssertCallsInOrder("ParsekUI " + SharedConstructorSignature, body, new[]
            {
                "this.flight = flight;",
                "this.mode = mode;",
                "this.windows = buildWindows(this);",
                "this.recordingsTableUI = windows.RecordingsTable;",
                "this.spawnControlUI = windows.SpawnControl;",
                "this.timelineUI = windows.Timeline;",
                "this.kerbalsUI = windows.Kerbals;",
                "this.testRunnerUI = windows.TestRunner;",
                "this.settingsUI = windows.Settings;",
                "this.logisticsUI = windows.Logistics;",
                "this.structureListUI = windows.StructureList;",
                "this.routeHistoryUI = windows.RouteHistory;",
                "this.missionProfileUI = windows.MissionProfile;",
                "this.routeTrimUI = windows.RouteTrim;",
                "this.spaceRaceUI = windows.SpaceRace;",
                "activeInstance = this;",
                "InitializeAppliedUiComplexityModeFromSettings();",
                "timelineUI.SubscribeTimelineDataChanged();",
                "kerbalsUI.SubscribeTimelineDataChanged();",
                "DisplayNames.DisplayNamesChanged += OnDisplayNamesChanged;",
                "kerbalsUI.SubscribeLiveCrewEvents();",
            });
            Assert.DoesNotContain("new ", body);
        }

        // Each scene constructor is only a chain to the shared body: the flight one passes
        // UIMode.Flight and its host, the Space Center one its mode and no host. A statement
        // in either body would run in one scene only.
        [Theory]
        [InlineData("internal ParsekUI(ParsekFlight flight, Func<ParsekUI, IParsekUIWindows> buildWindows)",
            ": this(UIMode.Flight, flight, buildWindows)")]
        [InlineData("internal ParsekUI(UIMode mode, Func<ParsekUI, IParsekUIWindows> buildWindows)",
            ": this(mode, null, buildWindows)")]
        public void SceneConstructors_OnlyChainToTheSharedBody(string signature, string initializer)
        {
            string src = SourceScanText.StripCSharpComments(
                File.ReadAllText(MainWindowLauncherOrderTests.SourcePath("UI/ParsekUI.cs")));
            int sig = src.IndexOf(signature, StringComparison.Ordinal);
            Assert.True(sig >= 0, "UI/ParsekUI.cs: " + signature + " not found, this gate is vacuous");
            int open = src.IndexOf('{', sig);
            string between = Regex.Replace(
                src.Substring(sig + signature.Length, open - sig - signature.Length), @"\s+", " ").Trim();
            Assert.Equal(initializer, between);
            Assert.Equal("{}", Regex.Replace(Body("UI/ParsekUI.cs", signature), @"\s+", ""));
        }

        [Fact]
        public void WindowSet_BuildsTheThirteenWindowsInOrder()
        {
            string body = Body("UI/ParsekWindowSet.cs", "private ParsekWindowSet(ParsekUI ui)");
            AssertCallsInOrder("ParsekWindowSet", body, new[]
            {
                "recordingsTableUI = new RecordingsTableUI(ui);",
                "missionsUI = new MissionsWindowUI(ui);",
                "spawnControlUI = new SpawnControlUI(ui);",
                "timelineUI = new TimelineWindowUI(ui);",
                "kerbalsUI = new KerbalsWindowUI(ui);",
                "testRunnerUI = new TestRunnerUI(ui);",
                "settingsUI = new SettingsWindowUI(ui);",
                "logisticsUI = new LogisticsWindowUI(ui);",
                "structureListUI = new StructureListWindowUI(ui);",
                "routeHistoryUI = new StructureListWindowUI(ui, routeHistory: true);",
                "missionProfileUI = new MissionProfileWindowUI(ui, StructureListWindowUI.BuildProfileRequest);",
                "routeTrimUI = new RouteTrimWindowUI(ui, logisticsUI.CreateRouteFromTrimWindow, logisticsUI.OnRouteTrimmed);",
                "spaceRaceUI = new SpaceRaceWindowUI(ui, timelineUI);",
            });
            int news = 0, at = 0;
            while ((at = body.IndexOf("new ", at, StringComparison.Ordinal)) >= 0) { news++; at++; }
            Assert.Equal(13, news);
        }

        private sealed class ReferenceEqualityComparer : IEqualityComparer<object>
        {
            internal static readonly ReferenceEqualityComparer Instance = new ReferenceEqualityComparer();
            public new bool Equals(object a, object b) => ReferenceEquals(a, b);
            public int GetHashCode(object o) => System.Runtime.CompilerServices.RuntimeHelpers.GetHashCode(o);
        }
    }
}
