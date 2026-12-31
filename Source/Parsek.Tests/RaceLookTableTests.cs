using System;
using System.Collections.Generic;
using System.Linq;
using Xunit;

namespace Parsek.Tests
{
    [Collection("Sequential")]
    public class RaceLookTableTests : IDisposable
    {
        private readonly List<string> logLines = new List<string>();

        public RaceLookTableTests()
        {
            ParsekLog.ResetTestOverrides();
            ParsekLog.TestSinkForTesting = line => logLines.Add(line);
        }

        public void Dispose() => ParsekLog.ResetTestOverrides();

        [Fact]
        public void Table_FourLooks_FourSuitsAndFourColors()
        {
            List<RaceLook> looks = Enumerable.Range(0, RaceLookTable.LookCount).Select(RaceLookTable.LookAt).ToList();
            Assert.Equal(new[] { 0, 1, 2, 3 }, looks.Select(l => l.Index));
            Assert.Equal(
                new[] { RaceSuitStyle.Base, RaceSuitStyle.Slim, RaceSuitStyle.Vintage, RaceSuitStyle.Future },
                looks.Select(l => l.Suit));
            Assert.Equal(4, looks.Select(l => l.UiRgb).Distinct().Count());
            Assert.All(looks, l => Assert.InRange(l.UiRgb, 0, 0xFFFFFF));
            Assert.Empty(logLines);
        }

        [Fact]
        public void Table_ALookHasAReplacementSuitExactlyWhenItNeedsAnExpansion()
        {
            for (int i = 0; i < RaceLookTable.LookCount; i++)
            {
                RaceLook look = RaceLookTable.LookAt(i);
                Assert.Equal(look.Needs != RaceSuitExpansion.None, RaceLookTable.ReplacementSuitFor(i, false) != null);
            }
            Assert.Equal(RaceSuitExpansion.MakingHistory, RaceLookTable.LookAt(2).Needs);
            Assert.Equal(RaceSuitExpansion.BreakingGround, RaceLookTable.LookAt(3).Needs);
        }

        [Theory]
        [InlineData(0, false, "kerbalEVA", "kerbalEVA")]
        [InlineData(0, true, "kerbalEVAfemale", "kerbalEVAfemale")]
        [InlineData(1, false, "kerbalEVASlimSuit", "kerbalEVASlimSuit")]
        [InlineData(1, true, "kerbalEVASlimSuitFemale", "kerbalEVASlimSuitFemale")]
        [InlineData(2, false, "kerbalEVAVintage", "kerbalEVA")]
        [InlineData(2, true, "kerbalEVAfemaleVintage", "kerbalEVAfemale")]
        [InlineData(3, false, "kerbalEVAFuture", "kerbalEVA")]
        [InlineData(3, true, "kerbalEVAfemaleFuture", "kerbalEVAfemale")]
        public void EvaPart_RoundTripsToItsLookAndGender(int look, bool female, string part, string basePart)
        {
            Assert.Equal(part, RaceLookTable.EvaPartFor(look, female));
            Assert.True(RaceLookTable.IsKerbalEvaPartName(part));
            Assert.Equal(female, RaceLookTable.IsFemaleEvaPartName(part));
            Assert.Equal(look, Enumerable.Range(0, RaceLookTable.LookCount)
                .Single(i => RaceLookTable.EvaPartFor(i, female) == part));

            Assert.Equal(basePart, RaceLookTable.BasePartFor(RaceLookTable.LookAt(look).Suit, female));
        }

        [Theory]
        [InlineData(0, "default_male_2", "default_female_2", null, null)]
        [InlineData(1, "slim_male_2", "slim_female_2", null, null)]
        [InlineData(2, "vintage_male_0", "vintage_female_0", "default_male_0", "default_female_0")]
        [InlineData(3, "future_male_1", "future_female_1", "default_male_3", "default_female_3")]
        public void SuitNames_AreStocksOwn(int look, string male, string female, string maleInstead, string femaleInstead)
        {
            Assert.Equal(male, RaceLookTable.StockSuitFor(look, false));
            Assert.Equal(female, RaceLookTable.StockSuitFor(look, true));
            Assert.Equal(maleInstead, RaceLookTable.ReplacementSuitFor(look, false));
            Assert.Equal(femaleInstead, RaceLookTable.ReplacementSuitFor(look, true));
        }

        /// <summary>Only the suit that stands in for the future one is dyed, and only on kerbals of that look.</summary>
        [Fact]
        public void OnlyTheBlueStandIn_IsDyed()
        {
            var dyed = new List<string>();
            for (int look = 0; look < RaceLookTable.LookCount; look++)
                for (int worn = 0; worn < RaceLookTable.LookCount; worn++)
                    foreach (bool female in new[] { false, true })
                        foreach (string suit in new[] { RaceLookTable.StockSuitFor(worn, female), RaceLookTable.ReplacementSuitFor(worn, female) })
                        {
                            int? dye = RaceLookTable.DyeOf(suit, look);
                            if (dye != null)
                                dyed.Add(look + " " + suit + " " + dye.Value.ToString("X6"));
                        }
            Assert.Equal(new[] { "3 default_male_3 3FA9F5", "3 default_female_3 3FA9F5" }, dyed);
        }

        [Fact]
        public void TheStockMethodThatPutsASuitOn_IsThere()
        {
            Assert.NotNull(Parsek.Patches.RaceSuitDyePatch.TargetMethod());
        }

        /// <summary>Each color is read on the black of the map (contrast 4.5 or more), and no two are of
        /// one hue.</summary>
        [Fact]
        public void Colors_ReadOnTheMap_AndAreFarApart()
        {
            var hues = new List<double>();
            for (int i = 0; i < RaceLookTable.LookCount; i++)
            {
                int rgb = RaceLookTable.LookAt(i).UiRgb;
                double[] c = { (rgb >> 16) / 255.0, ((rgb >> 8) & 255) / 255.0, (rgb & 255) / 255.0 };
                double[] l = c.Select(v => v <= 0.04045 ? v / 12.92 : Math.Pow((v + 0.055) / 1.055, 2.4)).ToArray();
                Assert.True((0.2126 * l[0] + 0.7152 * l[1] + 0.0722 * l[2] + 0.05) / 0.05 >= 4.5, "look " + i);
                double max = c.Max(), span = max - c.Min();
                Assert.True(span >= 0.1, "look " + i + " is a grey, as the player's own icons are");
                double hue = max == c[0] ? (c[1] - c[2]) / span : max == c[1] ? 2 + (c[2] - c[0]) / span : 4 + (c[0] - c[1]) / span;
                hues.Add((hue * 60 + 360) % 360);
            }
            for (int i = 0; i < hues.Count; i++)
                for (int j = i + 1; j < hues.Count; j++)
                {
                    double apart = Math.Abs(hues[i] - hues[j]);
                    Assert.True(Math.Min(apart, 360 - apart) >= 60, hues[i] + " " + hues[j]);
                }
        }

        [Theory]
        [InlineData(null, false, false)]
        [InlineData("", false, false)]
        [InlineData("evaChute", false, false)]
        [InlineData("femaleMannequin", false, false)]
        [InlineData("kerbalEVASomeModSuit", true, false)]
        [InlineData("kerbalEVASomeModFEMALE", true, true)]
        public void PartNameRules_OtherNames(string part, bool kerbal, bool female)
        {
            Assert.Equal(kerbal, RaceLookTable.IsKerbalEvaPartName(part));
            Assert.Equal(female, RaceLookTable.IsFemaleEvaPartName(part));
        }

        [Theory]
        [InlineData(-1)]
        [InlineData(4)]
        [InlineData(int.MaxValue)]
        public void OutOfRangeLook_ReadsAsLookZero_AndWarnsOnce(int look)
        {
            Assert.Same(RaceLookTable.LookAt(0), RaceLookTable.LookAt(look));
            Assert.Equal("kerbalEVAfemale", RaceLookTable.EvaPartFor(look, female: true));
            string line = Assert.Single(logLines);
            Assert.Contains("[WARN][RaceLooks]", line);
            Assert.Contains("look=" + look, line);
        }

        /// <summary>A ship of his own that the flight or the Space Center scene draws by itself wears the player's look too
        /// (design 7.4): each such build passes <see cref="RaceLooks.OwnGhosts"/>.</summary>
        [Fact]
        public void EveryShipTheControllersDraw_WearsThePlayersLook()
        {
            string dir = System.IO.Path.GetFullPath(System.IO.Path.Combine(AppContext.BaseDirectory,
                "..", "..", "..", "..", "Parsek", "Controllers"));
            const string build = "GhostVisualBuilder.BuildTimelineGhostFromSnapshot(";
            int builds = 0;
            foreach (string file in System.IO.Directory.GetFiles(dir, "*.cs"))
            {
                string code = SourceScanText.ReadCode(file);
                for (int at = code.IndexOf(build, StringComparison.Ordinal); at >= 0;
                     at = code.IndexOf(build, at + 1, StringComparison.Ordinal))
                {
                    builds++;
                    string call = code.Substring(at, code.IndexOf(");", at, StringComparison.Ordinal) - at);
                    while (call.Count(c => c == '(') > call.Count(c => c == ')') + 1)
                        call = code.Substring(at, code.IndexOf(");", at + call.Length + 1, StringComparison.Ordinal) - at);
                    Assert.True(call.Contains("RaceLooks.OwnGhosts"), System.IO.Path.GetFileName(file) + ": " + call);
                }
            }
            Assert.True(builds >= 3, "builds=" + builds);
        }
    }
}
