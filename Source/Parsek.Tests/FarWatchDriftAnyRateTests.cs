using System;
using System.Globalization;
using System.Threading;
using Xunit;

namespace Parsek.Tests
{
    /// <summary>
    /// The owner watch of 2026-11-29 (todo FAR-WATCH-DRIFT-RECHECK-READS-DRONE-FRAME): a Kerbal X
    /// parked on the Kerbin runway, the far watch following a Mun landing ghost with the drone
    /// low over the Mun. The 600 s drift re-check refused the still ship
    /// NOT_WHILE_MOVING_OVER_SURFACE twice (at 50x and at 5x) and handed back with the path
    /// sentence. Cause: stock's <c>Vessel.srfSpeed</c> goes through <c>Orbit.GetVel</c>, which
    /// subtracts the ACTIVE vessel's body frame velocity; with the drone at the Mun the parked
    /// ship read about the Mun's orbital speed. The same watch's rulings: any warp rate while
    /// watching a ghost, and the return point reads only the real ship.
    /// </summary>
    public class FarWatchDriftRecheckTests
    {
        // Stock's reading of the parked ship with the drone in the Mun's SOI: |vel + Kerbin's
        // frame velocity - the Mun's frame velocity - Kerbin's rotation at the ship|, which is the
        // Mun's speed around Kerbin (about 542.5 m/s).
        private const double StockSrfSpeedThroughMunFrame = 542.5;

        private static FarWatchSafetyInputs LandedShip(double srfSpeed, string source)
        {
            return new FarWatchSafetyInputs
            {
                NowUT = 1272102.55,
                ClearToSave = ClearToSaveStatus.CLEAR,
                Ship = new FarWatchSafetyVessel
                {
                    Pid = 2905720181,
                    Name = "Kerbal X",
                    LandedOrSplashed = true,
                    SrfSpeed = srfSpeed,
                    SrfSpeedSource = source,
                    Crewed = true,
                    Controllable = true,
                    Path = new FarWatchSafetyPath { Ending = FarWatchPathEnding.Final },
                },
            };
        }

        [Fact]
        public void ParkedShip_DroneLowOverTheMun_ReadsZero_AndTheDriftRecheckAccepts()
        {
            string source;
            // The re-check during a watch: the ship is not active, packed, landed.
            double read = FarWatchShipSafety.SafetySurfaceSpeed(false, true, true,
                StockSrfSpeedThroughMunFrame, 0.01, out source);
            Assert.Equal(0.0, read);
            Assert.Equal(FarWatchShipSafety.SrfSpeedPackedPinned, source);
            FarWatchSafetyVerdict v = FarWatchShipSafety.Evaluate(LandedShip(read, source));
            Assert.True(v.IsAllowed);
            Assert.Equal(FarWatchVerdictKind.Allowed, v.Kind);
            Assert.Equal(FarWatchRefusal.None, v.Reason);
        }

        [Fact]
        public void ParkedShip_StocksRawFieldWouldHaveRefused()
        {
            // The defect itself: rule 5 fed with stock's raw field refuses the still ship.
            FarWatchSafetyVerdict v = FarWatchShipSafety.Evaluate(LandedShip(StockSrfSpeedThroughMunFrame, "raw"));
            Assert.Equal(FarWatchRefusal.NotWhileMovingOverSurface, v.Reason);
        }

        [Fact]
        public void SplashedParkedShip_Mirror_ReadsZero()
        {
            string source;
            double read = FarWatchShipSafety.SafetySurfaceSpeed(false, true, true, 300.0, 0.0, out source);
            Assert.Equal(0.0, read);
            Assert.Equal(FarWatchShipSafety.SrfSpeedPackedPinned, source);
        }

        [Fact]
        public void StartCheck_ActiveRover_StillRefused()
        {
            string source;
            double read = FarWatchShipSafety.SafetySurfaceSpeed(true, false, true, 2.0, 2.0, out source);
            Assert.Equal(2.0, read);
            Assert.Equal(FarWatchShipSafety.SrfSpeedActiveStock, source);
            Assert.Equal(FarWatchRefusal.NotWhileMovingOverSurface, FarWatchShipSafety.Evaluate(LandedShip(read, source)).Reason);
        }

        [Fact]
        public void StartCheck_ActiveShipPackedAtWarp_ReadsStock()
        {
            // The active vessel reads stock's own value even when packed (stock's own frame is its).
            string source;
            Assert.Equal(0.4, FarWatchShipSafety.SafetySurfaceSpeed(true, true, true, 0.4, 0.0, out source));
            Assert.Equal(FarWatchShipSafety.SrfSpeedActiveStock, source);
        }

        [Fact]
        public void UnpackedNotActiveSlidingShip_StillRefused_ByItsOwnFrame()
        {
            string source;
            double read = FarWatchShipSafety.SafetySurfaceSpeed(false, false, true, StockSrfSpeedThroughMunFrame, 1.2, out source);
            Assert.Equal(1.2, read);
            Assert.Equal(FarWatchShipSafety.SrfSpeedOwnFrame, source);
            Assert.Equal(FarWatchRefusal.NotWhileMovingOverSurface, FarWatchShipSafety.Evaluate(LandedShip(read, source)).Reason);
        }

        [Fact]
        public void UnpackedNotActiveStillShip_Accepted_ByItsOwnFrame()
        {
            string source;
            double read = FarWatchShipSafety.SafetySurfaceSpeed(false, false, true, StockSrfSpeedThroughMunFrame, 0.05, out source);
            Assert.True(FarWatchShipSafety.Evaluate(LandedShip(read, source)).IsAllowed);
        }

        [Fact]
        public void VerdictLine_NamesTheShipsSurfaceSpeedAndItsSource()
        {
            CultureInfo saved = Thread.CurrentThread.CurrentCulture;
            try
            {
                Thread.CurrentThread.CurrentCulture = new CultureInfo("de-DE");
                FarWatchSafetyInputs i = LandedShip(0.0, FarWatchShipSafety.SrfSpeedPackedPinned);
                FarWatchSafetyVerdict v = FarWatchShipSafety.Evaluate(i);
                string line = FarWatchShipSafety.FormatVerdictLine(v, i.Ship.Path, 0, "drift", i.Ship);
                Assert.Contains("verdict=Allowed reason=None ", line);
                Assert.EndsWith("trigger=drift shipPid=2905720181 landed=True shipSrfSpeed=0.00 srfSpeedFrom=packed-pinned", line);
            }
            finally
            {
                Thread.CurrentThread.CurrentCulture = saved;
            }
        }

        [Fact]
        public void RecheckCause_PerReason()
        {
            Assert.Equal(FarWatchReturnCause.ShipUnsafe, FarWatchDecisions.RecheckReturnCause(
                new FarWatchSafetyVerdict { Kind = FarWatchVerdictKind.Refused, Reason = FarWatchRefusal.NotWhileMovingOverSurface }));
            Assert.Equal(FarWatchReturnCause.ShipUnsafe, FarWatchDecisions.RecheckReturnCause(
                new FarWatchSafetyVerdict { Kind = FarWatchVerdictKind.Refused, Reason = FarWatchRefusal.PathUnknown }));
            Assert.Equal(FarWatchReturnCause.Danger, FarWatchDecisions.RecheckReturnCause(
                new FarWatchSafetyVerdict { Kind = FarWatchVerdictKind.Refused, Reason = FarWatchRefusal.ReturnTooClose }));
            Assert.Equal(FarWatchReturnCause.ManeuverNode, FarWatchDecisions.RecheckReturnCause(
                new FarWatchSafetyVerdict { Kind = FarWatchVerdictKind.Refused, Reason = FarWatchRefusal.ReturnTooClose,
                    ReturnCause = FarWatchReturnCause.ManeuverNode }));
        }

        [Fact]
        public void ReturnTooClose_NamesTheCauseThatMadeIt()
        {
            FarWatchSafetyInputs i = LandedShip(0.0, FarWatchShipSafety.SrfSpeedPackedPinned);
            i.ShipNodeUTs.Add(i.NowUT + FarWatchShipSafety.NodeLeadSeconds + 60.0);
            FarWatchSafetyVerdict v = FarWatchShipSafety.Evaluate(i);
            Assert.Equal(FarWatchRefusal.ReturnTooClose, v.Reason);
            Assert.Equal(FarWatchReturnCause.ManeuverNode, v.ReturnCause);
            Assert.Equal(FarWatchReturnCause.ManeuverNode, FarWatchDecisions.RecheckReturnCause(v));
        }

        [Fact]
        public void ForcedReturnMessage_WordedPerReason()
        {
            Assert.Equal("Back to Kerbal X: its path reaches air or ground soon",
                FarWatchDecisions.ForcedReturnMessage(FarWatchReturnCause.Danger, "Kerbal X"));
            Assert.Equal("Back to Kerbal X: it is moving over the surface",
                FarWatchDecisions.ForcedReturnMessage(FarWatchReturnCause.ShipUnsafe, "Kerbal X", FarWatchRefusal.NotWhileMovingOverSurface));
            Assert.Equal("Back to Kerbal X: its path can no longer be predicted",
                FarWatchDecisions.ForcedReturnMessage(FarWatchReturnCause.ShipUnsafe, "Kerbal X", FarWatchRefusal.PathUnknown));
            Assert.Equal("Back to your ship: it is no longer safe to leave",
                FarWatchDecisions.ForcedReturnMessage(FarWatchReturnCause.ShipUnsafe, null, FarWatchRefusal.DockingCapture));
            // The path sentence never names a surface refusal.
            Assert.DoesNotContain(FarWatchDecisions.PathDangerMessageTail,
                FarWatchDecisions.ForcedReturnMessage(FarWatchReturnCause.ShipUnsafe, "Kerbal X", FarWatchRefusal.NotWhileMovingOverSurface));
        }
    }

    public class FarWatchAnyRateTests
    {
        private static readonly float[] Rates = { 1f, 5f, 10f, 50f, 100f, 1000f, 10000f, 100000f };

        [Fact]
        public void EveryAskedRateIsGranted()
        {
            for (int k = 0; k < Rates.Length; k++)
            {
                FarWatchWarpResult r = FarWatchWarpLimits.GrantAnyRate(k, Rates.Length);
                Assert.Equal(k, r.RateIndex);
                Assert.Equal(ClearToSaveStatus.CLEAR, r.Reason);
            }
            Assert.Equal(Rates.Length - 1, FarWatchWarpLimits.GrantAnyRate(99, Rates.Length).RateIndex);
            Assert.Equal(0, FarWatchWarpLimits.GrantAnyRate(-1, Rates.Length).RateIndex);
        }

        [Fact]
        public void GhostLowOverTheMun_StockWouldHold_TheFarWatchGrants1000x()
        {
            var i = new FarWatchWarpInputs
            {
                TargetRateIndex = 5,
                LookAhead = true,
                Mode = TimeWarp.MaxRailsRateMode.PeAltitude,
                PeModeSurfaceMargin = 0.0,
                WarpRates = Rates,
                AltitudeLimits = new[] { 0f, 5000f, 5000f, 10000f, 25000f, 30000f, 40000f, 60000f },
                MaxPhysicsRateIndex = 1,
                FixedDeltaTime = 0.02,
                GThreshold = 0.1,
                Altitude = 3000.0,
                HasSolidSurface = true,
                PqsMaxHeight = 7061.0,
                BodyRadius = 200000.0,
                GeeForce = 0.5,
            };
            FarWatchWarpResult stock = FarWatchWarpLimits.EvaluateStock(i);
            Assert.True(stock.RateIndex < 5, "stock would hold the rate: " + stock.RateIndex);
            Assert.Equal(5, FarWatchWarpLimits.GrantAnyRate(5, Rates.Length).RateIndex);
        }

        [Fact]
        public void TheReturnPointIsTheOneCeiling()
        {
            Assert.Equal(Rates.Length - 1, FarWatchWarpLimits.CeilingRateIndex(Rates, 0.02, 0.0, double.NaN));
            Assert.Equal("none", FarWatchWarpLimits.DescribeCeiling(Rates, 0.0, double.NaN, Rates.Length - 1));
            int idx = FarWatchWarpLimits.CeilingRateIndex(Rates, 0.02, 0.0, 15000.0);
            Assert.Equal(5, idx); // 1000x * 10 s = 10000 s <= 15000 s; 10000x does not fit
            Assert.Equal("return", FarWatchWarpLimits.DescribeCeiling(Rates, 0.0, 15000.0, idx));
        }

        [Fact]
        public void StocksAutomaticLowSwitch_RefusedOnlyWhileTheFarWatchOwnsTheWarp()
        {
            Assert.True(FarWatchWarpLimits.RefusesAutomaticModeSwitch(true, true));
            Assert.False(FarWatchWarpLimits.RefusesAutomaticModeSwitch(true, false));
            Assert.False(FarWatchWarpLimits.RefusesAutomaticModeSwitch(false, true));
            Assert.False(FarWatchWarpLimits.RefusesAutomaticModeSwitch(false, false));
        }

        [Fact]
        public void DroneFloor_CapsItselfAtOneKm_AtAnyRate()
        {
            // 1x on the Mun: 20 m plus half a tick's free fall (0.5 * 1.63 * 0.02^2 = 0.000326 m).
            Assert.Equal(20.000326, CameraDrone.TerrainFloorMeters(0.0, 0.02, 1.63), 9);
            // 1000x over the Mun with a 50 m/s descent: 20 + 1000 + 326 m, capped.
            Assert.Equal(FarWatchWarpLimits.MaxFloorMeters, CameraDrone.TerrainFloorMeters(-50.0, 20.0, 1.63), 9);
            Assert.Equal(FarWatchWarpLimits.MaxFloorMeters, CameraDrone.TerrainFloorMeters(-50.0, 2000.0, 1.63), 9);
        }

        [Fact]
        public void AnyRateLine_IsInvariant()
        {
            CultureInfo saved = Thread.CurrentThread.CurrentCulture;
            try
            {
                Thread.CurrentThread.CurrentCulture = new CultureInfo("de-DE");
                Assert.Equal("warp limit source=ghost rule=any-rate requested=1000 granted=1000 stockAtSource=10:NOT_WHILE_ABOUT_TO_CRASH",
                    FarWatchWarpLimits.FormatAnyRateLine("ghost", 1000f, 1000f, true, 10f, ClearToSaveStatus.NOT_WHILE_ABOUT_TO_CRASH));
                Assert.Equal("warp limit source=none rule=any-rate requested=0.5 granted=0.5 stockAtSource=none",
                    FarWatchWarpLimits.FormatAnyRateLine("none", 0.5f, 0.5f, false, 0f, ClearToSaveStatus.CLEAR));
            }
            finally
            {
                Thread.CurrentThread.CurrentCulture = saved;
            }
        }
    }

    /// <summary>
    /// Owner ruling 2026-11-29: the ship-danger return point, the safety re-checks and every warp
    /// stop read only the player's saved ship, never the camera drone, a ghost's map ProtoVessel
    /// or an anchor. Source gates over the paths that compute them.
    /// </summary>
    public class FarWatchReadsOnlyTheShipGateTests
    {
        private static string Controller() => FarWatchSource.Strip(FarWatchSource.Read("Controllers", "FarWatchController.cs"));
        private static string Warp() => FarWatchSource.Strip(FarWatchSource.Read("Controllers", "FarWatchController.Warp.cs"));
        private static string Gatherer() => FarWatchSource.Strip(FarWatchSource.Read("Controllers", "FarWatchPathGatherer.cs"));

        private static void AssertNoForeignVessel(string body, string what)
        {
            foreach (string bad in new[] { "ActiveVessel", "FlownVessel", "drone", "Drone", "GhostMapPresence", "ghostWarp", "ghostIndex", "Anchor", "anchor" })
                Assert.False(body.Contains(bad), what + " reads " + bad);
        }

        [Fact]
        public void Admission_ReadsTheSavedShipWhileRunning_AndStockOnlyWhileIdle()
        {
            string body = FarWatchSource.Body(Controller(), "internal FarWatchSafetyVerdict EvaluateAdmission(");
            Assert.Contains("Vessel s = IsRunning ? ship : BorrowedFocus.FlownVessel();", body);
            Assert.Contains("FarWatchPathGatherer.Gather(s, !IsRunning, ", body);
            int idle = body.IndexOf("if (!IsRunning)", StringComparison.Ordinal);
            int cts = body.IndexOf("FlightGlobals.ClearToSave(", StringComparison.Ordinal);
            Assert.True(idle >= 0 && cts > idle, "ClearToSave must be read only inside the idle branch");
            Assert.Equal(1, CountOf(body, "FlownVessel"));
            Assert.DoesNotContain("ActiveVessel", body);
        }

        [Fact]
        public void Recheck_ReadsOnlyTheShip()
        {
            string body = FarWatchSource.Body(Controller(), "private void CheckReturnAndRecheck(");
            AssertNoForeignVessel(body, "CheckReturnAndRecheck");
            Assert.Contains("ship.mainBody", body);
            Assert.Contains("ReadNodeUTs(ship, ", body);
            Assert.Contains("ReadAlarmUTs(ship.persistentId, ", body);
        }

        [Fact]
        public void ReturnPoint_ComesOnlyFromTheShipsVerdict()
        {
            string body = FarWatchSource.Body(Controller(), "private void AdoptVerdict(");
            AssertNoForeignVessel(body, "AdoptVerdict");
            Assert.Contains("returnUT = ", body);
        }

        [Fact]
        public void WarpCeiling_ReadsOnlyTheReturnPoint()
        {
            string body = FarWatchSource.Body(Warp(), "private void ApplyWarpCeiling(");
            AssertNoForeignVessel(body, "ApplyWarpCeiling");
            Assert.Contains("FarWatchWarpLimits.CeilingRateIndex(tw.warpRates, Time.fixedDeltaTime, now, returnUT)", body);
        }

        [Fact]
        public void Gatherer_NeverFeedsStocksRawSurfaceSpeed()
        {
            string body = FarWatchSource.Body(Gatherer(), "internal static FarWatchSafetyVessel Describe(");
            Assert.DoesNotContain("SrfSpeed = v.srfSpeed", body);
            Assert.Contains("SafetySurfaceSpeed(v, isActive, ", body);
            Assert.DoesNotContain("ActiveVessel", Gatherer());
            Assert.DoesNotContain("FlownVessel", Gatherer());
        }

        private static int CountOf(string s, string what)
        {
            int n = 0, at = 0;
            while ((at = s.IndexOf(what, at, StringComparison.Ordinal)) >= 0) { n++; at += what.Length; }
            return n;
        }
    }
}
