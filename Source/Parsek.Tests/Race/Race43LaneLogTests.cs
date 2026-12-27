using Xunit;

namespace Parsek.Tests.Race
{
    /// <summary>The lane RACE-43-friends-loop (multiplayer R7-12) before it flies; see <see cref="RaceLaneStage"/>.</summary>
    [Collection("Sequential")]
    public class Race43LaneLogTests : RaceLaneStage
    {
        public Race43LaneLogTests() : base("friend-loops", "RACE-43-friends-loop")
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
                Mark("race43-joined");
                Scene(flight: true);
                foreach ((double ut, string mark) in new[] { (2100.0, "first"), (2700.0, "second"), (3300.0, "third") })
                {
                    ListRivals(ut);
                    Mark("race43-" + mark);
                }
                // The map takes its icon away some seconds after the loop has ended.
                Typed(RivalFlight.LogTag, "map vessel removed player=p_" + new string('1', 32) + " rec=ada-hop pid=1002 reason=not-drawn");
                ListRivals(3560);
                Mark("race43-stopped");
                ListRivals(45100);
                Mark("race43-ferry");
                ListRivals(260600);
                Mark("race43-warped");
                Scene(flight: false);
                Station(260700);
                Mark("race43-station");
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
        [InlineData("a loop is left out", " loopShips=2", " loopShips=1 notLooped[no-flight]=1")]
        [InlineData("no launch is in the air", "rec=ada-hop/again", "rec=x")]
        [InlineData("the second launch never comes", ".*loop ship [^\n]* launch=1 .*\n", "")]
        [InlineData("the third ends where the hop does", "launch=2 from=3200.0 until=3500.0", "launch=2 from=3200.0 until=3600.0")]
        [InlineData("the ship under way stays when the loop is off", "(.*race43-stopped)", "[x] listhandles rivalGhost index=1 rec=ada-hop/again player=p_111111\n$1")]
        [InlineData("its icon stays", ".*map vessel removed [^\n]*ada-hop.*\n", "")]
        [InlineData("the ship to an orbit is not there", "rec=ada-ferry/again", "rec=x")]
        [InlineData("a new vessel for a launch", "(.*race43-warped)", "[x] map vessel built player=p_1 rec=ada-ferry pid=7\n$1")]
        [InlineData("after the warp a launch that is over is still there", "(race43-ferry[\\s\\S]*?ada-ferry/again [^\n]*)verdict=play", "$1verdict=outside-window")]
        [InlineData("the Tracking Station has one of the two", "(station lane built[\\s\\S]*?).*map vessel built [^\n]*\n", "$1")]
        [InlineData("the lane gave up", "lane=on", "lane=stopped")]
        [InlineData("a ghost is a vessel", "vessel=false", "vessel=true")]
        public void ADefect_TurnsTheLaneRed(string defect, string from, string to)
        {
            AssertRed(Played, defect, from, to);
        }
    }
}
