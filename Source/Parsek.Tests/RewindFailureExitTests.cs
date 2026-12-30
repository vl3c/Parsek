using System;
using System.Collections;
using System.Collections.Generic;
using System.IO;
using System.Reflection;
using System.Runtime.Serialization;
using HarmonyLib;
using Xunit;

namespace Parsek.Tests
{
    /// <summary>
    /// What a rewind does when the save file is held by another program, and what a Re-Fly that
    /// fails after its load leaves behind (todo REWIND-FAILURE-LEFTOVERS).
    /// </summary>
    [Collection("Sequential")]
    public class RewindFailureExitTests : IDisposable
    {
        private const BindingFlags S = BindingFlags.Static | BindingFlags.NonPublic | BindingFlags.Public;
        private readonly Harmony harmony = new Harmony("parsek.tests.rewindfailure." + Guid.NewGuid().ToString("N"));
        private readonly List<string> logLines = new List<string>();
        private static readonly List<string> Messages = new List<string>();
        private static int saveAttempts;
        private static int recalculations;
        private static int sceneLoads;
        private static string staticSaveDir;
        private static Action whenLoading;
        private static Action whenWriting;
        private readonly HighLogic highLogicBefore = HighLogic.fetch;
        private static readonly GameScenes SceneBefore = HighLogic.LoadedScene;
        private static readonly List<string> IdTableSteps = new List<string>();
        private readonly string saveDir;
        private string PersistentPath => Path.Combine(saveDir, "persistent.sfs");

        public RewindFailureExitTests()
        {
            Reset();
            ParsekLog.TestSinkForTesting = l => logLines.Add(l);
            ParsekLog.ScreenMessageSinkForTesting = (msg, _) => Messages.Add(msg);
            saveDir = Path.Combine(Path.GetTempPath(), "parsek_rwfail_" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(Path.Combine(saveDir, "Parsek", "Saves"));
        }

        public void Dispose()
        {
            harmony.UnpatchAll(harmony.Id);
            HighLogic.fetch = highLogicBefore;
            Reset();
            try { Directory.Delete(saveDir, true); } catch (IOException) { }
        }

        private static void Reset()
        {
            ParsekLog.ResetTestOverrides();
            RecordingStore.SuppressLogging = true;
            RecordingStore.ResetForTesting();
            ParsekScenario.ResetInstanceForTesting();
            RecordingPaths.SaveRootOverrideForTesting = null;
            PlaybackScopeTracker.ResetForTesting();
            ClaimedVesselHoldGhost.ResetRewindSaveVesselsForTesting();
            RewindContext.ResetForTesting();
            RewindInvokeContext.Clear();
            RewindInvoker.RealtimeSecondsForTesting = null;
            RewindInvoker.FlightReadyProbeOverrideForTesting = null;
            RewindLauncher.RewindWritePersistentForTesting = null;
            SceneExitInterceptor.ResetTestOverrides();
            RewindInvoker.NoLiveShipForTesting = null;
            RewindInvoker.StartReturnWaitForTesting = null;
            RewindInvoker.TakeAutomationShipMissingFault();
            ReFlyReturnSave.ResetForTesting();
            SaveFileLoadIntent.ResetForTesting();
            HighLogic.LoadedScene = SceneBefore;
            SettledSceneNotices.Clear();
            ParsekScenario.ScheduleActiveTreeRestoreOnFlightReady = ParsekScenario.ActiveTreeRestoreMode.None;
            RevertInterceptor.ResetTestOverrides();
            RewindContext.TakePendingRestoredWorldInventory(RewindSpawnScope.RestoredWorldContextDiscardReFly, out _);
            staticSaveDir = null;
            whenLoading = null;
            whenWriting = null;
            IdTableSteps.Clear();
            Messages.Clear();
            saveAttempts = 0;
            recalculations = 0;
            sceneLoads = 0;
        }

        private void Prefix(MethodInfo target, string name)
        {
            Assert.NotNull(target);
            harmony.Patch(target, prefix: new HarmonyMethod(typeof(RewindFailureExitTests).GetMethod(name, S)));
        }

        // ---------- a Re-Fly that fails after its load

        public static bool NoteError(string message) { Messages.Add(message); return false; }
        public static bool NoteRecalculation() { recalculations++; return false; }

        private void WatchTheFailureExit()
        {
            Prefix(typeof(RewindInvoker).GetMethod("ShowUserError", S), nameof(NoteError));
            Prefix(typeof(RewindInvoker).GetMethod("RecalculateLedgerAfterInvokeLoad", S), nameof(NoteRecalculation));
        }

        // Runs the wait coroutine to its end at a fixed frame rate; returns the frames it waited.
        private static int RunWait(Action action, double secondsPerFrame)
        {
            int frames = 0;
            RewindInvoker.RealtimeSecondsForTesting = () => 100.0 + frames * secondsPerFrame;
            var it = (IEnumerator)typeof(RewindInvoker).GetMethod("WaitForFlightReadyAndInvoke", S)
                .Invoke(null, new object[] { action, null, default(RewindInvoker.ReFlySlotPidSets), 50.0 });
            while (it.MoveNext()) frames++;
            return frames;
        }

        [Theory]
        [InlineData(true)]
        [InlineData(false)]
        public void ReFlyThatFailsAfterItsLoad_TellsThePlayerAndRecalculates(bool timeout)
        {
            WatchTheFailureExit();
            RewindInvokeContext.Pending = true;
            RewindInvoker.FlightReadyProbeOverrideForTesting = () => !timeout;

            RunWait(() => throw new InvalidOperationException("injected"), 1.0 / 60);

            string message = Assert.Single(Messages);
            Assert.StartsWith("Rewind failed: ", message);
            Assert.Equal(1, recalculations);
            Assert.False(RewindInvokeContext.Pending);
        }

        [Fact]
        public void ReFlyThatFailsAfterItsLoad_KeepsTheMissionsOtherShips()
        {
            // The loaded save lacks the separation's other ships and no session is left to replay
            // them (todo REFLY-MERGE-LOSES-A-SHIP).
            WatchTheFailureExit();
            var lab = new Recording
            {
                RecordingId = "rec_failed_lab", VesselName = "Lab", TreeId = "tree_failed", VesselPersistentId = 10u,
            };
            lab.Points.Add(new TrajectoryPoint { ut = 10.0 });
            lab.Points.Add(new TrajectoryPoint { ut = 400.0 });
            RecordingStore.AddRecordingWithTreeForTesting(lab, "tree_failed");
            ParsekScenario.SessionEndWorldForTesting = () => new List<(uint pid, string guid)>();
            RewindInvokeContext.Pending = true;
            RewindInvokeContext.SelectedOriginChildRecordingId = "rec_failed_lab";
            RewindInvokeContext.RewindPoint = new RewindPoint { RewindPointId = "rp_failed", UT = 100.0 };
            RewindInvoker.FlightReadyProbeOverrideForTesting = () => true;
            try
            {
                RunWait(() => throw new InvalidOperationException("injected"), 1.0 / 60);
                Assert.True(PlaybackScopeTracker.IsInReplayScope("rec_failed_lab"));
            }
            finally
            {
                PlaybackScopeTracker.ResetForTesting();
                ParsekScenario.SessionEndWorldForTesting = null;
            }
        }

        [Fact]
        public void ReFlyWhoseFlightBecomesReady_ReportsNothing()
        {
            WatchTheFailureExit();
            RewindInvoker.FlightReadyProbeOverrideForTesting = () => true;
            bool ran = false;
            Assert.Equal(0, RunWait(() => ran = true, 1.0 / 60));
            Assert.True(ran);
            Assert.Empty(Messages);
            Assert.Equal(0, recalculations);
        }

        [Theory]
        [InlineData(1.0 / 120, 1200)] // a fast screen still waits 10 s
        [InlineData(1.0, 300)]        // slow loading frames still get 300 of them
        public void TheWaitForTheFlight_LastsTenSecondsAndThreeHundredFrames(double secondsPerFrame, int expected)
        {
            WatchTheFailureExit();
            RewindInvoker.FlightReadyProbeOverrideForTesting = () => false;
            Assert.InRange(RunWait(() => { }, secondsPerFrame), expected, expected + 1);
        }

        // ---------- a failed Re-Fly whose flight has no ship

        // Runs the wait to a failure (or a live session) in FLIGHT and returns the scenes it loaded.
        private void RunToTheEnd(string end, bool noShip, bool saveWorks = true)
        {
            WatchTheFailureExit();
            Prefix(typeof(HighLogic).GetMethod("LoadScene", new[] { typeof(GameScenes) }), nameof(NoteSceneLoad));
            var scenario = new ParsekScenario();
            ParsekScenario.SetInstanceForTesting(scenario);
            HighLogic.LoadedScene = GameScenes.FLIGHT;
            RewindInvoker.NoLiveShipForTesting = () => noShip;
            SceneExitInterceptor.SafeWritePersistentForTesting = _ =>
            {
                Assert.False(RewindInvokeContext.Pending);
                saveAttempts++;
                return saveWorks;
            };
            RewindInvokeContext.Pending = true;
            RewindInvoker.FlightReadyProbeOverrideForTesting = () => end != "never ready";
            RunWait(() =>
            {
                if (end == "throws") throw new InvalidOperationException("injected");
                if (end == "session live")
                    scenario.ActiveReFlySessionMarker = new ReFlySessionMarker { SessionId = "live" };
                RewindInvokeContext.Clear();
            }, 1.0 / 60);
        }

        public static bool NoteSceneLoad(GameScenes __0)
        {
            Assert.Equal(GameScenes.SPACECENTER, __0);
            sceneLoads++;
            return false;
        }

        [Theory]
        [InlineData("never ready", true)]
        [InlineData("throws", true)]
        [InlineData("reports its own failure", true)]
        [InlineData("never ready", false)] // a save that fails does not keep the player there
        public void FailedReFlyWithNoShip_GoesToTheSpaceCenter(string end, bool saveWorks)
        {
            RunToTheEnd(end, noShip: true, saveWorks: saveWorks);

            Assert.Equal(1, sceneLoads);
            Assert.Equal(1, saveAttempts);
            Assert.Equal(RewindInvoker.ShipDidNotLoadMessage, Assert.Single(SettledSceneNotices.TakePending()).Text);
            Assert.Contains(logLines, l => l.Contains("[WARN][Rewind]") && l.Contains("leaving for the Space Center"));
        }

        [Theory]
        [InlineData("never ready", false)] // the pause menu works
        [InlineData("session live", true)] // the ship was lost in the first frame of a started Re-Fly
        public void ReFlyWithAShipOrALiveSession_StaysInTheFlight(string end, bool noShip)
        {
            RunToTheEnd(end, noShip);
            Assert.Equal(0, sceneLoads);
            Assert.Equal(0, saveAttempts);
            Assert.Equal(0, SettledSceneNotices.PendingCount);
        }

        // The load parks the rewind point's copy of the mission for a resume that never comes.
        [Theory]
        [InlineData(false)]
        [InlineData(true)]
        public void TheParkedCopyOfTheMission_IsDroppedUnlessItHoldsSomethingNew(bool holdsNew)
        {
            RecordingTree Tree(params string[] ids)
            {
                var tree = new RecordingTree { Id = "t", TreeName = "Probe", RootRecordingId = "a" };
                foreach (string id in ids)
                    tree.Recordings[id] = new Recording { RecordingId = id, TreeId = "t", VesselName = "Probe" };
                return tree;
            }
            RecordingTree committed = Tree("a", "b");
            RecordingStore.AddCommittedTreeForTesting(committed);
            PendingTreeSlot.StashPendingTree(holdsNew ? Tree("a", "c") : Tree("a"), PendingTreeState.Limbo);
            ParsekScenario.ScheduleActiveTreeRestoreOnFlightReady = ParsekScenario.ActiveTreeRestoreMode.Quickload;

            RunToTheEnd("never ready", noShip: true);

            Assert.Equal(holdsNew, PendingTreeSlot.HasPendingTree);
            Assert.Equal(holdsNew ? ParsekScenario.ActiveTreeRestoreMode.Quickload : ParsekScenario.ActiveTreeRestoreMode.None,
                ParsekScenario.ScheduleActiveTreeRestoreOnFlightReady);
            Assert.Same(committed, RecordingStore.FindCommittedTreeById("t"));
            Assert.Equal(1, sceneLoads);
        }

        // ---------- the game before the Re-Fly comes back

        private const string GameBefore = "GAME { before }";

        // As StartInvoke leaves it: the game before the Re-Fly in its own file, and the rewind
        // point's world in persistent.sfs (the flight's first save writes it during the wait).
        private string SaveTheGameBefore()
        {
            RecordingPaths.SaveRootOverrideForTesting = saveDir;
            ReFlyReturnSave.SaveGameForTesting = name =>
            {
                File.WriteAllText(Path.Combine(saveDir, name + ".sfs"), GameBefore);
                File.WriteAllText(Path.Combine(saveDir, name + ".loadmeta"), "before");
                return name;
            };
            Assert.True(ReFlyReturnSave.Write("sess_x"));
            File.WriteAllText(PersistentPath, "GAME { separation }");
            NoSaveSceneExit.FrameForTesting = () => 7;
            SceneExitInterceptor.SaveFileLoadIntentFrameForTesting = () => 7;
            SceneExitInterceptor.SaveFileLoadIntentRealtimeForTesting = () => 1.0;
            return ReFlyReturnSave.FilePath;
        }

        [Theory]
        [InlineData("never ready", true)]
        [InlineData("never ready", false)] // a flight with a ship stands at the separation too
        [InlineData("throws", false)]
        public void FailedReFly_PutsTheGameBeforeItBack(string end, bool noShip)
        {
            string file = SaveTheGameBefore();

            RunToTheEnd(end, noShip);

            Assert.Equal(GameBefore, File.ReadAllText(PersistentPath));
            Assert.Equal("before", File.ReadAllText(Path.ChangeExtension(PersistentPath, ".loadmeta")));
            Assert.Equal(1, sceneLoads);
            // catches: the ships launched since the separation booked as a loss of funds in the dropped world (lane RF-31, run 2026-12-27_2337).
            Assert.Equal(0, recalculations);
            Assert.Equal(0, saveAttempts); // the failed Re-Fly's world is not saved over it
            // As a quit without saving: the flight is dropped, not committed, and the load is Cold.
            Assert.True(NoSaveSceneExit.IsArmedFor(GameScenes.SPACECENTER));
            Assert.True(SaveFileLoadIntent.IsArmed);
            Assert.Equal(RewindInvoker.GamePutBackMessage, Assert.Single(SettledSceneNotices.TakePending()).Text);
            Assert.False(File.Exists(file));
            Assert.False(File.Exists(Path.ChangeExtension(file, ".loadmeta")));
            Assert.Null(ReFlyReturnSave.FilePath);
        }

        [Fact]
        public void AReFlyThatStarted_IsNotUndoneByItsReturnSave()
        {
            SaveTheGameBefore();
            RunToTheEnd("session live", noShip: false);
            Assert.Equal("GAME { separation }", File.ReadAllText(PersistentPath));
            Assert.Equal(0, sceneLoads);
            Assert.False(ReFlyReturnSave.ReturnAsked);
        }

        // Without the file (never written, or lost since) the way out is the old one.
        [Theory]
        [InlineData(false)]
        [InlineData(true)]
        public void WithoutAReturnSave_TheShiplessFlightIsLeftAsBefore(bool lostSince)
        {
            if (lostSince)
                File.Delete(SaveTheGameBefore());
            RunToTheEnd("never ready", noShip: true);
            Assert.Equal(1, sceneLoads);
            Assert.Equal(1, saveAttempts);
            Assert.Equal(1, recalculations);
            Assert.False(NoSaveSceneExit.IsArmedFor(GameScenes.SPACECENTER));
            Assert.False(SaveFileLoadIntent.IsArmed);
            Assert.Equal(RewindInvoker.ShipDidNotLoadMessage, Assert.Single(SettledSceneNotices.TakePending()).Text);
        }

        // A failure inside OnLoad comes back once the flight has loaded, not from the load itself.
        [Fact]
        public void AFailureDuringTheLoad_ComesBackOnceTheFlightHasLoaded()
        {
            SaveTheGameBefore();
            IEnumerator wait = null;
            RewindInvoker.StartReturnWaitForTesting = it => wait = it;
            Prefix(typeof(HighLogic).GetMethod("LoadScene", new[] { typeof(GameScenes) }), nameof(NoteSceneLoad));
            HighLogic.LoadedScene = GameScenes.FLIGHT;
            double now = 100.0;
            RewindInvoker.RealtimeSecondsForTesting = () => now;

            ReFlyWhoseStripOrRestoreFails_UsesTheSameExit("restore throws", "Rewind failed: reconcile error (injected)");

            Assert.Equal(0, sceneLoads);
            Assert.NotNull(wait);
            RewindInvoker.FlightReadyProbeOverrideForTesting = () => false;
            Assert.True(wait.MoveNext());
            Assert.True(wait.MoveNext());
            Assert.Equal(0, sceneLoads);
            RewindInvoker.FlightReadyProbeOverrideForTesting = () => true;
            Assert.False(wait.MoveNext());
            Assert.Equal(1, sceneLoads);
            Assert.Equal(GameBefore, File.ReadAllText(PersistentPath));
        }

        // A session left alone when the save cannot be written: nothing is deleted or promised.
        [Theory]
        [InlineData(false)]
        [InlineData(true)]
        public void AReturnSaveThatCannotBeWritten_IsLoggedAndTheReFlyGoesOn(bool throws)
        {
            RecordingPaths.SaveRootOverrideForTesting = saveDir;
            ReFlyReturnSave.SaveGameForTesting = _ => throws ? throw new IOException("disk full") : string.Empty;
            Assert.False(ReFlyReturnSave.Write("sess_x"));
            Assert.Null(ReFlyReturnSave.FilePath);
            Assert.False(ReFlyReturnSave.AskForReturn());
            Assert.Contains(logLines, l => l.Contains("[WARN][Rewind]") && l.Contains("Game before the Re-Fly not saved"));
        }

        [Fact]
        public void AReturnSaveLeftByACrash_GoesWithTheColdLoadSweep()
        {
            Assert.True(ParsekScenario.IsStaleParsekTempSaveFileName(ReFlyReturnSave.FileNameFor("sess_x") + ".sfs"));
            Assert.True(ParsekScenario.IsStaleParsekTempSaveFileName(ReFlyReturnSave.FileNameFor("sess_x") + ".loadmeta"));
        }

        // ---------- a Restart goes back to the game its Re-Fly was clicked in

        private string KeptFile(string session) => Path.Combine(saveDir, "Parsek", "ReFlyReturn", session + ".sfs");

        // As a started Re-Fly leaves it: the click's game kept for the session, none in the root.
        private void KeepTheGameBeforeFor(string session)
        {
            string inRoot = SaveTheGameBefore();
            ReFlyReturnSave.KeepForRestart(session);
            Assert.False(File.Exists(inRoot));
            Assert.Null(ReFlyReturnSave.FilePath);
            Assert.Equal(GameBefore, File.ReadAllText(KeptFile(session)));
        }

        private static void RetryTheReFly(string session, Action<RewindPoint, ChildSlot> start)
        {
            var slot = new ChildSlot { SlotIndex = 0, OriginChildRecordingId = "probe" };
            var rp = new RewindPoint { RewindPointId = "rp", UT = 42.0, ChildSlots = new List<ChildSlot> { slot } };
            var marker = new ReFlySessionMarker
            {
                SessionId = session, RewindPointId = "rp", OriginChildRecordingId = "probe", TreeId = "t",
            };
            ParsekScenario.SetInstanceForTesting(new ParsekScenario
            {
                RewindPoints = new List<RewindPoint> { rp }, ActiveReFlySessionMarker = marker,
            });
            RevertInterceptor.RewindInvokeStartForTesting = start;
            Func<double> before = RewindInvoker.NowUtProviderForTesting;
            RewindInvoker.NowUtProviderForTesting = () => 100.0;
            try { RevertInterceptor.RetryHandler(marker); }
            finally { RewindInvoker.NowUtProviderForTesting = before; }
        }

        [Theory]
        [InlineData("never ready", true)]
        [InlineData("never ready", false)]
        [InlineData("throws", false)]
        public void ARestartThatFailsAfterItsLoad_PutsTheGameBeforeTheReFlyBack(string end, bool noShip)
        {
            // catches: the player left at the separation, without what they did since.
            KeepTheGameBeforeFor("sess_x");
            RetryTheReFly("sess_x", (rp, slot) => { });
            Assert.NotNull(ReFlyReturnSave.FilePath);
            Assert.True(ParsekScenario.IsStaleParsekTempSaveFileName(Path.GetFileName(ReFlyReturnSave.FilePath)));

            RunToTheEnd(end, noShip);

            Assert.Equal(GameBefore, File.ReadAllText(PersistentPath));
            Assert.Equal("before", File.ReadAllText(Path.ChangeExtension(PersistentPath, ".loadmeta")));
            Assert.Equal(1, sceneLoads);
            Assert.Equal(0, recalculations);
            Assert.Equal(0, saveAttempts);
            Assert.Equal(RewindInvoker.GamePutBackMessage, Assert.Single(SettledSceneNotices.TakePending()).Text);
            Assert.False(File.Exists(KeptFile("sess_x")));
            Assert.Empty(Directory.GetFiles(saveDir, "Parsek_Rewind_*"));
        }

        [Fact]
        public void EveryRestartOfOneReFly_KeepsTheSameGame()
        {
            KeepTheGameBeforeFor("sess_1");
            for (int i = 1; i <= 3; i++)
            {
                RetryTheReFly("sess_" + i, (rp, slot) => { });
                ReFlyReturnSave.KeepForRestart("sess_" + (i + 1)); // the restarted Re-Fly has started
                Assert.False(File.Exists(KeptFile("sess_" + i)));
                Assert.Equal(GameBefore, File.ReadAllText(KeptFile("sess_" + (i + 1))));
            }
            Assert.Equal("GAME { separation }", File.ReadAllText(PersistentPath));
        }

        // StartInvoke's own gates refuse it: the session is over, so staying would leave the
        // player in the rewind point's world.
        [Theory]
        [InlineData(true)]
        [InlineData(false)] // nothing kept: the flight goes on, as before
        public void ARestartThatDoesNotStart_AlsoGoesBack(bool kept)
        {
            if (kept)
                KeepTheGameBeforeFor("sess_x");
            else
                SaveTheGameBefore();
            WatchTheFailureExit();
            Prefix(typeof(HighLogic).GetMethod("LoadScene", new[] { typeof(GameScenes) }), nameof(NoteSceneLoad));
            HighLogic.LoadedScene = GameScenes.FLIGHT;
            int closed = 0;
            RevertInterceptor.PauseMenuOpenForTesting = () => true;
            RevertInterceptor.PauseKeyReleasedForTesting = () => false;
            RevertInterceptor.ClosePauseMenuForTesting = () => closed++;

            RetryTheReFly("sess_x", null); // no hook: the real StartInvoke, which finds no quicksave

            Assert.False(RewindInvokeContext.Pending);
            Assert.StartsWith("Rewind failed: ", Assert.Single(Messages));
            Assert.Equal(kept ? 1 : 0, sceneLoads);
            Assert.Equal(kept ? 0 : 1, closed);
            Assert.Equal(kept ? GameBefore : "GAME { separation }", File.ReadAllText(PersistentPath));
            Assert.Null(ReFlyReturnSave.FilePath);
            Assert.False(ReFlyReturnSave.ReturnAsked);
        }

        [Fact]
        public void ARestartWithNothingKept_StaysAtTheSeparation()
        {
            RecordingPaths.SaveRootOverrideForTesting = saveDir;
            Assert.False(ReFlyReturnSave.TakeBackForRestart("sess_none"));
            Assert.False(ReFlyReturnSave.TakeBackForRestart("../persistent"));
            Assert.False(ReFlyReturnSave.TakeBackForRestart(null));
            Assert.False(ReFlyReturnSave.AskForReturn());
            Assert.Contains(logLines, l => l.Contains("[INFO][Rewind]") && l.Contains("No game from before the Re-Fly kept"));
        }

        // The kept file lives as long as its session does, across a restart of KSP too.
        [Theory]
        [InlineData("sess_x", true)]
        [InlineData("sess_other", false)]
        [InlineData(null, false)]
        public void TheKeptGame_IsSweptWithItsSession(string live, bool kept)
        {
            KeepTheGameBeforeFor("sess_x");
            Assert.Equal(kept ? 0 : 1, ReFlyReturnSave.SweepKept(live));
            Assert.Equal(kept, File.Exists(KeptFile("sess_x")));
            Assert.Equal(kept, File.Exists(Path.ChangeExtension(KeptFile("sess_x"), ".loadmeta")));
        }

        [Fact]
        public void ALoadWithoutASession_SweepsTheKeptGame()
        {
            KeepTheGameBeforeFor("sess_x");
            ParsekScenario.SetInstanceForTesting(new ParsekScenario());
            LoadTimeSweep.Run();
            Assert.False(File.Exists(KeptFile("sess_x")));
        }

        [Fact]
        public void ARestart_SavesNoGameOfTheCancelledAttempt()
        {
            string body = RewindPointSurvivesRewindTests.ReadSource("Rewind/RevertInterceptor.cs");
            Assert.Contains("RewindInvoker.StartInvoke(rp, slot, saveRunningGame: false);", body);
            Assert.DoesNotContain("RewindInvoker.StartInvoke(rp, slot);", body);
            string start = RewindPointSurvivesRewindTests.ReadSource("Rewind/RewindInvoker.StripActivate.cs");
            Assert.Contains("ReFlyReturnSave.KeepForRestart(started.SessionId);", start);
        }

        [Fact]
        public void TheShipMissingFault_NeedsAnArmedSeamAndIsTakenOnce()
        {
            Assert.False(RewindInvoker.ArmAutomationShipMissingFault(false));
            Assert.False(RewindInvoker.TakeAutomationShipMissingFault());
            Assert.True(RewindInvoker.ArmAutomationShipMissingFault(true));
            Assert.True(RewindInvoker.TakeAutomationShipMissingFault());
            Assert.False(RewindInvoker.TakeAutomationShipMissingFault());
        }

        // catches: the fault taken while the ship is still found by its root part (lane RF-31, run 2026-12-27_2314: the Re-Fly went through).
        [Fact]
        public void TheShipMissingFault_FindsTheShipByNeitherId()
        {
            var slot = new RewindInvoker.ReFlySlotPidSets
            {
                SelectedVesselPids = new HashSet<uint> { 11u },
                SelectedRootPartPids = new HashSet<uint> { 22u },
            };
            Assert.True(RewindInvoker.SelectedSlotVesselIsPresent(0u, 22u, slot));
            RewindInvoker.ReFlySlotPidSets missing = RewindInvoker.OfAShipNoSaveHolds(slot);
            Assert.False(RewindInvoker.SelectedSlotVesselIsPresent(11u, 22u, missing));
            Assert.False(missing.SelectedSlotIsUnmapped);
        }

        public static bool Throw() { throw new InvalidOperationException("injected"); }

        // The strip fails headless (no FlightGlobals), as it would on a load with a missing vessel;
        // the other two rows make the strip, or the bundle restore before it, throw.
        [Theory]
        [InlineData("vessel missing", "Rewind failed: selected vessel not present")]
        [InlineData("strip throws", "Rewind failed: post-load strip error (injected)")]
        [InlineData("restore throws", "Rewind failed: reconcile error (injected)")]
        public void ReFlyWhoseStripOrRestoreFails_UsesTheSameExit(string failure, string expectedMessage)
        {
            bool gameBeforeIsSaved = ReFlyReturnSave.FilePath != null;
            WatchTheFailureExit();
            // The overload that does the work: Release inlines the short one into callers an earlier test compiled.
            if (failure == "strip throws")
                Prefix(typeof(PostLoadStripper).GetMethod("Strip", S, null,
                    new[] { typeof(RewindPoint), typeof(int), typeof(IVesselEnumeration), typeof(bool) }, null), nameof(Throw));
            if (failure == "restore throws")
            {
                Prefix(System.Linq.Enumerable.Single(typeof(ReconciliationBundle).GetMethods(S),
                    m => m.Name == "Restore" && m.GetParameters().Length == 6), nameof(Throw));
                RewindInvokeContext.HasCapturedBundle = true;
            }
            var slot = new ChildSlot { SlotIndex = 0, OriginChildRecordingId = "probe" };
            ParsekScenario.SetInstanceForTesting(new ParsekScenario { RewindPoints = new List<RewindPoint>() });
            RewindInvokeContext.Pending = true;
            RewindInvokeContext.SessionId = "sess_strip";
            RewindInvokeContext.Selected = slot;
            RewindInvokeContext.RewindPoint = new RewindPoint
            {
                RewindPointId = "rp_strip", UT = 42.0, ChildSlots = new List<ChildSlot> { slot },
            };
            CaptureOneClaimedVessel();
            RewindInvoker.FlightReadyProbeOverrideForTesting = () => true;

            RewindInvoker.ConsumePostLoad();

            Assert.StartsWith(expectedMessage, Assert.Single(Messages));
            Assert.Equal(gameBeforeIsSaved ? 0 : 1, recalculations);
            Assert.False(RewindInvokeContext.Pending);
            if (failure == "restore throws")
                return;
            Assert.Equal(0, ClaimedVesselHoldGhost.RewindSaveVesselCount);
            Assert.Contains(logLines, l => l.Contains("Rewind-save copies dropped: count=1 reason=refly-start"));
        }

        // The session is live once the marker is written: a later step's throw is not a failed rewind.
        [Fact]
        public void AStepAfterTheMarkerThatThrows_IsLoggedAndNothingIsReported()
        {
            WatchTheFailureExit();
            RewindInvoker.FlightReadyProbeOverrideForTesting = () => true;
            bool nextRan = false;
            RunWait(() =>
            {
                RewindInvoker.RunStepOfLiveSession("Probe step", () => throw new InvalidOperationException("injected"));
                RewindInvoker.RunStepOfLiveSession("Next step", () => nextRan = true);
            }, 1.0 / 60);
            Assert.True(nextRan);
            Assert.Empty(Messages);
            Assert.Equal(0, recalculations);
            Assert.Contains(logLines, l => l.Contains("[WARN]") && l.Contains("Probe step threw") && l.Contains("injected"));
        }

        [Fact]
        public void EveryWorldStepAfterTheMarker_RunsAsAStepOfTheLiveSession()
        {
            string body = RewindPointSurvivesRewindTests.MethodBody(
                RewindPointSurvivesRewindTests.ReadSource("Rewind/RewindInvoker.StripActivate.cs"),
                "private static void RunStripActivateMarker(");
            string after = body.Substring(body.IndexOf("ReconcileRestoredWorldAtReFlyStart(", StringComparison.Ordinal));
            Assert.DoesNotContain("FailAfterLoad(", after);
            foreach (string step in new[]
            {
                "ParsekScenario.ApplyRestoredWorldStaleVessels(", "ParsekScenario.ApplyUnrecordedWorldVessels(",
                "ParsekScenario.ApplyRestoredWorldCarry(", "StripPreExistingDebrisForInPlaceContinuation(",
                "ForceStageManagerRebuildAfterReFlyLoad(", "WarnOnLeftAloneNameCollisions(",
                "VesselNameLiveSync.OnReFlyStripComplete(",
            })
            {
                Assert.True(System.Text.RegularExpressions.Regex.IsMatch(after,
                    @"RunStepOfLiveSession\(""[^""]+"",\s*\(\)\s*=>\s*" + System.Text.RegularExpressions.Regex.Escape(step)),
                    step + " is not guarded");
            }
        }

        private static void CaptureOneClaimedVessel()
        {
            var flightState = new ConfigNode("FLIGHTSTATE");
            flightState.AddNode("VESSEL").AddValue("persistentId", "4200");
            Assert.Equal(1, ClaimedVesselHoldGhost.CaptureRewindSaveVessels(flightState, new HashSet<uint> { 4200u }));
        }

        // ---------- the save file is in use

        public static bool FakeNode(ref ConfigNode __result) { __result = new ConfigNode("SCENARIO"); return false; }
        public static bool NoRefusal(ref string __result) { __result = null; return false; }
        public static bool LockedOnce(ref string __result)
        {
            saveAttempts++;
            if (saveAttempts == 1) throw new IOException("Sharing violation", unchecked((int)0x80070020));
            __result = "persistent";
            return false;
        }

        private void PatchPersistentWrite(string saveGamePrefix)
        {
            Prefix(typeof(ParsekScenario).GetMethod("TryLoadCarryForwardSourceParsekNode", S), nameof(FakeNode));
            Prefix(typeof(RevertInterceptor).GetMethod("FindParsekScenarioProtoNode", S), nameof(FakeNode));
            Prefix(typeof(RevertInterceptor).GetMethod("SpliceLiveParsekScenarioNode", S), nameof(NoRefusal));
            Prefix(typeof(GamePersistence).GetMethod("SaveGame",
                new[] { typeof(Game), typeof(string), typeof(string), typeof(SaveMode) }), saveGamePrefix);
        }

        public static bool LockedForGood(ref string __result)
        {
            saveAttempts++;
            throw new IOException("Sharing violation", unchecked((int)0x80070020));
        }
        public static bool OtherFailure(ref string __result)
        {
            saveAttempts++;
            throw new IOException("There is not enough space on the disk", unchecked((int)0x80070070));
        }

        private static Game BareGame()
        {
            var game = (Game)FormatterServices.GetUninitializedObject(typeof(Game));
            game.flightState = (FlightState)FormatterServices.GetUninitializedObject(typeof(FlightState));
            game.flightState.universalTime = 985.0;
            game.scenarios = new List<ProtoScenarioModule>();
            return game;
        }

        [Fact]
        public void PersistentFileLockedForAMoment_IsWrittenOnTheNextTry()
        {
            PatchPersistentWrite(nameof(LockedOnce));
            bool ok = RewindLauncher.WriteRewindGameAsPersistent(BareGame(), "probe", out bool saveFileInUse);
            Assert.Equal(2, saveAttempts);
            Assert.True(ok);
            Assert.False(saveFileInUse);
        }

        [Fact]
        public void PersistentFileLockedForGood_IsReportedAsInUse()
        {
            PatchPersistentWrite(nameof(LockedForGood));
            Assert.False(RewindLauncher.WriteRewindGameAsPersistent(BareGame(), "probe", out bool saveFileInUse));
            Assert.True(saveFileInUse);
            Assert.Equal(FileIOUtils.InPlaceSaveMaxAttempts, saveAttempts);
            Assert.False(RewindContext.RewindGameWrittenToPersistent);
        }

        [Fact]
        public void AnotherWriteFailure_IsNotRetriedAndNotInUse()
        {
            PatchPersistentWrite(nameof(OtherFailure));
            Assert.False(RewindLauncher.WriteRewindGameAsPersistent(BareGame(), "probe", out bool saveFileInUse));
            Assert.False(saveFileInUse);
            Assert.Equal(1, saveAttempts);
        }

        private FileStream HoldPersistentFile()
        {
            RecordingPaths.SaveRootOverrideForTesting = saveDir;
            File.WriteAllText(PersistentPath, "GAME { }");
            return new FileStream(PersistentPath, FileMode.Open, FileAccess.Read, FileShare.ReadWrite);
        }

        private Recording StoredLaunch(string saveName)
        {
            File.WriteAllText(Path.Combine(saveDir, "Parsek", "Saves", saveName + ".sfs"),
                "GAME\n{\n\tversion = 1.12.5\n\tFLIGHTSTATE\n\t{\n\t\tversion = 1.12.5\n\t\tUT = 1000\n\t}\n}\n");
            return new Recording { RecordingId = "own", VesselName = "Owner", RewindSaveFileName = saveName };
        }

        // The check comes before the live Re-Fly session ends and before the rewind is armed.
        [Theory]
        [InlineData(false)]
        [InlineData(true)]
        public void HeldSaveFile_RefusesTheRewindBeforeAnythingChanges(bool toCareerStart)
        {
            var marker = new ReFlySessionMarker { SessionId = "live", TreeId = "t", ActiveReFlyRecordingId = "fork" };
            var scenario = new ParsekScenario { ActiveReFlySessionMarker = marker };
            ParsekScenario.SetInstanceForTesting(scenario);
            Recording rec = StoredLaunch("parsek_rw_held");
            int version = RecordingStore.StateVersion;
            using (HoldPersistentFile())
            {
                if (toCareerStart)
                {
                    Assert.False(RewindLauncher.InitiateRewindToCareerStart("parsek_rw_held"));
                }
                else
                {
                    Assert.False(RewindLauncher.InitiateRewind(rec, out bool refusalAnnounced));
                    Assert.True(refusalAnnounced);
                    Assert.False(RewatchSession.ShouldPostRewindRefusedMessage(refusalAnnounced));
                }
            }

            Assert.Equal(RewindLauncher.SaveFileInUseMessage, Assert.Single(Messages));
            Assert.Same(marker, scenario.ActiveReFlySessionMarker);
            Assert.False(RewindContext.IsRewinding);
            Assert.Equal(version, RecordingStore.StateVersion);
            Assert.Equal("GAME { }", File.ReadAllText(PersistentPath));
            Assert.DoesNotContain(logLines, l => l.Contains("initiated to UT"));
            Assert.False(File.Exists(Path.Combine(saveDir, "parsek_rw_held.sfs")));
        }

        public static bool ParsedGame(ref Game __result) { __result = BareGame(); return false; }
        public static bool NoSceneLoad() { sceneLoads++; return false; }

        public static bool NoParsedGame(ref Game __result) { __result = null; return false; }

        // GamePersistence.LoadGame refills KSP's vessel id tables with the parsed save's rows, so
        // every stop after it rebuilds them; a stop before it (a damaged save) leaves them alone.
        // An earlier rewind's vessel copies survive every one of them.
        [Theory]
        [InlineData(nameof(ParsedGame), true)]
        [InlineData(nameof(NoParsedGame), true)]
        [InlineData(nameof(Throw), true)]
        [InlineData(null, false)]
        public void ARewindThatStopsAfterTheParse_RebuildsTheVesselIdTables(string loadGame, bool rebuilt)
        {
            RecordingPaths.SaveRootOverrideForTesting = saveDir;
            PatchPersistentWrite(nameof(LockedForGood));
            Prefix(typeof(HighLogic).GetMethod("LoadScene", new[] { typeof(GameScenes) }), nameof(NoSceneLoad));
            if (loadGame != null)
                Prefix(typeof(GamePersistence).GetMethod("LoadGame",
                    new[] { typeof(string), typeof(string), typeof(bool), typeof(bool) }), loadGame);
            VesselIdTables.ClearForTesting = () => IdTableSteps.Add("clear");
            VesselIdTables.RefillForTesting = why => IdTableSteps.Add("refill");
            CaptureOneClaimedVessel();
            Recording rec = StoredLaunch("parsek_rw_ids");
            if (loadGame == null)
            {
                string stored = Path.Combine(saveDir, "Parsek", "Saves", "parsek_rw_ids.sfs");
                File.Delete(stored);
                File.WriteAllBytes(stored + ".gz", new byte[] { 1, 2, 3, 4 });
            }

            Assert.False(RewindLauncher.InitiateRewind(rec, out _));

            Assert.Equal(rebuilt ? new[] { "clear", "refill" } : new string[0], IdTableSteps);
            Assert.Equal(1, ClaimedVesselHoldGhost.RewindSaveVesselCount);
            Assert.Equal(0, sceneLoads);
            Assert.False(RewindContext.IsRewinding);
        }

        public static bool GateOpen(ref bool __result, ref string reason) { __result = true; reason = null; return false; }
        public static bool StagedCopy(ref string tempAbsolutePath, ref string tempLoadName)
        {
            tempAbsolutePath = tempLoadName = "Parsek_Rewind_probe";
            return false;
        }
        public static bool SkipVoid() => false;

        private void WatchTheIdTables(string loadGame)
        {
            Prefix(typeof(GamePersistence).GetMethod("LoadGame",
                new[] { typeof(string), typeof(string), typeof(bool), typeof(bool) }), loadGame);
            foreach (string capture in new[] { "CaptureLive", "CaptureLiveVessels" })
                Prefix(typeof(PreRewindWorldCapture).GetMethod(capture, S), nameof(SkipVoid));
            VesselIdTables.ClearForTesting = () => IdTableSteps.Add("clear");
            VesselIdTables.RefillForTesting = why => IdTableSteps.Add("refill");
        }

        // Stock's LoadGame empties the id tables whatever it makes of the file, so a Re-Fly KSP
        // refuses to load, and one whose load throws, both leave the player in a scene without them.
        [Theory]
        [InlineData(nameof(NoParsedGame), "Rewind failed: KSP rejected the quicksave")]
        [InlineData(nameof(Throw), "Rewind failed: load error (injected)")]
        public void AReFlyWhoseLoadFails_RebuildsTheVesselIdTables(string loadGame, string message)
        {
            RecordingPaths.SaveRootOverrideForTesting = saveDir;
            WatchTheFailureExit();
            WatchTheIdTables(loadGame);
            // EvaluateCanInvoke, not the short CanInvoke around it: Release inlines that one into callers an earlier test compiled.
            Prefix(typeof(RewindInvoker).GetMethod("EvaluateCanInvoke", S, null,
                new[] { typeof(RewindPoint), typeof(ChildSlot), typeof(string).MakeByRefType() }, null), nameof(GateOpen));
            Prefix(System.Linq.Enumerable.Single(typeof(RewindInvoker).GetMethods(S),
                m => m.Name == "CopyQuicksaveToSaveRoot" && m.GetParameters().Length == 5), nameof(StagedCopy));
            Prefix(typeof(RewindInvoker).GetMethod("HandleQuicksaveMissing", S), nameof(SkipVoid));
            Prefix(typeof(RewindInvoker).GetMethod("TryRestoreBundle", S), nameof(SkipVoid));
            var slot = new ChildSlot { SlotIndex = 0, OriginChildRecordingId = "probe" };
            ParsekScenario.SetInstanceForTesting(new ParsekScenario { RewindPoints = new List<RewindPoint>() });

            string saved = null;
            ReFlyReturnSave.SaveGameForTesting = name =>
            {
                Assert.Empty(IdTableSteps); // before anything of the Re-Fly runs
                saved = Path.Combine(saveDir, name + ".sfs");
                File.WriteAllText(saved, GameBefore);
                return name;
            };

            RewindInvoker.StartInvoke(new RewindPoint
                { RewindPointId = "rp_ids", UT = 42.0, ChildSlots = new List<ChildSlot> { slot } }, slot);

            Assert.NotNull(saved);
            Assert.False(File.Exists(saved)); // the game was never left
            Assert.False(ReFlyReturnSave.ReturnAsked);
            Assert.Equal(message, Assert.Single(Messages));
            Assert.Equal(new[] { "clear", "refill" }, IdTableSteps);
            Assert.False(RewindInvokeContext.Pending);
        }

        [Theory]
        [InlineData(nameof(NoParsedGame))]
        [InlineData(nameof(Throw))]
        public void ADiscardReFlyWhoseLoadFails_RebuildsTheVesselIdTables(string loadGame)
        {
            WatchTheIdTables(loadGame);

            string copy = Path.Combine(saveDir, "Parsek_Rewind_probe.sfs");
            File.WriteAllText(copy, "staged");
            Type stagedType = typeof(RevertInterceptor).GetNestedType("StagedRewindPoint", BindingFlags.NonPublic);
            object staged = Activator.CreateInstance(stagedType, nonPublic: true);
            stagedType.GetField("Path", BindingFlags.Instance | BindingFlags.NonPublic).SetValue(staged, copy);
            stagedType.GetField("LoadName", BindingFlags.Instance | BindingFlags.NonPublic)
                .SetValue(staged, "Parsek_Rewind_probe");

            Assert.False((bool)typeof(RevertInterceptor).GetMethod("TryLoadGameAndAssign", S)
                .Invoke(null, new[] { staged, "rp_ids", "sess_ids" }));

            Assert.Equal(new[] { "clear", "refill" }, IdTableSteps);
            Assert.False(File.Exists(copy));
        }

        // By the time the write finds the file held, a Re-Fly under way has ended: the message says so.
        [Theory]
        [InlineData(false)]
        [InlineData(true)]
        public void SaveFileTakenDuringTheRewind_SaysWhenTheReFlyHasEnded(bool toCareerStart)
        {
            RecordingPaths.SaveRootOverrideForTesting = saveDir;
            PatchPersistentWrite(nameof(LockedForGood));
            Prefix(typeof(HighLogic).GetMethod("LoadScene", new[] { typeof(GameScenes) }), nameof(NoSceneLoad));
            Prefix(typeof(GamePersistence).GetMethod("LoadGame",
                new[] { typeof(string), typeof(string), typeof(bool), typeof(bool) }), nameof(ParsedGame));
            VesselIdTables.ClearForTesting = () => { };
            VesselIdTables.RefillForTesting = why => { };
            var scenario = new ParsekScenario
            {
                ActiveReFlySessionMarker = new ReFlySessionMarker
                    { SessionId = "live", TreeId = "t", ActiveReFlyRecordingId = "fork" },
            };
            ParsekScenario.SetInstanceForTesting(scenario);
            Recording rec = StoredLaunch("parsek_rw_refly");

            Assert.False(toCareerStart
                ? RewindLauncher.InitiateRewindToCareerStart("parsek_rw_refly")
                : RewindLauncher.InitiateRewind(rec, out _));

            Assert.Null(scenario.ActiveReFlySessionMarker);
            Assert.Equal(RewindLauncher.SaveFileInUseReFlyEndedMessage, Assert.Single(Messages));
        }

        // The hold can also begin after the check: the write then stops the rewind.
        [Fact]
        public void SaveFileTakenDuringTheRewind_StopsItAndPutsTheReplayScopeBack()
        {
            RecordingPaths.SaveRootOverrideForTesting = saveDir;
            PatchPersistentWrite(nameof(LockedForGood));
            Prefix(typeof(GamePersistence).GetMethod("LoadGame",
                new[] { typeof(string), typeof(string), typeof(bool), typeof(bool) }), nameof(ParsedGame));
            Prefix(typeof(HighLogic).GetMethod("LoadScene", new[] { typeof(GameScenes) }), nameof(NoSceneLoad));
            Recording rec = StoredLaunch("parsek_rw_late");
            string path = Path.Combine(saveDir, "Parsek", "Saves", "parsek_rw_late.sfs");
            File.WriteAllText(path, File.ReadAllText(path).Replace("\tFLIGHTSTATE",
                "\tSCENARIO\n\t{\n\t\tname = ParsekScenario\n\t\t" + PlaybackScopeTracker.NodeName
                + "\n\t\t{\n\t\t\t" + PlaybackScopeTracker.InScopeKey + " = replayed\n\t\t}\n\t}\n\tFLIGHTSTATE"));
            Game before = HighLogic.CurrentGame;

            Assert.False(RewindLauncher.InitiateRewind(rec, out bool refusalAnnounced));

            Assert.True(saveAttempts > 0, "the write was not reached: " + string.Join("\n", logLines));
            Assert.True(refusalAnnounced);
            Assert.Equal(RewindLauncher.SaveFileInUseMessage, Assert.Single(Messages));
            Assert.Equal(0, sceneLoads);
            Assert.Same(before, HighLogic.CurrentGame);
            Assert.False(RewindContext.IsRewinding);
            Assert.Contains(logLines, l => l.Contains("newInScope=1"));
            Assert.Equal(0, PlaybackScopeTracker.InReplayScopeCount);
        }

        // ---------- Discard Re-Fly while a save file is in use

        private const string SessionWorld = "GAME\n{\n\tSCENARIO\n\t{\n\t\tname = ParsekScenario\n\t}\n}\n";
        private const string DiscardRpId = "rp_held";
        private string DiscardPointPath => Path.Combine(saveDir, "Parsek", "RewindPoints", DiscardRpId + ".sfs.gz");

        // The two stock calls, with stock's own file access (decompiled GamePersistence.LoadGame:
        // ConfigNode.Load of the named save; SaveGame: ConfigNode.Save over persistent.sfs).
        public static bool LoadsTheStagedFile(string filename, ref Game __result)
        {
            Assert.NotNull(ConfigNode.Load(Path.Combine(staticSaveDir, filename + ".sfs")));
            whenLoading?.Invoke();
            __result = BareGame();
            return false;
        }
        public static bool WritesPersistent(ref string __result)
        {
            if (++saveAttempts == 1) whenWriting?.Invoke();
            var node = new ConfigNode();
            node.AddValue("world", "rewind point");
            node.Save(Path.Combine(staticSaveDir, "persistent.sfs"));
            __result = "persistent";
            return false;
        }

        private ParsekScenario LiveReFlyWithStockFileAccess()
        {
            RecordingPaths.SaveRootOverrideForTesting = saveDir;
            staticSaveDir = saveDir;
            // HighLogic.CurrentGame reads and writes HighLogic.fetch, which is null headless.
            HighLogic.fetch = BackgroundRecorderCharacterizationSupport.Alive<HighLogic>();
            HighLogic.CurrentGame = BareGame();
            Directory.CreateDirectory(Path.GetDirectoryName(DiscardPointPath));
            File.WriteAllBytes(DiscardPointPath, RewindFileContainer.Encode(
                System.Text.Encoding.UTF8.GetBytes("GAME\n{\n\tversion = 1.12.5\n}\n")));
            File.WriteAllText(PersistentPath, SessionWorld);
            Prefix(typeof(RevertInterceptor).GetMethod("FindParsekScenarioProtoNode", S), nameof(FakeNode));
            Prefix(typeof(GamePersistence).GetMethod("LoadGame",
                new[] { typeof(string), typeof(string), typeof(bool), typeof(bool) }), nameof(LoadsTheStagedFile));
            Prefix(typeof(GamePersistence).GetMethod("SaveGame",
                new[] { typeof(Game), typeof(string), typeof(string), typeof(SaveMode) }), nameof(WritesPersistent));
            RevertInterceptor.DiscardReFlyLoadSceneForTesting = (scene, facility) => sceneLoads++;
            RevertInterceptor.ScreenMessagePostForTesting = Messages.Add;
            RecordingStore.AddProvisional(new Recording
            {
                RecordingId = "fork", MergeState = MergeState.NotCommitted, CreatingSessionId = "live",
            });
            var scenario = new ParsekScenario
            {
                ActiveReFlySessionMarker = new ReFlySessionMarker
                {
                    SessionId = "live", TreeId = "t", ActiveReFlyRecordingId = "fork",
                    OriginChildRecordingId = "origin", RewindPointId = DiscardRpId,
                },
                RewindPoints = new List<RewindPoint>
                {
                    new RewindPoint
                    {
                        RewindPointId = DiscardRpId,
                        QuicksaveFilename = RecordingPaths.BuildRewindPointRelativePath(DiscardRpId),
                        SessionProvisional = true, CreatingSessionId = "live",
                        ChildSlots = new List<ChildSlot>
                            { new ChildSlot { SlotIndex = 0, OriginChildRecordingId = "origin" } },
                    },
                },
            };
            ParsekScenario.SetInstanceForTesting(scenario);
            return scenario;
        }

        // Holds the file for less than the tries last (nine waits of 25 ms).
        private static System.Threading.Thread HoldForAMoment(string path, FileShare share)
        {
            var held = new FileStream(path, FileMode.Open, FileAccess.Read, share);
            var release = new System.Threading.Thread(() => { System.Threading.Thread.Sleep(60); held.Dispose(); });
            release.Start();
            return release;
        }

        private string[] StagedCopies() => Directory.GetFiles(saveDir, "Parsek_Rewind_*.sfs");

        public enum HeldAt { Nothing, TheRewindPoint, PersistentBeforeItIsRead, PersistentAsItIsWritten }

        // Each hold starts just before the handler reaches the file. FileShare.ReadWrite is a
        // reader (a backup tool), which fails the write alone.
        [Theory]
        [InlineData(HeldAt.Nothing, FileShare.None, null)]
        [InlineData(HeldAt.TheRewindPoint, FileShare.None, "staged on attempt")]
        [InlineData(HeldAt.PersistentBeforeItIsRead, FileShare.None, "free on attempt")]
        [InlineData(HeldAt.PersistentBeforeItIsRead, FileShare.ReadWrite, "free on attempt")]
        [InlineData(HeldAt.PersistentAsItIsWritten, FileShare.ReadWrite, null)]
        public void DiscardReFly_WhileAFileIsHeldForAMoment_LandsAtTheRewindPoint(
            HeldAt at, FileShare share, string waited)
        {
            ParsekScenario scenario = LiveReFlyWithStockFileAccess();
            System.Threading.Thread release = null;
            if (at == HeldAt.TheRewindPoint)
                RevertInterceptor.DiscardReFlyQuicksaveExistsForTesting = _ =>
                {
                    release = HoldForAMoment(DiscardPointPath, share);
                    return true;
                };
            else if (at == HeldAt.PersistentBeforeItIsRead)
                whenLoading = () => release = HoldForAMoment(PersistentPath, share);
            else if (at == HeldAt.PersistentAsItIsWritten)
                whenWriting = () => release = HoldForAMoment(PersistentPath, share);

            RevertInterceptor.DiscardReFlyHandler(scenario.ActiveReFlySessionMarker);
            release?.Join();

            Assert.Null(scenario.ActiveReFlySessionMarker);
            Assert.Equal(1, sceneLoads);
            Assert.True(File.ReadAllText(PersistentPath).Contains("rewind point"),
                "persistent.sfs was not written: " + string.Join("\n", logLines));
            Assert.Contains(logLines, l => l.Contains("End reason=discardReFly sess=live")
                && l.Contains("dispatched=true") && l.Contains("persistentWritten=true"));
            if (waited != null)
                Assert.Contains(logLines, l => l.Contains("[RewindSave]") && l.Contains(waited));
            else
                Assert.Equal(at == HeldAt.PersistentAsItIsWritten, saveAttempts > 1);
            Assert.Empty(Messages);
            Assert.Empty(StagedCopies());
        }

        // Held to the end before anything is changed: the Re-Fly goes on whole, and the next
        // Discard works.
        [Fact]
        public void DiscardReFly_WhileTheRewindPointStaysHeld_LeavesTheReFlyAsItWas()
        {
            ParsekScenario scenario = LiveReFlyWithStockFileAccess();
            ReFlySessionMarker marker = scenario.ActiveReFlySessionMarker;
            int version = RecordingStore.StateVersion;
            Game before = HighLogic.CurrentGame;
            using (new FileStream(DiscardPointPath, FileMode.Open, FileAccess.ReadWrite, FileShare.None))
                RevertInterceptor.DiscardReFlyHandler(marker);

            Assert.Same(marker, scenario.ActiveReFlySessionMarker);
            Assert.True(scenario.RewindPoints[0].SessionProvisional);
            Assert.Equal("live", scenario.RewindPoints[0].CreatingSessionId);
            Assert.Contains(RecordingStore.CommittedRecordings, r => r.RecordingId == "fork");
            Assert.Equal(version, RecordingStore.StateVersion);
            Assert.Same(before, HighLogic.CurrentGame);
            Assert.Equal(SessionWorld, File.ReadAllText(PersistentPath));
            Assert.Equal(0, sceneLoads);
            Assert.Empty(StagedCopies());
            Assert.Equal(RevertInterceptor.DiscardSaveFileInUseMessage, Assert.Single(Messages));
            Assert.DoesNotContain(logLines, l => l.Contains("End reason=discardReFly"));

            RevertInterceptor.DiscardReFlyHandler(marker);
            Assert.Null(scenario.ActiveReFlySessionMarker);
            Assert.Equal(1, sceneLoads);
            Assert.Single(Messages);
        }

        // A Discard is never refused for persistent.sfs (owner ruling 2026-12-22): it lands on the
        // file as it is.
        [Theory]
        [InlineData(FileShare.None)]
        [InlineData(FileShare.ReadWrite)]
        public void DiscardReFly_WhilePersistentStaysHeld_StillEndsTheReFly(FileShare share)
        {
            ParsekScenario scenario = LiveReFlyWithStockFileAccess();
            using (new FileStream(PersistentPath, FileMode.Open, FileAccess.Read, share))
                RevertInterceptor.DiscardReFlyHandler(scenario.ActiveReFlySessionMarker);

            Assert.Null(scenario.ActiveReFlySessionMarker);
            Assert.DoesNotContain(RecordingStore.CommittedRecordings, r => r.RecordingId == "fork");
            Assert.Equal(1, sceneLoads);
            Assert.Equal(SessionWorld, File.ReadAllText(PersistentPath));
            Assert.Contains(logLines, l => l.Contains("End reason=discardReFly sess=live")
                && l.Contains("dispatched=true") && l.Contains("persistentWritten=false"));
            Assert.Empty(Messages);
            Assert.Empty(StagedCopies());
        }

        public static bool AccessRefused() { throw new UnauthorizedAccessException("injected"); }

        // A damaged rewind point, or one the game may not open, can be so on every click, and
        // stopping would then refuse every Discard: the Re-Fly ends.
        [Theory]
        [InlineData(true)]
        [InlineData(false)]
        public void DiscardReFly_OfARewindPointThatStaysUnreadable_StillEndsTheReFly(bool damaged)
        {
            ParsekScenario scenario = LiveReFlyWithStockFileAccess();
            if (damaged)
                File.WriteAllBytes(DiscardPointPath, new byte[] { 1, 2, 3, 4 });
            else
                Prefix(typeof(RewindFileContainer).GetMethod("ExpandTo", S), nameof(AccessRefused));

            RevertInterceptor.DiscardReFlyHandler(scenario.ActiveReFlySessionMarker);

            Assert.Null(scenario.ActiveReFlySessionMarker);
            Assert.Equal("Discard Re-fly failed: could not stage rewind point", Assert.Single(Messages));
            Assert.Equal(0, sceneLoads);
            Assert.Empty(StagedCopies());
        }

        public static void DiskFullHalfWay(string plainTarget)
        {
            File.WriteAllText(plainTarget, "GAME {");
            throw new IOException("There is not enough space on the disk.");
        }

        public static void SessionEndThrows() => throw new InvalidOperationException("test");

        // No way out of a Discard leaves its copy in the save folder, where the Load menu lists it.
        [Fact]
        public void DiscardReFly_WhoseCopyFailsHalfWay_LeavesNoCopy()
        {
            ParsekScenario scenario = LiveReFlyWithStockFileAccess();
            Prefix(typeof(RewindFileContainer).GetMethod("ExpandTo", S), nameof(DiskFullHalfWay));

            RevertInterceptor.DiscardReFlyHandler(scenario.ActiveReFlySessionMarker);

            Assert.Null(scenario.ActiveReFlySessionMarker);
            Assert.Equal("Discard Re-fly failed: could not stage rewind point", Assert.Single(Messages));
            Assert.Empty(StagedCopies());
        }

        [Fact]
        public void DiscardReFly_ThatThrowsWhileItEndsTheSession_LeavesNoCopy()
        {
            ParsekScenario scenario = LiveReFlyWithStockFileAccess();
            Prefix(typeof(MergeDialog).GetMethod("EndDiscardedReFlySession", S), nameof(SessionEndThrows));

            Assert.Throws<InvalidOperationException>(
                () => RevertInterceptor.DiscardReFlyHandler(scenario.ActiveReFlySessionMarker));

            Assert.Empty(StagedCopies());
        }

        public static void TriesToTakeTheStagedCopy()
        {
            string staged = Assert.Single(Directory.GetFiles(staticSaveDir, "Parsek_Rewind_*.sfs"));
            Assert.Throws<IOException>(() =>
                new FileStream(staged, FileMode.Open, FileAccess.Read, FileShare.None).Dispose());
        }

        // Nobody can take the staged copy between the end of the session and the load that reads it.
        [Fact]
        public void DiscardReFly_KeepsItsStagedCopyOpenUntilItIsLoaded()
        {
            ParsekScenario scenario = LiveReFlyWithStockFileAccess();
            Prefix(typeof(MergeDialog).GetMethod("EndDiscardedReFlySession", S), nameof(TriesToTakeTheStagedCopy));

            RevertInterceptor.DiscardReFlyHandler(scenario.ActiveReFlySessionMarker);

            Assert.Equal(1, sceneLoads);
            Assert.Empty(StagedCopies());
        }

        [Fact]
        public void WaitUntilWritable_ChangesNothing_AndLeavesAMissingFileToTheWrite()
        {
            File.WriteAllText(PersistentPath, "GAME { }");
            Assert.True(FileIOUtils.WaitUntilWritable(PersistentPath, "Rewind"));
            Assert.Equal("GAME { }", File.ReadAllText(PersistentPath));
            Assert.True(FileIOUtils.WaitUntilWritable(Path.Combine(saveDir, "none.sfs"), "Rewind"));
            Assert.True(FileIOUtils.WaitUntilWritable(null, "Rewind"));
        }
    }
}
