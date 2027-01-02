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
        private const string FlightId = "rec_0123456789abcdef0123456789abcdef";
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

        /// <summary>The cell over the watch, on the pad. Its line and the watch's own are written by the code that writes them in the game.</summary>
        private static void StatsBatch()
        {
            ParsekLog.Info("TestRunner", FlightNotesInGameTests.Line(6.1, 4567, 7, new List<FlightNote>
            {
                FlightNote.Of(FlightNoteKind.LaunchWeight, 11.5, 6.1, "Kerbin"), FlightNote.Of(FlightNoteKind.LaunchValue, 11.5, 4567.25, "Kerbin"),
                FlightNote.Of(FlightNoteKind.GForce, 12.5, 1.0003, "Kerbin"),
            }));
            ParsekLog.Info(InGameTestRunner.BatchCompleteLogTag, InGameTestRunner.FormatBatchCompleteLine(3, 3, 0, 0, "RaceStats", "FLIGHT"));
        }

        private static void WatchBegins(string recordingId)
        {
            ParsekLog.Verbose("FlightNotes", FlightRecorder.NotesBeganLine(recordingId, "Jumping Flea", 7, false, 0, 2));
        }

        private static void WatchStops(string recordingId)
        {
            ParsekLog.Info("FlightNotes", FlightRecorder.NotesKeptLine(recordingId, "StopRecording", 4, 4, 1));
            var cost = new FlightNoteCost();
            foreach (double us in new double[] { 5000, 20, 10 })
                cost.Add((long)(us * System.Diagnostics.Stopwatch.Frequency / 1e6));
            ParsekLog.Verbose("FlightNotes", cost.Line(recordingId));
        }

        /// <summary>The rig has no planets, so its exchange counts no flight; this is the pass that the game runs beside it.</summary>
        private static void CountFlights()
        {
            List<RecordingTree> trees = RecordingStore.CommittedTrees.ToList();
            List<Recording> flights = FlightFactsCorpus.FlightsOf(trees);
            var memory = new FlightFactsMemory();
            var pass = new OwnStatsPass("k", new FlightFactsPass(flights, memory, FlightFactsBodies.Of), memory, () => FlightLinkReader.Steps(trees, null, null),
                new OwnFacts { Worlds = FlightFactsBodies.Names, StartWorld = "Kerbin" }, FlightFactsCorpus.Worlds, GameCalendar.StockKerbin);
            while (pass.Step())
            {
            }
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
                RaceName = "Finding Things", DisplayName = "Ana", SharedFolderPath = SharedPath, SaveName = Ana, TestGame = true,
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
            StatsBatch();
            WatchBegins(FlightId);
            Label("race54-b-on-pad");
            MoveTo("pad", 75000, "race54-b-in-space", "ReachedSpace");
            MoveTo("Monolith01", 75000, "race54-b-over-anomaly", "RecordsDistance");
            MoveTo("Monolith01", 60, "race54-b-at-anomaly", "POIKerbinMonolith01");
            MoveTo("runway", 0, "race54-b-on-runway", "RunwayLanding");
            MoveTo("pad", 0, "race54-b-back-on-pad", "LaunchPadLanding");
            MoveTo("grounds", 0, "race54-b-on-grounds", "KSCLanding");
            WatchStops(FlightId);
            Recording flight = Fly(id: FlightId);
            Commit(flight);
            BookMilestones(flight.RecordingId, "ReachedSpace", "POIKerbinMonolith01", "RunwayLanding", "LaunchPadLanding", "KSCLanding");
            Begin();
            Sync();
            CountFlights();
            SyncNow();
            ListHandles(ListHandlesKind.Board);
            Label("race54-b-flew");

            LoadGame(Ana);
            Sync();
            ListHandles(ListHandlesKind.Board);
            Label("race54-a-has-them");
            session.Sync.Stop();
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
            Assert.Equal(16, Patterns("required").Length);
            Assert.Equal(3, Patterns("forbidden").Length);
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
        [InlineData("the watch reads other than stock", "total=3 passed=3 failed=0", "total=3 passed=2 failed=1")]
        [InlineData("the cell over the watch skips", ".*RaceStatsInGame: stock.*\n", "")]
        [InlineData("the ship is not weighed at its launch", "promotion=False had=0 wrote=2", "promotion=False had=0 wrote=0")]
        [InlineData("the watch is off in a multiplayer game", ".*Watch began: .*\n", "")]
        [InlineData("it lists other parts than the ship has", "parts=7 promotion", "parts=6 promotion")]
        [InlineData("nothing is noted after the launch", "kept=4 written=4", "kept=2 written=2")]
        [InlineData("the watch is too slow", "usEach=15\\.0", "usEach=151.0")]
        [InlineData("it does not run at each tick", "ticks=3 ", "ticks=0 ")]
        [InlineData("the flight is not counted", "flights counted: flights=1 ships=1", "flights counted: flights=0 ships=0")]
        [InlineData("the counting breaks off", ".*flights counted: .*\n", "")]
        [InlineData("an error", "(MISSIONMARK label=race54-a-has-them )", "[Parsek][ERROR][Race] x\n$1")]
        public void ADefect_TurnsTheLaneRed(string defect, string line, string instead)
        {
            string changed = Regex.Replace(Played, line, instead);
            Assert.True(changed != Played, defect + ": nothing to change");
            Assert.True(Reds(changed).Count > 0, defect + " passes the lane");
        }
    }
}
