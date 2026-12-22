using System;
using System.IO;
using System.Text.RegularExpressions;
using Parsek.Patches;
using Xunit;

namespace Parsek.Tests
{
    /// <summary>
    /// The map ghost menus' Watch button fits the menu like the stock-sized Focus and Set As
    /// Target buttons: it passes stock's flexible size (-1) for both sides, never a fixed width,
    /// which overflows the dialog's padding (V's 2026-11-29 report: "Stop Watching" stuck out of
    /// the menu on both sides).
    /// </summary>
    public class GhostMenuButtonSizeTests
    {
        // A DialogGUIButton built with two fixed float sizes, e.g. "160f, 30f, true, (DialogGUIBase[])null".
        private static readonly Regex FixedSizeButtonArgs = new Regex(
            @"\b\d+(\.\d+)?f\s*,\s*\d+(\.\d+)?f\s*,\s*true\s*,\s*\(DialogGUIBase\[\]\)\s*null",
            RegexOptions.Singleline);

        [Fact]
        public void StockMenuButtonFitSize_IsStocksFlexibleValue()
        {
            // DialogGUIBase.SetupTransformAndLayout: a side of exactly -1 gets a flexible
            // LayoutElement; any other non-zero value becomes min / preferred size.
            Assert.Equal(-1f, GhostMapWatchHelper.StockMenuButtonFitSize);
        }

        [Theory]
        [InlineData(160f, 140f, true)]
        [InlineData(160f, 160f, false)] // the fixed-160 button: as wide as the frame, sticks out
        [InlineData(160f, 170f, false)]
        [InlineData(160f, 0f, false)]   // unlaid-out button proves nothing
        public void GhostMarkerMenuButtonFits_NarrowerThanTheFrameOnly(float menu, float button, bool fits)
        {
            Assert.Equal(fits, ParsekFlightMapMarkers.GhostMarkerMenuButtonFits(menu, button));
        }

        [Fact]
        public void FormatGhostMarkerMenuLayoutLine_IsTheLineFw21Reads()
        {
            Assert.Equal("Ghost marker menu layout: menuWidth=160 watchWidth=140 fits=True",
                ParsekFlightMapMarkers.FormatGhostMarkerMenuLayoutLine(160f, 140.4f));
        }

        [Fact]
        public void SeamMarkerClick_AnchorsTheMenuAtTheMarker()
        {
            string src = Prepared("Controllers", "ParsekFlightMapMarkers.GhostMenu.cs");
            Assert.Contains("seamMarkerClickScreenAnchor = screenPos;", src);
            Assert.Contains("seamMarkerClickScreenAnchor = null;", src);
            Assert.Matches(new Regex(@"ghostMarkerMenu\.Show\([\s\S]*?seamMarkerClickScreenAnchor\);"), src);
        }

        [Theory]
        [InlineData("Patches", "GhostVesselLoadPatch.cs")]
        [InlineData("Controllers", "ParsekFlightMapMarkers.GhostMenu.cs")]
        public void GhostMenuWatchButton_FitsTheMenu(string dir, string file)
        {
            string src = Prepared(dir, file);
            Assert.True(
                Regex.Matches(src, Regex.Escape(
                    "GhostMapWatchHelper.StockMenuButtonFitSize, GhostMapWatchHelper.StockMenuButtonFitSize"))
                    .Count == 1,
                file + ": the Watch button no longer passes the stock fit size for both sides");
            Assert.False(FixedSizeButtonArgs.IsMatch(src),
                file + ": a ghost menu button is built with a fixed width and height again");
        }

        private static string Prepared(string dir, string file)
        {
            string path = Path.Combine(RepoRoot(), "Source", "Parsek", dir, file);
            Assert.True(File.Exists(path), "source file moved, this gate is vacuous: " + path);
            return SourceScanText.StripCommentsAndMaskLiterals(SourceTextCache.ReadAllText(path));
        }

        private static string RepoRoot()
        {
            string dir = AppContext.BaseDirectory;
            for (int i = 0; i < 10 && !string.IsNullOrEmpty(dir); i++)
            {
                if (Directory.Exists(Path.Combine(dir, "scripts"))
                    && Directory.Exists(Path.Combine(dir, "Source")))
                    return dir;
                dir = Path.GetDirectoryName(dir);
            }
            throw new InvalidOperationException("Could not locate repo root from " + AppContext.BaseDirectory);
        }
    }
}
