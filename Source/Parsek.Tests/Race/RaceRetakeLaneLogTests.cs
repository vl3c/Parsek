using System.Collections.Generic;
using System.Linq;
using Parsek.TestCommands;
using Xunit;

namespace Parsek.Tests.Race
{
    /// <summary>
    /// The lanes RACE-25, RACE-26 and RACE-27 (multiplayer T-56) before they fly: their steps over the committed
    /// saves and folders, with the game's own exchange, board and seam formatters (<see cref="RaceLaneStage"/>).
    /// The flights are short hops with the dates RCB-1 measured. The lines of stock, the rewind and the Re-Fly
    /// are typed here as RW-28, RW-6 and RCB-1 read them.
    /// </summary>
    [Collection("Sequential")]
    public class RaceRetakeLaneLogTests : RaceLaneStage
    {
        private const string Retake = "RACE-25-retake-by-rewind", NoRetakes = "RACE-26-no-retakes-rewind", ReFly = "RACE-27-refly-seen-by-rival";
        private const string Ana = "p_11111111111111111111111111111111", Bob = "p_22222222222222222222222222222222";
        private const string CoraSave = "cs-career-mun4-cora", Rp = "rp_0123456789abcdef0123456789abcdef";
        private const double SpaceUT = 22141.06, OrbitUT = 22219.65, BackUT = 23113.7, MoneyUT = 44400.25;

        private static readonly Dictionary<string, string> played = new Dictionary<string, string>();

        public RaceRetakeLaneLogTests() : base("flown-orbit", null) { }

        private string Play(string lane)
        {
            Spec = lane;
            string text;
            if (!played.TryGetValue(lane, out text))
                played[lane] = text = lane == ReFly ? PlayReFly() : PlayRewind(lane == Retake);
            return text;
        }

        private void Read(string mark, double statusUT = -1)
        {
            Sync();
            if (statusUT >= 0)
                Status(statusUT);
            ListRivals();
            ListBoard();
            Mark(mark);
        }

        private string PlayRewind(bool money)
        {
            string mark = money ? "race25-" : "race26-";
            if (!money)
                LayFolder("campaign-noretakes");
            Overlay(money ? "cs-career/slot2" : "cs-career-noretakes/slot2", "cs-career-mc1");
            Read(mark + "synced");

            Scene(true);
            CommitHop(21965);
            Scene(false);
            if (money)
            {
                CheatFunds(MoneyUT);
                Typed("TestCommands", "kscaction action=cheat-currency target=funds applied=true manifestKind=cheat-currency observedAfter=pool=funds amount=60000 x");
            }
            Read(mark + "late", money ? 44401 : -1);

            Typed("Rewind", "Rewind-to-Launch initiated to UT 21961 x");
            Typed("LoadPolicy", "Load classified: early=PlainRewind refined=PlainRewind scene=SPACECENTER");
            if (money)
                Typed("LiveOnlyIncome", "Time-travel load kind=PlainRewind loadedUT=21946.2: kept 1 cheat row(s) after it, re-applied when the clock reaches them: FundsEarning@44400.2");
            Scene(false, true);
            Typed("TestCommands", TestCommandMissionMark.FormatMarkMessage(mark + "rewound", 21946.2));

            Scene(true);
            foreach (string id in new[] { "ReachedSpace", "Kerbin/Orbit", "Kerbin/ReturnFromOrbit" })
                Typed("GameStateRecorder", "Game state: MilestoneAchieved '" + id + "' (awaiting reward enrichment)");
            CommitHop(21970, seconds: 1200);
            Reaches("ReachedSpace", SpaceUT);
            Reaches("Kerbin/Orbit", OrbitUT);
            Reaches("Kerbin/ReturnFromOrbit", BackUT);
            Scene(false);
            Read(mark + "shared", money ? 24000 : -1);
            if (money)
            {
                Scene(true);
                Scene(false);
                Read(mark + "crossed", 44501);
            }
            return Written;
        }

        private string PlayReFly()
        {
            LayFolder("campaign-rival");
            Overlay("cs-career/slot0", "cs-career-mun4");
            Read("race27-before");
            Scene(true);
            Mark("race27-split");
            CommitHop(185801, true);
            Scene(false);
            Read("race27-a-shared");

            Join("Cora", CoraSave);
            Read("race27-c-has-it");

            LoadOther("cs-career-mun4", true);
            Mark("race27-armed");
            Typed("Rewind", "Re-Fly (Rewind-to-Separation) StartInvoke: sess=s rp=" + Rp + " slot=0");
            var scenario = new ParsekScenario
            {
                RecordingSupersedes = new List<RecordingSupersedeRelation>(), RecordingRewindRetirements = new List<RecordingRewindRetirement>(),
                LedgerTombstones = new List<LedgerTombstone>(), RewindPoints = new List<RewindPoint>(),
                ActiveReFlySessionMarker = new ReFlySessionMarker { SessionId = "s", TreeId = "tree_" + 0.ToString("x32"), ActiveReFlyRecordingId = "rec_x" },
            };
            ParsekScenario.SetInstanceForTesting(scenario);
            Scene(true);
            Typed("Rewind", "Invocation complete: sess=s rp=" + Rp + " slot=0 activePid=7 x");
            Mark("race27-refly");
            Step();
            Mark("race27-flown");
            scenario.ActiveReFlySessionMarker = null;
            Typed("Supersede", "Added 1 supersede relations for subtree rooted at x x");
            CommitHop(185805, true, true);
            Scene(false);
            Read("race27-merged");

            LoadOther(CoraSave);
            Read("race27-c-sees");
            return Written;
        }

        [Theory]
        [InlineData(Retake, 15)]
        [InlineData(NoRetakes, 9)]
        [InlineData(ReFly, 9)]
        public void EveryPattern_ReadsWhatTheGameWrites(string lane, int required)
        {
            string text = Play(lane);
            Assert.True(Reds(text).Count == 0, string.Join("\n", Reds(text)) + "\n----\n" + text);
            Assert.Equal(required, Patterns("required").Length);
        }

        [Theory]
        [InlineData(Retake, "a first stays Ana's", "holders=p_2{32} names='Bob' ut=22219", "holders=p_11111111111111111111111111111111 names='Ana' ut=43820")]
        [InlineData(Retake, "his orbit is not told", ".*Holder changed: milestone=Kerbin/Orbit .*\n", "")]
        [InlineData(Retake, "the money is lost on the way", "kept 1 cheat row", "kept 0 cheat row")]
        [InlineData(Retake, "the mark is lost with the money", "notScoring=false saveMark=\\S+", "notScoring=false saveMark=none")]
        [InlineData(Retake, "the mark counts before its day", "notScoring=false", "notScoring=true")]
        [InlineData(Retake, "the mark never counts again", "(race25-shared[\\s\\S]*)notScoring=true", "$1notScoring=false")]
        [InlineData(Retake, "the last share stays here", "copied out seq=\\d+", "copied out seq=1")]
        [InlineData(NoRetakes, "he takes the first", "names='Ana' ut=43720 (.*seen-first)", "names='Bob' ut=22141 $1")]
        [InlineData(NoRetakes, "his date goes without a word", "p_2{32}@22219\\.65:seen-first:p_1{32}@43760", "")]
        [InlineData(NoRetakes, "the mark names another flight", "seen-first:(p_1{32})@43760", "seen-first:$1@43761")]
        [InlineData(NoRetakes, "one date is passed over", "seenFirst=2", "seenFirst=1")]
        [InlineData(NoRetakes, "he has a point too many", "(seenFirst=2[\\s\\S]*name='Bob' .*)held=1", "$1held=2")]
        [InlineData(ReFly, "the flight waits for the merge", "(race27-before[\\s\\S]*?exported seq=\\d+ )flights=\\d+( [\\s\\S]*?racecommand sync: .*ownFlights=)35", "$1flights=34${2}34")]
        [InlineData(ReFly, "nothing says that the Re-Fly holds the share back", "reason=re-fly", "reason=recording")]
        [InlineData(ReFly, "the merged flight is not shared", "(race27-flown[\\s\\S]*?)exported seq=", "$1nothing new: seq=")]
        [InlineData(ReFly, "it goes out under the old number", "(ownSeq=\\d+ ownFlights=\\d+)( [\\s\\S]*race27-a-shared[\\s\\S]*race27-flown[\\s\\S]*)ownSeq=\\d+ ownFlights=\\d+( .*\\n(?:.*\\n)*?.*race27-merged)", "$1$2$1$3")]
        [InlineData(ReFly, "Cora still has the old share", "(race27-merged[\\s\\S]*?standing applied: player=p_1{32} seq=)", "${1}9")]
        [InlineData(ReFly, "a file of it is missing", "(race27-merged[\\s\\S]*rival1=\\S+,)(\\d+)/", "${1}1/")]
        public void ADefect_TurnsTheLaneRed(string lane, string defect, string from, string to)
        {
            AssertRed(Play(lane), defect, from, to);
        }

        private static string[][] Common(string mark)
        {
            return new[]
            {
                new[] { "RaceSync", "x", mark, "ERROR" },
                new[] { "Funds", "GUARDED UPLIFT clamped", mark },
                new[] { "RaceSync", "own mirror: standings=1 latest=1 chain=ok gaps=1 ignored=0 refused=0", mark },
                new[] { "RaceSync", "rival: player=" + Ana + " outcome=Refused seq=2 flights=1", mark },
                new[] { "RaceSync", "rival's standing withdrawn: player=" + Ana, mark },
                new[] { "RaceSync", "not copied out: file=x reason=x", mark },
                new[] { "RaceSync", "Message posted: 1 shared flight left the game", mark },
                new[] { "TestCommands", "listhandles kind=rivals count=1 truncated=false lane=stopped ghosts=0", mark },
            };
        }

        [Fact]
        public void ARetakesForbiddenLine_IsReadWhereItWouldStand()
        {
            const string holder = "Holder changed: milestone={0} from=" + Bob + " to=" + Ana + " ut=1";
            AssertEveryForbiddenReads(Play(Retake), Common("race25-crossed").Concat(new[]
            {
                new[] { "LiveOnlyIncome", "Time-travel load kind=PlainRewind loadedUT=1: dropped 1 x", "race25-rewound" },
                new[] { "Funds", "FundsSpending NOT affordable", "race25-shared" },
                new[] { "TestCommands", "invokerewindtolaunch refused: x", "race25-rewound" },
                new[] { "RaceBoard", string.Format(holder, "Kerbin/Orbit"), "race25-crossed" },
                new[] { "RaceBoard", string.Format(holder, "ReachedSpace"), "race25-crossed" },
                new[] { "RaceBoard", string.Format(holder, "Kerbin/ReturnFromOrbit"), "race25-crossed" },
            }).ToArray());
        }

        [Fact]
        public void ANoRetakesForbiddenLine_IsReadWhereItWouldStand()
        {
            AssertEveryForbiddenReads(Play(NoRetakes), Common("race26-shared").Concat(new[]
            {
                new[] { "TestCommands", "invokerewindtolaunch refused: x", "race26-rewound" },
                new[] { "RaceBoard", "Holder changed: milestone=ReachedSpace from=" + Ana + " to=" + Bob + " ut=1", "race26-shared" },
            }).ToArray());
        }

        [Fact]
        public void AReFlysForbiddenLine_IsReadWhereItWouldStand()
        {
            AssertEveryForbiddenReads(Play(ReFly), Common("race27-c-sees").Concat(new[]
            {
                new[] { "TestCommands", "invokerewind refused: x", "race27-refly" },
                new[] { "TestCommands", "stashslot rejected reason=x", "race27-armed" },
                new[] { "TestCommands", "answermergedialog refused: x", "race27-merged" },
                new[] { "Supersede", "End reason=concluded-no-supersede sess=s", "race27-merged" },
                new[] { "Flight", "x outcome=retired-empty-provisional rec=x", "race27-merged" },
                new[] { "RaceSync", "exported seq=9 flights=1 x", "race27-flown" },
            }).ToArray());
        }
    }
}
