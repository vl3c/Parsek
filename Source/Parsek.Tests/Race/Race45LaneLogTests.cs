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
            // As the flight of 2026-12-27 had it: sixteen built, two whose ship is too far off by now.
            MostGhosts = 18;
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
            Typed("RivalLane", "lane cost: flights=60 ghosts=16 onMap=42 opened=30 refused=24 frames=590 meanMs=" + meanMs + " longestMs=93.5");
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
        [InlineData("too few are on the map", "onMap=42", "onMap=41")]
        [InlineData("the game is slow", "meanMs=0.91", "meanMs=5.10")]
        [InlineData("the game is slow after the warp", "meanMs=0.92", "meanMs=12.10")]
        [InlineData("the flight scene draws none", " ghosts=16 ", " ghosts=0 ")]
        [InlineData("the engine plays none", " lane=on ghosts=\\d+", " lane=on ghosts=0")]
        [InlineData("one is missing in the Tracking Station", "(station lane built[\\s\\S]*?).*map vessel built [^\n]*\n", "$1")]
        [InlineData("the lane gives up", "lane=on", "lane=stopped")]
        [InlineData("a ghost is a vessel", "vessel=false", "vessel=true")]
        public void ADefect_TurnsTheLaneRed(string defect, string from, string to)
        {
            AssertRed(Played, defect, from, to);
        }

        /// <summary>
        /// Eighteen flights left a craft in space, six of them on their way out of the Mun's reach. Those are gone where they cross its
        /// edge, as no shared file says where they go next (design 7.7): the map has all eighteen before that and twelve after it, the
        /// Tracking Station has the same twelve, and what it shows of those six is their loops.
        /// </summary>
        [Fact]
        public void TheSixThatFlewPastTheMun_AreGoneOnceTheyLeaveItsReach()
        {
            Join("Dan", "fresh-career-d");
            Sync();
            foreach ((double ut, int left) in new[] { (51000.0, 18), (52000.0, 12), (99900.0, 12) })
            {
                Mark("at-" + ut);
                Scene(flight: true);
                ListRivals(ut);
                string[] built = BuiltSince("at-" + ut);
                Assert.Equal(left, built.Count(l => !l.EndsWith(" loop=true")));
                Assert.Equal(left - 12, built.Count(l => !l.EndsWith(" loop=true") && l.Contains(" body=Mun ")));
            }
            Assert.Equal(42, BuiltSince("at-99900").Length);
            Assert.Contains(" leftovers=18 ", Written);

            Mark("station");
            Station(1000500);
            string[] seen = BuiltSince("station");
            Assert.Equal((42, 30), (seen.Length, seen.Count(l => l.EndsWith(" loop=true"))));
            string[] past = seen.Where(l => new[] { 4, 5, 6, 7, 8, 9 }.Any(n => l.Contains(" rec=ada-" + n + " "))).ToArray();
            Assert.Equal(6, past.Length);
            Assert.All(past, l => Assert.Matches(" place=Orbit body=Kerbin .* loop=true$", l));
        }

        private string[] BuiltSince(string mark)
        {
            return Written.Substring(Written.IndexOf("MISSIONMARK label=" + mark + " ut=")).Split('\n').Where(l => l.Contains("map vessel built ")).ToArray();
        }
    }
}
