using Xunit;

namespace Parsek.Tests
{
    public class RivalLaneCostTests
    {
        [Fact]
        public void APeriod_IsFullAfterTenSeconds_AndTheNextBeginsEmpty()
        {
            var cost = new RivalLaneCost();
            Assert.False(cost.Add(1.0, 100.0));
            Assert.False(cost.Add(4.0, 109.9));
            Assert.True(cost.Add(1.0, 110.0));
            Assert.Equal(3, cost.Frames);
            Assert.Equal(2.0, cost.MeanMs, 9);
            Assert.Equal(4.0, cost.LongestMs);

            cost.Restart();
            Assert.Equal(0.0, cost.MeanMs);
            // After a pause the period begins with its first frame, not where the last one ended.
            Assert.False(cost.Add(0.5, 500.0));
            Assert.Equal(1, cost.Frames);
            Assert.Equal(0.5, cost.LongestMs);
        }
    }
}
