using Xunit;

namespace Parsek.Tests.Race
{
    /// <summary>The lane RACE-37-beside-a-friends-lander before it flies; see <see cref="RaceLaneStage"/>.</summary>
    [Collection("Sequential")]
    public class Race37LaneLogTests : RaceLaneStage
    {
        public Race37LaneLogTests() : base("friend-nearby", "RACE-37-beside-a-friends-lander")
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
                Overlay("plain-sandbox/slot0", "mun-landing-recorded");
                Sync();
                Mark("race37-synced");
                Typed("TestCommands", "switchclick complete site=ts targetPid=2708531065 targetName=Munbug intentId=x route=stock-fly-control activeVesselPid=2708531065 switched=true");
                Scene(flight: true);
                Mark("race37-on-the-mun");
                FromShip["bob-lander"] = 1204;
                ListRivals(24160);
                Mark("race37-coming-down");
                Typed("RivalLane", "flag up player=" + Bob + " rec=bob-lander body=Mun lat=0.7746 lon=-124.6945 alt=3850.0 ownPicture=True");
                FromShip["bob-lander"] = 30.9;
                ListRivals(24320);
                Mark("race37-landed");
                Typed("TestRunner", "RaceRivalBeside OK: rec=bob-lander away=31 frames=1380 blank=0 jump=0.01 swing=0.02 drift=0.00 overEnd=true");
                Typed("TestRunner", "BATCH_COMPLETE v1 total=1 passed=1 failed=0 skipped=0 category=RaceRivalBeside scene=FLIGHT");
                Mark("race37-stays");
                ListRivals(2141045);
                Mark("race37-end");
                return played = Written;
            }
        }

        private static readonly string Bob = "p_" + new string('2', 32);

        [Fact]
        public void EveryPattern_ReadsWhatTheGameWrites()
        {
            Assert.True(Reds(Played).Count == 0, string.Join("\n", Reds(Played)) + "\n----\n" + Played);
        }

        /// <summary>What each kind of defect would write instead; every one turns the lane red.</summary>
        [Theory]
        [InlineData("a file is missing", "rival1=(p_2{32}),2,2,(\\d+)/\\d+", "rival1=$1,2,2,$2/99")]
        [InlineData("she does not get into her ship", "switched=true", "switched=false")]
        [InlineData("he does not come down", "(race37-on-the-mun[\\s\\S]*?)listhandles rivalGhost [^\n]*\n", "$1")]
        [InlineData("the lander has no model", "mesh=true", "mesh=false")]
        [InlineData("the lander stands elsewhere", "fromShip=31", "fromShip=812")]
        [InlineData("the lander stays in the air", "(race37-coming-down[\\s\\S]*?rec=bob-lander player=\\S+ body=Mun) alt=\\d+", "$1 alt=5120")]
        [InlineData("no flag", ".*flag up [^\n]*\n", "")]
        [InlineData("the flag is under the ship", "lon=-124.6945", "lon=-124.6965")]
        [InlineData("it is gone when the recording ends", "RaceRivalBeside OK: [^\n]*\n", "")]
        [InlineData("it is gone after a long warp", "(race37-stays[\\s\\S]*?)listhandles rivalGhost [^\n]*\n", "$1")]
        [InlineData("her ship is hit", "(MISSIONMARK label=race37-landed)", "mk1-3pod Exploded!! - blast awesomeness: 0.5\n$1")]
        [InlineData("a ghost is a vessel", "vessel=false", "vessel=true")]
        [InlineData("a ghost touches things", "colliders=0", "colliders=2")]
        [InlineData("the lane gives up", "lane=on", "lane=stopped")]
        public void ADefect_TurnsTheLaneRed(string defect, string from, string to)
        {
            AssertRed(Played, defect, from, to);
        }
    }
}
