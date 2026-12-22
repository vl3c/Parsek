using System;
using System.Collections;
using System.Collections.Generic;
using System.Reflection;
using Xunit;

namespace Parsek.Tests
{
    /// <summary>
    /// The global Auto-loop queue leaves out the members of a looped mission, everywhere it is built:
    /// the flight engine that draws the ghosts, the watch camera's host and the map's copies (todo
    /// LOOP-CRASH-LATE-AND-AUTO-QUEUE).
    /// </summary>
    [Collection("Sequential")]
    public class AutoLoopQueueUnitExclusionTests : IDisposable
    {
        private const BindingFlags I = BindingFlags.Instance | BindingFlags.NonPublic | BindingFlags.Public;
        private readonly List<string> logLines = new List<string>();

        public AutoLoopQueueUnitExclusionTests() => Reset();
        public void Dispose() => Reset();

        private static void Reset()
        {
            ParsekLog.ResetTestOverrides();
            ParsekLog.SuppressLogging = true;
            RecordingStore.SuppressLogging = true;
            RecordingStore.ResetForTesting();
        }

        private static Recording Auto(string id, double start, double end)
        {
            var r = new Recording
            {
                RecordingId = id, VesselName = id, LoopPlayback = true, LoopTimeUnit = LoopTimeUnit.Auto,
            };
            r.Points.Add(new TrajectoryPoint { ut = start, bodyName = "Kerbin" });
            r.Points.Add(new TrajectoryPoint { ut = end, bodyName = "Kerbin" });
            return r;
        }

        // Row 0 is looped by its mission, row 1 by its own Auto loop.
        private static GhostPlaybackLogic.LoopUnitSet FirstRowsMissionLoops() => new GhostPlaybackLogic.LoopUnitSet(
            new Dictionary<int, GhostPlaybackLogic.LoopUnit>
            {
                { 0, new GhostPlaybackLogic.LoopUnit(ownerIndex: 0, memberIndices: new[] { 0 },
                    spanStartUT: 1000.0, spanEndUT: 1020.0, cadenceSeconds: 60.0, phaseAnchorUT: 1000.0) },
            },
            new Dictionary<int, int> { { 0, 0 } });

        private static GhostPlaybackLogic.AutoLoopLaunchSchedule Drawn(
            GhostPlaybackEngine engine, GhostPlaybackLogic.LoopUnitSet units, params IPlaybackTrajectory[] rows)
        {
            engine.SetLoopUnits(units);
            typeof(GhostPlaybackEngine).GetMethod("RebuildAutoLoopLaunchScheduleCache", I).Invoke(engine,
                new object[] { new List<IPlaybackTrajectory>(rows), LoopTiming.DefaultLoopIntervalSeconds });
            return (GhostPlaybackLogic.AutoLoopLaunchSchedule)((IDictionary)typeof(GhostPlaybackEngine)
                .GetField("autoLoopLaunchSchedules", I).GetValue(engine))[1];
        }

        [Fact]
        public void WatchHost_AnswersTheScheduleTheEngineDraws()
        {
            Recording member = Auto("member", 1000, 1020), solo = Auto("solo", 1100, 1125);
            RecordingStore.AddCommittedInternal(member);
            RecordingStore.AddCommittedInternal(solo);
            GhostPlaybackLogic.LoopUnitSet units = FirstRowsMissionLoops();
            ParsekFlight host = FlightPlaybackExplainabilityTests.CreateFlightHostForPlaybackFlagTests();
            host.engine = new GhostPlaybackEngine(null);
            host.Lane.cachedLoopUnits = units;
            FieldInfo cached = typeof(ParsekFlightPlaybackHost).GetField("cachedTrajectories", I);
            var frameRows = new List<IPlaybackTrajectory> { member, solo, null };
            cached.SetValue(host.PlaybackHost, frameRows);

            GhostPlaybackLogic.AutoLoopLaunchSchedule drawn = Drawn(host.engine, units, member, solo);
            Assert.True(host.PlaybackHost.TryGetLoopSchedule(solo, 1, out _, out double start, out _, out double interval));

            Assert.Equal(drawn.LaunchCadenceSeconds, interval, 6);
            Assert.Equal(drawn.LaunchStartUT, start, 6);
            // The frame's own trajectory list (re-aimed members included) is not rebuilt by a question.
            Assert.Equal(3, frameRows.Count);
        }

        [Fact]
        public void MapCopies_FollowTheScheduleTheEngineDraws()
        {
            Recording member = Auto("member", 1000, 1020), solo = Auto("solo", 1100, 1125);
            GhostPlaybackLogic.LoopUnitSet units = FirstRowsMissionLoops();

            GhostPlaybackLogic.AutoLoopLaunchSchedule drawn = Drawn(new GhostPlaybackEngine(null), units, member, solo);
            Assert.True(GhostMapPresence.ResolveOverlapSchedule(
                solo, 1, new List<Recording> { member, solo }, units,
                out _, out double start, out _, out double cadence, out _));

            Assert.Equal(drawn.LaunchStartUT, start, 6);
            Assert.Equal(drawn.LaunchCadenceSeconds, cadence, 6);
        }

        // 30 s launches of a 40 s flight overlap; two rows in the queue would make it 60 s, and not.
        [Fact]
        public void MapOverlapFact_CountsTheQueueTheEngineDraws()
        {
            var rows = new List<Recording> { Auto("member", 1000, 1020), Auto("solo", 1100, 1140) };
            GhostPlaybackLogic.LoopUnitSet units = FirstRowsMissionLoops();

            Assert.True(GhostMapPresence.IsOverlapRecording(rows[1], 1, rows, units));
            Assert.True(GhostMapPresence.IsStandaloneOverlapRecording(rows[1], 1, rows, units));
            Assert.False(GhostMapPresence.IsStandaloneOverlapRecording(rows[1], 1, rows));
        }

        [Fact]
        public void EngineQueueLine_IsWrittenOnceUntilTheQueueChanges()
        {
            ParsekLog.SuppressLogging = false;
            ParsekLog.TestSinkForTesting = line => logLines.Add(line);
            ParsekLog.VerboseOverrideForTesting = true;
            var engine = new GhostPlaybackEngine(null);
            Recording a = Auto("a", 1000, 1020), b = Auto("b", 1100, 1125);
            int Lines() => logLines.FindAll(l => l.Contains("Auto loop queue rebuilt")).Count;

            Drawn(engine, GhostPlaybackLogic.LoopUnitSet.Empty, a, b);
            Drawn(engine, GhostPlaybackLogic.LoopUnitSet.Empty, a, b);
            Assert.Equal(1, Lines());

            Drawn(engine, GhostPlaybackLogic.LoopUnitSet.Empty, a, b, Auto("c", 1200, 1230));
            Assert.Equal(2, Lines());
        }
    }
}
