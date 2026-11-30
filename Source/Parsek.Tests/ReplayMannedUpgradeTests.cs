using System;
using System.Collections.Generic;
using System.Reflection;
using Xunit;

namespace Parsek.Tests
{
    /// <summary>
    /// REPLAY-MANNED-UPGRADE-LOST (lane RFF-3 on the operator's career): a node first completed
    /// by an uncrewed flight and later again by a crewed one (stock: plain <c>completed</c>,
    /// both kinds) came back after a Rewind-to-Launch between the two flights and a jump
    /// forward past the second with only the first kind (<c>completedUnmanned</c>), because the
    /// rewind save held it complete already and nothing recorded when the second kind came.
    /// The crediting row now carries when each kind was first held, and the replay adds the
    /// kinds its clock has passed, never the ones it has not.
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
        private const double RewindUT = 60248.0;
        private const double Save3UT = 151136.0;
        private const double JumpUT = 151140.0;

        public ReplayMannedUpgradeTests()
        {
            ParsekLog.ResetTestOverrides();
            ParsekLog.SuppressLogging = false;
            ParsekLog.VerboseOverrideForTesting = true;
            ParsekLog.TestSinkForTesting = line => logLines.Add(line);
            KspStatePatcher.SuppressUnityCallsForTesting = true;
            CommittedMilestoneReach.ResetForTesting();
            MilestoneNodeDetails.ResetForTesting();
        }

        public void Dispose()
        {
            MilestoneNodeDetails.ResetForTesting();
            CommittedMilestoneReach.ResetForTesting();
            KspStatePatcher.ResetForTesting();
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
                MilestoneId = "Mun/Flyby",
                MilestoneFundsAwarded = 1000f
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
            double observeClockUT, double kindClockUT)
        {
            int credited = 0, unreached = 0, skipped = 0, seedKept = 0, seedBands = 0;
            KspStatePatcher.PatchProgressNodeTree(tree, module, ReachedField, CompleteField,
                MannedProp, UnmannedProp, "", true,
                ref credited, ref unreached, ref skipped, ref seedKept, ref seedBands,
                null, observeClockUT, kindClockUT);
        }

        private static void Complete(ProgressNode node, double date, bool manned, bool unmanned)
        {
            ReachedField.SetValue(node, true);
            CompleteField.SetValue(node, true);
            AchieveDateField.SetValue(node, date);
            MannedProp.SetValue(node, manned, null);
            UnmannedProp.SetValue(node, unmanned, null);
        }

        // ================================================================
        // The RFF-3 cycle
        // ================================================================

        /// <summary>
        /// Save 3 (both kinds) is read on load; the Rewind-to-Launch save (UT 60248) holds the
        /// node uncrewed only; returns the row as the rewind's load walk left it.
        /// </summary>
        private GameAction LoadSave3ThenRewind(out Tree rewound)
        {
            GameAction row = FlybyRow();
            var save3 = new Tree();
            Complete(save3.MunFlyby, FlybyUT, manned: true, unmanned: true);
            Patch(save3.Root, Walk(row), observeClockUT: Save3UT, kindClockUT: Save3UT);
            Assert.Equal(Save3UT, row.MilestoneMannedUT);
            Assert.Equal(Save3UT, row.MilestoneUnmannedUT);

            rewound = new Tree();
            Complete(rewound.MunFlyby, FlybyUT, manned: false, unmanned: true);
            // The rewind's load walk: the loaded save's own UT, the UT adjustment pending.
            Patch(rewound.Root, Walk(row), observeClockUT: RewindUT, kindClockUT: double.NaN);
            Assert.Equal(FlybyUT, row.MilestoneUnmannedUT); // one kind held: the completion kind
            Assert.Equal(Save3UT, row.MilestoneMannedUT);
            Assert.False(rewound.MunFlyby.IsCompleteManned);
            return row;
        }

        [Fact]
        public void JumpPastTheCrewedFlight_AddsTheCrewedKindToTheRewindSavesNode()
        {
            GameAction row = LoadSave3ThenRewind(out Tree rewound);

            // The forward jump's cutoff walk: its tree is the pre-jump world.
            Patch(rewound.Root, Walk(row), observeClockUT: double.NaN, kindClockUT: JumpUT);

            Assert.True(rewound.MunFlyby.IsCompleteManned);
            Assert.True(rewound.MunFlyby.IsCompleteUnmanned);
            Assert.Equal(FlybyUT, (double)AchieveDateField.GetValue(rewound.MunFlyby));
            Assert.Contains(logLines, l => l.Contains("[KspStatePatcher]")
                && l.Contains("Milestone kinds: 'Mun/Flyby' set manned"));
        }

        [Fact]
        public void JumpShortOfTheCrewedFlight_KeepsTheFirstKindOnly()
        {
            // Mirror direction: a clock between the two flights must not add the second kind.
            GameAction row = LoadSave3ThenRewind(out Tree rewound);

            Patch(rewound.Root, Walk(row), observeClockUT: double.NaN, kindClockUT: 100000.0);

            Assert.False(rewound.MunFlyby.IsCompleteManned);
            Assert.True(rewound.MunFlyby.IsCompleteUnmanned);
        }

        [Fact]
        public void LiveAchievedEvent_RecordsTheExactUpgradeUT()
        {
            GameAction row = FlybyRow();
            var live = new Tree();
            Complete(live.MunFlyby, FlybyUT, manned: false, unmanned: true);
            Assert.True(MilestoneNodeDetails.ObserveAchievedNode(live.MunFlyby, "Mun/Flyby",
                CommittedMilestoneReach.FindCreditingRow(new List<GameAction> { row }, "Mun/Flyby"), FlybyUT));
            Assert.Equal(FlybyUT, row.MilestoneUnmannedUT);
            Assert.True(double.IsNaN(row.MilestoneMannedUT));

            // The crewed flyby: stock adds the kind and fires OnProgressAchieved.
            MannedProp.SetValue(live.MunFlyby, true, null);
            Assert.True(MilestoneNodeDetails.ObserveAchievedNode(live.MunFlyby, "Mun/Flyby",
                CommittedMilestoneReach.FindCreditingRow(new List<GameAction> { row }, "Mun/Flyby"), 70000.0));
            Assert.Equal(70000.0, row.MilestoneMannedUT);
            Assert.Equal(FlybyUT, row.MilestoneUnmannedUT);

            // A later save read (an upper bound) never moves a known UT later.
            Patch(live.Root, Walk(row), observeClockUT: Save3UT, kindClockUT: Save3UT);
            Assert.Equal(70000.0, row.MilestoneMannedUT);
            Assert.Equal(FlybyUT, row.MilestoneUnmannedUT);

            // A rewind between the flights keeps the first kind; past the crewed one adds it.
            var rewound = new Tree();
            Complete(rewound.MunFlyby, FlybyUT, manned: false, unmanned: true);
            Patch(rewound.Root, Walk(row), double.NaN, 69999.0);
            Assert.False(rewound.MunFlyby.IsCompleteManned);
            Patch(rewound.Root, Walk(row), double.NaN, 70000.0);
            Assert.True(rewound.MunFlyby.IsCompleteManned);
        }

        [Fact]
        public void LiveAchievedEvent_WithNoCommittedRow_ChangesNothing()
        {
            var live = new Tree();
            Complete(live.MunFlyby, FlybyUT, manned: true, unmanned: true);
            Assert.False(MilestoneNodeDetails.ObserveAchievedNode(live.MunFlyby, "Mun/Flyby",
                CommittedMilestoneReach.FindCreditingRow(new List<GameAction>(), "Mun/Flyby"), 70000.0));
            Assert.Contains(logLines, l => l.Contains("has no committed ledger row yet"));
        }

        [Fact]
        public void CareerStartReplay_CompletesWithTheKindsHeldAtTheClock()
        {
            GameAction row = FlybyRow();
            row.MilestoneUnmannedUT = FlybyUT;
            row.MilestoneMannedUT = 70000.0;

            var between = new Tree();
            Patch(between.Root, Walk(row), double.NaN, 50000.0);
            Assert.True(between.MunFlyby.IsComplete);
            Assert.True(between.MunFlyby.IsCompleteUnmanned);
            Assert.False(between.MunFlyby.IsCompleteManned);

            var after = new Tree();
            Patch(after.Root, Walk(row), double.NaN, 80000.0);
            Assert.True(after.MunFlyby.IsCompleteUnmanned);
            Assert.True(after.MunFlyby.IsCompleteManned);

            // No trusted clock (a load walk): the completion kind only.
            var unclocked = new Tree();
            Patch(unclocked.Root, Walk(row), double.NaN, double.NaN);
            Assert.True(unclocked.MunFlyby.IsCompleteUnmanned);
            Assert.False(unclocked.MunFlyby.IsCompleteManned);
        }

        [Fact]
        public void Upgrade_NeverClearsAKindTheLoadedSaveHolds()
        {
            GameAction row = FlybyRow();
            row.MilestoneUnmannedUT = FlybyUT;
            var t = new Tree();
            Complete(t.MunFlyby, FlybyUT, manned: true, unmanned: true);

            Assert.False(MilestoneNodeDetails.UpgradeKinds(t.MunFlyby, row, 30000.0, "Mun/Flyby", null));
            Assert.True(t.MunFlyby.IsCompleteManned);
            Assert.True(t.MunFlyby.IsCompleteUnmanned);
        }

        [Fact]
        public void Upgrade_IgnoresANodeCompletedAtAnotherTime()
        {
            GameAction row = FlybyRow();
            row.MilestoneUnmannedUT = FlybyUT;
            row.MilestoneMannedUT = 70000.0;
            var t = new Tree();
            Complete(t.MunFlyby, 90000.0, manned: false, unmanned: true);

            Assert.False(MilestoneNodeDetails.UpgradeKinds(t.MunFlyby, row, JumpUT, "Mun/Flyby", null));
            Assert.False(t.MunFlyby.IsCompleteManned);
        }

        [Fact]
        public void MarkCreditedNodes_UpgradesAnAlreadyCompleteNodeAtItsClock()
        {
            GameAction row = FlybyRow();
            row.MilestoneUnmannedUT = FlybyUT;
            row.MilestoneMannedUT = 70000.0;
            var rows = new Dictionary<string, GameAction> { { "Mun/Flyby", row } };
            var credited = new HashSet<string> { "Mun/Flyby" };

            var early = new Tree();
            Complete(early.MunFlyby, FlybyUT, manned: false, unmanned: true);
            var counts = new CommittedMilestoneReach.ReachCounts();
            CommittedMilestoneReach.MarkCreditedNodes(early.Root, credited, ReachedField, CompleteField,
                "", ref counts, new List<string>(), rows, 65000.0);
            Assert.False(early.MunFlyby.IsCompleteManned);

            counts = new CommittedMilestoneReach.ReachCounts();
            CommittedMilestoneReach.MarkCreditedNodes(early.Root, credited, ReachedField, CompleteField,
                "", ref counts, new List<string>(), rows, 75000.0);
            Assert.True(early.MunFlyby.IsCompleteManned);
            Assert.Equal(1, counts.AlreadyComplete);
        }

        // ================================================================
        // Clocks and encoding
        // ================================================================

        [Fact]
        public void ResolvePatchClocks_CutoffLoadLiveAndPendingAdjustment()
        {
            Func<double> live = () => 5000.0;

            KspStatePatcher.ResolveMilestonePatchClocks(JumpUT, false, false, double.NaN, live,
                out double kind, out double observe);
            Assert.Equal(JumpUT, kind);
            Assert.True(double.IsNaN(observe)); // a cutoff walk's tree predates the jump

            KspStatePatcher.ResolveMilestonePatchClocks(null, true, false, RewindUT, live, out kind, out observe);
            Assert.Equal(RewindUT, kind);
            Assert.Equal(RewindUT, observe);

            KspStatePatcher.ResolveMilestonePatchClocks(null, true, true, RewindUT, live, out kind, out observe);
            Assert.True(double.IsNaN(kind));
            Assert.Equal(RewindUT, observe);

            KspStatePatcher.ResolveMilestonePatchClocks(null, false, false, double.NaN, live, out kind, out observe);
            Assert.Equal(5000.0, kind);
            Assert.Equal(5000.0, observe);

            KspStatePatcher.ResolveMilestonePatchClocks(null, true, false, double.NaN, live, out kind, out observe);
            Assert.True(double.IsNaN(kind));
            Assert.True(double.IsNaN(observe));
        }

        [Fact]
        public void GameAction_KindUTs_RoundTripAndAreAbsentWhenUnknown()
        {
            GameAction row = FlybyRow();
            row.MilestoneUnmannedUT = FlybyUT;
            row.MilestoneMannedUT = 148216.97496320013;
            var parent = new ConfigNode("LEDGER");
            row.SerializeInto(parent);
            GameAction back = GameAction.DeserializeFrom(parent.GetNode("GAME_ACTION"));
            Assert.Equal(FlybyUT, back.MilestoneUnmannedUT);
            Assert.Equal(148216.97496320013, back.MilestoneMannedUT);

            var olderParent = new ConfigNode("LEDGER");
            FlybyRow().SerializeInto(olderParent);
            ConfigNode older = olderParent.GetNode("GAME_ACTION");
            Assert.False(older.HasValue(GameAction.MilestoneMannedUTKey));
            Assert.False(older.HasValue(GameAction.MilestoneUnmannedUTKey));
            GameAction olderBack = GameAction.DeserializeFrom(older);
            Assert.True(double.IsNaN(olderBack.MilestoneMannedUT));
            Assert.True(double.IsNaN(olderBack.MilestoneUnmannedUT));
        }
    }
}
