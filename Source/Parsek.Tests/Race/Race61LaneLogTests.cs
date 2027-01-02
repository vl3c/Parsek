using Parsek.TestCommands;
using Xunit;

namespace Parsek.Tests.Race
{
    /// <summary>The lane RACE-61-clock-set-back before it flies; see <see cref="RaceLaneStage"/>.</summary>
    [Collection("Sequential")]
    public class Race61LaneLogTests : RaceLaneStage
    {
        public Race61LaneLogTests() : base("campaign-rival-goes-on", "RACE-61-clock-set-back")
        {
        }

        private static string played;

        private string Played
        {
            get
            {
                if (played != null)
                    return played;
                CountsFlights();
                EndsAt("2026-12-22T19:00:00Z");
                AsksWhatNext();
                IsWelcomed();
                Overlay("cs-career/slot0", "cs-career-ts1");
                Sync();
                Mark("race61-over");
                Clock("2026-12-22T18:45:00Z");
                SyncNow();
                Mark("race61-back");
                PressButton(TestCommandRaceCommand.WelcomeButton);
                PressButton(SpaceRaceText.StopHere);
                Mark("race61-menu");
                LoadAgain();
                Sync();
                Mark("race61-again");
                Clock(0);
                SyncNow();
                ListBoard();
                Mark("race61-end");
                return played = Written;
            }
        }

        [Fact]
        public void EveryPattern_ReadsWhatTheGameWrites()
        {
            // The numbers of her flights go out in a share of their own, so the last one before the end is not her first.
            Assert.Matches(@"exported seq=2 [\s\S]*label=race61-over", Played);
            Assert.True(Reds(Played).Count == 0, string.Join("\n", Reds(Played)) + "\n----\n" + Played);
        }

        /// <summary>What each kind of defect would write instead; every one turns the lane red.</summary>
        [Theory]
        [InlineData("the clock is not set back", "now=2026-12-22T18:45:0", "now=2026-12-29T18:45:0")]
        [InlineData("a share goes out by itself with the slow date", "(.*label=race61-back)", "[Parsek][INFO][RaceSync] exported seq=2 flights=7 stamp=2026-12-22T18:45:01Z note=clock-set-right milestones=1\n$1")]
        [InlineData("she wins", "(.*label=race61-back)", "[Parsek][INFO][RaceBoard] Final score: winners=p_11111111111111111111111111111111 cutoffs=p_1:2\n$1")]
        [InlineData("the stop has the slow date", "(exported seq=\\d+ .* stamp=)\\S+(.* stopped=true)", "${1}2026-12-22T18:45:09Z$2")]
        [InlineData("the stop does not say how it was dated", " clockSlow=true lastByClock=\\S+", "")]
        [InlineData("the share after the load does not wait", "(label=race61-menu[\\s\\S]*?)not shared: reason=clock-unsure", "$1not shared: reason=x")]
        [InlineData("the share after the load stays away", "(label=race61-menu[\\s\\S]*?)copied out seq=\\d+ ", "$1copied out seq=x ")]
        [InlineData("her flights count before the end", ":after-the-end' ", "' ")]
        [InlineData("the result is gone after the load", "(label=race61-menu[\\s\\S]*?Final score: winners=)p_2{32}", "$1x")]
        public void ADefect_TurnsTheLaneRed(string defect, string from, string to)
        {
            AssertRed(Played, defect, from, to);
        }
    }
}
