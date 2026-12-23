using Xunit;

namespace Parsek.Tests.Race
{
    /// <summary>The lane RACE-4-isolation-whole-save (multiplayer T-27) before it flies; see <see cref="RaceLaneStage"/>.</summary>
    [Collection("Sequential")]
    public class Race4LaneLogTests : RaceLaneStage
    {
        public Race4LaneLogTests() : base("rival-station", "RACE-4-isolation-whole-save")
        {
        }

        private static string played;

        private string Played
        {
            get
            {
                if (played != null)
                    return played;
                Hold(true);
                Join("Dan", "fresh-career-d");
                Step();
                Scene(false, true);
                Step();
                ListRivals();
                Mark("race4-alone");
                Station(1305);
                Scene(flight: true);
                ListRivals(70505);
                Scene(flight: false);
                Step();
                Mark("race4-without");
                Hold(false);
                Scene(false, true);
                Sync();
                ListRivals();
                Mark("race4-synced");
                Station(1305);
                Mark("race4-station");
                Scene(flight: true);
                ListRivals(70505);
                Scene(flight: false);
                Mark("race4-with");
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
        [InlineData("she is there before the first session", "kind=rivals count=0(.*\n.*race4-alone)", "kind=rivals count=1$1")]
        [InlineData("her standing arrives in the first session", "(race4-alone.*\n)", "$1[Parsek][INFO][RaceSync] rival's standing applied: x\n")]
        [InlineData("her ship is on the map of the first session", "(race4-alone.*\n)", "$1[Parsek][INFO][RivalLane] map vessel built x\n")]
        [InlineData("a file is missing in the second", "rival1=(p_1{32}),3,3,9/9", "rival1=$1,3,3,8/9")]
        [InlineData("the station is not on the map of the second", ".*map vessel built [^\n]*ada-station.*\n", "")]
        [InlineData("no rival flies in the second", "lane=on ghosts=\\d", "lane=on ghosts=0")]
        [InlineData("the lander is not there", "rec=ada-lander player", "rec=x player")]
        [InlineData("the switch was on already", "offline: changed=true", "offline: changed=false")]
        public void ADefect_TurnsTheLaneRed(string defect, string from, string to)
        {
            AssertRed(Played, defect, from, to);
        }
    }
}
