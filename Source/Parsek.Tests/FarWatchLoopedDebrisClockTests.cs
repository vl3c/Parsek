using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using System.Runtime.Serialization;
using UnityEngine;
using Xunit;

namespace Parsek.Tests
{
    /// <summary>
    /// The watch clock of a dropped stage that rides its looping parent (LoopSyncParentIdx): the
    /// recorded UT the engine draws it at, never the game's (todo FAR-WATCH-LOOPED-DEBRIS-HELD-AT-END).
    /// Every drawn frame is checked against the UT the renderer itself hands the positioner.
    /// </summary>
    [Collection("Sequential")]
    public class FarWatchLoopedDebrisClockTests : IDisposable
    {
        // Ship over [100, 1100], launched at 5000; the stage drops at 300 and ends at 500.
        private const double Anchor = 5000, SpanStart = 100, SpanEnd = 1100, DropUT = 300, DebrisEnd = 500;
        private const int Ship = 0, Stage = 1;

        private readonly List<string> logLines = new List<string>();
        private readonly GhostPlaybackEngine engine;
        private readonly WatchModeController watch;
        private readonly DrawProbe probe = new DrawProbe();

        public FarWatchLoopedDebrisClockTests()
        {
            OptimizerRepeatPassSweepTests.Reset();
            ParsekLog.ResetTestOverrides();
            ParsekLog.VerboseOverrideForTesting = true;
            ParsekLog.TestSinkForTesting = line => logLines.Add(line);
            GhostPlaybackLogic.ResetForTesting();
            var host = (ParsekFlight)FormatterServices.GetUninitializedObject(typeof(ParsekFlight));
            engine = new GhostPlaybackEngine(probe) { DestroyGhostResourcesOverrideForTesting = s => { } };
            typeof(ParsekFlight).GetField("engine", BindingFlags.Instance | BindingFlags.NonPublic)
                .SetValue(host, engine);
            watch = new WatchModeController(host);
        }

        public void Dispose()
        {
            GhostPlaybackLogic.ResetForTesting();
            OptimizerRepeatPassSweepTests.Reset();
            ParsekLog.ResetTestOverrides();
            ParsekLog.SuppressLogging = true;
        }

        // Records the playback UT of the first copy a frame reaches, before any mesh work.
        private sealed class DrawProbe : IGhostPositioner
        {
            public double DrawnUT;

            public ZoneRenderingResult ApplyZoneRendering(int index, GhostPlaybackState state,
                IPlaybackTrajectory traj, double distance, double playbackUT, int protectedIndex)
            {
                DrawnUT = playbackUT;
                throw new OperationCanceledException();
            }

            public void InterpolateAndPosition(int index, IPlaybackTrajectory traj, GhostPlaybackState state, double ut, bool suppressFx) { }
            public void InterpolateAndPositionRelative(int index, IPlaybackTrajectory traj, GhostPlaybackState state, double ut, bool suppressFx, RelativeSectionPlaybackTarget target) { }
            public bool TryPositionFromBodyFixedPrimary(int index, IPlaybackTrajectory traj, GhostPlaybackState state, double playbackUT, RelativeSectionPlaybackTarget target, out double a, out double b) { a = b = double.NaN; return false; }
            public void PositionAtPoint(int index, IPlaybackTrajectory traj, GhostPlaybackState state, TrajectoryPoint point) { }
            public void PositionAtSurface(int index, IPlaybackTrajectory traj, GhostPlaybackState state) { }
            public void PositionFromOrbit(int index, IPlaybackTrajectory traj, GhostPlaybackState state, double ut) { }
            public void PositionLoop(int index, IPlaybackTrajectory traj, GhostPlaybackState state, double ut, bool suppressFx) { }
            public bool TryResolveExplosionAnchorPosition(int index, IPlaybackTrajectory traj, GhostPlaybackState state, out Vector3 world) { world = default(Vector3); return false; }
        }

        private static Recording Row(string id, double start, double end, int parentIdx = -1) => new Recording
        {
            RecordingId = id, VesselName = id, ExplicitStartUT = start, ExplicitEndUT = end,
            IsDebris = parentIdx >= 0, LoopSyncParentIdx = parentIdx,
            TerminalStateValue = TerminalState.Destroyed
        };

        // A stage dropped at 1000 whose predicted fall ends at 1400, 300 s past the mission's end.
        private static Recording FallingStage()
        {
            Recording stage = Row("stage", 1000, 1400, Ship);
            stage.TrackSections = new List<TrackSection>
                { new TrackSection { startUT = 1050, endUT = 1400, source = TrackSectionSource.Predicted } };
            return stage;
        }

        private static void Commit(params Recording[] rows)
        {
            foreach (Recording row in rows)
                RecordingStore.AddCommittedInternal(row);
        }

        // The ship's mission: a launch every `cadence` seconds, played [100, 1100] unless trimmed;
        // the wait between two launches when the cadence is longer, copies when `overlap` is shorter.
        private void LoopTheShip(
            double cadence, double overlap = 0, double shownStart = SpanStart, double shownEnd = SpanEnd,
            IReadOnlyList<GhostPlaybackLogic.LoopCut> cuts = null)
        {
            var unit = new GhostPlaybackLogic.LoopUnit(
                Ship, new[] { Ship }, shownStart, shownEnd, Math.Max(cadence, shownEnd - shownStart), Anchor,
                overlap > 0 ? overlap : cadence,
                new Dictionary<int, GhostPlaybackLogic.LoopUnit.MemberWindow>
                {
                    [Ship] = new GhostPlaybackLogic.LoopUnit.MemberWindow(shownStart, shownEnd)
                }, null, null, null, cuts, renderSpanEndUT: shownEnd);
            SetUnit(unit);
        }

        private void SetUnit(GhostPlaybackLogic.LoopUnit unit) => engine.SetLoopUnits(
            new GhostPlaybackLogic.LoopUnitSet(
                new Dictionary<int, GhostPlaybackLogic.LoopUnit> { [unit.OwnerIndex] = unit },
                unit.MemberIndices.ToDictionary(i => i, i => unit.OwnerIndex)));

        private double WatchClock(int index, double ut, GhostPlaybackState state = null) =>
            watch.ResolveWatchPlaybackUT(RecordingStore.CommittedRecordings[index], state, ut, index);

        // One frame of the renderer for a rider; the UT it draws the slot's copy at, NaN when none.
        private double DrawnClock(int index, double ut, long cycle)
        {
            var rows = RecordingStore.CommittedRecordings;
            var state = new GhostPlaybackState { vesselName = rows[index].VesselName, loopCycleIndex = cycle };
            engine.ghostStates[index] = state;
            var ctx = new FrameContext
            {
                currentUT = ut, warpRate = 1f, activeVesselPos = new Vector3d(0, 0, 0),
                protectedIndex = -1, protectedLoopCycleIndex = -1, autoLoopIntervalSeconds = 30
            };
            bool active = false;
            probe.DrawnUT = double.NaN;
            try
            {
                Assert.True(engine.TryUpdateLoopSyncedDebris(
                    index, rows[index], default(TrajectoryPlaybackFlags), ctx, rows, false, false,
                    rows[index].StartUT, true, ref state, ref active));
            }
            catch (OperationCanceledException) { }
            engine.ghostStates.Remove(index);
            return probe.DrawnUT;
        }

        // ---- whose loop the watch asks ----

        // catches: a watch of a dropped stage ended a few milliseconds after it began, because the
        // stage itself is no member of the mission loop (lane FW-39, 2026-12-24_0304). It must still
        // end when the ship leaves the loop.
        [Fact]
        public void AWatchedStage_IsDrawnByItsShipsLoop_UntilTheShipLeavesIt()
        {
            Recording ship = Row("ship", SpanStart, SpanEnd);
            Commit(ship, Row("stage", DropUT, DebrisEnd, Ship), Row("other", DropUT, DebrisEnd));
            var rows = RecordingStore.CommittedRecordings;
            LoopTheShip(2000);
            Assert.Equal(Ship, engine.LoopClockOwnerOf(Stage, rows));
            Assert.Equal(Ship, engine.LoopClockOwnerOf(Ship, rows));
            Assert.True(engine.IsDrawnByALoop(Stage, rows));
            Assert.False(engine.IsDrawnByALoop(2, rows));

            LoopTheShip(2000, shownStart: DropUT + 50); // the drop is trimmed off
            Assert.Equal(Stage, engine.LoopClockOwnerOf(Stage, rows));
            Assert.False(engine.IsDrawnByALoop(Stage, rows));

            engine.SetLoopUnits(GhostPlaybackLogic.LoopUnitSet.Empty);
            Assert.False(engine.IsDrawnByALoop(Stage, rows));
            Assert.False(engine.IsDrawnByALoop(-1, rows));
        }

        // ---- the newest launch ----

        // catches: a physics tick after the next launch read at the next ship's clock for the one whose run is over. The
        // ghost states still name the old launch then; the clock does not.
        [Fact]
        public void TheNewestLaunch_IsReadOffTheClock_ForTheShipAndItsStage()
        {
            Commit(Row("ship", SpanStart, SpanEnd), Row("stage", DropUT, DebrisEnd, Ship), Row("other", DropUT, DebrisEnd));
            var rows = RecordingStore.CommittedRecordings;
            long Newest(int index, double ut) => engine.NewestLaunchOf(index, rows, ut, 30);

            LoopTheShip(1000);    // back to back
            foreach (int row in new[] { Ship, Stage })
            {
                Assert.Equal(-1, Newest(row, Anchor - 1));
                Assert.Equal(4, Newest(row, Anchor + 4999.99));
                Assert.Equal(5, Newest(row, Anchor + 5000.01));
            }
            double before = WatchClock(Ship, Anchor + 4999.99), after = WatchClock(Ship, Anchor + 5000.01);
            Assert.True(FarWatchGapDecisions.IsClockOnTheNextLaunch(after, before, 4, Newest(Ship, Anchor + 5000.01)));

            LoopTheShip(1600);    // in the wait it is still the last one's
            Assert.Equal(0, Newest(Ship, Anchor + 1300));
            LoopTheShip(1600, overlap: 300);
            Assert.Equal(4, Newest(Ship, Anchor + 1300));

            Assert.Equal(-1, Newest(2, Anchor + 1300));
            Assert.Equal(-1, Newest(-1, Anchor + 1300));
            Assert.Equal(-1, engine.NewestLaunchOf(Ship, null, Anchor + 1300, 30));
            engine.SetLoopUnits(GhostPlaybackLogic.LoopUnitSet.Empty);
            Recording own = RecordingStore.CommittedRecordings[2];    // on its own loop
            own.LoopPlayback = true;
            own.Points.Add(new TrajectoryPoint { ut = DropUT });
            own.Points.Add(new TrajectoryPoint { ut = DebrisEnd });
            Assert.True(Newest(2, DebrisEnd + 100000.0) > 0);
        }

        // ---- one launch at a time ----

        [Theory]
        [InlineData(0)]
        [InlineData(3)]
        public void MissionMember_TheStageStandsWhereTheEngineDrawsIt(long cycle)
        {
            Commit(Row("ship", SpanStart, SpanEnd), Row("stage", DropUT, DebrisEnd, Ship));
            LoopTheShip(cadence: 1600);
            double launch = Anchor + cycle * 1600;

            foreach (double at in new[] { 200.0, 250.0, 399.0 })
            {
                Assert.Equal(SpanStart + at, WatchClock(Stage, launch + at), 6);
                Assert.Equal(SpanStart + at, DrawnClock(Stage, launch + at, cycle), 6);
            }
            Assert.Contains(logLines, l => l.Contains("[CameraFollow]")
                && l.Contains("Watch UT resolved via looping parent's clock: rec #1 parent #0"));
        }

        // Past its own end the clock runs on, so the follow holds at the end of the path (the row's
        // window is behind the clock) and the next launch plays it again.
        [Fact]
        public void MissionMember_PastItsOwnEnd_TheClockIsPastTheRow_AndTheNextLaunchPlaysItAgain()
        {
            Commit(Row("ship", SpanStart, SpanEnd), Row("stage", DropUT, DebrisEnd, Ship));
            LoopTheShip(cadence: 1600);

            Assert.Equal(700.0, WatchClock(Stage, Anchor + 600), 6);
            Assert.True(FarWatchGapDecisions.IsPastRecordingEnd(
                WatchClock(Stage, Anchor + 600), DropUT, DebrisEnd));
            // between two launches the mission's clock is parked at its end, as for its members
            Assert.Equal(SpanEnd, WatchClock(Stage, Anchor + 1300), 6);
            Assert.Equal(WatchClock(Ship, Anchor + 1300), WatchClock(Stage, Anchor + 1300), 6);
            Assert.True(double.IsNaN(DrawnClock(Stage, Anchor + 1300, 0)));
            Assert.Equal(DropUT + 10, WatchClock(Stage, Anchor + 1600 + 210), 6);
        }

        [Fact]
        public void MissionMember_WithAWaitCutOut_FollowsTheShortenedClock()
        {
            Commit(Row("ship", SpanStart, SpanEnd), Row("stage", DropUT, DebrisEnd, Ship));
            LoopTheShip(cadence: 1600,
                cuts: new[] { new GhostPlaybackLogic.LoopCut { StartUT = 150, LengthSeconds = 100 } });

            Assert.Equal(DropUT + 20, WatchClock(Stage, Anchor + 120), 6);
            Assert.Equal(DropUT + 20, DrawnClock(Stage, Anchor + 120, 0), 6);
        }

        // The mission ended at 1100; the stage still falls, in a mission whose launches are all alike
        // (a copy per launch) and in one with a cut (one copy, until the next launch).
        [Theory]
        [InlineData(false)]
        [InlineData(true)]
        public void StageStillFallingAfterTheMissionsEnd_KeepsFalling(bool withACut)
        {
            Commit(Row("ship", SpanStart, SpanEnd), FallingStage());
            double cut = withACut ? 100 : 0;
            LoopTheShip(cadence: 1600, cuts: withACut
                ? new[] { new GhostPlaybackLogic.LoopCut { StartUT = 150, LengthSeconds = cut } } : null);
            double at = Anchor + 1100 - cut;

            Assert.Equal(1200.0, WatchClock(Stage, at), 6);
            Assert.Equal(1200.0, DrawnClock(Stage, at, 0), 6);
            // it came down at 1400: nothing drawn, and the clock or the game's is past the row
            Assert.True(double.IsNaN(DrawnClock(Stage, at + 250, 0)));
            Assert.True(FarWatchGapDecisions.IsPastRecordingEnd(WatchClock(Stage, at + 250), 1000, 1400));
        }

        // ---- the parent is outside the loop at that instant ----

        [Fact]
        public void BeforeTheFirstLaunch_TheGamesClock_AsForAMember()
        {
            Commit(Row("ship", SpanStart, SpanEnd), Row("stage", DropUT, DebrisEnd, Ship));
            LoopTheShip(cadence: 1600);
            Assert.Equal(Anchor - 50, WatchClock(Stage, Anchor - 50));
            Assert.Equal(Anchor - 50, WatchClock(Ship, Anchor - 50));
        }

        // The stage fell off a part of the flight the mission does not show: the engine never draws it.
        [Theory]
        [InlineData(400, 1100)]
        [InlineData(100, 250)]
        public void DroppedOutsideTheShownPart_TheGamesClock(double shownStart, double shownEnd)
        {
            Commit(Row("ship", SpanStart, SpanEnd), Row("stage", DropUT, DebrisEnd, Ship));
            LoopTheShip(cadence: 1600, shownStart: shownStart, shownEnd: shownEnd);
            Assert.Equal(Anchor + 60, WatchClock(Stage, Anchor + 60));
            Assert.True(double.IsNaN(DrawnClock(Stage, Anchor + 60, 0)));
        }

        // ---- overlapping launches ----

        [Fact]
        public void OverlappingLaunches_TheWatchedCopysClock_ElseTheNewest()
        {
            Commit(Row("ship", SpanStart, SpanEnd), Row("stage", DropUT, DebrisEnd, Ship));
            LoopTheShip(cadence: 1000, overlap: 150);
            // the stage of launch n drops at Anchor + 200 + 150 n and flies 200 s
            double drop1 = Anchor + 200 + 150;
            double now = drop1 + 20;   // launch 0's copy is 170 s down, launch 1's 20 s

            Assert.Equal(DropUT + 20, WatchClock(Stage, now), 6);
            Assert.Equal(DropUT + 20, WatchClock(Stage, now, new GhostPlaybackState { loopCycleIndex = 1 }), 6);
            Assert.Equal(DropUT + 170, WatchClock(Stage, now, new GhostPlaybackState { loopCycleIndex = 0 }), 6);
            Assert.Equal(DropUT + 20, DrawnClock(Stage, now, 1), 6);
            // launch 0's copy ended: the newest again
            Assert.Equal(DropUT + 60, WatchClock(Stage, now + 40, new GhostPlaybackState { loopCycleIndex = 0 }), 6);
        }

        // ---- a parent that loops by itself ----

        [Fact]
        public void ParentLoopsByItself_TheParentsOwnLoop()
        {
            Recording ship = Row("ship", SpanStart, SpanEnd);
            ship.LoopPlayback = true;
            ship.LoopIntervalSeconds = 1500;
            ship.LoopTimeUnit = LoopTimeUnit.Sec;
            ship.Points = new List<TrajectoryPoint>
                { new TrajectoryPoint { ut = SpanStart }, new TrajectoryPoint { ut = SpanEnd } };
            Commit(ship, Row("stage", DropUT, DebrisEnd, Ship));
            engine.SetLoopUnits(GhostPlaybackLogic.LoopUnitSet.Empty);
            double launch = SpanStart + 4 * 1500;

            Assert.Equal(DropUT + 30, WatchClock(Stage, launch + 230), 6);
            Assert.Equal(DropUT + 30, DrawnClock(Stage, launch + 230, 4), 6);
        }

        // ---- debris that rides no loop ----

        [Fact]
        public void UnloopedParent_OrNoParent_TheGamesClock()
        {
            Commit(Row("ship", SpanStart, SpanEnd), Row("stage", DropUT, DebrisEnd, Ship),
                Row("stray", DropUT, DebrisEnd), Row("bad", DropUT, DebrisEnd, 99));
            engine.SetLoopUnits(GhostPlaybackLogic.LoopUnitSet.Empty);
            foreach (int index in new[] { Stage, 2, 3 })
                Assert.Equal(DropUT + 11, WatchClock(index, DropUT + 11));
            LoopTheShip(cadence: 1600);
            Assert.Equal(Anchor + 211, WatchClock(2, Anchor + 211));
            Assert.Equal(Anchor + 211, WatchClock(3, Anchor + 211));
            // a stage the mission holds as a member keeps the member's clock
            Assert.False(engine.TryResolveLoopRiderPlaybackUT(
                Ship, RecordingStore.CommittedRecordings, Anchor + 211, 30, -1, out double raw, out _));
            Assert.Equal(Anchor + 211, raw);
        }

        // ---- debris of debris ----

        // The optimizer names the ship as the loop parent of every generation, so a piece of a
        // dropped stage rides the ship's clock, never the stage's.
        [Fact]
        public void DebrisOfDebris_RidesTheShipsClock()
        {
            var tree = new RecordingTree { Id = "t", TreeName = "t", RootRecordingId = "ship" };
            Recording ship = Row("ship", SpanStart, SpanEnd), stage = Row("stage", DropUT, DebrisEnd),
                piece = Row("piece", 350, 420);
            uint pid = 0;
            foreach (Recording row in new[] { ship, stage, piece })
            {
                row.TreeId = "t";
                row.VesselPersistentId = ++pid;
            }
            stage.IsDebris = piece.IsDebris = true;
            stage.ParentAnchorRecordingId = "ship";
            piece.ParentAnchorRecordingId = "stage";
            foreach (Recording row in new[] { ship, stage, piece })
                tree.AddOrReplaceRecording(row);
            RecordingStore.AddCommittedTreeForTesting(tree);
            Commit(ship, stage, piece);
            CommittedListOptimizer.PopulateLoopSyncParentIndices(RecordingStore.CommittedRecordings.ToList());
            Assert.Equal(Ship, stage.LoopSyncParentIdx);
            Assert.Equal(Ship, piece.LoopSyncParentIdx);
            // the anchor rules of parent-anchored debris are not the point here
            piece.ParentAnchorRecordingId = null;
            LoopTheShip(cadence: 1600);

            Assert.Equal(360.0, WatchClock(2, Anchor + 260), 6);
            Assert.Equal(360.0, DrawnClock(2, Anchor + 260, 0), 6);
        }

        // ---- the flight the lane V3S flew ----

        [Fact]
        public void Duna3Fixture_EveryDroppedStageOfTheLoop_StandsWhereTheEngineDrawsIt()
        {
            int checkedRiders = 0, drawnFrames = 0;
            bool sawTheLanesStage = false;
            using (var stock = new StockReaimBodies())
            {
                GhostPlaybackLogic.LoopUnit unit = DepartureTurnLaneSyncTests.Unit(
                    "duna3-landing-stock", 149661300.0, out _);
                SetUnit(unit);
                var rows = RecordingStore.CommittedRecordings;
                for (int i = 0; i < rows.Count; i++)
                {
                    int parent = rows[i].LoopSyncParentIdx;
                    if (parent < 0 || unit.MemberIndices.Contains(i) || !unit.MemberIndices.Contains(parent)
                        || !(rows[i].EndUT > rows[i].StartUT))
                        continue;
                    for (long cycle = 0; cycle < 2; cycle++)
                        for (int step = 1; step < 10; step++)
                        {
                            double live = LiveUTOf(unit, parent,
                                rows[i].StartUT + step * 0.1 * (rows[i].EndUT - rows[i].StartUT), cycle);
                            double clock = WatchClock(i, live), drawn = DrawnClock(i, live, cycle);
                            Assert.NotEqual(live, clock);
                            Assert.Equal(WatchClock(parent, live), clock, 6);
                            // a stretch the loop leaves out: the clock jumped past the row, nothing is drawn
                            if (double.IsNaN(drawn))
                                Assert.True(clock > rows[i].EndUT, "row " + i + " not drawn at " + clock);
                            else
                                Assert.Equal(drawn, clock, 6);
                            drawnFrames += double.IsNaN(drawn) ? 0 : 1;
                        }
                    if (rows[i].EndUT > 66368960 && rows[i].EndUT < 66368970)
                        sawTheLanesStage = true;
                    checkedRiders++;
                }
            }
            Assert.True(sawTheLanesStage, "the stage the lane watched (it ends at 66368967.29) rides the loop");
            Assert.True(drawnFrames >= 18, "riders=" + checkedRiders + " drawn frames=" + drawnFrames);
        }

        // The live UT the parent's clock reads `recordedUT` at in launch `cycle`: the clock never runs
        // backwards inside one launch.
        private double LiveUTOf(GhostPlaybackLogic.LoopUnit unit, int parent, double recordedUT, long cycle)
        {
            double lo = unit.PhaseAnchorUT + cycle * unit.CadenceSeconds;
            double hi = lo + 0.999 * unit.CadenceSeconds;
            Recording row = RecordingStore.CommittedRecordings[parent];
            for (int n = 0; n < 80; n++)
            {
                double at = 0.5 * (lo + hi);
                bool known = engine.TryResolveUnitMemberPlaybackUT(parent, at, row.StartUT, row.EndUT, out double ut);
                if (known && ut >= recordedUT)
                    hi = at;
                else
                    lo = at;
            }
            return hi;
        }
    }
}
