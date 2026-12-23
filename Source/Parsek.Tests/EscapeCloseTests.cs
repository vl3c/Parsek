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
    /// The Esc key for Parsek windows: the pure decision (<see cref="ParsekEscapeClose.Decide"/>),
    /// the window order it reads (<see cref="ParsekWindowFocus"/>), the close table every
    /// window must be in, and the main window's close-everything.
    /// </summary>
    [Collection("Sequential")]
    public class EscapeCloseTests : IDisposable
    {
        private readonly List<string> logLines = new List<string>();

        public EscapeCloseTests()
        {
            ParsekLog.TestSinkForTesting = line => logLines.Add(line);
            ParsekWindowFocus.ResetForTesting();
            ImguiTextFieldFocus.ResetForTesting();
        }

        public void Dispose()
        {
            ParsekWindowFocus.ResetForTesting();
            ImguiTextFieldFocus.ResetForTesting();
            ParsekLog.ResetTestOverrides();
        }

        private static EscapeCloseCandidate C(string name, long rank, bool main = false, string parent = null)
            => new EscapeCloseCandidate { Name = name, FocusRank = rank, IsMain = main, ParentName = parent };

        // ---------- Decide ----------

        [Fact]
        public void NoParsekWindow_LeavesEscToStock()
        {
            var d = ParsekEscapeClose.Decide(false, false, false, new List<EscapeCloseCandidate>());
            Assert.Equal(EscapeCloseOutcome.None, d.Outcome);
            Assert.False(d.Consumed);
            Assert.Equal("no-parsek-window", d.Reason);
        }

        [Fact]
        public void PauseMenuOrStockDialogOpen_LeavesEscToStock()
        {
            var open = new List<EscapeCloseCandidate> { C("main", 1, main: true), C("timeline", 2) };
            var pause = ParsekEscapeClose.Decide(true, false, false, open);
            Assert.Equal(EscapeCloseOutcome.None, pause.Outcome);
            Assert.Equal("pause-menu-open", pause.Reason);
            var dialog = ParsekEscapeClose.Decide(false, true, true, open);
            Assert.Equal(EscapeCloseOutcome.None, dialog.Outcome);
            Assert.Equal("stock-dialog-open", dialog.Reason);
        }

        [Fact]
        public void TextFieldFocused_OnlyLeavesTheField()
        {
            var open = new List<EscapeCloseCandidate> { C("main", 1, main: true), C("recordings", 2) };
            var d = ParsekEscapeClose.Decide(false, false, true, open);
            Assert.Equal(EscapeCloseOutcome.LeaveTextField, d.Outcome);
            Assert.True(d.Consumed);
            Assert.Equal(-1, d.Target);
        }

        [Fact]
        public void ClosesTheFrontWindowOnly()
        {
            var open = new List<EscapeCloseCandidate>
            {
                C("main", 1, main: true), C("timeline", 5), C("kerbals", 3),
            };
            var d = ParsekEscapeClose.Decide(false, false, false, open);
            Assert.Equal(EscapeCloseOutcome.CloseWindow, d.Outcome);
            Assert.Equal("timeline", open[d.Target].Name);
            Assert.Equal("front", d.Reason);
        }

        [Fact]
        public void MainInFront_ClosesEverything()
        {
            var open = new List<EscapeCloseCandidate>
            {
                C("main", 9, main: true), C("timeline", 5), C("kerbals", 3),
            };
            var d = ParsekEscapeClose.Decide(false, false, false, open);
            Assert.Equal(EscapeCloseOutcome.CloseAll, d.Outcome);
            Assert.Equal("main", open[d.Target].Name);
            Assert.Equal("main-in-front", d.Reason);
        }

        [Fact]
        public void MainLastWindowOpen_ClosesIt()
        {
            var open = new List<EscapeCloseCandidate> { C("main", 1, main: true) };
            var d = ParsekEscapeClose.Decide(false, false, false, open);
            Assert.Equal(EscapeCloseOutcome.CloseAll, d.Outcome);
            Assert.Equal("main-in-front", d.Reason);
        }

        [Fact]
        public void OpenPickerClosesBeforeItsWindow_EvenWhenTheWindowWasClickedLast()
        {
            var open = new List<EscapeCloseCandidate>
            {
                C("main", 1, main: true), C("logistics", 7), C("link-picker", 4, parent: "logistics"),
                C("timeline", 2),
            };
            var d = ParsekEscapeClose.Decide(false, false, false, open);
            Assert.Equal(EscapeCloseOutcome.CloseWindow, d.Outcome);
            Assert.Equal("link-picker", open[d.Target].Name);
            Assert.Equal("picker-of-front", d.Reason);
        }

        [Fact]
        public void PickerOfABackWindow_DoesNotJumpTheQueue()
        {
            var open = new List<EscapeCloseCandidate>
            {
                C("main", 1, main: true), C("logistics", 2), C("link-picker", 3, parent: "logistics"),
                C("settings", 8),
            };
            var d = ParsekEscapeClose.Decide(false, false, false, open);
            Assert.Equal("settings", open[d.Target].Name);
        }

        [Fact]
        public void PressesWalkTheStackDownToTheMainWindow()
        {
            // Three presses over main + two windows: front, next, then main (everything).
            var open = new List<EscapeCloseCandidate>
            {
                C("main", 1, main: true), C("kerbals", 2), C("timeline", 3),
            };
            var seen = new List<string>();
            for (int press = 0; press < 3; press++)
            {
                var d = ParsekEscapeClose.Decide(false, false, false, open);
                seen.Add(open[d.Target].Name + ":" + d.Outcome);
                open.RemoveAt(d.Target);
            }
            Assert.Equal(new[] { "timeline:CloseWindow", "kerbals:CloseWindow", "main:CloseAll" }, seen);
        }

        [Fact]
        public void TextFieldFocus_NeedsAFieldDrawnWithTheKeyboard()
        {
            // A stale keyboardControl with no field drawn on it is not a focused field.
            Assert.False(ImguiTextFieldFocus.IsFocused(77, 100));
            // A field drawn while the keyboard was elsewhere does not count either.
            ImguiTextFieldFocus.NoteTextFieldDrawn(55, 77, 100);
            Assert.False(ImguiTextFieldFocus.IsFocused(77, 101));
            // The field holding the keyboard, drawn last frame: focused.
            ImguiTextFieldFocus.NoteTextFieldDrawn(77, 77, 100);
            Assert.True(ImguiTextFieldFocus.IsFocused(77, 101));
            Assert.True(ImguiTextFieldFocus.IsFocused(77, 100 + ImguiTextFieldFocus.MaxFrameAge));
            // It stopped drawing (the rename ended, the window closed): stale again.
            Assert.False(ImguiTextFieldFocus.IsFocused(77, 101 + ImguiTextFieldFocus.MaxFrameAge));
            // The keyboard moved off it, or was cleared.
            Assert.False(ImguiTextFieldFocus.IsFocused(78, 101));
            Assert.False(ImguiTextFieldFocus.IsFocused(0, 101));
            // id 0 is never a field.
            ImguiTextFieldFocus.NoteTextFieldDrawn(0, 0, 200);
            Assert.False(ImguiTextFieldFocus.IsFocused(0, 200));
        }

        [Fact]
        public void FormatOpenList_FrontFirst()
        {
            var open = new List<EscapeCloseCandidate> { C("main", 1, main: true), C("timeline", 3), C("kerbals", 2) };
            Assert.Equal("timeline,kerbals,main", ParsekEscapeClose.FormatOpenList(open));
            Assert.Equal("none", ParsekEscapeClose.FormatOpenList(new List<EscapeCloseCandidate>()));
        }

        // ---------- window order ----------

        [Fact]
        public void AWindowThatAppears_GoesToTheFront_ARedrawDoesNot()
        {
            ParsekWindowFocus.NoteDrawn(10, 100);
            ParsekWindowFocus.NoteDrawn(20, 100);
            Assert.True(ParsekWindowFocus.RankOf(20) > ParsekWindowFocus.RankOf(10));
            // Every frame both redraw: the order holds.
            ParsekWindowFocus.NoteDrawn(10, 101);
            ParsekWindowFocus.NoteDrawn(20, 101);
            Assert.True(ParsekWindowFocus.RankOf(20) > ParsekWindowFocus.RankOf(10));
            // 10 is closed for a while (20 keeps drawing), then reopened: it comes back
            // in front.
            for (int f = 102; f <= 110; f++)
                ParsekWindowFocus.NoteDrawn(20, f);
            ParsekWindowFocus.NoteDrawn(10, 110);
            Assert.True(ParsekWindowFocus.RankOf(10) > ParsekWindowFocus.RankOf(20));
            Assert.Equal(-1, ParsekWindowFocus.RankOf(30));
        }

        [Fact]
        public void TheWholeLayerComingBack_KeepsTheOrder()
        {
            // Kerbals (10) opened, then Settings (20), then the player clicked Kerbals.
            ParsekWindowFocus.NoteDrawn(10, 100);
            ParsekWindowFocus.NoteDrawn(20, 101);
            ParsekWindowFocus.BringToFront(10);
            ParsekWindowFocus.NoteDrawn(10, 102);
            ParsekWindowFocus.NoteDrawn(20, 102);
            // The pause menu hides every Parsek window for a while; they come back in
            // draw order (Kerbals first), but the click order holds.
            ParsekWindowFocus.NoteDrawn(10, 200);
            ParsekWindowFocus.NoteDrawn(20, 200);
            Assert.True(ParsekWindowFocus.RankOf(10) > ParsekWindowFocus.RankOf(20));
            // A window seen for the first time in the comeback frame still goes in front.
            ParsekWindowFocus.NoteDrawn(30, 200);
            Assert.True(ParsekWindowFocus.RankOf(30) > ParsekWindowFocus.RankOf(10));
            // One window closed and reopened while the others stayed: it goes in front.
            for (int f = 201; f <= 210; f++)
            {
                ParsekWindowFocus.NoteDrawn(10, f);
                ParsekWindowFocus.NoteDrawn(30, f);
            }
            ParsekWindowFocus.NoteDrawn(20, 210);
            Assert.True(ParsekWindowFocus.RankOf(20) > ParsekWindowFocus.RankOf(30));
        }

        [Fact]
        public void WasDrawnRecently_AgesOutAfterTheOpenWindow()
        {
            ParsekWindowFocus.NoteDrawn(10, 100);
            Assert.True(ParsekWindowFocus.WasDrawnRecently(10, 100));
            Assert.True(ParsekWindowFocus.WasDrawnRecently(10, 100 + ParsekWindowFocus.OpenMaxFrameAge));
            Assert.False(ParsekWindowFocus.WasDrawnRecently(10, 101 + ParsekWindowFocus.OpenMaxFrameAge));
            Assert.False(ParsekWindowFocus.WasDrawnRecently(99, 100));
        }

        [Fact]
        public void APress_RaisesTheFrontMostWindowUnderIt_Once()
        {
            ParsekWindowFocus.NoteDrawn(10, 100);
            ParsekWindowFocus.NoteDrawn(20, 100);
            ParsekWindowFocus.NoteDrawn(30, 100);
            // A press where 10 and 20 overlap: 20 is the one in front there, so 20 rises
            // above 30 too; 10 stays behind.
            int? raised = ParsekWindowFocus.NoteMouseDown(new Vector2(5f, 5f), 101, new List<int> { 10, 20 });
            Assert.Equal(20, raised);
            Assert.True(ParsekWindowFocus.RankOf(20) > ParsekWindowFocus.RankOf(30));
            long rank20 = ParsekWindowFocus.RankOf(20);
            // The same press seen by the next window call is not handled twice.
            Assert.Null(ParsekWindowFocus.NoteMouseDown(new Vector2(5f, 5f), 101, new List<int> { 10, 20 }));
            Assert.Equal(rank20, ParsekWindowFocus.RankOf(20));
            // A press on 10 alone raises it.
            Assert.Equal(10, ParsekWindowFocus.NoteMouseDown(new Vector2(1f, 1f), 102, new List<int> { 10 }));
            Assert.True(ParsekWindowFocus.RankOf(10) > ParsekWindowFocus.RankOf(20));
            // A press on no Parsek window raises nothing.
            Assert.Null(ParsekWindowFocus.NoteMouseDown(new Vector2(900f, 900f), 103, new List<int>()));
        }

        [Fact]
        public void CollectOpen_KeepsOpenAndDrawnRowsWithTheirRanks()
        {
            bool aOpen = true, bOpen = true, cOpen = false;
            var table = new List<EscClosableWindow>
            {
                new EscClosableWindow("a", () => 1, () => aOpen, () => aOpen = false, isMain: true),
                new EscClosableWindow("b", () => 2, () => bOpen, () => bOpen = false),
                new EscClosableWindow("c", () => 3, () => cOpen, () => cOpen = false),
                new EscClosableWindow("d", () => 4, () => true, () => { }), // open but never drawn
            };
            ParsekWindowFocus.NoteDrawn(1, 50);
            ParsekWindowFocus.NoteDrawn(2, 50);
            ParsekWindowFocus.NoteDrawn(3, 50);
            var rows = new List<EscClosableWindow>();
            var open = ParsekEscapeClose.CollectOpen(table, 51, rows);
            Assert.Equal(new[] { "a", "b" }, open.Select(o => o.Name).ToArray());
            Assert.Equal(new[] { "a", "b" }, rows.Select(r => r.Name).ToArray());
            Assert.True(open[0].IsMain);
            Assert.True(open[1].FocusRank > open[0].FocusRank);

            var d = ParsekEscapeClose.Decide(false, false, false, open);
            rows[d.Target].Close();
            Assert.False(bOpen);
            Assert.True(aOpen);
        }

        // ---------- the close table ----------

        [Fact]
        public void CloseTable_HasEverySubWindowAndPicker_WithItsDrawnId()
        {
            WithUi(ui =>
            {
                ui.MainWindowId = () => 4242;
                List<EscClosableWindow> table = ui.BuildEscClosableWindows(null);
                var byName = table.ToDictionary(w => w.Name, w => w.WindowId());
                var expected = new Dictionary<string, int>
                {
                    { "main", 4242 },
                    { "recordings", RecordingsTableUI.WindowIdKey.GetHashCode() },
                    { "timeline", TimelineWindowUI.WindowIdKey.GetHashCode() },
                    { "kerbals", KerbalsWindowUI.WindowIdKey.GetHashCode() },
                    { "logistics", LogisticsWindowUI.WindowIdKey.GetHashCode() },
                    { "link-picker", LogisticsWindowUI.LinkPickerWindowIdKey.GetHashCode() },
                    { "mission-log", StructureListWindowUI.WindowIdKey.GetHashCode() },
                    { "route-history", StructureListWindowUI.RouteHistoryWindowIdKey.GetHashCode() },
                    { "profile", MissionProfileWindowUI.WindowIdKey.GetHashCode() },
                    { "route-trim", RouteTrimWindowUI.WindowIdKey.GetHashCode() },
                    { "space-race", SpaceRaceWindowUI.WindowIdKey.GetHashCode() },
                    { "settings", SettingsWindowUI.WindowIdKey.GetHashCode() },
                    { "spawn-control", SpawnControlUI.WindowIdKey.GetHashCode() },
                    { "test-runner", TestRunnerUI.WindowIdKey.GetHashCode() },
                };
                Assert.Equal(expected.OrderBy(k => k.Key), byName.OrderBy(k => k.Key));
                Assert.True(table.Single(w => w.Name == "main").IsMain);
                Assert.Equal("logistics", table.Single(w => w.Name == "link-picker").ParentName);
                Assert.Equal(1, table.Count(w => w.IsMain));
            });
        }

        [Fact]
        public void CloseTable_NoMainRowUntilTheHostWiresItsId()
        {
            WithUi(ui =>
            {
                Assert.DoesNotContain(ui.BuildEscClosableWindows(null), w => w.IsMain);
            });
        }

        [Fact]
        public void ClosingTheMainWindow_ClosesEverySubWindow()
        {
            WithUi(ui =>
            {
                var set = ParsekWindowSet.Of(ui);
                set.GetKerbalsUI().IsOpen = true;
                set.GetSettingsWindowUI().IsOpen = true;
                set.GetSpawnControlUI().IsOpen = true;
                set.GetStructureListUI().IsOpen = true;
                int mainCloses = 0;
                ui.CloseMainWindow = () => mainCloses++;

                ui.CloseAllWindows("button");

                Assert.False(set.GetKerbalsUI().IsOpen);
                Assert.False(set.GetSettingsWindowUI().IsOpen);
                Assert.False(set.GetSpawnControlUI().IsOpen);
                Assert.False(set.GetStructureListUI().IsOpen);
                Assert.Equal(1, mainCloses);
                Assert.Contains(logLines, l => l.Contains("[UI]")
                    && l.Contains("Main window closed with every Parsek window: via=button closed=4"));
            });
        }

        /// <summary>
        /// Every file under Source/Parsek/UI that draws a window through
        /// <c>ParsekUiScale.Window</c>. A new window file reds this until it has an Esc row
        /// (add it to the table in ParsekWindowSet, then here).
        /// </summary>
        [Fact]
        public void EveryUiWindowFile_HasAnEscRow()
        {
            string uiDir = Path.Combine(SourceRoot(), "UI");
            var drawing = Directory.GetFiles(uiDir, "*.cs", SearchOption.AllDirectories)
                .Where(f => SourceScanText.HoldsAny(SourceTextCache.ReadAllText(f), "ParsekUiScale.Window(")
                    && SourceScanText.StripCommentsAndMaskLiterals(SourceTextCache.ReadAllText(f))
                        .Contains("ParsekUiScale.Window("))
                .Select(f => Path.GetFileName(f))
                .OrderBy(f => f, StringComparer.Ordinal)
                .ToArray();
            Assert.Equal(new[]
            {
                "KerbalsWindowUI.cs",             // kerbals
                "LogTableWindowFrame.cs",         // mission-log, route-history, profile, route-trim, space-race
                "LogisticsWindowUI.LinkPicker.cs", // link-picker
                "LogisticsWindowUI.cs",           // logistics
                "RecordingsTableUI.cs",           // recordings
                "SettingsWindowUI.cs",            // settings
                "SpawnControlUI.cs",              // spawn-control
                "TestRunnerUI.cs",                // test-runner
                "TimelineWindowUI.cs",            // timeline
            }, drawing);
        }

        [Fact]
        public void ScenesHostsWireTheMainIdAndTheToolbarCloseAll()
        {
            foreach (string host in new[] { "ParsekFlight.cs", "ParsekKSC.cs" })
            {
                string src = SourceScanText.StripCommentsAndMaskLiterals(
                    File.ReadAllText(Path.Combine(SourceRoot(), "Controllers", host)));
                Assert.Contains("ui.MainWindowId = GetInstanceID;", src);
                Assert.Contains("ui?.CloseAllSubWindows(", src);
                // The router is driven from the stock Esc readers' prefixes, never from a
                // host: a host call would put it in the ParsekUI / host reference cycle.
                Assert.DoesNotContain("ParsekEscapeRouter", src);
            }
        }

        [Fact]
        public void WindowOrderOpenAge_MatchesTheDrawnRectAge()
        {
            Assert.Equal(ParsekUiScale.DrawnWindowRectMaxFrameAge, ParsekWindowFocus.OpenMaxFrameAge);
        }

        [Fact]
        public void TheEscPatches_ReportAPlayerFeature()
        {
            Assert.Equal("Esc closing Parsek windows",
                StartupNotices.PatchFeatureFor("PauseMenuEscapeSwallowPatch"));
            Assert.Equal("Esc closing Parsek windows",
                StartupNotices.PatchFeatureFor("SpaceCenterEscapeSwallowPatch"));
            Assert.Equal("Esc closing Parsek windows",
                StartupNotices.PatchFeatureFor("ImguiTextFieldFocusPatch"));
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
