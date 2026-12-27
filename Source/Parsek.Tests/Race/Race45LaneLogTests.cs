using System.Linq;
using Xunit;

namespace Parsek.Tests.Race
{
    /// <summary>The lane RACE-45-thirty-loops (multiplayer R7-12) before it flies; see <see cref="RaceLaneStage"/>.</summary>
    [Collection("Sequential")]
    public class Race45LaneLogTests : RaceLaneStage
    {
        public Race45LaneLogTests() : base("thirty-loops", "RACE-45-thirty-loops")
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
                Mark("race45-joined");
                Scene(flight: true);
                ListRivals(99860);
                Mark("race45-under-way");
                Cost("0.91");
                ListRivals(99900);
                Mark("race45-steady");
                ListRivals(999860);
                Mark("race45-warped");
                Cost("0.92");
                ListRivals(999900);
                Mark("race45-steady-again");
                Scene(flight: false);
                Station(1000500);
                Mark("race45-station");
                return played = Written;
            }
        }

        private void Cost(string meanMs)
        {
            Typed("RivalLane", "lane cost: flights=60 ghosts=0 onMap=48 opened=30 refused=0 frames=590 meanMs=" + meanMs + " longestMs=6.1");
        }

        [Fact]
        public void EveryPattern_ReadsWhatTheGameWrites()
        {
            Assert.True(Reds(Played).Count == 0, string.Join("\n", Reds(Played)) + "\n----\n"
                + string.Join("\n", Played.Split('\n').Where(l => !l.Contains("listhandles rival"))));
        }

        /// <summary>What each kind of defect would write instead; every one turns the lane red.</summary>
        [Theory]
        [InlineData("a loop is left out", " loopShips=30", " loopShips=29 notLooped[no-flight]=1")]
        [InlineData("a flight cannot be played", "unplayable=0", "unplayable=1")]
        [InlineData("a loop of one friend is not on the map", ".*map vessel built [^\n]*rec=cora-9 [^\n]*\n", "")]
        [InlineData("too few are on the map", "onMap=48", "onMap=47")]
        [InlineData("the game is slow", "meanMs=0.91", "meanMs=5.10")]
        [InlineData("the game is slow after the warp", "meanMs=0.92", "meanMs=12.10")]
        [InlineData("a loop has no ship", "ghosts=48", "ghosts=47")]
        [InlineData("one is missing in the Tracking Station", "(station lane built[\\s\\S]*?).*map vessel built [^\n]*\n", "$1")]
        [InlineData("the lane gives up", "lane=on", "lane=stopped")]
        [InlineData("a ghost is a vessel", "vessel=false", "vessel=true")]
        public void ADefect_TurnsTheLaneRed(string defect, string from, string to)
        {
            AssertRed(Played, defect, from, to);
        }
    }
}
