using System;
using System.Linq;
using System.Reflection;
using System.Runtime.Serialization;
using Parsek.Patches;
using Xunit;

namespace Parsek.Tests
{
    /// <summary>
    /// Stock's altimeter, vertical speed gauge, navball speed and throttle gauge in a far watch and a
    /// Mission Rewatch show the watched ship, not the camera drone held above the ground (todo
    /// WATCH-ALTIMETER-READS-THE-CAMERA).
    /// </summary>
    public class FarWatchGaugeTests
    {
        [Fact]
        public void EveryStockGaugeIsFound()
        {
            MethodBase[] gauges = FarWatchGaugePatch.TargetMethods().ToArray();
            Assert.Equal(new[] { "AltitudeTumbler", "VerticalSpeedGauge", "SpeedDisplay", "NavBall" },
                gauges.Select(m => m.DeclaringType.Name));
            Assert.All(gauges, m => Assert.Empty(m.GetParameters()));
        }

        private static Vessel Drone()
        {
            var v = (Vessel)FormatterServices.GetUninitializedObject(typeof(Vessel));
            v.altitude = 95.0;
            v.terrainAltitude = 75.0;
            v.radarAltitude = 20.0;
            v.srfSpeed = 3.0;
            v.srf_velocity = new Vector3d(0.0, 3.0, 0.0);
            v.obt_speed = 178.0;
            v.obt_velocity = new Vector3d(0.0, 178.0, 0.0);
            v.verticalSpeed = 0.0;
            v.horizontalSrfSpeed = 3.0;
            v.situation = Vessel.Situations.FLYING;
            v.vesselName = CameraDroneIdentity.DroneVesselName;
            return v;
        }

        private static void AssertDroneItself(Vessel v)
        {
            Assert.Equal(95.0, v.altitude);
            Assert.Equal(75.0, v.terrainAltitude);
            Assert.Equal(20.0, v.radarAltitude);
            Assert.Equal(3.0, v.srfSpeed);
            Assert.Equal(3.0, v.srf_velocity.y);
            Assert.Equal(178.0, v.obt_speed);
            Assert.Equal(178.0, v.obt_velocity.y);
            Assert.Equal(0.0, v.verticalSpeed);
            Assert.Equal(3.0, v.horizontalSrfSpeed);
            Assert.False(v.Landed);
            Assert.False(v.Splashed);
            Assert.Equal(Vessel.Situations.FLYING, v.situation);
            Assert.Equal(CameraDroneIdentity.DroneVesselName, v.vesselName);
        }

        [Fact]
        public void Lend_AShipInTheAir_KeepsTheSituationAndGivesBack()
        {
            Vessel drone = Drone();
            LentVesselFields own = LentVesselFields.Lend(drone, new WatchedShipReadings
            {
                ShipName = "Flea", Altitude = 80.0, HeightAboveSurface = 12.0, VerticalSpeed = -6.5, HorizontalSpeed = 4.0,
                SurfaceVelocity = new Vector3d(-3.0, 4.0, 0.0), OrbitalVelocity = new Vector3d(-5.0, 12.0, 0.0),
            });
            Assert.Equal(80.0, drone.altitude);
            Assert.Equal(68.0, drone.terrainAltitude);
            Assert.Equal(12.0, drone.radarAltitude);
            Assert.Equal(-6.5, drone.verticalSpeed);
            Assert.Equal(5.0, drone.srfSpeed);
            Assert.Equal(-3.0, drone.srf_velocity.x);
            Assert.Equal(13.0, drone.obt_speed);
            Assert.Equal(-5.0, drone.obt_velocity.x);
            Assert.Equal(4.0, drone.horizontalSrfSpeed);
            Assert.Equal("Flea", drone.vesselName);
            Assert.Equal(Vessel.Situations.FLYING, drone.situation);
            Assert.False(drone.Landed);
            own.GiveBack();
            AssertDroneItself(drone);
        }

        [Theory]
        [InlineData(false, Vessel.Situations.LANDED)]
        [InlineData(true, Vessel.Situations.SPLASHED)]
        public void Lend_AShipThatIsDown_ReadsLandedOrSplashed(bool water, Vessel.Situations expected)
        {
            Vessel drone = Drone();
            LentVesselFields own = LentVesselFields.Lend(drone,
                new WatchedShipReadings { OnSurface = true, OverWater = water });
            Assert.Equal(expected, drone.situation);
            Assert.Equal(!water, drone.Landed);
            Assert.Equal(water, drone.Splashed);
            Assert.Equal("--", drone.vesselName);
            own.GiveBack();
            AssertDroneItself(drone);
        }

        [Fact]
        public void GiveBack_WithNothingLent_DoesNothing()
        {
            default(LentVesselFields).GiveBack();
        }

        // At Kerbin's equator: up is x, the ground turns along y at 175 m/s.
        private static readonly Vector3d Up = new Vector3d(1.0, 0.0, 0.0);
        private static readonly Vector3d Ground = new Vector3d(0.0, 175.0, 0.0);

        private static WatchedShipReadings Readings(SegmentEnvironment environment, double height,
            Vector3d follow, double groundVertical, double groundHorizontal)
        {
            double up = Vector3d.Dot(follow, Up);
            var ship = new WatchedShipReadings { Altitude = 65.0 + height, HeightAboveSurface = height };
            ship.SetMotion(environment, true, groundVertical, groundHorizontal, up, (follow - Up * up).magnitude);
            ship.SetVelocity(follow, Up, Ground);
            return ship;
        }

        /// <summary>The floor takes the drone's downward speed out within 20 m of the ground.</summary>
        [Fact]
        public void AShipJustOverTheGround_KeepsItsDownwardSpeed()
        {
            WatchedShipReadings ship = Readings(SegmentEnvironment.Atmospheric, 12.0,
                new Vector3d(-6.0, 0.0, 8.0), -6.0, 8.0);
            Assert.False(ship.OnSurface);
            Assert.Equal(-6.0, ship.SurfaceVelocity.x, 9);
            Assert.Equal(8.0, ship.SurfaceVelocity.z, 9);
            Assert.Equal(10.0, ship.SurfaceVelocity.magnitude, 9);
            Assert.Equal(175.0, ship.OrbitalVelocity.y, 9);
            Assert.Equal(-6.0, ship.OrbitalVelocity.x, 9);
        }

        /// <summary>At 1000x the follow velocity of a parked ship is a fall of 98 m/s.</summary>
        [Fact]
        public void AParkedShipUnderWarp_StandsStillAndTurnsWithTheGround()
        {
            WatchedShipReadings ship = Readings(SegmentEnvironment.SurfaceStationary, 9.8,
                new Vector3d(-98.0, 0.0, 0.0), 0.0, 0.0);
            Assert.True(ship.OnSurface);
            Assert.Equal(0.0, ship.SurfaceVelocity.magnitude, 9);
            Assert.Equal(175.0, ship.OrbitalVelocity.magnitude, 9);
        }

        [Fact]
        public void ARollingShip_ReadsItsSpeedOverTheGround()
        {
            WatchedShipReadings ship = Readings(SegmentEnvironment.SurfaceMobile, 2.0,
                new Vector3d(-0.1, 0.0, 29.9), 0.0, 30.0);
            Assert.Equal(30.0, ship.SurfaceVelocity.magnitude, 9);
            Assert.Equal(30.0, ship.SurfaceVelocity.z, 9);
        }
    }
}
