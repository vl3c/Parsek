using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;
using Parsek.InGameTests;
using Parsek.TestCommands;
using Xunit;

namespace Parsek.Tests.Race
{
    /// <summary>
    /// The lane RACE-54-extra-entries (multiplayer R7-15) before it flies. <see cref="RaceLaneRig"/> plays its steps with two saves
    /// and a shared folder on the disk; what only the running game knows, its two cells' lines and stock's milestones, is typed here.
    /// </summary>
    [Collection("Sequential")]
    public class Race54LaneLogTests : RaceLaneRig
    {
        private const string Ana = "fresh-career-a", Bob = "fresh-career-b";
        private const string MilestoneLine = "Game state: MilestoneAchieved '{0}' (awaiting reward enrichment)";

        private static string played;

        private string Played => played ?? (played = PlayLane());

        private void Batch()
        {
            const string file = "RaceAnomaliesInGameTests.cs";
            string seed = RaceIds.GameSeed(session.Link.RaceId).ToString();
            foreach (string world in new[] { "Kerbin", "Mun" })
                Race9LaneLogTests.Line(file, "RaceAnomalies", "GreenMonolith: world=", world, " seed=", seed, " drawn=", "12.345", ",", "-67.890",
                    " stands=", "12.345", ",", "-67.891", " off=", "4");
            for (int slot = 0; slot < 4; slot++)
                Race9LaneLogTests.Line(file, "RaceAnomalies", "NearestAnomaly: slot=", slot.ToString(), " name=", "Monolith02", " meters=", "80412");
            ParsekLog.Info(InGameTestRunner.BatchCompleteLogTag, InGameTestRunner.FormatBatchCompleteLine(2, 2, 0, 0, "RaceAnomalies", "SPACECENTER"));
        }

        private void MoveTo(string at, double alt, string label, params string[] stockIds)
        {
            ParsekLog.Info(Seam, TestCommandCheatTeleportPosition.FormatLine("Jumping Flea", "Kerbin", at, alt, -0.1, 105.4, TeleportUT));
            Label(label);
            foreach (string id in stockIds)
                ParsekLog.Info("GameStateRecorder", string.Format(MilestoneLine, id));
        }

        private string PlayLane()
        {
            RaceCreatePlan create;
            string reason;
            Assert.True(RaceCreatePlan.TryBuild(new RaceCreateRequest
            {
                RaceName = "Finding Things", DisplayName = "Ana", SharedFolderPath = SharedPath, SaveName = Ana, PartSets = new string[0], TestGame = true,
            }, Install(), out create, out reason), reason);
            Setup(create);
            Batch();
            Sync();
            Label("race54-a-created");

            RaceJoinView view;
            RaceJoinPlan join;
            Assert.True(RaceJoinView.TryRead(RaceSharedFolder.Open(SharedPath), out view, out reason), reason);
            Assert.True(RaceJoinPlan.TryBuild(new RaceJoinRequest { DisplayName = "Bob", SharedFolderPath = SharedPath, SaveName = Bob },
                view, Install(), n => false, out join, out reason), reason);
            Setup(join);
            Batch();
            Sync();
            Label("race54-b-joined");

            Begin(inFlight: true);
            Label("race54-b-on-pad");
            MoveTo("pad", 75000, "race54-b-in-space", "ReachedSpace");
            MoveTo("Monolith01", 60, "race54-b-at-anomaly", "POIKerbinMonolith01");
            MoveTo("runway", 0, "race54-b-on-runway", "RunwayLanding");
            // The pad's name holds both words.
            MoveTo("pad", 0, "race54-b-back-on-pad", "KSCLanding", "LaunchPadLanding");
            Recording flight = Fly();
            Commit(flight);
            BookMilestones(flight.RecordingId, "ReachedSpace", "POIKerbinMonolith01", "RunwayLanding", "KSCLanding", "LaunchPadLanding");
            Begin();
            Sync();
            ListHandles(ListHandlesKind.Board);
            Label("race54-b-flew");

            LoadGame(Ana);
            Sync();
            ListHandles(ListHandlesKind.Board);
            Label("race54-a-has-them");
            session.Sync.Stop();
            Assert.DoesNotContain(messages, m => m.Contains("onolith"));
            return string.Join("\n", log) + "\n";
        }

        private static string[] Patterns(string key)
        {
            return SinglePlayerInertnessTests.Patterns(File.ReadAllText(Race1LaneLogTests.Repo("harness", "scenarios", "RACE-54-extra-entries.toml")), key);
        }

        private static List<string> Reds(string text)
        {
            return Patterns("required").Where(p => !Regex.IsMatch(text, p)).Concat(Patterns("forbidden").Where(p => Regex.IsMatch(text, p))).ToList();
        }

        [Fact]
        public void EveryPattern_ReadsWhatTheGameWrites()
        {
            Assert.Empty(Reds(Played));
            Assert.Equal(12, Patterns("required").Length);
            Assert.Equal(4, Patterns("forbidden").Length);
        }

        [Theory]
        [InlineData("the two saves draw it in two places", "(a-created ut=[\\s\\S]*?world=Kerbin seed=\\d+ drawn=)12", "${1}13")]
        [InlineData("it stands where another seed put it", "world=Kerbin (.*) off=4\n", "world=Kerbin $1 off=400\n")]
        [InlineData("an anomaly at a pad", "slot=0 name=Monolith02 meters=80412", "slot=0 name=Monolith02 meters=2093")]
        [InlineData("a cell fails", "passed=2 failed=0", "passed=1 failed=1")]
        [InlineData("a cell fails in Bob's save alone", "(a-created ut=[\\s\\S]*?)passed=2 failed=0", "$1passed=1 failed=1")]
        [InlineData("no anomaly", ".*MilestoneAchieved 'POIKerbinMonolith01'.*\n", "")]
        [InlineData("no runway landing", ".*MilestoneAchieved 'RunwayLanding'.*\n", "")]
        [InlineData("no pad landing", ".*MilestoneAchieved 'LaunchPadLanding'.*\n", "")]
        [InlineData("no space center landing", ".*MilestoneAchieved 'KSCLanding'.*\n", "")]
        [InlineData("the anomaly does not reach Ana", "(b-flew ut=[\\s\\S]*?)listhandles board row [^\n]*Kerbin/Anomaly", "$1")]
        [InlineData("the runway has another date at Ana's", "(b-flew ut=[\\s\\S]*?Kerbin/RunwayLanding [^\n]*@)41.25", "${1}42.25")]
        [InlineData("a cheated date scores", "Kerbin/LaunchPadLanding holders=none names=''", "Kerbin/LaunchPadLanding holders=x names='Bob'")]
        [InlineData("the anomaly is there from the pad", "(MISSIONMARK label=race54-b-on-pad .*\n)", "$1MilestoneAchieved 'POIKerbinKSC2'\n")]
        [InlineData("a message names it", "(MISSIONMARK label=race54-a-has-them )", "Message posted: Bob found Monolith01\n$1")]
        [InlineData("an error", "(MISSIONMARK label=race54-a-has-them )", "[Parsek][ERROR][Race] x\n$1")]
        public void ADefect_TurnsTheLaneRed(string defect, string line, string instead)
        {
            string changed = Regex.Replace(Played, line, instead);
            Assert.True(changed != Played, defect + ": nothing to change");
            Assert.True(Reds(changed).Count > 0, defect + " passes the lane");
        }
    }
}
