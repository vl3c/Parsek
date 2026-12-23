using Xunit;

namespace Parsek.Tests.Race
{
    /// <summary>The lane RACE-3-rival-ghosts-flight (multiplayer T-26) before it flies; see <see cref="RaceLaneStage"/>.</summary>
    [Collection("Sequential")]
    public class Race3LaneLogTests : RaceLaneStage
    {
        public Race3LaneLogTests() : base("rival-station", "RACE-3-rival-ghosts-flight")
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
                ListRivals();
                Mark("race3-joined");
                Scene(flight: true);
                ListRivals(40);
                Mark("race3-on-pad");
                ListRivals(1305);
                Mark("race3-station");
                ListRivals(38305);
                Mark("race3-before-mun");
                ListRivals(45005);
                Mark("race3-at-mun");
                ListRivals(70505);
                Mark("race3-landed");
                Scene(false, true);
                Sync();
                Mark("race3-rewound");
                Scene(flight: true);
                ListRivals(1305);
                Mark("race3-again");
                return played = Written;
            }
        }

        [Fact]
        public void EveryPattern_ReadsWhatTheGameWrites()
        {
            Assert.True(Reds(Played).Count == 0, string.Join("\n", Reds(Played)) + "\n----\n" + Played);
        }

        /// <summary>What each kind of defect would write instead; every one turns the lane red.</summary>
        [Theory]
        [InlineData("a file is missing", "rival1=(p_1{32}),3,3,9/9", "rival1=$1,3,3,8/9")]
        [InlineData("a flight cannot be played", "unplayable=0", "unplayable=1")]
        [InlineData("the station is not in its orbit", "(rec=ada-station [^\n]*) alt=\\d+", "$1 alt=0")]
        [InlineData("the station has no icon", ".*map vessel built [^\n]*ada-station.*\n", "")]
        [InlineData("the station goes when its recording ends", "(ut=38305[\\s\\S]*?)rivalGhost index=1 rec=ada-station", "$1rivalGhost index=1 rec=x")]
        [InlineData("the probe never reaches the Mun", "(ada-mun [^\n]*)body=Mun", "$1body=Kerbin")]
        [InlineData("the lander is under the ground", "rec=ada-lander ([^\n]*) alt=\\d+", "rec=ada-lander $1 alt=0")]
        [InlineData("a ghost is a vessel", "vessel=false", "vessel=true")]
        [InlineData("a ghost touches things", "colliders=0", "colliders=2")]
        [InlineData("a ghost relays", "commNet=false", "commNet=true")]
        [InlineData("the lane gives up", "lane=on", "lane=stopped")]
        [InlineData("the rewind loses the rival", "(race3-landed[\\s\\S]*?)rivals=1 rival1=\\S+", "$1rivals=0")]
        [InlineData("the station is gone after the rewind", "(race3-rewound[\\s\\S]*?)lane=on ghosts=1", "$1lane=on ghosts=0")]
        public void ADefect_TurnsTheLaneRed(string defect, string from, string to)
        {
            AssertRed(Played, defect, from, to);
        }
    }
}
