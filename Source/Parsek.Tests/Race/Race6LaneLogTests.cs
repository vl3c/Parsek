using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;
using System.Threading;
using Parsek.TestCommands;
using Parsek.Tests.Generators;
using Xunit;

namespace Parsek.Tests.Race
{
    /// <summary>
    /// The lane RACE-6-two-saves-in-turn (multiplayer T-39) before it flies. <see cref="RaceLaneRig"/> plays its
    /// steps with two saves and a shared folder on the disk. Every pattern of the lane is matched against what
    /// that wrote.
    /// </summary>
    [Collection("Sequential")]
    public class Race6LaneLogTests : RaceLaneRig
    {
        private const string Ana = "fresh-career-a", Bob = "fresh-career-b";

        private void FramesUntil(string line)
        {
            DateTime until = DateTime.UtcNow.AddSeconds(20);
            while (!log.Exists(l => l.Contains(line)))
            {
                Assert.True(DateTime.UtcNow < until, "never written: " + line + " after:\n" + string.Join("\n", log.Skip(log.Count - 12)));
                FramesFor(0.02);
            }
        }

        /// <summary>The visit to an older copy of the save, and the return, which loads the save as it was.</summary>
        private void Rewatch(Recording flight)
        {
            List<GameAction> booked = Ledger.Actions.ToList();
            bool running = true;
            RaceFreeze.Install(() => running);
            Begin(inFlight: true);
            string frozen;
            Assert.False(RaceFreeze.WritesAllowed(out frozen));
            ParsekLog.Info("Rewatch", AdoptedLine + "7 member=" + flight.RecordingId);
            FramesUntil("stopped, reason=frozen:rewatch");
            FramesFor(0.2);
            Label("race6-a-rewatching");
            running = false;
            Load(Ana, flight);
            foreach (GameAction action in booked)
                Ledger.AddAction(action);
            Assert.True(RaceFreeze.WritesAllowed(out frozen));
            Begin(false, true);
            Sync();
        }

        /// <param name="secondsAfterCommit">Between the commit and the exit, at least; above 0 the flight scene has shared into the own mirror by then.</param>
        /// <param name="sharesAgain">The flight brings one more milestone once it is copied out, so it is shared twice.</param>
        private string PlayLane(double secondsAfterCommit, bool sharesAgain = false)
        {
            RaceCreatePlan create;
            string reason;
            Assert.True(RaceCreatePlan.TryBuild(new RaceCreateRequest
            {
                RaceName = "Taking Turns", DisplayName = "Ana", SharedFolderPath = SharedPath, SaveName = Ana, PartSets = new string[0], TestGame = true,
            }, Install(), out create, out reason), reason);
            Setup(create);
            Sync();
            Label("race6-a-created");

            Begin(inFlight: true);
            Label("race6-a-on-pad");
            FramesFor(0.05);
            ParsekLog.Info(FactCapture.Tag, string.Format(ToolLine, ToolKind.CheatTeleport) + "none ut=40 rec=x");
            ParsekLog.Info(Seam, TestCommandCheatTeleport.FormatDirectLine("Jumping Flea", "Kerbin", "Kerbin", 1, 700000, TeleportUT));
            Label("race6-a-in-orbit");
            foreach (string id in new[] { "ReachedSpace", "Kerbin/Orbit" })
                ParsekLog.Info("GameStateRecorder", string.Format(MilestoneLine, id));
            Recording flight = Fly();
            Commit(flight);
            BookMilestones(flight.RecordingId, "ReachedSpace", "Kerbin/Orbit");
            FramesFor(secondsAfterCommit);
            if (secondsAfterCommit > 0)
            {
                // The exchange's worker can be slow on a busy PC: the exit waits for what the flight scene writes.
                FramesUntil("exported seq=2 ");
                FramesUntil("state=Held reason=in-flight left=1");
            }
            Begin();
            if (sharesAgain)
            {
                FramesUntil("copied out seq=2 ");
                BookMilestones(flight.RecordingId, "Kerbin/ReturnFromOrbit");
            }
            Sync(sharesAgain);
            ListHandles(ListHandlesKind.Committed);
            ListHandles(ListHandlesKind.Board);
            Label("race6-a-flew");

            Rewatch(flight);
            Label("race6-a-back");

            RaceJoinView view;
            RaceJoinPlan join;
            Assert.True(RaceJoinView.TryRead(RaceSharedFolder.Open(SharedPath), out view, out reason), reason);
            Assert.True(RaceJoinPlan.TryBuild(new RaceJoinRequest { DisplayName = "Bob", SharedFolderPath = SharedPath, SaveName = Bob },
                view, Install(), n => false, out join, out reason), reason);
            Setup(join);
            Sync();
            ListHandles(ListHandlesKind.Committed);
            ListHandles(ListHandlesKind.Board);
            ListHandles(ListHandlesKind.RaceTimeline);
            Label("race6-b-has-it");

            // The save from before the flight holds no flight.
            LoadGame(Ana);
            Sync();
            ListHandles(ListHandlesKind.Committed);
            Label("race6-a-looked");
            Book(GameActionType.FacilityUpgrade);
            ParsekLog.Info(Seam, string.Format(AppliedLine, "upgrade-facility", "SpaceCenter/TrackingStation", "facility-upgrade", "level=1"));
            Sync(afterADoing: true);
            Label("race6-a-played-on");

            LoadGame(Bob);
            Sync();
            ListHandles(ListHandlesKind.Committed);
            ListHandles(ListHandlesKind.Board);
            ListHandles(ListHandlesKind.RaceTimeline);
            Label("race6-b-lost-it");
            session.Sync.Stop();
            Assert.Equal(new[] { "Bob joined the game", "1 shared flight left the game" }, messages);
            return string.Join("\n", log) + "\n";
        }

        // ------------------------------------------------------------------ the lane's patterns

        private const string ToolLine = "Tool used in this flight: kind={0} detail=";
        private const string MilestoneLine = "Game state: MilestoneAchieved '{0}' (awaiting reward enrichment)";
        private const string AppliedLine = "kscaction action={0} target={1} applied=true manifestKind={2} observedAfter={3}";
        private const string MirrorLine = "own mirror: standings={0} latest={1} chain={2} gaps={3} ignored={4} refused={5}";
        private const string OutcomeLine = "rival: player={0} outcome={1} seq={2} flights={3}";
        private const string WithdrawnLine = "rival's standing withdrawn: player={0} seq={1} file={2} reason={3}";
        private const string PassedOverLine = "standing passed over: seq={0} file={1} reason={2}";
        private const string AdoptedLine = "Adopted drone=";
        private const string NotCopiedLine = "not copied out: file=";

        /// <summary>What one play of the lane wrote; it waits for the exchange's own second, so it is played once.</summary>
        private static string played;

        private string Played => played ?? (played = PlayLane(1.1));

        private static string[] Patterns(string key)
        {
            return SinglePlayerInertnessTests.Patterns(File.ReadAllText(Race1LaneLogTests.Repo("harness", "scenarios", "RACE-6-two-saves-in-turn.toml")), key);
        }

        private static List<string> Reds(string text)
        {
            return Patterns("required").Where(p => !Regex.IsMatch(text, p))
                .Concat(Patterns("forbidden").Where(p => Regex.IsMatch(text, p))).ToList();
        }

        [Fact]
        public void EveryPattern_ReadsWhatTheExchangeWrites()
        {
            Assert.Empty(Reds(Played));
            Assert.Equal(15, Patterns("required").Length);
            Assert.DoesNotContain(SharedPath, Played);
            // The flight scene had shared it into the own mirror; the Space Center copies it out.
            Assert.Matches("MISSIONMARK label=race6-a-on-pad[\\s\\S]*?exported seq=2 flights=1 [\\s\\S]*?state=Held reason=in-flight[\\s\\S]*?copied out seq=2 ", Played);
        }

        /// <summary>She leaves before the flight scene has shared anything: the Space Center does it all.</summary>
        [Fact]
        public void AnExitBeforeTheFlightIsShared_IsGreenToo()
        {
            string text = PlayLane(0);
            Assert.Empty(Reds(text));
            Assert.DoesNotContain("state=Held reason=in-flight left=1", text);
        }

        /// <summary>A second share in the Space Center has no file left to copy; the first one still must have.</summary>
        [Fact]
        public void ASecondShareOfTheFlight_IsGreenOnlyWhenItsFilesWereCopied()
        {
            string text = PlayLane(1.1, true);
            Assert.Matches("copied out seq=2 files=3 of=3\n[\\s\\S]*copied out seq=3 files=0 of=3\n[\\s\\S]*ownSeq=3 ownFlights=1 ", text);
            Assert.Empty(Reds(text));
            foreach (string[] defect in new[]
            {
                new[] { "seq=2 files=3 of=3", "seq=2 files=0 of=3" },
                new[] { "seq=2 files=3 of=3", "seq=2 files=2 of=3" },
                new[] { "seq=3 files=0 of=3", "seq=3 files=0 of=4" },
                new[] { ".*copied out seq=3 .*\n", "" },
            })
            {
                string changed = Regex.Replace(text, defect[0], defect[1]);
                Assert.True(changed != text && Reds(changed).Count > 0, defect[0] + " -> " + defect[1] + " passes the lane");
            }
        }

        /// <summary>What each kind of defect would write instead; every one turns the lane red.</summary>
        [Theory]
        [InlineData("the flight is not shared", "flights=1 trees=1", "flights=0 trees=0")]
        [InlineData("a file of it stays behind", "files=3 of=3", "files=2 of=3")]
        [InlineData("Bob shares before he has looked", ".*not shared: reason=first-import.*\n", "")]
        [InlineData("Bob misses a file", ",2,1,3/3", ",2,1,2/3")]
        [InlineData("Bob is in another race", "(Join: raceId=race_)[0-9a-f]{4}", "$1zzzz")]
        [InlineData("stock paid no orbit", ".*MilestoneAchieved 'Kerbin/Orbit'.*\n", "")]
        [InlineData("the export has no milestone", "milestones=2 ", "milestones=0 ")]
        [InlineData("the date has no flight", "withoutFlight=0", "withoutFlight=1")]
        [InlineData("the teleport is not marked", ":tool:CheatTeleport", "")]
        [InlineData("the date is not covered", "(p_[0-9a-f]{32}@[0-9.]+):tool", "$1:unverified:not-covered $1:tool")]
        [InlineData("a cheated date holds the first", "Kerbin/Orbit holders=none names=''", "Kerbin/Orbit holders=x names='Ana'")]
        [InlineData("Bob's board has another date", "(a-flew ut=[\\s\\S]*?Kerbin/Orbit [^\n]*@)41.25", "${1}42.25")]
        [InlineData("Bob's board has no row", "(a-flew ut=[\\s\\S]*?)listhandles board row [^\n]*Kerbin/Orbit", "$1")]
        [InlineData("the row outlives the flight", "kind=board count=0 ", "kind=board count=2 ")]
        [InlineData("the launch is not told apart", ".*racetimeline event .* what=launch .*\n", "")]
        [InlineData("the launch has no site", " site='LaunchPad'", " site='none'")]
        [InlineData("the milestone has no ship", "(what=milestone id=Kerbin/Orbit .* ship=)'Jumping Flea'", "$1'none'")]
        [InlineData("the launch outlives the flight", "kind=racetimeline count=0 ", "kind=racetimeline count=1 ")]
        [InlineData("the board has no Ana", ".*board player .*'Ana'.*\n", "")]
        [InlineData("a rewatch does not freeze", ".*Freeze: on reason=rewatch.*\n", "")]
        [InlineData("the exchange goes on in a rewatch", ".*stopped, reason=frozen:rewatch.*\n", "")]
        [InlineData("the freeze outlives the rewatch", ".*Freeze: off after=.*\n", "")]
        [InlineData("the rewatch brings the share number back", "(a-rewatching ut=[\\s\\S]*?)ownSeq=2", "${1}ownSeq=1")]
        [InlineData("the rewatch takes the flight out", "(a-rewatching ut=[\\s\\S]*?)ownFlights=1", "${1}ownFlights=0")]
        [InlineData("nobody told of Bob", ".*Message posted: Bob.*\n", "")]
        [InlineData("a look takes the flight back", ".*not shared: reason=withdrawal.*\n", "")]
        [InlineData("no upgrade", ".*kscaction .*\n", "")]
        [InlineData("the player is not told", ".*Message posted: 1 shared.*\n", "")]
        [InlineData("the player is told twice", "(.*Message posted: 1 shared.*\n)", "$1$1")]
        [InlineData("a share number used twice", "seq=3 flights=0", "seq=2 flights=0")]
        [InlineData("Bob keeps the flight", ",3,0,0/0", ",3,1,3/3")]
        [InlineData("Bob stays at the share before", ",3,0,0/0", ",2,1,3/3")]
        [InlineData("the older save forks the chain", "latest=2 chain=ok", "latest=2 chain=broken at=2")]
        public void ADefect_TurnsTheLaneRed(string defect, string line, string instead)
        {
            string changed = Regex.Replace(Played, line, instead);
            Assert.True(changed != Played, defect + ": nothing to change");
            Assert.True(Reds(changed).Count > 0, defect + " passes the lane");
        }

        /// <summary>Each forbidden pattern, against a line that is written when that happens, put where it would stand.</summary>
        [Fact]
        public void EveryForbiddenPattern_ReadsItsOwnLine()
        {
            string p = "p_" + new string('0', 32);
            string message = "Message posted: 1 shared flight left the game";
            string committed = "listhandles kind=" + TestCommandListHandles.KindToken(ListHandlesKind.Committed) + " count=1 truncated=false";
            var cases = new[]
            {
                new[] { "Parsek", "race6-a-created", "ERROR" },
                new[] { "exported seq=3 flights=1", "race6-a-rewatching" },
                new[] { message, "race6-b-has-it" },
                new[] { message, "race6-a-played-on" },
                new[] { committed, "race6-b-has-it" },
                new[] { string.Format(MirrorLine, 3, 3, "ok", 1, 0, 0), "race6-a-looked" },
                new[] { string.Format(OutcomeLine, p, RivalStandingOutcome.Refused, 2, 1), "race6-b-has-it" },
                new[] { string.Format(WithdrawnLine, p, 2, "x.prec", "hash"), "race6-b-has-it" },
                new[] { NotCopiedLine + "x.prec reason=io", "race6-a-flew" },
            };
            string[] forbidden = Patterns("forbidden");
            Assert.Equal(forbidden.Length, cases.Length);
            for (int i = 0; i < cases.Length; i++)
            {
                string mark = "MISSIONMARK label=" + cases[i][1] + " ut=";
                Assert.Contains(mark, Played);
                string line = "[Parsek][" + (cases[i].Length > 2 ? cases[i][2] : "INFO") + "][" + (cases[i][0] == committed ? Seam : "RaceSync") + "] " + cases[i][0] + "\n";
                Assert.DoesNotMatch(forbidden[i], Played);
                Assert.Matches(forbidden[i], Regex.Replace(Played, "(.*" + mark + ")", line.Replace("$", "$$") + "$1"));
            }
            Assert.Matches(forbidden[8], "[Parsek][WARN][RaceSync] " + string.Format(PassedOverLine, 2, "x", "hash"));
        }

        /// <summary>The words of the lines that are typed here, in the source of what writes them.</summary>
        [Theory]
        [InlineData("TestCommandKscAction.cs", AppliedLine)]
        [InlineData("GameStateRecorder.Handlers.cs", "Game state: MilestoneAchieved '{milestoneId}' (awaiting reward enrichment)")]
        [InlineData("FlightRecorder.ToolUse.cs", "Tool used in this flight: kind=")]
        [InlineData("ParsekTestCommandAddon.ListHandles.cs", "listhandles kind={0} count={1} truncated={2}{3}")]
        [InlineData("RaceSyncDriver.cs", MirrorLine)]
        [InlineData("RivalImport.Outcome.cs", OutcomeLine)]
        [InlineData("RivalImport.Witness.cs", WithdrawnLine)]
        [InlineData("RaceSync.CopyOut.cs", PassedOverLine)]
        [InlineData("RaceSync.CopyOut.cs", NotCopiedLine)]
        [InlineData("RewatchSession.cs", AdoptedLine)]
        public void TheTypedLines_AreInTheSource(string file, string line)
        {
            string path = Directory.GetFiles(Race1LaneLogTests.Repo("Source", "Parsek"), file, SearchOption.AllDirectories).Single();
            Assert.Contains("\"" + line, SourceTextCache.ReadAllText(path));
        }
    }
}
