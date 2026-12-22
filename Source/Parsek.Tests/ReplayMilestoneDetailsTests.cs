using System;
using System.Collections.Generic;
using System.Globalization;
using System.Reflection;
using System.Runtime.Serialization;
using Xunit;

namespace Parsek.Tests
{
    /// <summary>
    /// REPLAY-MILESTONE-DETAILS-LOST (lane RFF-1 on the operator's career): a rewind to the
    /// start of the game followed by a fast-forward back to the same date wrote every replayed
    /// progress node with <c>completed = 0</c>, an empty crew and vessel, and a plain
    /// <c>completed</c> where stock had <c>completedManned</c>. The patch now writes the
    /// crediting ledger row's UT as the achieve date, the earliest child date on a body node
    /// it reaches, the last crediting row's UT on a record band it rebuilds, and the stock
    /// details (manned flags, vessel, crew) it read onto the row while the node was live.
    /// </summary>
    [Collection("Sequential")]
    public class ReplayMilestoneDetailsTests : IDisposable
    {
        private readonly List<string> logLines = new List<string>();
        private readonly Dictionary<string, ProtoCrewMember> roster =
            new Dictionary<string, ProtoCrewMember>(StringComparer.Ordinal);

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

        public ReplayMilestoneDetailsTests()
        {
            ParsekLog.ResetTestOverrides();
            ParsekLog.SuppressLogging = false;
            ParsekLog.VerboseOverrideForTesting = true;
            ParsekLog.TestSinkForTesting = line => logLines.Add(line);
            KspStatePatcher.SuppressUnityCallsForTesting = true;
            CommittedMilestoneReach.ResetForTesting();
            MilestoneNodeDetails.ResetForTesting();
            MilestoneNodeDetails.CrewLookupForTesting = name =>
                roster.TryGetValue(name, out ProtoCrewMember member) ? member : null;
            roster["Jebediah Kerman"] = Kerbal("Jebediah Kerman");
            roster["Valentina Kerman"] = Kerbal("Valentina Kerman");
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

        /// <summary>A one-shot node with stock's vessel and crew references (as CelestialBodyOrbit has).</summary>
        private class CrewedNode : ProgressNode
        {
            internal KSPAchievements.VesselRef firstVessel = new KSPAchievements.VesselRef();
            internal KSPAchievements.CrewRef firstCrew = new KSPAchievements.CrewRef();
            internal CrewedNode(string id) : base(id, false) { }
        }

        private static ProtoCrewMember Kerbal(string name)
        {
            var member = (ProtoCrewMember)FormatterServices.GetUninitializedObject(typeof(ProtoCrewMember));
            typeof(ProtoCrewMember).GetField("_name", BindingFlags.NonPublic | BindingFlags.Instance)
                .SetValue(member, name);
            return member;
        }

        private sealed class Tree
        {
            internal readonly ProgressTree Root = new ProgressTree();
            internal readonly ProgressNode FirstLaunch = new ProgressNode("FirstLaunch", false);
            internal readonly ProgressNode Kerbin = new ProgressNode("Kerbin", false);
            internal readonly CrewedNode KerbinOrbit = new CrewedNode("Orbit");
            internal readonly CrewedNode KerbinLanding = new CrewedNode("Landing");
            internal readonly ProgressNode KerbinSplashdown = new ProgressNode("Splashdown", false);

            internal Tree()
            {
                Root.AddNode(FirstLaunch);
                Kerbin.Subtree.AddNode(KerbinOrbit);
                Kerbin.Subtree.AddNode(KerbinLanding);
                Kerbin.Subtree.AddNode(KerbinSplashdown);
                Root.AddNode(Kerbin);
            }
        }

        private static GameAction Row(string id, double ut)
        {
            return new GameAction
            {
                ActionId = "act-" + id,
                Type = GameActionType.MilestoneAchievement,
                UT = ut,
                RecordingId = "rec-" + id,
                MilestoneId = id,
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

        private static void Patch(ProgressTree tree, MilestonesModule module)
        {
            int credited = 0, unreached = 0, skipped = 0, seedKept = 0, seedBands = 0;
            KspStatePatcher.PatchProgressNodeTree(tree, module, ReachedField, CompleteField,
                MannedProp, UnmannedProp, "", true,
                ref credited, ref unreached, ref skipped, ref seedKept, ref seedBands);
        }

        private static double Date(ProgressNode node) => (double)AchieveDateField.GetValue(node);

        private static void Complete(ProgressNode node, double date, bool manned, bool unmanned)
        {
            ReachedField.SetValue(node, true);
            CompleteField.SetValue(node, true);
            AchieveDateField.SetValue(node, date);
            MannedProp.SetValue(node, manned, null);
            UnmannedProp.SetValue(node, unmanned, null);
        }

        private static void SetVessel(CrewedNode node, string name, string flag, params ProtoCrewMember[] crew)
        {
            node.firstVessel = new KSPAchievements.VesselRef { Name = name, FlagURL = flag };
            node.firstCrew = new KSPAchievements.CrewRef { Crews = new List<ProtoCrewMember>(crew) };
        }

        private static string CrewNames(CrewedNode node)
        {
            var names = new List<string>();
            foreach (ProtoCrewMember member in node.firstCrew.Crews)
                names.Add(member.name);
            return string.Join(", ", names.ToArray());
        }

        // ================================================================
        // Replay restores the date
        // ================================================================

        [Fact]
        public void Patch_ReplayedNode_GetsItsCreditingRowsDate()
        {
            // The rewind's fresh tree: nothing reached. The fast-forward walk credits the rows.
            var t = new Tree();
            var module = Walk(Row("FirstLaunch", 307.26000000001051),
                Row("Kerbin/Splashdown", 550.95465087881087),
                Row("Kerbin/Orbit", 2414.8622900379974));

            Patch(t.Root, module);

            Assert.True(t.FirstLaunch.IsComplete);
            Assert.Equal(307.26000000001051, Date(t.FirstLaunch));
            Assert.Equal(550.95465087881087, Date(t.KerbinSplashdown));
            Assert.Equal(2414.8622900379974, Date(t.KerbinOrbit));
            // A row with no read details restores the date only: flags and references stay as today.
            Assert.False(t.KerbinOrbit.IsCompleteManned);
            Assert.False(t.KerbinOrbit.IsCompleteUnmanned);
            Assert.Equal("", t.KerbinOrbit.firstVessel.Name);
            Assert.Contains(logLines, l => l.Contains("[KspStatePatcher]")
                && l.Contains("restored date of 'Kerbin/Orbit'")
                && l.Contains("holds no stock details"));
        }

        [Fact]
        public void Patch_ReachedBodyNode_GetsTheEarliestDateUnderIt()
        {
            // Stock reaches a body with its first achievement: Kerbin reached = its splashdown.
            var t = new Tree();
            var module = Walk(Row("Kerbin/Orbit", 2414.86), Row("Kerbin/Splashdown", 550.95));

            Patch(t.Root, module);

            Assert.True(t.Kerbin.IsReached);
            Assert.False(t.Kerbin.IsComplete);
            Assert.Equal(550.95, Date(t.Kerbin));
            Assert.Contains(logLines, l => l.Contains("[KspStatePatcher]")
                && l.Contains("set reached date of parent 'Kerbin'"));
        }

        [Fact]
        public void Patch_ReachedBodyWithALiveDate_KeepsIt()
        {
            var t = new Tree();
            ReachedField.SetValue(t.Kerbin, true);
            AchieveDateField.SetValue(t.Kerbin, 100.0);
            Complete(t.KerbinSplashdown, 100.0, false, false);
            var module = Walk(Row("Kerbin/Splashdown", 100.0), Row("Kerbin/Orbit", 2414.86));

            Patch(t.Root, module);

            Assert.Equal(100.0, Date(t.Kerbin));
        }

        // ================================================================
        // Details: read from the live node, restored after a rewind
        // ================================================================

        [Fact]
        public void Patch_LiveCompleteNodeAtRowUT_ReadsItsDetailsIntoTheRow()
        {
            var t = new Tree();
            Complete(t.KerbinLanding, 67093.571154559, manned: true, unmanned: false);
            SetVessel(t.KerbinLanding, "R1 - 2 Tourists", "Squad/Flags/default", roster["Valentina Kerman"]);
            GameAction row = Row("Kerbin/Landing", 67093.571154559002);

            Patch(t.Root, Walk(row));

            Assert.Equal("manned", row.MilestoneCompletedAs);
            Assert.Equal("R1 - 2 Tourists", row.MilestoneVesselName);
            Assert.Equal("Squad/Flags/default", row.MilestoneVesselFlag);
            Assert.Equal("Valentina Kerman", row.MilestoneCrew);
            Assert.Contains(logLines, l => l.Contains("[KspStatePatcher]")
                && l.Contains("read stock details of 'Kerbin/Landing' into its ledger row"));
        }

        [Fact]
        public void RewindAndFastForward_RestoresDateMannedFlagVesselAndCrew()
        {
            // Before the rewind: the loaded save holds the node as stock wrote it.
            var before = new Tree();
            Complete(before.KerbinLanding, 67093.571154559, manned: true, unmanned: false);
            SetVessel(before.KerbinLanding, "R1 - 2 Tourists", "Squad/Flags/default", roster["Valentina Kerman"]);
            Complete(before.KerbinOrbit, 2414.8622900379974, manned: true, unmanned: true);
            SetVessel(before.KerbinOrbit, "R1", "Squad/Flags/default", roster["Jebediah Kerman"]);
            GameAction landing = Row("Kerbin/Landing", 67093.571154559);
            GameAction orbit = Row("Kerbin/Orbit", 2414.8622900379974);
            Patch(before.Root, Walk(orbit, landing));

            // The rewind to the start of the game loads a tree with nothing reached; the walk
            // at that clock credits nothing.
            var after = new Tree();
            Patch(after.Root, Walk());
            Assert.False(after.KerbinLanding.IsReached);

            // The fast-forward walk credits both rows again.
            Patch(after.Root, Walk(orbit, landing));

            Assert.True(after.KerbinLanding.IsComplete);
            Assert.Equal(67093.571154559, Date(after.KerbinLanding));
            Assert.True(after.KerbinLanding.IsCompleteManned);
            Assert.False(after.KerbinLanding.IsCompleteUnmanned); // stock saves completedManned
            Assert.Equal("R1 - 2 Tourists", after.KerbinLanding.firstVessel.Name);
            Assert.Equal("Squad/Flags/default", after.KerbinLanding.firstVessel.FlagURL);
            Assert.Equal("Valentina Kerman", CrewNames(after.KerbinLanding));
            Assert.True(after.KerbinOrbit.IsCompleteManned);
            Assert.True(after.KerbinOrbit.IsCompleteUnmanned);
            Assert.Equal("R1", after.KerbinOrbit.firstVessel.Name);
            Assert.Equal("Jebediah Kerman", CrewNames(after.KerbinOrbit));
            Assert.Equal(2414.8622900379974, Date(after.Kerbin));
            Assert.Contains(logLines, l => l.Contains("[KspStatePatcher]")
                && l.Contains("restored stock details of 'Kerbin/Landing'")
                && l.Contains("crewResolved=1/1"));
        }

        [Fact]
        public void Patch_CompleteNodeWithAnotherDate_LeavesRowAndNodeAlone()
        {
            // A live completion at another time (not the row's) is not the row's evidence.
            var t = new Tree();
            Complete(t.KerbinOrbit, 9000.0, manned: false, unmanned: true);
            SetVessel(t.KerbinOrbit, "Probe", "Squad/Flags/default");
            GameAction row = Row("Kerbin/Orbit", 2414.86);
            row.MilestoneCompletedAs = "manned";
            row.MilestoneVesselName = "R1";

            Patch(t.Root, Walk(row));

            Assert.Equal("manned", row.MilestoneCompletedAs);
            Assert.Equal("R1", row.MilestoneVesselName);
            Assert.Equal(9000.0, Date(t.KerbinOrbit));
            Assert.Equal("Probe", t.KerbinOrbit.firstVessel.Name);
            Assert.True(t.KerbinOrbit.IsCompleteUnmanned);
        }

        [Fact]
        public void TryReadIntoRow_RefusesANodeCompletedAtAnotherTime()
        {
            var node = new CrewedNode("Orbit");
            Complete(node, 9000.0, manned: false, unmanned: true);
            SetVessel(node, "Probe", "Squad/Flags/default");
            GameAction row = Row("Kerbin/Orbit", 2414.86);

            Assert.False(MilestoneNodeDetails.TryReadIntoRow(node, row, "Kerbin/Orbit"));
            Assert.Null(row.MilestoneCompletedAs);
            Assert.Null(row.MilestoneVesselName);

            AchieveDateField.SetValue(node, 2414.86);
            Assert.True(MilestoneNodeDetails.TryReadIntoRow(node, row, "Kerbin/Orbit"));
            Assert.Equal("unmanned", row.MilestoneCompletedAs);
            Assert.Equal("Probe", row.MilestoneVesselName);
            Assert.Equal("", row.MilestoneCrew);
            // Unchanged details do not rewrite the row.
            Assert.False(MilestoneNodeDetails.TryReadIntoRow(node, row, "Kerbin/Orbit"));
        }

        [Fact]
        public void Patch_UndatedCompleteNode_IsHealedFromItsRow()
        {
            // A save an earlier build replayed: complete with no date and no details.
            var t = new Tree();
            Complete(t.KerbinOrbit, 0.0, manned: false, unmanned: false);
            GameAction row = Row("Kerbin/Orbit", 2414.86);
            row.MilestoneCompletedAs = "manned";
            row.MilestoneVesselName = "R1";
            row.MilestoneVesselFlag = "Squad/Flags/default";
            row.MilestoneCrew = "Jebediah Kerman, Nobody Kerman";

            Patch(t.Root, Walk(row));

            Assert.Equal(2414.86, Date(t.KerbinOrbit));
            Assert.True(t.KerbinOrbit.IsCompleteManned);
            Assert.False(t.KerbinOrbit.IsCompleteUnmanned);
            Assert.Equal("R1", t.KerbinOrbit.firstVessel.Name);
            // A name the roster no longer holds is skipped, as stock's CrewRef.Load skips it.
            Assert.Equal("Jebediah Kerman", CrewNames(t.KerbinOrbit));
            Assert.Contains(logLines, l => l.Contains("crewResolved=1/2"));
        }

        // ================================================================
        // World-record band date
        // ================================================================

        [Fact]
        public void Patch_RebuiltRecordBand_GetsTheLastCreditingRowsDate()
        {
            var node = new KSPAchievements.RecordsAltitude();
            var tree = new ProgressTree();
            tree.AddNode(node);
            var module = Walk(Row("RecordsAltitude", 310.18), Row("RecordsAltitude", 657.79),
                Row("RecordsAltitude", 750.63));

            Patch(tree, module);

            Assert.True(node.IsReached);
            Assert.Equal(750.63, Date(node));
            Assert.Contains(logLines, l => l.Contains("[KspStatePatcher]")
                && l.Contains("set date of record 'RecordsAltitude'"));
        }

        // ================================================================
        // The committed-reach pass marks with the same details
        // ================================================================

        [Fact]
        public void MarkCreditedNodes_WithCreditingRows_RestoresDateAndDetails()
        {
            var t = new Tree();
            GameAction row = Row("Kerbin/Orbit", 2414.86);
            row.MilestoneCompletedAs = "unmanned";
            row.MilestoneVesselName = "P1";
            row.MilestoneVesselFlag = "Squad/Flags/default";
            row.MilestoneCrew = "";
            var rows = CommittedMilestoneReach.CollectCreditingRowsAtOrBefore(
                new List<GameAction> { Row("Kerbin/Orbit", 3000.0), row, Row("Kerbin/Landing", 9e9) },
                5000.0, null);
            Assert.Same(row, rows["Kerbin/Orbit"]);
            Assert.False(rows.ContainsKey("Kerbin/Landing"));

            var counts = new CommittedMilestoneReach.ReachCounts();
            CommittedMilestoneReach.MarkCreditedNodes(t.Root, new HashSet<string> { "Kerbin/Orbit" },
                ReachedField, CompleteField, "", ref counts, new List<string>(), rows);

            Assert.True(t.KerbinOrbit.IsComplete);
            Assert.Equal(2414.86, Date(t.KerbinOrbit));
            Assert.True(t.KerbinOrbit.IsCompleteUnmanned);
            Assert.False(t.KerbinOrbit.IsCompleteManned);
            Assert.Equal("P1", t.KerbinOrbit.firstVessel.Name);
            Assert.Empty(t.KerbinOrbit.firstCrew.Crews);
            Assert.Equal(2414.86, Date(t.Kerbin));
        }

        // ================================================================
        // Ledger row encoding
        // ================================================================

        [Fact]
        public void GameAction_MilestoneDetails_RoundTripAndOlderRowsWriteNoKeys()
        {
            GameAction row = Row("Kerbin/Landing", 67093.571154559);
            row.MilestoneCompletedAs = "manned";
            row.MilestoneVesselName = "R1 - 2 Tourists";
            row.MilestoneVesselFlag = "Squad/Flags/default";
            row.MilestoneCrew = "Valentina Kerman";
            var parent = new ConfigNode("LEDGER");
            row.SerializeInto(parent);
            GameAction back = GameAction.DeserializeFrom(parent.GetNode("GAME_ACTION"));

            Assert.Equal("manned", back.MilestoneCompletedAs);
            Assert.Equal("R1 - 2 Tourists", back.MilestoneVesselName);
            Assert.Equal("Squad/Flags/default", back.MilestoneVesselFlag);
            Assert.Equal("Valentina Kerman", back.MilestoneCrew);

            var olderParent = new ConfigNode("LEDGER");
            Row("FirstLaunch", 307.26).SerializeInto(olderParent);
            ConfigNode older = olderParent.GetNode("GAME_ACTION");
            Assert.False(older.HasValue(GameAction.MilestoneCompletedAsKey));
            Assert.False(older.HasValue(GameAction.MilestoneVesselNameKey));
            Assert.False(older.HasValue(GameAction.MilestoneCrewKey));
            GameAction olderBack = GameAction.DeserializeFrom(older);
            Assert.Null(olderBack.MilestoneCompletedAs);
            Assert.Null(olderBack.MilestoneVesselName);
            Assert.Null(olderBack.MilestoneCrew);
        }

        [Theory]
        [InlineData(true, true, "both")]
        [InlineData(true, false, "manned")]
        [InlineData(false, true, "unmanned")]
        [InlineData(false, false, "neither")]
        public void CompletedAs_FormatAndParseAgree(bool manned, bool unmanned, string expected)
        {
            Assert.Equal(expected, MilestoneNodeDetails.FormatCompletedAs(manned, unmanned));
            Assert.True(MilestoneNodeDetails.TryParseCompletedAs(expected, out bool m, out bool u));
            Assert.Equal(manned, m);
            Assert.Equal(unmanned, u);
            Assert.False(MilestoneNodeDetails.TryParseCompletedAs(null, out _, out _));
        }
    }
}
