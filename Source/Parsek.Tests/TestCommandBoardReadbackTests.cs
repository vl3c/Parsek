using System.Collections.Generic;
using System.Linq;
using Parsek.TestCommands;
using Parsek.Tests.Race;
using Xunit;
using static Parsek.Tests.Race.BoardFixture;

namespace Parsek.Tests
{
    /// <summary>The pure half of <c>ListHandles kind=board</c> (multiplayer T-30).</summary>
    public class TestCommandBoardReadbackTests
    {
        [Fact]
        public void TheKindIsKnown()
        {
            ListHandlesKind kind;
            string reason;
            Assert.True(TestCommandListHandles.ParseKind("board", out kind, out reason));
            Assert.Equal(ListHandlesKind.Board, kind);
            Assert.Equal("board", TestCommandListHandles.KindToken(kind));
            Assert.False(TestCommandListHandles.ParseKind("Board", out kind, out reason));
        }

        [Fact]
        public void EachPlayerAndEachReachedMilestone_IsALine()
        {
            BoardFixture race = new BoardFixture { Bodies = new[] { "Kerbin", "Mun" } }
                .Reached(Ana, "ReachedSpace", 100.25).Reached(Bogdan, "ReachedSpace", 100.5)
                .Reached(Ana, "Mun/Landing", 900).Claims(Bogdan, "Mun/Splashdown", 800, "").Claims(Bogdan, "Mun/Landing", -1, "gone")
                .Claims(Bogdan, "Mun/Orbit", 700, "").Reached(Ana, "Duna/Flyby", 2000);
            race.Of(Bogdan).Look.DisplayName = "Bo Jr";
            race.Of(Bogdan).Seq = 7;
            List<KeyValuePair<string, string>> payload = TestCommandBoardReadback.BuildPayload(race.Board(), new RaceManifest { TestGame = true });
            Assert.Equal(new[]
            {
                "listhandles board player index=0 id=ana name='Ana' seq=1 points=89.00 held=3",
                "listhandles board player index=1 id=bogdan name='Bo Jr' seq=7 points=14.00 held=1",
                "listhandles board row index=0 id=ReachedSpace holders=ana,bogdan names='Ana,Bo Jr' ut=100.25 points=14.00 marks='' later=none",
                "listhandles board row index=1 id=Mun/Orbit holders=none names='' ut=none points=0.00 marks='bogdan@700:unverified:no-flight' later=none",
                "listhandles board row index=2 id=Mun/Landing holders=ana names='Ana' ut=900 points=31.00 marks='bogdan@-1:bad-date bogdan@-1:unverified:flight-not-listed bogdan@800:unverified:no-flight' later=none",
                "listhandles board row index=3 id=Duna/Flyby holders=ana names='Ana' ut=2000 points=44.00 marks='ana@2000:cannot-watch-here' later=none",
            }, TestCommandBoardReadback.LogLines(payload, ListHandlesKind.Board));
            Assert.Equal(" ladder=standard-1 testGame=true players=2 held=3", TestCommandListHandles.ChainsLogTail(payload, ListHandlesKind.Board));
            Assert.Equal("4", TestCommandListHandles.CountFromPayload(payload, ListHandlesKind.Board));
            Assert.Equal("false", TestCommandListHandles.TruncatedFromPayload(payload));
            Assert.Empty(TestCommandBoardReadback.LogLines(payload, ListHandlesKind.Sites));

            race.Of(Bogdan).FormatClass = RaceFormatClass.Newer;
            Assert.Contains(TestCommandBoardReadback.LogLines(TestCommandBoardReadback.BuildPayload(race.Board(), null), ListHandlesKind.Board),
                l => l.EndsWith("id=Mun/Orbit holders=bogdan names='Bo Jr' ut=700 points=25.00 marks='bogdan@700:not-checked-here' later=none"));
        }

        [Theory]
        [InlineData(false, "none", "ana@900:tool:TestTooling bogdan@950:tool:CheatOption")]
        [InlineData(true, "ana", "ana@900:test-tools bogdan@950:tool:CheatOption")]
        public void ATool_IsNamed(bool testGame, string holder, string marks)
        {
            BoardFixture race = new BoardFixture { TestGame = testGame }
                .Reached(Ana, "Mun/Orbit", 900).With(Ana, ToolKind.TestTooling, 800)
                .Reached(Bogdan, "Mun/Orbit", 950).With(Bogdan, ToolKind.CheatOption, 950);
            string line = TestCommandBoardReadback.LogLines(TestCommandBoardReadback.BuildPayload(race.Board(), null), ListHandlesKind.Board).Last();
            Assert.Contains(" holders=" + holder + " ", line);
            Assert.EndsWith(" marks='" + marks + "' later=none", line);
        }

        [Fact]
        public void ARetake_NamesTheRivalsDate_AndWhatIsNotKnownOrTooLate_IsSaid()
        {
            var race = new BoardFixture { NoRetakes = true };
            race.Of(Bogdan).Seq = 3;
            RaceBoard board = race
                .ReachedSince(Ana, "Mun/Orbit", 900, 3).Saw(Ana, 3, Bogdan, 1).Reached(Bogdan, "Mun/Orbit", 950.5)
                .ReachedSince(Bogdan, "Mun/Flyby", 700, 2).Lost(Bogdan, 2).Reached(Bogdan, "Mun/Flyby", 990).Reached(Ana, "Mun/Flyby", 800).Board();
            RaceFinal.NoteShares(board, null);
            string[] lines = TestCommandBoardReadback.LogLines(TestCommandBoardReadback.BuildPayload(board, null), ListHandlesKind.Board).ToArray();
            Assert.Equal("listhandles board row index=0 id=Mun/Flyby holders=bogdan names='Bogdan' ut=700 points=26.00 marks='ana@800:after-the-end "
                + "bogdan@700:history-incomplete bogdan@700:after-the-end bogdan@990:after-the-end' later=ana:2:20.00", lines[2]);
            Assert.Equal("listhandles board row index=1 id=Mun/Orbit holders=bogdan names='Bogdan' ut=950.5 points=25.00 marks='ana@900:seen-first:bogdan@950.5 "
                + "ana@900:after-the-end bogdan@950.5:after-the-end' later=ana:2:19.00", lines[3]);
        }

        /// <summary>The parts there were by then, each once; the save's first mark; and what this PC saw more than an hour after the end.</summary>
        [Fact]
        public void PartsASaveMark_AndALateArrival_AreNamed()
        {
            var end = new System.DateTime(2026, 12, 22, 20, 0, 0, System.DateTimeKind.Utc);
            BoardFixture race = new BoardFixture().Reached(Ana, "Mun/Orbit", 900).Reached(Bogdan, "Mun/Orbit", 950).Reached(Bogdan, "Mun/Landing", 990);
            race.Of(Ana).Recordings.Last().Uncounted.AddRange(new[]
            {
                new StandingMark { MarkKind = UncountedPathWalk.WhyOutside, Detail = "mod.engine", UT = 800 },
                new StandingMark { MarkKind = UncountedPathWalk.WhyChanged, Detail = "tank", UT = 900 },
                new StandingMark { MarkKind = UncountedPathWalk.WhyOutside, Detail = "taken.on.later", UT = 901 },
            });
            race.Of(Bogdan).SaveMarks.Add(new StandingMark { MarkKind = "later", UT = 991 });
            race.Of(Bogdan).SaveMarks.Add(new StandingMark { MarkKind = FactCapture.DebugProgression, Detail = "funds", UT = 960.5 });
            RaceBoard board = race.Board();
            foreach (RacePlayerRecord player in board.Players)
            {
                player.BeforeEnd = player.Applied;
                bool late = player.PlayerId == Bogdan;
                player.SeenFrom = seq => end.AddMinutes(late ? 61 : 60);
            }
            RaceFinal.NoteShares(board, end);
            string[] lines = TestCommandBoardReadback.LogLines(TestCommandBoardReadback.BuildPayload(board, null), ListHandlesKind.Board).ToArray();
            Assert.Equal("listhandles board row index=0 id=Mun/Orbit holders=bogdan names='Bogdan' ut=950 points=25.00 "
                + "marks='ana@900:parts:mod.engine,tank=changed bogdan@950:arrived-late' later=none", lines[2]);
            Assert.Equal("listhandles board row index=1 id=Mun/Landing holders=none names='' ut=none points=0.00 "
                + "marks='bogdan@990:save-mark:debug-progression@960.5 bogdan@990:arrived-late' later=none", lines[3]);
        }

        [Fact]
        public void NoBoard_IsAnAnswerToo()
        {
            List<KeyValuePair<string, string>> payload = TestCommandBoardReadback.BuildPayload(null, null);
            Assert.Empty(TestCommandBoardReadback.LogLines(payload, ListHandlesKind.Board));
            Assert.Equal(" ladder=none testGame=false players=0 held=0", TestCommandBoardReadback.SummaryTail(payload));
            Assert.Equal("0", TestCommandListHandles.CountFromPayload(payload, ListHandlesKind.Board));
        }
    }
}
