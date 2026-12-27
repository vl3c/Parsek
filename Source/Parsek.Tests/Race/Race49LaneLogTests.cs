using System.Globalization;
using System.IO;
using System.Text.RegularExpressions;
using Xunit;

namespace Parsek.Tests.Race
{
    /// <summary>The lane RACE-49-friends-mun-station (multiplayer R7-12) before it flies; see <see cref="RaceLaneStage"/>.</summary>
    [Collection("Sequential")]
    public class Race49LaneLogTests : RaceLaneStage
    {
        private const string Ship = "5a245a81a93606a95938031a39c1b65f", Docked = "a6382b2dcb5f778a544e29c98d3e752c", Station = "d7de4d19bbfcb913a53a293d250b3315";

        public Race49LaneLogTests() : base("friend-mun-station-loop", "RACE-49-friends-mun-station")
        {
        }

        private static string played;

        private string Played => played ?? (played = Play());

        /// <summary>The orbit the lane's teleport makes.</summary>
        internal static OrbitSegment Teleported()
        {
            Match said = Regex.Match(File.ReadAllText(Race1LaneLogTests.Repo("harness", "scenarios", "RACE-49-friends-mun-station.toml")),
                "body = \"Mun\", sma = \"([0-9.]+)\", axisUT = \"([0-9.]+)\"");
            double sma = double.Parse(said.Groups[1].Value, CultureInfo.InvariantCulture), at = double.Parse(said.Groups[2].Value, CultureInfo.InvariantCulture);
            return new OrbitSegment { bodyName = "Mun", semiMajorAxis = sma, epoch = at, startUT = at, endUT = at + 1e6 };
        }

        private string Play()
        {
            Join("Dan", "fresh-career-d");
            Sync();
            Mark("race49-joined");
            Scene(flight: true);
            ListRivals(235002);
            Mark("race49-comes-in");
            OwnOrbit = Teleported();
            ListRivals(238766);
            Mark("race49-comes-over");
            // As the cell of RaceRivalDock.cs and the runner end a batch.
            string rest = "ship=" + Ship + " station=" + Docked + " from=100 docked=1.00 frames=702 blank=0 jump=0.00 own=" + FlownLoopFolders.JumpingFleaPid + " away=592";
            Typed("TestRunner", "RaceRivalDock measured: " + rest);
            Typed("TestRunner", "RaceRivalDock OK: " + rest);
            Typed("TestRunner", "BATCH_COMPLETE v1 total=1 passed=1 failed=0 skipped=0 category=RaceRivalDock scene=FLIGHT");
            Mark("race49-dock");
            ListRivals(238906);
            Mark("race49-docked");
            ListRivals(239511);
            Mark("race49-stays");
            ListRivals(239576);
            Mark("race49-over");
            return Written;
        }

        [Fact]
        public void EveryPattern_ReadsWhatTheGameWrites()
        {
            Assert.True(Reds(Played).Count == 0, string.Join("\n", Reds(Played)) + "\n----\n" + Played);
        }

        /// <summary>The recording of the docked ships has no place in the loop (<see cref="RivalSeams"/>).</summary>
        [Fact]
        public void TheShipGoesOn_WhereItLeavesItsStation()
        {
            Join("Dan", "fresh-career-d");
            Sync();
            Scene(flight: true);
            Assert.Equal("", GoesOnIn(239499));
            Assert.Equal("ship=5a24/again>a638/again", GoesOnIn(239501.03));
        }

        /// <summary>What each kind of defect would write instead; every one turns the lane red.</summary>
        [Theory]
        [InlineData("the loop is not drawn", " loopShips=5", " loopShips=0 notLooped[listed]=1")]
        [InlineData("a ship of the loop is missing", " loopShips=5", " loopShips=4")]
        [InlineData("the fourth launch never comes", ".*loop ship [^\n]* launch=3 .*\n", "")]
        [InlineData("the ship is still at Kerbin", "(race49-joined[\\s\\S]*?/again [^\n]*iconBody=)Mun", "${1}Kerbin")]
        [InlineData("the ship is not in the station's plane", "(race49-comes-in ut=[\\s\\S]*?rec=" + Ship + "/again [^\n]*fromShip=)\\d+", "${1}3055")]
        [InlineData("the station is somewhere else on its orbit", "(race49-comes-in ut=[\\s\\S]*?rec=" + Station + " [^\n]*fromShip=)\\d+", "${1}4055")]
        [InlineData("the ship never reaches the station", "RaceRivalDock OK: .*\n", "")]
        [InlineData("the ship was docked before it was watched", " from=100", " from=0")]
        [InlineData("the ship docks beside the station", "docked=1\\.00", "docked=3.10")]
        [InlineData("nothing was near", "passed=1 failed=0 skipped=0", "passed=0 failed=0 skipped=1")]
        [InlineData("docked, the ship is at the player's own", "(race49-dock ut=[\\s\\S]*?rec=" + Ship + "/again [^\n]*fromShip=)\\d+", "${1}0")]
        [InlineData("the ship leaves before its launch is over", "(race49-docked ut=[\\s\\S]*?)rec=" + Docked + "/again", "$1rec=x")]
        [InlineData("the ship stays after it is over", "(.*MISSIONMARK label=race49-over)",
            "[x] listhandles rivalGhost index=1 rec=" + Docked + "/again player=p_111111 body=Mun\n$1")]
        [InlineData("the station goes with the ship", "(race49-stays ut=[\\s\\S]*?)rec=" + Station, "$1rec=x")]
        [InlineData("the lane gave up", "lane=on", "lane=stopped")]
        [InlineData("a launch is cut short", "(MISSIONMARK label=race49-dock)", "[x] launch is shown in part only: player=p_1 rec=x parts=3\n$1")]
        [InlineData("a ghost is a vessel", "vessel=false", "vessel=true")]
        public void ADefect_TurnsTheLaneRed(string defect, string from, string to)
        {
            AssertRed(Played, defect, from, to);
        }

        [Fact]
        public void AFolderWhoseLaunchesSayNoTilt_TurnsTheLaneRed()
        {
            Resay(standing => standing.Loops[0].Launches.ForEach(launch => launch.Tilts.Clear()));
            string red = Assert.Single(Reds(Play()));
            Assert.Contains("race49-comes-over", red);
            Assert.Contains("rec=" + Ship, red);
        }
    }
}
