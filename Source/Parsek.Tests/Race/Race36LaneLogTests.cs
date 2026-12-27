using Xunit;

namespace Parsek.Tests.Race
{
    /// <summary>The lane RACE-36-beside-a-friends-station before it flies; see <see cref="RaceLaneStage"/>.</summary>
    [Collection("Sequential")]
    public class Race36LaneLogTests : RaceLaneStage
    {
        public Race36LaneLogTests() : base("friend-nearby", "RACE-36-beside-a-friends-station")
        {
        }

        private static string played;

        private string Played
        {
            get
            {
                if (played != null)
                    return played;
                ParsekGameModeGate.ModeOverrideForTesting = Game.Modes.SANDBOX;
                Overlay("plain-sandbox/slot0", "fresh-sandbox");
                Sync();
                ListRivals();
                Mark("race36-synced");
                Scene(flight: true);
                FromShip["bob-station"] = 296.4;
                ListRivals(1520);
                Mark("race36-beside");
                Watched("frames=290 blank=0 jump=0.02 swing=0.01 drift=0.08 overEnd=false");
                Mark("race36-smooth");
                Watched("frames=2205 blank=0 jump=0.03 swing=0.33 drift=0.71 overEnd=true");
                ListRivals(9010);
                Mark("race36-end");
                return played = Written;
            }
        }

        /// <summary>As the cell of <c>RaceRivalBeside.cs</c> and the runner end a batch.</summary>
        private void Watched(string rest)
        {
            Typed("TestRunner", "RaceRivalBeside measured: rec=bob-station away=296 " + rest);
            Typed("TestRunner", "RaceRivalBeside OK: rec=bob-station away=296 " + rest);
            Typed("TestRunner", "BATCH_COMPLETE v1 total=1 passed=1 failed=0 skipped=0 category=RaceRivalBeside scene=FLIGHT");
        }

        [Fact]
        public void EveryPattern_ReadsWhatTheGameWrites()
        {
            Assert.True(Reds(Played).Count == 0, string.Join("\n", Reds(Played)) + "\n----\n" + Played);
        }

        /// <summary>What each kind of defect would write instead; every one turns the lane red.</summary>
        [Theory]
        [InlineData("a file is missing", "rival1=(p_2{32}),2,2,(\\d+)/\\d+", "rival1=$1,2,2,$2/99")]
        [InlineData("a flight cannot be played", "unplayable=0", "unplayable=1")]
        [InlineData("the station has no model", "mesh=true", "mesh=false")]
        [InlineData("the station is a warp away", "fromShip=\\d+", "fromShip=1733")]
        [InlineData("the station stands in the ship", "fromShip=\\d+", "fromShip=12")]
        [InlineData("it shakes", "RaceRivalBeside OK: [^\n]*overEnd=false\n", "")]
        [InlineData("it is gone when the recording ends", "RaceRivalBeside OK: [^\n]*overEnd=true\n", "")]
        [InlineData("the end was not watched", "overEnd=true", "overEnd=false")]
        [InlineData("nothing was near", "passed=1 failed=0 skipped=0", "passed=0 failed=0 skipped=1")]
        [InlineData("nothing is left of it", "(race36-smooth[\\s\\S]*?)listhandles rivalGhost [^\n]*\n", "$1")]
        [InlineData("a ghost is a vessel", "vessel=false", "vessel=true")]
        [InlineData("a ghost touches things", "colliders=0", "colliders=2")]
        [InlineData("a ghost relays", "commNet=false", "commNet=true")]
        [InlineData("the lane gives up", "lane=on", "lane=stopped")]
        public void ADefect_TurnsTheLaneRed(string defect, string from, string to)
        {
            AssertRed(Played, defect, from, to);
        }
    }
}
