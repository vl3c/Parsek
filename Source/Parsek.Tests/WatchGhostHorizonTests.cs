using System;
using UnityEngine;
using Xunit;

namespace Parsek.Tests
{
    // V's report of 2027-01-01 (todo WATCH-LANDED-GHOST-FAR-FROM-SHIP): the Horizon camera on a landed
    // miner leaned by the angle between the player's ship and the miner round the moon.
    public class WatchGhostHorizonTests
    {
        // catches: the near watch on the ship's horizon, and the far watch's own frame touched once the drone is there.
        [Theory]
        [InlineData(true, true, false, false, true)]   // near watch: the ghost's
        [InlineData(true, true, true, true, true)]     // takeover, the drone still beside the ship
        [InlineData(true, true, true, false, false)]   // the drone is at the ghost: stock's reading is right
        [InlineData(true, false, false, false, false)] // watch mode on, the camera back on a vessel
        [InlineData(false, true, false, false, false)]
        public void TheHorizonIsTheGhosts(bool watching, bool onGhost, bool drone, bool atShip, bool expected)
        {
            Assert.Equal(expected, WatchModeController.HorizonIsGhosts(watching, onGhost, drone, atShip));
        }

        // catches: the base frame of a chase view, or the stars, turned to the ghost's horizon.
        [Theory]
        [InlineData(FlightCamera.Modes.AUTO, FoRModes.SRF_NORTH, true)]
        [InlineData(FlightCamera.Modes.FREE, FoRModes.SRF_NORTH, true)]
        [InlineData(FlightCamera.Modes.AUTO, FoRModes.OBT_ABS, false)]
        [InlineData(FlightCamera.Modes.CHASE, FoRModes.SRF_NORTH, false)]
        [InlineData(FlightCamera.Modes.LOCKED, FoRModes.SHP_REL, false)]
        public void OnlyTheHorizonViewTurns(FlightCamera.Modes mode, FoRModes frame, bool expected)
        {
            Assert.Equal(expected, WatchModeController.IsHorizonView(mode, frame));
        }

        [Fact]
        public void LeanIsZeroForALevelPicture_AndTheTiltOtherwise()
        {
            Assert.Equal(0f, WatchModeController.LeanDeg(new Vector3(1f, 0f, 0f), new Vector3(0f, 1f, 0f)), 0.001f);
            float a = 45f * (float)Math.PI / 180f;
            var tilted = new Vector3((float)Math.Cos(a), (float)Math.Sin(a), 0f);
            Assert.Equal(45f, WatchModeController.LeanDeg(tilted, new Vector3(0f, 1f, 0f)), 0.01f);
            Assert.Equal(0f, WatchModeController.LeanDeg(Vector3.zero, new Vector3(0f, 1f, 0f)));
        }

        // catches: one reader of the camera's angles left on the active vessel's frame, which would write a
        // view in one frame and read it in the other.
        [Fact]
        public void SourceGate_EveryReaderOfTheFrame_AsksTheSameQuestion()
        {
            foreach (string file in new[] { "WatchModeController.CameraFrame.cs", "WatchModeController.MapExitView.cs" })
                Assert.DoesNotContain("FlightGlobals.GetFoR(", FarWatchSource.Strip(FarWatchSource.Read("Controllers", file)));
            string far = FarWatchSource.Strip(FarWatchSource.Read("Controllers", "FarWatchController.CameraCarry.cs"));
            string turn = FarWatchSource.Body(far, "internal void TurnPivotToGhostFrame(");
            Assert.DoesNotContain("FlightGlobals.GetFoR(", far.Replace(turn, string.Empty));
            // The turn after stock's write would come on top of the frame stock was given.
            Assert.Contains("if (!ghostSwitchFramePending || takeoverViewHoldPending)", turn);
            // The takeover's view is written in the ghost's frame, so the hold is armed before the write.
            string place = FarWatchSource.Body(far, "private void PlaceSwitchCameraCarried(");
            int arm = place.IndexOf("takeoverViewHoldPending = followGhost && followJumpPending;", StringComparison.Ordinal);
            int write = place.IndexOf("TryWriteCarriedView(", StringComparison.Ordinal);
            Assert.True(arm >= 0 && write > arm);

            string patch = FarWatchSource.Strip(FarWatchSource.Read("Patches", "WatchCameraHorizonPatch.cs"));
            Assert.Contains("AccessTools.Method(typeof(FlightCamera), \"updateFoR\"", patch);
            Assert.Contains("flight.TurnStockFrameToGhostHorizon(__instance, ref FoR);", patch);
        }
    }
}
