using Xunit;

namespace Parsek.Tests.Race
{
    /// <summary>The lane RACE-58-rivals-hurrying-ship (multiplayer R7-12) before it flies; see <see cref="RaceLaneStage"/>.</summary>
    [Collection("Sequential")]
    public class Race58LaneLogTests : RaceLaneStage
    {
        internal const string Ship = "c13c233b877a4ce88d817c02bbc524cf";
        private const string Station = "ff8b4c50cb434320bb4559b06c44c4f9";

        public Race58LaneLogTests() : base("rival-hurrying-loop", "RACE-58-rivals-hurrying-ship")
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
            ListRivals(4363013);
            Mark("race58-own-way");
            ListRivals(4363024);
            Mark("race58-beside");
            OwnOrbit = own[1];
            StationAt(4363165);
            // As the cell of RaceRivalDock.cs and the runner end a batch.
            string rest = "ship=" + Ship + " station=" + Station + " from=22 docked=0.67 frames=1300 handovers=0 blank=0 jump=0.00 own=" + FlownLoopFolders.JumpingFleaPid + " away=150";
            Typed("TestRunner", "RaceRivalDock measured: " + rest);
            Typed("TestRunner", "RaceRivalDock OK: " + rest);
            Typed("TestRunner", "BATCH_COMPLETE v1 total=1 passed=1 failed=0 skipped=0 category=RaceRivalDock scene=FLIGHT");
            Mark("race58-dock");
            ListRivals(4363230);
            Mark("race58-docked");
            return Written;
        }

        [Fact]
        public void EveryPattern_ReadsWhatTheGameWrites()
        {
            Assert.True(Reds(Played).Count == 0, string.Join("\n", Reds(Played)) + "\n----\n" + Played);
        }

        /// <summary>A launch that is told without its hurry has the ship 17 km behind while it is on its own way.</summary>
        [Fact]
        public void ALaunchWithoutItsHurry_TurnsTheLaneRed()
        {
            Resay(standing => standing.Loops[0].Launches.ForEach(launch => launch.Hurries.Clear()));
            string text = Play();
            Assert.Contains(Reds(text), p => p.Contains("rec=" + Ship) && p.Contains("race58-own-way ut=") && p.Contains("race58-joined ut="));
        }

        /// <summary>What each kind of defect would write instead; every one turns the lane red.</summary>
        [Theory]
        [InlineData("the loop is not drawn", " loopShips=[1-9]", " loopShips=0 notLooped[listed]=1")]
        [InlineData("the ship is late on its own way", "(race58-joined ut=[\\s\\S]*?rec=" + Ship + "/again [^\n]*fromShip=)\\d+", "${1}17012")]
        [InlineData("the ship is not there on its own way", "(race58-joined ut=[\\s\\S]*?)rec=" + Ship + "/again", "$1rec=x")]
        [InlineData("the station is somewhere else on its orbit", "(race58-joined ut=[\\s\\S]*?rec=" + Station + " [^\n]*fromShip=)\\d+", "${1}17012")]
        [InlineData("the ship jumps where it is handed over", "(race58-own-way ut=[\\s\\S]*?rec=" + Ship + "/again [^\n]*fromShip=)\\d+", "${1}17012")]
        [InlineData("the ship is lost where it is handed over", "(race58-own-way ut=[\\s\\S]*?)rec=" + Ship + "/again", "$1rec=x")]
        [InlineData("the ship never docks", "RaceRivalDock OK: .*\n", "")]
        [InlineData("the ship docks beside it", " docked=0\\.67", " docked=3.10")]
        [InlineData("the ship is missing for a frame", "blank=0", "blank=4")]
        [InlineData("the cell found nothing near", "passed=1 failed=0 skipped=0", "passed=0 failed=0 skipped=1")]
        [InlineData("the ship leaves the station it docked with", "(race58-dock ut=[\\s\\S]*?rec=" + Ship + "/again [^\n]*fromShip=)\\d+", "${1}4000")]
        [InlineData("the station is gone after the dock", "(race58-dock ut=[\\s\\S]*?)rec=" + Station, "$1rec=x")]
        [InlineData("the lane gave up", "lane=on", "lane=stopped")]
        [InlineData("a launch is cut short", "(MISSIONMARK label=race58-dock )", "[x] launch is shown in part only: player=p_1 rec=x parts=3\n$1")]
        [InlineData("a ghost is a vessel", "vessel=false", "vessel=true")]
        public void ADefect_TurnsTheLaneRed(string defect, string from, string to)
        {
            AssertRed(Played, defect, from, to);
        }
    }
}
