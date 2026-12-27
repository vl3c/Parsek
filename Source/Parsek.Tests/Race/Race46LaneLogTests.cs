using Xunit;

namespace Parsek.Tests.Race
{
    /// <summary>The lane RACE-46-friends-station-dock (multiplayer R7-12) before it flies; see <see cref="RaceLaneStage"/>.</summary>
    [Collection("Sequential")]
    public class Race46LaneLogTests : RaceLaneStage
    {
        private const string Ship = "054779bbffb42ecdea923d05f37f92fb", Station = "dca6b2c553fce174a3f4d33f2a342b1c";

        public Race46LaneLogTests() : base("friend-station-loop", "RACE-46-friends-station-dock")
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
                Mark("race46-joined");
                Scene(flight: true);
                Typed("TestCommands", Parsek.TestCommands.TestCommandEditorRoute.FormatLaunchCompleteLine("Jumping Flea", FlownLoopFolders.JumpingFleaPid, "LaunchPad",
                    "PRELAUNCH", 6.2));
                ListRivals(114800);
                Mark("race46-first-dock");
                // As the cell of RaceRivalDock.cs and the runner end a batch.
                string rest = "ship=" + Ship + " station=" + Station + " from=100 docked=0.02 frames=702 blank=0 jump=0.00 own=" + FlownLoopFolders.JumpingFleaPid + " away=125";
                Typed("TestRunner", "RaceRivalDock measured: " + rest);
                Typed("TestRunner", "RaceRivalDock OK: " + rest);
                Typed("TestRunner", "BATCH_COMPLETE v1 total=1 passed=1 failed=0 skipped=0 category=RaceRivalDock scene=FLIGHT");
                Mark("race46-dock");
                FromShip[Ship] = FromShip[Station] = 127.3;
                ListRivals(163098);
                Mark("race46-docked");
                FromShip.Clear();
                ListRivals(167065);
                Mark("race46-home");
                ListRivals(167095);
                Mark("race46-over");
                return played = Written;
            }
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
            Assert.Equal("", GoesOnIn(163688));
            Assert.Equal("ship=0547/again>a716/again", GoesOnIn(163690.12));
        }

        /// <summary>What each kind of defect would write instead; every one turns the lane red.</summary>
        [Theory]
        [InlineData("the loop is not drawn", " loopShips=7", " loopShips=0 notLooped[listed]=1")]
        [InlineData("a ship of the loop is missing", " loopShips=7", " loopShips=6")]
        [InlineData("the player's ship has another id than the station", "pid=2905720181", "pid=2905720182")]
        [InlineData("the first launch docks at the player's ship on the pad", "(race46-joined[\\s\\S]*?rec=" + Ship + "/again [^\n]*iconAlt=)\\d+", "${1}71")]
        [InlineData("the first launch is somewhere else over Kerbin", "(race46-joined[\\s\\S]*?rec=" + Ship + "/again [^\n]*iconAlt=)\\d+", "${1}120000")]
        [InlineData("the station is the player's ship on the pad", "(race46-joined[\\s\\S]*?rec=" + Station + " [^\n]*iconAlt=)\\d+", "${1}71")]
        [InlineData("the sixth launch never comes", ".*loop ship [^\n]* launch=5 .*\n", "")]
        [InlineData("the ship never reaches the station", "RaceRivalDock OK: .*\n", "")]
        [InlineData("the ship was docked before it was watched", " from=100", " from=0")]
        [InlineData("the ship docks beside the station", "docked=0\\.02", "docked=3.10")]
        [InlineData("nothing was near", "passed=1 failed=0 skipped=0", "passed=0 failed=0 skipped=1")]
        [InlineData("docked, the ship is at the player's own", "(race46-dock ut=[\\s\\S]*?rec=" + Ship + "/again [^\n]*fromShip=)127", "${1}0")]
        [InlineData("docked, both are at the player's own", "fromShip=127", "fromShip=0")]
        [InlineData("the ship does not come home", "(race46-docked ut=[\\s\\S]*?rivalGhost index=\\d )rec=3f196f1e", "$1rec=x")]
        [InlineData("the ship stays after it is over", "(.*MISSIONMARK label=race46-over)",
            "[x] listhandles rivalGhost index=1 rec=3f196f1eb84f0f79f59b73557ac19dcf/again player=p_111111 body=Kerbin\n$1")]
        [InlineData("the station goes with the ship", "(race46-home ut=[\\s\\S]*?)rec=" + Station, "$1rec=x")]
        [InlineData("the lane gave up", "lane=on", "lane=stopped")]
        [InlineData("a launch is cut short", "(MISSIONMARK label=race46-dock)", "[x] launch is shown in part only: player=p_1 rec=x parts=3\n$1")]
        [InlineData("a ghost is a vessel", "vessel=false", "vessel=true")]
        public void ADefect_TurnsTheLaneRed(string defect, string from, string to)
        {
            AssertRed(Played, defect, from, to);
        }
    }
}
