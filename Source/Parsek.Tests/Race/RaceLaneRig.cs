using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading;
using Parsek.TestCommands;
using Parsek.Tests.Generators;
using Xunit;

namespace Parsek.Tests.Race
{
    /// <summary>
    /// Plays the steps of a lane whose saves share, on real files, before it flies: the setup, the host's exchange
    /// (<see cref="ParsekRaceBoot"/>, <see cref="RaceSyncDriver"/>, the transport and the import) and the read of the
    /// own flights are the game's own code. Only stock and the recorder are played by hand.
    /// </summary>
    public abstract class RaceLaneRig : IDisposable
    {
        private protected readonly List<string> log = new List<string>();
        private protected readonly List<string> messages = new List<string>();
        private protected readonly ParsekRaceBoot boot = new ParsekRaceBoot { OwnVesselForTesting = () => false, BodyForTesting = FlightFactsBodies.Of };
        // Short: the game refuses a shared folder with too long a path, and a build machine's temp folder is deep.
        private protected readonly string root = Path.Combine(Path.GetTempPath(), "prl-" + Guid.NewGuid().ToString("N").Substring(0, 12));
        private protected RaceSession session;
        private protected string save;

        private protected const string Seam = "TestCommands";
        private protected const double TeleportUT = 40, OrbitUT = 41.25;

        protected RaceLaneRig()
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
            RaceMainThreadTransport.HeldOffline = false;
            RaceSites.Reconcile(SitesState.Stock, "test");
            RaceSites.WorldForTesting = null;
            Reset();
            ParsekLog.SuppressLogging = true;
            Directory.Delete(root, true);
        }

        private protected static void Reset()
        {
            RaceGate.Clear(out _);
            RaceFreeze.ResetForTesting();
            RaceClock.AheadForTesting = TimeSpan.Zero;
            ParsekGameModeGate.ResetForTesting();
            RecordingPaths.SaveRootOverrideForTesting = null;
            RecordingStore.ResetForTesting();
            Ledger.ResetForTesting();
            ParsekScenario.ResetInstanceForTesting();
            EffectiveState.ResetCachesForTesting();
            ParsekLog.ResetTestOverrides();
        }

        // ------------------------------------------------------------------ the two saves

        private protected string SharedPath => Path.Combine(root, "shared");

        private protected string SaveDirectory(string name)
        {
            return Path.Combine(root, "saves", name);
        }

        /// <summary>A new save with its race directory on the disk.</summary>
        private protected sealed class DiskSave : IRaceNewSave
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

        private protected readonly Dictionary<string, RaceLink> links = new Dictionary<string, RaceLink>();

        private protected void Setup(RaceSavePlan plan)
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

        private protected static RaceInstall Install()
        {
            RaceInstall install = RaceCreatePlanTests.Install();
            install.UtcNow = DateTime.UtcNow;
            return install;
        }

        /// <summary>A save is loaded, with the flights it holds.</summary>
        private protected void Load(string name, params Recording[] flights)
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
        private protected void Begin(bool inFlight = false, bool loadedSave = false)
        {
            session?.Sync.Stop();
            // lastSyncRealTime counts whole seconds, and between two scenes of the game there is more than one.
            if (session != null)
                RaceClock.AheadForTesting += TimeSpan.FromMilliseconds(1000 - new RaceClock().UtcNow.Millisecond);
            session = RaceSession.Open(links[save], RaceFolder.ForSave(SaveDirectory(save)));
            boot.StartSync(session, save, inFlight, loadedSave);
        }

        private protected void LoadGame(string name, params Recording[] flights)
        {
            Load(name, flights);
            Begin(false, true);
        }

        // ------------------------------------------------------------------ the lane's steps

        private protected void Label(string label)
        {
            ParsekLog.Info(Seam, TestCommandMissionMark.FormatMarkMessage(label, 12.5));
        }

        /// <summary><c>RaceCommand action=sync</c>, as its applier polls it.</summary>
        /// <param name="afterADoing">The verb's shortest time is waited out only where it matters.</param>
        private protected void Sync(bool afterADoing = false)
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
                (DateTime.UtcNow - began).TotalSeconds + (afterADoing ? 0 : TestCommandRaceCommand.SyncMinSeconds), StepToTheLastShare(session.Sync)));
            LogSync(lastSync);
        }

        /// <summary><c>RaceCommand action=sync now=true</c>.</summary>
        private protected void SyncNow()
        {
            session.Sync.RequestSyncNow();
            DateTime began = DateTime.UtcNow;
            while (!TestCommandRaceCommand.IsRequestedSyncDone(session.Sync.IsSyncRequested, TestCommandRaceCommand.SyncMinSeconds,
                StepToTheLastShare(session.Sync)))
            {
                Thread.Sleep(5);
                Assert.True((DateTime.UtcNow - began).TotalSeconds < 20, "the exchange does not end:\n" + string.Join("\n", log));
            }
            LogSync(session.Runtime.ReadLastSync());
        }

        /// <summary>A frame of the applier. The numbers of a flight go out at the next look, up to a second after they are counted: the clock runs ahead to it.</summary>
        internal static bool StepToTheLastShare(RaceSyncDriver sync)
        {
            if (sync.Step())
                return true;
            if (!sync.HasNumbersToShare)
                return false;
            RaceClock.AheadForTesting += TimeSpan.FromSeconds(0.1);
            return true;
        }

        private void LogSync(string lastSync)
        {
            ParsekLog.Info(Seam, TestCommandRaceCommand.FormatLine(TestCommandRaceCommand.BuildSyncPayload(lastSync,
                session.Runtime.ReadOwnStanding(), session.Runtime.ReadRivals())));
        }

        private protected void ListHandles(ListHandlesKind kind)
        {
            List<KeyValuePair<string, string>> payload = kind == ListHandlesKind.Board
                ? TestCommandBoardReadback.BuildPayload(session.Runtime.Board, session.Manifest)
                : kind == ListHandlesKind.RaceTimeline
                ? TestCommandRaceTimelineReadback.BuildPayload(session.Runtime.View(), 120)
                : TestCommandListHandles.BuildCommittedPayload(RecordingStore.CommittedRecordings.Select(r =>
                    (IReadOnlyList<CommittedRow>)new[] { new CommittedRow { RecordingId = r.RecordingId } }).ToList());
            ParsekLog.Info(Seam, string.Format("listhandles kind={0} count={1} truncated={2}{3}", TestCommandListHandles.KindToken(kind),
                TestCommandListHandles.CountFromPayload(payload, kind), TestCommandListHandles.TruncatedFromPayload(payload),
                kind == ListHandlesKind.Board ? TestCommandBoardReadback.SummaryTail(payload) : TestCommandListHandles.ChainsLogTail(payload, kind)));
            foreach (string line in TestCommandBoardReadback.LogLines(payload, kind).Concat(TestCommandRaceTimelineReadback.LogLines(payload, kind)))
                ParsekLog.Info(Seam, line);
        }

        /// <summary>The recorder's flight, with the files its commit writes: at 40 a teleport takes it into orbit.</summary>
        private protected Recording Fly(string anotherPart = null, string id = "rec_0123456789abcdef0123456789abcdef", string treeId = "tree_0123456789abcdef0123456789abcdef")
        {
            string folder = Path.Combine(SaveDirectory(save), "Parsek", "Recordings");
            var rec = new Recording
            {
                RecordingId = id, TreeId = treeId, VesselName = "Jumping Flea", ExplicitStartUT = 20, ExplicitEndUT = 120,
                MergeState = MergeState.Immutable, LaunchSiteName = "LaunchPad", StartSituation = "Prelaunch",
                // The seam marks the flight from its start.
                ToolUses = new List<ToolUse> { new ToolUse { Kind = ToolKind.TestTooling, FirstUT = 20 }, new ToolUse { Kind = ToolKind.CheatTeleport, FirstUT = TeleportUT } },
            };
            for (int ut = 20; ut <= 120; ut += 10)
                rec.Points.Add(new TrajectoryPoint { ut = ut, altitude = 70, bodyName = "Kerbin" });
            TrajectorySidecarV2.Write(Path.Combine(folder, id + ".prec"), rec, 1);
            VesselSnapshotBuilder ship = VesselSnapshotBuilder.FleaRocket("Jumping Flea", "Jebediah Kerman", 7);
            if (anotherPart != null)
                ship.AddPart(anotherPart, parentIndex: 1);
            SnapshotSidecarCodec.Write(Path.Combine(folder, id + "_ghost.craft"), ship.Build());
            rec.PrecHash = SidecarContentHash.ComputeFile(Path.Combine(folder, id + ".prec"));
            rec.GhostSnapshotHash = SidecarContentHash.ComputeFile(Path.Combine(folder, id + "_ghost.craft"));
            return rec;
        }

        private protected static void Commit(Recording rec)
        {
            var tree = new RecordingTree { Id = rec.TreeId, TreeName = "Jumping Flea", RootRecordingId = rec.RecordingId };
            tree.AddOrReplaceRecording(rec);
            RecordingStore.AddCommittedInternal(rec);
            RecordingStore.AddCommittedTreeInternal(tree);
        }

        /// <summary>What stock pays in that flight, as its commit books it.</summary>
        private protected static void BookMilestones(string recordingId, params string[] ids)
        {
            foreach (string id in ids)
                Ledger.AddAction(new GameAction { Type = GameActionType.MilestoneAchievement, MilestoneId = id, UT = OrbitUT, RecordingId = recordingId });
        }

        private protected static void Book(GameActionType type)
        {
            Ledger.AddAction(new GameAction { Type = type, UT = 5, FacilityId = "SpaceCenter/TrackingStation", ToLevel = 2 });
        }

        private protected void FramesFor(double seconds)
        {
            DateTime until = DateTime.UtcNow.AddSeconds(seconds);
            while (DateTime.UtcNow < until)
            {
                session.Sync.Step();
                Thread.Sleep(5);
            }
        }
    }
}
