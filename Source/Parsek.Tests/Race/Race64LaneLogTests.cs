using System.Linq;
using Xunit;

namespace Parsek.Tests.Race
{
    /// <summary>The lane RACE-64-rivals-ship-circles-aside (multiplayer R7-12) before it flies; see <see cref="RaceLaneStage"/>.</summary>
    [Collection("Sequential")]
    public class Race64LaneLogTests : RaceLaneStage
    {
        private const string Docked = "a78fd3d30798794620c6fcacb047a41a", Circles = "b3a7c55915981ea28921b69a021f5d26";

        public Race64LaneLogTests() : base("rival-pushed-station-loop", "RACE-64-rivals-ship-circles-aside")
        {
        }

        private static string played;

        private string Played => played ?? (played = Play());

        private string Play()
        {
            OrbitSegment[] own = FlownLoopFoldersTests.Teleports(Spec);
            Assert.Equal(3, own.Length);
            Join("Dan", "fresh-career-d");
            Sync();
            Mark("race64-joined");
            Scene(flight: true);
            OwnOrbit = own[0];
            ListRivals(145540.5);
            Mark("race64-docked");
            ListRivals(145565.5);
            Mark("race64-left");
            ListRivals(145625.5);
            Mark("race64-circles");
            OwnOrbit = own[1];
            ListRivals(147670.5);
            Mark("race64-still-circles");
            ListRivals(147698.5);
            Mark("race64-goes-back");
            OwnOrbit = own[2];
            ListRivals(148235.5);
            Mark("race64-own-path");
            return Written;
        }

        [Fact]
        public void EveryPattern_ReadsWhatTheGameWrites()
        {
            Assert.True(Reds(Played).Count == 0, string.Join("\n", Reds(Played)) + "\n----\n" + Played);
        }

        /// <summary>A launch that does not say that the ship circles aside has it start back from another place than where it circled.</summary>
        [Fact]
        public void AShipThatIsNotToldAside_TurnsTheLaneRed()
        {
            Resay(standing =>
            {
                foreach (StandingLoopBeside beside in standing.Loops[0].LoopWays.SelectMany(w => w.Ships).SelectMany(s => s.Besides))
                    beside.Aside = null;
            });
            string text = Play();
            Assert.True(Reds(text).Any(p => p.Contains("rec=" + Circles) && p.Contains("race64-goes-back ut=")), text);
        }

        /// <summary>What each kind of defect would write instead; every one turns the lane red.</summary>
        [Theory]
        [InlineData("the loop is not drawn", " loopShips=[1-9]", " loopShips=0 notLooped[listed]=1")]
        [InlineData("the docked ship is where its station was recorded", "(race64-joined ut=[\\s\\S]*?rec=" + Docked + "/again [^\n]*fromShip=)\\d+", "${1}99577")]
        [InlineData("the ship jumps as it undocks", "(race64-docked ut=[\\s\\S]*?rec=" + Circles + "/again [^\n]*fromShip=)\\d+", "${1}10752")]
        [InlineData("the ship is gone when it undocks", "(race64-docked ut=[\\s\\S]*?)rec=" + Circles + "/again", "$1rec=x")]
        [InlineData("the ship circles on its planned orbit", "(race64-left ut=[\\s\\S]*?rec=" + Circles + "/again [^\n]*fromShip=)\\d+", "${1}10752")]
        [InlineData("the ship goes back before its lap is over", "(race64-circles ut=[\\s\\S]*?rec=" + Circles + "/again [^\n]*fromShip=)\\d+", "${1}9000")]
        [InlineData("the ship is not back on its own path", "(race64-goes-back ut=[\\s\\S]*?rec=" + Circles + "/again [^\n]*fromShip=)\\d+", "${1}10752")]
        [InlineData("the ship jumps as it starts back", "(race64-still-circles ut=[\\s\\S]*?rec=" + Circles + "/again [^\n]*fromShip=)\\d+", "${1}10752")]
        [InlineData("the lane gave up", "lane=on", "lane=stopped")]
        [InlineData("a launch is cut short", "(MISSIONMARK label=race64-own-path)", "[x] launch is shown in part only: player=p_1 rec=x parts=3\n$1")]
        [InlineData("a ghost is a vessel", "vessel=false", "vessel=true")]
        public void ADefect_TurnsTheLaneRed(string defect, string from, string to)
        {
            AssertRed(Played, defect, from, to);
        }
    }
}
