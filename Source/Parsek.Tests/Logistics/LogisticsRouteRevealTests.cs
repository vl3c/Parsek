using System;
using System.Collections.Generic;
using System.Security;
using Parsek;
using Parsek.Logistics;
using Xunit;

namespace Parsek.Tests.Logistics
{
    /// <summary>
    /// The Missions tab's Route button lands on <see cref="LogisticsWindowUI.RevealRoute"/>:
    /// it opens the Logistics window on the route, its section and row expanded, and leaves
    /// the scroll to the draw. These cells pin the part a headless test can reach (the
    /// open, the recorded target, the Layout-pass expansion) and the Missions-side wiring.
    /// </summary>
    [Collection("Sequential")]
    public class LogisticsRouteRevealTests : IDisposable
    {
        private readonly List<string> logLines = new List<string>();

        public LogisticsRouteRevealTests()
        {
            RouteStore.ResetForTesting();
            ParsekLog.TestSinkForTesting = line => logLines.Add(line);
        }

        public void Dispose()
        {
            ParsekLog.ResetTestOverrides();
            RouteStore.ResetForTesting();
        }

        private static Route AddRoute(string id, RouteStatus status)
        {
            var route = new Route
            {
                Id = id,
                Name = "Fuel Transporter " + id,
                Status = status,
                CreatedUT = 0.0,
                NextDispatchUT = double.MaxValue,
                RecordingIds = new List<string>(),
                SourceRefs = new List<RouteSourceRef>(),
                Stops = new List<RouteStop> { new RouteStop() },
            };
            RouteStore.AddRoute(route);
            return route;
        }

        private static void WithWindow(Action<LogisticsWindowUI> body)
        {
            var ui = ParsekWindowSet.BuildUI(UIMode.KSC);
            try
            {
                body(ParsekWindowSet.Of(ui).GetLogisticsUI());
            }
            finally
            {
                try { ui.Cleanup(); }
                catch (SecurityException) { }
                catch (MissingMethodException) { }
            }
        }

        // catches: the press not opening the window, or expanding at once from the click
        // handler (which would split a frame's Layout and Repaint) instead of queueing.
        [Fact]
        public void RevealOpensTheWindowAndQueuesTheRoute()
        {
            AddRoute("r1", RouteStatus.Active);
            WithWindow(w =>
            {
                Assert.False(w.IsOpen);
                w.RevealRoute("r1");
                Assert.True(w.IsOpen);
                Assert.Equal("r1", w.PendingRevealRouteIdForTesting);
                Assert.True(w.PendingRevealExpandForTesting);
                Assert.False(w.IsRouteRowExpandedForTesting("r1"));
            });
            Assert.Contains(logLines, l => l.Contains("[UI]") && l.Contains("Logistics reveal requested")
                && l.Contains("id=r1"));
        }

        // catches: a route in a collapsed section staying hidden, the wrong section opening,
        // or the row not expanding.
        [Fact]
        public void ExpansionOpensThePausedSectionAndTheRow()
        {
            AddRoute("r2", RouteStatus.Paused);
            WithWindow(w =>
            {
                string paused = LogisticsRoutePresentation.PausedSectionName;
                string active = LogisticsRoutePresentation.ActiveSectionName;
                w.ToggleSectionForTesting(paused);
                w.ToggleSectionForTesting(active);
                Assert.True(w.IsSectionCollapsedForTesting(paused));

                w.RevealRoute("r2");
                w.ApplyPendingRevealExpansionForTesting();

                Assert.False(w.IsSectionCollapsedForTesting(paused));
                Assert.True(w.IsSectionCollapsedForTesting(active));
                Assert.True(w.IsRouteRowExpandedForTesting("r2"));
                Assert.False(w.PendingRevealExpandForTesting);
                // The scroll still waits for the draw to measure the row.
                Assert.Equal("r2", w.PendingRevealRouteIdForTesting);
            });
        }

        // catches: an already open row being folded by the reveal (a toggle, not a set).
        [Fact]
        public void ExpansionNeverFoldsAnOpenRow()
        {
            AddRoute("r3", RouteStatus.Active);
            WithWindow(w =>
            {
                w.RevealRoute("r3");
                w.ApplyPendingRevealExpansionForTesting();
                w.RevealRoute("r3");
                w.ApplyPendingRevealExpansionForTesting();
                Assert.True(w.IsRouteRowExpandedForTesting("r3"));
                Assert.False(w.IsSectionCollapsedForTesting(LogisticsRoutePresentation.ActiveSectionName));
            });
        }

        // catches: an unknown route dangling a pending target, or failing silently.
        [Fact]
        public void UnknownRouteOpensTheWindowUnscrolledWithAWarn()
        {
            AddRoute("r4", RouteStatus.Active);
            WithWindow(w =>
            {
                w.RevealRoute("r4");
                w.RevealRoute("missing");
                Assert.True(w.IsOpen);
                Assert.Null(w.PendingRevealRouteIdForTesting);
                Assert.False(w.PendingRevealExpandForTesting);

                w.RevealRoute(null);
                Assert.Null(w.PendingRevealRouteIdForTesting);
            });
            Assert.Contains(logLines, l => l.Contains("[WARN]") && l.Contains("Logistics reveal: route missing not found"));
        }

        // catches: the Missions button calling something other than the reveal, or the reveal
        // hooks (expansion on Layout, scroll before the scroll view, row capture) unwired.
        [Fact]
        public void TheMissionsRouteButtonAndTheDrawHooksAreWired()
        {
            string missions = SourceScanText.StripCSharpComments(SourceScanText.NormalizeLineEndings(MissionsWindowUISourceFiles.ReadAll(SourceDir())));
            int at = missions.IndexOf("private void DrawMissionRouteButton(", StringComparison.Ordinal);
            Assert.True(at >= 0, "DrawMissionRouteButton not found");
            string body = missions.Substring(at, missions.IndexOf("\n        }\n", at, StringComparison.Ordinal) - at);
            Assert.Contains("GetLogisticsUI().RevealRoute(bindingRoute.Id)", body);
            Assert.Contains("RouteButtonLabel", body);
            Assert.Contains("GUILayout.Width(LoopGridColumnCWidth)", body);
            Assert.DoesNotContain("DrawLoopedByRouteLabel", missions);

            string logistics = SourceScanText.StripCSharpComments(SourceScanText.NormalizeLineEndings(LogisticsWindowUISourceFiles.ReadAll(SourceDir())));
            int layout = logistics.IndexOf("ApplyPendingRevealExpansion();", StringComparison.Ordinal);
            int scroll = logistics.IndexOf("ApplyPendingRevealScroll();", StringComparison.Ordinal);
            int view = logistics.IndexOf("scrollPos = GUILayout.BeginScrollView(scrollPos, GUILayout.ExpandHeight(true));",
                StringComparison.Ordinal);
            Assert.True(layout >= 0 && scroll > layout && view > scroll,
                "the reveal must expand on Layout and scroll before the scroll view opens");
            Assert.Contains("GUILayout.EndHorizontal();\n            CaptureRevealRow(route);", logistics);
        }

        private static string SourceDir()
        {
            return System.IO.Path.Combine(AppDomain.CurrentDomain.BaseDirectory,
                "..", "..", "..", "..", "..", "Source", "Parsek", "UI");
        }
    }
}
