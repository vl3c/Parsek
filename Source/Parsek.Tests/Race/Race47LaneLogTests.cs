using System.IO;
using Xunit;

namespace Parsek.Tests.Race
{
    /// <summary>The lane RACE-47-friends-supply-route (multiplayer R7-12) before it flies; see <see cref="RaceLaneStage"/>.</summary>
    [Collection("Sequential")]
    public class Race47LaneLogTests : RaceLaneStage
    {
        private const string Ship = "054779bbffb42ecdea923d05f37f92fb", Station = "dca6b2c553fce174a3f4d33f2a342b1c";

        public Race47LaneLogTests() : base("friend-supply-route", "RACE-47-friends-supply-route")
        {
        }

        private static string played;

        private string Played => played ?? (played = Play("friend-supply-route-paused"));

        /// <param name="later">The shared folder as it is when the player is back at the Space Center.</param>
        private string Play(string later)
        {
            Join("Dan", "fresh-career-d");
            Sync();
            Mark("race47-joined");
            Scene(flight: true);
            StationAt(163085);
            // As the cell of RaceRivalDock.cs and the runner end a batch.
            string rest = "ship=" + Ship + " station=" + Station + " from=100 docked=0.99 frames=702 blank=0 jump=0.00 own=" + FlownLoopFolders.JumpingFleaPid + " away=123";
            Typed("TestRunner", "RaceRivalDock measured: " + rest);
            Typed("TestRunner", "RaceRivalDock OK: " + rest);
            Typed("TestRunner", "BATCH_COMPLETE v1 total=1 passed=1 failed=0 skipped=0 category=RaceRivalDock scene=FLIGHT");
            Mark("race47-dock");
            ListRivals(163095);
            Mark("race47-docked");
            ListRivals(170325);
            Mark("race47-stayed-home");
            ListRivals(177570);
            Mark("race47-second-dock");
            Scene(flight: false);
            LayFolder(later);
            Sync();
            Mark("race47-paused");
            Station(177600);
            StationAt(180300);
            Mark("race47-under-way");
            StationAt(180405);
            // The map takes its icon away some seconds after the row has ended.
            Typed(RivalFlight.LogTag, "map vessel removed player=p_" + new string('1', 32) + " rec=" + Ship + " pid=1002 reason=not-drawn");
            Mark("race47-gone");
            StationAt(192060);
            Mark("race47-no-ship");
            return Written;
        }

        [Fact]
        public void EveryPattern_ReadsWhatTheGameWrites()
        {
            Assert.True(Reds(Played).Count == 0, string.Join("\n", Reds(Played)) + "\n----\n" + Played);
        }

        /// <summary>What each kind of defect would write instead; every one turns the lane red.</summary>
        [Theory]
        [InlineData("the route is not drawn", " loopShips=3", " loopShips=0 notLooped[listed]=1")]
        [InlineData("a ship of the launch is missing", " loopShips=3", " loopShips=2")]
        [InlineData("the ship never reaches the station", "RaceRivalDock OK: .*\n", "")]
        [InlineData("the ship was docked before it was watched", " from=100", " from=0")]
        [InlineData("the ship docks beside the station", "docked=0\\.99", "docked=3.10")]
        [InlineData("the ship is lost on its way in", "blank=0", "blank=4")]
        [InlineData("nothing was near", "passed=1 failed=0 skipped=0", "passed=0 failed=0 skipped=1")]
        [InlineData("the ship stays when its run is over", "(.*MISSIONMARK label=race47-docked)",
            "[x] listhandles rivalGhost index=0 rec=" + Ship + "/again player=p_111111 body=Kerbin\n$1")]
        [InlineData("the station goes with the ship", "(race47-dock ut=[\\s\\S]*?)rec=" + Station, "$1rec=x")]
        [InlineData("the station is gone while no ship comes", "(race47-docked ut=[\\s\\S]*?)rec=" + Station, "$1rec=x")]
        [InlineData("the third launch never comes", ".*loop ship [^\n]* launch=1 .*\n", "")]
        [InlineData("the third is not drawn", "(race47-stayed-home ut=[\\s\\S]*?)rec=" + Ship + "/again", "$1rec=x")]
        [InlineData("the third is somewhere else over Kerbin", "(race47-stayed-home ut=[\\s\\S]*?rec=" + Ship + "/again [^\n]*iconAlt=)\\d+", "${1}120000")]
        [InlineData("the later share is not taken in", ",4,9,19/19", ",3,9,19/19")]
        [InlineData("the Tracking Station has no station", "map vessel built [^\n]*rec=" + Station + " .*\n", "")]
        [InlineData("the fourth is not on the map", ".*map vessel built [^\n]* loop=true.*\n", "")]
        [InlineData("the fourth flies on after the pause", ".*map vessel removed [^\n]*\n", "")]
        [InlineData("another ship comes after the pause", "(.*MISSIONMARK label=race47-no-ship)", "[x] map vessel built player=p_1 rec=" + Ship + " pid=9 loop=true\n$1")]
        [InlineData("the lane gave up", "lane=on", "lane=stopped")]
        [InlineData("a launch is cut short", "(MISSIONMARK label=race47-dock)", "[x] launch is shown in part only: player=p_1 rec=x parts=3\n$1")]
        [InlineData("a ghost is a vessel", "vessel=false", "vessel=true")]
        public void ADefect_TurnsTheLaneRed(string defect, string from, string to)
        {
            AssertRed(Played, defect, from, to);
        }

        /// <summary>Ada's first share, before her second ship stayed home, is the newest one there is.</summary>
        [Fact]
        public void AFolderThatNeverSaysTheSecondStayedHome_TurnsTheLaneRed()
        {
            string standings = Path.Combine(SharedPath, "players", "p_" + new string('1', 32), "standings");
            File.Delete(Path.Combine(standings, "000002.pstd"));
            File.Delete(Path.Combine(standings, "000003.pstd"));
            Assert.Contains(Reds(Play("friend-supply-route-paused")), p => p.StartsWith("MISSIONMARK label=race47-docked ") && p.EndsWith("race47-stayed-home ut="));
        }

        [Fact]
        public void AFolderThatNeverHearsOfThePause_TurnsTheLaneRed()
        {
            var reds = Reds(Play("friend-supply-route"));
            Assert.Contains(reds, p => p.StartsWith("MISSIONMARK label=race47-paused ") && p.Contains("until=180395"));
            Assert.Contains(reds, p => p.StartsWith("MISSIONMARK label=race47-gone "));
        }
    }
}
