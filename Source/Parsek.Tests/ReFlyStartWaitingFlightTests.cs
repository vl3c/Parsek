using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Runtime.Serialization;
using HarmonyLib;
using Xunit;

namespace Parsek.Tests
{
    /// <summary>
    /// A Re-Fly started in flight while a crashed flight still waits undecided in the pending slot
    /// (design 5.4 game rule 11, todo REFLY-STARTED-WHILE-A-CRASHED-FLIGHT-WAITS). The crashed
    /// flight goes on the timeline first, and the Re-Fly flies in the mission of its rewind point.
    /// </summary>
    [Collection("Sequential")]
    public class ReFlyStartWaitingFlightTests : IDisposable
    {
        private const BindingFlags S = BindingFlags.Static | BindingFlags.NonPublic | BindingFlags.Public;
        private readonly Harmony harmony = new Harmony("parsek.tests.reflywaiting." + Guid.NewGuid().ToString("N"));
        private readonly List<string> logLines = new List<string>();
        private readonly List<string> messages = new List<string>();
        private readonly GameScenes sceneBefore = HighLogic.LoadedScene;
        private readonly HighLogic fetchBefore = HighLogic.fetch;
        private readonly string saveDir;
        private static int gateCalls;
        private static int gateRefusesFrom;
        private static bool flightStarted;
        private static FakeFlightBeingLeft live;
        private bool waitingAtReturnSave;
        private bool committedAtReturnSave;

        public ReFlyStartWaitingFlightTests()
        {
            Reset();
            HighLogic.fetch = BackgroundRecorderCharacterizationSupport.Alive<HighLogic>();
            ParsekLog.TestSinkForTesting = l => logLines.Add(l);
            ParsekLog.ScreenMessageSinkForTesting = (m, _) => messages.Add(m);
            RecordingSidecarStore.SkipSidecarCurrencyCheckForTesting = true;
            VesselIdTables.ClearForTesting = () => { };
            VesselIdTables.RefillForTesting = why => { };
            saveDir = Path.Combine(Path.GetTempPath(), "parsek_reflywaiting_" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(Path.Combine(saveDir, "Parsek", "Recordings"));
            RecordingPaths.SaveRootOverrideForTesting = saveDir;
            HighLogic.LoadedScene = GameScenes.FLIGHT;
            HighLogic.CurrentGame = SomeGame();
            ParsekSettings.CurrentOverrideForTesting = new ParsekSettings { autoMerge = true };
            ParsekScenario.SetInstanceForTesting(new ParsekScenario { RewindPoints = new List<RewindPoint>() });
            ReFlyReturnSave.SaveGameForTesting = name =>
            {
                waitingAtReturnSave = PendingTreeSlot.HasPendingTree;
                committedAtReturnSave = Committed("a");
                File.WriteAllText(Path.Combine(saveDir, name + ".sfs"), "GAME { before }");
                return name;
            };

            Prefix(typeof(RewindInvoker).GetMethod("EvaluateCanInvoke", S, null,
                new[] { typeof(RewindPoint), typeof(ChildSlot), typeof(string).MakeByRefType() }, null), nameof(Gate));
            Prefix(typeof(RewindInvoker).GetMethods(S).Single(
                m => m.Name == "CopyQuicksaveToSaveRoot" && m.GetParameters().Length == 5), nameof(StagedCopy));
            Prefix(typeof(GamePersistence).GetMethod("LoadGame",
                new[] { typeof(string), typeof(string), typeof(bool), typeof(bool) }), nameof(ParsedGame));
            Prefix(typeof(ParsekFlight).GetMethod("FlightBeingLeft", S), nameof(Live));
            foreach (string capture in new[] { "CaptureLive", "CaptureLiveVessels" })
                Prefix(typeof(PreRewindWorldCapture).GetMethod(capture, S), nameof(SkipVoid));
            Prefix(typeof(FlightDriver).GetMethod("StartAndFocusVessel", new[] { typeof(Game), typeof(int) }),
                nameof(NoteFlightStart));
        }

        public void Dispose()
        {
            harmony.UnpatchAll(harmony.Id);
            Reset();
            HighLogic.fetch = fetchBefore;
            HighLogic.LoadedScene = sceneBefore;
            try { Directory.Delete(saveDir, true); } catch (IOException) { }
        }

        private static void Reset()
        {
            ParsekLog.ResetTestOverrides();
            RecordingStore.ResetForTesting();
            ParsekScenario.ResetInstanceForTesting();
            LedgerOrchestrator.ResetForTesting();
            Ledger.ResetForTesting();
            GameStateStore.ResetForTesting();
            MilestoneStore.ResetForTesting();
            CommittedTreeRestoreAttempt.ResetForTesting();
            RevertDetector.ResetForTesting();
            RewindContext.ResetForTesting();
            RewindInvokeContext.Clear();
            ReFlyReturnSave.ResetForTesting();
            VesselIdTables.ResetForTesting();
            RecordingPaths.SaveRootOverrideForTesting = null;
            ParsekSettings.CurrentOverrideForTesting = null;
            ParsekScenario.SetCachedAutoMergeForTesting(false);
            ParsekScenario.ScheduleActiveTreeRestoreOnFlightReady = ParsekScenario.ActiveTreeRestoreMode.None;
            gateCalls = 0;
            gateRefusesFrom = int.MaxValue;
            flightStarted = false;
            live = null;
        }

        private void Prefix(MethodInfo target, string name)
        {
            Assert.NotNull(target);
            harmony.Patch(target, prefix: new HarmonyMethod(typeof(ReFlyStartWaitingFlightTests).GetMethod(name, S)));
        }

        private static Game SomeGame()
        {
            var game = (Game)FormatterServices.GetUninitializedObject(typeof(Game));
            game.flightState = (FlightState)FormatterServices.GetUninitializedObject(typeof(FlightState));
            game.scenarios = new List<ProtoScenarioModule>();
            return game;
        }

        public static bool Gate(ref bool __result, ref string reason)
        {
            __result = ++gateCalls < gateRefusesFrom;
            reason = __result ? null : "sealed by the saved flight";
            return false;
        }

        public static bool StagedCopy(ref string tempAbsolutePath, ref string tempLoadName)
        {
            tempAbsolutePath = tempLoadName = "Parsek_Rewind_probe";
            return false;
        }

        public static bool ParsedGame(ref Game __result) { __result = SomeGame(); return false; }
        internal static bool Live(ref IFlightBeingLeft __result) { __result = live; return false; }
        public static bool SkipVoid() => false;
        public static bool NoteFlightStart() { flightStarted = true; return false; }

        private static RecordingTree Flight(string id, double startUT, double endUT, TerminalState? terminal)
        {
            var tree = new RecordingTree
            {
                Id = "tree-" + id, TreeName = "Flight " + id,
                RootRecordingId = "rec-" + id, ActiveRecordingId = "rec-" + id,
            };
            var rec = new Recording
            {
                RecordingId = "rec-" + id, TreeId = tree.Id, VesselName = "Ship " + id,
                TerminalStateValue = terminal, ExplicitStartUT = startUT, ExplicitEndUT = endUT,
            };
            rec.Points.Add(new TrajectoryPoint { ut = startUT, bodyName = "Kerbin", altitude = 100 });
            rec.Points.Add(new TrajectoryPoint { ut = endUT, bodyName = "Kerbin", altitude = 500 });
            tree.AddOrReplaceRecording(rec);
            return tree;
        }

        private static bool Committed(string id) => RecordingStore.FindCommittedTreeById("tree-" + id) != null;

        private bool Logged(string tag, params string[] texts) =>
            logLines.Exists(l => l.Contains("[" + tag + "]") && texts.All(l.Contains));

        private static void StartReFlyOfB(bool saveRunningGame = true)
        {
            var slot = new ChildSlot { SlotIndex = 0, OriginChildRecordingId = "rec-b" };
            RewindInvoker.StartInvoke(new RewindPoint
                { RewindPointId = "rp_b", UT = 42.0, ChildSlots = new List<ChildSlot> { slot } }, slot,
                saveRunningGame);
        }

        // The restore half of the rewind point's load: its save holds mission b as the live flight.
        private static bool LoadTheRewindPointOfB()
        {
            var node = new ConfigNode("PARSEK_SCENARIO");
            ConfigNode treeNode = node.AddNode("RECORDING_TREE");
            Flight("b", 10, 42, null).Save(treeNode);
            treeNode.AddValue("isActive", "True");
            return ParsekScenario.TryRestoreActiveTreeNode(node, EarlyLoadKind.ReFlyStart);
        }

        // catches: the load keeping the crashed flight in the slot and skipping the rewind point's
        // mission, so the Re-Fly went on recording in the crashed flight's mission.
        [Theory]
        [InlineData(true)]
        [InlineData(false)] // auto-merge off: the slot's own backstop commits it
        public void AWaitingCrashedFlight_IsSavedFirst_AndTheReFlyGetsItsOwnMission(bool autoMerge)
        {
            ParsekSettings.CurrentOverrideForTesting = new ParsekSettings { autoMerge = autoMerge };
            TreeCommitService.StashPendingTree(Flight("a", 100, 150, TerminalState.Destroyed));

            StartReFlyOfB();

            Assert.True(flightStarted);
            Assert.True(LoadTheRewindPointOfB());
            Assert.Equal("tree-b", PendingTreeSlot.PendingTree?.Id);
            Assert.Equal(PendingTreeState.Limbo, PendingTreeSlot.PendingTreeStateValue);
            Assert.True(Committed("a"));
            Assert.Contains(RewindInvokeContext.CapturedBundle.Trees, t => t.Id == "tree-a");
        }

        // catches: the game the Re-Fly goes back to when it fails still holding the flight undecided.
        [Fact]
        public void TheGameBeforeTheReFly_IsSavedWithTheFlightOnTheTimeline()
        {
            TreeCommitService.StashPendingTree(Flight("a", 100, 150, TerminalState.Destroyed));

            StartReFlyOfB();

            Assert.NotNull(ReFlyReturnSave.FilePath);
            Assert.True(committedAtReturnSave);
            Assert.False(waitingAtReturnSave);
        }

        // The save a deliberate switch makes comes first; the slot's backstop only keeps what it declined.
        [Theory]
        [InlineData(true, "Waiting flight saved before the player goes on")]
        [InlineData(false, "Waiting flight not saved")]
        public void TheFlightScenesOwnSave_IsAskedFirst(bool autoMerge, string expectedLine)
        {
            ParsekSettings.CurrentOverrideForTesting = new ParsekSettings { autoMerge = autoMerge };
            TreeCommitService.StashPendingTree(Flight("a", 100, 150, TerminalState.Destroyed));
            var flow = new ParsekFlightMergeFlow(new FakeMergeFlowHost());

            Assert.True(RewindInvoker.SettleWaitingFlight(
                () => flow.TrySaveWaitingFlight("Re-Fly start", leavesFlightScene: true), "Re-Fly start"));

            Assert.True(Committed("a"));
            Assert.False(PendingTreeSlot.HasPendingTree);
            Assert.True(Logged("Flight", expectedLine, "trigger=Re-Fly start"));
            Assert.Equal(!autoMerge, Logged("RecordingStore", "Pending slot taken over"));
            Assert.True(Logged("Rewind", "the finished flight that waited is settled first", "id=tree-a",
                "onTimeline=True", "stillWaiting=False", "savedInFlight=" + autoMerge));
            Assert.Equal("Flight saved to the timeline.", Assert.Single(messages));
        }

        // catches: a Restart of a Re-Fly going on in the mission of another ship that crashed in
        // the cancelled session.
        [Fact]
        public void ARestart_SettlesTheOtherShipsFlightToo()
        {
            TreeCommitService.StashPendingTree(Flight("a", 100, 150, TerminalState.Destroyed));

            StartReFlyOfB(saveRunningGame: false);

            Assert.True(flightStarted);
            Assert.True(Committed("a"));
            Assert.True(LoadTheRewindPointOfB());
            Assert.Equal("tree-b", PendingTreeSlot.PendingTree?.Id);
        }

        // catches: the newest part of the re-flown mission itself lost with the slot.
        [Fact]
        public void AWaitingFlightOfTheSameMission_IsSavedFirst()
        {
            RecordingTree b = Flight("b", 10, 90, TerminalState.Landed);
            RecordingStore.AddCommittedTreeForTesting(b);
            foreach (Recording r in b.Recordings.Values)
                RecordingStore.AddCommittedInternal(r);
            RecordingTree flownOn = Flight("b", 10, 90, TerminalState.Landed);
            flownOn.AddOrReplaceRecording(new Recording
            {
                RecordingId = "rec-b2", TreeId = "tree-b", VesselName = "Ship b",
                TerminalStateValue = TerminalState.Destroyed, ExplicitStartUT = 100, ExplicitEndUT = 150,
            });
            TreeCommitService.StashPendingTree(flownOn);

            StartReFlyOfB();

            Assert.True(RecordingStore.FindCommittedTreeById("tree-b").Recordings.ContainsKey("rec-b2"));
            Assert.Contains(RewindInvokeContext.CapturedBundle.Trees,
                t => t.Id == "tree-b" && t.Recordings.ContainsKey("rec-b2"));
            Assert.False(PendingTreeSlot.HasPendingTree);
        }

        [Fact]
        public void ARefusedReFly_LeavesTheFlightWaiting()
        {
            gateRefusesFrom = 1;
            TreeCommitService.StashPendingTree(Flight("a", 100, 150, TerminalState.Destroyed));

            StartReFlyOfB();

            Assert.Equal("tree-a", PendingTreeSlot.PendingTree?.Id);
            Assert.False(Committed("a"));
            Assert.False(flightStarted);
        }

        // The saved flight can close the separation: the gate is asked again after it is on the timeline.
        [Fact]
        public void ASeparationTheSavedFlightCloses_IsNotFlown()
        {
            gateRefusesFrom = 2;
            TreeCommitService.StashPendingTree(Flight("a", 100, 150, TerminalState.Destroyed));

            StartReFlyOfB();

            Assert.Equal(2, gateCalls);
            Assert.True(Committed("a"));
            Assert.False(flightStarted);
            Assert.False(RewindInvokeContext.Pending);
            Assert.Null(ReFlyReturnSave.FilePath);
            Assert.True(Logged("Rewind", "precondition failed after dialog confirm", "sealed by the saved flight"));
        }

        private static FakeFlightBeingLeft FlyA() => live = new FakeFlightBeingLeft
        {
            Tree = Flight("a", 100, 150, TerminalState.Orbiting),
            OnSave = t => TreeCommitService.CommitTree(t),
        };

        // catches: the flight being flown replaced by the rewind point's load, launch cost and all.
        [Fact]
        public void TheFlightBeingFlown_IsOnTheTimelineBeforeTheGameIsLeft()
        {
            FlyA();

            StartReFlyOfB();

            Assert.True(flightStarted);
            Assert.Equal(2, gateCalls);
            Assert.True(committedAtReturnSave);
            Assert.Contains(RewindInvokeContext.CapturedBundle.Trees, t => t.Id == "tree-a");
        }

        [Theory]
        [InlineData("stock")]
        [InlineData("gate")]
        public void ARefusedReFly_LeavesTheFlightBeingFlown(string refusedBy)
        {
            FlyA();
            if (refusedBy == "stock") live.StockRefusal = "Cannot switch vessels while in atmosphere";
            else gateRefusesFrom = 1;

            StartReFlyOfB();

            Assert.Empty(live.Calls);
            Assert.False(Committed("a"));
            Assert.False(flightStarted);
            Assert.Null(ReFlyReturnSave.FilePath);
        }

        // catches: the cancelled attempt of a Restart, still live when the next one starts, saved as a flight.
        [Fact]
        public void ARestart_NeverSavesTheLiveAttempt()
        {
            FlyA();

            StartReFlyOfB(saveRunningGame: false);

            Assert.Empty(live.Calls);
            Assert.True(flightStarted);
        }

        [Fact]
        public void AnEmptyFlight_IsDropped_AndTheReFlyStarts()
        {
            FlyA().Empty = true;

            StartReFlyOfB();

            Assert.Equal(1, gateCalls);
            Assert.True(flightStarted);
            Assert.False(Committed("a"));
        }

        [Theory]
        [InlineData(false)]
        [InlineData(true)] // an unfinished flight is not this rule's: the load decides about it
        public void WithNoFinishedFlightWaiting_NothingIsSettled(bool unfinished)
        {
            if (unfinished)
                TreeCommitService.StashPendingTree(Flight("a", 100, 150, null), PendingTreeState.Limbo);

            StartReFlyOfB();

            Assert.Equal(1, gateCalls);
            Assert.True(flightStarted);
            Assert.False(Committed("a"));
            Assert.Equal(unfinished, PendingTreeSlot.HasPendingTree);
        }

        // While a merge journal is live nothing may be committed: the flight stands beside the slot,
        // from which the next Space Center load commits it.
        [Fact]
        public void WhileAMergeJournalIsLive_TheFlightIsParkedBesideTheSlot()
        {
            ParsekScenario.Instance.ActiveMergeJournal = new MergeJournal { JournalId = "j" };
            RecordingTree a = Flight("a", 100, 150, TerminalState.Destroyed);
            TreeCommitService.StashPendingTree(a);

            StartReFlyOfB();

            Assert.False(Committed("a"));
            Assert.Same(a, PendingTreeSlot.SavedPendingTreeDuringActiveRestore);
            Assert.True(LoadTheRewindPointOfB());
            Assert.Equal("tree-b", PendingTreeSlot.PendingTree?.Id);
            Assert.Same(a, PendingTreeSlot.SavedPendingTreeDuringActiveRestore);
        }
    }
}
