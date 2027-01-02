using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;
using System.Threading;
using Parsek.TestCommands;
using Parsek.Tests.Generators;
using Parsek.Tests.LoopRules;
using Xunit;

namespace Parsek.Tests.Race
{
    /// <summary>
    /// A lane that joins a race whose shared folder the harness stages (multiplayer T-24, T-26), played on
    /// the disk before it flies: the join, the host's exchange (<see cref="ParsekRaceBoot"/>,
    /// <see cref="RaceSyncDriver"/>, the transport and the import) and the lines of the seam are the game's
    /// own code on a copy of the committed folder. Only stock and the picture are left out.
    /// </summary>
    public abstract class RaceLaneStage : IDisposable
    {
        private const string Seam = "TestCommands";
        // Short, as in RaceLaneRig.
        private readonly string root = Path.Combine(Path.GetTempPath(), "prs-" + Guid.NewGuid().ToString("N").Substring(0, 12));
        private readonly ParsekRaceBoot boot = new ParsekRaceBoot { BodyForTesting = FlightFactsBodies.Of };
        private readonly List<string> log = new List<string>();
        private RaceLink link;
        private string save;
        private RaceSession session;
        private bool inFlight;
        private string career;
        // What was flown in the save, and the rows of its ledger that a load brings back.
        private List<Recording> flown = new List<Recording>();
        private List<GameAction> rows = new List<GameAction>();
        private readonly Dictionary<string, Action> otherSaves = new Dictionary<string, Action>();

        /// <summary>The lane's id; a class that plays several names each before its patterns are read.</summary>
        protected string Spec;

        /// <param name="folder">A folder of <c>harness/fixtures/race/</c>.</param>
        /// <param name="spec">The lane's id.</param>
        protected RaceLaneStage(string folder, string spec)
        {
            Spec = spec;
            Reset();
            ParsekLog.TestSinkForTesting = log.Add;
            ParsekLog.VerboseOverrideForTesting = true;
            ParsekLog.ClockOverrideForTesting = () => warped + DateTime.UtcNow.TimeOfDay.TotalSeconds;
            ParsekLog.ScreenMessageSinkForTesting = (text, seconds) => { };
            ParsekGameModeGate.ModeOverrideForTesting = Game.Modes.CAREER;
            RaceSites.WorldForTesting = new FakeRaceSitesWorld();
            RaceMainThreadTransport.NowMsForTesting = StallFree();
            LayFolder(folder);
        }

        // The time that passed, but a stall of a loaded machine counts for a moment: it is no slow shared folder.
        private static Func<double> StallFree()
        {
            var clock = System.Diagnostics.Stopwatch.StartNew();
            double last = 0, now = 0;
            return () =>
            {
                double real = clock.Elapsed.TotalMilliseconds;
                now += Math.Min(real - last, 20);
                last = real;
                return now;
            };
        }

        /// <summary>
        /// The shared folder is a copy of this one from now on, as staging and <c>raceFolder op=replace</c>
        /// make it.
        /// </summary>
        protected void LayFolder(string folder)
        {
            if (Directory.Exists(SharedPath))
                Directory.Delete(SharedPath, true);
            string from = Race1LaneLogTests.Repo("harness", "fixtures", "race", folder);
            foreach (string file in Directory.GetFiles(from, "*", SearchOption.AllDirectories))
            {
                string to = Path.Combine(SharedPath, file.Substring(from.Length + 1));
                Directory.CreateDirectory(Path.GetDirectoryName(to));
                File.Copy(file, to);
            }
        }

        /// <summary>The newest standing of the folder's first player, said otherwise: what a defect of the export would share.</summary>
        internal void Resay(Action<Standing> how)
        {
            string file = Directory.GetFiles(Path.Combine(SharedPath, "players", "p_" + new string('1', 32), "standings")).OrderBy(f => f, StringComparer.Ordinal).Last();
            Assert.True(StandingCodec.TryRead(File.ReadAllBytes(file), out Standing standing, out string reason), reason);
            how(standing);
            File.WriteAllBytes(file, StandingCodec.Write(standing, standing.RaceFormat));
        }

        public void Dispose()
        {
            session?.Sync.Stop();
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
            RaceClock.AheadForTesting = TimeSpan.Zero;
            RaceMainThreadTransport.HeldOffline = false;
            ParsekRaceStageEnd.CanAskForTesting = null;
            ParsekRaceStageEnd.DialogForTesting = null;
            RaceMainThreadTransport.NowMsForTesting = null;
            ParsekGameModeGate.ResetForTesting();
            RecordingPaths.SaveRootOverrideForTesting = null;
            RecordingStore.ResetForTesting();
            Ledger.ResetForTesting();
            ParsekScenario.ResetInstanceForTesting();
            EffectiveState.ResetCachesForTesting();
            ParsekLog.ResetTestOverrides();
        }

        // ------------------------------------------------------------------ the save

        protected string SharedPath => Path.Combine(root, "shared");
        private string SaveDirectory => Path.Combine(root, "saves", save);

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

        /// <summary><c>RaceSetup action=join</c>.</summary>
        /// <param name="startOver">The player to start over as, who keeps their name.</param>
        protected void Join(string name, string saveName, string startOver = null)
        {
            RaceJoinView view;
            RaceJoinPlan plan;
            string reason;
            RaceInstall install = RaceCreatePlanTests.Install();
            install.UtcNow = DateTime.UtcNow;
            Assert.True(RaceJoinView.TryRead(RaceSharedFolder.Open(SharedPath), out view, out reason), reason);
            Assert.True(RaceJoinPlan.TryBuild(new RaceJoinRequest { DisplayName = name, StartOverPlayerId = startOver, SharedFolderPath = SharedPath, SaveName = saveName },
                view, install, n => false, out plan, out reason), reason);
            LeaveSave();
            boot.DecideAtRequest(GameScenes.MAINMENU, default(ParsekRaceBoot.GameFacts));
            link = plan.Link;
            save = saveName;
            career = null;
            flown = new List<Recording>();
            rows = new List<GameAction>();
            var made = new DiskSave { Directory = SaveDirectory, BeforeStart = Load };
            Assert.True(ParsekRaceSetup.Run(plan, made, RaceSharedFolder.Open(SharedPath), out reason), reason);
            Scene(false, true);
            ParsekLog.Info(Seam, TestCommandNewGame.FormatCompleteLine(TestCommandRaceSetup.BuildCompletePayload(plan,
                TestCommandNewGame.BuildCompletePayload(NewGameMode.Career, NewGamePreset.Normal, saveName, "SPACECENTER", 1, 25000, 0, 0)), 11.0));
        }

        private bool readsFlights;

        /// <summary>The flights of a save come with their samples, so that their numbers are those of the game. Without it none of them can be read.</summary>
        protected void CountsFlights()
        {
            readsFlights = true;
        }

        /// <summary>The next save is staged for a second game on the same folder.</summary>
        protected void LeaveSave()
        {
            if (save == null)
                return;
            LeaveScene();
            session = null;
            string wasSave = save, wasCareer = career;
            RaceLink wasLink = link;
            List<Recording> wasFlown = flown;
            List<GameAction> wasRows = rows;
            otherSaves[save] = () =>
            {
                save = wasSave;
                career = wasCareer;
                link = wasLink;
                flown = wasFlown;
                rows = wasRows;
            };
        }

        /// <summary><c>LoadGame playerLoad=true</c> of the other save of the lane.</summary>
        /// <param name="flight">Into the flight that save was left in, else the Space Center.</param>
        protected void LoadOther(string name, bool flight = false)
        {
            LeaveSave();
            boot.DecideAtRequest(GameScenes.MAINMENU, default(ParsekRaceBoot.GameFacts));
            otherSaves[name]();
            Scene(flight, true);
        }

        /// <summary>The end date that staging writes into the shared `race.cfg` and into the save's own, before the <see cref="Overlay"/>.</summary>
        protected void EndsIn(double seconds)
        {
            end = RaceTimestamp.Format(DateTime.UtcNow.AddSeconds(seconds));
        }

        protected void EndsAt(string stamp)
        {
            end = stamp;
        }

        private string end;

        private void WriteEnd(string folder)
        {
            string file = Path.Combine(folder, RaceManifestCodec.RaceFileName);
            string text = File.ReadAllText(file);
            Assert.DoesNotContain("endRealTime", text);
            File.WriteAllText(file, Regex.Replace(text, "(alternateSites = \\S+)", "$1\nendRealTime = " + end));
        }

        /// <summary>
        /// As staging lays it: a race of <c>fixtures/race-overlay/</c> over a campaign fixture, loaded into the
        /// Space Center with the flights and the ledger that fixture has.
        /// </summary>
        /// <param name="overlay">Name and seat, <c>cs-career/slot0</c>.</param>
        /// <param name="fixture">A save of <c>harness/fixtures/saves/</c>.</param>
        protected void Overlay(string overlay, string fixture)
        {
            save = fixture;
            flown = new List<Recording>();
            rows = new List<GameAction>();
            career = Path.Combine(FixtureCorpus.HarnessSavesRoot(), fixture);
            string from = Race1LaneLogTests.Repo(("harness/fixtures/race-overlay/" + overlay).Split('/'));
            Copy(Path.Combine(career, "Parsek", "Recordings"), Path.Combine(SaveDirectory, "Parsek", "Recordings"));
            Copy(Path.Combine(from, "Race"), Path.Combine(SaveDirectory, "Parsek", "Race"));
            string local = Path.Combine(SaveDirectory, "Parsek", "Race", RaceManifestCodec.LocalFileName);
            File.WriteAllText(local, File.ReadAllText(local).Replace("${raceShared}", SharedPath));
            if (end != null)
            {
                WriteEnd(SharedPath);
                WriteEnd(Path.GetDirectoryName(local));
            }
            string reason;
            ConfigNode node = ConfigNode.Parse(File.ReadAllText(Path.Combine(from, "race-scenario.cfg"))).GetNode("SCENARIO");
            Assert.True(RaceLinkCodec.TryRead(node, out link, out reason), reason);
            boot.DecideAtRequest(GameScenes.MAINMENU, default(ParsekRaceBoot.GameFacts));
            Scene(false, true);
        }

        // A save that never flew has no flights and no ledger.
        private static void Copy(string from, string to)
        {
            Directory.CreateDirectory(to);
            if (!Directory.Exists(from))
                return;
            foreach (string file in Directory.GetFiles(from, "*", SearchOption.AllDirectories))
            {
                string copy = Path.Combine(to, file.Substring(from.Length + 1));
                Directory.CreateDirectory(Path.GetDirectoryName(copy));
                File.Copy(file, copy);
            }
        }

        private void LoadCareer()
        {
            foreach (ConfigNode node in FixtureCorpus.ScenarioNode(career)?.GetNodes("RECORDING_TREE") ?? new ConfigNode[0])
            {
                RecordingTree tree = RecordingTree.Load(node);
                RecordingStore.AddCommittedTreeInternal(tree);
                foreach (Recording rec in tree.Recordings.Values)
                {
                    if (readsFlights)
                        FlightFactsCorpus.LoadFiles(Path.Combine(SaveDirectory, "Parsek", "Recordings"), rec);
                    Commit(rec);
                }
            }
            string ledger = Path.Combine(career, "Parsek", "GameState", "ledger.pgld");
            if (File.Exists(ledger))
                Assert.True(Ledger.LoadFromNode(FixtureCorpus.LoadTextNode(ledger)));
            foreach (Recording rec in flown)
                CommitFlown(rec);
            foreach (GameAction row in rows)
                Ledger.AddAction(row);
        }

        /// <summary>Stock pays the last hop for a milestone, as its commit books it.</summary>
        protected void Reaches(string milestone, double ut)
        {
            Book(new GameAction { Type = GameActionType.MilestoneAchievement, MilestoneId = milestone, UT = ut, RecordingId = flown[flown.Count - 1].RecordingId });
        }

        /// <summary><c>KscAction action=cheat-currency pool=funds</c>: the row the debug menu leaves.</summary>
        protected void CheatFunds(double ut)
        {
            Book(new GameAction { Type = GameActionType.FundsEarning, UT = ut, FundsAwarded = 60000, IncomeReason = LiveOnlyIncome.CheatReason });
        }

        private void Book(GameAction row)
        {
            rows.Add(row);
            Ledger.AddAction(row);
        }

        /// <summary>With the hashes a load gives a recording that has none yet.</summary>
        private void Commit(Recording rec)
        {
            string file = Path.Combine(SaveDirectory, "Parsek", "Recordings", rec.RecordingId);
            rec.PrecHash = SidecarContentHash.ComputeFile(file + ".prec");
            if (rec.VesselSnapshotHash == null && File.Exists(file + "_ghost.craft"))
                rec.GhostSnapshotHash = SidecarContentHash.ComputeFile(file + "_ghost.craft");
            // The last flight of a ship is drawn as the ship itself, which is saved once.
            else if (rec.VesselSnapshotHash == null && File.Exists(file + "_vessel.craft"))
                rec.VesselSnapshotHash = SidecarContentHash.ComputeFile(file + "_vessel.craft");
            RecordingStore.AddCommittedInternal(rec);
        }

        private void CommitFlown(Recording rec)
        {
            RecordingTree tree = RecordingStore.CommittedTrees.Find(t => t.Id == rec.TreeId);
            if (tree == null)
            {
                tree = new RecordingTree { Id = rec.TreeId, TreeName = rec.VesselName, RootRecordingId = rec.RecordingId };
                RecordingStore.AddCommittedTreeInternal(tree);
            }
            tree.AddOrReplaceRecording(rec);
            Commit(rec);
        }

        /// <summary><c>CommitTree</c>: a short hop is flown and committed.</summary>
        /// <param name="letGoOnThePad">It ends as a probe that was let go there: with an orbit of no size.</param>
        /// <param name="sameMission">In the mission of the hop before it, as the flight a Re-Fly is merged with.</param>
        /// <param name="teleported"><c>CheatTeleport</c> took it into an orbit near its end.</param>
        protected void CommitHop(double startUT, bool letGoOnThePad = false, bool sameMission = false, int seconds = 5, bool teleported = false)
        {
            string id = "rec_" + flown.Count.ToString("x32");
            var rec = new Recording
            {
                RecordingId = id, TreeId = sameMission ? flown[flown.Count - 1].TreeId : "tree_" + flown.Count.ToString("x32"), VesselName = "Jumping Flea", ExplicitStartUT = startUT,
                ExplicitEndUT = startUT + seconds, MergeState = MergeState.Immutable,
            };
            if (teleported)
                rec.ToolUses = new List<ToolUse> { new ToolUse { Kind = ToolKind.CheatTeleport, FirstUT = rec.ExplicitEndUT - 2 } };
            if (letGoOnThePad)
            {
                rec.TerminalStateValue = TerminalState.SubOrbital;
                rec.TerminalOrbitBody = "Kerbin";
                rec.TerminalOrbitEccentricity = 1;
                rec.TerminalOrbitInclination = 90.0973405621808;
                rec.TerminalOrbitEpoch = rec.ExplicitEndUT;
            }
            for (int i = 0; i <= seconds; i++)
                rec.Points.Add(new TrajectoryPoint { ut = startUT + i, altitude = 70, bodyName = "Kerbin" });
            CommitFlight(rec);
        }

        /// <summary>The same with a flight that was made with its samples; its mission is new or one of this save.</summary>
        internal void CommitFlight(Recording rec)
        {
            string file = Path.Combine(SaveDirectory, "Parsek", "Recordings", rec.RecordingId);
            TrajectorySidecarV2.Write(file + ".prec", rec, 1);
            SnapshotSidecarCodec.Write(file + "_ghost.craft", VesselSnapshotBuilder.FleaRocket(rec.VesselName, "Jebediah Kerman", 7).Build());
            flown.Add(rec);
            CommitFlown(rec);
        }

        /// <summary><c>NewGame</c> of a single-player save, through the main menu; the next <see cref="Scene"/> is the race save's.</summary>
        protected void OtherSave(string name)
        {
            LeaveScene();
            session = null;
            boot.DecideAtRequest(GameScenes.MAINMENU, default(ParsekRaceBoot.GameFacts));
            boot.DecideAtRequest(GameScenes.SPACECENTER, new ParsekRaceBoot.GameFacts { HasGame = true, ActiveGameMode = true, SaveFolder = name });
        }

        private void Load()
        {
            RecordingPaths.SaveRootOverrideForTesting = SaveDirectory;
            RecordingStore.ResetForTesting();
            Ledger.ResetForTesting();
            EffectiveState.ResetCachesForTesting();
            if (career != null)
                LoadCareer();
            var mark = new ConfigNode("SCENARIO");
            RaceLinkCodec.Write(mark, link);
            var facts = new ParsekRaceBoot.GameFacts { HasGame = true, RaceNode = mark, ActiveGameMode = true, SaveFolder = save };
            Assert.Null(ParsekRaceBoot.RefuseStart(facts, "SPACECENTER"));
            boot.DecideAtRequest(GameScenes.SPACECENTER, facts);
            ParsekRaceBoot.ApplyAfterLoad(ParsekRaceBoot.DecideFor(facts), "SPACECENTER");
        }

        private void LeaveScene()
        {
            session.Sync.Stop();
            session.Runtime.SceneExit();
        }

        /// <summary>A scene of the save begins; the one before it ends.</summary>
        /// <param name="flight">Else the Space Center.</param>
        protected void Scene(bool flight, bool loadedSave = false)
        {
            if (session != null)
                LeaveScene();
            if (loadedSave)
                Load();
            inFlight = flight;
            onMap.Clear();
            orbitOnMap.Clear();
            ghostAltitudes.Clear();
            session = RaceSession.Open(link, RaceFolder.ForSave(SaveDirectory));
            boot.StartSync(session, save, flight, loadedSave);
            if (!flight)
                return;
            session.Runtime.SceneReady(GameScenes.FLIGHT, Body);
            RivalStore store = session.Runtime.Rivals;
            places = new RivalPlaces(store, Body);
            ParsekLog.Info(RivalFlight.LogTag, "lane built flights=" + store.Flights.Count + " sharedSpawnBudget=True"
                + (store.LoopShips.Count > 0 ? " loopShips=" + store.LoopShips.Count : ""));
        }

        // ------------------------------------------------------------------ the lane's steps

        protected void Mark(string label)
        {
            ParsekLog.Info(Seam, TestCommandMissionMark.FormatMarkMessage(label, 12.5));
        }

        /// <summary><c>RaceCommand action=offline</c> and <c>action=online</c>.</summary>
        protected void Hold(bool offline)
        {
            string action = offline ? TestCommandRaceCommand.ActionOffline : TestCommandRaceCommand.ActionOnline;
            ParsekLog.Info(Seam, TestCommandRaceCommand.FormatLine(
                TestCommandRaceCommand.BuildHoldPayload(action, RaceMainThreadTransport.HeldOffline != offline)));
            RaceMainThreadTransport.HeldOffline = offline;
        }

        /// <summary>The scene's exchange as far as it comes in a second, whether or not it gets anywhere.</summary>
        protected void Step()
        {
            DateTime until = DateTime.UtcNow.AddSeconds(1);
            while (DateTime.UtcNow < until)
            {
                session.Sync.Step();
                Thread.Sleep(5);
            }
        }

        /// <summary><c>RaceCommand action=sync</c>, as its applier polls it.</summary>
        protected void Sync()
        {
            Assert.Null(TestCommandRaceCommand.DecideSyncStart(true, session.HasFolder, inFlight, null));
            // The stamp counts whole seconds, and between two exchanges of the game there is more than one.
            var clock = new RaceClock();
            if (session.Runtime.ReadLastSync() == RaceTimestamp.Format(clock.UtcNow))
                RaceClock.AheadForTesting += TimeSpan.FromMilliseconds(1000 - clock.UtcNow.Millisecond);
            DateTime began = DateTime.UtcNow;
            string lastSync;
            do
            {
                Thread.Sleep(5);
                lastSync = session.Runtime.ReadLastSync();
                Assert.True((DateTime.UtcNow - began).TotalSeconds < 20, "the exchange does not end:\n" + string.Join("\n", log));
            }
            while (!TestCommandRaceCommand.IsSyncDone(session.Local.LastSyncRealTime, lastSync,
                (DateTime.UtcNow - began).TotalSeconds + TestCommandRaceCommand.SyncMinSeconds, RaceLaneRig.StepToTheLastShare(session.Sync)));
            ParsekRaceStageEnd.Tick(session);
            ParsekLog.Info(Seam, TestCommandRaceCommand.FormatLine(TestCommandRaceCommand.BuildSyncPayload(lastSync,
                session.Runtime.ReadOwnStanding(), session.Runtime.ReadRivals())));
        }

        // ------------------------------------------------------------------ the dialog at the end of a stage

        /// <summary>The dialog without a window to see.</summary>
        private sealed class LaneDialog : RaceSetupDialog
        {
            internal bool Left;

            internal LaneDialog(RaceSession session, IRaceFolder own) : base(session, own, RaceSharedFolder.Open, () => new RaceSetupArt())
            {
            }

            protected override PopupDialog OpenWindow()
            {
                return (PopupDialog)System.Runtime.Serialization.FormatterServices.GetUninitializedObject(typeof(PopupDialog));
            }

            protected override void Dismiss(PopupDialog window)
            {
            }

            protected override bool TrySaveGame()
            {
                return true;
            }

            protected override void GoToMainMenu()
            {
                Left = true;
            }
        }

        private LaneDialog dialog;
        private bool isWelcomed;

        /// <summary>KSP's welcome window of a new career is open, until its button is pressed.</summary>
        protected void IsWelcomed()
        {
            isWelcomed = true;
        }

        /// <summary>From now on the dialog comes up where the game would open it: at the Space Center.</summary>
        protected void AsksWhatNext()
        {
            ParsekRaceStageEnd.CanAskForTesting = () => !inFlight && !isWelcomed && (dialog == null || dialog.Page == RaceSetupPage.Closed);
            ParsekRaceStageEnd.DialogForTesting = on => dialog = new LaneDialog(on, RaceFolder.ForSave(SaveDirectory));
        }

        /// <summary><c>RaceCommand action=press</c>: the button is there, and it is pressed.</summary>
        protected void PressButton(string text)
        {
            if (text == TestCommandRaceCommand.WelcomeButton)
            {
                Assert.True(isWelcomed);
                ParsekLog.Info(Seam, TestCommandRaceCommand.FormatLine(TestCommandRaceCommand.BuildPressPayload(TestCommandRaceCommand.WelcomeDialog, text)));
                isWelcomed = false;
                ParsekRaceStageEnd.Tick(session);
                return;
            }
            Assert.True(dialog != null && dialog.Page == (text == "Choose" ? RaceSetupPage.NewStage : RaceSetupPage.StageEnd), "no dialog with " + text);
            ParsekLog.Info(Seam, TestCommandRaceCommand.FormatLine(TestCommandRaceCommand.BuildPressPayload(RaceSetupDialog.NamePrefix + dialog.Page, text)));
            if (text == "Choose")
                dialog.StartStage(RaceSetupText.EndToOffer(DateTime.Now));
            else if (text == SpaceRaceText.PlayStage)
                dialog.PlayAnotherStage();
            else if (text == SpaceRaceText.PlayOn)
                dialog.PlayOn();
            else
                dialog.Press(RaceSetupAct.Stop);
            for (int i = 0; text == SpaceRaceText.StopHere && i < 10 && !dialog.Left; i++)
            {
                Step();
                dialog.WatchStages();
            }
            Assert.Equal(text == SpaceRaceText.StopHere, dialog.Left);
        }

        /// <summary><c>RaceCommand action=clock</c>.</summary>
        protected void Clock(int ahead)
        {
            Clock(ahead.ToString(CultureInfo.InvariantCulture));
        }

        protected void Clock(string ahead)
        {
            Assert.True(TestCommandRaceCommand.TryParseAhead(ahead, DateTime.UtcNow, out RaceClock.AheadForTesting));
            ParsekLog.Info(Seam, TestCommandRaceCommand.FormatLine(TestCommandRaceCommand.BuildClockPayload(RaceClock.AheadForTesting, new RaceClock().UtcNow)));
        }

        /// <summary>The save is loaded again from the main menu.</summary>
        protected void LoadAgain()
        {
            LeaveScene();
            session = null;
            boot.DecideAtRequest(GameScenes.MAINMENU, default(ParsekRaceBoot.GameFacts));
            Scene(false, true);
        }

        /// <summary><c>RaceCommand action=sync now=true</c>: one more look at the folder than the scene's own.</summary>
        protected void SyncNow()
        {
            session.Sync.RequestSyncNow();
            bool works;
            DateTime began = DateTime.UtcNow;
            do
            {
                Thread.Sleep(5);
                works = session.Sync.Step() || session.Sync.HasNumbersToShare;
                Assert.True((DateTime.UtcNow - began).TotalSeconds < 20, "the exchange does not end:\n" + string.Join("\n", log));
            }
            while (!TestCommandRaceCommand.IsRequestedSyncDone(session.Sync.IsSyncRequested, (DateTime.UtcNow - began).TotalSeconds + 0.5, works));
            ParsekRaceStageEnd.Tick(session);
            ParsekLog.Info(Seam, TestCommandRaceCommand.FormatLine(TestCommandRaceCommand.BuildSyncPayload(session.Runtime.ReadLastSync(),
                session.Runtime.ReadOwnStanding(), session.Runtime.ReadRivals())));
        }

        /// <summary><c>UiAction op=setup setupFrom=settingsSync</c>: the button of the Settings window.</summary>
        protected void PressSyncNow()
        {
            Assert.Null(SettingsRaceSection.WhyGreyed(session, SettingsRaceButton.SyncNow));
            SettingsRaceSection.Press(session, SettingsRaceButton.SyncNow);
        }

        /// <summary><c>ListHandles kind=rivals</c>; in a flight at that date, with every flight opened that a warp there opens.</summary>
        protected void ListRivals(double ut = 0)
        {
            var reading = new RivalsReading { RaceRuns = true, LaneExists = inFlight, Rivals = new List<RivalRow>(), Ghosts = new List<RivalGhostRow>() };
            foreach (RivalStandingVerdict verdict in session.Runtime.ReadRivals())
                reading.Rivals.Add(new RivalRow
                {
                    PlayerId = verdict.PlayerId,
                    SiteSlot = verdict.Shared?.Look.SiteSlot ?? verdict.Manifest?.SiteSlot ?? -1,
                    Look = verdict.Shared?.Look.Look ?? verdict.Manifest?.Look ?? -1,
                    AppliedSeq = verdict.AppliedSeq,
                    Recordings = verdict.Shared?.Recordings.Count ?? 0,
                    FilesDone = verdict.FilesDone,
                    FilesTotal = verdict.FilesTotal,
                });
            if (inFlight)
                foreach (RivalFlight flight in DrawnAt(ut))
                    if (TryPlace(flight, ut, out string body, out double altitude) && !Far.Contains(flight.Header.RecordingId))
                    {
                        // A far ghost on a recorded orbit is placed under warp; any other keeps the place it was first put at.
                        if (flight.OrbitSegments.Count > 0 || FromShip.ContainsKey(flight.Header.RecordingId) || !ghostAltitudes.ContainsKey(flight.RecordingId))
                            ghostAltitudes[flight.RecordingId] = altitude;
                        if (reading.Ghosts.Count == MostGhosts)
                            continue;
                        reading.Ghosts.Add(new RivalGhostRow
                        {
                            PlayerId = flight.Header.PlayerId, BodyName = body,
                            RecordingId = flight.Header.RecordingId + (flight.CopyOf != null ? RivalFlight.CopySuffix : ""),
                            Altitude = ghostAltitudes[flight.RecordingId],
                            IconBodyName = body, IconAltitude = altitude,
                            Verdict = RivalLaneFrame.Token(RivalLaneVerdict.Play),
                            HasMesh = FromShip.ContainsKey(flight.Header.RecordingId),
                            FromShip = FromShip.TryGetValue(flight.Header.RecordingId, out double metres) ? metres : (double?)null,
                        });
                    }
            List<KeyValuePair<string, string>> payload = TestCommandRivalsReadback.BuildPayload(reading);
            ParsekLog.Info(Seam, string.Format("listhandles kind=rivals count={0} truncated={1}{2}",
                TestCommandListHandles.CountFromPayload(payload, ListHandlesKind.Rivals), TestCommandListHandles.TruncatedFromPayload(payload),
                TestCommandListHandles.ChainsLogTail(payload, ListHandlesKind.Rivals)));
            foreach (string line in TestCommandRivalsReadback.LogLines(payload, ListHandlesKind.Rivals))
                ParsekLog.Info(Seam, line);
        }

        protected void ListBoard()
        {
            List<KeyValuePair<string, string>> payload = TestCommandBoardReadback.BuildPayload(session.Runtime.Board, session.Manifest);
            ParsekLog.Info(Seam, string.Format("listhandles kind=board count={0} truncated={1}{2}",
                TestCommandListHandles.CountFromPayload(payload, ListHandlesKind.Board), TestCommandListHandles.TruncatedFromPayload(payload),
                TestCommandBoardReadback.SummaryTail(payload)));
            foreach (string line in TestCommandBoardReadback.LogLines(payload, ListHandlesKind.Board))
                ParsekLog.Info(Seam, line);
        }

        /// <summary><c>RaceCommand action=status</c>.</summary>
        /// <param name="ut">The clock of the game.</param>
        protected void Status(double ut = 0)
        {
            ParsekLog.Info(Seam, TestCommandRaceCommand.FormatLine(TestCommandRaceCommand.BuildStatusPayload(RaceGate.HasRaceMark,
                RaceGate.IsRaceActive, RaceGate.CurrentReason, RaceGate.CurrentLink, session, session.Runtime.ReadStatus(false),
                ParsekRaceBoot.OwnDisclosure(ut))));
        }

        /// <summary>
        /// <c>UiAction op=state window=spacerace key=racePlayers</c> over the window as it opens: on the Ranking,
        /// after the race's end on the final score, each name with its place. Names are never cut.
        /// </summary>
        protected void ReadPlayers(string want)
        {
            SpaceRaceView view = session.Runtime.View();
            List<RaceColumn> columns = RaceColumn.Of(view);
            string after = SpaceRaceWindowUI.PlayersLine(view, player => SpaceRaceText.ColumnName(player, columns.Find(c => view.Players[c.Player] == player).Rank));
            ParsekLog.Info(Seam, "uiaction state window=" + TestCommandUiAction.SpaceRaceWindow + " key=" + TestCommandUiWindowState.RacePlayersKey
                + " want=" + want + " after=" + after + " changed=false frames=2");
        }

        /// <summary>The Tracking Station at that date: every rival's flight under way has its map vessel.</summary>
        protected void Station(double ut)
        {
            session.Sync.Stop();
            session.Runtime.SceneExit();
            onMap.Clear();
            orbitOnMap.Clear();
            ghostAltitudes.Clear();
            session.Runtime.SceneReady(GameScenes.TRACKSTATION, Body);
            RivalStore store = session.Runtime.Rivals;
            places = new RivalPlaces(store, Body);
            ParsekLog.Info(RivalFlight.LogTag, "station lane built flights=" + store.Flights.Count
                + (store.LoopShips.Count > 0 ? " loopShips=" + store.LoopShips.Count : ""));
            StationAt(ut);
        }

        /// <summary>The same visit of the Tracking Station at a later date.</summary>
        protected void StationAt(double ut)
        {
            foreach (RivalFlight flight in DrawnAt(ut))
                TryPlace(flight, ut, out _, out _);
        }

        /// <summary>The flights that a ship under way goes on in at that date (<see cref="RivalSeams"/>), each with how: its ghost is
        /// handed on, or drawn on until the next ones are there.</summary>
        protected string GoesOnIn(double ut)
        {
            IReadOnlyList<RivalFlight> flights = DrawnAt(ut);
            var seams = new RivalSeams(flights, places.ShipOf, RecordingSidecarStore.ConfigNodesEquivalent);
            var flags = new TrajectoryPlaybackFlags[flights.Count];
            seams.Stamp(ut, flags, slot => flights[slot].HasPayload && flights[slot].StartUT < ut - 0.02 && flights[slot].EndUT >= ut - 0.02);
            string Name(int slot) => flights[slot].Header.RecordingId.Substring(0, 4) + (places.IsLoop(slot) ? "/again" : "");
            return string.Join(" ", Enumerable.Range(0, flights.Count).Where(i => flags[i].isChainSeamSuccessor)
                .Select(i => "piece=" + Name(i) + "," + GhostSeamHandover.Token(seams.PairOf(i).refusal) + "," + (seams.PairOf(i).predecessorIndex < i ? "after" : "BEFORE"))
                .Concat(Enumerable.Range(0, flights.Count).Where(i => flags[i].seamSuccessors != null)
                    .Select(i => "ship=" + Name(i) + ">" + string.Join(",", flags[i].seamSuccessors.Select(Name)))));
        }

        private RivalPlaces places;
        // The real seconds that a lane's warps take, by which the log leaves lines out.
        private double warped;

        /// <summary>What the scene has in its places once a clock has stood at that date for some frames.</summary>
        private IReadOnlyList<RivalFlight> DrawnAt(double ut)
        {
            warped += 5.0;
            for (int frame = 0; frame < 2 * session.Runtime.Rivals.LoopShips.Count; frame++)
            {
                places.Tick(ut, RivalLaneFrame.OpenLeadGameSeconds, (slot, before) => ghostAltitudes.Remove(before.RecordingId));
                foreach (RivalLoopShip ship in session.Runtime.Rivals.LoopShips)
                    if (!ship.AsFlown.HasPayload && ship.At(ut).Exists && ship.At(ut).StartUT <= ut)
                        Open(ship.AsFlown);
            }
            return places.Flights;
        }

        // The ground stands where stock's does: a station seen from beside it is on an orbit, the ship on samples over the ground.
        private static UnrecordedCoastBridge.BridgeBody? Body(string name)
        {
            UnrecordedCoastBridge.BridgeBody? body = RivalFlightFlattenTests.Body(name);
            if (!body.HasValue)
                return null;
            UnrecordedCoastBridge.BridgeBody turned = body.Value;
            turned.Rotation.InitialRotationDeg = LoopWorld.StockInitialRotationDeg(name);
            turned.Rotation.GravParameter = GravParameterInGame(name);
            return turned;
        }

        // Duna's in the table is rounded: over a year that puts a station 60 m away from where the game has it. Stock works it out of
        // GeeASL, 0.3 as a float (CelestialBody.Awake: GeeASL * 9.81 * Radius * Radius).
        private static double GravParameterInGame(string name)
            => name == "Duna" ? 301363211975.09772 : RecordingOptimizer.StockBodyFacts(name).GravParameter;

        private void Open(RivalFlight flight)
        {
            Assert.True(RivalFlightLoader.TryLoadPayload(flight, session.Runtime.Rivals.PathsOf(flight), Body,
                name => true, out string reason), flight.RecordingId + ": " + reason);
        }

        /// <summary>How many flights the engine has a ghost of: one that finds no room (<see cref="RivalGhostRoom"/>) is on the map only.</summary>
        protected int MostGhosts = int.MaxValue;

        /// <summary>The rival ships that stand near enough to be drawn, by recording, with the metres to the player's ship.</summary>
        protected readonly Dictionary<string, double> FromShip = new Dictionary<string, double>();

        /// <summary>What a flight left that the player is never near (<see cref="RivalLaneVerdict.Far"/>): it is on the map and has no
        /// ghost to list.</summary>
        protected readonly HashSet<string> Far = new HashSet<string>();

        /// <summary>The player's ship is on this orbit, so <see cref="FromShip"/> is measured, for each ship within 100 km.</summary>
        protected OrbitSegment? OwnOrbit;

        /// <summary>The same for a ship that stands at this place of Kerbin.</summary>
        protected SurfacePosition? OwnGround;

        private static Vector3d OverTheGround(string bodyName, double latitude, double longitude, double altitude, double ut)
        {
            double lat = latitude * Math.PI / 180.0;
            double lon = (longitude + TrajectoryMath.BoundaryFrame.RotationAngleDegAt(Body(bodyName).Value.Rotation, ut)) * Math.PI / 180.0;
            return new Vector3d(Math.Cos(lat) * Math.Cos(lon), Math.Cos(lat) * Math.Sin(lon), Math.Sin(lat))
                * (altitude + RecordingOptimizer.StockBodyFacts(bodyName).Radius);
        }

        private bool TryOwnPlace(double ut, out string bodyName, out Vector3d at)
        {
            at = default(Vector3d);
            bodyName = OwnOrbit?.bodyName ?? OwnGround?.body;
            if (OwnOrbit.HasValue)
                Assert.True(BallisticExtrapolator.TryPropagate(OwnOrbit.Value, GravParameterInGame(bodyName), ut, out at, out _));
            else if (OwnGround.HasValue)
                at = OverTheGround(bodyName, OwnGround.Value.latitude, OwnGround.Value.longitude, OwnGround.Value.altitude, ut);
            return bodyName != null;
        }

        private readonly HashSet<string> onMap = new HashSet<string>();
        private readonly Dictionary<string, double> orbitOnMap = new Dictionary<string, double>();
        private readonly Dictionary<string, double> ghostAltitudes = new Dictionary<string, double>();

        /// <summary>Where the flight's own data puts it, over the stock bodies.</summary>
        private bool TryPlace(RivalFlight flight, double ut, out string body, out double altitude)
        {
            Vector3d at;
            body = null;
            altitude = double.NaN;
            if (ut < flight.StartUT || ut > flight.EndUT)
                return false;
            if (!flight.HasPayload)
                Open(flight);
            int sample = -1;
            RivalMapPlace place = RivalMapPresence.Decide(flight, ut, true, ref sample);
            if (place.PlaceKind == RivalMapKind.Sample)
            {
                altitude = place.Sample.altitude;
                at = OverTheGround(place.BodyName, place.Sample.latitude, place.Sample.longitude, altitude, ut);
            }
            else if (place.PlaceKind == RivalMapKind.Orbit)
            {
                RecordingOptimizer.BodyFacts facts = RecordingOptimizer.StockBodyFacts(place.BodyName);
                Assert.True(BallisticExtrapolator.TryPropagate(place.Segment, GravParameterInGame(place.BodyName), ut, out at, out Vector3d speed));
                altitude = at.magnitude - facts.Radius;
                // The icon is on the orbit; the ghost of a ship that begins beside a station is drawn as far off it.
                if (OrbitPointJoin.TryBuild(place.Segment, new OrbitJoinRequest { Rec = flight }, Body, out OrbitPointJoin join) && join.Eases)
                    at += OrbitPointJoin.ToFrame(join.OffsetAt(ut), at, speed);
            }
            else
                return false;
            body = place.BodyName;
            if (TryOwnPlace(ut, out string ownBody, out Vector3d own))
            {
                FromShip.Remove(flight.Header.RecordingId);
                if (body == ownBody && (at - own).magnitude < 100000.0)
                    FromShip[flight.Header.RecordingId] = (at - own).magnitude;
            }
            double orbitStart = place.PlaceKind == RivalMapKind.Orbit ? place.Segment.startUT : double.NaN;
            if (orbitOnMap.TryGetValue(flight.RecordingId, out double before) && place.PlaceKind == RivalMapKind.Orbit && orbitStart != before)
                ParsekLog.Verbose(RivalFlight.LogTag, string.Format(CultureInfo.InvariantCulture, "map orbit pid={0} body={1} sma={2:F0} ecc={3:F4} startUT={4:F1} lan={5:F2}",
                    1001, body, place.Segment.semiMajorAxis, place.Segment.eccentricity, orbitStart, place.Segment.longitudeOfAscendingNode));
            orbitOnMap[flight.RecordingId] = orbitStart;
            if (onMap.Add(flight.RecordingId))
                ParsekLog.Info(RivalFlight.LogTag, string.Format("map vessel built player={0} rec={1} pid={2} place={3} body={4} ut={5:F1}{6}",
                    flight.Header.PlayerId, flight.Header.RecordingId, 1000 + onMap.Count, place.PlaceKind, body, ut, RivalMapPresence.LoopNote(flight)));
            return true;
        }

        /// <summary>A line of stock, of the recorder or of a verb that the stage does not play, as the game writes it.</summary>
        protected void Typed(string tag, string text)
        {
            ParsekLog.Info(tag, text);
        }

        // ------------------------------------------------------------------ the lane's patterns

        protected string Written => string.Join("\n", log) + "\n";

        protected List<string> Reds(string text)
        {
            return Patterns("required").Where(p => !Regex.IsMatch(text, p))
                .Concat(Patterns("forbidden").Where(p => Regex.IsMatch(text, p))).ToList();
        }

        protected string[] Patterns(string key)
        {
            return SinglePlayerInertnessTests.Patterns(File.ReadAllText(Race1LaneLogTests.Repo("harness", "scenarios", Spec + ".toml")), key);
        }

        /// <summary>Each forbidden pattern reads its own line, put before the mark where it would stand.</summary>
        /// <param name="cases">By pattern: tag and text of the line, with the level where it is not Info, and the mark.</param>
        protected void AssertEveryForbiddenReads(string text, params string[][] cases)
        {
            string[] forbidden = Patterns("forbidden");
            Assert.Equal(forbidden.Length, cases.Length);
            for (int i = 0; i < cases.Length; i++)
            {
                string mark = "MISSIONMARK label=" + cases[i][2] + " ut=";
                Assert.Contains(mark, text);
                Assert.DoesNotMatch(forbidden[i], text);
                string line = "[Parsek][" + (cases[i].Length > 3 ? cases[i][3] : "INFO") + "][" + cases[i][0] + "] " + cases[i][1] + "\n";
                Assert.Matches(forbidden[i], BeforeEach(text, mark, line));
            }
        }

        /// <summary>The line above each one that has the mark. By hand: a pattern that begins with any text takes seconds over a log with long lines.</summary>
        private static string BeforeEach(string text, string mark, string line)
        {
            for (int at = text.IndexOf(mark, StringComparison.Ordinal); at >= 0; at = text.IndexOf(mark, at + line.Length + mark.Length, StringComparison.Ordinal))
                text = text.Insert(text.LastIndexOf('\n', at) + 1, line);
            return text;
        }

        /// <summary>The defect changes what was written, and the lane sees it.</summary>
        protected void AssertRed(string text, string defect, string from, string to)
        {
            string broken = Regex.Replace(text, from, to);
            Assert.True(text != broken, defect + ": '" + from + "' is not in what the lane writes");
            Assert.True(Reds(broken).Count > 0, defect + " would pass");
        }
    }
}
