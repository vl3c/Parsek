using System.Linq;
using Xunit;

namespace Parsek.Tests.Race
{
    /// <summary>The lane RACE-58-rivals-ship-led-in (multiplayer R7-12) before it flies; see <see cref="RaceLaneStage"/>.</summary>
    [Collection("Sequential")]
    public class Race58LaneLogTests : RaceLaneStage
    {
        internal const string Ship = "36c7688b8e5141f7809e2d4dbe9dc094";
        private const string Station = "fca32e436af249d593a096422b247fc9";

        public Race58LaneLogTests() : base("rival-led-in-route", "RACE-58-rivals-ship-led-in")
        {
        }

        private static string played;

        private string Played => played ?? (played = Play());

        private string Play()
        {
            OrbitSegment[] own = FlownLoopFoldersTests.Teleports(Spec);
            Join("Dan", "fresh-career-d");
            Sync();
            Mark("race58-joined");
            Scene(flight: true);
            OwnOrbit = own[0];
            ListRivals(109898260);
            Mark("race58-led");
            OwnOrbit = own[1];
            ListRivals(109898560);
            Mark("race58-close");
            OwnOrbit = own[2];
            ListRivals(109898750);
            Mark("race58-beside");
            ListRivals(109898770);
            Mark("race58-over");
            return Written;
        }

        [Fact]
        public void EveryPattern_ReadsWhatTheGameWrites()
        {
            Assert.True(Reds(Played).Count == 0, string.Join("\n", Reds(Played)) + "\n----\n" + Played);
        }

        /// <summary>A launch that is told without the way along the orbit has the ship 10 km from the station until it is beside it.</summary>
        [Fact]
        public void ALaunchThatIsNotLedIn_TurnsTheLaneRed()
        {
            Resay(standing =>
            {
                foreach (StandingLoopBeside beside in standing.Loops[0].LoopWays.SelectMany(w => w.Ships).SelectMany(s => s.Besides))
                    beside.Along.Clear();
            });
            string text = Play();
            Assert.Contains(Reds(text), p => p.Contains("rec=" + Ship) && p.Contains("race58-led ut=") && p.Contains("race58-joined ut="));
        }

        /// <summary>What each kind of defect would write instead; every one turns the lane red.</summary>
        [Theory]
        [InlineData("the route is not drawn", " loopShips=[1-9]", " loopShips=0 notLooped[listed]=1")]
        [InlineData("the ship is not led in", "(race58-joined ut=[\\s\\S]*?rec=" + Ship + "/again [^\n]*fromShip=)\\d+", "${1}10312")]
        [InlineData("the ship is not there on its way in", "(race58-joined ut=[\\s\\S]*?)rec=" + Ship + "/again", "$1rec=x")]
        [InlineData("the station is somewhere else on its orbit", "(race58-joined ut=[\\s\\S]*?rec=" + Station + " [^\n]*fromShip=)\\d+", "${1}4055")]
        [InlineData("the lead stops on the way", "(race58-led ut=[\\s\\S]*?rec=" + Ship + "/again [^\n]*fromShip=)\\d+", "${1}9311")]
        [InlineData("the ship does not come to the station", "(race58-close ut=[\\s\\S]*?rec=" + Ship + "/again [^\n]*fromShip=)\\d+", "${1}900")]
        [InlineData("the station is gone at the dock", "(race58-close ut=[\\s\\S]*?)rec=" + Station, "$1rec=x")]
        [InlineData("the station goes with the ship", "(race58-beside ut=[\\s\\S]*?)rec=" + Station, "$1rec=x")]
        [InlineData("the ship stays when its run is over", "(.*MISSIONMARK label=race58-over)",
            "[x] listhandles rivalGhost index=1 rec=" + Ship + "/again player=p_111111 body=Duna\n$1")]
        [InlineData("the lane gave up", "lane=on", "lane=stopped")]
        [InlineData("a launch is cut short", "(MISSIONMARK label=race58-over)", "[x] launch is shown in part only: player=p_1 rec=x parts=3\n$1")]
        [InlineData("a ghost is a vessel", "vessel=false", "vessel=true")]
        public void ADefect_TurnsTheLaneRed(string defect, string from, string to)
        {
            AssertRed(Played, defect, from, to);
        }
    }
}
