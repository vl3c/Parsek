using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;
using Parsek.TestCommands;
using Xunit;

namespace Parsek.Tests.Race
{
    /// <summary>
    /// The lane RACE-39-shared-pad-new-suit before it flies. <see cref="RaceLaneRig"/> plays its two saves on the
    /// disk; the change of name and suit is the one the Settings window makes, and the rows of the ghosts are made up.
    /// </summary>
    [Collection("Sequential")]
    public class Race39LaneLogTests : RaceLaneRig
    {
        private const string Ana = "race39-a", Bob = "race39-b";

        private void ListRivals(bool inFlight, params string[] ghosts)
        {
            var reading = new RivalsReading { RaceRuns = true, LaneExists = inFlight, Rivals = new List<RivalRow>(), Ghosts = new List<RivalGhostRow>() };
            RivalStandingVerdict her = session.Runtime.ReadRivals().Single();
            reading.Rivals.Add(new RivalRow
            {
                PlayerId = her.PlayerId, SiteSlot = her.Shared.Look.SiteSlot, Look = her.Shared.Look.Look, AppliedSeq = her.AppliedSeq,
                Recordings = her.Shared.Recordings.Count, FilesDone = her.FilesDone, FilesTotal = her.FilesTotal,
            });
            foreach (string id in ghosts)
                reading.Ghosts.Add(new RivalGhostRow
                {
                    PlayerId = her.PlayerId, RecordingId = id, BodyName = "Kerbin", Altitude = 822, Verdict = RivalLaneFrame.Token(RivalLaneVerdict.Play),
                    HasMesh = true, FromShip = 24,
                });
            List<KeyValuePair<string, string>> payload = TestCommandRivalsReadback.BuildPayload(reading);
            ParsekLog.Info(Seam, "listhandles kind=rivals count=1 truncated=false" + TestCommandListHandles.ChainsLogTail(payload, ListHandlesKind.Rivals));
            foreach (string line in TestCommandRivalsReadback.LogLines(payload, ListHandlesKind.Rivals))
                ParsekLog.Info(Seam, line);
        }

        private static void Launched(string vessel)
        {
            ParsekLog.Info(Seam, "launchfromeditor complete scene=FLIGHT vessel=" + vessel + " pid=7 site=Desert_Launch_Site situation=PRELAUNCH");
        }

        private string PlayLane()
        {
            string reason;
            Assert.True(RaceCreatePlan.TryBuild(new RaceCreateRequest
            {
                RaceName = "One Pad", DisplayName = "Ana", SharedFolderPath = SharedPath, SaveName = Ana, PartSets = new string[0], TestGame = true,
            }, Install(), out RaceCreatePlan create, out reason), reason);
            Setup(create);
            Begin(inFlight: true);
            Launched("Jumping Flea");
            ParsekLog.Info(Seam, "evaexit complete kerbal=Jebediah Kerman evaPid=9 released=true standoff=skipped");
            Label("race39-a-outside");
            Recording ship = Fly(), kerbal = Fly(null, "rec_fedcba9876543210fedcba9876543210", "tree_fedcba9876543210fedcba9876543210");
            Commit(ship);
            Commit(kerbal);
            Begin();
            Sync();
            Label("race39-a-shared");

            Assert.True(RaceJoinView.TryRead(RaceSharedFolder.Open(SharedPath), out RaceJoinView view, out reason), reason);
            Assert.True(RaceJoinPlan.TryBuild(new RaceJoinRequest { DisplayName = "Bob", SharedFolderPath = SharedPath, SaveName = Bob },
                view, Install(), n => false, out RaceJoinPlan join, out reason), reason);
            Setup(join);
            Sync();
            ListRivals(false);
            ListHandles(ListHandlesKind.Board);
            Label("race39-b-joined");

            LoadGame(Ana, ship, kerbal);
            IRaceFolder own = RaceFolder.ForSave(SaveDirectory(Ana));
            Assert.True(RacePlayerSettings.TrySetPlayer(session, "Anja", 2, 3, own, RaceSharedFolder.Open, out reason), reason);
            LoadGame(Ana, ship, kerbal);
            Sync();
            Label("race39-a-changed");

            LoadGame(Bob);
            Sync();
            ListRivals(false);
            ListHandles(ListHandlesKind.Board);
            Label("race39-b-has-it");
            Begin(inFlight: true);
            Launched("Kerbal X");
            Assert.Equal("kerbalEVAFuture", new RaceLookDresser(3, name => true).SubstitutePartName("kerbalEVA"));
            ListRivals(true, ship.RecordingId, kerbal.RecordingId);
            Label("race39-b-sees-her");
            ListRivals(true);
            Label("race39-end");
            session.Sync.Stop();
            return string.Join("\n", log) + "\n";
        }

        private static string played;

        private string Played => played ?? (played = PlayLane());

        private static string[] Patterns(string key)
        {
            return SinglePlayerInertnessTests.Patterns(File.ReadAllText(Race1LaneLogTests.Repo("harness", "scenarios", "RACE-39-shared-pad-new-suit.toml")), key);
        }

        private static List<string> Reds(string text)
        {
            return Patterns("required").Where(p => !Regex.IsMatch(text, p))
                .Concat(Patterns("forbidden").Where(p => Regex.IsMatch(text, p))).ToList();
        }

        [Fact]
        public void EveryPattern_ReadsWhatTheGameWrites()
        {
            Assert.True(Reds(Played).Count == 0, string.Join("\n", Reds(Played)) + "\n----\n" + Played);
        }

        /// <summary>What each kind of defect would write instead; every one turns the lane red.</summary>
        [Theory]
        [InlineData("she launched from her own pad", "vessel=Jumping Flea pid=7 site=Desert_Launch_Site", "vessel=Jumping Flea pid=7 site=LaunchPad")]
        [InlineData("her pilot is not in the share", "ownFlights=2 rivals=0", "ownFlights=1 rivals=0")]
        [InlineData("he misses a file", "(p_[0-9a-f]{32},\\d+,2),(\\d+)/\\d+", "$1,$2/99")]
        [InlineData("the page changed the name only", "look=0 to 2", "look=0 to 0")]
        [InlineData("the new name does not reach him", "name='Anja'", "name='Ana'")]
        [InlineData("the new suit does not reach him", "slot=0 look=2", "slot=0 look=0")]
        [InlineData("the kerbal keeps the old suit", "Ghost kerbal: look=3", "Ghost kerbal: look=0")]
        [InlineData("her kerbal is not shown", "lane=on ghosts=2", "lane=on ghosts=1")]
        [InlineData("they stand elsewhere", "fromShip=24", "fromShip=2400")]
        [InlineData("something stays on the pad", "(race39-b-sees-her[\\s\\S]*?)lane=on ghosts=0", "$1lane=on ghosts=1")]
        [InlineData("a ghost touches things", "colliders=0", "colliders=2")]
        [InlineData("a ghost is a vessel", "vessel=false", "vessel=true")]
        public void ADefect_TurnsTheLaneRed(string defect, string from, string to)
        {
            string broken = Regex.Replace(Played, from, to);
            Assert.True(broken != Played, defect + ": '" + from + "' is not in what the lane writes");
            Assert.True(Reds(broken).Count > 0, defect + " would pass");
        }
    }
}
