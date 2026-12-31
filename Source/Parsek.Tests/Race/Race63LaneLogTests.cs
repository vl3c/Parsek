using System.Linq;
using Xunit;

namespace Parsek.Tests.Race
{
    /// <summary>The lane RACE-63-rivals-ship-circles-from-beside (multiplayer R7-12) before it flies; see <see cref="RaceLaneStage"/>.</summary>
    [Collection("Sequential")]
    public class Race63LaneLogTests : RaceLaneStage
    {
        private const string Docked = "83e87f261a394b570cd318bd7d40f802", Circles = "d5228800f7f8e9db196a8d53efa4a036", Station = "af92ad362d07713629eb30182a80b1e5";

        public Race63LaneLogTests() : base("rival-circling-route", "RACE-63-rivals-ship-circles-from-beside")
        {
        }

        private static string played;

        private string Played => played ?? (played = Play());

        private string Play()
        {
            OrbitSegment[] own = FlownLoopFoldersTests.Teleports(Spec);
            Join("Dan", "fresh-career-d");
            Sync();
            Mark("race63-joined");
            Scene(flight: true);
            OwnOrbit = own[0];
            ListRivals(107487.5);
            Mark("race63-docked");
            ListRivals(107500.5);
            Mark("race63-circles");
            ListRivals(107540.5);
            Mark("race63-flies-off");
            OwnOrbit = own[1];
            ListRivals(128488.5);
            Mark("race63-own-orbit");
            ListRivals(129885.5);
            Mark("race63-over");
            return Written;
        }

        [Fact]
        public void EveryPattern_ReadsWhatTheGameWrites()
        {
            Assert.True(Reds(Played).Count == 0, string.Join("\n", Reds(Played)) + "\n----\n" + Played);
        }

        /// <summary>A launch that does not say where the ship begins has it on its bare orbit, 327 m to the side of the station.</summary>
        [Fact]
        public void AShipThatBeginsOnItsBareOrbit_TurnsTheLaneRed()
        {
            Resay(standing => standing.Loops[0].Launches.ForEach(l => l.Asides.Clear()));
            string text = Play();
            Assert.Contains(Reds(text), p => p.Contains("rec=" + Circles) && p.Contains("race63-circles ut=") && p.Contains("race63-docked ut="));
        }

        /// <summary>One that never moves over is as far beside its orbit at the end of its laps.</summary>
        [Fact]
        public void AShipThatNeverMovesOver_TurnsTheLaneRed()
        {
            Resay(standing =>
            {
                foreach (StandingLoopLaunch launch in standing.Loops[0].Launches)
                    foreach (string ship in launch.Asides.Keys.ToArray())
                    {
                        ShipAside aside = launch.Asides[ship];
                        aside.UntilUT += 1e7;
                        launch.Asides[ship] = aside;
                    }
            });
            string text = Play();
            Assert.Contains(Reds(text), p => p.Contains("rec=" + Circles) && p.Contains("race63-own-orbit ut="));
        }

        /// <summary>What each kind of defect would write instead; every one turns the lane red.</summary>
        [Theory]
        [InlineData("the route is not drawn", " loopShips=[1-9]", " loopShips=0 notLooped[listed]=1")]
        [InlineData("the ship is not at the station when docked", "(race63-joined ut=[\\s\\S]*?rec=" + Docked + "/again [^\n]*fromShip=)\\d+", "${1}900")]
        [InlineData("the station is somewhere else on its orbit", "(race63-joined ut=[\\s\\S]*?rec=" + Station + " [^\n]*fromShip=)\\d+", "${1}4055")]
        [InlineData("the ship steps aside", "(race63-docked ut=[\\s\\S]*?rec=" + Circles + "/again [^\n]*fromShip=)\\d+", "${1}361")]
        [InlineData("the ship is gone when it undocks", "(race63-docked ut=[\\s\\S]*?)rec=" + Circles + "/again", "$1rec=x")]
        [InlineData("the ship never flies off", "(race63-circles ut=[\\s\\S]*?rec=" + Circles + "/again [^\n]*fromShip=)\\d+", "${1}150")]
        [InlineData("the station flies off with it", "(race63-circles ut=[\\s\\S]*?rec=" + Station + " [^\n]*fromShip=)\\d+", "${1}780")]
        [InlineData("the ship is not on its own orbit in the end", "(race63-flies-off ut=[\\s\\S]*?rec=" + Circles + "/again [^\n]*fromShip=)\\d+", "${1}361")]
        [InlineData("the station is gone in the end", "(race63-own-orbit ut=[\\s\\S]*?)rec=" + Station, "$1rec=x")]
        [InlineData("the ship stays when its run is over", "(.*MISSIONMARK label=race63-over)",
            "[x] listhandles rivalGhost index=1 rec=" + Circles + "/again player=p_111111 body=Kerbin\n$1")]
        [InlineData("the lane gave up", "lane=on", "lane=stopped")]
        [InlineData("a launch is cut short", "(MISSIONMARK label=race63-over)", "[x] launch is shown in part only: player=p_1 rec=x parts=3\n$1")]
        [InlineData("a ghost is a vessel", "vessel=false", "vessel=true")]
        public void ADefect_TurnsTheLaneRed(string defect, string from, string to)
        {
            AssertRed(Played, defect, from, to);
        }
    }
}
