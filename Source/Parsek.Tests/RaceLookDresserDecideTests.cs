using System.Linq;
using Xunit;

namespace Parsek.Tests
{
    public class RaceLookDresserDecideTests
    {
        private static readonly string[] BaseParts =
            { "kerbalEVA", "kerbalEVAfemale", "kerbalEVASlimSuit", "kerbalEVASlimSuitFemale" };

        /// <summary>Every recorded kerbal, in every look, with both, one or neither expansion.</summary>
        [Fact]
        public void EveryKerbalWearsTheLook_WhateverIsRecordedAndInstalled()
        {
            string[] recorded = Enumerable.Range(0, RaceLookTable.LookCount)
                .SelectMany(l => new[] { RaceLookTable.EvaPartFor(l, false), RaceLookTable.EvaPartFor(l, true) })
                .Concat(new[] { "kerbalEVASomeModSuit", "kerbalEVASomeModFemale" }).ToArray();
            foreach (string installed in new[] { "Vintage Future", "Vintage", "Future", "" })
                foreach (string name in recorded)
                    for (int look = 0; look < RaceLookTable.LookCount; look++)
                    {
                        bool female = RaceLookTable.IsFemaleEvaPartName(name);
                        string suit = RaceLookTable.LookAt(look).Suit.ToString();
                        bool own = look < 2 || installed.Contains(suit);
                        string part = RaceLookDresser.DecideSubstitute(name, look,
                            p => BaseParts.Contains(p) || installed.Split(' ').Any(e => e != "" && p.Contains(e)));

                        Assert.Equal(own ? RaceLookTable.EvaPartFor(look, female) : BaseParts[female ? 1 : 0], part);
                        Assert.Equal(!own ? RaceLookTable.ReplacementSuitFor(look, female) : look < 2 ? null : RaceLookTable.StockSuitFor(look, female),
                            RaceLookDresser.SuitToPutOn(part, look));
                    }
        }

        [Theory]
        [InlineData(null)]
        [InlineData("")]
        [InlineData("mk1pod.v2")]
        [InlineData("evaChute")]
        public void WhatIsNoKerbal_IsLeftAlone(string part)
        {
            Assert.Null(RaceLookDresser.DecideSubstitute(part, 3, p => true));
            Assert.Null(RaceLookDresser.SuitToPutOn(part, 3));
            Assert.Null(new RaceLookDresser(3).DressMaterials(part, null, null, null, null));
        }

        [Fact]
        public void WithoutARace_OwnGhostsAreBuiltAsRecorded()
        {
            Assert.Null(RaceLooks.Active);
            Assert.Null(new RaceOwnSuits().OptionsFor(0, null));
        }
    }
}
