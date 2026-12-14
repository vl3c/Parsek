using System;
using System.Collections.Generic;
using System.Globalization;
using System.Threading;
using Xunit;

namespace Parsek.Tests
{
    /// <summary>
    /// The eased watch camera mode change (owner 2026-12-14 21:24Z: "a smooth camera transition
    /// when going from one mode (horizon) to another (free) and vice versa ... like stock does";
    /// design-far-watch.md 7.7): stock's Hermite over stock's blend time, the short way round, and
    /// a still check that treats the ease as a set point but catches a real move once it ends.
    /// </summary>
    [Collection("Sequential")]
    public class WatchCameraModeEaseTests : IDisposable
    {
        private const float Deg = (float)(Math.PI / 180.0);
        private readonly List<string> logLines = new List<string>();

        public WatchCameraModeEaseTests()
        {
            ParsekLog.TestSinkForTesting = line => logLines.Add(line);
        }

        public void Dispose()
        {
            ParsekLog.ResetTestOverrides();
        }

        private static void Close(double want, double got, int digits)
        {
            Assert.Equal(want, got, digits);
        }

        [Theory]
        [InlineData(1f, 1f)]
        [InlineData(0.8f, 1.25f)]
        [InlineData(0.05f, 2f)]      // stock's field default, 20 s: held to the bound
        [InlineData(10f, 0.25f)]
        [InlineData(0f, 1f)]
        [InlineData(-3f, 1f)]
        [InlineData(float.NaN, 1f)]
        public void EaseSeconds_IsStocksBlendTime_HeldToItsBounds(float sharpness, float want)
        {
            Close(want, WatchCameraModeEase.EaseSeconds(sharpness), 4);
        }

        [Theory]
        [InlineData(0f, 0f)]
        [InlineData(0.25f, 0.15625f)]
        [InlineData(0.5f, 0.5f)]
        [InlineData(0.75f, 0.84375f)]
        [InlineData(1f, 1f)]
        [InlineData(2f, 1f)]
        [InlineData(-1f, 0f)]
        public void Weight_IsStocksHermite(float elapsed, float want)
        {
            Close(want, WatchCameraModeEase.Weight(elapsed, 1f), 5);
        }

        [Fact]
        public void Heading_TurnsTheShortWayRound()
        {
            Close(20f, WatchCameraModeEase.ShortestTurnRad(350f * Deg, 10f * Deg) / Deg, 3);
            Close(-20f, WatchCameraModeEase.ShortestTurnRad(10f * Deg, 350f * Deg) / Deg, 3);
            float mid = WatchCameraModeEase.LerpAngleRad(350f * Deg, 10f * Deg, 0.5f);
            Close(0f, WatchCameraModeEase.ShortestTurnRad(0f, mid) / Deg, 3);
            Assert.True(WatchCameraModeEase.IsNegligible(0.1f * Deg, 359.95f * Deg, 0.2f * Deg, 0.05f * Deg));
            Assert.False(WatchCameraModeEase.IsNegligible(0f, 0f, 0.5f * Deg, 0f));
            Assert.False(WatchCameraModeEase.IsNegligible(0f, 0f, 0f, 5f * Deg));
        }

        // catches: an ease that ends off the target, keeps running, or jumps at its start.
        [Fact]
        public void Tick_RunsFromTheViewOnScreen_ToTheModesView_AndEndsOnIt()
        {
            var ease = WatchCameraModeEase.Start(10f, 1f, WatchCameraMode.HorizonLocked, WatchCameraMode.Free,
                10f * Deg, 350f * Deg, 40f * Deg, 30f * Deg, "orbit");
            float p, h;
            Assert.False(WatchCameraModeEase.Tick(ref ease, 10f, out p, out h));
            Close(10f, p / Deg, 3);
            Close(350f, h / Deg, 3);
            Assert.False(WatchCameraModeEase.Tick(ref ease, 10.5f, out p, out h));
            Close(25f, p / Deg, 3);
            Close(0f, WatchCameraModeEase.ShortestTurnRad(10f * Deg, h) / Deg, 3);   // 350 -> 30 the short way: 40 deg, half is 10
            Assert.True(ease.Active);
            Assert.True(WatchCameraModeEase.Tick(ref ease, 11.2f, out p, out h));
            Assert.Equal(40f * Deg, p);
            Assert.Equal(30f * Deg, h);
            Assert.False(ease.Active);
        }

        [Fact]
        public void MovedByOther_IsATurnOrALoweredPitch_NotStocksTerrainLift()
        {
            var ease = WatchCameraModeEase.Start(0f, 1f, WatchCameraMode.Free, WatchCameraMode.HorizonLocked,
                10f * Deg, 0f, 20f * Deg, 0f, "toggle");
            Assert.False(WatchCameraModeEase.MovedByOther(ease, 10.2f * Deg, 0.3f * Deg));
            Assert.False(WatchCameraModeEase.MovedByOther(ease, 15f * Deg, 0f));
            Assert.True(WatchCameraModeEase.MovedByOther(ease, 5f * Deg, 0f));
            Assert.True(WatchCameraModeEase.MovedByOther(ease, 10f * Deg, 5f * Deg));
            Assert.True(WatchCameraModeEase.MovedByOther(ease, 10f * Deg, 355f * Deg));
        }

        // catches: the still check reading the ease as the camera moving by itself, or the ease
        // leaving a permanent set point behind it so a real move after it goes unseen.
        [Fact]
        public void StillCheck_AcceptsTheEase_AndCatchesARealMoveAfterIt()
        {
            var ease = WatchCameraModeEase.Start(0f, 1f, WatchCameraMode.HorizonLocked, WatchCameraMode.Free,
                0f, 0f, 30f * Deg, 90f * Deg, "orbit");
            int setPointFrame = 0;
            bool refValid = false;
            float refPitch = 0f, refHdg = 0f;
            float camPitch = 0f, camHdg = 0f;
            int drifts = 0, driftFrame = -1;
            // 60 frames a second: the ease runs 1 s, then the camera rests, then something turns it.
            for (int frame = 1; frame <= 150; frame++)
            {
                float now = frame / 60f;
                if (ease.Active)
                {
                    WatchCameraModeEase.Tick(ref ease, now, out camPitch, out camHdg);
                    setPointFrame = frame;   // each ease write is a set point (MarkCameraSetPoint)
                }
                if (frame == 120)
                    camHdg += 3f * Deg;      // a turn nobody asked for, long after the ease
                bool setPoint = FarWatchCameraCarry.IsStillCheckSetPoint(refValid, false, false, ease.Active,
                    false, frame, setPointFrame, false);
                if (!setPoint && FarWatchCameraCarry.IsStillDrift((camPitch - refPitch) / Deg, (camHdg - refHdg) / Deg))
                {
                    drifts++;
                    if (driftFrame < 0) driftFrame = frame;
                }
                else if (!setPoint)
                {
                    continue;
                }
                refValid = true;
                refPitch = camPitch;
                refHdg = camHdg;
            }
            Assert.False(ease.Active);
            Assert.Equal(1, drifts);
            Assert.Equal(120, driftFrame);
        }

        // catches: a turn during the ease that stops it ("moved") escaping the still check. The
        // ease marked the frame before as a set point and the still check runs right after the
        // stop, so the one-frame grace took the moved view as its new reference (review of
        // e87e9f5fed); the stop clears the grace (SetPointFrameAfterModeEaseStop).
        [Fact]
        public void StillCheck_CatchesATurnThatStopsTheEase_ExactlyOnce()
        {
            var ease = WatchCameraModeEase.Start(0f, 1f, WatchCameraMode.HorizonLocked, WatchCameraMode.Free,
                0f, 0f, 30f * Deg, 90f * Deg, "orbit");
            int setPointFrame = FarWatchCameraCarry.NoSetPointFrame;
            bool refValid = false;
            float refPitch = 0f, refHdg = 0f;
            float camPitch = 0f, camHdg = 0f;
            int drifts = 0, driftFrame = -1;
            string stopReason = null;
            for (int frame = 1; frame <= 150; frame++)
            {
                float now = frame / 60f;
                if (frame == 30)
                    camHdg += 3f * Deg;      // something turns the camera mid-ease, no player input
                // TickModeEase, as FarWatchController runs it.
                if (ease.Active)
                {
                    if (WatchCameraModeEase.MovedByOther(ease, camPitch, camHdg))
                    {
                        ease.Active = false;
                        stopReason = "moved";
                        setPointFrame = FarWatchCameraCarry.SetPointFrameAfterModeEaseStop(true, setPointFrame, frame);
                    }
                    else
                    {
                        WatchCameraModeEase.Tick(ref ease, now, out camPitch, out camHdg);
                        setPointFrame = frame;
                    }
                }
                // TickStillCheck.
                bool setPoint = FarWatchCameraCarry.IsStillCheckSetPoint(refValid, false, false, ease.Active,
                    false, frame, setPointFrame, false);
                if (!setPoint && FarWatchCameraCarry.IsStillDrift((camPitch - refPitch) / Deg, (camHdg - refHdg) / Deg))
                {
                    drifts++;
                    if (driftFrame < 0) driftFrame = frame;
                }
                else if (!setPoint)
                {
                    continue;
                }
                refValid = true;
                refPitch = camPitch;
                refHdg = camHdg;
            }
            Assert.Equal("moved", stopReason);
            Assert.False(ease.Active);
            Assert.Equal(1, drifts);
            Assert.Equal(30, driftFrame);
        }

        [Fact]
        public void SetPointFrameAfterModeEaseStop_ClearsTheGraceOnlyForAMove()
        {
            // The ease marked frame 29; the stop comes in frame 30.
            Assert.Equal(FarWatchCameraCarry.NoSetPointFrame, FarWatchCameraCarry.SetPointFrameAfterModeEaseStop(true, 29, 30));
            Assert.Equal(29, FarWatchCameraCarry.SetPointFrameAfterModeEaseStop(false, 29, 30));
            // Another write marked a set point this very frame: it stays one.
            Assert.Equal(30, FarWatchCameraCarry.SetPointFrameAfterModeEaseStop(true, 30, 30));
            Assert.False(FarWatchCameraCarry.IsStillCheckSetPoint(true, false, false, false, false, 30,
                FarWatchCameraCarry.NoSetPointFrame, false));
        }

        [Fact]
        public void StillCheck_SetPoint_TruthTable()
        {
            Assert.False(FarWatchCameraCarry.IsStillCheckSetPoint(true, false, false, false, false, 100, 90, false));
            Assert.True(FarWatchCameraCarry.IsStillCheckSetPoint(true, false, false, true, false, 100, 90, false));
            Assert.True(FarWatchCameraCarry.IsStillCheckSetPoint(true, false, false, false, false, 100, 99, false));
            Assert.True(FarWatchCameraCarry.IsStillCheckSetPoint(false, false, false, false, false, 100, 90, false));
            Assert.True(FarWatchCameraCarry.IsStillCheckSetPoint(true, true, false, false, false, 100, 90, false));
            Assert.True(FarWatchCameraCarry.IsStillCheckSetPoint(true, false, true, false, false, 100, 90, false));
            Assert.True(FarWatchCameraCarry.IsStillCheckSetPoint(true, false, false, false, true, 100, 90, false));
            Assert.True(FarWatchCameraCarry.IsStillCheckSetPoint(true, false, false, false, false, 100, 90, true));
        }

        [Fact]
        public void EaseLines_AreInvariant_AndReachTheLog()
        {
            CultureInfo before = Thread.CurrentThread.CurrentCulture;
            try
            {
                Thread.CurrentThread.CurrentCulture = new CultureInfo("de-DE");
                var ease = WatchCameraModeEase.Start(2f, 1.25f, WatchCameraMode.Free, WatchCameraMode.HorizonLocked,
                    10f * Deg, 20f * Deg, 30f * Deg, 40f * Deg, "orbit");
                string start = WatchCameraModeEase.FormatStartLine(ease, 0.8f, true);
                Assert.Equal("Watch camera mode ease started: from=Free to=HorizonLocked seconds=1.25 stockSharpness=0.800 context=orbit farWatch=True fromPitch=10.0 fromHdg=20.0 toPitch=30.0 toHdg=40.0", start);
                Assert.Equal("Watch camera mode ease done: from=Free to=HorizonLocked seconds=1.25 elapsed=1.30 context=orbit farWatch=False",
                    WatchCameraModeEase.FormatDoneLine(ease, 3.3f, false));
                Assert.Equal("Watch camera mode ease stopped: reason=player-input from=Free to=HorizonLocked elapsed=0.50 context=orbit farWatch=True",
                    WatchCameraModeEase.FormatStoppedLine(ease, 2.5f, "player-input", true));
                ParsekLog.Info("CameraFollow", start);
            }
            finally
            {
                Thread.CurrentThread.CurrentCulture = before;
            }
            Assert.Contains(logLines, l => l.Contains("[CameraFollow]") && l.Contains("Watch camera mode ease started: from=Free to=HorizonLocked seconds=1.25"));
        }
    }
}
