using Xunit;

namespace Parsek.Tests.Race
{
    /// <summary>The lane RACE-12-flown-rival-campaign (multiplayer T-33) before it flies; see <see cref="RaceLaneStage"/>.</summary>
    [Collection("Sequential")]
    public class Race12LaneLogTests : RaceLaneStage
    {
        public Race12LaneLogTests() : base("flown-orbit", "RACE-12-flown-rival-campaign")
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
                ListBoard();
                Mark("race12-joined");
                Scene(flight: true);
                ListRivals(43592);
                ListRivals(43605);
                Mark("race12-climb");
                ListRivals(43750);
                Mark("race12-space");
                ListRivals(44000);
                Mark("race12-orbit");
                ListRivals(44215);
                Mark("race12-reentry");
                ListRivals(44690);
                Mark("race12-parachute");
                ListRivals(44900);
                Mark("race12-gone");
                Scene(flight: false);
                Sync();
                ListBoard();
                Mark("race12-end");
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
        [InlineData("a file is missing", "rival1=(p_1{32}),3,7,16/16", "rival1=$1,3,7,15/16")]
        [InlineData("a flight cannot be played", "unplayable=0", "unplayable=1")]
        [InlineData("a recovered ship stays behind", "leftovers=0", "leftovers=1")]
        [InlineData("a first is not hers", "id=Kerbin/Orbit holders=p_1{32} names='Ana'", "id=Kerbin/Orbit holders=p_2 names='Bob'")]
        [InlineData("a first has another date", "ut=43742\\.0\\d*", "ut=43561.7")]
        [InlineData("the dropped boosters are not opened", "Payload loaded: (\\S+) rec=e907", "Payload refused: $1 rec=e907")]
        [InlineData("the ship does not climb", "(rec=dc4c[^\n]*) iconAlt=\\d+", "$1 iconAlt=80")]
        [InlineData("the second piece does not take over", "rivalGhost index=0 rec=4167\\S+", "rivalGhost index=0 rec=x")]
        [InlineData("the second piece has no icon", ".*map vessel built [^\n]*rec=4167.*\n", "")]
        [InlineData("the third piece has no icon", ".*map vessel built [^\n]*rec=c38e.*\n", "")]
        [InlineData("the ship stands twice", "(.*rivalGhost index=)0( rec=4167.*\n)", "${1}0$2${1}1 rec=dc4c3950030e4d019d1587c1079fa457 x\n")]
        [InlineData("its icon is not on the map", "(rec=4167[^\n]*) iconBody=\\S+ iconAlt=\\S+", "$1 iconBody=none iconAlt=none")]
        [InlineData("the ship falls under the ground", "(rec=c38e[^\n]*) iconAlt=1\\d{3}", "$1 iconAlt=0")]
        [InlineData("the ship is still there after its recovery", "(race12-parachute[\\s\\S]*?)lane=on ghosts=0", "$1lane=on ghosts=1")]
        [InlineData("her share is accused", "(MISSIONMARK label=race12-climb)", "[RaceSync] rival's standing withdrawn: player=p_1\n$1")]
        [InlineData("a ghost is a vessel", "vessel=false", "vessel=true")]
        [InlineData("a ghost touches things", "colliders=0", "colliders=2")]
        [InlineData("a ghost relays", "commNet=false", "commNet=true")]
        [InlineData("the lane gives up", "lane=on", "lane=stopped")]
        [InlineData("the race loses her", "(race12-gone[\\s\\S]*?)rivals=1 rival1=\\S+", "$1rivals=0")]
        public void ADefect_TurnsTheLaneRed(string defect, string from, string to)
        {
            AssertRed(Played, defect, from, to);
        }
    }
}
