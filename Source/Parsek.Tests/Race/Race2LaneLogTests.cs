using Xunit;

namespace Parsek.Tests.Race
{
    /// <summary>The lane RACE-2-import-generator-folder (multiplayer T-24) before it flies; see <see cref="RaceLaneStage"/>.</summary>
    [Collection("Sequential")]
    public class Race2LaneLogTests : RaceLaneStage
    {
        public Race2LaneLogTests() : base("three-rivals-faults", "RACE-2-import-generator-folder")
        {
        }

        private static string played;

        private string Played
        {
            get
            {
                if (played != null)
                    return played;
                Join("Dan", "fresh-career-d");
                Sync();
                ListRivals();
                ListBoard();
                Mark("race2-imported");
                Station(1305);
                Mark("race2-station");
                return played = Written;
            }
        }

        [Fact]
        public void EveryPattern_ReadsWhatTheGameWrites()
        {
            Assert.True(Reds(Played).Count == 0, string.Join("\n", Reds(Played)) + "\n----\n" + Played);
        }

        /// <summary>What each kind of defect would write instead; every one turns the lane red.</summary>
        [Theory]
        [InlineData("a conflict copy counts", ":conflict-copy", ":ok")]
        [InlineData("the half share counts", "rival2=(p_2{32}),1,1,", "rival2=$1,2,2,")]
        [InlineData("the newer share counts", "rival3=(p_3{32}),2,3,", "rival3=$1,3,4,")]
        [InlineData("a file is missing", "rival3=(p_3{32}),2,3,8/8", "rival3=$1,2,3,7/8")]
        [InlineData("the half share is not told apart", "still arriving", "applied")]
        [InlineData("he shares before he has read", ".*not shared: reason=first-import.*\n", "")]
        [InlineData("somebody else holds the first orbit", "id=Kerbin/Orbit holders=p_1", "id=Kerbin/Orbit holders=p_2")]
        [InlineData("her ship is not on the map", ".*map vessel built.*\n", "")]
        [InlineData("a flight of the half share is on the map", "rec=ada-orbit", "rec=bela-orbit")]
        public void ADefect_TurnsTheLaneRed(string defect, string from, string to)
        {
            AssertRed(Played, defect, from, to);
        }
    }
}
