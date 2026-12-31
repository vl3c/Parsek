using System;
using System.Collections.Generic;
using System.Reflection;
using System.Runtime.Serialization;
using Xunit;

namespace Parsek.Tests
{
    /// <summary>
    /// Todo ROUTE-WATCH-PASS-AND-DOCK-CAMERA: the hold at the end of a watched loop. When the watch ends with it, the
    /// "Watch ending" line counts five real seconds as it does for a flight that is not looped; and the end of a dropped
    /// stage is shown for three real seconds although its own launch's ship still flies.
    /// The mission: a ship flies 100 s, its booster comes down at 40 s, one launch every 300 s from UT 1000.
    /// </summary>
    [Collection("Sequential")]
    public class WatchLoopEndCountdownTests : IDisposable
    {
        private const int Ship = 0, Booster = 1;
        private readonly List<string> logLines = new List<string>();
        private readonly List<string> messages = new List<string>();
        private readonly Func<double> oldUT = WatchModeController.CurrentUTNow;
        private readonly Func<float> oldReal = WatchModeController.RealtimeNow;
        private readonly Func<float> oldWarp = WatchModeController.CurrentWarpRateNow;
        private readonly Func<float> oldFrame = WatchModeController.UnpausedFrameSecondsNow;
        private double ut;
        private float real = 50f;
        private float warp = 1f;

        public WatchLoopEndCountdownTests()
        {
            ParsekLog.ResetTestOverrides();
            RecordingStore.ResetForTesting();
            ParsekLog.VerboseOverrideForTesting = true;
            ParsekLog.TestSinkForTesting = line => logLines.Add(line);
            ParsekLog.ScreenMessageSinkForTesting = (m, d) => messages.Add(m);
            WatchModeController.CurrentUTNow = () => ut;
            WatchModeController.RealtimeNow = () => real;
            WatchModeController.CurrentWarpRateNow = () => warp;
            WatchModeController.UnpausedFrameSecondsNow = () => 0.1f;
        }

        public void Dispose()
        {
            WatchModeController.CurrentUTNow = oldUT;
            WatchModeController.RealtimeNow = oldReal;
            WatchModeController.CurrentWarpRateNow = oldWarp;
            WatchModeController.UnpausedFrameSecondsNow = oldFrame;
            ParsekLog.ScreenMessageSinkForTesting = null;
            ParsekLog.ResetTestOverrides();
            RecordingStore.ResetForTesting();
        }

        private WatchModeController Hold(int row, double atUT, long cycle, bool crash = false, bool fall = false)
        {
            ut = atUT;
            foreach (var r in new[] { ("ship", 0.0, 100.0), ("booster", 20.0, 40.0) })
            {
                var rec = new Recording { RecordingId = r.Item1, VesselName = r.Item1 };
                rec.Points.Add(new TrajectoryPoint { ut = r.Item2 });
                rec.Points.Add(new TrajectoryPoint { ut = r.Item3 });
                RecordingStore.AddRecordingWithTreeForTesting(rec);
            }
            Assert.Equal("booster", RecordingStore.CommittedRecordings[Booster].RecordingId);
            var unit = new GhostPlaybackLogic.LoopUnit(0, new[] { Ship, Booster }, 0, fall ? 80 : 100, 300, 1000, 300,
                null, null, null, null, renderSpanEndUT: fall ? 100 : double.NaN);
            var host = (ParsekFlight)FormatterServices.GetUninitializedObject(typeof(ParsekFlight));
            host.engine = new GhostPlaybackEngine(positioner: null);
            host.engine.SetLoopUnits(new GhostPlaybackLogic.LoopUnitSet(
                new Dictionary<int, GhostPlaybackLogic.LoopUnit> { [0] = unit },
                new Dictionary<int, int> { [Ship] = 0, [Booster] = 0 }));
            var watch = new WatchModeController(host);
            Set(watch, "watchedRecordingIndex", row);
            Set(watch, "watchedRecordingId", RecordingStore.CommittedRecordings[row].RecordingId);
            if (crash)
                watch.StartLoopEndCountdownIfTheWatchEnds(row, null, cycle);
            else
                watch.StartLineEndHold(row, null, cycle);
            return watch;
        }

        private static void Set(WatchModeController watch, string field, object value) =>
            typeof(WatchModeController).GetField(field, BindingFlags.NonPublic | BindingFlags.Instance).SetValue(watch, value);

        /// <summary>Real seconds the hold asks for from now, at the warp set.</summary>
        private float SecondsHeld(WatchModeController watch)
        {
            float start = real;
            while (watch.KeepsLineEndHoldNow())
            {
                Assert.True(real - start < 20f, "the hold never ends");
                real += 0.1f;
                ut += 0.1 * warp;
            }
            return real - start;
        }

        [Fact]
        public void LoopEnd_WithTheNextLaunchFarOff_CountsFiveToOne()
        {
            WatchModeController watch = Hold(Ship, 1100.1, 0);
            Assert.InRange(SecondsHeld(watch), 4.9f, 5.2f);
            Assert.Equal(new List<string>
            {
                "Watch ending: back to your vessel in 5", "Watch ending: back to your vessel in 4",
                "Watch ending: back to your vessel in 3", "Watch ending: back to your vessel in 2",
                "Watch ending: back to your vessel in 1",
            }, messages);
            Assert.False(watch.IsEndCountdownRunning);
            Assert.Contains(logLines, l => l.Contains("watch end countdown: start reason=loop-ended rec=#0 id=ship"));
            Assert.Contains(logLines, l => l.Contains("watch end countdown: end reason=loop-ended rec=#0 elapsed=5."));
        }

        [Fact]
        public void LoopEnd_InACrash_CountsToo_AndABoostersCrashDoesNot()
        {
            Assert.InRange(SecondsHeld(Hold(Ship, 1100.1, 0, crash: true)), 4.9f, 5.2f);
            Assert.Equal(5, messages.Count);
            RecordingStore.ResetForTesting();
            messages.Clear();
            Assert.Equal(0f, SecondsHeld(Hold(Booster, 1040.1, 0, crash: true)));
            Assert.Empty(messages);
        }

        // Recorded to 80 s, its predicted fall ends in the ground at 100 s: the engine draws it as one copy per launch,
        // and between its crash and the next launch it has no playback time at all.
        [Fact]
        public void LoopEnd_TheFirstShipCrashesOnItsPredictedFall_Counts()
        {
            Assert.InRange(SecondsHeld(Hold(Ship, 1100.1, 0, crash: true, fall: true)), 4.9f, 5.2f);
            Assert.Equal(5, messages.Count);
            Assert.Contains(logLines, l => l.Contains("counts=True missionKnown=True firstShipFlies=False"));
        }

        [Fact]
        public void LoopEnd_NextLaunchDuringTheCountdown_TakesTheCamera()
        {
            WatchModeController watch = Hold(Ship, 1296.5, 0);   // 3.5 s before it
            Assert.InRange(SecondsHeld(watch), 3.4f, 3.7f);
            Assert.False(watch.IsEndCountdownRunning);
            Assert.Contains(logLines, l => l.Contains("watch end countdown: interrupted by=next-launch reason=loop-ended"));
        }

        [Fact]
        public void LoopEnd_NextLaunchWithinTheHoldAtThisWarp_CountsNothing()
        {
            warp = 100f;
            WatchModeController watch = Hold(Ship, 1100.1, 0);
            Assert.InRange(SecondsHeld(watch), 1.9f, 2.2f);
            Assert.Empty(messages);
            Assert.Contains(logLines, l => l.Contains("watch end countdown: loop end rec=#0 cycle=0 counts=False"));
        }

        [Fact]
        public void BoosterEnd_IsShownThreeRealSeconds_WhileItsShipFlies()
        {
            warp = 4f;
            WatchModeController watch = Hold(Booster, 1040.1, 0);
            Assert.InRange(SecondsHeld(watch), 2.8f, 3.1f);
            Assert.Empty(messages);
        }

        [Fact]
        public void AnExplosionOrTheWatchsEnd_StopsTheCountdown()
        {
            WatchModeController watch = Hold(Ship, 1100.1, 0);
            Assert.True(watch.IsEndCountdownRunning);
            typeof(WatchModeController).GetMethod("DropLineEndHold", BindingFlags.NonPublic | BindingFlags.Instance).Invoke(watch, null);
            Assert.False(watch.IsEndCountdownRunning);
            Assert.False(watch.KeepsLineEndHoldNow());
        }
    }
}
