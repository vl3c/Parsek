using System;
using Xunit;

namespace Parsek.Tests
{
    // A far-watched ghost that comes within 150 km of the player's ship and flies on past it stays with the far
    // watch (todo ROUTE-WATCH-PASS-AND-DOCK-CAMERA): V's log had the view go to the pad and back twice, 3 s apart.
    public class FarWatchPassTests
    {
        private const double Mu = 3.5316e12, Radius = 600000.0, AirTop = 670000.0;
        // Stock: CelestialBody.angularVelocity = Vector3d.down * 2 pi / rotationPeriod.
        private static readonly Vector3d Spin = new Vector3d(0.0, -2.0 * Math.PI / 21549.425, 0.0);

        private static Vector3d Pad => new Vector3d(Radius + 70.0, 0.0, 0.0);

        /// <summary>A ghost on a circular equatorial orbit, <paramref name="behindDeg"/> before the pad, flying east.</summary>
        private static void Orbiting(double altitude, double behindDeg, out Vector3d r, out Vector3d v, double speedFactor = 1.0,
            double inclinationDeg = 0.0)
        {
            double a = -behindDeg * Math.PI / 180.0, m = Radius + altitude, i = inclinationDeg * Math.PI / 180.0;
            double speed = Math.Sqrt(Mu / m) * speedFactor;
            // East at (1,0,0) is +z (Cross(Spin, p)); the plane leans about the x axis.
            r = new Vector3d(Math.Cos(a) * m, Math.Sin(a) * m * Math.Sin(i), Math.Sin(a) * m * Math.Cos(i));
            v = new Vector3d(-Math.Sin(a) * speed, Math.Cos(a) * speed * Math.Sin(i), Math.Cos(a) * speed * Math.Cos(i));
        }

        private static bool PassesPad(Vector3d r, Vector3d v, out double closest, out double away)
            => FarWatchPass.Passes(r, v, Pad, Vector3d.zero, true, Spin, Mu, AirTop, out closest, out away);

        // A base on the Mun and a looped ship in a low orbit over it: inside the hand-back distance for a minute.
        private const double MunMu = 6.5138398e10, MunRadius = 200000.0;
        private static readonly Vector3d MunSpin = new Vector3d(0.0, -2.0 * Math.PI / 138984.38, 0.0);

        private static bool PassesMunBase(double altitude, double behindDeg, out double closest, out double away, double speedFactor = 1.0)
        {
            double a = -behindDeg * Math.PI / 180.0, m = MunRadius + altitude, speed = Math.Sqrt(MunMu / m) * speedFactor;
            var r = new Vector3d(Math.Cos(a) * m, 0.0, Math.Sin(a) * m);
            var v = new Vector3d(-Math.Sin(a) * speed, 0.0, Math.Cos(a) * speed);
            return FarWatchPass.Passes(r, v, new Vector3d(MunRadius, 0.0, 0.0), Vector3d.zero, true, MunSpin, MunMu, MunRadius,
                out closest, out away);
        }

        // catches: every orbit of a looped ship over a base handing the view back and taking it again.
        [Theory]
        [InlineData(6000.0)]
        [InlineData(12000.0)]
        [InlineData(25000.0)]
        public void OrbitOverABase_IsAPass(double altitude)
        {
            Assert.True(PassesMunBase(altitude, 4.0, out double closest, out double away));
            Assert.InRange(closest, altitude - 1.0, altitude + 300.0);
            Assert.InRange(away, 60.0, 180.0);
        }

        // catches: a close pass stepped over, and the player's ship loaded round the drone (stock: 2.25 km).
        [Theory]
        [InlineData(4900.0)]
        [InlineData(3000.0)]
        public void OrbitCloseOverABase_IsNoPass(double altitude)
        {
            Assert.False(PassesMunBase(altitude, 4.0, out _, out _));
        }

        [Fact]
        public void TheLookAheadGoesFinerNearTheShip()
        {
            Assert.Equal(10.0, FarWatchPass.StepSeconds(50_000.0, 500.0));
            Assert.Equal(5.0, FarWatchPass.StepSeconds(10_000.0, 500.0));
            Assert.Equal(0.5, FarWatchPass.StepSeconds(5_100.0, 2000.0));
            Assert.Equal(10.0, FarWatchPass.StepSeconds(30_000.0, 0.0));
        }

        // catches: the ship coming home (falling into the air, or down on it) kept from the near watch.
        [Fact]
        public void ComingDown_IsNoPass()
        {
            Assert.False(PassesMunBase(12000.0, 4.0, out _, out _, 0.3));
            Orbiting(40000.0, 1.0, out Vector3d r, out Vector3d v);
            Assert.False(PassesPad(r, v, out _, out _));
        }

        // catches: a ghost that comes to the player's own station (it stays near) kept by the far watch.
        [Fact]
        public void ShipOnNearlyTheSameOrbit_IsNoPass()
        {
            Orbiting(100000.0, 0.0, out Vector3d ship, out Vector3d shipVel);
            Orbiting(101000.0, 2.0, out Vector3d r, out Vector3d v);
            Assert.False(FarWatchPass.Passes(r, v, ship, shipVel, false, Spin, Mu, AirTop, out _, out _));
        }

        [Fact]
        public void ShipOnACrossingOrbit_IsAPass_UnlessTheyMeet()
        {
            Orbiting(115000.0, 0.0, out Vector3d ship, out Vector3d shipVel);
            Orbiting(100000.0, 1.0, out Vector3d r, out Vector3d v, inclinationDeg: 60.0);
            Assert.True(FarWatchPass.Passes(r, v, ship, shipVel, false, Spin, Mu, AirTop, out double closest, out _));
            Assert.InRange(closest, 14000.0, 19000.0);

            // The drone flies beside the ghost: a meeting at a few km would load the player's ship round it.
            Orbiting(203000.0, 3.0, out r, out v, inclinationDeg: 60.0);
            Orbiting(200000.0, 3.0, out ship, out shipVel);
            Assert.False(FarWatchPass.Passes(r, v, ship, shipVel, false, Spin, Mu, AirTop, out _, out _));
        }

        // catches: the pad left standing while the planet turns under a slow high ship.
        [Fact]
        public void ThePadTurnsWithThePlanet()
        {
            double sync = Math.Pow(Mu * Math.Pow(21549.425 / (2.0 * Math.PI), 2.0), 1.0 / 3.0);
            // Within no takeover distance ever, but the relative motion is what is read: a synchronous ship and a pad
            // lifted to 20 km under it never part.
            var ship = new Vector3d(sync - 20000.0, 0.0, 0.0);
            Orbiting(sync - Radius, 0.0, out Vector3d r, out Vector3d v);
            Assert.False(FarWatchPass.Passes(r, v, ship, Vector3d.zero, true, Spin, Mu, AirTop, out _, out _));
            Assert.True(FarWatchPass.Passes(r, v, ship, Vector3d.zero, true, Spin * -1.0, Mu, AirTop, out _, out _));
        }

        [Fact]
        public void UnusableState_IsNoPass()
        {
            Orbiting(100000.0, 4.0, out Vector3d r, out Vector3d v);
            Assert.False(PassesPad(r, Vector3d.zero, out _, out _));
            Assert.False(PassesPad(r, new Vector3d(double.NaN, 0.0, 0.0), out _, out _));
            Assert.False(FarWatchPass.Passes(r, v, Pad, Vector3d.zero, true, Spin, 0.0, AirTop, out _, out _));
        }
    }
}
