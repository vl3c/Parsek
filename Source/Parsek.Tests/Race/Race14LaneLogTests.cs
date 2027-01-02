using System.IO;
using System.Linq;
using Parsek.TestCommands;
using Xunit;

namespace Parsek.Tests.Race
{
    /// <summary>
    /// The lane RACE-14-scoring-marks (multiplayer T-40) before it flies: its steps over the committed folder
    /// <c>scoring-marks</c>, and every pattern of it against what they wrote.
    /// </summary>
    [Collection("Sequential")]
    public class Race14LaneLogTests : RaceLaneStage
    {
        private const string Ada = "p_11111111111111111111111111111111", Bela = "p_22222222222222222222222222222222", Cora = "p_33333333333333333333333333333333";
        private const string Players = "1. Ada, day 4, not scoring; 2. Bela, at day 1; 3. Cora, day 2, not scoring";
        private const string Posted = "Message posted: ", Outcome = "rival: player={0} outcome={1} seq={2} flights={3}";
        private const string Withdrawn = "rival's standing withdrawn: player=";

        public Race14LaneLogTests() : base("scoring-marks", "RACE-14-scoring-marks") { }

        /// <summary>What one play of the lane wrote.</summary>
        private static string played;

        private string Played => played ?? (played = PlayLane());

        private string PlayLane()
        {
            Join("Dan", "fresh-career-dan");
            Sync();
            Status();
            ListBoard();
            Mark("race14-board");
            ReadPlayers(Players);
            Mark("race14-window");
            return Written;
        }

        [Fact]
        public void EveryPattern_ReadsWhatTheGameWrites()
        {
            Assert.Empty(Reds(Played));
            Assert.Equal(12, Patterns("required").Length);
        }

        /// <summary>The step of the window names the text that it draws: another one fails the step before any pattern is read.</summary>
        [Fact]
        public void TheWindowStep_ExpectsWhatTheWindowSays()
        {
            Assert.Contains("value = \"" + Players + "\"",
                File.ReadAllText(Race1LaneLogTests.Repo("harness", "scenarios", "RACE-14-scoring-marks.toml")));
            Assert.Contains(" after=" + Players + " changed=false", Played);
        }

        /// <summary>What each kind of defect would write instead; every one turns the lane red.</summary>
        [Theory]
        [InlineData("the race is read as a test game", "testGame=false name=Dan", "testGame=true name=Dan")]
        [InlineData("something is held against Dan's game", "notScoring=false saveMark=none", "notScoring=true saveMark=none")]
        [InlineData("a cheat that nobody used", "saveMark=none", "saveMark=debug-progression@0")]
        [InlineData("a share is missing", ",3,3,9/9", ",2,2,6/6")]
        [InlineData("a file is missing", ",2,2,6/6", ",2,2,5/6")]
        [InlineData("the lost share is not noticed", ".*history is incomplete.*\n", "")]
        [InlineData("test tools score in a normal game", Ada + "@38513:tool:TestTooling ", "")]
        [InlineData("parts that do not count score", Bela + "@220:parts:\\S+ ", "")]
        [InlineData("only one of the parts is named", "mod.engine,probeCoreOcto.v2=changed", "mod.engine")]
        [InlineData("a retake counts", Bela + "@1200:seen-first:\\S+ ", "")]
        [InlineData("a date after a debug button counts", Ada + "@70200:save-mark:\\S+ ", "")]
        [InlineData("another tech tree scores", Cora + "@20200:tool:ContentDiffers ", "")]
        [InlineData("a flight nobody shares counts", Bela + "@2000:unverified:\\S+ ", "")]
        [InlineData("a date before the game began counts", Bela + "@-1:bad-date ", "")]
        [InlineData("a share after the end is not marked", " " + Bela + "@6160:after-the-end", "")]
        [InlineData("the lost share is not marked", Cora + "@760:history-incomplete ", "")]
        [InlineData("a late arrival is not marked", " " + Cora + "@760:arrived-late", "")]
        [InlineData("Bela holds a first", "name='Bela' seq=3 points=26.00 held=0", "name='Bela' seq=3 points=42.00 held=1")]
        [InlineData("the later places give nothing", "later=" + Ada + ":2:12.00," + Bela + ":3:8.00", "later=none")]
        [InlineData("another winner", "winners=" + Ada, "winners=" + Cora)]
        [InlineData("a share after the end is in the final score", Bela + ":2,", Bela + ":3,")]
        [InlineData("nobody is told", ".*Message posted: .*\n", "")]
        [InlineData("the header does not say it", "after=1. Ada, day 4, not scoring", "after=1. Ada, at day 4")]
        public void ADefect_TurnsTheLaneRed(string defect, string line, string instead)
        {
            AssertRed(Played, defect, line, instead);
        }

        [Fact]
        public void EveryForbiddenPattern_ReadsItsOwnLine()
        {
            AssertEveryForbiddenReads(Played,
                new[] { "RaceSync", "x", "race14-board", "ERROR" },
                new[] { "TestCommands", "listhandles board row index=6 id=Duna/Flyby holders=" + Ada + " names='Ada' ut=80000 points=2.00 marks='"
                    + Ada + "@80000:" + TestCommandBoardReadback.CannotWatchMark + "'", "race14-board" },
                new[] { "RaceSync", string.Format(Outcome, Bela, RivalStandingOutcome.KeptPrevious, 2, 2), "race14-board" },
                new[] { "RaceSync", Withdrawn, "race14-board" },
                new[] { "RaceSync", Posted + "The game has ended: Ada and Cora are joint winners", "race14-window" });
        }

        /// <summary>On a busy PC the first pass ends before Cora's share is in, and says so.</summary>
        [Fact]
        public void ARivalWhoseShareIsNotInYet_IsNoDefect()
        {
            const string first = "[Parsek][INFO][RaceSync] rival's history is incomplete: player=" + Cora;
            Assert.Contains(first, Played);
            string line = "[Parsek][INFO][RaceSync] " + string.Format(Outcome, Cora, RivalStandingOutcome.KeptPrevious, 0, 0) + "\n";
            Assert.Empty(Reds(Played.Replace(first, line + first)));
        }

        /// <summary>The words of the lines that are typed here, in the source of what writes them.</summary>
        [Theory]
        [InlineData("RaceSyncDriver.cs", Posted)]
        [InlineData("RivalImport.Outcome.cs", Outcome)]
        [InlineData("RivalImport.Witness.cs", Withdrawn)]
        public void TheTypedLines_AreInTheSource(string file, string line)
        {
            string path = Directory.GetFiles(Race1LaneLogTests.Repo("Source", "Parsek"), file, SearchOption.AllDirectories).Single();
            Assert.Contains("\"" + line, SourceTextCache.ReadAllText(path));
        }
    }
}
