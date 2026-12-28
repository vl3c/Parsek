using System;
using Xunit;

namespace Parsek.Tests.Race
{
    /// <summary>The lane RACE-41-game-ends-in-flight before it flies; see <see cref="RaceLaneStage"/>.</summary>
    [Collection("Sequential")]
    public class Race41LaneLogTests : RaceLaneStage
    {
        public Race41LaneLogTests() : base("campaign-rival", "RACE-41-game-ends-in-flight")
        {
        }

        private static string played;

        private string Played
        {
            get
            {
                if (played != null)
                    return played;
                EndsIn(120);
                Overlay("cs-career/slot0", "fresh-career");
                Sync();
                ListBoard();
                Mark("race41-before");
                Scene(flight: true);
                Mark("race41-flying");
                RaceClock.AheadForTesting = TimeSpan.FromSeconds(121);
                Step();
                Typed("TestCommands", TestCommands.TestCommandCheatTeleport.FormatDirectLine("Jumping Flea", "Kerbin", "Kerbin", 1, 700000, 260));
                Mark("race41-in-orbit");
                Typed("GameStateRecorder", "Game state: MilestoneAchieved 'Kerbin/Orbit' (awaiting reward enrichment)");
                CommitHop(20, teleported: true, seconds: 250);
                Reaches("Kerbin/Orbit", 269);
                Scene(flight: false);
                Sync();
                ListBoard();
                Mark("race41-after");
                Sync();
                Mark("race41-end");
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
        [InlineData("the game is over before she flies", "(MISSIONMARK label=race41-before)", "[RaceBoard] Final board: winners=p_2\n$1")]
        [InlineData("her flight is not shared", "ownSeq=\\d+ ownFlights=[1-9]\\d*", "ownSeq=1 ownFlights=0")]
        [InlineData("her date is not marked", ":after-the-end", ":x")]
        [InlineData("her late orbit takes the first", "(race41-in-orbit[\\s\\S]*?id=Kerbin/Orbit holders=)p_2{32} names='Bob' ut=1200", "$1p_1 names='Ana' ut=269")]
        [InlineData("the end is not noticed", ".*Final board: [^\n]*\n", "")]
        [InlineData("another one wins", "winners=p_2{32}", "winners=p_1")]
        [InlineData("she is not told", ".* has ended: [^\n]*\n", "")]
        [InlineData("nobody warns her of the end", ".*Message posted: This game ends in [^\n]*\n", "")]
        [InlineData("she is warned in every scene", "(.*Message posted: This game ends in [^\n]*\n)", "$1$1")]
        [InlineData("the end passes in the flight unsaid", ".*Message posted: Time is up[^\n]*\n", "")]
        [InlineData("it is said only when she is back", "(.*Message posted: Time is up[^\n]*\n)([\\s\\S]*?label=race41-in-orbit[^\n]*\n)", "$2$1")]
        [InlineData("she is told at every visit", "(.* has ended: [^\n]*\n)", "$1$1")]
        [InlineData("he is accused", "(MISSIONMARK label=race41-after)", "[RaceSync] rival's standing withdrawn: player=p_2\n$1")]
        public void ADefect_TurnsTheLaneRed(string defect, string from, string to)
        {
            AssertRed(Played, defect, from, to);
        }
    }
}
