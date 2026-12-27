using System.Linq;
using Xunit;

namespace Parsek.Tests.Race
{
    /// <summary>The lane RACE-38-back-after-weeks before it flies; see <see cref="RaceLaneStage"/>.</summary>
    [Collection("Sequential")]
    public class Race38LaneLogTests : RaceLaneStage
    {
        public Race38LaneLogTests() : base("weeks-away", "RACE-38-back-after-weeks")
        {
        }

        private static string played;

        private string Played
        {
            get
            {
                if (played != null)
                    return played;
                Overlay("cs-career/slot0", "fresh-career");
                Sync();
                ListBoard();
                Mark("race38-synced");
                Scene(flight: true);
                Mark("race38-on-pad");
                for (double ut = 21600; ut < 972000; ut += 3000)
                    ListRivals(ut);
                Mark("race38-day-45");
                Typed("RivalLane", "lane cost: flights=30 ghosts=15 onMap=15 opened=30 refused=0 frames=590 meanMs=0.84 longestMs=6.1");
                ListRivals(972025);
                Mark("race38-all-there");
                Station(972200);
                Mark("race38-end");
                return played = Written;
            }
        }

        [Fact]
        public void EveryPattern_ReadsWhatTheGameWrites()
        {
            Assert.True(Reds(Played).Count == 0, string.Join("\n", Reds(Played)) + "\n----\n"
                + string.Join("\n", Played.Split('\n').Where(l => !l.Contains("listhandles rival"))));
        }

        /// <summary>What each kind of defect would write instead; every one turns the lane red.</summary>
        [Theory]
        [InlineData("a file is missing", "rival2=(p_3{32}),10,10,(\\d+)/\\d+", "rival2=$1,10,10,$2/99")]
        [InlineData("one friend is not there", "rivals=3 rival1=\\S+ rival2=\\S+ rival3=\\S+", "rivals=2 rival1=x rival2=y")]
        [InlineData("a first went to the later one", "id=Kerbin/Orbit holders=p_2{32} names='Bob'", "id=Kerbin/Orbit holders=p_3 names='Cora'")]
        [InlineData("a flight cannot be played", "unplayable=0", "unplayable=1")]
        [InlineData("some flights are not known", "lane built flights=30", "lane built flights=24")]
        [InlineData("a friend's last ship is not on the map", ".*map vessel built [^\n]*rec=cora-9 [^\n]*\n", "")]
        [InlineData("the lander is not on the Mun", "rec=dan-9 (pid=\\S+ place=\\S+) body=Mun", "rec=dan-9 $1 body=Kerbin")]
        [InlineData("a ship did not outlive the warp", "onMap=15", "onMap=14")]
        [InlineData("the game is slow", "meanMs=0.84", "meanMs=5.10")]
        [InlineData("a flight's files are refused", "(MISSIONMARK label=race38-day-45)", "[RivalLane] Payload refused: player=p_2 rec=bob-4\n$1")]
        [InlineData("one is missing in the Tracking Station", "(race38-all-there[\\s\\S]*?)map vessel built [^\n]*rec=dan-9 [^\n]*\n", "$1")]
        [InlineData("a ghost is a vessel", "vessel=false", "vessel=true")]
        [InlineData("the lane gives up", "lane=on", "lane=stopped")]
        public void ADefect_TurnsTheLaneRed(string defect, string from, string to)
        {
            AssertRed(Played, defect, from, to);
        }
    }
}
