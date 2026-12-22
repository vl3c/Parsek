using System.IO;
using System.Text.RegularExpressions;
using Parsek.TestCommands;
using Xunit;

namespace Parsek.Tests
{
    /// <summary>
    /// The seam ops that drive the ghost icon menu (the menu a left click on a ghost map
    /// vessel's stock icon opens, <c>GhostIconClickPatch</c>): <c>FarWatch op=iconmenu</c> opens
    /// it through the icon's own click (<c>OrbitRendererBase.objectNode_OnClick</c>, so the
    /// Harmony prefix runs), <c>op=iconwatch</c> presses its Watch entry through the live
    /// button's callback (lane FW-36). The pure halves, and the source wiring that keeps the
    /// seam on the player's path.
    /// </summary>
    public class FlightGhostIconMenuSeamTests
    {
        [Theory]
        [InlineData("2", null, null, 2)]
        [InlineData(null, "t", null, -1)]
        [InlineData(null, null, "rec-a", -1)]
        public void Parse_IconMenu_TakesOneTarget(string index, string tree, string rec, int expectedIndex)
        {
            Assert.Null(TestCommandFarWatch.TryParseArgs("iconmenu", index, tree, null, null, rec, null,
                out TestCommandFarWatch.Args a));
            Assert.Equal(FarWatchOp.IconMenu, a.Op);
            Assert.Equal(expectedIndex, a.Index);
            Assert.Equal(tree, a.Tree);
            Assert.Equal(rec, a.Rec);
        }

        [Theory]
        [InlineData(null, null, null, null, null, null, "target-missing")]
        [InlineData("1", "t", null, null, null, null, "target-ambiguous")]
        [InlineData("x", null, null, null, null, null, "index-invalid")]
        [InlineData("1", null, null, "follow", null, null, "marker-arg-unread")]
        [InlineData("1", null, null, null, "map", null, "marker-arg-unread")]
        [InlineData("1", null, null, null, null, "5", "marker-arg-unread")]
        public void Parse_IconMenu_Refusals(string index, string tree, string rec, string mode, string via,
            string dt, string expected)
        {
            Assert.Equal(expected, TestCommandFarWatch.TryParseArgs("iconmenu", index, tree, mode, via, rec, dt, out _));
        }

        [Theory]
        [InlineData(null, null, null, null, null)]
        [InlineData("1", null, null, null, "marker-arg-unread")]
        [InlineData(null, "t", null, null, "marker-arg-unread")]
        [InlineData(null, null, "r", null, "marker-arg-unread")]
        [InlineData(null, null, null, "hold", "marker-arg-unread")]
        public void Parse_IconWatch_TakesNothing(string index, string tree, string rec, string mode, string expected)
        {
            Assert.Equal(expected, TestCommandFarWatch.TryParseArgs("iconwatch", index, tree, mode, null, rec, null,
                out TestCommandFarWatch.Args a));
            if (expected == null)
                Assert.Equal(FarWatchOp.IconWatch, a.Op);
        }

        [Fact]
        public void Parse_IconOps_ReadNoPauseMenuKeys()
        {
            Assert.Equal("pausemenu-arg-unread", TestCommandFarWatch.TryParseArgs(
                "iconwatch", null, null, null, null, null, null, "save", null, out _));
        }

        [Fact]
        public void OpTable_NamesTheIconOps()
        {
            Assert.Contains("iconmenu", TestCommandFarWatch.OpValues);
            Assert.Contains("iconwatch", TestCommandFarWatch.OpValues);
        }

        [Theory]
        [InlineData(true, "Watch", "", null)]
        [InlineData(true, "Stop Watching", null, null)]
        [InlineData(false, "Watch", "Too far", "icon-entry-refused:Too far")]
        [InlineData(false, "Watch (Inactive)", "", "icon-entry-refused:Watch (Inactive)")]
        [InlineData(false, null, null, "icon-entry-refused:(none)")]
        public void IconEntryRefusal_OnlyAnEnabledEntryIsPressed(bool enabled, string label, string reason, string expected)
        {
            Assert.Equal(expected, TestCommandFarWatch.IconEntryRefusal(enabled, label, reason));
        }

        // ------------------------------------------------------------ the source wiring

        private static string ReadSource(params string[] parts)
        {
            string path = Path.Combine(ResolveRepoRoot(), Path.Combine(parts));
            Assert.True(File.Exists(path), "source moved: " + path);
            return SourceScanText.StripCSharpComments(SourceTextCache.ReadAllText(path)).Replace("\r\n", "\n");
        }

        private static string ResolveRepoRoot()
        {
            string dir = System.AppContext.BaseDirectory;
            for (int i = 0; i < 10 && !string.IsNullOrEmpty(dir); i++)
            {
                if (Directory.Exists(Path.Combine(dir, "scripts"))
                    && Directory.Exists(Path.Combine(dir, "Source")))
                    return dir;
                dir = Path.GetDirectoryName(dir);
            }
            throw new System.InvalidOperationException(
                "Could not locate repo root from " + System.AppContext.BaseDirectory);
        }

        [Fact]
        public void IconMenuOp_ClicksThroughTheStockIconHandler()
        {
            // The open goes through the patched stock click with the left button, never
            // straight to OpenGhostIconMenu, so the prefix's own gates decide.
            string src = ReadSource("Source", "Parsek", "TestCommands", "ParsekTestCommandAddon.FarWatch.cs");
            Assert.Contains("AccessTools.Method(typeof(OrbitRendererBase), \"objectNode_OnClick\")", src);
            Assert.Contains("OrbitRendererObjectNodeOnClickMethod.Invoke(renderer, new object[] { null, Mouse.Buttons.Left })", src);
            Match open = Regex.Match(src, @"private void FarWatchOpenIconMenu\(.*?\n        }\n", RegexOptions.Singleline);
            Assert.True(open.Success);
            Assert.DoesNotContain("OpenGhostIconMenu(", open.Value);
        }

        [Fact]
        public void IconWatchOp_PressesTheMenusOwnWatchButton()
        {
            string patch = ReadSource("Source", "Parsek", "Patches", "GhostVesselLoadPatch.cs");
            // The menu records its own Watch entry and index where it builds them.
            Assert.Contains("currentGhostMenuWatchButton = watchButton;", patch);
            Assert.Contains("currentGhostMenuRecordingIndex = recIndex;", patch);
            Assert.Contains("source: \"icon menu\"", patch);
            string src = ReadSource("Source", "Parsek", "TestCommands", "ParsekTestCommandAddon.FarWatch.cs");
            Match press = Regex.Match(src, @"private void FarWatchPressIconWatch\(.*?\n        }\n", RegexOptions.Singleline);
            Assert.True(press.Success);
            Assert.Contains("GhostIconClickPatch.CurrentGhostMenuWatchButton", src);
            Assert.Contains("DialogGuiButtonOptionSelectedMethod.Invoke(button, null);", press.Value);
        }
    }
}
