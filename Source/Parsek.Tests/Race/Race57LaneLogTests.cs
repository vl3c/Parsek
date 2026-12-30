using System;
using Parsek.TestCommands;
using Xunit;

namespace Parsek.Tests.Race
{
    /// <summary>The lane RACE-57-two-stages before it flies; see <see cref="RaceLaneStage"/>.</summary>
    [Collection("Sequential")]
    public class Race57LaneLogTests : RaceLaneStage
    {
        public Race57LaneLogTests() : base("campaign-rival-goes-on", "RACE-57-two-stages")
        {
        }

        private static string played;

        private string Played
        {
            get
            {
                if (played != null)
                    return played;
                EndsAt("2026-12-22T19:00:00Z");
                AsksWhatNext();
                IsWelcomed();
                Overlay("cs-career/slot0", "cs-career-ts1");
                Sync();
                ListBoard();
                PressButton(TestCommandRaceCommand.WelcomeButton);
                Mark("race57-stage1");
                SyncNow();
                PressButton(SpaceRaceText.PlayStage);
                PressButton("Choose");
                SyncNow();
                ListBoard();
                Mark("race57-running");
                Clock(30 * 86400);
                SyncNow();
                Mark("race57-stage2");
                PressButton(SpaceRaceText.StopHere);
                Mark("race57-menu");
                LoadAgain();
                Sync();
                Mark("race57-end");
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
        [InlineData("her late flights win the first stage", "Final board: winners=p_2{32}", "Final board: winners=p_1")]
        [InlineData("a message says the result again", ".*the player is asked what next", "Message posted: The game has ended: Bob wins\n$0")]
        [InlineData("the result is left to a dialog that cannot come yet", "posted: The game", "left to the dialog: The game")]
        [InlineData("the dialog comes over the welcome window", "question waits: reason=\\S+", "player is asked what next")]
        [InlineData("a message says the second result as well", "Message left to the dialog: Stage 2", "Message posted: Stage 2 has ended: so far you lead\n$0")]
        [InlineData("the dialog does not open", ".*the player is asked what next[^\n]*\n", "")]
        [InlineData("another button is pressed", "button=Play another stage", "button=Play on without points")]
        [InlineData("the new end is another one", "Stage running: stage=2 ends=", "Stage running: stage=2 ends=x")]
        [InlineData("her share counts for the first stage", "counted=p_2{32}:1", "counted=p_1:1,p_2:1")]
        [InlineData("her choice alone starts it", "with=p_2{32}", "with=")]
        [InlineData("he is not waited for at the second end", "Stage 2 has ended: so far you lead", "Stage 2 has ended: you win")]
        [InlineData("her orbit does not take the first", ".*Holder changed: milestone=Kerbin/Orbit [^\n]*\n", "")]
        [InlineData("what she reached before the new end does not count", "marks='' ", "marks='p_1@533:after-the-end' ")]
        [InlineData("the second end passes unnoticed", ".*Final board: stage=2 [^\n]*\n", "")]
        [InlineData("he keeps the points of the first stage", "gained=64\\.00,0\\.00", "gained=64.00,18.00")]
        [InlineData("the second result is not said", ".*Stage 2 has ended: [^\n]*\n", "")]
        [InlineData("her stop is not synced", " stopped=true", "")]
        [InlineData("her stop stays in her next share", "(label=race57-menu[\\s\\S]*?exported seq=[^\n]*)", "$1 stopped=true")]
        [InlineData("she does not leave", ".*The player stopped: to the main menu[^\n]*\n", "")]
        [InlineData("she is asked again", "(.*label=race57-end)", "[Parsek][INFO][Race] The end of a stage: the player is asked what next\n$1")]
        [InlineData("the first result changes", "(label=race57-menu[\\s\\S]*?Final board: winners=)p_2{32}", "$1p_1")]
        [InlineData("she is told again", "(.*label=race57-end)", "[Parsek][INFO][RaceSync] Message left to the dialog: Stage 2 has ended: so far you lead\n$1")]
        public void ADefect_TurnsTheLaneRed(string defect, string from, string to)
        {
            AssertRed(Played, defect, from, to);
        }
    }
}
