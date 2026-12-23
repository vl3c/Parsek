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
        [InlineData(60.0, 90.0)]
        [InlineData(30.0, 40.0)]
        [InlineData(11.5, 26.1)] // MRW-14 2026-12-16, a V press onto a remembered view in the same frame
        public void ATurnBetweenTwoLevelViews_IsNotEased(double pitch, double headingChange)
        {
            // Both views are level in one frame: only the line of sight turns, so there is no roll to ease.
            Quaternion before = Axis(Vector3.right, pitch);
            Quaternion after = Axis(Vector3.up, headingChange) * Axis(Vector3.right, pitch);
            WatchCameraRollEaseState ease = WatchCameraRollEase.Arm(before * Vector3.forward, before * Vector3.up, 0f, 2f, "toggle");
            Assert.Equal("new-view", WatchCameraRollEase.Begin(ref ease, after * Vector3.forward, after * Vector3.up, out _));
            Assert.False(ease.Active || ease.Pending);
        }

        [Fact]
        public void ASmallStepOfTheSight_StaysOutOfTheRoll()
        {
            Quaternion before = Axis(Vector3.right, -69.8) * WatchCameraRollEase.Roll(58f);
            Quaternion after = Axis(Vector3.right, -64.8);
            WatchCameraRollEaseState ease = WatchCameraRollEase.Arm(before * Vector3.forward, before * Vector3.up, 0f, 2f, "orbit");
            Assert.Null(WatchCameraRollEase.Begin(ref ease, after * Vector3.forward, after * Vector3.up, out float jump));
            Assert.Equal(5.0, jump, 1);
            Assert.Equal(58.0, ease.RollDeg, 1);
        }

        [Fact]
        public void AWatchSwitch_EndsTheRollAndTheEase_AndPlacesTheViewAtOnce()
        {
            string watch = FarWatchSource.Strip(FarWatchSource.Read("Controllers", "WatchModeController.cs"));
            int start = watch.IndexOf("Switching watch from #", StringComparison.Ordinal);
            int settle = watch.LastIndexOf("SettleModeEaseForGhostSwitch();", start, StringComparison.Ordinal);
            int capture = watch.LastIndexOf("TryCaptureActiveWatchCameraState(out switchCameraState)", start, StringComparison.Ordinal);
            int stop = watch.LastIndexOf("StopWatchCameraRoll(\"ghost-switch\");", start, StringComparison.Ordinal);
            int exit = watch.IndexOf("ExitWatchMode(skipCameraRestore: true);", start, StringComparison.Ordinal);
            int pivot = watch.IndexOf("WriteCameraPivotRotation(switchPivotRotation);", exit, StringComparison.Ordinal);
            int place = watch.IndexOf("PlaceViewForGhostSwitch();", pivot, StringComparison.Ordinal);
            int remember = watch.IndexOf("RememberCurrentWatchCameraState();", pivot, StringComparison.Ordinal);
            Assert.True(settle >= 0 && settle < capture && capture < stop && stop < start && start < exit
                && exit < pivot && pivot < place && place < remember);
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
        public void SoiTurnInHorizon_LevelsThePictureOverTheTurn_NotInOneFrame()
        {
            // Into the Mun's SOI: the horizon's up goes from away from Kerbin to away from the Mun,
            // while the sight turns to look down past the ghost at the new body.
            Vector3 oldUp = new Vector3(0f, 1f, 0f);
            Vector3 newUp = new Vector3(0.9f, -0.1f, 0.4f).normalized;
            Vector3 sight = new Vector3(0.2f, -0.3f, 1f).normalized;
            Vector3 lastUp = Vector3.Cross(sight, Vector3.Cross(oldUp, sight)).normalized;
            Vector3 toSight = (sight - newUp * 0.5f).normalized;

            float seconds = FarWatchCameraCarry.SoiSwingSeconds;
            WatchCameraRollEaseState ease = WatchCameraRollEase.Arm(sight, lastUp, 0f, seconds, "soi-turn");
            Vector3 shownUp = lastUp, shownForward = sight;
            float worst = 0f, uneased = 0f;
            for (int frame = 0; frame <= 125; frame++)
            {
                float now = frame / 60f;
                Vector3 forward = FarWatchCameraCarry.SlerpUnit(sight, toSight, now / seconds);
                Vector3 level = Vector3.Cross(forward, Vector3.Cross(newUp, forward)).normalized;
                if (frame == 0)
                {
                    uneased = Gap(lastUp, level);
                    Assert.Null(WatchCameraRollEase.Begin(ref ease, forward, level, out float jump));
                    Assert.True(jump < 1f);
                }
                Vector3 right = Vector3.Cross(level, forward);
                float roll = WatchCameraRollEase.Tick(ref ease, now) * (float)D;
                Vector3 up = level * (float)Math.Cos(roll) - right * (float)Math.Sin(roll);
                worst = Math.Max(worst, Gap(up, shownUp - forward * Vector3.Dot(shownUp, forward)));
                shownUp = up;
                shownForward = forward;
            }
            Assert.True(uneased > 40f, "the flip alone turns the picture " + uneased);
            Assert.True(worst < 4f, "worst step " + worst);
            Assert.True(Gap(shownUp, Vector3.Cross(shownForward, Vector3.Cross(newUp, shownForward))) < 0.1f);
        }

        /// <summary>
        /// The far watch arms the roll from the view of the frame before the SOI change (stock may
        /// have written this frame's camera with the new up already), in Horizon only: the stars
        /// Free holds do not flip.
        /// </summary>
        [Fact]
        public void SoiTurn_ArmsTheRollFromTheLastFramesView_InHorizonOnly()
        {
            string ctl = FarWatchSource.Strip(FarWatchSource.Read("Controllers", "FarWatchController.CameraCarry.cs"));
            string tick = FarWatchSource.Body(ctl, "private void TickSoiCameraSwing()");
            int mode = tick.IndexOf("host.WatchCameraModeForFarWatch == WatchCameraMode.HorizonLocked", StringComparison.Ordinal);
            int arm = tick.IndexOf("host.ArmWatchCameraRollForFarWatch(\"soi-turn\", soiLastForward, soiLastUp,", StringComparison.Ordinal);
            int swing = tick.IndexOf("soiSwingActive = true;", StringComparison.Ordinal);
            Assert.True(mode >= 0 && arm > mode && swing > arm);
            string sample = FarWatchSource.Body(ctl, "private void SampleCameraView()");
            Assert.Contains("soiLastForward = pivot.forward;", sample);
            Assert.Contains("soiLastUp = pivot.up;", sample);
        }

        [Fact]
        public void EveryModeChange_ArmsTheRoll_AndOnlyTheWatchEndsIt()
        {
            string watch = FarWatchSource.Strip(FarWatchSource.Read("Controllers", "WatchModeController.cs"));
            string change = FarWatchSource.Body(watch, "private void ChangeWatchCameraMode(");
            // A switch to another ship is a cut: the one change that arms no roll.
            Assert.Contains("if (cut)", change);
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
