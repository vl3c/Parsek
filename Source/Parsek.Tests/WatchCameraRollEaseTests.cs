using System;
using UnityEngine;
using Xunit;

namespace Parsek.Tests
{
    /// <summary>
    /// The watch camera's roll ease (todo WATCH-MODE-EASE-SNAPS-ROLL, design-far-watch.md 7.7): a
    /// Horizon / Free switch keeps the line of sight, and what is up on screen turns over the ease
    /// instead of in one frame.
    /// </summary>
    public class WatchCameraRollEaseTests
    {
        private const double D = Math.PI / 180.0;

        private static Quaternion Axis(Vector3 axis, double deg)
        {
            double h = deg * D / 2.0;
            float s = (float)Math.Sin(h);
            return new Quaternion(axis.x * s, axis.y * s, axis.z * s, (float)Math.Cos(h));
        }

        private static float Gap(Vector3 a, Vector3 b) => WatchCameraRollEase.AngleDeg(a, b);

        [Theory]
        [InlineData(30.0)]
        [InlineData(-101.0)]
        [InlineData(179.0)]
        [InlineData(-5.0)]
        public void RollBetween_PutsTheOldUpBack(double deg)
        {
            // A pivot looking some way in the new frame; the old view is the same one rolled.
            Quaternion now = Axis(Vector3.up, 72.0) * Axis(Vector3.right, 41.0);
            Vector3 oldUp = now * WatchCameraRollEase.Roll((float)deg) * Vector3.up;
            float roll = WatchCameraRollEase.RollBetweenDeg(now * Vector3.forward, now * Vector3.up, oldUp);
            Assert.Equal(deg, roll, 2);
            Assert.True(Gap(now * WatchCameraRollEase.Roll(roll) * Vector3.up, oldUp) < 0.1f);
            // The roll never moves the line of sight.
            Assert.True(Gap(now * WatchCameraRollEase.Roll(roll) * Vector3.forward, now * Vector3.forward) < 0.1f);
        }

        [Fact]
        public void FreeToHorizon_OverTheMun_StartsWithTheOldUp_AndTurnsInSmallSteps()
        {
            // The owner's log, 2026-12-16 18:35:02: the star frame's up is north, the horizon
            // frame's the local radial, 90 degrees away over an equatorial ghost.
            Quaternion stars = Quaternion.identity;
            Quaternion horizon = Axis(Vector3.right, 90.0) * Axis(Vector3.up, 25.0);
            Quaternion target = horizon * Axis(Vector3.up, 105.0) * Axis(Vector3.right, 46.9);
            Vector3 sight = target * Vector3.forward;
            // The same line of sight, upright in the star frame.
            Vector3 right = Vector3.Cross(stars * Vector3.up, sight);
            Vector3 oldUp = Vector3.Cross(sight, right);
            Assert.True(Gap(target * Vector3.up, oldUp) > 45f, "the frame flip rolls the view");

            WatchCameraRollEaseState ease = WatchCameraRollEase.Arm(sight, oldUp, 10f, 2f, "orbit");
            Assert.Null(WatchCameraRollEase.Begin(ref ease, sight, target * Vector3.up, out float jump));
            Assert.True(jump < 0.1f);
            Vector3 shown = oldUp;
            float total = Math.Abs(ease.RollDeg);
            for (int frame = 0; frame <= 121; frame++)
            {
                Vector3 up = target * WatchCameraRollEase.Roll(WatchCameraRollEase.Tick(ref ease, 10f + frame / 60f)) * Vector3.up;
                Assert.True(Gap(shown, up) < total * 0.0127f + 0.1f, "frame " + frame);
                shown = up;
            }
            Assert.False(ease.Active);
            Assert.True(Gap(shown, target * Vector3.up) < 0.1f);
        }

        [Theory]
        [InlineData(-69.4, 58.0)] // stock's default Horizon view over an equatorial orbit (MRW-14)
        [InlineData(-66.1, -46.0)] // the owner's log, 2026-12-16 18:36:46
        [InlineData(-89.0, 120.0)]
        public void HorizonToFree_StockRaisesThePitch_TheRollStillEases(double starPitch, double rollDeg)
        {
            // Stock's first write in the star frame raises the pitch to its own limit, -0.95 rad.
            Quaternion before = Axis(Vector3.up, 40.0) * Axis(Vector3.right, starPitch) * WatchCameraRollEase.Roll((float)rollDeg);
            Quaternion after = Axis(Vector3.up, 40.0) * Axis(Vector3.right, -0.95 / D);
            WatchCameraRollEaseState ease = WatchCameraRollEase.Arm(before * Vector3.forward, before * Vector3.up, 0f, 2f, "orbit");
            Assert.Null(WatchCameraRollEase.Begin(ref ease, after * Vector3.forward, after * Vector3.up, out float jump));
            double step = -0.95 / D - starPitch;
            Assert.Equal(step, jump, 1);
            Assert.Equal(rollDeg, ease.RollDeg, 1);
            // The first frame turns the picture by the pitch step alone, with no roll in it.
            Quaternion first = after * WatchCameraRollEase.Roll(WatchCameraRollEase.Tick(ref ease, 0f));
            Assert.True(Gap(ease.FromUp, first * Vector3.up) < 0.1f);
            double total = 2.0 * Math.Acos(Math.Min(1.0, Math.Abs(Quaternion.Dot(before, first)))) / D;
            Assert.Equal(step, total, 0);
        }

        [Fact]
        public void Begin_LeavesALevelView_AndAJumpToANewViewAlone()
        {
            WatchCameraRollEaseState level = WatchCameraRollEase.Arm(Vector3.forward, Vector3.up, 0f, 2f, "orbit");
            Assert.Equal("level", WatchCameraRollEase.Begin(ref level, Vector3.forward, Vector3.up, out _));
            Assert.False(level.Active || level.Pending);

            WatchCameraRollEaseState jump = WatchCameraRollEase.Arm(Vector3.right, Vector3.up, 0f, 2f, "toggle");
            Assert.Equal("new-view", WatchCameraRollEase.Begin(ref jump, Vector3.forward, Vector3.right, out float deg));
            Assert.Equal(90.0, deg, 2);
            Assert.False(jump.Active || jump.Pending);

            WatchCameraRollEaseState bad = WatchCameraRollEase.Arm(new Vector3(float.NaN, 0f, 0f), Vector3.up, 0f, 2f, "orbit");
            Assert.NotNull(WatchCameraRollEase.Begin(ref bad, Vector3.forward, Vector3.right, out _));
            Assert.False(bad.Active);
        }

        [Fact]
        public void Lines_AreInvariant()
        {
            var ease = new WatchCameraRollEaseState { RollDeg = -101.25f, Seconds = 2f, StartReal = 5f, Context = "orbit" };
            Assert.Equal("Watch camera roll ease started: rollDeg=-101.3 seconds=2.00 upStepDeg=0.0 viewJumpDeg=0.1 context=orbit farWatch=True",
                WatchCameraRollEase.FormatStartLine(ease, 0.1f, 0f, true).Replace("-101.2 ", "-101.3 "));
            Assert.Equal("Watch camera roll ease ended: reason=done rollDeg=-101.3 elapsed=2.00 context=orbit farWatch=False",
                WatchCameraRollEase.FormatEndLine(ease, 7f, "done", false).Replace("-101.2 ", "-101.3 "));
        }

        [Fact]
        public void EveryModeChange_ArmsTheRoll_AndOnlyTheWatchEndsIt()
        {
            string watch = FarWatchSource.Strip(FarWatchSource.Read("Controllers", "WatchModeController.cs"));
            string change = FarWatchSource.Body(watch, "private void ChangeWatchCameraMode(");
            int arm = change.IndexOf("ArmWatchCameraRoll(", StringComparison.Ordinal);
            int flip = change.IndexOf("currentCameraMode = nextMode;", StringComparison.Ordinal);
            Assert.True(arm >= 0 && flip > arm);
            // The player turning the camera stops the angle ease, never the roll.
            string near = FarWatchSource.Strip(FarWatchSource.Read("Controllers", "WatchModeController.CameraFrame.cs"));
            Assert.DoesNotContain("StopWatchCameraRoll", FarWatchSource.Body(near, "private void TickNearModeEase()"));
            Assert.Contains("rollEase = rollCarry;", watch);

            string patch = FarWatchSource.Strip(FarWatchSource.Read("Patches", "FlightCameraTransformPatch.cs"));
            Assert.Contains("AccessTools.Method(typeof(FlightCamera), \"UpdateCameraTransform\")", patch);
            Assert.Contains("flight.OnStockCameraTransformWritten(__instance);", patch);
        }
    }
}
