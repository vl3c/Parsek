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
        public void Table_ALookHasAReplacementSetExactlyWhenItNeedsAnExpansion()
        {
            for (int i = 0; i < RaceLookTable.LookCount; i++)
            {
                RaceLook look = RaceLookTable.LookAt(i);
                Assert.Equal(look.Needs != RaceSuitExpansion.None, look.ReplacementSetId != null);
            }
            Assert.Equal(RaceSuitExpansion.MakingHistory, RaceLookTable.LookAt(2).Needs);
            Assert.Equal(RaceSuitExpansion.BreakingGround, RaceLookTable.LookAt(3).Needs);
            Assert.NotEqual(RaceLookTable.LookAt(2).ReplacementSetId, RaceLookTable.LookAt(3).ReplacementSetId);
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
    }
}
