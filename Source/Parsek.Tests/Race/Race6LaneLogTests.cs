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
    /// The lane RACE-6-two-saves-in-turn (multiplayer T-39) before it flies. Its steps are played here with
    /// two saves and a shared folder on the disk: the setup, the host's exchange (<see cref="ParsekRaceBoot"/>,
    /// <see cref="RaceSyncDriver"/>, the transport and the import) and the read of the own flights are the
    /// game's own code, on real files. Only stock and the recorder are played by hand. Every pattern of the
    /// lane is matched against what that wrote.
    /// </summary>
    [Collection("Sequential")]
    public class Race6LaneLogTests : IDisposable
    {
        private const string Seam = "TestCommands", Ana = "fresh-career-a", Bob = "fresh-career-b";
        private const string Before = "race6-before-flight";

        private readonly List<string> log = new List<string>();
        private readonly List<string> messages = new List<string>();
        private readonly ParsekRaceBoot boot = new ParsekRaceBoot { OwnVesselForTesting = () => false };
        private readonly string root = Path.Combine(Path.GetTempPath(), "parsek-race6-" + Guid.NewGuid().ToString("N"));
        private RaceSession session;
        private string save;

        public Race6LaneLogTests()
        {
            Reset();
            ParsekLog.TestSinkForTesting = log.Add;
            ParsekLog.ScreenMessageSinkForTesting = (text, seconds) => messages.Add(text);
            ParsekGameModeGate.ModeOverrideForTesting = Game.Modes.CAREER;
            RaceSites.WorldForTesting = new FakeRaceSitesWorld();
            Directory.CreateDirectory(SharedPath);
        }

        public void Dispose()
        {
            RaceSites.Reconcile(SitesState.Stock, "test");
            RaceSites.WorldForTesting = null;
            Reset();
            ParsekLog.SuppressLogging = true;
            Directory.Delete(root, true);
        }

        private static void Reset()
        {
            RaceGate.Clear(out _);
            RaceFreeze.ResetForTesting();
            ParsekGameModeGate.ResetForTesting();
            RecordingPaths.SaveRootOverrideForTesting = null;
            RecordingStore.ResetForTesting();
            Ledger.ResetForTesting();
            ParsekScenario.ResetInstanceForTesting();
            EffectiveState.ResetCachesForTesting();
            ParsekLog.ResetTestOverrides();
        }

        // ------------------------------------------------------------------ the two saves

        private string SharedPath => Path.Combine(root, "shared");

        private string SaveDirectory(string name)
        {
            return Path.Combine(root, "saves", name);
        }

        /// <summary>A new save with its race directory on the disk.</summary>
        private sealed class DiskSave : IRaceNewSave
        {
            internal string Directory;
            internal Action BeforeStart;

            public bool Exists => false;
            public IRaceFolder RaceFolder => Parsek.RaceFolder.ForSave(Directory);

            public bool Create(out string detail)
            {
                detail = null;
                System.IO.Directory.CreateDirectory(Path.Combine(Directory, "Parsek", "Recordings"));
                return true;
            }

            public bool Mark(RaceLink link, out string detail)
            {
                detail = null;
                return true;
            }

            public bool Start(bool unscoredAccepted)
            {
                BeforeStart();
                return true;
            }

            public bool Discard() => true;
        }

        private readonly Dictionary<string, RaceLink> links = new Dictionary<string, RaceLink>();

        private void Setup(RaceSavePlan plan)
        {
            boot.DecideAtRequest(GameScenes.MAINMENU, default(ParsekRaceBoot.GameFacts));
            links[plan.SaveName] = plan.Link;
            string reason;
            var made = new DiskSave { Directory = SaveDirectory(plan.SaveName), BeforeStart = () => Load(plan.SaveName) };
            Assert.True(ParsekRaceSetup.Run(plan, made, RaceSharedFolder.Open(SharedPath), out reason), reason);
            Begin(false, true);
            ParsekLog.Info(Seam, TestCommandNewGame.FormatCompleteLine(TestCommandRaceSetup.BuildCompletePayload(plan,
                TestCommandNewGame.BuildCompletePayload(NewGameMode.Career, NewGamePreset.Easy, plan.SaveName, "SPACECENTER", 1, 250000, 0, 0)), 11.0));
        }

        private static RaceInstall Install()
        {
            RaceInstall install = RaceCreatePlanTests.Install();
            install.UtcNow = DateTime.UtcNow;
            return install;
        }

        /// <summary>A save is loaded, with the flights it holds.</summary>
        private void Load(string name, params Recording[] flights)
        {
            save = name;
            RecordingPaths.SaveRootOverrideForTesting = SaveDirectory(name);
            RecordingStore.ResetForTesting();
            Ledger.ResetForTesting();
            EffectiveState.ResetCachesForTesting();
            foreach (Recording rec in flights)
                Commit(rec);
            var mark = new ConfigNode("SCENARIO");
            RaceLinkCodec.Write(mark, links[name]);
            var facts = new ParsekRaceBoot.GameFacts { HasGame = true, RaceNode = mark, ActiveGameMode = true, SaveFolder = name };
            Assert.Null(ParsekRaceBoot.RefuseStart(facts, "SPACECENTER"));
            boot.DecideAtRequest(GameScenes.SPACECENTER, facts);
            ParsekRaceBoot.ApplyAfterLoad(ParsekRaceBoot.DecideFor(facts), "SPACECENTER");
        }

        /// <summary>A scene of the loaded save begins; the one before it ends.</summary>
        private void Begin(bool inFlight = false, bool loadedSave = false)
        {
            session?.Sync.Stop();
            // lastSyncRealTime counts whole seconds, and between two scenes of the game there is more than one.
            if (session != null)
                Thread.Sleep(1000 - DateTime.UtcNow.Millisecond);
            session = RaceSession.Open(links[save], RaceFolder.ForSave(SaveDirectory(save)));
            boot.StartSync(session, save, inFlight, loadedSave);
        }

        private void LoadGame(string name, params Recording[] flights)
        {
            Load(name, flights);
            Begin(false, true);
        }

        // ------------------------------------------------------------------ the lane's steps

        private void Label(string label)
        {
            ParsekLog.Info(Seam, TestCommandMissionMark.FormatMarkMessage(label, 12.5));
        }

        /// <summary><c>RaceCommand action=sync</c>, as its applier polls it.</summary>
        /// <param name="afterADoing">The verb's shortest time is waited out only where it matters.</param>
        private void Sync(bool afterADoing = false)
        {
            Assert.Null(TestCommandRaceCommand.DecideSyncStart(true, session.HasFolder, false, null));
            DateTime began = DateTime.UtcNow;
            string lastSync;
            do
            {
                Thread.Sleep(5);
                lastSync = session.Runtime.ReadLastSync();
                Assert.True((DateTime.UtcNow - began).TotalSeconds < 20, "the exchange does not end:\n" + string.Join("\n", log));
            }
            while (!TestCommandRaceCommand.IsSyncDone(session.Local.LastSyncRealTime, lastSync,
                (DateTime.UtcNow - began).TotalSeconds + (afterADoing ? 0 : TestCommandRaceCommand.SyncMinSeconds), session.Sync.Step()));
            ParsekLog.Info(Seam, TestCommandRaceCommand.FormatLine(TestCommandRaceCommand.BuildSyncPayload(lastSync,
                session.Runtime.ReadOwnStanding(), session.Runtime.ReadRivals())));
        }

        private void ListHandles(ListHandlesKind kind)
        {
            List<KeyValuePair<string, string>> payload = kind == ListHandlesKind.Board
                ? TestCommandBoardReadback.BuildPayload(session.Runtime.Board, session.Manifest)
                : TestCommandListHandles.BuildCommittedPayload(RecordingStore.CommittedRecordings.Select(r =>
                    (IReadOnlyList<CommittedRow>)new[] { new CommittedRow { RecordingId = r.RecordingId } }).ToList());
            ParsekLog.Info(Seam, string.Format("listhandles kind={0} count={1} truncated={2}{3}", TestCommandListHandles.KindToken(kind),
                TestCommandListHandles.CountFromPayload(payload, kind), TestCommandListHandles.TruncatedFromPayload(payload),
                kind == ListHandlesKind.Board ? TestCommandBoardReadback.SummaryTail(payload) : TestCommandListHandles.ChainsLogTail(payload, kind)));
            foreach (string line in TestCommandBoardReadback.LogLines(payload, kind))
                ParsekLog.Info(Seam, line);
        }

        /// <summary>The recorder's flight, with the files its commit writes: at 40 a teleport takes it into orbit.</summary>
        private Recording Fly()
        {
            string folder = Path.Combine(SaveDirectory(save), "Parsek", "Recordings");
            const string id = "rec_0123456789abcdef0123456789abcdef";
            var rec = new Recording
            {
                RecordingId = id, TreeId = "tree_0123456789abcdef0123456789abcdef", VesselName = "Jumping Flea", ExplicitStartUT = 20, ExplicitEndUT = 120,
                MergeState = MergeState.Immutable,
                // The seam marks the flight from its start.
                ToolUses = new List<ToolUse> { new ToolUse { Kind = ToolKind.TestTooling, FirstUT = 20 }, new ToolUse { Kind = ToolKind.CheatTeleport, FirstUT = TeleportUT } },
            };
            for (int ut = 20; ut <= 120; ut += 10)
                rec.Points.Add(new TrajectoryPoint { ut = ut, altitude = 70, bodyName = "Kerbin" });
            TrajectorySidecarV2.Write(Path.Combine(folder, id + ".prec"), rec, 1);
            SnapshotSidecarCodec.Write(Path.Combine(folder, id + "_ghost.craft"), VesselSnapshotBuilder.FleaRocket("Jumping Flea", "Jebediah Kerman", 7).Build());
            rec.PrecHash = SidecarContentHash.ComputeFile(Path.Combine(folder, id + ".prec"));
            rec.GhostSnapshotHash = SidecarContentHash.ComputeFile(Path.Combine(folder, id + "_ghost.craft"));
            return rec;
        }

        private static void Commit(Recording rec)
        {
            var tree = new RecordingTree { Id = rec.TreeId, TreeName = "Jumping Flea", RootRecordingId = rec.RecordingId };
            tree.AddOrReplaceRecording(rec);
            RecordingStore.AddCommittedInternal(rec);
            RecordingStore.AddCommittedTreeInternal(tree);
        }

        /// <summary>What stock pays in that flight, as its commit books it.</summary>
        private static void BookMilestones(string recordingId, params string[] ids)
        {
            foreach (string id in ids)
                Ledger.AddAction(new GameAction { Type = GameActionType.MilestoneAchievement, MilestoneId = id, UT = OrbitUT, RecordingId = recordingId });
        }

        private static void Book(GameActionType type)
        {
            Ledger.AddAction(new GameAction { Type = type, UT = 5, FacilityId = "SpaceCenter/TrackingStation", ToLevel = 2 });
        }

        private void FramesFor(double seconds)
        {
            DateTime until = DateTime.UtcNow.AddSeconds(seconds);
            while (DateTime.UtcNow < until)
            {
                session.Sync.Step();
                Thread.Sleep(5);
            }
        }

        private void FramesUntil(string line)
        {
            DateTime until = DateTime.UtcNow.AddSeconds(20);
            while (!log.Exists(l => l.Contains(line)))
            {
                Assert.True(DateTime.UtcNow < until, "never written: " + line);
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
            FramesFor(0.2);
            ParsekLog.Warn(Seam, SyncRejectedLine + TestCommandRaceCommand.DecideSyncStart(true, session.HasFolder, true, frozen));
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
            Label("race6-b-lost-it");
            session.Sync.Stop();
            Assert.Equal(new[] { "Bob joined the game", "1 shared flight left the game" }, messages);
            return string.Join("\n", log) + "\n";
        }

        // ------------------------------------------------------------------ the lane's patterns

        private const double TeleportUT = 40, OrbitUT = 41.25;
        private const string ToolLine = "Tool used in this flight: kind={0} detail=";
        private const string MilestoneLine = "Game state: MilestoneAchieved '{0}' (awaiting reward enrichment)";
        private const string AppliedLine = "kscaction action={0} target={1} applied=true manifestKind={2} observedAfter={3}";
        private const string MirrorLine = "own mirror: standings={0} latest={1} chain={2} gaps={3} ignored={4} refused={5}";
        private const string OutcomeLine = "rival: player={0} outcome={1} seq={2} flights={3}";
        private const string WithdrawnLine = "rival's standing withdrawn: player={0} seq={1} file={2} reason={3}";
        private const string PassedOverLine = "standing passed over: seq={0} file={1} reason={2}";
        private const string AdoptedLine = "Adopted drone=", SyncRejectedLine = "racecommand sync rejected reason=";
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
            Assert.Equal(12, Patterns("required").Length);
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
        [InlineData("the board has no Ana", ".*board player .*'Ana'.*\n", "")]
        [InlineData("a rewatch does not freeze", ".*Freeze: on reason=rewatch.*\n", "")]
        [InlineData("a sync in a rewatch is let through", "reason=race-frozen rewatch", "reason=racecommand-in-flight")]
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
        [InlineData("ParsekTestCommandAddon.RaceCommand.cs", SyncRejectedLine)]
        public void TheTypedLines_AreInTheSource(string file, string line)
        {
            string path = Directory.GetFiles(Race1LaneLogTests.Repo("Source", "Parsek"), file, SearchOption.AllDirectories).Single();
            Assert.Contains("\"" + line, SourceTextCache.ReadAllText(path));
        }
    }
}
