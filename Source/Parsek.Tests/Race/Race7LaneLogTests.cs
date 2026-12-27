using System.IO;
using System.Linq;
using Xunit;

namespace Parsek.Tests.Race
{
    /// <summary>
    /// The lane RACE-7-holder-change-folder-update (multiplayer T-32) before it flies: its steps over the
    /// committed folders <c>holder-gen1</c> to <c>holder-gen3</c>, and every pattern of it against what
    /// they wrote.
    /// </summary>
    [Collection("Sequential")]
    public class Race7LaneLogTests : RaceLaneStage
    {
        private const string Ada = "p_11111111111111111111111111111111", Bela = "p_22222222222222222222222222222222";
        private const string Posted = "Message posted: ", Taken = Posted + "Bela took Kerbin orbit: day 1, 0:20:00 beats your day 1, 0:53:20 color=#4FA83A";
        private const string First = Posted + "Bela: Mun landing, day 4 (1st) color=#4FA83A";
        private const string Exported = "exported seq={0} flights=";
        private const string Mirror = "own mirror: standings={0} latest={1} chain={2} gaps={3} ignored={4} refused={5}";
        private const string Outcome = "rival: player={0} outcome={1} seq={2} flights={3}";
        private const string Withdrawn = "rival's standing withdrawn: player=";

        public Race7LaneLogTests() : base("holder-gen1", "RACE-7-holder-change-folder-update") { }

        /// <summary>What one play of the lane wrote.</summary>
        private static string played;

        private string Played => played ?? (played = PlayLane());

        private string PlayLane()
        {
            Join(null, "fresh-career-ada", startOver: Ada);
            Sync();
            ListBoard();
            Mark("race7-before");
            LayFolder("holder-gen2");
            PressSyncNow();
            Sync();
            ListBoard();
            Mark("race7-taken");
            PressSyncNow();
            Sync();
            Mark("race7-again");
            LayFolder("holder-gen3");
            PressSyncNow();
            Sync();
            ListBoard();
            Mark("race7-first");
            return Written;
        }

        [Fact]
        public void EveryPattern_ReadsWhatTheGameWrites()
        {
            Assert.Empty(Reds(Played));
            Assert.Equal(8, Patterns("required").Length);
        }

        /// <summary>What each kind of defect would write instead; every one turns the lane red.</summary>
        [Theory]
        [InlineData("another seat", "(StartOver: raceId=\\S+ playerId=)" + Ada, "$1" + Bela)]
        [InlineData("a new save takes the flight back", "ownSeq=1 ownFlights=1", "ownSeq=2 ownFlights=0")]
        [InlineData("a new save is not held back", ".*reason=withdrawal.*\n", "")]
        [InlineData("a file of the first share is missing", ",1,1,3/3", ",1,1,2/3")]
        [InlineData("Ada holds nothing before", "names='Ada' ut=3200", "names='' ut=none")]
        [InlineData("the newer share is not taken in", ",2,2,6/6", ",1,1,3/3")]
        [InlineData("a file of the newer share is missing", ",2,2,6/6", ",2,2,5/6")]
        [InlineData("the change is not logged", ".*Holder changed: .*\n", "")]
        [InlineData("the change is logged twice", "(.*Holder changed: .*\n)", "$1$1")]
        [InlineData("nobody is told", ".*Message posted: .*\n", "")]
        [InlineData("told twice", "(.*Message posted: .*\n)", "$1$1")]
        [InlineData("another date in the message", "0:20:00 beats", "0:20:01 beats")]
        [InlineData("the takeover without a color", "(0:53:20) color=#4FA83A", "$1")]
        [InlineData("the takeover also as a first time", "(.*Message posted: Bela took .*\n)", "$1[Parsek][INFO][RaceSync] Message posted: Bela: Kerbin orbit, day 1 (1st) color=#4FA83A\n")]
        [InlineData("nobody is told of the landing", ".*Message posted: Bela: Mun.*\n", "")]
        [InlineData("told of the landing twice", "(.*Message posted: Bela: Mun.*\n)", "$1$1")]
        [InlineData("the landing without a color", "(day 4 \\(1st\\)) color=#4FA83A", "$1")]
        [InlineData("the landing in another place", "place=1", "place=2")]
        [InlineData("the landing is on no board", "Mun/Landing holders=" + Bela, "Mun/Landing holders=none")]
        [InlineData("the later date wins", "names='Bela' ut=1200", "names='Bela' ut=3200")]
        [InlineData("Ada keeps the point", "name='Ada' seq=1 points=18.00 held=0", "name='Ada' seq=1 points=24.00 held=1")]
        [InlineData("a mark on the row", "(ut=1200 points=24.00 marks=')'", "$1" + Bela + "@1200:unverified:not-covered'")]
        [InlineData("the button does nothing", ".*Sync now requested.*\n", "")]
        public void ADefect_TurnsTheLaneRed(string defect, string line, string instead)
        {
            AssertRed(Played, defect, line, instead);
        }

        [Fact]
        public void EveryForbiddenPattern_ReadsItsOwnLine()
        {
            AssertEveryForbiddenReads(Played,
                new[] { "RaceSync", "x", "race7-before", "ERROR" },
                new[] { "RaceBoard", "Holder changed: milestone=ReachedSpace from=" + Bela + " to=none ut=none", "race7-again" },
                new[] { "RaceBoard", "Holder changed: milestone=ReachedSpace from=" + Bela + " to=none ut=none", "race7-first" },
                new[] { "RaceSync", Taken, "race7-again" },
                new[] { "RaceSync", First, "race7-first" },
                new[] { "RaceSync", Taken, "race7-before" },
                new[] { "RaceSync", string.Format(Exported, 2), "race7-before" },
                new[] { "RaceSync", string.Format(Mirror, 2, 2, "ok", 1, 0, 0), "race7-before" },
                new[] { "RaceSync", string.Format(Outcome, Bela, RivalStandingOutcome.Refused, 2, 2), "race7-taken" },
                new[] { "RaceSync", Withdrawn, "race7-taken" });
        }

        /// <summary>The words of the lines that are typed here, in the source of what writes them.</summary>
        [Theory]
        [InlineData("RaceSyncDriver.cs", Posted)]
        [InlineData("RaceSync.Export.cs", Exported)]
        [InlineData("RaceSyncDriver.cs", Mirror)]
        [InlineData("RivalImport.Outcome.cs", Outcome)]
        [InlineData("RivalImport.Witness.cs", Withdrawn)]
        public void TheTypedLines_AreInTheSource(string file, string line)
        {
            string path = Directory.GetFiles(Race1LaneLogTests.Repo("Source", "Parsek"), file, SearchOption.AllDirectories).Single();
            Assert.Contains("\"" + line, SourceTextCache.ReadAllText(path));
        }

        /// <summary>
        /// The lane presses "Sync now" because <c>action=sync</c> is only the wait: a scene looks at the shared
        /// folder as it begins and then once a minute, so the rival's newer share would come up to a minute later.
        /// </summary>
        [Fact]
        public void WithoutTheButton_TheWaitEndsBeforeTheNewShareIsSeen()
        {
            Join(null, "fresh-career-ada", startOver: Ada);
            Sync();
            LayFolder("holder-gen2");
            Step();
            Sync();
            Assert.DoesNotContain("Holder changed: ", Written);
            Assert.DoesNotContain(Posted, Written);
        }
    }
}
