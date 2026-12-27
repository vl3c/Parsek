using Xunit;

namespace Parsek.Tests.Race
{
    /// <summary>The lane RACE-40-science-game before it flies; see <see cref="RaceLaneStage"/>.</summary>
    [Collection("Sequential")]
    public class Race40LaneLogTests : RaceLaneStage
    {
        private const string Flea = "cs-science-flea", BobSave = "cs-science-flea-b";

        public Race40LaneLogTests() : base("science-start", "RACE-40-science-game")
        {
        }

        private static string played;

        private string Played
        {
            get
            {
                if (played != null)
                    return played;
                ParsekGameModeGate.ModeOverrideForTesting = Game.Modes.SCIENCE_SANDBOX;
                Overlay("plain-science/slot0", Flea);
                Sync();
                Mark("race40-hop-shared");
                Typed("TestCommands", "kscaction action=research-node target=engineering101 applied=true manifestKind=tech-unlock observedAfter=science=13.5");
                Scene(flight: true);
                Mark("race40-on-pad");
                Mark("race40-in-orbit");
                Typed("GameStateRecorder", "Game state: MilestoneAchieved 'Kerbin/Orbit' (awaiting reward enrichment)");
                CommitHop(400, teleported: true);
                Reaches("Kerbin/Orbit", 404);
                Scene(flight: false);
                Sync();
                ListBoard();
                Mark("race40-orbit-shared");

                Join("Bob", BobSave);
                Sync();
                ListBoard();
                Mark("race40-b-joined");
                Refused("insufficient-science");
                Mark("race40-b-has-none");

                LoadOther(Flea);
                Sync();
                Refused("node-already-unlocked");
                Mark("race40-end");
                return played = Written;
            }
        }

        private void Refused(string reason)
        {
            Typed("TestCommands", "kscaction refused action=research-node reason=" + reason + " target=engineering101");
        }

        [Fact]
        public void EveryPattern_ReadsWhatTheGameWrites()
        {
            Assert.True(Reds(Played).Count == 0, string.Join("\n", Reds(Played)) + "\n----\n" + Played);
        }

        /// <summary>What each kind of defect would write instead; every one turns the lane red.</summary>
        [Theory]
        [InlineData("the hop is not shared", "ownFlights=1 rivals=0", "ownFlights=0 rivals=0")]
        [InlineData("a science game has no board", ".*board row index=\\d id=Kerbin/Orbit [^\n]*\n", "")]
        [InlineData("a teleport's orbit counts", "holders=none names='' ut=none points=0\\.00 marks='[^']*'", "holders=p_1 names='Ana' ut=404 points=24.00 marks=''")]
        [InlineData("he misses a file", "rival1=(p_1{32}),(\\d+),2,(\\d+)/\\d+", "rival1=$1,$2,2,$3/99")]
        [InlineData("her science is his", "kscaction refused action=research-node reason=insufficient-science target=engineering101", "kscaction action=research-node target=engineering101 applied=true manifestKind=tech-unlock observedAfter=science=8.5")]
        [InlineData("her tech is his", "reason=insufficient-science", "reason=node-already-unlocked")]
        [InlineData("her tech is gone", "reason=node-already-unlocked", "reason=insufficient-science")]
        [InlineData("he is not in her game", "(race40-b-has-none[\\s\\S]*?)rivals=1 \\S+", "$1rivals=0")]
        public void ADefect_TurnsTheLaneRed(string defect, string from, string to)
        {
            AssertRed(Played, defect, from, to);
        }
    }
}
