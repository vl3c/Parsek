using System;
using System.Collections.Generic;
using System.Linq;
using UnityEngine;
using Xunit;

namespace Parsek.Tests
{
    /// <summary>
    /// The flight-scene ghost census (docs/dev/done/plans/flight-ghost-census.md): the state decision, the
    /// line format the harness parses, the expected clock of every loop shape, and the write cadence.
    /// The mesh counts need live Unity objects and are proven by the harness lanes.
    /// </summary>
    [Collection("Sequential")]
    public class FlightGhostCensusTests : IDisposable
    {
        private readonly List<string> logLines = new List<string>();
        private float realtime = 100f;

        public FlightGhostCensusTests()
        {
            ParsekLog.ResetTestOverrides();
            ParsekLog.TestSinkForTesting = line => logLines.Add(line);
            GhostPlaybackLogic.ResetForTesting();
            DiagnosticsState.ResetForTesting();
            DiagnosticsComputation.ResetForTesting();
            GhostPlaybackEngine.RealtimeSinceStartupOverrideForTesting = () => realtime;
            GhostRenderTrace.FrameCounterOverrideForTesting = () => 1;
            ParsekSettings.CurrentOverrideForTesting = new ParsekSettings { ghostRenderTracing = true };
        }

        public void Dispose()
        {
            ParsekSettings.CurrentOverrideForTesting = null;
            GhostPlaybackEngine.RealtimeSinceStartupOverrideForTesting = null;
            GhostRenderTrace.FrameCounterOverrideForTesting = null;
            GhostPlaybackLogic.ResetForTesting();
            DiagnosticsState.ResetForTesting();
            DiagnosticsComputation.ResetForTesting();
            ParsekLog.ResetTestOverrides();
            ParsekLog.SuppressLogging = true;
        }

        private sealed class InertPositioner : IGhostPositioner
        {
            public void InterpolateAndPosition(int index, IPlaybackTrajectory traj, GhostPlaybackState state, double ut, bool suppressFx) { }
            public void InterpolateAndPositionRelative(int index, IPlaybackTrajectory traj, GhostPlaybackState state, double ut, bool suppressFx, RelativeSectionPlaybackTarget target) { }
            public bool TryPositionFromBodyFixedPrimary(int index, IPlaybackTrajectory traj, GhostPlaybackState state, double playbackUT, RelativeSectionPlaybackTarget target, out double bracketBeforeUT, out double bracketAfterUT)
            {
                bracketBeforeUT = double.NaN;
                bracketAfterUT = double.NaN;
                return false;
            }
            public void PositionAtPoint(int index, IPlaybackTrajectory traj, GhostPlaybackState state, TrajectoryPoint point) { }
            public void PositionAtSurface(int index, IPlaybackTrajectory traj, GhostPlaybackState state) { }
            public void PositionFromOrbit(int index, IPlaybackTrajectory traj, GhostPlaybackState state, double ut) { }
            public void PositionLoop(int index, IPlaybackTrajectory traj, GhostPlaybackState state, double ut, bool suppressFx) { }
            public bool TryResolveExplosionAnchorPosition(int index, IPlaybackTrajectory traj, GhostPlaybackState state, out Vector3 worldPosition)
            {
                worldPosition = default(Vector3);
                return false;
            }
            public ZoneRenderingResult ApplyZoneRendering(int index, GhostPlaybackState state, IPlaybackTrajectory traj, double distance, double playbackUT, int protectedIndex)
                => default(ZoneRenderingResult);
        }

        private static MockTrajectory Traj(string id, double start, double end)
        {
            var t = new MockTrajectory().WithTimeRange(start, end);
            t.RecordingId = id;
            t.VesselName = "V " + id;
            return t;
        }

        private static GhostPlaybackEngine Engine() => new GhostPlaybackEngine(new InertPositioner());

        private static FrameContext At(double ut) => new FrameContext
        {
            currentUT = ut, warpRate = 1f, autoLoopIntervalSeconds = 30, protectedIndex = -1
        };

        private static GhostPlaybackLogic.LoopUnitSet SetOf(GhostPlaybackLogic.LoopUnit unit) =>
            new GhostPlaybackLogic.LoopUnitSet(
                new Dictionary<int, GhostPlaybackLogic.LoopUnit> { [unit.OwnerIndex] = unit },
                unit.MemberIndices.ToDictionary(i => i, i => unit.OwnerIndex));

        private static void AssertExpected(
            GhostPlaybackEngine engine, List<IPlaybackTrajectory> trajs, int index, double ut, double sampleUT)
        {
            Assert.True(engine.TryResolveCensusExpectedUT(index, trajs, At(ut), out double got),
                "not expected at ut " + ut);
            Assert.Equal(sampleUT, got, 6);
        }

        private static void AssertNotExpected(
            GhostPlaybackEngine engine, List<IPlaybackTrajectory> trajs, int index, double ut) =>
            Assert.False(engine.TryResolveCensusExpectedUT(index, trajs, At(ut), out _), "expected at ut " + ut);

        // ---- the verdict ----

        [Theory]
        [InlineData(true, 1, false, 0, 0.0, (int)FlightGhostCensusState.Drawn, null)]
        [InlineData(false, 1, false, 0, 0.0, (int)FlightGhostCensusState.Extra, null)]
        [InlineData(false, 0, false, 0, 99.0, (int)FlightGhostCensusState.None, null)]
        // A drawn copy wins over a reason noted for another copy.
        [InlineData(true, 2, false, (int)FlightGhostCensusState.Skipped, 0.0, (int)FlightGhostCensusState.Drawn, null)]
        [InlineData(true, 0, false, (int)FlightGhostCensusState.Skipped, 99.0, (int)FlightGhostCensusState.Skipped, "why")]
        [InlineData(true, 0, false, (int)FlightGhostCensusState.Hidden, 99.0, (int)FlightGhostCensusState.Hidden, "why")]
        [InlineData(true, 0, false, (int)FlightGhostCensusState.Missing, 0.0, (int)FlightGhostCensusState.Missing, "why")]
        [InlineData(true, 0, false, 0, 4.9, (int)FlightGhostCensusState.Pending, null)]
        [InlineData(true, 0, false, 0, 5.0, (int)FlightGhostCensusState.Missing, null)]
        // A mesh that is up without one visible part is never "drawn".
        [InlineData(true, 0, true, 0, 5.0, (int)FlightGhostCensusState.Missing, "no-visible-parts")]
        public void Classify_EveryCase(
            bool expected, int meshes, bool withoutParts, int noted, double seconds, int state, string reason)
        {
            var input = new FlightGhostCensusInput
            {
                Expected = expected, DrawnMeshes = meshes, MeshUpWithoutParts = withoutParts,
                NotedState = (FlightGhostCensusState)noted, NotedReason = noted == 0 ? null : "why",
                UnexplainedSeconds = seconds
            };
            Assert.Equal((FlightGhostCensusState)state, FlightGhostCensus.Classify(input, out string got));
            Assert.Equal(reason, got);
        }

        [Fact]
        public void StateOfSkipReason_EverySkipReasonIsDecided()
        {
            var hidden = new[]
            {
                GhostPlaybackSkipReason.WarpHidden, GhostPlaybackSkipReason.ChainShadowed,
                GhostPlaybackSkipReason.AnchorReFlyUnstable
            };
            var none = new[] { GhostPlaybackSkipReason.None, GhostPlaybackSkipReason.ChainBridgeHeld };
            foreach (GhostPlaybackSkipReason reason in Enum.GetValues(typeof(GhostPlaybackSkipReason)))
            {
                FlightGhostCensusState want = none.Contains(reason) ? FlightGhostCensusState.None
                    : hidden.Contains(reason) ? FlightGhostCensusState.Hidden
                    : reason == GhostPlaybackSkipReason.VisualLoadFailed ? FlightGhostCensusState.Missing
                    : FlightGhostCensusState.Skipped;
                Assert.Equal(want, FlightGhostCensus.StateOfSkipReason(reason));
            }
        }

        // ---- the line ----

        [Fact]
        public void Format_IsTheContractTheHarnessParses()
        {
            var rows = new List<FlightGhostCensusRow>
            {
                new FlightGhostCensusRow { Index = 0, RecordingId = "aaaaaaaa1111", ShortId = "aaaaaaaa", State = FlightGhostCensusState.Drawn, VisibleParts = 12, AttachedParts = 12, SnapshotParts = 14, DrawnMeshes = 1 },
                new FlightGhostCensusRow { Index = 3, RecordingId = "bbbbbbbb2222", ShortId = "bbbbbbbb", State = FlightGhostCensusState.Extra, VisibleParts = 2, AttachedParts = 3, SnapshotParts = 3, DrawnMeshes = 2 },
                new FlightGhostCensusRow { Index = 4, RecordingId = "cccccccc3333", ShortId = "cccccccc", State = FlightGhostCensusState.Skipped, VisibleParts = -1, Reason = "historical-not-replayed" },
                new FlightGhostCensusRow { Index = 5, RecordingId = "dddddddd4444", ShortId = "dddddddd", State = FlightGhostCensusState.Missing, VisibleParts = -1 },
            };
            string text = FlightGhostCensus.FormatRows(rows);
            Assert.Equal(
                "0:aaaaaaaa:drawn:12/12/14;3:bbbbbbbb:extra:2/3/3x2;4:cccccccc:skipped:-:historical-not-replayed;5:dddddddd:missing:-",
                text);
            Assert.Equal(
                "ut=1234.5 warp=4 why=change expected=3 drawn=1 hidden=0 skipped=1 pending=0 missing=1 extra=1 rows=" + text,
                FlightGhostCensus.FormatLine(1234.5, 4f, rows, text, heartbeat: false));
            Assert.Equal("-", FlightGhostCensus.FormatRows(new List<FlightGhostCensusRow>()));
            Assert.Equal(
                "name idx=3 rec=bbbbbbbb recId=bbbbbbbb2222 debris=T vessel=Big: Ship; 2 Debris",
                FlightGhostCensus.FormatNameLine(rows[1], true, "Big: Ship; 2 Debris"));
        }

        // ---- the expected clock ----

        [UnityEntryFact]
        public void Expected_OrdinaryRecording_IsItsOwnWindow()
        {
            var trajs = new List<IPlaybackTrajectory> { Traj("a", 100, 200), new MockTrajectory(), null };
            GhostPlaybackEngine engine = Engine();
            AssertNotExpected(engine, trajs, 0, 99);
            AssertExpected(engine, trajs, 0, 150, 150);
            AssertNotExpected(engine, trajs, 0, 201);
            AssertNotExpected(engine, trajs, 1, 150);
            AssertNotExpected(engine, trajs, 2, 150);
        }

        [UnityEntryFact]
        public void Expected_StandaloneLoop_IsTheLoopClock_AndNotItsPause()
        {
            // 100 s of flight, a launch every 150 s: 50 s of pause.
            var trajs = new List<IPlaybackTrajectory> { Traj("a", 100, 200).WithLoop(150) };
            GhostPlaybackEngine engine = Engine();
            AssertExpected(engine, trajs, 0, 100 + 150 * 4 + 30, 130);
            AssertNotExpected(engine, trajs, 0, 100 + 150 * 4 + 120);
        }

        [UnityEntryFact]
        public void Expected_StandaloneOverlap_IsTheNewestCopy()
        {
            var trajs = new List<IPlaybackTrajectory> { Traj("a", 100, 200).WithLoop(40) };
            AssertExpected(Engine(), trajs, 0, 100 + 40 * 5 + 10, 110);
        }

        [UnityEntryFact]
        public void Expected_UnitMember_OnlyInItsOwnSlice()
        {
            // Span [1000, 1100], a launch every 300 s from 1000.
            var unit = new GhostPlaybackLogic.LoopUnit(
                ownerIndex: 0, memberIndices: new[] { 0, 1 },
                spanStartUT: 1000, spanEndUT: 1100, cadenceSeconds: 300, phaseAnchorUT: 1000);
            var trajs = new List<IPlaybackTrajectory> { Traj("a", 1000, 1050), Traj("b", 1050, 1100) };
            GhostPlaybackEngine engine = Engine();
            engine.SetLoopUnits(SetOf(unit));
            AssertExpected(engine, trajs, 0, 1620, 1020);
            AssertNotExpected(engine, trajs, 1, 1620);
            AssertNotExpected(engine, trajs, 0, 1680);
            AssertExpected(engine, trajs, 1, 1680, 1080);
            AssertNotExpected(engine, trajs, 0, 1800);
            AssertNotExpected(engine, trajs, 1, 1800);
        }

        [UnityEntryFact]
        public void Expected_UnitSelfOverlap_NewestCopyOfTheMember()
        {
            // Span 300 s, a launch every 60 s: member 1 [1200, 1300] always has a newest copy up.
            var unit = new GhostPlaybackLogic.LoopUnit(
                ownerIndex: 0, memberIndices: new[] { 0, 1 },
                spanStartUT: 1000, spanEndUT: 1300, cadenceSeconds: 300, phaseAnchorUT: 1000,
                overlapCadenceSeconds: 60);
            var trajs = new List<IPlaybackTrajectory> { Traj("a", 1000, 1200), Traj("b", 1200, 1300) };
            GhostPlaybackEngine engine = Engine();
            engine.SetLoopUnits(SetOf(unit));
            AssertExpected(engine, trajs, 0, 2030, 1000 + (2030 - 1000) % 60);
            AssertExpected(engine, trajs, 1, 2030, 1200 + (2030 - 1200) % 60);
        }

        private static List<IPlaybackTrajectory> ParentWithDebris(out GhostPlaybackLogic.LoopUnit unit)
        {
            unit = new GhostPlaybackLogic.LoopUnit(
                ownerIndex: 0, memberIndices: new[] { 0 },
                spanStartUT: 1000, spanEndUT: 1100, cadenceSeconds: 300, phaseAnchorUT: 1000);
            MockTrajectory debris = Traj("booster", 1030, 1060);
            debris.IsDebris = true;
            debris.LoopSyncParentIdx = 0;
            return new List<IPlaybackTrajectory> { Traj("core", 1000, 1100), debris };
        }

        [UnityEntryFact]
        public void Expected_DebrisOfALoopedMission_FollowsItsParent()
        {
            List<IPlaybackTrajectory> trajs = ParentWithDebris(out GhostPlaybackLogic.LoopUnit unit);
            GhostPlaybackEngine engine = Engine();
            engine.SetLoopUnits(SetOf(unit));
            AssertNotExpected(engine, trajs, 1, 1610);
            AssertExpected(engine, trajs, 1, 1640, 1040);
            AssertNotExpected(engine, trajs, 1, 1670);
        }

        [UnityEntryFact]
        public void Expected_DebrisDroppedOutsideTheParentsShownPart_IsNot()
        {
            List<IPlaybackTrajectory> trajs = ParentWithDebris(out _);
            var unit = new GhostPlaybackLogic.LoopUnit(
                ownerIndex: 0, memberIndices: new[] { 0 },
                spanStartUT: 1000, spanEndUT: 1100, cadenceSeconds: 300, phaseAnchorUT: 1000,
                overlapCadenceSeconds: 300,
                memberWindows: new Dictionary<int, GhostPlaybackLogic.LoopUnit.MemberWindow>
                {
                    { 0, new GhostPlaybackLogic.LoopUnit.MemberWindow(1050, 1100) }
                });
            GhostPlaybackEngine engine = Engine();
            engine.SetLoopUnits(SetOf(unit));
            AssertNotExpected(engine, trajs, 1, 1640);
        }

        [UnityEntryFact]
        public void Expected_DebrisOfAStandaloneLoop_FollowsItsParent()
        {
            List<IPlaybackTrajectory> trajs = ParentWithDebris(out _);
            ((MockTrajectory)trajs[0]).WithLoop(150);
            GhostPlaybackEngine engine = Engine();
            AssertExpected(engine, trajs, 1, 1000 + 150 * 3 + 40, 1040);
            AssertNotExpected(engine, trajs, 1, 1000 + 150 * 3 + 80);
        }

        // ---- the frame ----

        private List<string> CensusLines(string kind = "ut=") =>
            logLines.Where(l => l.Contains("[GhostCensus] " + kind)).ToList();

        private static TrajectoryPlaybackFlags Skip(string id, GhostPlaybackSkipReason reason, double endUT) =>
            new TrajectoryPlaybackFlags
            {
                recordingId = id, chainEndUT = endUT, skipGhost = true, skipReason = reason
            };

        /// <summary>
        /// The bug LDL-1 was built for: the boosters of a looped mission were left out by the host as
        /// "historical", so nothing asked for them. The census names them because their clock does.
        /// </summary>
        [UnityEntryFact]
        public void Frame_LoopedDebrisTheHostLeavesOut_IsARowWithItsReason()
        {
            List<IPlaybackTrajectory> trajs = ParentWithDebris(out GhostPlaybackLogic.LoopUnit unit);
            GhostPlaybackEngine engine = Engine();
            engine.SetLoopUnits(SetOf(unit));
            var flags = new[]
            {
                Skip("core", GhostPlaybackSkipReason.PlaybackDisabled, 1100),
                Skip("booster", GhostPlaybackSkipReason.HistoricalNotReplayed, 1060)
            };
            engine.UpdatePlayback(trajs, flags, At(1640));

            string line = Assert.Single(CensusLines());
            Assert.Contains("[Parsek][INFO][GhostCensus] ut=1640.0 warp=1 why=change expected=2 drawn=0 hidden=0 skipped=2 ", line);
            Assert.Contains(";1:booster:skipped:-:" + GhostPlaybackSkipReason.HistoricalNotReplayed.ToLogToken(), line);
            Assert.Contains(CensusLines("name "), l => l.Contains("idx=1 rec=booster recId=booster debris=T vessel=V booster"));
        }

        [UnityEntryFact]
        public void Frame_WritesOnAChangeAndOnTheHeartbeat_NotEveryLook()
        {
            var trajs = new List<IPlaybackTrajectory> { Traj("a", 100, 200) };
            var flags = new[] { Skip("a", GhostPlaybackSkipReason.PlaybackDisabled, 200) };
            GhostPlaybackEngine engine = Engine();
            for (int frame = 0; frame < 20; frame++, realtime += 0.5f)
                engine.UpdatePlayback(trajs, flags, At(150));
            Assert.Single(CensusLines());

            engine.UpdatePlayback(trajs, flags, At(150));
            Assert.Equal(2, CensusLines().Count);
            Assert.Contains("why=heartbeat", CensusLines()[1]);
            Assert.Single(CensusLines("name "));

            // Past its end: no row, and the emptied census is itself a change. A look within the
            // sample interval sees nothing.
            realtime += 0.1f;
            engine.UpdatePlayback(trajs, flags, At(250));
            Assert.Equal(2, CensusLines().Count);
            realtime += 0.2f;
            engine.UpdatePlayback(trajs, flags, At(250));
            Assert.Equal(3, CensusLines().Count);
            Assert.EndsWith("expected=0 drawn=0 hidden=0 skipped=0 pending=0 missing=0 extra=0 rows=-", CensusLines()[2]);
        }

        [UnityEntryFact]
        public void Frame_WithTracingOff_WritesNothing()
        {
            ParsekSettings.CurrentOverrideForTesting = new ParsekSettings { ghostRenderTracing = false };
            Engine().UpdatePlayback(
                new List<IPlaybackTrajectory> { Traj("a", 100, 200) },
                new[] { Skip("a", GhostPlaybackSkipReason.PlaybackDisabled, 200) }, At(150));
            Assert.DoesNotContain(logLines, l => l.Contains("[GhostCensus]"));
        }

        /// <summary>A rival's engine beside the player's: two sets of rows under the same index numbers
        /// would read as one flight's in the harness.</summary>
        [UnityEntryFact]
        public void Frame_OfASecondEngine_WritesNothing()
        {
            var trajs = new List<IPlaybackTrajectory> { Traj("a", 100, 200) };
            var flags = new[] { Skip("a", GhostPlaybackSkipReason.HostFiltered, 200) };
            new GhostPlaybackEngine(new InertPositioner(), new GhostSpawnFrameBudgetTests.NullSink())
                .UpdatePlayback(trajs, flags, At(150));
            Assert.Empty(CensusLines());

            Engine().UpdatePlayback(trajs, flags, At(150));
            Assert.Contains("skipped=1 ", Assert.Single(CensusLines()));
        }
    }
}
