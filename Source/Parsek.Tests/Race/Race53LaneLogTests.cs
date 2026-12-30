using System.Linq;
using Xunit;

namespace Parsek.Tests.Race
{
    /// <summary>The lane RACE-53-rivals-tour-route (multiplayer R7-12) before it flies; see <see cref="RaceLaneStage"/>.</summary>
    [Collection("Sequential")]
    public class Race53LaneLogTests : RaceLaneStage
    {
        private const string Ship = "670809a247ddadf3f6032e204e8b212d", Station = "6e5b7f4c1397d2ef0710bc48bc0f39f1";

        public Race53LaneLogTests() : base("rival-tour-route", "RACE-53-rivals-tour-route")
        {
        }

        private static string played;

        private string Played
        {
            get
            {
                if (played != null)
                    return played;
                // Dan stays on the pad, and the station and the stage of the ship that brought it are at Duna.
                Far.Add(Station);
                Far.Add("67acde3d2fd7b7b2697baa21d7cd9d4c");
                Join("Dan", "fresh-career-d");
                Sync();
                Mark("race53-joined");
                Scene(flight: true);
                // A date before the last change of orbit, and the date that is read.
                foreach ((double from, double to, string mark) in new[]
                {
                    (216490030.0, 216490035.0, "climb"), (216490200.0, 216490300.0, "round-kerbin"), (216546000.0, 217000000.0, "to-eve"),
                    (219781000.0, 219790000.0, "at-eve"), (219846000.0, 220500000.0, "to-duna"), (224105000.0, 224110000.0, "at-duna"),
                    (224129795.0, 224129800.0, "beside"), (224129920.0, 224129930.0, "docked"),
                })
                {
                    StationAt(from);
                    if (mark == "docked")
                        Typed(RivalFlight.LogTag, "map vessel removed player=p_" + new string('1', 32) + " rec=" + Ship + " pid=1001 reason=not-drawn");
                    ListRivals(to);
                    Mark("race53-" + mark);
                }
                return played = Written;
            }
        }

        [Fact]
        public void EveryPattern_ReadsWhatTheGameWrites()
        {
            Assert.True(Reds(Played).Count == 0, string.Join("\n", Reds(Played)) + "\n----\n" + Played);
        }

        /// <summary>The recording tells the ship round the Sun from the moment it leaves Kerbin, the launch is aimed anew and has a
        /// moment more round Kerbin first: the icon goes from the one orbit to the other, by no sample of the recording.</summary>
        [Fact]
        public void AsItLeavesForTheSun_TheIconStaysOnItsOrbits()
        {
            Far.Add(Station);
            Far.Add("67acde3d2fd7b7b2697baa21d7cd9d4c");
            Join("Dan", "fresh-career-d");
            Sync();
            Scene(flight: true);
            RivalFlight launch = DrawnAt(216546000.0).Single(f => f.Header.RecordingId == Ship && f.CopyOf != null);
            int sample = -1;
            var places = Enumerable.Range(0, 1000).Select(k => RivalMapPresence.Decide(launch, 216546730.34 + k * 0.00005, true, ref sample)).ToList();
            Assert.All(places, p => Assert.Equal(RivalMapKind.Orbit, p.PlaceKind));
            Assert.Equal(new[] { "Kerbin", "Sun" }, places.Select(p => p.BodyName).Distinct());
        }

        /// <summary>What each kind of defect would write instead; every one turns the lane red.</summary>
        [Theory]
        [InlineData("the route is not drawn", " loopShips=\\d", " loopShips=0 notLooped[listed]=1")]
        [InlineData("the launch is not in the air", "/again", "")]
        [InlineData("the orbit round Kerbin is not turned", "(startUT=216490208\\.\\d) lan=\\S+", "$1 lan=0.00")]
        [InlineData("the way to Eve is not turned", "(startUT=216546730\\.\\d) lan=\\S+", "$1 lan=0.00")]
        [InlineData("the way to Eve has another size", "sma=11301374917", "sma=11201374917")]
        [InlineData("Eve is passed on another side", "(startUT=219781649\\.\\d) lan=\\S+", "$1 lan=125.42")]
        [InlineData("the ship never comes to Eve", "(race53-to-eve ut=[\\s\\S]*?/again [^\n]*)iconBody=Eve", "$1iconBody=Sun")]
        [InlineData("the first orbit is flown on after Eve", ".*map orbit [^\n]*startUT=219846346\\.\\d .*\n", "")]
        [InlineData("the second orbit has the node of the first", "(startUT=219846346\\.\\d) lan=\\S+", "$1 lan=7.76")]
        [InlineData("the ship never comes to Duna", "(race53-to-duna ut=[\\s\\S]*?/again [^\n]*)iconBody=Duna", "$1iconBody=Sun")]
        [InlineData("Duna is reached on another side", "(startUT=224105444\\.\\d) lan=\\S+", "$1 lan=250.98")]
        [InlineData("the ship is not at the station", "(race53-at-duna ut=[\\s\\S]*?rec=" + Ship + "/again [^\n]*iconAlt=)\\d+", "${1}900000")]
        [InlineData("the station is not there", ".*map vessel built [^\n]*rec=" + Station + " .*\n", "")]
        [InlineData("the station is at another planet", "(map vessel built [^\n]*rec=" + Station + " pid=\\d+ place=Orbit body=)Duna", "$1Ike")]
        [InlineData("the ship stays when its run is over", "(.*MISSIONMARK label=race53-docked)",
            "[x] listhandles rivalGhost index=1 rec=" + Ship + "/again player=p_111111 body=Duna\n$1")]
        [InlineData("its icon stays", ".*map vessel removed [^\n]*\n", "")]
        [InlineData("the station goes with the ship", "(.*MISSIONMARK label=race53-docked)", "[x] map vessel removed player=p_1 rec=" + Station + " pid=1 reason=flight-over\n$1")]
        [InlineData("the lane gave up", "lane=on", "lane=stopped")]
        [InlineData("a launch is cut short", "(MISSIONMARK label=race53-to-duna)", "[x] launch is shown in part only: player=p_1 rec=x parts=3\n$1")]
        [InlineData("a ghost is a vessel", "vessel=false", "vessel=true")]
        public void ADefect_TurnsTheLaneRed(string defect, string from, string to)
        {
            AssertRed(Played, defect, from, to);
        }
    }
}
