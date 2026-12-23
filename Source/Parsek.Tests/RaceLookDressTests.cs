using Xunit;

namespace Parsek.Tests
{
    /// <summary>The dress rules of a race save (multiplayer R5-10, design 7.4).</summary>
    public class RaceLookDressTests
    {
        [Theory]
        [InlineData(0, false, true, "Base", "default_male_2")]
        [InlineData(0, true, true, "Base", "default_female_2")]
        [InlineData(1, false, true, "Slim", "slim_male_2")]
        [InlineData(1, true, true, "Slim", "slim_female_2")]
        [InlineData(2, false, true, "Vintage", "vintage_male_2")]
        [InlineData(2, true, true, "Vintage", "vintage_female_2")]
        [InlineData(3, false, true, "Future", "future_male_2")]
        [InlineData(3, true, true, "Future", "future_female_2")]
        public void AnInstalledLookIsItsOwnSuit(int look, bool female, bool installed, string suit, string stockSuit)
        {
            RaceDress dress = RaceLookDress.DressFor(look, female, installed);
            Assert.Equal(suit, dress.Suit.ToString());
            Assert.Equal(stockSuit, dress.StockSuit);
        }

        [Theory]
        [InlineData(2, false)]
        [InlineData(2, true)]
        [InlineData(3, false)]
        [InlineData(3, true)]
        public void WithoutItsExpansion_ALookIsABaseSuitOfItsOwn(int look, bool female)
        {
            RaceDress dress = RaceLookDress.DressFor(look, female, false);
            Assert.Equal(RaceSuitStyle.Base, dress.Suit);
            Assert.Equal(RaceLookTable.ReplacementSuitFor(look, female), dress.StockSuit);
            Assert.NotEqual(RaceLookDress.DressFor(0, female, true).StockSuit, dress.StockSuit);
        }

        [Fact]
        public void OnlyTheCrewIsDressed()
        {
            Assert.True(RaceLookDress.IsDressed(ProtoCrewMember.KerbalType.Crew));
            Assert.False(RaceLookDress.IsDressed(ProtoCrewMember.KerbalType.Applicant));
            Assert.False(RaceLookDress.IsDressed(ProtoCrewMember.KerbalType.Tourist));
            Assert.False(RaceLookDress.IsDressed(ProtoCrewMember.KerbalType.Unowned));
        }

        [Fact]
        public void AKerbalInTheLookIsLeftAlone_AndAnyOtherIsNot()
        {
            for (int look = 0; look < RaceLookTable.LookCount; look++)
            foreach (bool female in new[] { false, true })
            foreach (bool installed in new[] { false, true })
            {
                RaceDress wanted = RaceLookDress.DressFor(look, female, installed);
                Assert.True(RaceLookDress.Wears(wanted, wanted, false));
                Assert.False(RaceLookDress.Wears(wanted, wanted, true));
                Assert.False(RaceLookDress.Wears(wanted, new RaceDress { Suit = wanted.Suit }, false));
                Assert.False(RaceLookDress.Wears(wanted, RaceLookDress.DressFor(look, !female, installed), false));
                Assert.False(RaceLookDress.Wears(wanted, RaceLookDress.DressFor((look + 1) % 4, female, installed), false));
            }
        }

        /// <summary>What stock leaves of a suit whose expansion is gone (spike S3c): the base suit,
        /// still under the expansion suit's name. And the other way round.</summary>
        [Fact]
        public void AnExpansionRemovedOrAdded_DressesAgainOnce()
        {
            RaceDress with = RaceLookDress.DressFor(2, false, true);
            RaceDress without = RaceLookDress.DressFor(2, false, false);
            var afterRemoval = new RaceDress { Suit = RaceSuitStyle.Base, StockSuit = with.StockSuit };
            Assert.False(RaceLookDress.Wears(without, afterRemoval, false));
            Assert.False(RaceLookDress.Wears(with, without, false));
        }
    }
}
