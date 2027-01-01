using System;
using System.Collections.Generic;
using System.Linq;
using Xunit;

namespace Parsek.Tests
{
    /// <summary>
    /// A flight saved as several missions is one row of the Missions window (todo
    /// REWATCH-STOPS-BEFORE-THE-LATER-MISSIONS): which missions make one, which row shows them, and what a
    /// loop or a selection of one of them does. The flight: a ship launches and lands on the Mun (A, 0 to
    /// 900), goes on in B (1000 to 1100) and in C (1100 to 1200, no gap).
    /// </summary>
    [Collection("Sequential")]
    public class MissionFlightTests : IDisposable
    {
        private const uint Pid = 700;
        private const string Launch = "5a5a5a5a5a5a5a5a5a5a5a5a5a5a5a5a";

        private readonly List<string> logLines = new List<string>();

        public MissionFlightTests()
        {
            ParsekLog.ResetTestOverrides();
            ParsekLog.VerboseOverrideForTesting = true;
            ParsekLog.TestSinkForTesting = line => logLines.Add(line);
            ResetStores();
        }

        public void Dispose()
        {
            ResetStores();
            ParsekLog.ResetTestOverrides();
            ParsekLog.SuppressLogging = true;
        }

        private static void ResetStores()
        {
            RecordingStore.ResetForTesting();
            MissionStore.ResetForTesting();
            JoinedFlight.ResetForTesting();
        }

        internal static RecordingTree Part(string id, double start, double end, bool launched = false)
        {
            var fuel = new Dictionary<string, ResourceAmount>
            {
                ["LiquidFuel"] = new ResourceAmount { amount = 80.0, maxAmount = 100.0 },
            };
            var rec = new Recording
            {
                RecordingId = id + "-rec", TreeId = id, VesselName = "Miner", VesselPersistentId = Pid,
                RecordedVesselGuid = Launch, ExplicitStartUT = start, ExplicitEndUT = end,
                MergeState = MergeState.Immutable, StartBodyName = launched ? "Kerbin" : "Mun",
                StartSituation = launched ? "Prelaunch" : "Landed", LaunchSiteName = launched ? "Launch Pad" : null,
                StartResources = fuel, EndResources = fuel, TerminalStateValue = TerminalState.Landed,
            };
            for (double ut = start; ut <= end; ut += 10.0)
                rec.Points.Add(new TrajectoryPoint { ut = ut, bodyName = rec.StartBodyName, latitude = 1.0, longitude = 2.0, altitude = 3.0 });
            var tree = new RecordingTree { Id = id, TreeName = "Miner " + id, RootRecordingId = rec.RecordingId, ActiveRecordingId = rec.RecordingId };
            tree.AddOrReplaceRecording(rec);
            return tree;
        }

        internal static List<RecordingTree> Commit(params RecordingTree[] trees)
        {
            foreach (RecordingTree tree in trees)
            {
                foreach (Recording rec in tree.Recordings.Values)
                    RecordingStore.AddRecordingWithTreeForTesting(rec, tree.Id);
                RecordingStore.CommittedTrees.RemoveAll(t => t.Id == tree.Id);
                RecordingStore.AddCommittedTreeForTesting(tree);
            }
            RecordingStore.BumpStateVersion();
            MissionStore.EnsureDefaultsForTrees(RecordingStore.CommittedTrees);
            return RecordingStore.CommittedTrees;
        }

        private static RecordingTree A() => Part("A", 0.0, 900.0, launched: true);
        private static RecordingTree B() => Part("B", 1000.0, 1100.0);
        private static RecordingTree C() => Part("C", 1100.0, 1200.0);
        private static Mission Of(string tree) => MissionStore.FindOriginalMission(tree);

        private static List<string> Rows()
        {
            var ui = new MissionsWindowUI(null) { FrameCountOverrideForTesting = 1, LiveActiveTreeProviderForTesting = () => null };
            return ui.GetSortedMissionRows(MissionStore.Missions, RecordingStore.CommittedTrees)
                .Select(row => MissionFlight.TreeIdOf(row.mission)).ToList();
        }

        // ------------------------------------------------------------------ grouping

        [Fact]
        public void EveryPart_BelongsToTheLongestFlight_WhateverTheOrderOfTheTrees()
        {
            foreach (RecordingTree[] order in new[]
                     { new[] { A(), B(), C() }, new[] { C(), B(), A() }, new[] { B(), C(), A() } })
            {
                ResetStores();
                List<RecordingTree> trees = Commit(order);
                JoinedFlight.Groups found = JoinedFlight.GroupsOf(trees, null);
                foreach (string part in new[] { "A", "B", "C" })
                    Assert.Equal("A+B+C", found.FlightOf(part));
                Assert.Equal("B-rec", found.SeamAfter("A-rec").ChildRecordingIds[0]);
                Assert.Equal("C-rec", found.SeamAfter("B-rec").ChildRecordingIds[0]);
                Assert.Null(found.SeamAfter("C-rec"));
            }
            Assert.Contains(logLines, l => l.Contains("[JoinedFlight]") && l.Contains("flights=1 missions=3 trees=3 forks=0"));
        }

        [Fact]
        public void OfTwoLaterMissions_TheOneThatStartsFirstGoesOn_TheOtherStaysAlone()
        {
            // A mission goes on from the last one of its ship before it, so two can claim the same one
            // only when they start together; the first in the save wins then.
            RecordingTree first = Part("B", 1000.0, 1100.0), other = Part("B2", 1000.0, 1050.0);
            List<RecordingTree> trees = Commit(A(), first, other);
            JoinedFlight.Groups found = JoinedFlight.GroupsOf(trees, null);
            Assert.Equal("A+B", found.FlightOf("A"));
            Assert.Equal("A+B", found.FlightOf("B"));
            Assert.Null(found.FlightOf("B2"));
            Assert.Equal(new[] { "A+B", "B2" }, Rows());
            Assert.Contains(logLines, l => l.Contains("[JoinedFlight]") && l.Contains("forks=1"));
        }

        [Fact]
        public void TheAnswerIsKept_UntilTheCommittedSetChanges()
        {
            List<RecordingTree> trees = Commit(A(), B());
            JoinedFlight.Groups found = JoinedFlight.GroupsOf(trees, null);
            Assert.Same(found, JoinedFlight.GroupsOf(trees, null));
            Commit(C());
            Assert.Equal("A+B+C", JoinedFlight.GroupsOf(trees, null).FlightOf("A"));
        }

        [Theory]
        [InlineData("A-rec")]
        [InlineData("B-rec")]
        public void AReFlyOfAPiece_GivesTheSeparateRowsBack(string replaced)
        {
            List<RecordingTree> trees = Commit(A(), B());
            var supersedes = new List<RecordingSupersedeRelation>
            {
                new RecordingSupersedeRelation { RelationId = "r", OldRecordingId = replaced, NewRecordingId = "again" },
            };
            Assert.Null(JoinedFlight.GroupsOf(trees, supersedes).FlightOf("A"));
            Assert.False(JoinedFlight.Holds(trees, "A+B", supersedes));
            Assert.True(JoinedFlight.Holds(trees, "A+B", null));
        }

        // ------------------------------------------------------------------ rows

        [Fact]
        public void OneRow_ForTheWholeFlight_AndNothingCommittedChanges()
        {
            List<RecordingTree> trees = Commit(A(), B(), C(), Part("X", 10.0, 20.0, launched: true));
            trees[3].Recordings["X-rec"].RecordedVesselGuid = "11112222333344445555666677778888";
            RecordingStore.BumpStateVersion();
            Assert.Equal(new[] { "A+B+C", "X" }, Rows());
            Assert.Equal(4, MissionStore.Missions.Count);
            Assert.Equal("A", Of("A").TreeId);
            Assert.Null(Of("A").FlightTreeId);
            Assert.Null(trees[0].Recordings["A-rec"].ChildBranchPointId);
            Assert.Same(Of("A"), MissionFlight.RowOfTree("C"));
            Assert.Contains(logLines, l => l.Contains("[Mission]") && l.Contains("2 later mission(s) shown on the row of their launch"));
        }

        [Theory]
        [InlineData("A")]
        [InlineData("B")]
        [InlineData("C")]
        public void APartWithALoopOrASelectionOfItsOwn_KeepsTheSeparateRows(string part)
        {
            Commit(A(), B(), C());
            Of(part).LoopPlayback = true;
            Assert.Equal(new[] { "A", "B", "C" }, Rows());
            Of(part).LoopPlayback = false;
            Assert.Equal(new[] { "A+B+C" }, Rows());
            Of(part).ExcludedIntervalKeys.Add(part + "-rec");
            Assert.Equal(new[] { "A", "B", "C" }, Rows());
            // The launch's row still rewatches the whole flight.
            Assert.Equal("A+B+C", MissionFlight.RewatchedTreeId("A"));
            Assert.Equal("B", MissionFlight.RewatchedTreeId("B"));
            Assert.Same(Of("A"), MissionFlight.LaunchOfLaterPart("C"));
            Assert.Null(MissionFlight.LaunchOfLaterPart("A"));
        }

        [Fact]
        public void AMissionThatStartsWithoutALaunch_DoesNotSayLaunch()
        {
            Commit(A(), B());
            Func<string, string> start = id => MissionCompositionBuilder.Build(
                MissionStructureBuilder.Build(JoinedFlight.Find(RecordingStore.CommittedTrees, id)))[0].StartEvent;
            Assert.Equal("Launch", start("A"));
            Assert.Equal("", start("B"));
            Assert.Equal("Launch", start("A+B"));
        }

        // ------------------------------------------------------------------ loops

        private static GhostPlaybackLogic.LoopUnitSet Units(IReadOnlyList<RecordingTree> trees)
            => MissionLoopUnitBuilder.Build(MissionStore.Missions, trees, RecordingStore.CommittedRecordings, 30.0);

        private static string Describe(GhostPlaybackLogic.LoopUnitSet units)
            => string.Join(";", units.UnitsByOwner.OrderBy(u => u.Key).Select(u =>
                u.Key + ":" + string.Join(",", u.Value.MemberIndices) + " " + u.Value.SpanStartUT.ToString("R") + "-"
                + u.Value.SpanEndUT.ToString("R") + " every " + u.Value.CadenceSeconds.ToString("R")));

        [Theory]
        [InlineData("A", false)]
        [InlineData("B", false)]
        [InlineData("C", false)]
        [InlineData("B", true)]
        public void ALoopOfOnePart_FliesWhatItFlewBeforeTheRowsWereJoined(string part, bool saved)
        {
            List<RecordingTree> trees = Commit(A(), B(), C());
            Mission m = Of(part);
            m.LoopPlayback = true;
            m.LoopAnchorUT = 5000.0;
            if (saved)
            {
                // A save of 1.0.6 has no flightTreeId.
                var node = new ConfigNode("P");
                MissionStore.Save(node);
                Assert.DoesNotContain(node.GetNodes("MISSION"), n => n.HasValue("flightTreeId"));
                MissionStore.Load(node);
                MissionStore.ReconcileSelections(trees);
                MissionStore.NormalizeOneLoopPerTree(trees);
            }
            string now = Describe(Units(trees));
            // Alone in the list a tree is joined with nothing: the build without the grouping.
            string before = Describe(Units(new List<RecordingTree> { trees.Single(t => t.Id == part) }));
            Assert.NotEqual("", before);
            Assert.Equal(before, now);
            Assert.Equal(new[] { "A", "B", "C" }, Rows());
        }

        [Fact]
        public void ALoopSwitchedOnOnTheOneRow_FliesTheWholeFlight_AndSurvivesASave()
        {
            List<RecordingTree> trees = Commit(A(), B(), C());
            MissionStore.SetLoopEnabled(Of("A"), true, 5000.0, trees);
            Assert.Equal("A+B+C", Of("A").FlightTreeId);
            GhostPlaybackLogic.LoopUnit unit = Assert.Single(Units(trees).UnitsByOwner).Value;
            Assert.Equal(new[] { 0, 1, 2 }, unit.MemberIndices.OrderBy(i => i));
            Assert.Equal(0.0, unit.SpanStartUT);
            Assert.Equal(1200.0, unit.SpanEndUT);
            Assert.Equal(new[] { "A+B+C" }, Rows());
            Assert.Equal(new[] { "A", "B", "C" }, MissionStore.ComputeSpannedTreeIds(Of("A"), trees).OrderBy(i => i));

            var node = new ConfigNode("P");
            MissionStore.Save(node);
            MissionStore.Load(node);
            MissionStore.ReconcileSelections(trees);
            Assert.Equal("A+B+C", Of("A").FlightTreeId);
            Assert.Empty(Of("A").UnknownValues);
            Assert.Equal(new[] { "A+B+C" }, Rows());

            MissionStore.SetLoopEnabled(Of("A"), false, 6000.0, trees);
            Assert.Null(Of("A").FlightTreeId);
            Assert.Equal(new[] { "A+B+C" }, Rows());
            Assert.Contains(logLines, l => l.Contains("are for flight=A+B+C"));
            Assert.Contains(logLines, l => l.Contains("flight=A+B+C forgotten"));
        }

        [Fact]
        public void ATickOnTheOneRow_IsAboutTheWholeFlight_AndGoneWhenTheSelectionIsWholeAgain()
        {
            List<RecordingTree> trees = Commit(A(), B());
            string key = MissionCompositionBuilder.Build(MissionStructureBuilder.Build(JoinedFlight.Find(trees, "A+B")))[0].HeadLegId;
            Assert.True(MissionsWindowUI.ApplyIntervalInclusion(Of("A"), key, false));
            Assert.Equal("A+B", Of("A").FlightTreeId);
            MissionStore.ReconcileSelections(trees);
            Assert.Single(Of("A").ExcludedIntervalKeys);
            Assert.Equal(new[] { "A+B" }, Rows());
            Assert.False(MissionsWindowUI.ApplyIntervalInclusion(Of("A"), key, false));
            Assert.Equal("A+B", Of("A").FlightTreeId);
            Assert.True(MissionsWindowUI.ApplyIntervalInclusion(Of("A"), key, true));
            Assert.Null(Of("A").FlightTreeId);
        }

        [Fact]
        public void WhenTheJoinNoLongerHolds_TheLoopFliesItsOwnMission()
        {
            List<RecordingTree> trees = Commit(A(), B());
            MissionStore.SetLoopEnabled(Of("A"), true, 5000.0, trees);
            string joined = MissionLoopUnitBuilder.BuildSignature(MissionStore.Missions, trees, RecordingStore.CommittedRecordings, 30.0);
            trees.RemoveAll(t => t.Id == "B");
            RecordingStore.BumpStateVersion();
            Assert.Equal("A", MissionFlight.FlownTreeId(Of("A"), trees));
            Assert.NotEqual(joined, MissionLoopUnitBuilder.BuildSignature(MissionStore.Missions, trees, RecordingStore.CommittedRecordings, 30.0));
            Assert.Equal(900.0, Assert.Single(Units(trees).UnitsByOwner).Value.SpanEndUT);
            // Kept while a tree is only not committed yet.
            MissionStore.ReconcileSelections(trees);
            Assert.Equal("A+B", Of("A").FlightTreeId);
        }

        [Fact]
        public void AFurtherShip_FliesTheSameFlight()
        {
            List<RecordingTree> trees = Commit(A(), B());
            MissionStore.SetLoopEnabled(Of("A"), true, 5000.0, trees);
            Mission ship = Of("A").ForShip(1, trees);
            Assert.Equal("A+B", ship.TreeId);
            Assert.Null(ship.FlightTreeId);
        }

        [Fact]
        public void TheShipFlownOnAfterAReplay_IsStillTheSameFlight()
        {
            List<RecordingTree> trees = Commit(A(), B());
            MissionStore.SetLoopEnabled(Of("A"), true, 5000.0, trees);
            Recording first = trees.First(t => t.Id == "A").Recordings["A-rec"];
            Recording later = trees.First(t => t.Id == "B").Recordings["B-rec"];
            later.VesselSnapshot = new ConfigNode("VESSEL");
            later.GhostVisualSnapshot = new ConfigNode("VESSEL");
            // A ship a replay put back has a number of its own; taking it up writes that number on its recording.
            later.VesselSpawned = true;
            later.SpawnedVesselPersistentId = 777777;
            Assert.True(ParsekFlight.TryTakeCommittedTreeForSpawnedVesselRestore(
                777777, out RecordingTree live, out _, out _, "cccccccc00000000000000000000000c", 5100.0));
            Assert.Equal(777777u, live.Recordings["B-rec"].VesselPersistentId);
            Assert.True(TreeCommitService.CommitTree(live));

            Assert.Equal(777777u, RecordingStore.CommittedTrees.First(t => t.Id == "B").Recordings["B-rec"].VesselPersistentId);
            Assert.Equal("B-rec", JoinedFlight.TakenOverBy(first));
            Assert.Equal("A+B", MissionFlight.FlownTreeId(Of("A"), RecordingStore.CommittedTrees));
            Assert.Equal(new[] { "A+B" }, Rows());
        }
    }
}
