using Xunit;

namespace Parsek.Tests.Race
{
    /// <summary>The lane RACE-44-friends-mun-loop (multiplayer R7-12) before it flies; see <see cref="RaceLaneStage"/>.</summary>
    [Collection("Sequential")]
    public class Race44LaneLogTests : RaceLaneStage
    {
        public Race44LaneLogTests() : base("friend-mun-loop", "RACE-44-friends-mun-loop")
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
                Mark("race44-joined");
                Scene(flight: true);
                foreach ((double ut, string mark) in new[]
                {
                    (73110.0, "climb"), (81000.0, "coast"), (96000.0, "mun"), (124115.0, "second-climb"), (198000.0, "third-mun"), (759000.0, "warped"),
                })
                {
                    ListRivals(ut);
                    Mark("race44-" + mark);
                }
                Scene(flight: false);
                Station(787210);
                Mark("race44-station-climb");
                StationAt(795000);
                Mark("race44-station-coast");
                StationAt(810000);
                Mark("race44-station-mun");
                // The map takes the icon away some seconds after the last launch is over.
                Typed(RivalFlight.LogTag, "map vessel removed player=p_" + new string('1', 32) + " rec=ada-mun pid=1001 reason=not-drawn");
                StationAt(820000);
                Mark("race44-station-over");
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
        [InlineData("the loop is not drawn", " loopShips=1", " loopShips=0 notLooped[listed]=1")]
        [InlineData("no launch is in the air", "rec=ada-mun/again", "rec=x")]
        [InlineData("the coast is not turned", "(startUT=73207\\.2) lan=\\S+", "$1 lan=0.00")]
        [InlineData("the coast is turned the other way", "(startUT=73207\\.2) lan=\\S+", "$1 lan=227.88")]
        [InlineData("the way past the Mun is not turned", "(startUT=89520\\.2) lan=\\S+", "$1 lan=0.00")]
        [InlineData("the ship never reaches the Mun", "(ada-mun/again [^\n]*)iconBody=Mun", "$1iconBody=Kerbin")]
        [InlineData("the second launch never comes", ".*loop ship [^\n]* launch=1 .*\n", "")]
        [InlineData("after the warp another launch flies", "launch=13 ", "launch=12 ")]
        [InlineData("after the warp a launch that is over is still there", "(race44-third-mun[\\s\\S]*?ada-mun/again [^\n]*)verdict=play", "$1verdict=outside-window")]
        [InlineData("the Tracking Station has no ship", "(station lane built[\\s\\S]*?).*map vessel built [^\n]*place=Sample[^\n]*\n", "$1")]
        [InlineData("the Tracking Station does not turn the coast", "(startUT=787308\\.0) lan=\\S+", "$1 lan=0.00")]
        [InlineData("the last launch stays", ".*map vessel removed [^\n]*\n", "")]
        [InlineData("the lane gave up", "lane=on", "lane=stopped")]
        [InlineData("a launch is cut short", "(MISSIONMARK label=race44-coast)", "[x] launch is shown in part only: player=p_1 rec=ada-mun parts=3\n$1")]
        [InlineData("a ghost is a vessel", "vessel=false", "vessel=true")]
        public void ADefect_TurnsTheLaneRed(string defect, string from, string to)
        {
            AssertRed(Played, defect, from, to);
        }
    }
}
