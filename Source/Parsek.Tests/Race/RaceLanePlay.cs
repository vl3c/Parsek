using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;
using System.Threading;
using Parsek.TestCommands;
using Xunit;

namespace Parsek.Tests.Race
{
    /// <summary>
    /// Plays the steps of a race lane before it flies, with real saves and a shared folder on the disk: the
    /// setup, the host's exchange (<see cref="ParsekRaceBoot"/>, <see cref="RaceSyncDriver"/>, the transport
    /// and the import), the board and the seam's lines are the game's own code. Only stock and the recorder
    /// are played by hand. A lane's class matches its patterns against <see cref="log"/>.
    /// </summary>
    public abstract class RaceLanePlay : IDisposable
    {
        private protected const string Seam = "TestCommands";

        private protected readonly List<string> log = new List<string>();
        private protected readonly List<string> messages = new List<string>();
        private readonly ParsekRaceBoot boot = new ParsekRaceBoot { OwnVesselForTesting = () => false };
        private readonly string root = Path.Combine(Path.GetTempPath(), "parsek-lane-" + Guid.NewGuid().ToString("N"));
        private protected RaceSession session;
        private protected string save;

        protected RaceLanePlay()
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

        // ------------------------------------------------------------------ the saves

        private protected string SharedPath => Path.Combine(root, "shared");

        private protected string SaveDirectory(string name)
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

        /// <summary>The seat of a player who is in the shared folder, with a new save.</summary>
        private protected RaceSavePlan StartOver(string playerId, string saveName)
        {
            RaceJoinView view;
            RaceJoinPlan plan;
            string reason;
            Assert.True(RaceJoinView.TryRead(RaceSharedFolder.Open(SharedPath), out view, out reason), reason);
            Assert.True(RaceJoinPlan.TryBuild(new RaceJoinRequest { StartOverPlayerId = playerId, SharedFolderPath = SharedPath, SaveName = saveName },
                view, Install(), n => false, out plan, out reason), reason);
            return plan;
        }

        /// <summary>The shared folder is a copy of a committed one from now on, as staging and <c>raceFolder op=replace</c> make it.</summary>
        private protected void PutShared(string fixture)
        {
            string from = Race1LaneLogTests.Repo("harness", "fixtures", "race", fixture);
            Directory.Delete(SharedPath, true);
            foreach (string file in Directory.GetFiles(from, "*", SearchOption.AllDirectories))
            {
                string to = SharedPath + file.Substring(from.Length);
                Directory.CreateDirectory(Path.GetDirectoryName(to));
                File.Copy(file, to);
            }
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

        private protected static void Commit(Recording rec)
        {
            var tree = new RecordingTree { Id = rec.TreeId, TreeName = "Jumping Flea", RootRecordingId = rec.RecordingId };
            tree.AddOrReplaceRecording(rec);
            RecordingStore.AddCommittedInternal(rec);
            RecordingStore.AddCommittedTreeInternal(tree);
        }

        /// <summary>A scene of the loaded save begins; the one before it ends.</summary>
        private protected void Begin(bool inFlight = false, bool loadedSave = false)
        {
            session?.Sync.Stop();
            // lastSyncRealTime counts whole seconds, and between two scenes of the game there is more than one.
            if (session != null)
                Thread.Sleep(1000 - DateTime.UtcNow.Millisecond);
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
                (DateTime.UtcNow - began).TotalSeconds + (afterADoing ? 0 : TestCommandRaceCommand.SyncMinSeconds), session.Sync.Step()));
            ParsekLog.Info(Seam, TestCommandRaceCommand.FormatLine(TestCommandRaceCommand.BuildSyncPayload(lastSync,
                session.Runtime.ReadOwnStanding(), session.Runtime.ReadRivals())));
        }

        /// <summary>
        /// The Settings button and the wait for what it began: without it a scene looks at the shared folder when
        /// it begins and then once a minute, and <c>action=sync</c> is only the wait.
        /// </summary>
        private protected void SyncNow()
        {
            Assert.Null(SettingsRaceSection.WhyGreyed(session, SettingsRaceButton.SyncNow));
            SettingsRaceSection.Press(session, SettingsRaceButton.SyncNow);
            Sync(afterADoing: true);
        }

        private protected void ListHandles(ListHandlesKind kind)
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
    }

    /// <summary>A lane's log patterns against a text, and the checks every such class makes of them.</summary>
    internal static class LanePatterns
    {
        internal static string[] Of(string lane, string key)
        {
            return SinglePlayerInertnessTests.Patterns(File.ReadAllText(Race1LaneLogTests.Repo("harness", "scenarios", lane + ".toml")), key);
        }

        /// <summary>The required patterns the text lacks and the forbidden ones it has.</summary>
        internal static List<string> Reds(string lane, string text)
        {
            return Of(lane, "required").Where(p => !Regex.IsMatch(text, p))
                .Concat(Of(lane, "forbidden").Where(p => Regex.IsMatch(text, p))).ToList();
        }

        /// <param name="cases">By pattern: the line after its first bracket, and the mark it stands before.</param>
        internal static void EveryForbiddenIsRead(string lane, string played, string[][] cases)
        {
            string[] forbidden = Of(lane, "forbidden");
            Assert.Equal(forbidden.Length, cases.Length);
            for (int i = 0; i < cases.Length; i++)
            {
                string mark = "MISSIONMARK label=" + cases[i][1] + " ut=";
                Assert.Contains(mark, played);
                Assert.DoesNotMatch(forbidden[i], played);
                Assert.Matches(forbidden[i], Regex.Replace(played, "(.*" + mark + ")", ("[" + cases[i][0] + "\n").Replace("$", "$$") + "$1"));
            }
        }

        internal static void IsInTheSource(string file, string line)
        {
            string path = Directory.GetFiles(Race1LaneLogTests.Repo("Source", "Parsek"), file, SearchOption.AllDirectories).Single();
            Assert.Contains("\"" + line, SourceTextCache.ReadAllText(path));
        }
    }
}
