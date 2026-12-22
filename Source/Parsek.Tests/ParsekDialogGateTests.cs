using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Xunit;

namespace Parsek.Tests
{
    /// <summary>
    /// <see cref="ParsekDialogGate"/>: the Parsek windows (IMGUI) step aside while a Parsek
    /// dialog (a stock uGUI popup, which IMGUI always paints over) stands. Pure decision,
    /// the once-per-frame answer and its two log lines, and the wiring in both window
    /// hosts.
    /// </summary>
    [Collection("Sequential")]
    public class ParsekDialogGateTests : IDisposable
    {
        private readonly List<string> logLines = new List<string>();
        private int frame = 100;
        private IList<string> open;

        public ParsekDialogGateTests()
        {
            ParsekDialogGate.ResetForTesting();
            ParsekLog.ResetTestOverrides();
            ParsekLog.TestSinkForTesting = line => logLines.Add(line);
            ParsekDialogGate.FrameProbeForTesting = () => frame;
            ParsekDialogGate.OpenPopupNamesProbeForTesting = () => open;
        }

        public void Dispose()
        {
            ParsekDialogGate.ResetForTesting();
            ParsekLog.ResetTestOverrides();
        }

        [Theory]
        [InlineData("ParsekRewindConfirm", true)]
        [InlineData("ParsekMerge", true)]
        [InlineData("ParsekResourceBlock", true)]
        [InlineData("ParsekFlightGhostMarkerMenu", false)]
        [InlineData("ParsekGhostIconMenu", false)]
        [InlineData("ParsekTrackingStationGhostMenu", false)]
        [InlineData("StockRevertDialog", false)]
        [InlineData("parsekLowercase", false)]
        [InlineData("", false)]
        [InlineData(null, false)]
        public void HidesParsekWindows_OnlyForParsekDialogsThatAreNotCursorMenus(string name, bool hides)
        {
            Assert.Equal(hides, ParsekDialogGate.HidesParsekWindows(name));
        }

        [Fact]
        public void FindHidingDialog_SkipsStockPopupsAndMenus_AndFindsTheParsekDialog()
        {
            Assert.Null(ParsekDialogGate.FindHidingDialog(null));
            Assert.Null(ParsekDialogGate.FindHidingDialog(new List<string>()));
            Assert.Null(ParsekDialogGate.FindHidingDialog(
                new List<string> { "SomeStockDialog", "ParsekFlightGhostMarkerMenu", null }));
            Assert.Equal("ParsekRewindConfirm", ParsekDialogGate.FindHidingDialog(
                new List<string> { "SomeStockDialog", null, "ParsekRewindConfirm" }));
        }

        [Fact]
        public void IsParsekDialogOpen_FollowsThePopupList_AndLogsEachChangeOnce()
        {
            open = null;
            Assert.False(ParsekDialogGate.IsParsekDialogOpen());
            Assert.Empty(logLines);

            frame++;
            open = new List<string> { "ParsekRewindConfirm" };
            Assert.True(ParsekDialogGate.IsParsekDialogOpen());
            frame++;
            Assert.True(ParsekDialogGate.IsParsekDialogOpen());

            frame++;
            open = null;
            Assert.False(ParsekDialogGate.IsParsekDialogOpen());
            frame++;
            Assert.False(ParsekDialogGate.IsParsekDialogOpen());

            Assert.Equal(2, logLines.Count);
            Assert.Contains("[UI]", logLines[0]);
            Assert.Contains("Parsek windows hidden while a Parsek dialog is open: dialog=ParsekRewindConfirm", logLines[0]);
            Assert.Contains("[UI]", logLines[1]);
            Assert.Contains("Parsek windows shown again: dialog closed=ParsekRewindConfirm", logLines[1]);
        }

        [Fact]
        public void IsParsekDialogOpen_AnswersOncePerFrame_SoLayoutAndRepaintAgree()
        {
            open = null;
            Assert.False(ParsekDialogGate.IsParsekDialogOpen());
            // A dialog spawned later in the same frame (a button press inside a window)
            // does not flip the answer until the next frame.
            open = new List<string> { "ParsekRewindConfirm" };
            Assert.False(ParsekDialogGate.IsParsekDialogOpen());
            frame++;
            Assert.True(ParsekDialogGate.IsParsekDialogOpen());
        }

        [Fact]
        public void IsParsekDialogOpen_ACursorMenuOrAStockPopupLeavesTheWindowsDrawn()
        {
            open = new List<string> { "ParsekFlightGhostMarkerMenu", "SomeStockDialog" };
            Assert.False(ParsekDialogGate.IsParsekDialogOpen());
            Assert.Empty(logLines);
        }

        [Fact]
        public void IsParsekDialogOpen_LiveScanFailureUnderXunit_DegradesToClosed()
        {
            // No probe: the live PopupDialog scan runs, and with no KSP runtime it must
            // answer "no dialog" rather than throw out of OnGUI.
            ParsekDialogGate.OpenPopupNamesProbeForTesting = null;
            Assert.False(ParsekDialogGate.IsParsekDialogOpen());
        }

        [Fact]
        public void TestCommandPrefixCheck_IsTheGatesOwn()
        {
            Assert.Equal(ParsekDialogGate.ParsekDialogNamePrefix,
                Parsek.TestCommands.TestCommandUiDialog.ParsekDialogNamePrefix);
            Assert.True(Parsek.TestCommands.TestCommandUiDialog.IsParsekDialogName("ParsekX"));
            Assert.False(Parsek.TestCommands.TestCommandUiDialog.IsParsekDialogName("GhostIconMenu"));
        }

        // catches: a cursor-menu name that no spawn site uses any more (the menu renamed,
        // so it would start hiding every window), or a typo in the exempt list.
        [Fact]
        public void EveryCursorMenuName_IsALiveSpawnSiteName()
        {
            string sourceRoot = Path.Combine(
                ParsekDialogNamePrefixSourceGateTests.ResolveRepoRoot(), "Source", "Parsek");
            var spawned = new HashSet<string>(StringComparer.Ordinal);
            foreach (string path in ParsekDialogNamePrefixSourceGateTests.EnumerateSourceFiles(sourceRoot))
            {
                // Production spawn sites only: the in-game test raises a probe under a
                // menu name, which must not keep this check green after a rename.
                string rel = path.Substring(sourceRoot.Length).Replace('\\', '/');
                if (rel.Contains("/InGameTests/") || rel.Contains("/TestCommands/"))
                    continue;
                foreach (var site in ParsekDialogNamePrefixSourceGateTests.FindDialogSites(SourceTextCache.ReadAllText(path)))
                {
                    if (site.Name != null) spawned.Add(site.Name);
                }
            }
            Assert.True(spawned.Count >= 15, "the dialog-site parse found only " + spawned.Count + " names");
            foreach (string menu in ParsekDialogGate.CursorMenuDialogNames)
                Assert.True(spawned.Contains(menu), "cursor-menu name with no spawn site: " + menu);
            // The confirm that started this (it drew behind the Timeline window) hides them.
            Assert.Contains("ParsekRewindConfirm", spawned);
            Assert.True(ParsekDialogGate.HidesParsekWindows("ParsekRewindConfirm"));
        }

        // catches: a window host that stops asking the gate, or asks it after drawing.
        [Fact]
        public void BothWindowHosts_SkipTheirWindowsWhileAParsekDialogStands()
        {
            string root = Path.Combine(
                ParsekDialogNamePrefixSourceGateTests.ResolveRepoRoot(), "Source", "Parsek", "Controllers");

            string flight = OnGuiBody(SourceScanText.StripCSharpComments(SourceTextCache.ReadAllText(Path.Combine(root, "ParsekFlight.cs"))));
            int gate = flight.IndexOf("bool parsekDialogOpen = ParsekDialogGate.IsParsekDialogOpen();", StringComparison.Ordinal);
            int overlay = flight.IndexOf("if (watchMode.IsWatchingGhost && !parsekDialogOpen)", StringComparison.Ordinal);
            int release = flight.IndexOf("ReleaseWatchOverlayInput(\"parsek-dialog\")", StringComparison.Ordinal);
            int windows = flight.IndexOf("if (showUI && !parsekDialogOpen)", StringComparison.Ordinal);
            int draw = flight.IndexOf("DrawFlightWindows();", StringComparison.Ordinal);
            Assert.True(gate >= 0, "ParsekFlight.OnGUI does not ask ParsekDialogGate");
            Assert.True(overlay > gate && release > overlay, "the Watching box must step aside (and free its input) under a Parsek dialog");
            Assert.True(windows > gate && draw > windows, "the flight windows must step aside under a Parsek dialog");

            string ksc = OnGuiBody(SourceTextCache.ReadAllText(Path.Combine(root, "ParsekKSC.cs")));
            int sweep = ksc.IndexOf("ParsekUiScale.SweepStaleLocks()", StringComparison.Ordinal);
            int kscGate = ksc.IndexOf("if (ParsekDialogGate.IsParsekDialogOpen())", StringComparison.Ordinal);
            int kscReturn = ksc.IndexOf("return;", kscGate, StringComparison.Ordinal);
            int kscDraw = ksc.IndexOf("DrawKscWindows();", StringComparison.Ordinal);
            Assert.True(kscGate > sweep && sweep >= 0, "ParsekKSC.OnGUI must sweep the window locks before the dialog gate");
            Assert.True(kscReturn > kscGate && kscDraw > kscReturn, "the KSC windows must step aside under a Parsek dialog");
        }

        private static string OnGuiBody(string src)
        {
            int start = src.IndexOf("void OnGUI()", StringComparison.Ordinal);
            Assert.True(start >= 0, "no OnGUI");
            int open = src.IndexOf('{', start);
            int depth = 0;
            for (int i = open; i < src.Length; i++)
            {
                if (src[i] == '{') depth++;
                else if (src[i] == '}' && --depth == 0)
                    return src.Substring(open, i - open + 1);
            }
            return src.Substring(open);
        }
    }
}
