using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using System.Runtime.Serialization;
using Parsek.TestCommands;
using Xunit;

namespace Parsek.Tests
{
    /// <summary>
    /// Watching a further ship of a looped flight that has several under way at once
    /// (<see cref="PlaybackRows"/>): the watch keeps to its own ship over chain pieces, docks and
    /// re-flown pieces, its debris is its own, its index follows the rows, and the Missions
    /// window's Watch button finds a ship that is under way.
    /// </summary>
    [Collection("Sequential")]
    public class WatchShipsTests : IDisposable
    {
        private const string Tree = "tree";
        private readonly List<string> logLines = new List<string>();

        public WatchShipsTests()
        {
            ParsekLog.ResetTestOverrides();
            RecordingStore.ResetForTesting();
            GhostPlaybackLogic.ResetForTesting();
            ParsekScenario.SetInstanceForTesting(null);
            PlaybackRows.Clear();
            ParsekLog.VerboseOverrideForTesting = true;
            ParsekLog.TestSinkForTesting = line => logLines.Add(line);
        }

        public void Dispose()
        {
            PlaybackRows.Clear();
            ParsekLog.ResetTestOverrides();
            RecordingStore.ResetForTesting();
            GhostPlaybackLogic.ResetForTesting();
            ParsekScenario.SetInstanceForTesting(null);
        }

        private static Recording Rec(string id, uint pid, double start, double end, string chain = null, int chainIndex = -1,
            string child = null, string parent = null, bool debris = false)
        {
            return new Recording
            {
                RecordingId = id,
                VesselName = "V " + id,
                VesselPersistentId = pid,
                TreeId = Tree,
                ChainId = chain,
                ChainIndex = chainIndex,
                ChildBranchPointId = child,
                ParentBranchPointId = parent,
                IsDebris = debris,
                ExplicitStartUT = start,
                ExplicitEndUT = end,
                Points = new List<TrajectoryPoint>
                {
                    new TrajectoryPoint { ut = start, bodyName = "Kerbin" },
                    new TrajectoryPoint { ut = end, bodyName = "Kerbin" },
                },
            };
        }

        // head [0..100] and tail [100..200] in one chain, the tail docks into merged [200..400];
        // debris [90..150] of the head. Rows: the four, then those of ship 1, then of ship 2.
        private static List<Recording> Rows(out List<RecordingTree> trees, params string[] missingOnShip1)
        {
            var committed = new List<Recording>
            {
                Rec("head", 1u, 0, 100, "c", 0),
                Rec("tail", 1u, 100, 200, "c", 1, child: "dock"),
                Rec("merged", 2u, 200, 400, parent: "dock"),
                Rec("debris", 9u, 90, 150, parent: "drop", debris: true),
            };
            committed[3].LoopSyncParentIdx = 0;
            var tree = new RecordingTree
            {
                Id = Tree,
                BranchPoints = new List<BranchPoint>
                {
                    new BranchPoint
                    {
                        Id = "dock", Type = BranchPointType.Dock, UT = 200,
                        ParentRecordingIds = new List<string> { "tail" },
                        ChildRecordingIds = new List<string> { "merged" },
                    },
                    new BranchPoint
                    {
                        Id = "drop", Type = BranchPointType.JointBreak, UT = 90,
                        ParentRecordingIds = new List<string> { "head" },
                        ChildRecordingIds = new List<string> { "debris" },
                    },
                },
            };
            foreach (Recording r in committed)
                tree.Recordings[r.RecordingId] = r;
            trees = new List<RecordingTree> { tree };
            var rows = new List<Recording>(committed);
            for (int ship = 1; ship <= 2; ship++)
                foreach (Recording r in committed)
                {
                    if (ship == 1 && missingOnShip1.Contains(r.RecordingId))
                        continue;
                    Recording row = r.CreateShipRow(ship);
                    if (r.LoopSyncParentIdx >= 0)
                        row.LoopSyncParentIdx = rows.FindIndex(x => x.RecordingId == ShipRowId.Of("head", ship));
                    rows.Add(row);
                }
            return rows;
        }

        private static int At(IReadOnlyList<Recording> rows, string id)
            => GhostPlaybackLogic.FindRecordingIndexById(rows, id);

        // catches: a watch jumping to another ship (or losing its own) where its flight goes on in
        // another recording: every ghost of every ship is live here, so only the ship decides.
        [Theory]
        [InlineData("head", "tail")]
        [InlineData("tail", "merged")]
        public void TheWatchGoesOnWithItsOwnShip(string watched, string next)
        {
            List<Recording> rows = Rows(out List<RecordingTree> trees);
            for (int ship = 0; ship <= 2; ship++)
            {
                int from = At(rows, ShipRowId.Of(watched, ship)), to = At(rows, ShipRowId.Of(next, ship));
                Assert.True(from >= 0 && to >= 0);
                Assert.Equal(to, GhostPlaybackLogic.FindNextWatchTarget(rows[from], rows, trees, i => true));
                // The other ships' ghosts alone are no target.
                Assert.Equal(-1, GhostPlaybackLogic.FindNextWatchTarget(rows[from], rows, trees,
                    i => ShipRowId.ShipOf(rows[i].RecordingId) != ship));
                if (watched == "head")
                    Assert.Equal(to, GhostPlaybackLogic.ResolveChainNextSlotIndex(from, rows, null));
            }
        }

        [Fact]
        public void AShipThatDoesNotFlyTheNextPiece_HasNoTarget()
        {
            List<Recording> rows = Rows(out List<RecordingTree> trees, "tail", "merged");
            int head = At(rows, "head#ship1");
            Assert.Equal(-1, GhostPlaybackLogic.FindNextWatchTarget(rows[head], rows, trees, i => true));
            Assert.Equal(-1, GhostPlaybackLogic.ResolveChainNextSlotIndex(head, rows, null));
        }

        // Supersede relations name recordings: the ship goes on in its own row of the re-flown piece.
        [Fact]
        public void AReflownPiece_IsFollowedOnTheSameShip()
        {
            List<Recording> rows = Rows(out List<RecordingTree> trees);
            var supersedes = new List<RecordingSupersedeRelation>
            {
                new RecordingSupersedeRelation { OldRecordingId = "tail", NewRecordingId = "merged" },
            };
            int head = At(rows, "head#ship2"), merged = At(rows, "merged#ship2");
            Assert.Equal(merged, GhostPlaybackLogic.FindNextWatchTarget(rows[head], rows, trees, i => true, supersedes));
            Assert.Equal(merged, GhostPlaybackLogic.ResolveChainNextSlotIndex(head, rows, supersedes));
        }

        [Fact]
        public void PendingActivation_AsksTheSameShipsGhost()
        {
            List<Recording> rows = Rows(out List<RecordingTree> trees);
            Recording head = rows[At(rows, "head#ship1")];
            int own = At(rows, "tail#ship1");
            Assert.True(GhostPlaybackLogic.TryGetPendingWatchActivationUT(head, rows, trees, i => i != own, out double ut));
            Assert.Equal(100.0, ut);
            Assert.False(GhostPlaybackLogic.TryGetPendingWatchActivationUT(head, rows, trees, i => i == own, out _));
        }

        // catches: the ships' shared vessel pid and tree protecting another ship's debris.
        [Fact]
        public void ProtectedDebris_IsTheWatchedShipsOwn()
        {
            List<Recording> rows = Rows(out List<RecordingTree> trees);
            for (int watched = 0; watched <= 2; watched++)
                foreach (string piece in new[] { "head", "tail" })
                    for (int ship = 0; ship <= 2; ship++)
                        Assert.Equal(ship == watched, GhostPlaybackLogic.IsWatchProtectedRecording(rows, trees,
                            At(rows, ShipRowId.Of(piece, watched)), At(rows, ShipRowId.Of("debris", ship))));

            // By the branch points alone too, which name recordings.
            foreach (Recording r in rows)
                r.LoopSyncParentIdx = -1;
            Assert.True(GhostPlaybackLogic.IsWatchProtectedRecording(rows, trees,
                At(rows, "head#ship1"), At(rows, "debris#ship1")));
            Assert.False(GhostPlaybackLogic.IsWatchProtectedRecording(rows, trees,
                At(rows, "head#ship1"), At(rows, "debris")));
            Assert.Equal(150.0, GhostPlaybackLogic.ComputeWatchLineageProtectionUntilUT(
                rows, trees, At(rows, "head#ship1"), 95.0));
        }

        private static void PublishTwoShips()
        {
            RecordingStore.AddProvisional(Rec("a", 1u, 0, 100, "c", 0));
            RecordingStore.AddProvisional(Rec("b", 1u, 100, 200, "c", 1));
            Publish("a#ship1", "b#ship1", "a#ship2", "b#ship2");
        }

        private static void Publish(params string[] ids)
            => PlaybackRows.Publish(new ShipRows(ids.Select(id => RecordingStore.CommittedRecordings
                .First(r => r.RecordingId == ShipRowId.Recorded(id)).CreateShipRow(ShipRowId.ShipOf(id))).ToList()));

        // catches: the watch successor kept from before the rows moved (a published row moves no
        // store version), which keeps another ship's ghost built at warp.
        [Fact]
        public void TheWarpExemptSuccessor_IsTheSameShips_AndFollowsTheRows()
        {
            PublishTwoShips();
            var policy = new ParsekPlaybackPolicy(new GhostPlaybackEngine(null),
                (ParsekFlight)FormatterServices.GetUninitializedObject(typeof(ParsekFlight)))
            {
                WatchedRecordingIndexOverrideForTesting = () => 4,
            };
            Assert.Equal(1, policy.ResolveWatchSuccessorIndex(0));
            Assert.Equal(5, policy.ResolveWatchSuccessorIndex(4));
            Assert.Equal(3, policy.ResolveWatchSuccessorIndex(2));
            Assert.Equal(3, policy.ResolveChainNextSlotIndex(2));
            Assert.True(policy.IsWatchSuccessorWarpExemptSlot(3, 2, 99.0));
            Assert.False(policy.IsWatchSuccessorWarpExemptSlot(1, 2, 99.0));

            int version = RecordingStore.StateVersion;
            Publish("a#ship2", "a#ship3", "b#ship2");
            Assert.Equal(version, RecordingStore.StateVersion);
            Assert.Equal(4, policy.ResolveWatchSuccessorIndex(2));
        }

        // catches: a further ship leaving a vessel, holding for one or writing to its recording.
        [Fact]
        public void AFurtherShipsCompletion_NeverSpawns()
        {
            Recording rec = Rec("a", 1u, 0, 100);
            var evt = new PlaybackCompletedEvent
            {
                Trajectory = rec,
                PastEffectiveEnd = true,
                Flags = new TrajectoryPlaybackFlags { needsSpawn = true, recordingId = "a" },
            };
            Assert.True(ParsekPlaybackPolicy.MayCompletionSpawn(evt));
            evt.Trajectory = rec.CreateShipRow(1);
            Assert.False(ParsekPlaybackPolicy.MayCompletionSpawn(evt));
            evt.Trajectory = rec;
            evt.PastEffectiveEnd = false;
            Assert.False(ParsekPlaybackPolicy.MayCompletionSpawn(evt));
        }

        // catches: the watch left on a neighbouring row when a flight is committed or another
        // ship's rows come and go while a further ship is watched.
        [Fact]
        public void TheWatchedRow_FollowsCommitsAndOtherShips()
        {
            PublishTwoShips();
            var watch = new WatchModeController(
                (ParsekFlight)FormatterServices.GetUninitializedObject(typeof(ParsekFlight)));
            Set(watch, "watchedRecordingIndex", 4);
            Set(watch, "watchedRecordingId", "a#ship2");
            Action<int> inserted = watch.OnRecordingInserted;
            Action<int, Recording, Recording> removed = (i, r, into) => watch.OnRecordingDeleted(i);
            RecordingStore.CommittedRecordingInserted += inserted;
            RecordingStore.CommittedRecordingRemoved += removed;
            try
            {
                RecordingStore.AddProvisional(Rec("late", 5u, 0, 10));
                Assert.Equal(5, watch.WatchedRecordingIndex);
                Assert.Equal("a#ship2", PlaybackRows.All[watch.WatchedRecordingIndex].RecordingId);

                Publish("a#ship2", "b#ship2");
                Assert.Equal(3, watch.WatchedRecordingIndex);
                Assert.Equal("a#ship2", PlaybackRows.All[watch.WatchedRecordingIndex].RecordingId);
            }
            finally
            {
                RecordingStore.CommittedRecordingInserted -= inserted;
                RecordingStore.CommittedRecordingRemoved -= removed;
            }
        }

        private static void Set(WatchModeController watch, string field, object value)
            => typeof(WatchModeController).GetField(field, BindingFlags.Instance | BindingFlags.NonPublic)
                .SetValue(watch, value);

        [Fact]
        public void OnlyTheWatchedShipsLeavingRow_EndsTheWatch()
        {
            Recording rec = Rec("a", 1u, 0, 100), row = rec.CreateShipRow(1);
            Assert.True(WatchModeController.EndsWatchWithShipRow(row, 4, 4));
            Assert.False(WatchModeController.EndsWatchWithShipRow(row, 3, 4));
            Assert.False(WatchModeController.EndsWatchWithShipRow(rec, 4, 4));
            Assert.False(WatchModeController.EndsWatchWithShipRow(null, 4, 4));
            Assert.False(WatchModeController.EndsWatchWithShipRow(row, -1, -1));
        }

        // Rows 0 and 1 recorded, 2 and 3 ship 1, 4 and 5 ship 2, 6 another mission's ship.
        private static int PickShip(int recordedTarget, int watched, string ghosts, double[] launches,
            out bool watching, out string refusal, string refused = "")
        {
            watching = false;
            refusal = null;
            return MissionsWindowUI.PickMissionShipTarget(recordedTarget, 2, 7, i => i != 6, watched,
                i => ghosts.Contains(i.ToString()), i => true,
                (int i, out string r) => { bool no = refused.Contains(i.ToString()); r = no ? "why" + i : null; return !no; },
                i => launches[i / 2], ref watching, ref refusal);
        }

        [Fact]
        public void TheMissionsWatchButton_TakesAShipUnderWay()
        {
            var launches = new[] { 100.0, 300.0, 200.0, 900.0 };
            // The recorded flight's own pick as today, whatever else flies.
            Assert.Equal(0, PickShip(0, -1, "0356", launches, out bool watching, out _));
            Assert.False(watching);
            // Not under way: the ship that launched last, on its first drawn member.
            Assert.Equal(3, PickShip(-1, -1, "3456", launches, out _, out _));
            Assert.Equal(4, PickShip(-1, -1, "456", launches, out _, out _));
            // The ship already watched stays, and reads as this mission's watch.
            Assert.Equal(5, PickShip(0, 5, "0356", launches, out watching, out _));
            Assert.True(watching);
            // Another mission's ship is neither.
            Assert.Equal(-1, PickShip(-1, 6, "6", launches, out watching, out _));
            Assert.False(watching);
            // A refused ship gives the reason and the next one is taken.
            Assert.Equal(4, PickShip(-1, -1, "34", launches, out _, out string refusal, refused: "3"));
            Assert.Equal("why3", refusal);
            // A ship with an unknown launch only when there is no other.
            Assert.Equal(4, PickShip(-1, -1, "24", new[] { 1.0, double.NaN, 200.0, 0.0 }, out _, out _));
            Assert.Equal(2, PickShip(-1, -1, "2", new[] { 1.0, double.NaN, 200.0, 0.0 }, out _, out _));
        }

        // The button's "launched last" for every ship of real flights: the latest launch at or before now.
        [Fact]
        public void LastLaunch_IsTheLaunchBeforeTheNext()
        {
            using (new StockReaimBodies())
            {
                OptimizerRepeatPassSweepTests.Reset();
                OptimizerRepeatPassSweepTests.LoadFixture(System.IO.Path.Combine(
                    FixtureCorpus.HarnessSavesRoot(), "jool-orbit-recorded"));
                CommittedListOptimizer.RunOptimizationPass();
                CommittedListOptimizer.PopulateLoopSyncParentIndices(RecordingStore.CommittedRecordings);
                GhostPlaybackLogic.LoopUnitSet set = MissionLoopUnitBuilder.Build(
                    RecordingStore.CommittedTrees.Select(t => new Mission("m-" + t.Id, t.Id, "m")
                    {
                        LoopPlayback = true, LoopTimeUnit = LoopTimeUnit.Auto, LoopAnchorUT = 1.0, LoopTrueWindowsFromUT = 1.0,
                    }).ToArray(),
                    RecordingStore.CommittedTrees, RecordingStore.CommittedRecordings, 30.0,
                    new OrbitArrivalTurnFixtureTests.RotatingStockBodies(gameYears: true), TransitedBodyRotationMode.Loose);
                GhostPlaybackLogic.FlightShips ships = null;
                Assert.Contains(set.UnitsByOwner.Keys, owner => set.Ships.TryGet(owner, out ships));
                Assert.True(ships.Count > 1);
                for (int s = 0; s < ships.Count; s++)
                {
                    double first = ships[s].Launches.LaunchUT(0), second = ships[s].Launches.LaunchUT(1);
                    Assert.True(double.IsNaN(GhostPlaybackLogic.LastLoopLaunchUT(ships[s], first - 1.0)));
                    Assert.Equal(first, GhostPlaybackLogic.LastLoopLaunchUT(ships[s], first + 60.0), 3);
                    Assert.Equal(second, GhostPlaybackLogic.LastLoopLaunchUT(ships[s], second + 60.0), 3);
                }
            }
        }

        [Fact]
        public void ASeamCommand_NamesAFurtherShipByItsRowId()
        {
            PublishTwoShips();
            var tree = new RecordingTree { Id = Tree };
            tree.Recordings["a"] = RecordingStore.CommittedRecordings[0];
            Assert.Equal(4, GhostPlaybackLogic.FindRecordingIndexById(PlaybackRows.All, "a#ship2"));
            Assert.True(TestCommandEnterWatchMode.RowIsOfTree(PlaybackRows.All[4], tree));
            Assert.True(TestCommandEnterWatchMode.RowIsOfTree(PlaybackRows.All[0], tree));
            Assert.False(TestCommandEnterWatchMode.RowIsOfTree(PlaybackRows.All[5], tree));
            Assert.False(TestCommandEnterWatchMode.RowIsOfTree(null, tree));
        }
    }
}
