using System.Globalization;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;
using Xunit;

namespace Parsek.Tests.Race
{
    /// <summary>The lane RACE-50-rivals-long-stay (multiplayer R7-12) before it flies; see <see cref="RaceLaneStage"/>.</summary>
    [Collection("Sequential")]
    public class Race50LaneLogTests : RaceLaneStage
    {
        private const string Ship = "eb85072cf556f8e9dec557f51f5c088d", After = "faf52aaa2a27ef629bac822103d4ea54",
            First = "c8c411208e4684a0dfb14c5a1244ac92", Second = "68795efe2269c8958aff4eed2c9d19d1";

        public Race50LaneLogTests() : base("rival-long-stay", "RACE-50-rivals-long-stay")
        {
        }

        private static string played;

        private string Played => played ?? (played = Play());

        /// <summary>The orbits the lane's two teleports make.</summary>
        internal static OrbitSegment[] Teleported()
        {
            double Read(Group g) => double.Parse(g.Value, CultureInfo.InvariantCulture);
            return Regex.Matches(File.ReadAllText(Race1LaneLogTests.Repo("harness", "scenarios", "RACE-50-rivals-long-stay.toml")),
                "body = \"Kerbin\", sma = \"([0-9.]+)\", inc = \"([0-9.]+)\", axisUT = \"([0-9.]+)\"").Cast<Match>().Select(m => new OrbitSegment
                {
                    bodyName = "Kerbin", semiMajorAxis = Read(m.Groups[1]), inclination = Read(m.Groups[2]), epoch = Read(m.Groups[3]),
                    startUT = Read(m.Groups[3]), endUT = Read(m.Groups[3]) + 1e6,
                }).ToArray();
        }

        private string Play()
        {
            OrbitSegment[] own = Teleported();
            Join("Dan", "fresh-career-d");
            Sync();
            Mark("race50-joined");
            Scene(flight: true);
            OwnOrbit = own[0];
            ListRivals(322261);
            Mark("race50-at-first");
            ListRivals(322341);
            Mark("race50-left-first");
            OwnOrbit = own[1];
            StationAt(326150);
            Cell("100", 702);
            Mark("race50-dock");
            StationAt(327205);
            Cell("0", 230);
            Mark("race50-stays");
            ListRivals(328226);
            Mark("race50-still-there");
            ListRivals(328291);
            Mark("race50-left-second");
            ListRivals(340181);
            Mark("race50-over");
            return Written;
        }

        // As the cell of RaceRivalDock.cs and the runner end a batch.
        private void Cell(string from, int frames)
        {
            string rest = "ship=" + Ship + " station=" + Second + " from=" + from + " docked=0.07 frames=" + frames + " handovers=0 blank=0 jump=0.00 own=" + FlownLoopFolders.JumpingFleaPid + " away=150";
            Typed("TestRunner", "RaceRivalDock measured: " + rest);
            Typed("TestRunner", "RaceRivalDock OK: " + rest);
            Typed("TestRunner", "BATCH_COMPLETE v1 total=1 passed=1 failed=0 skipped=0 category=RaceRivalDock scene=FLIGHT");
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
            Assert.Equal("", GoesOnIn(328226));
            Assert.Equal("ship=eb85/again>faf5/again", GoesOnIn(328228.65));
        }

        /// <summary>What each kind of defect would write instead; every one turns the lane red.</summary>
        [Theory]
        [InlineData("the route is not drawn", " loopShips=2", " loopShips=0 notLooped[listed]=1")]
        [InlineData("the ship does not start at its station", "(race50-joined ut=[\\s\\S]*?rec=" + Ship + "/again [^\n]*fromShip=)\\d+", "${1}900")]
        [InlineData("the ship is not there at its launch", "(race50-joined ut=[\\s\\S]*?)rec=" + Ship + "/again", "$1rec=x")]
        [InlineData("the first station is somewhere else on its orbit", "(race50-joined ut=[\\s\\S]*?rec=" + First + " [^\n]*fromShip=)\\d+", "${1}4055")]
        [InlineData("the ship never leaves the first", "(race50-at-first ut=[\\s\\S]*?rec=" + Ship + "/again [^\n]*fromShip=)\\d+", "${1}150")]
        [InlineData("the first station goes with the ship", "(race50-at-first ut=[\\s\\S]*?rec=" + First + " [^\n]*fromShip=)\\d+", "${1}2589")]
        [InlineData("the ship never reaches the second", "RaceRivalDock OK: [^\n]* from=100 .*\n", "")]
        [InlineData("the ship docks beside it", " from=100 docked=0\\.07", " from=100 docked=3.10")]
        [InlineData("the ship was docked before it was watched", " from=100", " from=0")]
        [InlineData("the ship is not at the station in the middle of its stay", "RaceRivalDock OK: [^\n]* from=0 .*\n", "")]
        [InlineData("there the cell found nothing near", "(from=0 [\\s\\S]*?)passed=1 failed=0 skipped=0(?=[\\s\\S]*race50-stays)", "$1passed=0 failed=0 skipped=1")]
        [InlineData("the ship is lost while it stays", "(from=0 [^\n]*)blank=0", "${1}blank=4")]
        [InlineData("the ship leaves too early", "(race50-stays ut=[\\s\\S]*?)rec=" + Ship + "/again", "$1rec=x")]
        [InlineData("the ship is off its station at the end of the stay", "(race50-stays ut=[\\s\\S]*?rec=" + Ship + "/again [^\n]*fromShip=)\\d+", "${1}900")]
        [InlineData("the ship never leaves the second", "(race50-still-there ut=[\\s\\S]*?rec=" + After + "/again [^\n]*fromShip=)\\d+", "${1}150")]
        [InlineData("the second station goes with the ship", "(race50-still-there ut=[\\s\\S]*?)rec=" + Second, "$1rec=x")]
        [InlineData("the ship stays when its run is over", "(.*MISSIONMARK label=race50-over)",
            "[x] listhandles rivalGhost index=1 rec=" + After + "/again player=p_111111 body=Kerbin\n$1")]
        [InlineData("the lane gave up", "lane=on", "lane=stopped")]
        [InlineData("a launch is cut short", "(MISSIONMARK label=race50-dock)", "[x] launch is shown in part only: player=p_1 rec=x parts=3\n$1")]
        [InlineData("a ghost is a vessel", "vessel=false", "vessel=true")]
        public void ADefect_TurnsTheLaneRed(string defect, string from, string to)
        {
            AssertRed(Played, defect, from, to);
        }
    }
}
