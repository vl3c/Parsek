using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using Parsek.Patches;
using UnityEngine;
using Xunit;

// The mod's types by their real full names, so the readers that go by name see its shapes
// (HullcamVDS Continued 0.2.2.6).
namespace HullcamVDS
{
#pragma warning disable IDE0051, IDE0060, CS0108
    public class CameraFilter { public enum eCameraMode { Normal = 0, DockingCam = 1, NightVision = 8 } }

    public class ShapeHullCamera
    {
        public float cameraFoVMax = 60f;
        public float cameraFoVMin = 60f;
        public float cameraZoomMult = 1.25f;
        public Vector3 cameraPosition = Vector3.zero;
        public Vector3 cameraForward = Vector3.forward;
        public Vector3 cameraUp = Vector3.up;
        public string cameraTransformName = "";
        public float cameraClip = 0.1f;
        public string cameraName = "Hull";
        public float cameraMode = 0f;

        protected static void CycleCamera(int direction) { }
        protected void Activate() { }
        private void UpdateCamera() { }
    }

    public class EVACamera : ShapeHullCamera
    {
        public new float cameraFoVMax = 75f;
        public new float cameraFoVMin = 50f;
        public new float cameraZoomMult = 1.1f;
    }

    public class ShapeFilter { public void SetMode(CameraFilter.eCameraMode mode) { } }
    public class ShapeFilterChanged { public void SetMode(int mode) { } }
#pragma warning restore IDE0051, IDE0060, CS0108
}

namespace Parsek.Tests
{
    /// <summary>The cameras mounted on the watched ship: V's order, when the view shows, waits or
    /// is dropped, the lens, and what is read from HullcamVDS (owner request 2026-12-24).</summary>
    [Collection("Sequential")]
    public class WatchMountedCameraTests : IDisposable
    {
        private readonly List<string> logLines = new List<string>();

        public WatchMountedCameraTests()
        {
            ParsekLog.ResetTestOverrides();
            ParsekLog.TestSinkForTesting = line => logLines.Add(line);
            ParsekLog.VerboseOverrideForTesting = true;
        }

        public void Dispose()
        {
            ParsekLog.ResetTestOverrides();
            ParsekLog.SuppressLogging = true;
        }

        // catches: V changing for a ship with no camera, or a camera skipped.
        [Theory]
        [InlineData(0, "horizon", "free", "horizon")]
        [InlineData(1, "horizon", "cam0", "free", "horizon")]
        [InlineData(3, "horizon", "cam0", "cam1", "cam2", "free", "horizon")]
        public void VKey_GoesFreeHorizonEachCamera_ThenFree(int cameras, params string[] expected)
        {
            bool horizon = false;
            int chosen = -1;
            var seen = new List<string>();
            foreach (string _ in expected)
            {
                switch (WatchMountedCameraRules.NextKeyStep(horizon, chosen, cameras, out int next))
                {
                    case WatchCameraKeyStep.ToggleMode: horizon = !horizon; chosen = -1; break;
                    case WatchCameraKeyStep.MountedCamera: chosen = next; break;
                    case WatchCameraKeyStep.BackToFree: horizon = false; chosen = -1; break;
                }
                seen.Add(chosen >= 0 ? "cam" + chosen : horizon ? "horizon" : "free");
            }
            Assert.Equal(expected, seen.ToArray());
        }

        [Fact]
        public void VKey_LastCameraGone_GoesBackToFree()
        {
            // The ship lost cameras after the choice: the chosen one is now the last.
            Assert.Equal(WatchCameraKeyStep.BackToFree, WatchMountedCameraRules.NextKeyStep(true, 1, 2, out int _));
            Assert.Equal(WatchCameraKeyStep.BackToFree, WatchMountedCameraRules.NextKeyStep(false, 0, 1, out int _));
        }

        // catches: the map or a ghost rebuild losing the choice, or a jettisoned camera keeping it.
        [Theory]
        [InlineData(true, true, true, 0, "Show", null)]
        [InlineData(false, true, true, 0, "Suspend", "not-flight-view")]
        [InlineData(false, false, false, 99, "Suspend", "not-flight-view")]
        [InlineData(true, false, false, 99, "Suspend", "ghost-not-drawn")]
        [InlineData(true, true, false, 1, "Suspend", "camera-not-on-ship")]
        [InlineData(true, true, false, 5, "Drop", "camera-not-on-ship")]
        public void View_WaitsForMapAndRebuild_DropsWhenTheCameraLeftTheShip(
            bool flightView, bool drawn, bool onShip, int missing, string expected, string reason)
        {
            Assert.Equal(expected, WatchMountedCameraRules.DecideView(flightView, drawn, onShip, missing, out string why).ToString());
            Assert.Equal(reason, why);
        }

        [Fact]
        public void Zoom_StaysBetweenTheCamerasLimits()
        {
            var cam = new WatchMountedCamera { FovMin = 20f, FovMax = 60f, ZoomStep = 1.25f };
            Assert.Equal(48.0, WatchMountedCameraRules.ZoomedFov(60f, 1, cam), 3);
            Assert.Equal(60.0, WatchMountedCameraRules.ZoomedFov(60f, -1, cam), 3);
            Assert.Equal(20.0, WatchMountedCameraRules.ZoomedFov(21f, 1, cam), 3);
            // A fixed lens, and a step no zoom can use.
            Assert.Equal(60.0, WatchMountedCameraRules.ZoomedFov(60f, 1, new WatchMountedCamera()), 3);
            Assert.Equal(48.0, WatchMountedCameraRules.ZoomedFov(60f, 1,
                new WatchMountedCamera { FovMin = 20f, FovMax = 60f, ZoomStep = 0f }), 3);
        }

        [Fact]
        public void Message_NamesTheCamera_AndItsPlaceAmongSeveral()
        {
            Assert.Equal("Camera: NavCam", WatchMountedCameraRules.ChosenMessage("NavCam", 0, 1));
            Assert.Equal("Camera: NavCam (2 of 4)", WatchMountedCameraRules.ChosenMessage("NavCam", 1, 4));
        }

        // catches: two parts of one kind sharing a camera, or a part with two cameras giving one.
        [Fact]
        public void ShipCameras_FollowThePartOrder_EachWithItsOwnPart()
        {
            var ship = new ConfigNode("VESSEL");
            void Part(string name, string pid)
            {
                ConfigNode p = ship.AddNode("PART");
                p.AddValue("name", name);
                if (pid != null) p.AddValue("persistentId", pid);
            }
            Part("mk1pod.v2", "10");
            Part("hc.navcam", "11");
            Part("hc.booster", "12");
            Part("hc.navcam", "13");
            Part("hc.navcam", null);
            IList<WatchMountedCamera> CamerasOf(string name)
            {
                if (name == "hc.navcam")
                    return new[] { new WatchMountedCamera { Name = "NavCam", ModuleIndex = 1 } };
                if (name == "hc.booster")
                    return new[]
                    {
                        new WatchMountedCamera { Name = "Up", ModuleIndex = 1 },
                        new WatchMountedCamera { Name = "Down", ModuleIndex = 2 }
                    };
                return null;
            }

            List<WatchMountedCamera> found = WatchMountedCameraRules.ReadShipCameras(ship, n => n, CamerasOf);
            Assert.Equal(new[] { "11:NavCam", "12:Up", "12:Down", "13:NavCam" },
                found.Select(c => c.PartPid + ":" + c.Name).ToArray());
            // The same camera read again from the ship's next ghost is the same camera.
            List<WatchMountedCamera> again = WatchMountedCameraRules.ReadShipCameras(ship, n => n, CamerasOf);
            Assert.Equal(2, WatchMountedCameraRules.IndexOf(again, found[2]));
            Assert.Equal(-1, WatchMountedCameraRules.IndexOf(again, null));
            Assert.Equal(-1, WatchMountedCameraRules.IndexOf(again, new WatchMountedCamera { PartPid = 13, ModuleIndex = 4 }));
            Assert.Empty(WatchMountedCameraRules.ReadShipCameras(null, n => n, CamerasOf));
        }

        // catches: a kerbal in an outside seat or on EVA left out of V's round, a ship's part taken for a
        // kerbal, or two kerbals sharing one view.
        [Fact]
        public void KerbalsOutside_EachGiveAView_NamedAfterThem()
        {
            var rover = new ConfigNode("VESSEL");
            void Part(string name, string pid, string crew)
            {
                ConfigNode p = rover.AddNode("PART");
                p.AddValue("name", name);
                p.AddValue("persistentId", pid);
                if (crew != null) p.AddValue("crew", crew);
            }
            Part("mk1pod.v2", "10", "Bob Kerman");
            Part("kerbalEVA", "11", "Jebediah Kerman");
            Part("seatExternalCmd", "12", null);
            Part("kerbalEVAfemaleVintage", "13", "Valentina Kerman");
            Part("kerbalEVAFuture", "14", null);

            List<WatchMountedCamera> found = WatchKerbalView.ReadKerbalCameras(rover, n => n, "Rover", 60f);
            Assert.Equal(new[] { "11:EVA, Jebediah Kerman", "13:EVA, Valentina Kerman", "14:EVA, Rover" },
                found.Select(c => c.PartPid + ":" + c.Name).ToArray());
            Assert.All(found, c => Assert.True(c.IsEyes && c.Cabin == null && c.FovStart == 60f && c.FovMin < 60f && c.FovMax > 60f));
            Assert.Equal(1, WatchMountedCameraRules.IndexOf(
                WatchKerbalView.ReadKerbalCameras(rover, n => n, "Rover", 60f), found[1]));
            // A camera on the same part is another view than his eyes.
            Assert.False(found[0].SameCameraAs(new WatchMountedCamera { PartPid = 11, ModuleIndex = 0 }));
            Assert.Empty(WatchKerbalView.ReadKerbalCameras(null, n => n, "Rover", 60f));
        }

        // catches: V giving two stops for one kerbal, HullcamVDS's own and his eyes.
        [Fact]
        public void TheModsCameraOnAKerbal_GivesWayToHisEyes()
        {
            var asked = new List<string>();
            Func<string, IList<WatchMountedCamera>> cameras = WatchKerbalView.ExceptOnKerbals(name =>
            {
                asked.Add(name);
                return new[] { new WatchMountedCamera { Name = name } };
            });
            Assert.Null(cameras("kerbalEVASlimSuit"));
            Assert.Equal("hc.navcam", Assert.Single(cameras("hc.navcam")).Name);
            Assert.Equal(new[] { "hc.navcam" }, asked);
        }

        // catches: the head turning past its limits, keeping the last kerbal's turn, or another word turning it.
        [Fact]
        public void HisHead_TurnsToItsLimits_AndBackToAhead()
        {
            var view = new WatchKerbalView();
            Assert.True(view.TryTurnHeadToLimit("down", out float pitch, out float yaw));
            Assert.Equal((70f, 0f), (pitch, yaw));
            Assert.True(view.TryTurnHeadToLimit("left", out pitch, out yaw));
            Assert.Equal((70f, -100f), (pitch, yaw));
            Assert.True(view.TryTurnHeadToLimit("up", out pitch, out yaw));
            Assert.Equal((-60f, -100f), (pitch, yaw));
            Assert.False(view.TryTurnHeadToLimit("back", out pitch, out yaw));
            view.ResetLook();
            Assert.True(view.TryTurnHeadToLimit("ahead", out pitch, out yaw));
            Assert.Equal((0f, 0f), (pitch, yaw));
        }

        [Fact]
        public void HullcamModule_IsReadByItsFieldNames()
        {
            WatchMountedCamera c = HullcamBridge.ReadCamera(new HullcamVDS.ShapeHullCamera
            {
                cameraName = "BoosterCam", cameraPosition = new Vector3(0.1f, 0.2f, 0.3f),
                cameraForward = new Vector3(0f, -1f, 0f), cameraUp = new Vector3(0f, 0f, 1f),
                cameraFoVMin = 20f, cameraFoVMax = 80f, cameraZoomMult = 1.5f, cameraClip = 0.05f,
                cameraMode = 7f, cameraTransformName = "camT"
            }, 3);
            Assert.Equal(3, c.ModuleIndex);
            Assert.Equal("BoosterCam", c.Name);
            Assert.Equal("camT", c.TransformName);
            Assert.Equal(0.2, c.Position.y, 5);
            Assert.Equal(-1.0, c.Forward.y, 5);
            Assert.Equal(1.0, c.Up.z, 5);
            Assert.Equal(new[] { 20f, 80f, 1.5f, 0.05f }, new[] { c.FovMin, c.FovMax, c.ZoomStep, c.NearClip });
            Assert.Equal(7, c.Filter);
        }

        // catches: the kerbal's helmet camera at his feet (its prefab carries no place).
        [Fact]
        public void HullcamKerbalCamera_SitsAtTheHead_WithItsOwnLens()
        {
            WatchMountedCamera c = HullcamBridge.ReadCamera(new HullcamVDS.EVACamera(), 0);
            Assert.Equal(0.35, c.Position.y, 5);
            Assert.Equal(0.1, c.Position.z, 5);
            Assert.Equal(new[] { 50f, 75f, 1.1f, 0.08f }, new[] { c.FovMin, c.FovMax, c.ZoomStep, c.NearClip });
        }

        [Fact]
        public void HullcamModule_MissingFields_KeepTheModsDefaults()
        {
            WatchMountedCamera c = HullcamBridge.ReadCamera(new object(), 0);
            Assert.Equal("Hull", c.Name);
            Assert.Equal(new[] { 60f, 60f, 0.1f }, new[] { c.FovMin, c.FovMax, c.NearClip });
            Assert.Equal(0, c.Filter);
        }

        [Fact]
        public void HullcamMethods_ResolveOnTheModsShape_AndNotOnAnother()
        {
            foreach (string name in HullcamWatchGuard.Methods)
            {
                Assert.NotNull(HullcamWatchGuard.Resolve(typeof(HullcamVDS.ShapeHullCamera), name));
                Assert.Null(HullcamWatchGuard.Resolve(typeof(HullcamVDS.ShapeFilter), name));
                Assert.Null(HullcamWatchGuard.Resolve(null, name));
            }
            Assert.NotNull(HullcamBridge.FindSetMode(typeof(HullcamVDS.ShapeFilter)));
            Assert.Null(HullcamBridge.FindSetMode(typeof(HullcamVDS.ShapeFilterChanged)));
            Assert.Null(HullcamBridge.FindSetMode(null));
        }

        [Fact]
        public void ModAbsent_NoCameras_NoPatches_AndTheWatchRunsOn()
        {
            Assert.False(new HullcamBridge().IsLoaded);
            Assert.Contains(logLines, l => l.Contains("[Hullcam]") && l.Contains("not loaded"));
            Assert.Null(new HullcamBridge().CamerasOfPart("hc.navcam"));
            foreach (string name in HullcamWatchGuard.Methods)
                Assert.False(HullcamWatchGuard.CanPatch(name));
            Assert.True(HullcamWatchGuard.Allow("Activate"));
        }

        // catches: a code path reading the watch camera while the ship camera's pose is on it.
        [Fact]
        public void SourceGate_TheNormalCameraIsBack_BeforeAnythingReadsIt()
        {
            string watch = FarWatchSource.Strip(FarWatchSource.Read("Controllers", "WatchModeController.cs"));
            string enter = FarWatchSource.Body(watch, "internal void EnterWatchMode(int index)");
            Assert.StartsWith("RestoreOrbitCameraForLogic();", enter.TrimStart('{', ' ', '\r', '\n', '\t'));
            string exit = FarWatchSource.Body(watch, "internal void ExitWatchMode(bool skipCameraRestore");
            Before(exit, "RestoreOrbitCameraForLogic();", "NoteViewForLostWatch();");
            Before(exit, "RestoreOrbitCameraForLogic();", "RestoreCameraAfterWatchExit(");
            string flight = FarWatchSource.Strip(FarWatchSource.Read("Controllers", "ParsekFlight.cs"));
            Before(FarWatchSource.Body(flight, "void OnGUI()"), "watchMode.RestoreOrbitCameraForLogic();", "ParsekUiScale.SweepStaleLocks();");
            string rig = FarWatchSource.Read("Controllers", "WatchMountedCameraRig.cs");
            Before(rig, "[DefaultExecutionOrder(-10000)]", "class WatchMountedCameraFrameStart");
            Before(rig, "[DefaultExecutionOrder(9000)]", "class WatchMountedCameraFrameEnd");
        }

        private static void Before(string text, string first, string second)
        {
            int a = text.IndexOf(first, StringComparison.Ordinal), b = text.IndexOf(second, StringComparison.Ordinal);
            Assert.True(a >= 0 && b > a, first + " @" + a + " before " + second + " @" + b);
        }
    }
}
