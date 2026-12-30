using System;
using UnityEngine;
using Xunit;

namespace Parsek.Tests
{
    /// <summary>
    /// The view on screen is kept over an automatic Free / Horizon switch and over a rewatch's lost
    /// watch (design-far-watch.md 7.7, owner report 2026-12-21; todo WATCH-AUTO-MODE-SWITCH-TURNS-VIEW
    /// and REWATCH-LOST-WATCH-DROPS-VIEW).
    /// </summary>
    public class WatchCameraViewCarryTests
    {
        private const float Deg = (float)(Math.PI / 180.0);
        private const float StockMin = -0.95f, StockMax = 1.55f; // FlightCamera.minPitch / maxPitch

        // Stock's getRotation axes: a frame turned by yaw, then tilted.
        private static Quaternion Frame(float yawDeg, float tiltDeg)
        {
            double y = yawDeg * Deg / 2.0, t = tiltDeg * Deg / 2.0;
            float cy = (float)Math.Cos(y), sy = (float)Math.Sin(y), ct = (float)Math.Cos(t), st = (float)Math.Sin(t);
            return new Quaternion(cy * st, sy * ct, -sy * st, cy * ct);
        }

        // catches: the turn of Vlad's Steam rewatch (Kerbin return, 00:25:24): the automatic Free to
        // Horizon switch eased from heading -87.7 to the 122.0 Horizon had saved.
        [Theory]
        [InlineData(0f, 0f, 20f, 70f)]
        [InlineData(130f, 115f, -19.3f, 82.8f)]
        [InlineData(-60f, 40f, 58.6f, 109.6f)]
        public void CarriedView_PointsTheSameWayInTheNewFrame(float yaw, float tilt, float pitchDeg, float hdgDeg)
        {
            Quaternion from = Frame(yaw, tilt), to = Frame(-25f, 10f);
            Vector3 shown = FarWatchCameraCarry.ComposeDirection(from, pitchDeg * Deg, hdgDeg * Deg);
            Vector3 view = FarWatchCameraCarry.ViewBeforeModeChange(false, shown * 31f, from, 0f, 0f);
            Assert.True(FarWatchCameraCarry.TryDecomposeOffset(to, view, out float p, out float h, out float dist));
            Assert.Equal(31.0, (double)dist, 3);
            Assert.True(FarWatchCameraCarry.AngleBetweenDeg(shown, FarWatchCameraCarry.ComposeDirection(to, p, h)) < 0.1f);
        }

        // catches: the map's parked camera read as the view: the held angles in the old frame give it.
        [Fact]
        public void WithTheMapOpen_TheHeldAnglesGiveTheView_NotTheParkedCamera()
        {
            Quaternion from = Frame(130f, 115f);
            Vector3 want = FarWatchCameraCarry.ComposeDirection(from, 25f * Deg, -88f * Deg);
            Vector3 view = FarWatchCameraCarry.ViewBeforeModeChange(true, new Vector3(0f, 150000f, 0f), from, 25f * Deg, -88f * Deg);
            Assert.True(FarWatchCameraCarry.AngleBetweenDeg(want, view) < 0.1f);
        }

        // catches: a view from below in the new frame written past stock's lowest pitch, which stock
        // shows at the limit while the player's drag first has to come back over the difference.
        [Theory]
        [InlineData(-69.6f * Deg, StockMin)]
        [InlineData(89.9f * Deg, StockMax)]
        [InlineData(-43.5f * Deg, -43.5f * Deg)]
        [InlineData(35f * Deg, 35f * Deg)]
        public void CarriedPitch_IsHeldToStocksRange(float pitch, float want)
        {
            Assert.Equal((double)want, (double)FarWatchCameraCarry.ClampPitchRad(pitch, StockMin, StockMax), 5);
        }

        // catches: the saved view of the incoming mode winning again over the one on screen, or V
        // and a step to another ship losing theirs.
        [Fact]
        public void SourceGate_AutomaticSwitchCarries_VAndAStepDoNot()
        {
            string watch = FarWatchSource.Strip(FarWatchSource.Read("Controllers", "WatchModeController.cs"));
            string change = FarWatchSource.Body(watch, "private void ChangeWatchCameraMode(");
            Assert.Contains("bool remembered = !carryView && TryRestoreRememberedWatchCameraState(", change);
            InOrder(change, "heldPitch = heldCamera.camPitch;", "!nearFrameCarryPending", "TryReadNearHeldViewDirection(", "ApplyCameraTarget(state);",
                "heldCamera.camPitch = heldPitch;", "PlaceNearWatchViewAfterModeChange(", "host.ApplyFarWatchCameraModeToggle(");
            Assert.Contains("ChangeWatchCameraMode(state, nextMode, byPlayer: true);",
                FarWatchSource.Body(watch, "internal void ToggleCameraMode()"));
            InOrder(FarWatchSource.Body(watch, "private void StepWatchOrbitClass("),
                "bool steppedGhost = watchStepFirstReading;", "watchStepFirstReading = false;",
                "watchOrbitModeCheckPending = true;", "carryView: !steppedGhost");
            InOrder(FarWatchSource.Body(watch, "internal void EnterWatchMode(int index)"),
                "TryStartWatchSession(", "watchStepFirstReading = switching;");

            string far = FarWatchSource.Body(
                FarWatchSource.Strip(FarWatchSource.Read("Controllers", "FarWatchController.CameraCarry.cs")),
                "internal bool ApplyWatchCameraModeToggle(");
            InOrder(far, "from, freeNearGround, out heldBefore", "GetAutoModeForVessel(active)", "StopModeEase(\"mode-changed\");",
                "FarWatchCameraCarry.ViewBeforeModeChange(host.IsMapViewOnForFarWatch", "bool carried = carryView && viewRead;",
                "ClampPitchRad(onScreenPitch, cam.minPitch, cam.maxPitch)", "SetFrameBlendDone(cam);", "WatchCameraModeEase.Start(");
        }

        // catches: a switch to another ship turning the camera again (owner 2026-12-23), a late
        // first reading cutting a view the player already looks at, or V losing its ease.
        [Theory]
        [InlineData(true, 0, true)]
        [InlineData(true, 30, true)]
        [InlineData(true, 31, false)]
        [InlineData(false, 0, false)]
        public void AFirstReadingRightAfterASwitch_IsACut(bool firstReading, int frames, bool expected)
        {
            Assert.Equal(expected, WatchCameraOrbitSwitch.IsGhostSwitchCut(firstReading, frames));
        }

        [Fact]
        public void SourceGate_ACutEasesNothing_NearAndFar()
        {
            string watch = FarWatchSource.Strip(FarWatchSource.Read("Controllers", "WatchModeController.cs"));
            InOrder(FarWatchSource.Body(watch, "private void StepWatchOrbitClass("),
                "int framesSinceSwitch = ReadRollFrameCore() - watchStepFrame;",
                "bool cut = WatchCameraOrbitSwitch.IsGhostSwitchCut(steppedGhost, framesSinceSwitch);", "carryView: !steppedGhost, cut: cut);");
            InOrder(FarWatchSource.Body(watch, "private void ChangeWatchCameraMode("), "if (cut)",
                "StopWatchCameraRoll(\"ghost-switch\");", "else", "ArmWatchCameraRoll(");
            string near = FarWatchSource.Strip(FarWatchSource.Read("Controllers", "WatchModeController.CameraFrame.cs"));
            Assert.Contains("if (hasViewOffset && !cut)", FarWatchSource.Body(near, "private void PlaceNearWatchViewAfterModeChange("));
            string far = FarWatchSource.Strip(FarWatchSource.Read("Controllers", "FarWatchController.CameraCarry.cs"));
            Assert.Contains("bool eased = !cut && viewRead", FarWatchSource.Body(far, "internal bool ApplyWatchCameraModeToggle("));
            // The far watch: no SOI turn for a switch to a ship in another body's space, no roll at
            // a near-ground flip on the way, and the ghost's horizon until the drone is there.
            InOrder(FarWatchSource.Body(far, "internal void PlaceViewForGhostSwitch()"), "soiSwingActive = false;",
                "soiSwingLastBody = null;", "ghostSwitchFramePending = true;", "FlightCamera.GetAutoModeForVessel(active);");
            Assert.Contains("!holdStartCarryPending && !ghostSwitchFramePending", far);
            InOrder(FarWatchSource.Body(far, "internal void TurnPivotToGhostFrame("), "GetFoR(FoRModes.SRF_NORTH);",
                "GetFoR(FoRModes.SRF_NORTH, pivot);", "pivot.rotation = atGhost * Quaternion.Inverse(atDrone) * pivot.rotation;");
            // The turn comes before the roll and before the view on screen is sampled.
            InOrder(FarWatchSource.Body(FarWatchSource.Strip(FarWatchSource.Read("Controllers", "WatchModeController.CameraRoll.cs")),
                "internal void OnStockCameraTransformWritten("), "host.TurnFarWatchPivotToGhostFrame(cam, pivot);",
                "bool begins = rollEase.Pending;", "shownViewForward = pivot.forward;");
        }

        // catches: the ease's lowered FlightCamera.minPitch outliving the ease.
        [Fact]
        public void SourceGate_EveryEndOfAnEase_GivesStocksPitchRangeBack()
        {
            string near = FarWatchSource.Strip(FarWatchSource.Read("Controllers", "WatchModeController.CameraFrame.cs"));
            string far = FarWatchSource.Strip(FarWatchSource.Read("Controllers", "FarWatchController.CameraCarry.cs"));
            InOrder(FarWatchSource.Body(near, "private void TickNearModeEase()"), "HoldPitchRange(", "if (done)", "ReleasePitchRange(");
            InOrder(FarWatchSource.Body(far, "private void TickModeEase()"), "HoldPitchRange(", "if (done)", "ReleasePitchRange(");
            Assert.Contains("ReleasePitchRange(", FarWatchSource.Body(near, "private void StopNearModeEase("));
            Assert.Contains("ReleasePitchRange(", FarWatchSource.Body(far, "private void StopModeEase("));
            string farMain = FarWatchSource.Strip(FarWatchSource.Read("Controllers", "FarWatchController.cs"));
            Assert.Contains("StopModeEase(", FarWatchSource.Body(farMain, "internal void OnSceneExit()"));
        }

        // catches: the watch found again after it was lost coming back in the fresh entry's framing.
        [Fact]
        public void SourceGate_LostWatch_ComesBackWithItsView()
        {
            string watch = FarWatchSource.Strip(FarWatchSource.Read("Controllers", "WatchModeController.cs"));
            InOrder(FarWatchSource.Body(watch, "internal void ExitWatchMode("),
                "NoteViewForLostWatch();", "RestoreCameraAfterWatchExit(", "ResetWatchState(");
            // Only the lost-watch retry takes it; the start of any watch drops it, so read it first.
            Assert.Contains("string.Equals(via, RewatchSession.LostWatchVia, StringComparison.Ordinal)",
                FarWatchSource.Body(watch, "internal bool TransferRewatchToRecording("));
            InOrder(FarWatchSource.Body(watch, "internal void EnterWatchMode(int index)"),
                "LostWatchView lostView = lostWatchView;", "!switching && enteringForLostWatch && lostView.Valid",
                "TryStartWatchSession(", "ApplyLostWatchView(gs, lostView)", "BuildCanonicalFreshWatchCameraState(gs)");
            // A switch that does not start ends the old watch: its view is taken before the exit and
            // kept only after the failure, or the retry would come back in the fresh entry's framing.
            InOrder(FarWatchSource.Body(watch, "internal void EnterWatchMode(int index)"),
                "LostWatchView leftView = switching ? TakeViewForLostWatch() : default(LostWatchView);",
                "ExitWatchMode(skipCameraRestore: true);", "if (!TryStartWatchSession(", "lostWatchView = leftView;",
                "ResetWarpAfterFailedSwitch(index);");
            Assert.Contains("lostWatchView = default(LostWatchView);",
                FarWatchSource.Body(watch, "internal bool TryCommitWatchSessionStart("));
            string far = FarWatchSource.Strip(FarWatchSource.Read("Controllers", "FarWatchController.CameraCarry.cs"));
            InOrder(FarWatchSource.Body(far, "internal void PlaceLostWatchView()"),
                "GetAutoModeForVessel(active)", "toggleViewFreeValid = freeValid;", "SetFrameBlendDone(cam);",
                "holdStartCarryPending = false;", "MarkCameraSetPoint();");
        }

        private static void InOrder(string body, params string[] tokens)
        {
            int at = 0;
            foreach (string token in tokens)
            {
                int i = body.IndexOf(token, at, StringComparison.Ordinal);
                Assert.True(i >= 0, "missing or out of order: " + token);
                at = i + token.Length;
            }
        }
    }
}
