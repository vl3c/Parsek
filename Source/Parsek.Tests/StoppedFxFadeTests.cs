using System;
using System.Collections.Generic;
using Xunit;

namespace Parsek.Tests
{
    /// <summary>
    /// When the particles of a stopped ghost engine or thruster fade and when they are cleared
    /// (todo GHOST-FLAME-GONE-AT-ENGINE-STOP).
    /// </summary>
    [Collection("Sequential")]
    public class StoppedFxFadeTests : IDisposable
    {
        private const uint Pid = 100000u;
        private readonly List<string> logLines = new List<string>();

        public StoppedFxFadeTests()
        {
            ParsekLog.TestSinkForTesting = line => logLines.Add(line);
            ParsekLog.VerboseOverrideForTesting = true;
        }

        public void Dispose()
        {
            ParsekLog.ResetTestOverrides();
        }

        [Theory]
        [InlineData(true, false, 100.0, 100.0, true)]    // the frame that consumes a live stop
        [InlineData(true, false, 99.1, 100.0, true)]     // a slow or physics-warp frame
        [InlineData(true, false, 98.9, 100.0, false)]    // a catch-up: the ghost was elsewhere
        [InlineData(false, false, 100.0, 100.0, false)]  // a hidden prime, a seam prefix
        [InlineData(true, true, 100.0, 100.0, false)]    // out of FX range, warp-suppressed
        public void OnlyAFreshLiveStopFades(bool transient, bool suppressed, double eventUT, double currentUT, bool fades)
        {
            double fadeUT = GhostPlaybackLogic.ResolveStoppedFxFadeUT(transient, suppressed, eventUT, currentUT);
            if (fades) Assert.Equal(currentUT, fadeUT);
            else Assert.True(double.IsNaN(fadeUT));
        }

        [Theory]
        [InlineData(100.0, 100.0, false)]  // paused
        [InlineData(100.0, 100.02, false)]
        [InlineData(100.0, 101.5, true)]   // a warp
        [InlineData(100.0, 99.9, true)]    // a loop restart, a rewind
        public void AJumpOfTheClockLeavesTheFadeBehind(double lastWalkUT, double currentUT, bool left)
            => Assert.Equal(left, GhostPlaybackLogic.HasClockLeftStoppedFx(lastWalkUT, currentUT));

        [Fact]
        public void TheWalkFollowsAFadeAndDropsItOnAJump()
        {
            GhostPlaybackState state = ThrusterState();
            GhostPlaybackLogic.KeepOrClearStoppedFx(state, 50.0);
            Assert.True(double.IsNaN(state.stoppedFxFadeUT));   // nothing stopped yet

            state.stoppedFxFadeUT = 50.0;
            GhostPlaybackLogic.KeepOrClearStoppedFx(state, 50.5);
            Assert.Equal(50.5, state.stoppedFxFadeUT);
            Assert.DoesNotContain(logLines, l => l.Contains("Stopped FX cleared"));

            GhostPlaybackLogic.KeepOrClearStoppedFx(state, 80.0);
            Assert.True(double.IsNaN(state.stoppedFxFadeUT));
            Assert.Contains(logLines, l => l.Contains("[GhostVisual]") && l.Contains("Stopped FX cleared on a clock jump")
                && l.Contains("from=50.50 to=80.00"));
        }

        [Theory]
        [InlineData(PartEventType.RCSStopped, 100.0, true, true)]
        [InlineData(PartEventType.RCSStopped, 90.0, true, false)]
        [InlineData(PartEventType.RCSStopped, 100.0, false, false)]
        [InlineData(PartEventType.RCSThrottle, 100.0, true, true)]
        public void ARecordedStopHandsItsFadeToTheThruster(PartEventType type, double eventUT, bool transient, bool fades)
        {
            GhostPlaybackState state = ThrusterState();
            Apply(state, type, 0f, eventUT, 100.0, transient);
            Assert.Equal(fades, !double.IsNaN(state.stoppedFxFadeUT));
        }

        [Fact]
        public void ANozzleAMaskLeavesOutFadesToo()
        {
            GhostPlaybackState state = ThrusterState();
            Apply(state, PartEventType.RCSActivated, 1f, 99.5, 99.5, false);
            Assert.True(double.IsNaN(state.stoppedFxFadeUT));
            Apply(state, PartEventType.RCSNozzles, 1f, 100.0, 100.0, true);
            Assert.Equal(100.0, state.stoppedFxFadeUT);
        }

        [Theory]
        [InlineData(PartEventType.RCSActivated)]
        [InlineData(PartEventType.RCSThrottle)]
        public void AThrusterOnAPartThatLeftStaysDark(PartEventType type)
        {
            GhostPlaybackState state = ThrusterState();
            RcsGhostInfo thruster = state.rcsInfos[FlightRecorder.EncodeEngineKey(Pid, 0)];
            state.logicalPartIds = new HashSet<uint> { Pid + 1 };
            Apply(state, type, 1f, 100.0, 100.0, true);
            Assert.Equal(0f, thruster.currentPower);

            state.logicalPartIds.Add(Pid);
            Apply(state, type, 1f, 100.0, 100.0, true);
            Assert.Equal(1f, thruster.currentPower);
        }

        [Fact]
        public void ARecordedEngineStopIsWiredToTheFade()
        {
            // The engine's half names Unity calls in its own body, so its wiring is read from source.
            string text = SourceScanText.ReadCode(System.IO.Path.Combine(
                AppDomain.CurrentDomain.BaseDirectory, "..", "..", "..", "..", "..",
                "Source", "Parsek", "Ghost", "GhostPlaybackLogic.PartEvents.cs"));
            Assert.Contains("SetEngineEmissionWithOutcome(state, evt, power, stoppedFxFadeUT)", text);
        }

        private static void Apply(
            GhostPlaybackState state, PartEventType type, float value, double eventUT, double currentUT, bool transient)
        {
            bool a = false, b = false, c = false;
            GhostPlaybackLogic.ApplyOnePartEvent(new GhostPartEventApplyTally(), state, null, null, null,
                new PartEvent { ut = eventUT, partPersistentId = Pid, eventType = type, value = value },
                currentUT, transient, ref a, ref b, ref c);
        }

        private static GhostPlaybackState ThrusterState()
        {
            var info = new RcsGhostInfo { partPersistentId = Pid, moduleIndex = 0 };
            return new GhostPlaybackState
            {
                vesselName = "Fader",
                rcsInfos = new Dictionary<ulong, RcsGhostInfo> { { FlightRecorder.EncodeEngineKey(Pid, 0), info } },
            };
        }
    }
}
