using System;
using System.Globalization;
using System.IO;
using System.Threading;
using Xunit;

namespace Parsek.Tests
{
    /// <summary>
    /// The scene the ship comes back to after a far watch (design-far-watch.md 7.1 step 2,
    /// 7.2 steps 5 and 6, 9): which camera values go back onto the ship, whether the teardown
    /// waits for terrain, the settle check of a landed ship, and the drone leak checks after
    /// the teardown and at every flight load.
    /// </summary>
    public class FarWatchReloadTests
    {
        private static string Read(params string[] parts)
        {
            string root = Path.GetFullPath(Path.Combine(
                AppDomain.CurrentDomain.BaseDirectory, "..", "..", "..", "..", ".."));
            return SourceScanText.StripCSharpComments(SourceTextCache.ReadAllText(Path.Combine(root, Path.Combine(parts))));
        }

        private static string MethodBody(string src, string signature)
        {
            int start = src.IndexOf(signature, StringComparison.Ordinal);
            Assert.True(start >= 0, "method not found: " + signature);
            int open = src.IndexOf('{', start);
            int depth = 0;
            for (int i = open; i < src.Length; i++)
            {
                if (src[i] == '{') depth++;
                else if (src[i] == '}' && --depth == 0)
                    return src.Substring(open, i - open + 1);
            }
            throw new InvalidOperationException("unbalanced body: " + signature);
        }

        private static string Controller()
        {
            return Read("Source", "Parsek", "Controllers", "FarWatchController.cs");
        }

        // ------------------------------------------------------------------ camera source

        [Theory]
        [InlineData(true, true, (int)FarWatchShipCameraSource.WatchEntry)]
        [InlineData(true, false, (int)FarWatchShipCameraSource.WatchEntry)]
        [InlineData(false, true, (int)FarWatchShipCameraSource.LiveCamera)]
        [InlineData(false, false, (int)FarWatchShipCameraSource.None)]
        public void ChooseShipCameraSource_WatchEntryFirstThenTheLiveCamera(
            bool watchEntry, bool live, int expected)
        {
            Assert.Equal((FarWatchShipCameraSource)expected, FarWatchReturnChecks.ChooseShipCameraSource(watchEntry, live));
        }

        [Fact]
        public void SaveShipCamera_ReadsTheLiveCameraOnlyWhileItTargetsTheShip()
        {
            string body = MethodBody(Controller(), "private void SaveShipCamera()");
            Assert.Contains("FarWatchReturnChecks.ChooseShipCameraSource(watchEntry, liveOnShip)", body);
            Assert.Contains("cam.targetMode == FlightCamera.TargetMode.Vessel && cam.vesselTarget == ship", body);
            Assert.Contains("cam.camPitch * Mathf.Rad2Deg", body);
            Assert.Contains("cam.camHdg * Mathf.Rad2Deg", body);
        }

        // ------------------------------------------------------------------ terrain wait

        [Theory]
        [InlineData(true, false, true)]
        [InlineData(true, true, false)]
        [InlineData(false, true, false)]
        [InlineData(false, false, false)]
        public void TeardownWaitsForTerrain_OnlyForALandedShipNotInWater(bool landed, bool splashed, bool expected)
        {
            Assert.Equal(expected, FarWatchReturnChecks.TeardownWaitsForTerrain(landed, splashed));
            Assert.Equal(expected, FarWatchReturnChecks.ShouldCheckSettle(landed, splashed));
        }

        [Fact]
        public void BothTeardownSites_UseTheTerrainDecision()
        {
            string src = Controller();
            Assert.DoesNotContain("teardownWaitTerrain = ship.LandedOrSplashed", src);
            string back = MethodBody(src, "private void UpdateHandoverBack()");
            Assert.Contains("FarWatchReturnChecks.TeardownWaitsForTerrain(ship.Landed, ship.Splashed)", back);
            string abort = MethodBody(src, "private void ResolveAbort()");
            Assert.Contains("FarWatchReturnChecks.TeardownWaitsForTerrain(ship.Landed, ship.Splashed)", abort);
        }

        // ------------------------------------------------------------------ drift / classify

        [Fact]
        public void SurfaceDrift_ZeroAtTheSameSpot()
        {
            double d = FarWatchReturnChecks.SurfaceDriftMeters(-0.0972078, -74.5576761, 74.53,
                -0.0972078, -74.5576761, 74.53, 600000.0);
            Assert.True(Math.Abs(d) < 1e-6, d.ToString("R", CultureInfo.InvariantCulture));
        }

        [Fact]
        public void SurfaceDrift_MeasuresAltitudeAndArc()
        {
            double up = FarWatchReturnChecks.SurfaceDriftMeters(0, 0, 10, 0, 0, 13, 600000.0);
            Assert.InRange(up, 2.999, 3.001);
            // One thousandth of a degree of latitude on Kerbin is about 10.5 m.
            double north = FarWatchReturnChecks.SurfaceDriftMeters(0, 0, 0, 0.001, 0, 0, 600000.0);
            Assert.InRange(north, 10.4, 10.6);
        }

        [Fact]
        public void SurfaceDrift_NaNOnBadInput()
        {
            Assert.True(double.IsNaN(FarWatchReturnChecks.SurfaceDriftMeters(double.NaN, 0, 0, 0, 0, 0, 600000.0)));
            Assert.True(double.IsNaN(FarWatchReturnChecks.SurfaceDriftMeters(0, 0, 0, 0, double.PositiveInfinity, 0, 600000.0)));
            Assert.True(double.IsNaN(FarWatchReturnChecks.SurfaceDriftMeters(0, 0, 0, 0, 0, 0, 0.0)));
            Assert.True(double.IsNaN(FarWatchReturnChecks.SurfaceDriftMeters(0, 0, 0, 0, 0, 0, double.PositiveInfinity)));
        }

        [Theory]
        [InlineData(0.0, 0.0, (int)FarWatchShipSettle.Settled)]
        [InlineData(2.0, 0.5, (int)FarWatchShipSettle.Settled)]
        [InlineData(2.01, 0.0, (int)FarWatchShipSettle.Moved)]
        [InlineData(0.0, 0.51, (int)FarWatchShipSettle.Moved)]
        [InlineData(double.NaN, 0.0, (int)FarWatchShipSettle.Moved)]
        [InlineData(0.0, double.NaN, (int)FarWatchShipSettle.Moved)]
        public void ClassifyUnpacked_BoundsInclusive(double drift, double speed, int expected)
        {
            Assert.Equal((FarWatchShipSettle)expected, FarWatchReturnChecks.ClassifyUnpacked(drift, speed));
        }

        // ------------------------------------------------------------------ settle watch

        [Fact]
        public void SettleWatch_DisarmedAnswersNothing()
        {
            var w = new FarWatchShipSettleWatch();
            Assert.Null(w.Step(true, false, 0, 0));
            Assert.Equal(0, w.Ticks);
        }

        [Fact]
        public void SettleWatch_WaitsTheTicksAfterTheUnpack()
        {
            var w = new FarWatchShipSettleWatch();
            w.Arm();
            for (int i = 0; i < 5; i++)
                Assert.Null(w.Step(true, true, double.NaN, double.NaN));
            for (int i = 1; i < FarWatchReturnChecks.SettleTicksAfterUnpack; i++)
                Assert.Null(w.Step(true, false, 0.3, 0.1));
            Assert.Equal(FarWatchShipSettle.Settled, w.Step(true, false, 0.3, 0.1));
            Assert.False(w.Armed);
            Assert.Equal(5 + FarWatchReturnChecks.SettleTicksAfterUnpack, w.Ticks);
            Assert.Equal(FarWatchReturnChecks.SettleTicksAfterUnpack, w.TicksAfterUnpack);
            Assert.Null(w.Step(true, false, 0, 0));
        }

        [Fact]
        public void SettleWatch_AMovedShipAnswersMoved()
        {
            var w = new FarWatchShipSettleWatch();
            w.Arm();
            FarWatchShipSettle? v = null;
            for (int i = 0; i < FarWatchReturnChecks.SettleTicksAfterUnpack && v == null; i++)
                v = w.Step(true, false, 12.0, 3.0);
            Assert.Equal(FarWatchShipSettle.Moved, v);
        }

        [Fact]
        public void SettleWatch_ABounceAfterTheUnpackAnswersMovedEvenWhenItEndsAtRest()
        {
            var w = new FarWatchShipSettleWatch();
            w.Arm();
            Assert.Null(w.Step(true, false, 0.1, 0.9));
            FarWatchShipSettle? v = null;
            for (int i = 1; i < FarWatchReturnChecks.SettleTicksAfterUnpack && v == null; i++)
                v = w.Step(true, false, 0.1, 0.0);
            Assert.Equal(FarWatchShipSettle.Moved, v);
            Assert.Equal(0.9, w.MaxSrfSpeed);
        }

        [Fact]
        public void SettleWatch_ANonFiniteSpeedReadingAnswersMoved()
        {
            var w = new FarWatchShipSettleWatch();
            w.Arm();
            Assert.Null(w.Step(true, false, 0.1, double.NaN));
            FarWatchShipSettle? v = null;
            for (int i = 1; i < FarWatchReturnChecks.SettleTicksAfterUnpack && v == null; i++)
                v = w.Step(true, false, 0.1, 0.0);
            Assert.Equal(FarWatchShipSettle.Moved, v);
            Assert.True(double.IsNaN(w.MaxSrfSpeed));
        }

        [Fact]
        public void SettleWatch_ALostShipAnswersAtOnce()
        {
            var w = new FarWatchShipSettleWatch();
            w.Arm();
            Assert.Null(w.Step(true, true, double.NaN, double.NaN));
            Assert.Equal(FarWatchShipSettle.Lost, w.Step(false, false, double.NaN, double.NaN));
            Assert.False(w.Armed);
        }

        [Fact]
        public void SettleWatch_GivesUpOnAShipThatNeverUnpacks()
        {
            var w = new FarWatchShipSettleWatch();
            w.Arm();
            FarWatchShipSettle? v = null;
            int ticks = 0;
            while (v == null && ticks < FarWatchReturnChecks.SettleMaxTicks + 10)
            {
                v = w.Step(true, true, double.NaN, double.NaN);
                ticks++;
            }
            Assert.Equal(FarWatchShipSettle.StillPacked, v);
            Assert.Equal(FarWatchReturnChecks.SettleMaxTicks, ticks);
        }

        [Fact]
        public void SettleWatch_ReArmResetsTheCounts()
        {
            var w = new FarWatchShipSettleWatch();
            w.Arm();
            w.Step(true, false, 0, 0);
            w.Disarm();
            Assert.False(w.Armed);
            w.Arm();
            Assert.Equal(0, w.Ticks);
            Assert.Equal(0, w.TicksAfterUnpack);
        }

        [Fact]
        public void SettleLine_IsInvariant()
        {
            CultureInfo saved = Thread.CurrentThread.CurrentCulture;
            try
            {
                Thread.CurrentThread.CurrentCulture = new CultureInfo("de-DE");
                string line = FarWatchReturnChecks.FormatSettleLine(FarWatchShipSettle.Settled, 2905720181u,
                    "PRELAUNCH", 0.256, 0.04, 0.125, 63, 50);
                Assert.Equal("ship after the far watch verdict=Settled shipPid=2905720181 sit=PRELAUNCH "
                    + "driftM=0.26 srfSpeed=0.04 maxSrfSpeed=0.13 ticks=63 ticksAfterUnpack=50", line);
                string lost = FarWatchReturnChecks.FormatSettleLine(FarWatchShipSettle.Lost, 7u, null,
                    double.NaN, double.NaN, double.NaN, 3, 0);
                Assert.Equal("ship after the far watch verdict=Lost shipPid=7 sit=(none) driftM=nan srfSpeed=nan "
                    + "maxSrfSpeed=nan ticks=3 ticksAfterUnpack=0", lost);
            }
            finally
            {
                Thread.CurrentThread.CurrentCulture = saved;
            }
        }

        // ------------------------------------------------------------------ settle wiring

        [Fact]
        public void Tick_StepsTheSettleCheckOnlyWhileIdle()
        {
            string body = MethodBody(Controller(), "internal void Tick()");
            int idle = body.IndexOf("if (!IsRunning)", StringComparison.Ordinal);
            int settle = body.IndexOf("TickShipSettle();", StringComparison.Ordinal);
            int hold = body.IndexOf("OrbitPhysicsManager.HoldVesselUnpack(2)", StringComparison.Ordinal);
            Assert.True(idle >= 0 && settle > idle && hold > settle, body);
        }

        [Fact]
        public void HandoverOut_CapturesTheSpotBeforeTheSwitch()
        {
            string body = MethodBody(Controller(), "private void BeginHandoverOut()");
            int capture = body.IndexOf("CaptureShipSpot();", StringComparison.Ordinal);
            int sw = body.IndexOf("ForceSwitch(drone, \"drone\")", StringComparison.Ordinal);
            Assert.True(capture >= 0 && sw > capture, body);
            string cap = MethodBody(Controller(), "private void CaptureShipSpot()");
            Assert.Contains("FarWatchReturnChecks.ShouldCheckSettle(ship.Landed, ship.Splashed)", cap);
        }

        [Fact]
        public void FinishTeardown_ChecksForADroneThenArmsTheSettleCheck()
        {
            string body = MethodBody(Controller(), "private void FinishTeardown()");
            int check = body.IndexOf("CameraDrone.LogDronesLeft(FarWatchReturnChecks.DroneCheckTeardown, CameraDroneIdentity.DronePid)", StringComparison.Ordinal);
            int clear = body.IndexOf("CameraDroneIdentity.Clear(\"teardown\")", StringComparison.Ordinal);
            int arm = body.IndexOf("ArmShipSettle(ship);", StringComparison.Ordinal);
            int refs = body.IndexOf("ClearRefs();", StringComparison.Ordinal);
            Assert.True(check >= 0 && clear > check, "the drone check reads the pid before the identity clears");
            Assert.True(arm >= 0 && refs > arm, "the settle check takes the ship before the refs clear");
        }

        [Fact]
        public void ANewWatch_DropsAPendingSettleCheck()
        {
            string body = MethodBody(Controller(), "private void ResetPerWatchState()");
            Assert.Contains("settleWatch.Disarm()", body);
            Assert.Contains("ship settle check dropped: a new far watch started", body);
        }

        // ------------------------------------------------------------------ drone leak checks

        [Theory]
        [InlineData("Parsek Camera Drone", VesselType.Debris, 5u, 0u, true)]
        [InlineData("Parsek Camera Drone", VesselType.Ship, 5u, 0u, false)]
        [InlineData("parsek camera drone", VesselType.Debris, 5u, 0u, false)]
        [InlineData("Jumping Flea", VesselType.Ship, 5u, 5u, true)]
        [InlineData("Jumping Flea", VesselType.Ship, 5u, 6u, false)]
        [InlineData("Jumping Flea", VesselType.Ship, 0u, 0u, false)]
        [InlineData(null, VesselType.Debris, 1u, 0u, false)]
        public void IsLeftDrone_SignatureOrTheDronePid(string name, VesselType type, uint pid, uint dronePid, bool expected)
        {
            Assert.Equal(expected, FarWatchReturnChecks.IsLeftDrone(name, type, pid, dronePid));
        }

        [Fact]
        public void DroneCheckLine_CleanAndLeft()
        {
            Assert.Equal("teardown drone check drones=0 vessels=12",
                FarWatchReturnChecks.FormatDroneCheckLine(FarWatchReturnChecks.DroneCheckTeardown, 0, 12, null));
            Assert.Equal("loaded-game drone check drones=1 vessels=4: a camera drone is left in the flight pid=9 sit=LANDED state=INACTIVE",
                FarWatchReturnChecks.FormatDroneCheckLine(FarWatchReturnChecks.DroneCheckLoadedGame, 1, 4,
                    "pid=9 sit=LANDED state=INACTIVE"));
            Assert.Equal("(none) drone check drones=2 vessels=3: a camera drone is left in the flight (no detail)",
                FarWatchReturnChecks.FormatDroneCheckLine(null, 2, 3, null));
        }

        [Fact]
        public void FlightReady_RunsTheLoadedGameDroneCheck()
        {
            string body = MethodBody(Read("Source", "Parsek", "Controllers", "ParsekFlight.cs"), "void OnFlightReady()");
            // The rewatch flight start's own drone is skipped (design-mission-rewatch.md 5.3).
            Assert.Contains("CameraDrone.LogDronesLeft(FarWatchReturnChecks.DroneCheckLoadedGame, 0u,", body);
            Assert.Contains("RewatchSession.State == RewatchState.Entering ? RewatchSession.DronePid : 0u)", body);
        }

        [Fact]
        public void DroneScan_KeepsTheVesselListReadInANoInliningCore()
        {
            string src = Read("Source", "Parsek", "Controllers", "CameraDrone.cs");
            int attr = src.IndexOf("[MethodImpl(MethodImplOptions.NoInlining)]\n        private static int CountDronesInFlightCore(",
                StringComparison.Ordinal);
            if (attr < 0)
                attr = src.IndexOf("[MethodImpl(MethodImplOptions.NoInlining)]\r\n        private static int CountDronesInFlightCore(",
                    StringComparison.Ordinal);
            Assert.True(attr >= 0, "CountDronesInFlightCore must stay NoInlining");
            string outer = MethodBody(src, "internal static void LogDronesLeft(");
            Assert.DoesNotContain("FlightGlobals", outer);
        }
    }
}
