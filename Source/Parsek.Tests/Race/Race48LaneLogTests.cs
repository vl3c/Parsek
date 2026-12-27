using Xunit;

namespace Parsek.Tests.Race
{
    /// <summary>The lane RACE-48-friends-duna-loop (multiplayer R7-12) before it flies; see <see cref="RaceLaneStage"/>.</summary>
    [Collection("Sequential")]
    public class Race48LaneLogTests : RaceLaneStage
    {
        public Race48LaneLogTests() : base("friend-duna-loop", "RACE-48-friends-duna-loop")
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
                Mark("race48-joined");
                Scene(flight: true);
                // A date on the way there, before the last change of orbit, and the date that is read.
                foreach ((double from, double to, string mark) in new[]
                {
                    (77904895.0, 77904900.0, "climb"), (78000000.0, 78100000.0, "leaves"), (91552000.0, 91560000.0, "arc"), (97539290.0, 97539300.0, "two"),
                    (97600000.0, 97700000.0, "two-round-the-sun"), (100401400.0, 100402000.0, "at-duna"), (100522700.0, 100522800.0, "first-over"),
                    (150478000.0, 150478800.0, "last-arc"), (159447500.0, 159447600.0, "over"),
                })
                {
                    StationAt(from);
                    if (mark == "first-over" || mark == "over")
                        Typed(RivalFlight.LogTag, "map vessel removed player=p_" + new string('1', 32) + " rec=6c21ced517f98a68dfa358468d4bf758 pid=1001 reason=not-drawn");
                    ListRivals(to);
                    Mark("race48-" + mark);
                }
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
        [InlineData("the loop is not drawn", " loopShips=4", " loopShips=0 notLooped[listed]=1")]
        [InlineData("the second ship of the loop is not told", " loopShips=4", " loopShips=2")]
        [InlineData("no launch is in the air", "/again", "")]
        [InlineData("the way round the Sun is not turned", "(startUT=78033776\\.0) lan=\\S+", "$1 lan=0.00")]
        [InlineData("the arc is not turned", "(startUT=91552621\\.1) lan=\\S+", "$1 lan=0.00")]
        [InlineData("the arc is turned the other way", "(startUT=91552621\\.1) lan=\\S+", "$1 lan=149.67")]
        [InlineData("the arc has another size", "sma=18986604163", "sma=19266122068")]
        [InlineData("the recorded orbit is flown on", ".*map orbit [^\n]*startUT=91552621\\.1 .*\n", "")]
        [InlineData("the second ship is turned as the first", "(startUT=97668176\\.0) lan=\\S+", "$1 lan=262.58")]
        [InlineData("the second ship never climbs", "(race48-arc ut=[\\s\\S]*?rivalGhost index=\\d )rec=4f5f47ef", "$1rec=x")]
        [InlineData("one ship at once", "(race48-two ut=[\\s\\S]*?).*listhandles rivalGhost [^\n]*iconBody=Sun iconAlt=197[^\n]*\n", "$1")]
        [InlineData("the ship never reaches Duna", "(race48-two-round-the-sun ut=[\\s\\S]*?/again [^\n]*)iconBody=Duna", "$1iconBody=Sun")]
        [InlineData("at Duna it flies another way past", "(startUT=100401490\\.1) lan=\\S+", "$1 lan=52.79")]
        [InlineData("the first launch stays when it is over", "(race48-at-duna ut=[\\s\\S]*?)ghosts=2", "$1ghosts=3")]
        [InlineData("its icon stays", ".*map vessel removed [^\n]*\n", "")]
        [InlineData("the last launch flies the arc of the first", "sma=19159038497", "sma=18986604163")]
        [InlineData("the last launch is another ship's", " number=1", "")]
        [InlineData("the last launch stays", "(.*MISSIONMARK label=race48-over)",
            "[x] listhandles rivalGhost index=1 rec=6c21ced517f98a68dfa358468d4bf758/again player=p_111111 body=Duna\n$1")]
        [InlineData("the lane gave up", "lane=on", "lane=stopped")]
        [InlineData("a launch is cut short", "(MISSIONMARK label=race48-two)", "[x] launch is shown in part only: player=p_1 rec=x parts=3\n$1")]
        [InlineData("a ghost is a vessel", "vessel=false", "vessel=true")]
        public void ADefect_TurnsTheLaneRed(string defect, string from, string to)
        {
            AssertRed(Played, defect, from, to);
        }
    }
}
