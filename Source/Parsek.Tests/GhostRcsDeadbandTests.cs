using System.Collections.Generic;
using Xunit;

namespace Parsek.Tests
{
    /// <summary>
    /// A ghost draws no RCS puffs for a recorded power its recorder's throttle deadband cannot
    /// tell from silence (todo GHOST-RCS-PUFFS-BELOW-DEADBAND).
    /// </summary>
    [Collection("Sequential")]
    public class GhostRcsDeadbandTests : System.IDisposable
    {
        private readonly List<string> logLines = new List<string>();

        public GhostRcsDeadbandTests()
        {
            ParsekLog.ResetTestOverrides();
            ParsekLog.VerboseOverrideForTesting = true;
            ParsekLog.TestSinkForTesting = line => logLines.Add(line);
        }

        public void Dispose() => ParsekLog.ResetTestOverrides();

        private const uint Pid = 10668187u;

        [Theory]
        // The Mun lander's pod (8 nozzles, all active): the 1,348 s stretch at 0.013 and the
        // other sub-deadband values of its recording draw nothing.
        [InlineData(0.0133796325f, 8, 8, 0f)]
        [InlineData(0.0293588415f, 8, 8, 0f)]
        [InlineData(0.05f, 8, 8, 0f)]
        // Above the deadband the recorded power is within it of the real one: something fires.
        [InlineData(0.0673f, 8, 8, 0.0673f)]
        [InlineData(0.424f, 8, 8, 0.424f)]
        [InlineData(1f, 1, 1, 1f)]
        // Nothing, or garbage, stays nothing.
        [InlineData(0f, 8, 8, 0f)]
        [InlineData(-0.2f, 8, 8, -0.2f)]
        // A variant block: the other variants' nozzles come out first. ReStock's 18 transforms
        // with 4 active, one nozzle at 0.711 records 0.0395: a real puff, drawn.
        [InlineData(0.0395f, 18, 4, 0.0395f)]
        // RCSBlock.v2 (9, 4 active): 0.02 is 0.045 on the active nozzles, still dither.
        [InlineData(0.02f, 9, 4, 0f)]
        // Counts that make no sense leave the mean as it is.
        [InlineData(0.04f, 3, 0, 0f)]
        [InlineData(0.04f, 3, 4, 0f)]
        public void DrawnPower_IsZeroAtOrBelowTheRecorderDeadband(
            float recorded, int nozzles, int active, float expected)
        {
            float drawn = GhostEngineFxPower.RcsDrawnPower(recorded, nozzles, active);
            if (float.IsNaN(expected)) Assert.True(float.IsNaN(drawn));
            else Assert.Equal(expected, drawn);
        }

        [Fact]
        public void DrawnPower_NaN_IsNotBelowTheDeadband()
        {
            Assert.False(GhostEngineFxPower.IsRcsPowerBelowDeadband(float.NaN, 8, 8));
            Assert.True(float.IsNaN(GhostEngineFxPower.RcsDrawnPower(float.NaN, 8, 8)));
        }

        [Fact]
        public void TheDeadband_IsTheRecordersThrottleDeadband()
        {
            Assert.Equal(0.05f, GhostEngineFxPower.RcsRecorderThrottleDeadband);
            var events = new List<PartEvent>();
            var active = new HashSet<ulong>();
            var last = new Dictionary<ulong, float>();
            ulong key = FlightRecorder.EncodeEngineKey(Pid, 0);
            FlightRecorder.CheckRcsTransition(key, Pid, 0, "mk1-3pod", true, 0.424f, active, last, 1.0, events);
            // A fall inside the deadband writes nothing; one past it writes a throttle.
            FlightRecorder.CheckRcsTransition(key, Pid, 0, "mk1-3pod", true, 0.39f, active, last, 2.0, events);
            Assert.Single(events);
            FlightRecorder.CheckRcsTransition(key, Pid, 0, "mk1-3pod", true, 0.36f, active, last, 3.0, events);
            Assert.Equal(2, events.Count);
            Assert.Equal(PartEventType.RCSThrottle, events[1].eventType);
        }

        private static GhostPlaybackState StateWith(RcsGhostInfo info)
            => new GhostPlaybackState
            {
                rcsInfos = new Dictionary<ulong, RcsGhostInfo>
                {
                    [FlightRecorder.EncodeEngineKey(info.partPersistentId, info.moduleIndex)] = info,
                },
            };

        private static PartEvent Evt(PartEventType type, float value)
            => new PartEvent
            {
                ut = 21773.27, eventType = type, partPersistentId = Pid, moduleIndex = 0,
                value = value, partName = "mk1-3pod",
            };

        [Fact]
        public void Apply_ASubDeadbandThrottle_LeavesTheModuleDark_AndLogsIt()
        {
            var info = new RcsGhostInfo
            {
                partPersistentId = Pid, moduleIndex = 0, recordedNozzles = 8, activeNozzles = 8,
                currentPower = 0.424f,
            };
            GhostPlaybackState state = StateWith(info);

            GhostPartEventOutcome outcome = GhostPlaybackLogic.SetRcsEmissionWithOutcome(
                state, Evt(PartEventType.RCSThrottle, 0.0133796325f), 0.0133796325f);

            Assert.Equal(GhostPartEventOutcome.Applied, outcome);
            Assert.Equal(0f, info.currentPower);
            Assert.Contains(logLines, l => l.Contains("[GhostVisual]")
                && l.Contains("RCS below recorder deadband, no puffs: pid=10668187 midx=0 nozzles=8/8 recorded=0.013")
                && l.Contains("deadband=0.05 event=RCSThrottle ut=21773.27"));
            // A dark module is not restored after an FX suppression.
            Assert.Empty(GhostPlaybackLogic.CollectDeferredRcsPowerRestores(state));
        }

        [Fact]
        public void Apply_AStopOrAZeroActivation_LogsNoDeadbandLine()
        {
            var info = new RcsGhostInfo { partPersistentId = Pid, recordedNozzles = 8, activeNozzles = 8 };
            GhostPlaybackState state = StateWith(info);
            GhostPlaybackLogic.SetRcsEmissionWithOutcome(state, Evt(PartEventType.RCSActivated, 0f), 0f);
            GhostPlaybackLogic.SetRcsEmissionWithOutcome(state, Evt(PartEventType.RCSStopped, 0f), 0f);
            Assert.Equal(0f, info.currentPower);
            Assert.DoesNotContain(logLines, l => l.Contains("RCS below recorder deadband"));
        }

        [Fact]
        public void Glow_ASubDeadbandRcsPower_TargetsNoGlow()
        {
            var info = new RcsGhostInfo { partPersistentId = Pid, recordedNozzles = 8, activeNozzles = 8 };
            GhostPlaybackState state = StateWith(info);
            Assert.Equal(0f, GhostPlaybackLogic.RcsDrawnPowerFor(state, Evt(PartEventType.RCSThrottle, 0.013f), 0.013f));
            Assert.Equal(0.4f, GhostPlaybackLogic.RcsDrawnPowerFor(state, Evt(PartEventType.RCSThrottle, 0.4f), 0.4f));
            // No RCS info for the module: the mean is its own power.
            Assert.Equal(0f, GhostPlaybackLogic.RcsDrawnPowerFor(new GhostPlaybackState(), Evt(PartEventType.RCSThrottle, 0.03f), 0.03f));
            // The ReStock variant block keeps a real single-nozzle puff.
            var block = new RcsGhostInfo { partPersistentId = Pid, recordedNozzles = 18, activeNozzles = 4 };
            Assert.Equal(0.0395f, GhostPlaybackLogic.RcsDrawnPowerFor(StateWith(block), Evt(PartEventType.RCSThrottle, 0.0395f), 0.0395f));
            // PP-81 `2026-12-28_2056`, Sterling's cluster thruster: one of the 57 nozzles in its model
            // is shown and fires at full power.
            var cluster = new RcsGhostInfo { partPersistentId = Pid, recordedNozzles = 57, activeNozzles = 1 };
            Assert.Equal(0.0175f, GhostPlaybackLogic.RcsDrawnPowerFor(StateWith(cluster), Evt(PartEventType.RCSActivated, 0.0175f), 0.0175f));
        }
    }
}
