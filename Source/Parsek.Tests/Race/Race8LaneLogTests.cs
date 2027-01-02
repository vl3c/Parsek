using System;
using System.Collections;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Text.RegularExpressions;
using System.Threading;
using Parsek.InGameTests;
using Parsek.TestCommands;
using Xunit;

namespace Parsek.Tests.Race
{
    /// <summary>
    /// The lane RACE-8-export-self-heal-offline (multiplayer T-25) before it flies. <see cref="RaceLaneRig"/> plays its
    /// steps with a save and a shared folder on the disk, and every pattern of the lane is matched against what that
    /// wrote. The check that shares into a temporary folder runs here too, over the same flight.
    /// </summary>
    [Collection("Sequential")]
    public class Race8LaneLogTests : RaceLaneRig
    {
        private const string Ana = "fresh-career-a";

        private string Players => Path.Combine(SharedPath, "players", session.Link.PlayerId);

        private void CutOff(string action, bool cut)
        {
            ParsekLog.Info(Seam, TestCommandRaceCommand.FormatLine(TestCommandRaceCommand.BuildHoldPayload(action, RaceMainThreadTransport.HeldOffline != cut)));
            RaceMainThreadTransport.HeldOffline = cut;
        }

        private void PlayToTheFlight()
        {
            RaceCreatePlan create;
            string reason;
            Assert.True(RaceCreatePlan.TryBuild(new RaceCreateRequest
            {
                RaceName = "Cut Off", DisplayName = "Ana", SharedFolderPath = SharedPath, SaveName = Ana, TestGame = true,
            }, Install(), out create, out reason), reason);
            Setup(create);
            Sync();
            ParsekLog.Info(Seam, TestCommandRaceCommand.FormatLine(TestCommandRaceCommand.BuildStatusPayload(RaceGate.HasRaceMark,
                RaceGate.IsRaceActive, RaceGate.CurrentReason, RaceGate.CurrentLink, session, session.Runtime.ReadStatus(RaceSharedFolder.Open(SharedPath)),
                ParsekRaceBoot.OwnDisclosure(0))));
            Label("race8-created");

            CutOff("offline", true);
            Begin(inFlight: true);
            Recording flight = Fly();
            Commit(flight);
            FramesFor(1.1);
            Begin();
            SyncNow();
        }

        /// <summary>The real clock, some seconds ahead: a file counts as damaged in the second poll that finds it so.</summary>
        private sealed class ClockAhead : IRaceClock
        {
            internal double Seconds;

            public DateTime UtcNow => DateTime.UtcNow.AddSeconds(Seconds);
        }

        private void WaitSeconds(double seconds)
        {
            var ports = (SyncPorts)typeof(RaceSyncDriver).GetField("ports", BindingFlags.Instance | BindingFlags.NonPublic).GetValue(session.Sync);
            ports.Clock = new ClockAhead { Seconds = seconds };
        }

        /// <summary>The harness's <c>raceFolder</c> steps.</summary>
        private void Damage()
        {
            File.AppendAllText(Path.Combine(Players, "standings", "000001.pstd"), "\n// parsek harness raceFolder edit\n");
            File.AppendAllText(Path.Combine(Players, "player.cfg"), "\n// parsek harness raceFolder edit\n");
            Directory.Delete(Path.Combine(Players, "payload"), true);
        }

        private string PlayLane()
        {
            PlayToTheFlight();
            Assert.Equal(new[] { "000001.pstd" }, Directory.GetFiles(Path.Combine(Players, "standings")).Select(Path.GetFileName));
            Label("race8-cut-off");
            CutOff("online", false);
            SyncNow();
            Label("race8-out");
            SyncNow();
            Label("race8-quiet");
            Damage();
            SyncNow();
            Label("race8-damaged");
            WaitSeconds(47);
            SyncNow();
            Label("race8-healed");
            Batch();
            SyncNow();
            Label("race8-done");
            return string.Join("\n", log) + "\n";
        }

        /// <summary>The batch over the flight: the cell that shares into a folder of its own runs, the others need the game.</summary>
        private void Batch()
        {
            const string cells = "RaceExchangeInGame";
            ParsekLog.Info(cells, DerivedLine + "1 files=3");
            var memory = new SyncMemory();
            RaceContentTable content;
            RaceContentTables.TryGet(session.Link.ContentTableId, out content);
            IEnumerator check = RaceExchangeTests.ShareIntoATemporaryFolder(session, RaceFolder.ForSave(SaveDirectory(save)), memory,
                new RaceExportSource(memory.Files, ParsekRaceBoot.GravParameterOf, ParsekRaceBoot.FlownTree, () => false, content, session.Link.PartSets),
                null, new StandingGame(), save);
            while (check.MoveNext())
                Thread.Sleep(1);
            ParsekLog.Info(InGameTestRunner.BatchCompleteLogTag, InGameTestRunner.FormatBatchCompleteLine(5, 5, 0, 0, "RaceExchange", "SPACECENTER"));
        }

        private static string played;

        private string Played => played ?? (played = PlayLane());

        private static string Spec => File.ReadAllText(Race1LaneLogTests.Repo("harness", "scenarios", "RACE-8-export-self-heal-offline.toml"));

        private static List<string> Reds(string text)
        {
            return SinglePlayerInertnessTests.Patterns(Spec, "required").Where(p => !Regex.IsMatch(text, p))
                .Concat(SinglePlayerInertnessTests.Patterns(Spec, "forbidden").Where(p => Regex.IsMatch(text, p))).ToList();
        }

        [Fact]
        public void EveryPattern_ReadsWhatTheExchangeWrites()
        {
            Assert.Empty(Reds(Played));
            Assert.DoesNotContain(SharedPath, Played);
            // As the lane spells the damage and the wait.
            foreach (string file in new[] { "standings/000001.pstd", "player.cfg", "payload" })
                Assert.Contains("path = \"players/${me.playerId}/" + file + "\"", Spec);
            Assert.Contains("${damaged.ut+47}", Spec);
            Assert.True(OwnHeal.CountsAfter.TotalSeconds < 47 && RaceSyncDriver.PollEvery.TotalSeconds > 47);
        }

        [Fact]
        public void TheFolder_IsAsItWasBeforeTheDamage()
        {
            PlayToTheFlight();
            CutOff("online", false);
            SyncNow();
            Dictionary<string, string> before = Files();
            // Three files of the flight, her player.cfg, and three shares: the empty save, the flight, the flight with its numbers.
            Assert.Equal(7, before.Count);
            Damage();
            Assert.NotEqual(before, Files());
            SyncNow();
            Assert.NotEqual(before, Files());
            WaitSeconds(47);
            SyncNow();
            Assert.Equal(before, Files());
            Assert.Equal(new[] { RaceSync.MessagePutBack }, messages);
        }

        private Dictionary<string, string> Files()
        {
            return Directory.GetFiles(Players, "*", SearchOption.AllDirectories).ToDictionary(f => f, f => RaceHash.Proof256(File.ReadAllBytes(f)));
        }

        /// <summary>What each kind of defect would write instead; every one turns the lane red.</summary>
        [Theory]
        [InlineData("the switch is on already", "offline: changed=true", "offline: changed=false")]
        [InlineData("the flight is not shared", "flights=1 trees=1", "flights=0 trees=0")]
        [InlineData("the game does not say that the folder is away", ".*state=Offline.*\n", "")]
        [InlineData("the share is lost", "(racecommand offline[\\s\\S]*?)ownSeq=3 ownFlights=1", "$1ownSeq=1 ownFlights=0")]
        [InlineData("copied out while the folder is away", "(.*racecommand online: )", "[Parsek][INFO][RaceSync] copied out seq=2 files=3 of=3\n$1")]
        [InlineData("a file of the flight stays behind", "seq=2 files=3 of=3", "seq=2 files=2 of=3")]
        [InlineData("it never goes out", ".*copied out seq=2 .*\n", "")]
        [InlineData("another number once it is out", "(copied out seq=3 [\\s\\S]*?)ownSeq=3", "$1ownSeq=4")]
        [InlineData("shared again with nothing new", "(.*label=race8-quiet)", "[Parsek][INFO][RaceSync] exported seq=3 flights=1 trees=1 \n$1")]
        [InlineData("shared anew instead of put back", "(.*put back into the shared folder)", "[Parsek][INFO][RaceSync] exported seq=3 flights=1 trees=1 \n$1")]
        [InlineData("put back after one look", "(.*label=race8-damaged)", "[Parsek][INFO][RaceSync] put back into the shared folder: files=5 first=x\n$1")]
        [InlineData("a damaged file is left", "files=5 first", "files=4 first")]
        [InlineData("nothing is put back", ".*put back into the shared folder.*\n", "")]
        [InlineData("the player is not told", ".*Message posted: Files you shared.*\n", "")]
        [InlineData("the player is told twice", "(.*Message posted: Files you shared.*\n)", "$1$1")]
        [InlineData("a cell skips over the flight", ".*SharedFilesAreDerivedInSteps.*\n", "")]
        [InlineData("a flight without its ghost", "flights=1 files=3 ghosts=1", "flights=1 files=3 ghosts=0")]
        [InlineData("a failed cell", "passed=5 failed=0", "passed=4 failed=1")]
        [InlineData("a cell nobody pinned", "total=5 passed=5", "total=6 passed=6")]
        public void ADefect_TurnsTheLaneRed(string defect, string line, string instead)
        {
            string changed = Regex.Replace(Played, line, instead);
            Assert.True(changed != Played, defect + ": nothing to change");
            Assert.True(Reds(changed).Count > 0, defect + " passes the lane");
        }

        /// <summary>The words of the lines that are typed here and in the lane, in the source of what writes them.</summary>
        [Theory]
        [InlineData("RaceExchangeTests.cs", DerivedLine)]
        [InlineData("RaceSync.Heal.cs", "own shared file is gone or changed and cannot be put back: file=")]
        [InlineData("RaceSync.Heal.cs", "sharing stopped, two computers write as this player: file=")]
        [InlineData("RaceSync.CopyOut.cs", "not copied out: file=")]
        [InlineData("RaceSync.CopyOut.cs", "standing passed over: seq=")]
        public void TheTypedLines_AreInTheSource(string file, string line)
        {
            string path = Directory.GetFiles(Race1LaneLogTests.Repo("Source", "Parsek"), file, SearchOption.AllDirectories).Single();
            Assert.Contains("\"" + line, SourceTextCache.ReadAllText(path));
        }

        private const string DerivedLine = "SharedFilesAreDerivedInSteps: flights=";
    }
}
