using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using Xunit;

namespace Parsek.Tests
{
    /// <summary>
    /// REPLAY-MANNED-UPGRADE-LOST (lane RFF-3 on the operator's career): a node first completed
    /// by an uncrewed flight and later again by a crewed one came back after a Rewind-to-Launch
    /// between the two and a jump forward past the second with only the first kind. Stock's
    /// <c>CrewSensitiveComplete</c> now stages a <see cref="GameStateEventType.MilestoneKindAdded"/>
    /// event per kind it turns on (tagged to the live recording like every flight event), a
    /// committed one becomes a <see cref="GameActionType.MilestoneKindAchieved"/> row, and the
    /// replay adds the kinds the walk's rows give. A discarded, superseded or suppressed
    /// flight leaves no kind. A row an older build captured is read once from a cold-loaded
    /// save.
    /// </summary>
    [Collection("Sequential")]
    public class ReplayMannedUpgradeTests : IDisposable
    {
        private readonly List<string> logLines = new List<string>();

        private static readonly FieldInfo ReachedField =
            typeof(ProgressNode).GetField("reached", BindingFlags.NonPublic | BindingFlags.Instance);
        private static readonly FieldInfo CompleteField =
            typeof(ProgressNode).GetField("complete", BindingFlags.NonPublic | BindingFlags.Instance);
        private static readonly FieldInfo AchieveDateField =
            typeof(ProgressNode).GetField("AchieveDate", BindingFlags.NonPublic | BindingFlags.Instance);
        private static readonly PropertyInfo MannedProp =
            typeof(ProgressNode).GetProperty("IsCompleteManned", BindingFlags.Public | BindingFlags.Instance);
        private static readonly PropertyInfo UnmannedProp =
            typeof(ProgressNode).GetProperty("IsCompleteUnmanned", BindingFlags.Public | BindingFlags.Instance);

        private const double FlybyUT = 20840.458032261329;
        private const double CrewedUT = 70000.0;
        private const double Save3UT = 151136.0;
        private const double JumpUT = 151140.0;
        private const string Flyby = "Mun/Flyby";

        public ReplayMannedUpgradeTests()
        {
            ParsekLog.ResetTestOverrides();
            ParsekLog.SuppressLogging = false;
            ParsekLog.VerboseOverrideForTesting = true;
            ParsekLog.TestSinkForTesting = line => logLines.Add(line);
            GameStateRecorder.ResetForTesting();
            RecordingStore.SuppressLogging = true;
            KspStatePatcher.SuppressUnityCallsForTesting = true;
            KspStatePatcher.LegacyKindReadArmed = false;
            GameStateStore.SuppressLogging = true;
            GameStateStore.ResetForTesting();
            LedgerOrchestrator.ResetForTesting();
            RecordingStore.ResetForTesting();
            CommittedMilestoneReach.ResetForTesting();
            MilestoneNodeDetails.ResetForTesting();
            CameraDroneIdentity.ResetForTesting();
            FarWatchAwardScope.Clear();
        }

        public void Dispose()
        {
            FarWatchAwardScope.Clear();
            CameraDroneIdentity.ResetForTesting();
            MilestoneNodeDetails.ResetForTesting();
            CommittedMilestoneReach.ResetForTesting();
            GameStateRecorder.ResetForTesting();
            RecordingStore.ResetForTesting();
            LedgerOrchestrator.ResetForTesting();
            KspStatePatcher.LegacyKindReadArmed = false;
            KspStatePatcher.ResetForTesting();
            RecordingStore.SuppressLogging = false;
            GameStateStore.ResetForTesting();
            ParsekLog.ResetTestOverrides();
            ParsekLog.SuppressLogging = true;
        }

        // ================================================================
        // Helpers
        // ================================================================

        private sealed class Tree
        {
            internal readonly ProgressTree Root = new ProgressTree();
            internal readonly ProgressNode Mun = new ProgressNode("Mun", false);
            internal readonly ProgressNode MunFlyby = new ProgressNode("Flyby", false);

            internal Tree()
            {
                Mun.Subtree.AddNode(MunFlyby);
                Root.AddNode(Mun);
            }
        }

        private static GameAction FlybyRow()
        {
            return new GameAction
            {
                ActionId = "act-mun-flyby",
                Type = GameActionType.MilestoneAchievement,
                UT = FlybyUT,
                RecordingId = "rec-probe",
                MilestoneId = Flyby,
                MilestoneFundsAwarded = 1000f
            };
        }

        private static GameAction KindRow(string kind, double ut, string recordingId)
        {
            return new GameAction
            {
                Type = GameActionType.MilestoneKindAchieved,
                UT = ut,
                RecordingId = recordingId,
                MilestoneId = Flyby,
                MilestoneKind = kind
            };
        }

        private static MilestonesModule Walk(params GameAction[] rows)
        {
            var module = new MilestonesModule();
            module.SetPreLedgerProgressSeed(PreLedgerProgressSeed.CreateCaptured(null, null));
            module.Reset();
            foreach (GameAction row in rows)
                module.ProcessAction(row);
            return module;
        }

        private static void Patch(ProgressTree tree, MilestonesModule module,
            double legacyObserveUT, double kindClockUT)
        {
            int credited = 0, unreached = 0, skipped = 0, seedKept = 0, seedBands = 0;
            KspStatePatcher.PatchProgressNodeTree(tree, module, ReachedField, CompleteField,
                MannedProp, UnmannedProp, "", true,
                ref credited, ref unreached, ref skipped, ref seedKept, ref seedBands,
                null, legacyObserveUT, kindClockUT);
        }

        private static void Complete(ProgressNode node, double date, bool manned, bool unmanned)
        {
            ReachedField.SetValue(node, true);
            CompleteField.SetValue(node, true);
            AchieveDateField.SetValue(node, date);
            MannedProp.SetValue(node, manned, null);
            UnmannedProp.SetValue(node, unmanned, null);
        }

        /// <summary>The rewind save's node: completed by the probe flyby, uncrewed only.</summary>
        private static Tree RewindSaveTree()
        {
            var t = new Tree();
            Complete(t.MunFlyby, FlybyUT, manned: false, unmanned: true);
            return t;
        }

        private static void FlyKsc()
        {
            GameStateRecorder.TagResolverForTesting = () => "";
            GameStateRecorder.HasLiveRecorderProviderForTesting = () => false;
        }

        private static void FlyRecording(string recordingId)
        {
            GameStateRecorder.TagResolverForTesting = () => recordingId;
            GameStateRecorder.HasLiveRecorderProviderForTesting = () => true;
        }

        private static List<GameStateEvent> KindEvents()
        {
            return GameStateStore.Events.Where(e => e.eventType == GameStateEventType.MilestoneKindAdded).ToList();
        }

        // ================================================================
        // Capture: the handler and its guards
        // ================================================================

        [Fact]
        public void OnProgressComplete_EmitsTheHeldFirstCompletionKind()
        {
            // The live handler is an instance method on a MonoBehaviour-bound recorder, so the
            // wiring is pinned by its source: the first completion's kind row exists only
            // because OnProgressComplete consumes the kind CrewSensitiveComplete held.
            string path = System.IO.Path.Combine(AppDomain.CurrentDomain.BaseDirectory,
                "..", "..", "..", "..", "..", "Source", "Parsek", "GameActions", "GameStateRecorder.Handlers.cs");
            string src = System.IO.File.ReadAllText(path);
            int start = src.IndexOf("private void OnProgressComplete(ProgressNode node)", StringComparison.Ordinal);
            Assert.True(start >= 0, "OnProgressComplete not found");
            int end = src.IndexOf("/// <summary>", start, StringComparison.Ordinal);
            string body = src.Substring(start, end - start);
            Assert.Contains("ConsumeHeldCompletionKind(node);", body);
        }

        [Fact]
        public void KindTurnedOn_InFlight_IsStagedOnTheLiveRecordingNotWrittenToTheLedger()
        {
            LedgerOrchestrator.Initialize();
            FlyRecording("rec-crewed");

            int emitted = GameStateRecorder.RegisterMilestoneKindChange(Flyby,
                mannedBefore: false, unmannedBefore: true, mannedAfter: true, unmannedAfter: true, ut: CrewedUT);

            Assert.Equal(1, emitted);
            GameStateEvent evt = Assert.Single(KindEvents());
            Assert.Equal(Flyby, evt.key);
            Assert.Equal("kind=manned", evt.detail);
            Assert.Equal("rec-crewed", evt.recordingId);
            Assert.Equal(CrewedUT, evt.ut);
            Assert.DoesNotContain(Ledger.Actions, a => a.Type == GameActionType.MilestoneKindAchieved);
            Assert.Contains(logLines, l => l.Contains("[GameStateRecorder]")
                && l.Contains("MilestoneKindAdded 'Mun/Flyby' kind=manned"));
        }

        [Fact]
        public void KindTurnedOn_AtKsc_IsWrittenToTheLedgerAtOnce()
        {
            LedgerOrchestrator.Initialize();
            FlyKsc();

            GameStateRecorder.RegisterMilestoneKindChange(Flyby, false, false, false, true, FlybyUT);

            GameAction row = Assert.Single(Ledger.Actions, a => a.Type == GameActionType.MilestoneKindAchieved);
            Assert.Equal(Flyby, row.MilestoneId);
            Assert.Equal("unmanned", row.MilestoneKind);
            Assert.Equal(FlybyUT, row.UT);
        }

        [Fact]
        public void KindCapture_Guards_ReplayEmptyIdAndNoChange()
        {
            FlyKsc();
            GameStateRecorder.IsReplayingActions = true;
            try
            {
                Assert.Equal(0, GameStateRecorder.RegisterMilestoneKindChange(Flyby, false, false, true, false, 1.0));
            }
            finally
            {
                GameStateRecorder.IsReplayingActions = false;
            }
            Assert.Contains(logLines, l => l.Contains("MilestoneKindAdded 'Mun/Flyby' suppressed during action replay"));
            Assert.Equal(0, GameStateRecorder.RegisterMilestoneKindChange("", false, false, true, false, 1.0));
            Assert.Equal(0, GameStateRecorder.RegisterMilestoneKindChange(Flyby, true, false, true, false, 1.0));
            Assert.Empty(KindEvents());

            // The node-level entry: a kind already held is no change; a turned-on kind emits.
            var node = new ProgressNode("FirstLaunch", false);
            MannedProp.SetValue(node, true, null);
            GameStateRecorder.OnMilestoneKindsChanged(node, mannedBefore: true, unmannedBefore: false,
                wasComplete: true, ut: 2.0);
            Assert.Empty(KindEvents());
            // A node that was not complete before the call is held, not emitted: stock runs
            // CrewSensitiveComplete on nodes it never completes (lane SE-1 read 48 such rows),
            // and a node that does complete emits its first kind from OnProgressComplete.
            GameStateRecorder.OnMilestoneKindsChanged(node, mannedBefore: false, unmannedBefore: false,
                wasComplete: false, ut: 3.0);
            Assert.Empty(KindEvents());
            Assert.Contains(logLines, l => l.Contains("MilestoneKindAdded held: stock set a crew kind on a node that was not complete"));
            // Another node completes: the held kind is dropped, nothing emitted.
            Assert.Equal(0, GameStateRecorder.ConsumeHeldCompletionKind(new ProgressNode("Other", false)));
            Assert.Empty(KindEvents());
            Assert.Equal(0, GameStateRecorder.ConsumeHeldCompletionKind(node));
            // The same achievement completes the held node: its first kind becomes a row at the held UT.
            GameStateRecorder.OnMilestoneKindsChanged(node, mannedBefore: false, unmannedBefore: false,
                wasComplete: false, ut: 2.5);
            Assert.Equal(1, GameStateRecorder.ConsumeHeldCompletionKind(node));
            var first = Assert.Single(KindEvents());
            Assert.Equal(2.5, first.ut);
            Assert.Equal(0, GameStateRecorder.ConsumeHeldCompletionKind(node));
            GameStateStore.ResetForTesting();
            GameStateRecorder.OnMilestoneKindsChanged(node, mannedBefore: false, unmannedBefore: false,
                wasComplete: true, ut: 3.0);
            Assert.Equal("FirstLaunch", Assert.Single(KindEvents()).key);
        }

        [Fact]
        public void KindEvent_ConvertsToAKindRow_AndAMalformedOneToNothing()
        {
            var evt = GameStateRecorder.BuildMilestoneKindEvent(CrewedUT, Flyby, MilestoneNodeDetails.Manned);
            Assert.Equal(28, (int)evt.eventType);
            GameAction row = GameStateEventConverter.ConvertEvent(evt, "rec-crewed");
            Assert.Equal(GameActionType.MilestoneKindAchieved, row.Type);
            Assert.Equal(43, (int)row.Type);
            Assert.Equal(Flyby, row.MilestoneId);
            Assert.Equal("manned", row.MilestoneKind);
            Assert.Equal("rec-crewed", row.RecordingId);
            Assert.Equal(CrewedUT, row.UT);

            Assert.Null(GameStateEventConverter.ConvertEvent(
                GameStateRecorder.BuildMilestoneKindEvent(1.0, Flyby, "both"), null));
            Assert.Contains(logLines, l => l.Contains("is not a milestone kind - skipping"));
        }

        // ================================================================
        // Replay: the walk's kind rows
        // ================================================================

        [Fact]
        public void JumpPastTheCrewedFlight_AddsTheCrewedKindToTheRewindSavesNode()
        {
            Tree rewound = RewindSaveTree();
            Patch(rewound.Root, Walk(FlybyRow(), KindRow("unmanned", FlybyUT, "rec-probe"),
                KindRow("manned", CrewedUT, "rec-crewed")), double.NaN, JumpUT);

            Assert.True(rewound.MunFlyby.IsCompleteManned);
            Assert.True(rewound.MunFlyby.IsCompleteUnmanned);
            Assert.Equal(FlybyUT, (double)AchieveDateField.GetValue(rewound.MunFlyby));
            Assert.Contains(logLines, l => l.Contains("[KspStatePatcher]")
                && l.Contains("Milestone kinds: 'Mun/Flyby' set manned"));
        }

        [Fact]
        public void JumpShortOfTheCrewedFlight_KeepsTheFirstKindOnly()
        {
            // Mirror direction: a walk to between the two flights has not reached the crewed
            // flight's row, so the node keeps the rewind save's kind.
            Tree rewound = RewindSaveTree();
            Patch(rewound.Root, Walk(FlybyRow(), KindRow("unmanned", FlybyUT, "rec-probe")),
                double.NaN, 65000.0);

            Assert.False(rewound.MunFlyby.IsCompleteManned);
            Assert.True(rewound.MunFlyby.IsCompleteUnmanned);
        }

        [Fact]
        public void CareerStartReplay_CompletesWithTheKindsTheWalkHolds()
        {
            var between = new Tree();
            Patch(between.Root, Walk(FlybyRow(), KindRow("unmanned", FlybyUT, "rec-probe")), double.NaN, 50000.0);
            Assert.True(between.MunFlyby.IsComplete);
            Assert.True(between.MunFlyby.IsCompleteUnmanned);
            Assert.False(between.MunFlyby.IsCompleteManned);

            var after = new Tree();
            Patch(after.Root, Walk(FlybyRow(), KindRow("unmanned", FlybyUT, "rec-probe"),
                KindRow("manned", CrewedUT, "rec-crewed")), double.NaN, 80000.0);
            Assert.True(after.MunFlyby.IsCompleteUnmanned);
            Assert.True(after.MunFlyby.IsCompleteManned);
        }

        [Fact]
        public void Upgrade_NeverClearsAKind_AndIgnoresANodeCompletedAtAnotherTime()
        {
            var both = new Tree();
            Complete(both.MunFlyby, FlybyUT, manned: true, unmanned: true);
            Patch(both.Root, Walk(FlybyRow(), KindRow("unmanned", FlybyUT, "rec-probe")), double.NaN, 30000.0);
            Assert.True(both.MunFlyby.IsCompleteManned);

            var other = new Tree();
            Complete(other.MunFlyby, 90000.0, manned: false, unmanned: true);
            Assert.False(MilestoneNodeDetails.UpgradeKinds(other.MunFlyby, FlybyRow(),
                MilestoneNodeDetails.AddKind(MilestoneNodeDetails.NodeKinds.None, "manned", CrewedUT), Flyby, null));
            Assert.False(other.MunFlyby.IsCompleteManned);
        }

        // ================================================================
        // Review cases: discard, supersede, Discard Re-fly
        // ================================================================

        [Fact]
        public void Case1_DiscardedCrewedFlight_LeavesNoKind()
        {
            // Probe flyby committed (row R); a crewed flyby later stages its kind on its own
            // recording; the merge dialog's Discard purges that recording's events.
            LedgerOrchestrator.Initialize();
            FlyRecording("rec-crewed");
            GameStateRecorder.RegisterMilestoneKindChange(Flyby, false, true, true, true, CrewedUT);
            Assert.Single(KindEvents());

            GameStateStore.PurgeEventsForRecordings(new[] { "rec-crewed" }, "test discard");

            Assert.Empty(KindEvents());
            List<GameAction> committed = GameStateEventConverter.ConvertEvents(
                GameStateStore.Events, "rec-crewed", 0.0, 1e9);
            Assert.DoesNotContain(committed, a => a.Type == GameActionType.MilestoneKindAchieved);
            Assert.DoesNotContain(Ledger.Actions, a => a.Type == GameActionType.MilestoneKindAchieved);

            // Warp past the discarded flight's UT: the replay adds nothing.
            Tree rewound = RewindSaveTree();
            Patch(rewound.Root, Walk(FlybyRow(), KindRow("unmanned", FlybyUT, "rec-probe")), double.NaN, JumpUT);
            Assert.False(rewound.MunFlyby.IsCompleteManned);
        }

        [Fact]
        public void Case1_CommittedCrewedFlight_ConvertsItsStagedKind()
        {
            // The positive half of case 1: the same staged event becomes a row at the commit.
            FlyRecording("rec-crewed");
            GameStateRecorder.RegisterMilestoneKindChange(Flyby, false, true, true, true, CrewedUT);

            List<GameAction> committed = GameStateEventConverter.ConvertEvents(
                GameStateStore.Events, "rec-crewed", 0.0, 1e9);

            GameAction row = Assert.Single(committed, a => a.Type == GameActionType.MilestoneKindAchieved);
            Assert.Equal("rec-crewed", row.RecordingId);
            Assert.Equal("manned", row.MilestoneKind);
        }

        [Fact]
        public void Case2_SupersededCrewedFlight_KindRowIsRetiredAndNeverBlocks()
        {
            GameAction kind = KindRow("manned", CrewedUT, "rec-crewed");
            Assert.True(TombstoneEligibility.IsSupersedeTombstoneEligible(kind));
            Assert.False(SupersedeCommit.IsWorldStateChangingRecordingAction(kind, new List<GameAction>()));
            Assert.False(LedgerOrchestrator.IsResourceImpactingAction(GameActionType.MilestoneKindAchieved));
        }

        [Fact]
        public void Case2_DuringAReFlySession_TheSuppressedFlightsKindIsNotAdded()
        {
            Tree rewound = RewindSaveTree();
            CommittedMilestoneReach.ProgressTreeProviderForTesting = () => rewound.Root;
            CommittedMilestoneReach.SeedRecordCountsProviderForTesting = () => new Dictionary<string, int>();
            var rows = new List<GameAction>
            {
                FlybyRow(),
                KindRow("unmanned", FlybyUT, "rec-probe"),
                KindRow("manned", CrewedUT, "rec-crewed"),
            };

            CommittedMilestoneReach.SuppressedRecordingIdsProviderForTesting =
                () => new HashSet<string> { "rec-crewed" };
            CommittedMilestoneReach.Apply(rows, JumpUT, "test-refly");
            Assert.False(rewound.MunFlyby.IsCompleteManned);

            CommittedMilestoneReach.SuppressedRecordingIdsProviderForTesting = () => new HashSet<string>();
            CommittedMilestoneReach.Apply(rows, JumpUT, "test-no-refly");
            Assert.True(rewound.MunFlyby.IsCompleteManned);
        }

        [Fact]
        public void Case3_DiscardReFly_PurgesTheAttemptsStagedKind()
        {
            // A crewed achievement inside a Re-Fly attempt stays staged on the attempt's
            // recording; Discard Re-fly purges the attempt's events
            // (MergeDialog.ReFlyDiscard -> GameStateStore.PurgeEventsForRecordings).
            FlyRecording("rec-attempt");
            GameStateRecorder.RegisterMilestoneKindChange(Flyby, false, true, true, true, CrewedUT);
            Assert.Equal("rec-attempt", Assert.Single(KindEvents()).recordingId);

            GameStateStore.PurgeEventsForRecordings(new[] { "rec-attempt" }, "test discard re-fly");

            Assert.Empty(KindEvents());
            Tree rewound = RewindSaveTree();
            Patch(rewound.Root, Walk(FlybyRow(), KindRow("unmanned", FlybyUT, "rec-probe")), double.NaN, JumpUT);
            Assert.False(rewound.MunFlyby.IsCompleteManned);
        }

        // ================================================================
        // Legacy rows (an older build's save): one read at a cold load
        // ================================================================

        [Theory]
        // armed, onLoad, uncommittedTree, pendingTree, reFly, expected
        [InlineData(true, true, false, false, false, true)]
        [InlineData(false, true, false, false, false, false)]
        [InlineData(true, false, false, false, false, false)]
        [InlineData(true, true, true, false, false, false)]
        [InlineData(true, true, false, true, false, false)]
        [InlineData(true, true, false, false, true, false)]
        public void ShouldReadLegacyKinds_TruthTable(bool armed, bool onLoad, bool uncommitted,
            bool pending, bool reFly, bool expected)
        {
            Assert.Equal(expected, KspStatePatcher.ShouldReadLegacyKinds(armed, onLoad, uncommitted, pending, reFly));
        }

        [Fact]
        public void LegacyRow_ReadOnceAtTheColdLoad_ThenTheJumpAddsTheCrewedKind()
        {
            GameAction row = FlybyRow();
            var save3 = new Tree();
            Complete(save3.MunFlyby, FlybyUT, manned: true, unmanned: true);
            Patch(save3.Root, Walk(row), legacyObserveUT: Save3UT, kindClockUT: Save3UT);
            Assert.Equal(Save3UT, row.MilestoneMannedUT);
            Assert.Equal(Save3UT, row.MilestoneUnmannedUT);

            // The rewind's load is not a cold load: nothing is read from the rewind save.
            Tree rewound = RewindSaveTree();
            Patch(rewound.Root, Walk(row), double.NaN, double.NaN);
            Assert.Equal(Save3UT, row.MilestoneMannedUT);
            Assert.False(rewound.MunFlyby.IsCompleteManned);

            Patch(rewound.Root, Walk(row), double.NaN, 100000.0);
            Assert.False(rewound.MunFlyby.IsCompleteManned);
            Patch(rewound.Root, Walk(row), double.NaN, JumpUT);
            Assert.True(rewound.MunFlyby.IsCompleteManned);
        }

        [Fact]
        public void LegacyRead_SkipsAMilestoneWithKindRows_AndARowAlreadyRead()
        {
            GameAction row = FlybyRow();
            var t = new Tree();
            Complete(t.MunFlyby, FlybyUT, manned: true, unmanned: true);
            Patch(t.Root, Walk(row, KindRow("unmanned", FlybyUT, "rec-probe")), Save3UT, Save3UT);
            Assert.True(double.IsNaN(row.MilestoneMannedUT));
            Assert.True(double.IsNaN(row.MilestoneUnmannedUT));

            row.MilestoneUnmannedUT = FlybyUT;
            Patch(t.Root, Walk(row), Save3UT, Save3UT);
            Assert.True(double.IsNaN(row.MilestoneMannedUT));
        }

        // ================================================================
        // Clocks, encoding and the type's registrations
        // ================================================================

        [Fact]
        public void ResolvePatchClocks_CutoffLoadLiveAndPendingAdjustment()
        {
            Func<double> live = () => 5000.0;

            KspStatePatcher.ResolveMilestonePatchClocks(JumpUT, false, false, double.NaN, live,
                out double kind, out double observe);
            Assert.Equal(JumpUT, kind);
            Assert.True(double.IsNaN(observe));

            KspStatePatcher.ResolveMilestonePatchClocks(null, true, false, 60248.0, live, out kind, out observe);
            Assert.Equal(60248.0, kind);
            Assert.Equal(60248.0, observe);

            KspStatePatcher.ResolveMilestonePatchClocks(null, true, true, 60248.0, live, out kind, out observe);
            Assert.True(double.IsNaN(kind));
            Assert.Equal(60248.0, observe);

            // The live clock never makes the live tree evidence.
            KspStatePatcher.ResolveMilestonePatchClocks(null, false, false, double.NaN, live, out kind, out observe);
            Assert.Equal(5000.0, kind);
            Assert.True(double.IsNaN(observe));
        }

        [Fact]
        public void KindRow_RoundTrips_AndShowsNoTimelineEntryOrUnknownTypeWarn()
        {
            GameAction row = KindRow("manned", CrewedUT, "rec-crewed");
            var parent = new ConfigNode("LEDGER");
            row.SerializeInto(parent);
            GameAction back = GameAction.DeserializeFrom(parent.GetNode("GAME_ACTION"));
            Assert.Equal(GameActionType.MilestoneKindAchieved, back.Type);
            Assert.Equal(Flyby, back.MilestoneId);
            Assert.Equal("manned", back.MilestoneKind);
            Assert.Equal("rec-crewed", back.RecordingId);

            Assert.Equal("Milestone manned: Mun/Flyby", GameActionDisplay.GetDescription(row, null));
            Assert.Equal("Milestone manned: Mun/Flyby", GameStateEventDisplay.GetDisplayDescription(
                GameStateRecorder.BuildMilestoneKindEvent(CrewedUT, Flyby, "manned")));
            TimelineEntryDisplay.MapGameActionType(GameActionType.MilestoneKindAchieved);
            Assert.DoesNotContain(logLines, l => l.Contains("Unknown GameActionType"));
            Assert.NotEqual(
                LedgerOrchestrator.GetActionKey(KindRow("manned", CrewedUT, null)),
                LedgerOrchestrator.GetActionKey(KindRow("unmanned", CrewedUT, null)));
        }
    }
}
