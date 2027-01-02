using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;
using Parsek.TestCommands;
using Xunit;

namespace Parsek.Tests.Race
{
    /// <summary>
    /// The paired lane RACE-13 (multiplayer T-34) before it flies. <see cref="RaceLaneRig"/> has one game, so the two
    /// halves are played by turns between the barriers, with either of them first, each into a log of its own. Every
    /// pattern of a half is matched against what that half wrote.
    /// </summary>
    [Collection("Sequential")]
    public class Race13LaneLogTests : RaceLaneRig
    {
        private const string Ana = "fresh-career-a", Bob = "fresh-career-b";
        private readonly Dictionary<string, List<string>> logs = new Dictionary<string, List<string>> { { Ana, new List<string>() }, { Bob, new List<string>() } };
        private readonly Dictionary<string, Recording> flights = new Dictionary<string, Recording>();

        /// <summary>From here on this half's game runs, and the other's stands still.</summary>
        private void Turn(string half)
        {
            ParsekLog.TestSinkForTesting = line =>
            {
                log.Add(line);
                logs[half].Add(line);
            };
        }

        private void Create()
        {
            RaceCreatePlan plan;
            string reason;
            Turn(Ana);
            Assert.True(RaceCreatePlan.TryBuild(new RaceCreateRequest
            {
                RaceName = "At Once", DisplayName = "Ana", SharedFolderPath = SharedPath, SaveName = Ana, TestGame = true,
            }, Install(), out plan, out reason), reason);
            Setup(plan);
            Sync();
            Label("race13-in");
        }

        private void Join()
        {
            RaceJoinView view;
            RaceJoinPlan plan;
            string reason;
            Turn(Bob);
            Assert.True(RaceJoinView.TryRead(RaceSharedFolder.Open(SharedPath), out view, out reason), reason);
            Assert.True(RaceJoinPlan.TryBuild(new RaceJoinRequest { DisplayName = "Bob", SharedFolderPath = SharedPath, SaveName = Bob },
                view, Install(), n => false, out plan, out reason), reason);
            Setup(plan);
            Sync();
            Label("race13-in");
        }

        /// <summary>From barrier <c>joined</c> to <c>flown</c>.</summary>
        private void FlyAndCommit(string half)
        {
            Turn(half);
            EndTurn();
            Load(half);
            Begin(inFlight: true);
            Label("race13-on-pad");
            ParsekLog.Info(FactCapture.Tag, "Tool used in this flight: kind=" + ToolKind.CheatTeleport + " detail=none ut=40 rec=x");
            ParsekLog.Info(Seam, TestCommandCheatTeleport.FormatDirectLine("Jumping Flea", "Kerbin", "Kerbin", 1, 700000, TeleportUT));
            Label("race13-in-orbit");
            ParsekLog.Info("GameStateRecorder", "Game state: MilestoneAchieved 'Kerbin/Orbit' (awaiting reward enrichment)");
            flights[half] = Fly();
            Commit(flights[half]);
            Book(half);
            FramesFor(0.05);
        }

        private void Book(string half)
        {
            BookMilestones(flights[half].RecordingId, "ReachedSpace", "Kerbin/Orbit");
        }

        /// <summary>The Space Center of this half goes on, with what its save holds.</summary>
        private void GoOn(string half)
        {
            Turn(half);
            Load(half, flights[half]);
            Book(half);
            Begin();
        }

        /// <summary>Only a poll of the same save has to wait for the next whole second.</summary>
        private void EndTurn()
        {
            session.Sync.Stop();
            session = null;
        }

        private void Out(string half)
        {
            GoOn(half);
            Sync();
            Label("race13-out");
        }

        private void Meet(string half)
        {
            EndTurn();
            GoOn(half);
            SyncNow();
            ListHandles(ListHandlesKind.Committed);
            ListHandles(ListHandlesKind.Board);
            Label("race13-met");
        }

        private void Quiet(string half)
        {
            EndTurn();
            GoOn(half);
            SyncNow();
            Label("race13-quiet");
        }

        /// <param name="betweenShares">When the first of the two has shared its flight and the other has not looked yet.</param>
        /// <param name="afterShares">When both have.</param>
        private string[] PlayPair(string first, Action betweenShares = null, Action afterShares = null)
        {
            string second = first == Ana ? Bob : Ana;
            Create();
            Join();
            FlyAndCommit(first);
            FlyAndCommit(second);
            Out(first);
            betweenShares?.Invoke();
            Out(second);
            afterShares?.Invoke();
            Meet(first);
            Meet(second);
            Quiet(first);
            Quiet(second);
            session.Sync.Stop();
            return new[] { Ana, Bob }.Select(h => string.Join("\n", logs[h]) + "\n").ToArray();
        }

        // ------------------------------------------------------------------ the patterns of the two halves

        private static string[] played;

        private string[] Played => played ?? (played = PlayPair(Ana));

        private static string[] Patterns(int half, string key)
        {
            return SinglePlayerInertnessTests.Patterns(File.ReadAllText(Race1LaneLogTests.Repo("harness", "scenarios",
                "RACE-13" + "ab"[half] + "-paired-copies.toml")), key);
        }

        private static List<string> Reds(int half, string text)
        {
            return Patterns(half, "required").Where(p => !Regex.IsMatch(text, p))
                .Concat(Patterns(half, "forbidden").Where(p => Regex.IsMatch(text, p))).ToList();
        }

        private static string OrbitRow(string text)
        {
            return Regex.Match(text, "listhandles board row [^\n]*id=Kerbin/Orbit [^\n]*").Value;
        }

        private static void AssertGreen(string[] halves)
        {
            Assert.Empty(Reds(0, halves[0]));
            Assert.Empty(Reds(1, halves[1]));
            Assert.NotEqual("", OrbitRow(halves[0]));
            Assert.Equal(OrbitRow(halves[0]), OrbitRow(halves[1]));
        }

        [Fact]
        public void EveryPattern_ReadsWhatTheTwoGamesWrite()
        {
            AssertGreen(Played);
            Assert.All(new[] { 0, 1 }, half => Assert.Equal(8, Patterns(half, "required").Length));
            Assert.All(Played, text => Assert.DoesNotContain(SharedPath, text));
        }

        [Fact]
        public void TheOtherHalfFirst_IsGreenToo()
        {
            AssertGreen(PlayPair(Bob));
        }

        /// <summary>The second one looks while the first one's last file is not there yet.</summary>
        [Fact]
        public void AFileThatIsStillBeingWrittenAtTheFirstLook_IsGreenToo()
        {
            string file = null, away = Path.Combine(root, "away");
            string[] halves = PlayPair(Ana, () =>
            {
                file = Directory.GetFiles(SharedPath, "*_ghost.craft", SearchOption.AllDirectories).Single();
                File.Move(file, away);
            }, () => File.Move(away, file));
            Assert.Contains("rival's standing is still arriving: ", halves[1]);
            AssertGreen(halves);
        }

        /// <summary>What each kind of defect would write instead; every one turns its half red.</summary>
        [Theory]
        [InlineData("a file of the flight stays behind", "copied out seq=(\\d+) files=3 of=3", "copied out seq=$1 files=2 of=3")]
        [InlineData("the flight is not shared", "flights=1 trees=1", "flights=0 trees=0")]
        [InlineData("the date has no flight", "withoutFlight=0", "withoutFlight=1")]
        [InlineData("a file of the other's flight is missing", "(ownSeq=3 ownFlights=1 rivals=1 rival1=[^,]*,3,1),3/3", "$1,2/3")]
        [InlineData("the other's flight never comes", "(ownSeq=3 ownFlights=1 rivals=1 rival1=[^,]*),3,1,3/3", "$1,1,0,0/0")]
        [InlineData("the board has an older share of the other", "(listhandles board player index=\\d id=\\S+ name='(?:Ana|Bob)' seq=)3", "${1}2")]
        [InlineData("the board has one player", " players=2 ", " players=1 ")]
        [InlineData("the row lacks a date", "(id=Kerbin/Orbit [^\n]*marks='p_\\S+) p_\\S+'", "$1'")]
        [InlineData("the row has one player's date twice", "(id=Kerbin/Orbit [^\n]*marks=')(p_\\S+) p_\\S+'", "$1$2 $2'")]
        [InlineData("a cheated date holds the first", "Kerbin/Orbit holders=none names=''", "Kerbin/Orbit holders=x names='Ana'")]
        [InlineData("the other's flight is in the own list", "kind=committed count=1 ", "kind=committed count=2 ")]
        [InlineData("the last poll shares again", "(MISSIONMARK label=race13-met [\\s\\S]*ownSeq=)3", "${1}4")]
        [InlineData("the last poll loses the other", "(MISSIONMARK label=race13-met [\\s\\S]* rivals=1 rival1=\\S+),3/3", "$1,2/3")]
        [InlineData("the numbers of the flight are not counted", "notAsked=none", "notAsked=44 (x)")]
        [InlineData("the numbers are not out yet at the barrier", "(MISSIONMARK label=race13-on-pad [\\s\\S]*?racecommand sync: [^\n]*ownSeq=)3", "${1}2")]
        [InlineData("the same seat twice", " slot=[01] ", " slot=2 ")]
        public void ADefect_TurnsTheHalfRed(string defect, string line, string instead)
        {
            for (int half = 0; half < 2; half++)
            {
                string changed = Regex.Replace(Played[half], line, instead);
                Assert.True(changed != Played[half], defect + ": nothing to change");
                Assert.True(Reds(half, changed).Count > 0, defect + " passes half " + "ab"[half]);
            }
        }

        [Fact]
        public void BobSharesOnlyAfterHeHasLooked()
        {
            string changed = Regex.Replace(Played[1], ".*not shared: reason=first-import.*\n", "");
            Assert.NotEqual(Played[1], changed);
            Assert.NotEmpty(Reds(1, changed));
        }

        /// <summary>Each forbidden pattern, against a line that is written when that happens, and the words in the source of what writes it.</summary>
        [Fact]
        public void EveryForbiddenPattern_ReadsItsOwnLines()
        {
            var cases = new[]
            {
                new[] { "[ERROR][RaceSync] x", null, null },
                new[] { "[INFO][RaceSync] Message posted: 1 shared flight left the game", "RaceSync.Export.cs", "1 shared flight left the game" },
                new[] { "[INFO][RaceSync] own mirror: standings=2 latest=2 chain=ok gaps=1 ignored=0 refused=0", "RaceSyncDriver.cs", "own mirror: standings=" },
                new[] { "[INFO][RaceSync] rival: player=p_1 outcome=" + RivalStandingOutcome.Refused + " seq=2 flights=1", "RivalImport.Outcome.cs", "rival: player={0} outcome=" },
                new[] { "[WARN][RaceSync] rival's standing withdrawn: player=p_1 seq=2 file=x reason=changed", "RivalImport.Witness.cs", "rival's standing withdrawn: player=" },
                new[] { "[WARN][RaceSync] not copied out: file=x reason=io:IOException", "RaceSync.CopyOut.cs", "not copied out: file=" },
                new[] { "[INFO][RaceSync] put back into the shared folder: files=1 first=x", "RaceSync.Heal.cs", "put back into the shared folder: files=" },
                new[] { "[INFO][RaceSync] exported seq=3 flights=1", "RaceSync.Export.cs", "exported seq=" },
            };
            var more = new[]
            {
                new object[] { 4, "rival's file is wrong: ", "RivalImport*.cs" }, new object[] { 5, "standing passed over: ", "RaceSync.CopyOut.cs" },
                new object[] { 6, "own standings renumbered: ", "RaceSync.Heal.cs" }, new object[] { 6, "sharing stopped, two computers ", "RaceSync.Heal.cs" },
            };
            for (int half = 0; half < 2; half++)
            {
                string[] forbidden = Patterns(half, "forbidden");
                Assert.Equal(cases.Length, forbidden.Length);
                for (int i = 0; i < cases.Length; i++)
                {
                    Assert.DoesNotMatch(forbidden[i], Played[half]);
                    Assert.Matches(forbidden[i], Played[half] + "[Parsek]" + cases[i][0] + "\n");
                }
                foreach (object[] line in more)
                    Assert.Matches(forbidden[(int)line[0]], "[Parsek][WARN][RaceSync] " + line[1] + "x");
            }
            foreach (string[] c in cases.Where(c => c[1] != null))
                AssertInSource(c[1], c[2]);
            foreach (object[] line in more)
                AssertInSource((string)line[2], (string)line[1]);
        }

        private static void AssertInSource(string file, string words)
        {
            Assert.Contains(Directory.GetFiles(Race1LaneLogTests.Repo("Source", "Parsek"), file, SearchOption.AllDirectories),
                path => SourceTextCache.ReadAllText(path).Contains(words));
        }
    }
}
