using System;
using System.IO;
using UnityEngine;
using Xunit;

namespace Parsek.Tests
{
    /// <summary>
    /// The watch camera's angles where the target, the mode or the owner of the camera changes
    /// under the watch (design-far-watch.md 7.7). Stock's composition (decompiled 1.12.5
    /// FlightCamera.LateUpdate): pivot = frameOfReference * Yaw(camHdg) * Pitch(camPitch), camera
    /// at (0, 0, -distance) in it; the target's rotation is never read.
    /// </summary>
    public class WatchCameraHandoverAngleTests
    {
        private static Quaternion AxisAngle(Vector3 axis, float deg)
        {
            double half = deg * Math.PI / 360.0;
            float s = (float)Math.Sin(half);
            return new Quaternion(axis.x * s, axis.y * s, axis.z * s, (float)Math.Cos(half));
        }

        private static Quaternion Mul(Quaternion a, Quaternion b)
        {
            return new Quaternion(
                a.w * b.x + a.x * b.w + a.y * b.z - a.z * b.y,
                a.w * b.y - a.x * b.z + a.y * b.w + a.z * b.x,
                a.w * b.z + a.x * b.y - a.y * b.x + a.z * b.w,
                a.w * b.w - a.x * b.x - a.y * b.y - a.z * b.z);
        }

        private static Quaternion StockPivot(Quaternion frame, float pitch, float hdg)
        {
            return Mul(Mul(frame, AxisAngle(new Vector3(0f, 1f, 0f), hdg)), AxisAngle(new Vector3(1f, 0f, 0f), pitch));
        }

        private static Vector3 CameraDirection(Quaternion frame, float pitch, float hdg)
        {
            return WatchModeController.RotateVectorByQuaternion(StockPivot(frame, pitch, hdg), new Vector3(0f, 0f, -1f));
        }

        private static float AngleBetween(Vector3 a, Vector3 b)
        {
            double dot = a.x * b.x + a.y * b.y + a.z * b.z;
            return (float)(Math.Acos(Math.Max(-1.0, Math.Min(1.0, dot))) * 180.0 / Math.PI);
        }

        // The state TryCaptureCurrentFlightCameraState reads off a camera in that composition.
        private static WatchCameraTransitionState Capture(Quaternion frame, Quaternion target, float pitch, float hdg)
        {
            Vector3 direction;
            Assert.True(WatchModeController.TryResolveWorldOrbitDirection(StockPivot(frame, pitch, hdg), pitch, hdg, out direction));
            return new WatchCameraTransitionState
            {
                Distance = 50f, Pitch = pitch, Heading = hdg,
                HasTargetRotation = true, TargetRotation = target,
                HasWorldOrbitDirection = true, WorldOrbitDirection = direction,
            };
        }

        // catches: a loop restart or a ghost rebuild turning the view. The captured direction has
        // the angles in it twice, so applying it steps the camera even when nothing turned.
        [Theory]
        [InlineData(12f, 0f, 0f, 0f, 12.0f)]
        [InlineData(12f, 40f, 2.73f, 79.01f, 39.73f)]
        [InlineData(-35f, 110f, -39.09f, -167.36f, 63.69f)]
        public void Retarget_TheCapturedDirectionStepsTheView_TheAnglesDoNot(float pitch, float hdg,
            float oldPitchWant, float oldHdgWant, float oldStepWant)
        {
            Quaternion frame = Quaternion.identity;
            Quaternion target = Quaternion.identity; // the same frame: the old path's best case
            WatchCameraTransitionState state = Capture(frame, target, pitch, hdg);
            Vector3 before = CameraDirection(frame, pitch, hdg);

            var (oldPitch, oldHdg) = WatchModeController.CompensateTransferredWatchAngles(state, target);
            float oldStep = AngleBetween(before, CameraDirection(frame, oldPitch, oldHdg));
            Assert.InRange(oldPitch - oldPitchWant, -0.05f, 0.05f);
            Assert.InRange(oldHdg - oldHdgWant, -0.05f, 0.05f);
            Assert.InRange(oldStep - oldStepWant, -0.05f, 0.05f);

            float newPitch, newHdg;
            Assert.True(WatchModeController.TryResolveRetargetedWatchAngles(true, state, target, out newPitch, out newHdg));
            Assert.InRange(AngleBetween(before, CameraDirection(frame, newPitch, newHdg)), 0f, 0.05f);
        }

        // catches: the replacement ghost's own rotation leaking into angles stock reads in the
        // frame of reference.
        [Fact]
        public void Retarget_OntoATurnedTarget_KeepsTheView()
        {
            Quaternion frame = AxisAngle(new Vector3(0f, 0f, 1f), 63f);
            Quaternion newTarget = AxisAngle(new Vector3(1f, 0f, 0f), 80f);
            WatchCameraTransitionState state = Capture(frame, AxisAngle(new Vector3(0f, 1f, 0f), 25f), 20f, -70f);
            float p, h;
            Assert.True(WatchModeController.TryResolveRetargetedWatchAngles(true, state, newTarget, out p, out h));
            Assert.InRange(AngleBetween(CameraDirection(frame, 20f, -70f), CameraDirection(frame, p, h)), 0f, 0.05f);
        }

        // catches: a hand-over with the map open writing the view from before the map over the
        // angles a mode change or an SOI turn wrote while it was open; radians read as degrees.
        [Fact]
        public void MapOpen_TakesTheAnglesTheCameraHolds_AndKeepsTheZoom()
        {
            WatchCameraTransitionState last = Capture(Quaternion.identity, Quaternion.identity, 12f, 40f);
            last.Mode = WatchCameraMode.Free;
            last.UserModeOverride = true;
            WatchCameraTransitionState state = WatchModeController.WithParkedCameraAngles(
                last, -0.5f, (float)(Math.PI / 2.0));
            Assert.InRange(state.Pitch, -28.65f, -28.64f);
            Assert.InRange(state.Heading, 89.99f, 90.01f);
            Assert.Equal(50f, state.Distance);
            Assert.Equal(WatchCameraMode.Free, state.Mode);
            Assert.True(state.UserModeOverride);
            // The direction belongs to the angles from before the map.
            Assert.False(state.HasWorldOrbitDirection);
            Assert.False(state.HasTargetRotation);
        }

        // catches: the map's exit reading Free's angles in another frame. The near-ground line
        // crossed with the map open swaps the star frame for the horizon one, and the same numbers
        // there are another view.
        [Theory]
        [InlineData(12f, 40f)]
        [InlineData(-69.5f, 159.8f)]
        [InlineData(35f, -120f)]
        public void MapExit_AnotherFrame_KeepsTheViewNotTheNumbers(float pitch, float hdg)
        {
            const float rad = (float)(Math.PI / 180.0);
            Quaternion stars = Quaternion.identity;
            Quaternion horizon = Mul(AxisAngle(new Vector3(0f, 0f, 1f), 63f), AxisAngle(new Vector3(0f, 1f, 0f), 25f));
            Vector3 before = CameraDirection(stars, pitch, hdg);
            Assert.InRange(AngleBetween(before, FarWatchCameraCarry.ComposeDirection(stars, pitch * rad, hdg * rad)), 0f, 0.05f);
            Assert.True(AngleBetween(before, CameraDirection(horizon, pitch, hdg)) > 15f);

            float p = pitch * rad, h = hdg * rad;
            Assert.True(FarWatchCameraCarry.TryReframeAngles(stars, horizon, ref p, ref h));
            Assert.InRange(AngleBetween(before, CameraDirection(horizon, p / rad, h / rad)), 0f, 0.05f);
            Assert.True(FarWatchCameraCarry.TryReframeAngles(horizon, stars, ref p, ref h));
            Assert.InRange(AngleBetween(before, CameraDirection(stars, p / rad, h / rad)), 0f, 0.05f);
        }

        [Theory]
        [InlineData(true, true, true, true, true, "mode")]
        [InlineData(false, true, true, true, true, "target")]
        [InlineData(false, false, true, true, true, "frame")]
        [InlineData(false, false, false, true, true, "angles")]
        [InlineData(false, false, false, false, true, "player")]
        [InlineData(false, false, false, false, false, "none")]
        public void MapExit_ChangeToken(bool mode, bool target, bool frame, bool angles, bool player, string expected)
        {
            Assert.Equal(expected, WatchModeController.MapViewChangeToken(mode, target, frame, angles, player));
        }

        // The lanes read this line: MRW-5 pins turnDeg and changed.
        [Fact]
        public void MapExit_CheckLine_IsInvariantAndMeasuresTheTurn()
        {
            System.Globalization.CultureInfo saved = System.Globalization.CultureInfo.CurrentCulture;
            try
            {
                System.Globalization.CultureInfo.CurrentCulture = new System.Globalization.CultureInfo("de-DE");
                Assert.Equal(
                    "Watch camera view after the map: rec=#7 mode=Free pitch=12.0>12.0 hdg=350.0>-10.0 distance=53.1>53.1 turnDeg=0.0 cameraAt=53.1 changed=none",
                    WatchModeController.FormatViewAfterMapLine(7, WatchCameraMode.Free, 12f, 350f, 53.1f, 12f, -10f, 53.1f, 53.1f, "none"));
                Assert.Contains("turnDeg=20.0 cameraAt=150000.0 changed=player",
                    WatchModeController.FormatViewAfterMapLine(7, WatchCameraMode.HorizonLocked, 10f, 0f, 50f, 30f, 0f, 30f, 150000f, "player"));
            }
            finally { System.Globalization.CultureInfo.CurrentCulture = saved; }
        }

        // catches: the angles stock holds at the exit written instead of the map-open ones. A new
        // AUTO mode there starts stock's frame blend, which reads them back off the parked camera.
        [Fact]
        public void MapExit_WritesTheMapOpenAngles_NotStocks()
        {
            float p, h;
            Assert.True(WatchModeController.ChooseAnglesAfterMap(true, true, true, 0.2f, 1.1f, -0.7f, 2.4f, out p, out h));
            Assert.Equal(0.2f, p);
            Assert.Equal(1.1f, h);
            foreach (var c in new[] { new[] { false, true, true }, new[] { true, false, true }, new[] { true, true, false } })
            {
                Assert.False(WatchModeController.ChooseAnglesAfterMap(c[0], c[1], c[2], 0.2f, 1.1f, -0.7f, 2.4f, out p, out h));
                Assert.Equal(-0.7f, p);
                Assert.Equal(2.4f, h);
            }
        }

        // catches: the first map close of a watch started with the map open showing stock's 30 m,
        // or the 150 km stock parks the camera at.
        [Theory]
        [InlineData(true, 50f, 50f)]
        [InlineData(true, 84.7f, 84.7f)]
        [InlineData(true, 150000f, 50f)]
        [InlineData(true, float.NaN, 50f)]
        [InlineData(true, 0f, 50f)]
        [InlineData(false, 84.7f, 50f)]
        public void MapExit_FirstFlightView_TakesTheZoomTheWatchWrote(bool sampled, float mapOpen, float expected)
        {
            Assert.Equal(expected, WatchModeController.FirstFlightViewZoom(sampled, mapOpen, 150000f));
        }

        // catches: the ship's zoom read off the camera while the map has it parked 150 km out, so
        // the watch's end leaves the ship's camera there (archived FW-21, FW-36, FW-5).
        [Fact]
        public void SourceGate_ShipZoomIsNeverTheParkedOne()
        {
            string src = Read("WatchModeController.cs");
            string exit = Read("WatchModeController.MapExitView.cs");
            Assert.Contains("savedCameraDistance = ReadShipZoom(FlightCamera.fetch, savedCameraVessel,", src);
            Assert.DoesNotContain("savedCameraDistance = FlightCamera.fetch.Distance;", src);
            string far = Body(Read("FarWatchController.cs"), "private void SaveShipCamera()");
            Assert.Contains("dist = host.ReadShipZoomForFarWatch(cam, ship);", far);
            Assert.DoesNotContain("cam.Distance", far);
            InOrder(Body(exit, "internal float ReadShipZoom("), "if (!ReadMapViewEnabledCore())", "return cam.Distance;",
                "shipZoomVessel == ship", "known ? shipZoom : StockMapExitZoom(cam, ship)");
            // Only with the map closed, and only off a real ship.
            InOrder(Body(exit, "internal void SampleMapOpenView()"), "if (!ReadMapViewEnabledCore())", "NoteShipZoom(cam);",
                "return;", "if (!IsWatchingGhost)");
            InOrder(Body(exit, "private void NoteShipZoom("), "FlightCamera.TargetMode.Vessel", "CameraDrone.Is(v)", "shipZoom = cam.Distance;");
        }

        [Fact]
        public void SourceGate_MapExitWiring()
        {
            string src = Read("WatchModeController.cs");
            string exit = Read("WatchModeController.MapExitView.cs");
            InOrder(Body(src, "private void TrackWatchMapViewCamera()"),
                "NoteViewBeforeMap(cam);", "if (!mapOn && cam != null)", "if (!hasLastFlightViewCameraState)", "TakeMapOpenViewAsFirst(cam);",
                "RestoreZoomAfterMap(cam, live,", "viewBeforeMapDistance);", "PlaceViewAfterMap(cam);",
                "TickViewAfterMapCheck(cam, mapOn);", "lastFlightViewCameraState = state;");
            InOrder(Body(exit, "private void PlaceViewAfterMap("),
                "ChooseAnglesAfterMap(", "TryReframeBetweenAutoModes(", "cam.camPitch = p;", "cam.camHdg = h;", "SetNearForLerpDone(cam);",
                "nearFrameCarryPending = false;", "host.NoteViewPlacedAfterMapForWatch();", "PlaceCameraAtItsDistance(");
            Assert.Contains("cam.SetDistanceImmediate(cam.Distance);", exit);
            // After the far watch's eases and turns wrote the frame's angles.
            InOrder(Read("ParsekFlight.cs"), "watchMode.UpdateWatchCamera();", "farWatch?.SampleCameraCarry();",
                "watchMode.SampleMapOpenView();");
            Assert.Contains("holdStartCarryPending = false;",
                Body(Read("FarWatchController.CameraCarry.cs"), "internal void NoteViewPlacedAfterMap()"));
        }

        // catches: the entry framing placed again over a view the player has turned, or seconds
        // after the entry; and the reverse, dropped while the rewatch's curtain still hides it.
        [Theory]
        [InlineData(1, false, false, null)]
        [InlineData(WatchCameraOrbitSwitch.EntryFramingFrames, false, false, null)]
        [InlineData(WatchCameraOrbitSwitch.EntryFramingFrames + 1, false, false, "late")]
        [InlineData(1, true, false, "player-input")]
        [InlineData(1000, false, true, null)]
        [InlineData(1000, true, true, null)]
        public void EntryFraming_ClosesOnPlayerInputOrLate(int frames, bool input, bool curtain, string expected)
        {
            Assert.Equal(expected, WatchCameraOrbitSwitch.EntryFramingCloseReason(frames, input, curtain));
        }

        [Fact]
        public void SourceGate_HandoverWiring()
        {
            string src = Read("WatchModeController.cs");
            string frame = Read("WatchModeController.CameraFrame.cs");
            string far = Read("FarWatchController.cs");

            Assert.Contains("WithParkedCameraAngles(", Body(src, "private bool TryCaptureActiveWatchCameraState("));

            // A switch keeps the mode; the first reading changes it with the saved view and ease.
            string enter = Body(src, "internal void EnterWatchMode(int index)");
            InOrder(enter, "TryReadCameraPivotRotation(out switchPivotRotation)",
                "ResolveSwitchCameraStateForGhost(switchCameraState, gs, preserveMode: true)",
                "WriteCameraPivotRotation(switchPivotRotation)", "if (!switching)", "PlaceEntryViewUnderMap();");

            // A step to another ghost: the near-ground answer is the new ghost's before the held
            // frame is picked, or stock's next read flips the frame under the ease just started.
            InOrder(Body(frame, "private void PlaceNearWatchViewAfterModeChange("),
                "RefreshNearGroundForFree();", "held = ResolveNearHeldMode();", "TryStartNearModeEase(");
            // The far watch's twin: the flip in the toggle's own read owes no carry, which would stop the ease.
            InOrder(Body(Read("FarWatchController.CameraCarry.cs"), "internal bool ApplyWatchCameraModeToggle("),
                "GetAutoModeForVessel(active)", "holdStartCarryPending = false;", "WatchCameraModeEase.Start(");

            // The ship's own frame, blend done, before the saved angles are written.
            InOrder(Body(src, "private void RestoreCameraAfterWatchExit("),
                "flightCamera.SetTargetVessel(savedCameraVessel);", "ReleaseNearFrameForExit(", "flightCamera.camPitch =");
            InOrder(Body(src, "private void RestoreCameraToAnchorVessel("),
                "flightCamera.SetTargetVessel(target);", "ReleaseNearFrameForExit(", "flightCamera.camPitch =");
            InOrder(Body(far, "private void RestoreShipCamera("),
                "cam.SetTargetVessel(ship);", "cam.autoMode =", "SetFrameBlendDone(cam);", "cam.camPitch");
            InOrder(Body(frame, "private void ReleaseNearFrameForExit("),
                "nearFrameReleasing = true;", "cam.autoMode = FlightCamera.GetAutoModeForVessel(active);",
                "nearFrameReleasing = false;", "SetNearForLerpDone(cam);");
            Assert.Contains("if (nearFrameReleasing || !NearWatchHoldsFrame(", frame);

            InOrder(Body(frame, "private void TickNearWatchFrameCarry()"),
                "StopNearModeEase(\"carry\", log: true);", "WriteNearWatchViewInHeldFrame(");

            InOrder(Body(src, "private void StepWatchOrbitClass("),
                "TickUnreadEntryFraming();", "bool entryFraming = watchEntryClassUnread;");
        }

        private static void InOrder(string body, params string[] tokens)
        {
            int at = 0;
            foreach (string t in tokens)
            {
                int i = body.IndexOf(t, at, StringComparison.Ordinal);
                Assert.True(i >= 0, "missing or out of order: " + t);
                at = i + t.Length;
            }
        }

        private static string Read(string file)
        {
            string root = Path.GetFullPath(Path.Combine(AppDomain.CurrentDomain.BaseDirectory,
                "..", "..", "..", "..", "..", "Source", "Parsek", "Controllers"));
            return SourceScanText.StripCSharpComments(SourceTextCache.ReadAllText(Path.Combine(root, file)));
        }

        private static string Body(string src, string signature)
        {
            int start = src.IndexOf(signature, StringComparison.Ordinal);
            Assert.True(start >= 0, "missing " + signature);
            int depth = 0;
            for (int i = src.IndexOf('{', start); i < src.Length; i++)
            {
                if (src[i] == '{') depth++;
                else if (src[i] == '}' && --depth == 0)
                    return WithoutCommentLines(src.Substring(start, i - start + 1));
            }
            return WithoutCommentLines(src.Substring(start));
        }

        private static string WithoutCommentLines(string code)
        {
            return string.Join("\n", Array.FindAll(code.Split('\n'), l => !l.TrimStart().StartsWith("//", StringComparison.Ordinal)));
        }
    }
}
