using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Security;
using UnityEngine;
using Xunit;

namespace Parsek.Tests
{
    /// <summary>
    /// The Parsek window layout memory (todo PARSEK-WINDOW-LAYOUT-ON-HIDE): a hide with the
    /// toolbar button or the menus key remembers the open windows, their rects and targets per
    /// scene host, and the next show reopens exactly those; a Rewatch start hides the windows
    /// the same way.
    /// </summary>
    [Collection("Sequential")]
    public class ParsekWindowLayoutTests : IDisposable
    {
        private readonly List<string> logLines = new List<string>();

        public ParsekWindowLayoutTests()
        {
            ParsekLog.TestSinkForTesting = line => logLines.Add(line);
            ParsekWindowLayout.ResetForTesting();
            ParsekWindowsHost.ResetForTesting();
        }

        public void Dispose()
        {
            ParsekWindowLayout.ResetForTesting();
            ParsekWindowsHost.ResetForTesting();
            ParsekLog.ResetTestOverrides();
        }

        private sealed class FakeWindow
        {
            internal bool Open;
            internal Rect Rect;
            internal WindowLayoutTarget Target;
            internal string Refusal;
            internal int Opens;
            internal WindowLayoutTarget OpenedOn;
            internal bool RectWrittenAfterOpen;

            internal LayoutWindow Table(string name, bool withTarget = false)
            {
                if (!withTarget)
                    return new LayoutWindow(name, () => Open, () => Rect,
                        r => { Rect = r; RectWrittenAfterOpen = Open; },
                        () => { if (Refusal != null) return Refusal; Open = true; Opens++; return null; });
                return new LayoutWindow(name, () => Open, () => Rect,
                    r => { Rect = r; RectWrittenAfterOpen = Open; },
                    () => Target,
                    t => { if (Refusal != null) return Refusal; Open = true; Opens++; OpenedOn = t; return null; });
            }
        }

        private static WindowLayoutTarget Mission(string tree, string mission = "m1", string title = "Kerbal X")
            => new WindowLayoutTarget { Kind = "Mission", TargetId = tree, MissionId = mission, Title = title };

        // ---------- Capture ----------

        // catches: a hide remembering a closed window, a never-drawn window's zero rect, or the
        // trim form / link picker (a hide cancels those for good).
        [Fact]
        public void Capture_RemembersOpenWindowsWithTheirRectsAndTargets()
        {
            var timeline = new FakeWindow { Open = true, Rect = new Rect(300, 120, 800, 500) };
            var kerbals = new FakeWindow { Open = false, Rect = new Rect(10, 10, 400, 300) };
            var log = new FakeWindow { Open = true, Rect = new Rect(50, 60, 900, 320), Target = Mission("tree1") };
            var settings = new FakeWindow { Open = true }; // open, never drawn: zero rect
            var trim = new FakeWindow { Open = true, Rect = new Rect(1, 2, 300, 300) };
            var picker = new FakeWindow { Open = true, Rect = new Rect(1, 2, 300, 300) };
            var table = new List<LayoutWindow>
            {
                timeline.Table("timeline"), kerbals.Table("kerbals"), log.Table("mission-log", true),
                settings.Table("settings"), trim.Table("route-trim"), picker.Table("link-picker"),
            };

            WindowLayoutSnapshot s = ParsekWindowLayout.Capture(table, new Rect(20, 100, 250, 250));

            Assert.True(s.HasMainPosition);
            Assert.Equal(new Vector2(20, 100), s.MainPosition);
            Assert.Equal(new[] { "timeline", "mission-log", "settings" }, s.Windows.Select(w => w.Name).ToArray());
            Assert.True(s.Windows[0].HasRect);
            Assert.Equal(new Rect(300, 120, 800, 500), s.Windows[0].Rect);
            Assert.Equal("tree1", s.Windows[1].Target.TargetId);
            Assert.False(s.Windows[2].HasRect);
            Assert.Equal("timeline@300,120,800,500;mission-log@50,60,900,320[Mission tree1];settings",
                ParsekWindowLayout.FormatWindows(s));
        }

        // ---------- Restore ----------

        // catches: a show that reopens nothing, writes the rect before the open (a log-table
        // window's open re-places it), or opens a window whose target is gone.
        [Fact]
        public void Restore_ReopensEachWindowAtItsRect_AndNamesTheSkips()
        {
            var timeline = new FakeWindow();
            var log = new FakeWindow { Refusal = "target-gone" };
            var snapshot = new WindowLayoutSnapshot();
            snapshot.Windows.Add(new WindowLayoutEntry { Name = "timeline", HasRect = true, Rect = new Rect(300, 120, 800, 500) });
            snapshot.Windows.Add(new WindowLayoutEntry { Name = "mission-log", HasRect = true, Rect = new Rect(5, 5, 900, 320), Target = Mission("gone") });
            snapshot.Windows.Add(new WindowLayoutEntry { Name = "spawn-control" });
            var table = new List<LayoutWindow> { timeline.Table("timeline"), log.Table("mission-log", true) };
            var restored = new List<string>();
            var skipped = new List<string>();

            int count = ParsekWindowLayout.Restore(snapshot, table, restored, skipped);

            Assert.Equal(1, count);
            Assert.True(timeline.Open);
            Assert.Equal(new Rect(300, 120, 800, 500), timeline.Rect);
            Assert.True(timeline.RectWrittenAfterOpen);
            Assert.False(log.Open);
            Assert.Equal(default(Rect), log.Rect);
            Assert.Equal(new[] { "timeline@300,120,800,500" }, restored.ToArray());
            Assert.Equal(new[] { "mission-log:target-gone", "spawn-control:not-in-scene" }, skipped.ToArray());
        }

        [Fact]
        public void Restore_PassesTheRememberedTargetToTheWindow()
        {
            var profile = new FakeWindow();
            var snapshot = new WindowLayoutSnapshot();
            snapshot.Windows.Add(new WindowLayoutEntry { Name = "profile", Target = Mission("tree9", "m9", "Duna One") });
            ParsekWindowLayout.Restore(snapshot, new List<LayoutWindow> { profile.Table("profile", true) }, null, null);
            Assert.True(profile.Open);
            Assert.Equal("tree9", profile.OpenedOn.TargetId);
            Assert.Equal("m9", profile.OpenedOn.MissionId);
            Assert.Equal("Duna One", profile.OpenedOn.Title);
        }

        // ---------- DecideReopen ----------

        [Fact]
        public void DecideReopen_TruthTable()
        {
            var none = WindowLayoutTarget.None;
            // A window with no target (Timeline, Settings, ...) or an empty Log: raised as it is.
            Assert.Equal(WindowLayoutReopen.ShowAsIs, ParsekWindowLayout.DecideReopen(none, none, false));
            // Still on the remembered mission: raised as it is (its expanders stay).
            Assert.Equal(WindowLayoutReopen.ShowAsIs,
                ParsekWindowLayout.DecideReopen(Mission("t"), Mission("t"), true));
            // A new scene's window has no target: opened on the remembered one again.
            Assert.Equal(WindowLayoutReopen.Reopen, ParsekWindowLayout.DecideReopen(Mission("t"), none, true));
            Assert.Equal(WindowLayoutReopen.Reopen,
                ParsekWindowLayout.DecideReopen(Mission("t", "m1"), Mission("t", "m2"), true));
            // The mission or route is gone: it stays closed.
            Assert.Equal(WindowLayoutReopen.SkipTargetGone, ParsekWindowLayout.DecideReopen(Mission("t"), Mission("t"), false));
            // A target kind with no id cannot be opened on.
            Assert.Equal(WindowLayoutReopen.SkipNoTarget,
                ParsekWindowLayout.DecideReopen(new WindowLayoutTarget { Kind = "Route" }, none, true));
        }

        // ---------- the memory ----------

        // catches: one scene's layout reopening in the other, or a remembered layout surviving
        // its show (a later Close then Show would bring back a stale layout).
        [Fact]
        public void Memory_IsPerSceneHost_AndAShowUsesItUp()
        {
            var flight = new WindowLayoutSnapshot();
            ParsekWindowLayout.Remember(UIMode.Flight, flight);
            Assert.False(ParsekWindowLayout.TryTake(UIMode.KSC, out _));
            Assert.True(ParsekWindowLayout.TryTake(UIMode.Flight, out WindowLayoutSnapshot taken));
            Assert.Same(flight, taken);
            Assert.False(ParsekWindowLayout.TryTake(UIMode.Flight, out _));
        }

        [Fact]
        public void Memory_ALaterHideReplacesTheEarlierLayout()
        {
            var first = new WindowLayoutSnapshot();
            var second = new WindowLayoutSnapshot();
            ParsekWindowLayout.Remember(UIMode.KSC, first);
            ParsekWindowLayout.Remember(UIMode.KSC, second);
            Assert.True(ParsekWindowLayout.TryTake(UIMode.KSC, out WindowLayoutSnapshot taken));
            Assert.Same(second, taken);
        }

        // ---------- the real window set ----------

        // catches: the real window table missing a window, or the hide / show pair dropping a
        // window's place or the main window's position across a hide.
        [Fact]
        public void RealUi_HideThenShow_ReopensTheSameWindowsInTheirPlaces()
        {
            WithUi(ui =>
            {
                var set = ParsekWindowSet.Of(ui);
                set.GetTimelineUI().IsOpen = true;
                set.GetTimelineUI().WindowRectForTesting = new Rect(400, 150, 900, 600);
                set.GetKerbalsUI().IsOpen = true;
                set.GetKerbalsUI().WindowRectForTesting = new Rect(30, 500, 700, 400);
                set.GetSettingsWindowUI().IsOpen = false;
                ui.CloseMainWindow = () => { };

                ui.RememberLayout("key", new Rect(64, 80, 250, 250));
                ui.CloseAllWindows("key");
                Assert.False(set.GetTimelineUI().IsOpen);
                Assert.False(set.GetKerbalsUI().IsOpen);
                // A window moved while hidden is put back where it stood.
                set.GetTimelineUI().WindowRectForTesting = new Rect(0, 0, 900, 600);

                Rect main = new Rect(20, 100, 250, 250);
                ui.RestoreRememberedLayout("key", ref main);

                Assert.True(set.GetTimelineUI().IsOpen);
                Assert.True(set.GetKerbalsUI().IsOpen);
                Assert.False(set.GetSettingsWindowUI().IsOpen);
                Assert.Equal(new Rect(400, 150, 900, 600), set.GetTimelineUI().WindowRectForTesting);
                Assert.Equal(new Rect(30, 500, 700, 400), set.GetKerbalsUI().WindowRectForTesting);
                Assert.Equal(64f, main.x);
                Assert.Equal(80f, main.y);
                Assert.Contains(logLines, l => l.Contains("[UI]")
                    && l.Contains("Parsek windows layout remembered: scene=KSC via=key main=64,80 count=2 "
                        + "windows=timeline@400,150,900,600;kerbals@30,500,700,400"));
                Assert.Contains(logLines, l => l.Contains("[UI]")
                    && l.Contains("Parsek windows layout restored: scene=KSC via=key main=64,80 count=2 "
                        + "windows=timeline@400,150,900,600;kerbals@30,500,700,400 skipped=-"));

                // The show used the layout up: the next show (after a plain Close) opens nothing.
                ui.CloseAllWindows("button");
                Rect again = main;
                ui.RestoreRememberedLayout("toolbar", ref again);
                Assert.False(set.GetTimelineUI().IsOpen);
                Assert.Contains(logLines, l => l.Contains("Parsek windows shown with no remembered layout: scene=KSC via=toolbar"));
            });
        }

        // catches: a Log reopened in a new scene with no target (an empty window), or one whose
        // mission was deleted while the windows were hidden.
        [Fact]
        public void RealUi_AMissionLogWhoseTreeIsGone_StaysClosed()
        {
            WithUi(ui =>
            {
                var set = ParsekWindowSet.Of(ui);
                var snapshot = new WindowLayoutSnapshot();
                snapshot.Windows.Add(new WindowLayoutEntry { Name = "mission-log", Target = Mission("no-such-tree") });
                snapshot.Windows.Add(new WindowLayoutEntry { Name = "profile", Target = Mission("no-such-tree") });
                snapshot.Windows.Add(new WindowLayoutEntry { Name = "route-history",
                    Target = new WindowLayoutTarget { Kind = "Route", TargetId = "no-such-route" } });
                ParsekWindowLayout.Remember(UIMode.KSC, snapshot);
                Rect main = new Rect(20, 100, 250, 250);
                ui.RestoreRememberedLayout("toolbar", ref main);
                Assert.False(set.GetStructureListUI().IsOpen);
                Assert.False(set.GetMissionProfileUI().IsOpen);
                Assert.False(set.GetRouteHistoryUI().IsOpen);
                Assert.Contains(logLines, l => l.Contains("Parsek windows layout restored: scene=KSC via=toolbar")
                    && l.Contains("count=0 windows=- skipped=mission-log:target-gone;profile:target-gone;route-history:target-gone"));
            });
        }

        // catches: a sub-window added to the Esc table (every window the main window's close
        // reaches) without a layout row, so a hide would close it and the show forget it.
        [Fact]
        public void EveryEscClosableWindow_HasALayoutRowOrIsNeverReopened()
        {
            WithUi(ui =>
            {
                IParsekUIWindows windows = ui.Windows;
                var layout = new HashSet<string>(windows.LayoutWindows.Select(w => w.Name));
                foreach (EscClosableWindow w in windows.EscClosableSubWindows)
                    Assert.True(layout.Contains(w.Name) || !ParsekWindowLayout.IsReopenable(w.Name),
                        "window '" + w.Name + "' has no layout row");
                foreach (string name in ParsekWindowLayout.NeverReopened)
                    Assert.DoesNotContain(name, layout);
            });
        }

        // ---------- the scene host registry ----------

        [Fact]
        public void Host_HideAndShowGoToTheRegisteredHost_UntilItIsDestroyed()
        {
            var calls = new List<string>();
            object hostA = new object();
            object hostB = new object();
            Assert.False(ParsekWindowsHost.Hide("rewatch"));
            ParsekWindowsHost.Register(hostA, v => { calls.Add("A-hide-" + v); return true; },
                v => { calls.Add("A-show-" + v); return true; });
            ParsekWindowsHost.Register(hostB, v => { calls.Add("B-hide-" + v); return true; },
                v => { calls.Add("B-show-" + v); return true; });
            // The older host's destroy after the newer one registered leaves the newer one.
            ParsekWindowsHost.Unregister(hostA);
            Assert.True(ParsekWindowsHost.Hide("rewatch"));
            Assert.True(ParsekWindowsHost.Show("rewatch-refused"));
            ParsekWindowsHost.Unregister(hostB);
            Assert.False(ParsekWindowsHost.Show("x"));
            Assert.Equal(new[] { "B-hide-rewatch", "B-show-rewatch-refused" }, calls.ToArray());
        }

        // ---------- the scene hosts' wiring (source gate) ----------

        // catches: a host whose toolbar hide or menus key closes the windows without
        // remembering them, or whose show never reopens them.
        [Theory]
        [InlineData("ParsekFlight.cs", "FLIGHT")]
        [InlineData("ParsekKSC.cs", "SPACECENTER")]
        public void SceneHosts_RememberOnHide_AndRestoreOnShow(string host, string sceneToken)
        {
            // The menus key's press line names the scene the KEY lanes pin.
            Assert.Contains("ParsekToggleKeyInput.LogToggle(\"" + sceneToken + "\", wasShown, showUI);",
                SourceScanText.StripCSharpComments(File.ReadAllText(Path.Combine(SourceRoot(), "Controllers", host))));
            string src = SourceScanText.StripCommentsAndMaskLiterals(
                File.ReadAllText(Path.Combine(SourceRoot(), "Controllers", host)));
            // The toolbar's hide remembers before it closes.
            int remember = src.IndexOf("if (wasShown) ui?.RememberLayout(", StringComparison.Ordinal);
            int close = src.IndexOf("if (wasShown) ui?.CloseAllSubWindows(", StringComparison.Ordinal);
            Assert.True(remember >= 0 && close > remember, host + ": the toolbar hide must remember the layout first");
            // The toolbar's show reopens it; the menus key shows through the toolbar button.
            Assert.Contains("ui.RestoreRememberedLayout(", src);
            Assert.Contains("ShowParsekWindowsFromToolbar();", src.Replace("ShowParsekWindowsFromToolbar(),", "ShowParsekWindowsFromToolbar();"));
            Assert.Contains("HideParsekWindows(\"key\")", SourceScanText.StripCSharpComments(
                File.ReadAllText(Path.Combine(SourceRoot(), "Controllers", host))));
            Assert.Contains("ParsekWindowsHost.Register(this, HideParsekWindows, ShowParsekWindows);", src);
            Assert.Contains("ParsekWindowsHost.Unregister(this);", src);
        }

        private static void WithUi(Action<ParsekUI> body)
        {
            ParsekUI.ResetUiComplexityModeForTesting();
            var ui = ParsekWindowSet.BuildUI(UIMode.KSC);
            try
            {
                body(ui);
            }
            finally
            {
                ParsekUI.ResetUiComplexityModeForTesting();
                try { ui.Cleanup(); }
                catch (SecurityException) { }
                catch (MissingMethodException) { }
            }
        }

        private static string SourceRoot()
        {
            string dir = AppContext.BaseDirectory;
            for (int i = 0; i < 10 && !string.IsNullOrEmpty(dir); i++)
            {
                string candidate = Path.Combine(dir, "Source", "Parsek");
                if (Directory.Exists(candidate) && File.Exists(Path.Combine(candidate, "Parsek.csproj")))
                    return candidate;
                dir = Path.GetDirectoryName(dir);
            }
            throw new InvalidOperationException("repo root not found from " + AppContext.BaseDirectory);
        }
    }
}
