using Xunit;

namespace Parsek.Tests
{
    /// <summary>What the timeline keeps about one ResearchBodies planet (todo
    /// RESEARCHBODIES-SUPPORT).</summary>
    public class ResearchBodiesProgressTests
    {
        private static ResearchBodiesProgress P(bool found, int percent)
        {
            return ResearchBodiesProgress.Of(found, percent);
        }

        [Theory]
        [InlineData(false, -5, false, 0)]
        [InlineData(false, 0, false, 0)]
        [InlineData(true, 0, true, 0)]
        [InlineData(false, 20, true, 20)] // hidden above 10% would hang the mod
        [InlineData(true, 130, true, 100)]
        public void Of_GivesOnlyValuesTheModCanHold(bool found, int percent, bool expectFound, int expectPercent)
        {
            ResearchBodiesProgress p = P(found, percent);
            Assert.Equal(expectFound, p.Found);
            Assert.Equal(expectPercent, p.Percent);
            Assert.Equal(!expectFound, p.IsNothing);
        }

        [Fact]
        public void Merge_KeepsTheLargerOfEach_InEitherOrder()
        {
            Assert.Equal(P(true, 40), ResearchBodiesProgress.Merge(P(true, 40), P(true, 10)));
            Assert.Equal(P(true, 40), ResearchBodiesProgress.Merge(P(true, 10), P(true, 40)));
            Assert.Equal(P(true, 0), ResearchBodiesProgress.Merge(P(false, 0), P(true, 0)));
        }

        [Fact]
        public void Covers_IsFalseForAnythingNewOnTheOtherSide()
        {
            Assert.True(P(true, 40).Covers(P(true, 40)));
            Assert.True(P(true, 40).Covers(P(false, 0)));
            Assert.False(P(true, 40).Covers(P(true, 50)));
            Assert.False(P(false, 0).Covers(P(true, 0)));
        }

        [Fact]
        public void IsCleared_OnlyWhenThePercentageDropped()
        {
            Assert.True(ResearchBodiesProgress.IsCleared(P(true, 30), P(true, 0)));
            Assert.False(ResearchBodiesProgress.IsCleared(P(true, 30), P(true, 30)));
            Assert.False(ResearchBodiesProgress.IsCleared(P(true, 30), P(true, 40)));
        }

        [Theory]
        [InlineData(true, 0)]
        [InlineData(true, 70)]
        [InlineData(false, 0)]
        public void Text_RoundTrips(bool found, int percent)
        {
            ResearchBodiesProgress read;
            Assert.True(ResearchBodiesProgress.TryDecode(P(found, percent).Encode(), out read));
            Assert.Equal(P(found, percent), read);
            Assert.DoesNotContain(";", read.Encode());
            Assert.DoesNotContain("//", read.Encode());
        }

        [Theory]
        [InlineData(null)]
        [InlineData("")]
        [InlineData("scanned=7")]
        [InlineData("found=yes")]
        public void Decode_RefusesTextItCannotRead(string text)
        {
            ResearchBodiesProgress read;
            Assert.False(ResearchBodiesProgress.TryDecode(text, out read));
        }

        [Fact]
        public void Decode_SkipsKeysOfALaterBuild_AndRepairsAHiddenResearchedPlanet()
        {
            ResearchBodiesProgress read;
            Assert.True(ResearchBodiesProgress.TryDecode("found=0,percent=60,seen=3", out read));
            Assert.Equal(P(true, 60), read);
        }
    }
}
