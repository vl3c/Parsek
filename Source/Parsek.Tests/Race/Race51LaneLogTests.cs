using System.Text.RegularExpressions;
using Xunit;

namespace Parsek.Tests.Race
{
    /// <summary>The lane RACE-51-rivals-base-route (multiplayer R7-12) before it flies; see <see cref="RaceLaneStage"/>.</summary>
    [Collection("Sequential")]
    public class Race51LaneLogTests : RaceLaneStage
    {
        private const string FromStation = "1270717b7f8b4c803b9f33a174cd96b9", Lands = "99ac30b80ea55f84316fb958b634d73d", Docked = "67abe3555ce4dfb2851f3e54a035d4e3",
            GoesUp = "0b3b3dde69ac0f37c13d22219ee2d7ca", Base = "580b9f4e4cbb8c04e8a48764411974bd";

        public Race51LaneLogTests() : base("rival-base-route", "RACE-51-rivals-base-route")
        {
        }

        private static string played;

        private string Played => played ?? (played = Play());

        private string Play()
        {
            Join("Dan", "fresh-career-d");
            Sync();
            Mark("race51-joined");
            Scene(flight: true);
            SiteRow site = FlownLoopFolders.SecondSite;
            OwnGround = new SurfacePosition { body = "Kerbin", latitude = site.PadLatitude, longitude = site.PadLongitude, altitude = site.GroundHeightMeters + 5.0 };
            ListRivals(115260.1);
            Mark("race51-leaves");
            StationAt(117298);
            Cell(Lands, "99", 1500, 2);
            Mark("race51-dock");
            StationAt(117605);
            Cell(Docked, "0", 230, 0);
            Mark("race51-stays");
            ListRivals(117925.1);
            Mark("race51-still-there");
            ListRivals(117949.2);
            Mark("race51-goes-up");
            ListRivals(128305.1);
            Mark("race51-over");
            return Written;
        }

        // As the cell of RaceRivalDock.cs and the runner end a batch.
        private void Cell(string ship, string from, int frames, int handovers)
        {
            string rest = "ship=" + ship + " station=" + Base + " from=" + from + " docked=0.02 frames=" + frames + " handovers=" + handovers
                + " blank=0 jump=0.00 own=" + FlownLoopFolders.JumpingFleaPid + " away=314";
            Typed("TestRunner", "RaceRivalDock measured: " + rest);
            Typed("TestRunner", "RaceRivalDock OK: " + rest);
            Typed("TestRunner", "BATCH_COMPLETE v1 total=1 passed=1 failed=0 skipped=0 category=RaceRivalDock scene=FLIGHT");
        }

        [Fact]
        public void EveryPattern_ReadsWhatTheGameWrites()
        {
            Assert.True(Reds(Played).Count == 0, string.Join("\n", Reds(Played)) + "\n----\n" + Played);
        }

        /// <summary>A model that was drawn under warp is kept for a while, hidden and where the warp left it (the first flight wrote this).</summary>
        [Fact]
        public void TheShipAtItsStation_MayStillHaveItsModel()
        {
            string kept = Regex.Replace(Played, "(rec=" + FromStation + "/again [^\n]*mesh=)false([^\n]*fromShip=)none", "${1}true${2}549190");
            Assert.NotEqual(Played, kept);
            Assert.Empty(Reds(kept));
        }

        /// <summary>The ship is there in every frame of its landing and its dock.</summary>
        [Fact]
        public void TheShipGoesOn_WhereItsLandingAndItsDockEnd()
        {
            Join("Dan", "fresh-career-d");
            Sync();
            Scene(flight: true);
            Assert.Equal("", GoesOnIn(117299));
            Assert.Equal("piece=4cdb/again,none,after", GoesOnIn(117300.41));
            Assert.Equal("ship=4cdb/again>67ab/again", GoesOnIn(117330.41));
        }

        /// <summary>What each kind of defect would write instead; every one turns the lane red.</summary>
        [Theory]
        [InlineData("the route is not drawn", " loopShips=8", " loopShips=0 notLooped[listed]=1")]
        [InlineData("a ship of the launch is missing", " loopShips=8", " loopShips=7")]
        [InlineData("the ship is not at its station", "(race51-joined ut=[\\s\\S]*?rec=" + FromStation + "/again [^\n]*iconAlt=)\\d+", "${1}120000")]
        [InlineData("its model is beside the pad", "(race51-joined ut=[\\s\\S]*?rec=" + FromStation + "/again [^\n]*fromShip=)none", "${1}314")]
        [InlineData("the base is somewhere else", "(race51-joined ut=[\\s\\S]*?rec=" + Base + " [^\n]*fromShip=)\\d+", "${1}900")]
        [InlineData("the base stands in the air", "(race51-joined ut=[\\s\\S]*?rec=" + Base + " [^\n]*iconAlt=)\\d+", "${1}620")]
        [InlineData("the ship never comes down", "RaceRivalDock OK: [^\n]* from=99 .*\n", "")]
        [InlineData("the ship is gone where its landing ends", "blank=0", "blank=3")]
        [InlineData("the ship docks beside the base", " from=99 docked=0\\.02", " from=99 docked=3.10")]
        [InlineData("the landing was not watched", "handovers=2", "handovers=0")]
        [InlineData("the ship is gone where it docks", "handovers=2", "handovers=1")]
        [InlineData("the ship is not at the base in the middle of its stay", "RaceRivalDock OK: [^\n]* from=0 .*\n", "")]
        [InlineData("the ship leaves too early", "(race51-stays ut=[\\s\\S]*?)rec=" + Docked + "/again", "$1rec=x")]
        [InlineData("the ship never goes up", "(race51-still-there ut=[\\s\\S]*?rec=" + GoesUp + "/again [^\n]*iconAlt=)\\d+", "${1}135")]
        [InlineData("the base goes with the ship", "(race51-still-there ut=[\\s\\S]*?rec=" + Base + " [^\n]*fromShip=)\\d+", "${1}1000")]
        [InlineData("the base is gone after the run", "(race51-goes-up ut=[\\s\\S]*?)rec=" + Base, "$1rec=x")]
        [InlineData("the ship stays when its run is over", "(.*MISSIONMARK label=race51-over)",
            "[x] listhandles rivalGhost index=1 rec=" + GoesUp + "/again player=p_111111 body=Kerbin\n$1")]
        [InlineData("the lane gave up", "lane=on", "lane=stopped")]
        [InlineData("a launch is cut short", "(MISSIONMARK label=race51-dock)", "[x] launch is shown in part only: player=p_1 rec=x parts=3\n$1")]
        [InlineData("a ghost is a vessel", "vessel=false", "vessel=true")]
        public void ADefect_TurnsTheLaneRed(string defect, string from, string to)
        {
            AssertRed(Played, defect, from, to);
        }
    }
}
