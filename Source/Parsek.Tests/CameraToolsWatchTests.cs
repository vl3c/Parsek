using System;
using System.Collections.Generic;
using System.Linq;
using UnityEngine;
using Xunit;

namespace Parsek.Tests
{
    /// <summary>
    /// Camera Tools Continued in a watch (docs/dev/design-far-watch.md 7.10): when it may run, how
    /// a camera standing in the world is held, and the members read from the mod by name.
    /// </summary>
    [Collection("Sequential")]
    public class CameraToolsWatchTests : IDisposable
    {
        private readonly List<string> logLines = new List<string>();

        public CameraToolsWatchTests()
        {
            ParsekLog.ResetTestOverrides();
            ParsekLog.TestSinkForTesting = line => logLines.Add(line);
            ParsekLog.VerboseOverrideForTesting = true;
            FakeCamTools.fetch = new FakeCamTools();
        }

        public void Dispose()
        {
            FakeCamTools.fetch = null;
            ParsekLog.ResetTestOverrides();
        }

#pragma warning disable CS0169, CS0414, CS0649, IDE0044, IDE0051
        // The members of CameraTools.CamTools 1.37.1 a watch reads, with its own access levels.
        private class FakeCamTools
        {
            public enum ToolModes { StationaryCamera, DogfightCamera, Pathing }
            public class CameraPath { public bool isGeoSpatial; }

            public static FakeCamTools fetch;
            public bool cameraToolActive;
            public ToolModes toolMode;
            private GameObject cameraParent;
            private Vector3 lastVesselCoM;
            private Part camTarget;
            private float vesselRadius;
            private Vector3 presetOffset;
            public bool maintainInitialVelocity;
            public bool useOrbital;
            public float maxRelV = 2500;
            private Vector3d initialVelocity;
            private Orbit initialOrbit;
            public bool randomMode;
            public bool autoFlybyPosition;
            private bool autoLandingCamEnabled;
            internal bool wasActiveBeforeModeChange;
            private bool activateWhenInFlightMode;
            internal bool revertWhenInFlightMode;
            private Vector3 dogfightRotationTarget;
            internal CameraPath path = new CameraPath();
            private CameraPath currentPath => path;
            internal int Activations, Reverts;
            internal bool Throws;

            private void CreateNewKeyframe() { }
            private void ViewKeyframe(int index) { }
            private void DeselectKeyframe() { }
            public void CameraActivate() { Activations++; cameraToolActive = true; }
            public void RevertCamera()
            {
                if (Throws) throw new InvalidOperationException("no camera");
                Reverts++;
                cameraToolActive = false;
            }
        }

        private class ChangedCamTools
        {
            public static ChangedCamTools fetch = new ChangedCamTools();
            public bool cameraToolActive = true;
            internal int Reverts;
            public void RevertCamera() { Reverts++; cameraToolActive = false; }
        }
#pragma warning restore CS0169, CS0414, CS0649, IDE0044, IDE0051

        private static CameraToolsBridge Bridge(Type type)
        {
            return new CameraToolsBridge(name => name == CameraToolsBridge.TypeName ? type : null);
        }

        [Theory]
        [InlineData(false, false, false, true)] // no watch: the mod is the player's
        [InlineData(true, false, true, false)]  // near watch
        [InlineData(true, true, true, true)]    // far watch and rewatch
        [InlineData(true, true, false, false)]  // a mod version whose members are not known
        public void RunsInAWatchOnlyOnTheDrone(bool watching, bool drone, bool usable, bool expected)
        {
            Assert.Equal(expected, CameraToolsRules.MayRun(watching, drone, usable));
        }

        [Theory]
        [InlineData(false, false, true, true, true)]
        [InlineData(true, true, true, true, true)]
        [InlineData(true, false, true, true, false)]  // End with the mod off would aim at the drone
        [InlineData(true, false, true, false, true)]  // stock's camera is stopped: the revert starts it
        [InlineData(true, false, false, true, true)]  // from the map the mod only takes a note
        public void RevertInAWatch(bool watching, bool active, bool flightView, bool cameraRuns, bool expected)
        {
            Assert.Equal(expected, CameraToolsRules.MayRevert(watching, active, flightView, cameraRuns));
        }

        [Theory]
        [InlineData("StationaryCamera", false, (int)CameraToolsMode.Stationary, true)]
        [InlineData("DogfightCamera", false, (int)CameraToolsMode.Chase, false)]
        [InlineData("DogfightCamera", true, (int)CameraToolsMode.Chase, false)]
        [InlineData("Pathing", false, (int)CameraToolsMode.Path, false)]
        [InlineData("Pathing", true, (int)CameraToolsMode.GroundPath, true)]
        public void ModesAndWhereTheyStand(string name, bool onGround, int expected, bool inTheWorld)
        {
            CameraToolsMode mode = CameraToolsBridge.ReadMode(name, onGround);
            Assert.Equal((CameraToolsMode)expected, mode);
            Assert.Equal(inTheWorld, CameraToolsRules.StandsInTheWorld(mode));
        }

        /// <summary>The drone is put at the scene's origin every tick, so the ship's own scene
        /// position says nothing of its flight; the planet's does. 100 ticks at 2,200 m/s.</summary>
        [Fact]
        public void StandingCamera_SeesTheWholeFlightThroughTheOriginShifts()
        {
            var planet = new Vector3d(0, -600000, 0);
            Vector3d held = Vector3d.zero;
            Vector3d step = new Vector3d(44, 0, 0);
            double flown = 0;
            for (int i = 0; i < 100; i++)
            {
                Vector3d fromPlanet = held - planet;
                planet -= step; // the ship flew on and the origin followed it
                Vector3d ship = Vector3d.zero;
                Vector3d moved = ship - CameraToolsRules.StandingPoint(planet, fromPlanet, Vector3d.zero);
                Assert.False(CameraToolsRules.IsJump(moved.magnitude, 2200, 0.02));
                flown += moved.x;
                held = ship;
            }
            Assert.Equal(4400, flown, 6);
        }

        [Fact]
        public void StandingCamera_ThatKeepsTheShipsVelocity_SeesOnlyTheChange()
        {
            var planet = new Vector3d(0, -600000, 0);
            Vector3d fromPlanet = Vector3d.zero - planet;
            planet -= new Vector3d(44, 0, 0);
            Vector3d moved = Vector3d.zero - CameraToolsRules.StandingPoint(planet, fromPlanet, new Vector3d(40, 0, 0));
            Assert.Equal(4, moved.x, 6);
        }

        /// <summary>CAM-3, run 2026-12-25_0223: the camera strayed 21.6 m while the ship flew
        /// 340 km away, because every frame's step was taken off a float. 9,000 frames at 37.7 m.</summary>
        [Fact]
        public void StandingCamera_DoesNotStrayOverALongFlight()
        {
            var start = new Vector3(3100.7f, -812.3f, 95.1f);
            Vector3d step = new Vector3d(37.7123, 1.0457, -0.3319);
            Vector3d kept = start;
            Vector3 set = start;
            Vector3 readBack = start;
            const int frames = 9000;
            for (int i = 0; i < frames; i++)
            {
                kept = CameraToolsRules.KeptPlace(kept, set, set) - step;
                set = kept;
                readBack -= (Vector3)step;
            }
            Vector3d place = (Vector3d)start - step * frames;
            Assert.True(((Vector3d)set - place).magnitude < 0.05, "strayed " + ((Vector3d)set - place).magnitude);
            Assert.True(((Vector3d)readBack - place).magnitude > 2, "the float alone holds: this test shows nothing");
        }

        [Fact]
        public void KeptPlace_GoesWithACameraThePlayerMoved()
        {
            Vector3d kept = new Vector3d(1000.00001, 2, 3);
            Vector3 set = kept;
            Vector3d moved = CameraToolsRules.KeptPlace(kept, set, set + new Vector3(0, 5, -1));
            Assert.Equal(1000.00001, moved.x, 9);
            Assert.Equal(7, moved.y, 6);
            Assert.Equal(2, moved.z, 6);
        }

        /// <summary>The mod's own limit is 2500 m/s per 0.02 s tick, which a frame of two ticks
        /// exceeds in orbit; by the ship's speed it is not reached. No time is asked for: CAM-3, run
        /// 2026-12-25_0258, took the camera 7.3 m along in the frame where the warp ended, when the
        /// ship had moved for longer than the clock had run.</summary>
        [Theory]
        [InlineData(88, 2500, 2200, 2200, 88)]
        [InlineData(2200000, 2500, 2200, 2200, 2200000)] // a second of 1000x warp
        [InlineData(44, 100, 2200, 2200, 2)]             // a low limit takes the camera along
        [InlineData(44, 0, 2200, 2200, 0)]
        [InlineData(44, -100, 2200, 2200, -2)]
        [InlineData(1, 100, 40, 500, 1)]                 // slower than half the limit
        [InlineData(4, 100, 2200, 80, 4)]                // "Maintain Vel.": passed slowly
        [InlineData(5, 100, 2200, 0, 5)]
        public void StandingStep_KeepsTheModsSpeedLimitBySpeed(double moved, double limit, double speed, double passing, double expected)
        {
            Vector3d step = CameraToolsRules.StandingStep(new Vector3d(moved, 0, 0), limit, speed, passing);
            Assert.Equal(expected, step.x, 6);
        }

        [Theory]
        [InlineData(499, 0, 0, false)]
        [InlineData(501, 0, 0, true)]
        [InlineData(4400, 2200, 2, false)]
        [InlineData(220000, 2200, 100, false)] // a frame of 1000x warp
        [InlineData(220000, 2200, 0.02, true)] // the next lap of a loop
        [InlineData(400, 0, -5000, false)]     // the clock went back
        public void Jump(double moved, double speed, double elapsed, bool expected)
        {
            Assert.Equal(expected, CameraToolsRules.IsJump(moved, speed, elapsed));
        }

        [Fact]
        public void NoMod_NothingRunsAndNothingIsLogged()
        {
            CameraToolsBridge bridge = Bridge(null);
            Assert.False(bridge.IsInstalled);
            Assert.False(bridge.IsActive);
            bridge.Release("test");
            Assert.False(bridge.PressForSeam("flyby", null));
            Assert.Empty(logLines);
        }

        [Fact]
        public void KnownShape_ReadsAndWritesThePrivateState()
        {
            CameraToolsBridge bridge = Bridge(typeof(FakeCamTools));
            Assert.True(bridge.IsUsable, bridge.Missing);
            Assert.Contains(logLines, l => l.Contains("[CameraTools]") && l.Contains("Camera Tools found: version="));
            FakeCamTools tool = FakeCamTools.fetch;
            tool.toolMode = FakeCamTools.ToolModes.Pathing;
            tool.path.isGeoSpatial = true;
            Assert.Equal(CameraToolsMode.GroundPath, bridge.Mode);
            bridge.LastShipCentre = new Vector3(1, 2, 3);
            Assert.Equal(new Vector3(1, 2, 3), bridge.LastShipCentre);
            tool.maintainInitialVelocity = true;
            Assert.True(bridge.KeepsVelocity);
            tool.randomMode = true;
            Assert.False(bridge.KeepsVelocity);
            tool.useOrbital = true;
            Assert.False(bridge.UsesOrbit); // no orbit kept yet
            Assert.Equal(2500f, bridge.SpeedLimit);
        }

        /// <summary>The path window starts the camera past the activate key, so both ways in are
        /// found for the near watch's block, each by its own arguments.</summary>
        [Fact]
        public void PathWindowsWaysIn_AreFoundByTheirArguments()
        {
            Type tool = typeof(FakeCamTools);
            Assert.NotNull(CameraToolsBridge.FindMethod(tool, CameraToolsBridge.NewKeyMethod));
            Assert.NotNull(CameraToolsBridge.FindMethod(tool, CameraToolsBridge.ViewKeyMethod, typeof(int)));
            Assert.Null(CameraToolsBridge.FindMethod(tool, CameraToolsBridge.ViewKeyMethod));
        }

        [Fact]
        public void Path_FliesFromItsFirstKeyThroughTheActivateKey()
        {
            CameraToolsBridge bridge = Bridge(typeof(FakeCamTools));
            Assert.True(bridge.PressForSeam("path", null));
            Assert.Equal(CameraToolsMode.Path, bridge.Mode);
            Assert.Equal(1, FakeCamTools.fetch.Activations);
            Assert.False(bridge.PressForSeam("other", null));
        }

        [Fact]
        public void Release_SwitchesOffThroughTheModsOwnRevert_Once()
        {
            CameraToolsBridge bridge = Bridge(typeof(FakeCamTools));
            bridge.Activate("test");
            Assert.True(bridge.IsActive);
            bridge.Release("watch-entry");
            bridge.Release("watch-entry");
            Assert.Equal(1, FakeCamTools.fetch.Reverts);
            Assert.Single(logLines.Where(l => l.Contains("Camera Tools switched off: context=watch-entry")));
        }

        [Fact]
        public void Release_OnTheMap_TakesBackTheReturn()
        {
            CameraToolsBridge bridge = Bridge(typeof(FakeCamTools));
            FakeCamTools.fetch.wasActiveBeforeModeChange = true;
            bridge.Release("watch-entry");
            Assert.False(FakeCamTools.fetch.wasActiveBeforeModeChange);
            // The camera is still under the mod's anchor: the mod gives it back as the map closes.
            Assert.True(FakeCamTools.fetch.revertWhenInFlightMode);
            Assert.Equal(0, FakeCamTools.fetch.Reverts);
            Assert.Contains(logLines, l => l.Contains("[CameraTools]") && l.Contains("will not come back on"));
        }

        [Fact]
        public void Release_ThatThrows_IsLoggedAndEndsThere()
        {
            CameraToolsBridge bridge = Bridge(typeof(FakeCamTools));
            bridge.Activate("test");
            FakeCamTools.fetch.Throws = true;
            bridge.Release("watch-entry");
            Assert.Contains(logLines, l => l.Contains("[WARN]") && l.Contains("RevertCamera") && l.Contains("no camera"));
            Assert.DoesNotContain(logLines, l => l.Contains("switched off"));
        }

        [Fact]
        public void ChangedShape_IsNotUsable_ButStillGivesTheCameraBack()
        {
            CameraToolsBridge bridge = Bridge(typeof(ChangedCamTools));
            Assert.True(bridge.IsInstalled);
            Assert.False(bridge.IsUsable);
            Assert.Contains("lastVesselCoM", bridge.Missing);
            Assert.Contains(logLines, l => l.Contains("[WARN]") && l.Contains("another shape"));
            bridge.Release("watch-entry");
            Assert.Equal(1, ChangedCamTools.fetch.Reverts);
        }

        [Fact]
        public void Seam_PressesTheModsKeys()
        {
            CameraToolsBridge bridge = Bridge(typeof(FakeCamTools));
            Assert.True(bridge.PressForSeam("chase", null));
            Assert.Equal(CameraToolsMode.Chase, bridge.Mode);
            Assert.True(bridge.PressForSeam("end", null));
            Assert.False(bridge.IsActive);
            Assert.True(bridge.PressForSeam("flyby", null));
            Assert.True(FakeCamTools.fetch.autoFlybyPosition);
            Assert.Equal(CameraToolsMode.Stationary, bridge.Mode);
            Assert.False(bridge.PressForSeam("spin", null));
        }

        /// <summary>The first thing a watch asks is a read, before anything looked the members up.</summary>
        [Fact]
        public void FirstUse_IsARead()
        {
            FakeCamTools.fetch.cameraToolActive = true;
            Assert.True(Bridge(typeof(FakeCamTools)).IsActive);
        }

        [Fact]
        public void PatchFeature_IsNamed()
        {
            Assert.Equal("Camera Tools Continued while watching", StartupNotices.PatchFeatureFor("CameraToolsActivateWatchPatch"));
            Assert.Equal("Camera Tools Continued while watching", StartupNotices.PatchFeatureFor("CameraToolsRevertWatchPatch"));
            Assert.Equal("Camera Tools Continued while watching", StartupNotices.PatchFeatureFor("CameraToolsChaseWatchPatch"));
        }
    }
}
