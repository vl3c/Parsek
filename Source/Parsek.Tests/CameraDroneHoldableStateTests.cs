using System;
using Xunit;

namespace Parsek.Tests
{
    /// <summary>
    /// Which states the far-watch drone may be written with (design-far-watch.md 6.3 step 4, todo
    /// FAR-WATCH-POLE-GHOST-ENDS-WATCH), judged by stock's own <c>Orbit</c>: the real class runs
    /// the write (<c>UpdateFromStateVectors</c>) and the driver's read back
    /// (<c>UpdateFromUT</c>), and the position it returns is compared with the one written.
    /// </summary>
    [Collection("Sequential")]
    public class CameraDroneHoldableStateTests : IDisposable
    {
        private const double UT = 1.0e7;
        private readonly Planetarium.CelestialFrame originalZup;

        public CameraDroneHoldableStateTests()
        {
            originalZup = Planetarium.Zup;
            Planetarium.CelestialFrame.PlanetaryFrame(0.0, 90.0, 37.5, ref Planetarium.Zup);
        }

        public void Dispose()
        {
            Planetarium.Zup = originalZup;
        }

        /// <summary>How far stock's orbit puts the vessel from where it was written (NaN: the vessel is destroyed).</summary>
        private static double StockMissMeters(Vector3d r, Vector3d v, double radius, double mu, out double eccentricity)
        {
            var orbit = new Orbit();
            orbit.UpdateFromStateVectors(r, v, TestBodyRegistry.CreateBody("B", radius, mu), UT);
            orbit.UpdateFromUT(UT);
            eccentricity = orbit.eccentricity;
            return (orbit.pos - r).magnitude;
        }

        private static double StockMissMeters(Vector3d r, Vector3d v, double radius, double mu)
        {
            double ignored;
            return StockMissMeters(r, v, radius, mu, out ignored);
        }

        private static void GroundState(double radius, double rotationPeriod, double latitudeDeg,
            out Vector3d r, out Vector3d v)
        {
            double lat = latitudeDeg * Math.PI / 180.0;
            r = new Vector3d(radius * Math.Cos(lat), 0.0, radius * Math.Sin(lat));
            v = new Vector3d(0.0, 2.0 * Math.PI / rotationPeriod * radius * Math.Cos(lat), 0.0);
        }

        // catches: a ghost standing near a pole (Moho: anywhere past 51 degrees) refused for an
        // eccentricity near 1, which ended the watch after three ticks and left a Rewatch.
        [Theory]
        [InlineData(200000.0, 6.5138398e10, 138984.38, 88.0)]   // Mun
        [InlineData(250000.0, 1.6860938e11, 1210000.0, 60.0)]   // Moho
        [InlineData(44000.0, 7.2170208e8, 901902.62, 70.0)]     // Pol
        [InlineData(65000.0, 2.4868349e9, 544507.43, 80.0)]     // Bop
        [InlineData(600000.0, 2.82528e12, 211926.36, 89.0)]     // Tylo
        [InlineData(600000.0, 3.5316e12, 21549.425, 89.5)]      // Kerbin, 5 km from the pole
        public void GhostAtRestNearAPole_IsValidAsItIs_AndStockHoldsIt(double radius, double mu, double rot, double lat)
        {
            Vector3d r, v;
            GroundState(radius, rot, lat, out r, out v);
            Assert.True(Math.Abs(CameraDrone.Eccentricity(r, v, mu) - 1.0) < 1e-6, "the case must sit in the old band");
            Assert.Equal(CameraDroneStateCheck.Valid, CameraDrone.ValidateState(r, v, radius, mu));
            Vector3d kept = v;
            Assert.False(CameraDrone.MakeHoldable(r, ref kept, mu));
            Assert.True(StockMissMeters(r, v, radius, mu) < 0.01);
        }

        // catches: the one state stock really cannot hold, a ghost with no speed in the still
        // frame (exactly on a pole), reaching the drone: e is 1 and the orbit reads NaN.
        [Fact]
        public void AtRestInTheStillFrame_StockReadsNaN()
        {
            const double radius = 200000.0, mu = 6.5138398e10;
            var r = new Vector3d(0.0, 0.0, radius);
            double e;
            Assert.True(double.IsNaN(StockMissMeters(r, Vector3d.zero, radius, mu, out e)));
            Assert.Equal(1.0, e);
            Assert.Equal(CameraDroneStateCheck.Radial, CameraDrone.ValidateState(r, Vector3d.zero, radius, mu));
        }

        // The pole itself, and a ghost flying due west at the ground's turning speed (its still-frame
        // speed cancels): a few centimetres per second sideways make the state one stock holds.
        [Theory]
        [InlineData(200000.0, 6.5138398e10, 138984.38, 90.0, 0.0)]
        [InlineData(200000.0, 6.5138398e10, 138984.38, 0.0, 1.0)]
        [InlineData(250000.0, 1.6860938e11, 1210000.0, 90.0, 0.0)]
        [InlineData(250000.0, 1.6860938e11, 1210000.0, 30.0, 1.0)]
        [InlineData(44000.0, 7.2170208e8, 901902.62, 90.0, 0.0)]
        [InlineData(65000.0, 2.4868349e9, 544507.43, 0.0, 0.9999)]
        [InlineData(600000.0, 2.82528e12, 211926.36, 45.0, 1.0)]
        [InlineData(600000.0, 3.5316e12, 21549.425, 0.0, 1.0)]
        public void NoSidewaysSpeed_IsMadeHoldable(double radius, double mu, double rot, double lat, double westShare)
        {
            Vector3d r, v;
            GroundState(radius, rot, lat, out r, out v);
            v = v * (1.0 - westShare);
            Vector3d asked = v;
            Assert.Equal(CameraDroneStateCheck.Radial, CameraDrone.ValidateState(r, v, radius, mu));
            Assert.True(CameraDrone.MakeHoldable(r, ref v, mu));
            Assert.Equal(CameraDroneStateCheck.Valid, CameraDrone.ValidateState(r, v, radius, mu));
            Assert.InRange((v - asked).magnitude, 0.0, 0.25);
            Assert.True(StockMissMeters(r, v, radius, mu) < 0.1);
            Vector3d again = v;
            Assert.False(CameraDrone.MakeHoldable(r, ref again, mu));
        }

        // A straight climb through escape speed off a slow world: open, no sideways speed.
        [Theory]
        [InlineData(1.5)]
        [InlineData(1.99)]
        [InlineData(2.0005)]
        [InlineData(2.01)]
        [InlineData(3.0)]
        public void StraightUp_IsMadeHoldable_AtTheSameSpeed(double v2OverCircular)
        {
            const double radius = 200000.0, mu = 6.5138398e10;
            var r = new Vector3d(0.0, 0.0, radius + 5000.0);
            double speed = Math.Sqrt(v2OverCircular * mu / r.magnitude);
            var v = new Vector3d(0.0, 0.0, speed);
            Assert.True(CameraDrone.MakeHoldable(r, ref v, mu));
            Assert.Equal(speed, v.magnitude, 6);
            Assert.True(v.z > 0.99 * speed);
            Assert.Equal(CameraDroneStateCheck.Valid, CameraDrone.ValidateState(r, v, radius, mu));
            Assert.True(StockMissMeters(r, v, radius, mu) < 1.0);
            var down = new Vector3d(0.0, 0.0, -speed);
            Assert.True(CameraDrone.MakeHoldable(r, ref down, mu));
            Assert.True(down.z < -0.99 * speed);
        }

        // Any state the check passes is one stock gives back: never NaN, never far off.
        [Fact]
        public void EveryValidState_SurvivesStocksRoundTrip()
        {
            var rnd = new Random(20261215);
            const double radius = 200000.0, mu = 6.5138398e10;
            int valid = 0, changed = 0;
            for (int i = 0; i < 20000; i++)
            {
                double share = Math.Pow(10.0, -20.0 * rnd.NextDouble());
                double v2;
                switch (i % 3)
                {
                    case 0: v2 = share; break;
                    case 1: v2 = 9.0 * rnd.NextDouble(); break;
                    default:
                        v2 = 2.0 + (rnd.Next(2) == 0 ? 1.0 : -1.0) * Math.Pow(10.0, -6.0 * rnd.NextDouble());
                        break;
                }
                share = Math.Min(share, v2);
                Vector3d up = RandomUnit(rnd);
                Vector3d side = Vector3d.Cross(up, RandomUnit(rnd)).normalized;
                Vector3d r = up * radius;
                double circular = Math.Sqrt(mu / radius);
                Vector3d v = side * (Math.Sqrt(share) * circular)
                    + up * ((rnd.Next(2) == 0 ? 1.0 : -1.0) * Math.Sqrt(v2 - share) * circular);
                if (CameraDrone.MakeHoldable(r, ref v, mu))
                    changed++;
                CameraDroneStateCheck check = CameraDrone.ValidateState(r, v, radius, mu);
                if (check != CameraDroneStateCheck.Valid)
                {
                    Assert.True(check == CameraDroneStateCheck.Parabolic, $"check={check} v2={v2:R} share={share:R} i={i}");
                    continue;
                }
                valid++;
                double miss = StockMissMeters(r, v, radius, mu);
                double bound = Math.Abs(v2 - 2.0) < 1e-4 ? 50.0 : 0.5;
                Assert.True(miss < bound, $"miss={miss} v2={v2:R} share={share:R}");
            }
            Assert.True(valid > 19000 && changed > 3000, $"valid={valid} changed={changed}");
        }

        private static Vector3d RandomUnit(Random rnd)
        {
            while (true)
            {
                var d = new Vector3d(rnd.NextDouble() * 2 - 1, rnd.NextDouble() * 2 - 1, rnd.NextDouble() * 2 - 1);
                if (d.magnitude > 0.1 && d.magnitude <= 1.0)
                    return d.normalized;
            }
        }

        // catches: an open orbit just above escape speed that stock holds at the write and loses on
        // the next tick (NaN, the vessel is destroyed). At any tick length the hyperbolic solve fails
        // up to |1 - e^2| = 4.8e-7, so the floor for an open orbit is above that; the ticks here are
        // 1x, 1,000x, 10,000x and 100,000x.
        [Theory]
        [InlineData(13000.0, 8289449.8)]        // Gilly
        [InlineData(200000.0, 6.5138398e10)]    // Mun
        [InlineData(600000.0, 3.5316e12)]       // Kerbin
        [InlineData(6000000.0, 2.82528e14)]     // Jool
        public void EveryValidState_SurvivesTheNextTick_AtAnyWarp(double radius, double mu)
        {
            double circular = Math.Sqrt(mu / radius);
            var up = new Vector3d(0.6, 0.0, 0.8);
            var side = new Vector3d(0.48, 0.8, -0.36);
            CelestialBody body = TestBodyRegistry.CreateBody("B", radius, mu);
            int lost = 0, coasted = 0;
            string first = null;
            for (int i = 0; i <= 120; i++)
            {
                double energy = Math.Pow(10.0, -5.6 + 5.6 * i / 120.0);
                for (int k = 0; k <= 40; k++)
                {
                    double share = Math.Pow(10.0, -12.0 + 11.0 * k / 40.0);
                    foreach (double v2 in new[] { 2.0 + energy, 2.0 - energy })
                    foreach (double direction in new[] { 1.0, -1.0 })
                    {
                        Vector3d r = up * radius;
                        Vector3d v = side * (Math.Sqrt(share) * circular)
                            + up * (direction * Math.Sqrt(v2 - share) * circular);
                        CameraDrone.MakeHoldable(r, ref v, mu);
                        if (CameraDrone.ValidateState(r, v, radius, mu) != CameraDroneStateCheck.Valid)
                            continue;
                        foreach (double tick in new[] { 0.02, 20.0, 200.0, 2000.0 })
                        {
                            var orbit = new Orbit();
                            orbit.UpdateFromStateVectors(r, v, body, UT);
                            orbit.UpdateFromUT(UT + tick);
                            coasted++;
                            if (!double.IsNaN(orbit.pos.magnitude) && !double.IsNaN(orbit.vel.magnitude))
                                continue;
                            lost++;
                            first = first ?? $"tick={tick} v2={v2:R} share={share:R} direction={direction}";
                        }
                    }
                }
            }
            Assert.True(lost == 0, $"lost={lost} of {coasted} first: {first}");
            Assert.True(coasted > 70000, $"coasted={coasted}");
        }

        // Garbage stays refused, and is never "repaired" into a write.
        [Fact]
        public void Garbage_IsStillRejected()
        {
            const double radius = 600000.0, mu = 3.5316e12;
            var r = new Vector3d(700000.0, 0.0, 0.0);
            var v = new Vector3d(0.0, 2000.0, 0.0);
            foreach (double bad in new[] { double.NaN, double.PositiveInfinity, double.NegativeInfinity })
            {
                var badV = new Vector3d(0.0, bad, 0.0);
                Assert.Equal(CameraDroneStateCheck.NonFinite, CameraDrone.ValidateState(new Vector3d(bad, 0, 0), v, radius, mu));
                Assert.Equal(CameraDroneStateCheck.NonFinite, CameraDrone.ValidateState(r, badV, radius, mu));
                Assert.False(CameraDrone.MakeHoldable(r, ref badV, mu));
            }
            Vector3d zeroRadius = v;
            Assert.Equal(CameraDroneStateCheck.BelowBody, CameraDrone.ValidateState(Vector3d.zero, v, radius, mu));
            Assert.Equal(CameraDroneStateCheck.BelowBody, CameraDrone.ValidateState(Vector3d.zero, v, 500.0, mu));
            Assert.False(CameraDrone.MakeHoldable(Vector3d.zero, ref zeroRadius, mu));
            Assert.Equal(CameraDroneStateCheck.BelowBody,
                CameraDrone.ValidateState(new Vector3d(598000.0, 0, 0), v, radius, mu));
        }

        [Theory]
        [InlineData(0.0)]
        [InlineData(45.0)]
        [InlineData(90.0)]
        public void EscapeSpeed_IsStillRejected(double climbDeg)
        {
            const double radius = 600000.0, mu = 3.5316e12;
            var r = new Vector3d(700000.0, 0.0, 0.0);
            double speed = Math.Sqrt(2.0 * mu / 700000.0);
            double a = climbDeg * Math.PI / 180.0;
            var v = new Vector3d(speed * Math.Sin(a), speed * Math.Cos(a), 0.0);
            Vector3d kept = v;
            Assert.False(CameraDrone.MakeHoldable(r, ref kept, mu));
            Assert.Equal(CameraDroneStateCheck.Parabolic, CameraDrone.ValidateState(r, v, radius, mu));
        }

        [Fact]
        public void OrdinaryStates_AreNotTouched()
        {
            const double mu = 3.5316e12;
            var r = new Vector3d(700000.0, 0.0, 0.0);
            double circular = Math.Sqrt(mu / 700000.0);
            foreach (double side in new[] { 0.08, 0.5, 1.0, 1.3, 1.6 })
            {
                var v = new Vector3d(0.2 * circular, side * circular, 0.0);
                Vector3d kept = v;
                Assert.False(CameraDrone.MakeHoldable(r, ref kept, mu));
                Assert.Equal(0.0, (v - kept).magnitude);
            }
        }

        [Fact]
        public void RequiredGap_IsLargerForAnOpenOrbit()
        {
            Assert.Equal(CameraDrone.MinBoundEccentricityGap, CameraDrone.RequiredEccentricityGap(-2.0));
            Assert.Equal(CameraDrone.MinBoundEccentricityGap, CameraDrone.RequiredEccentricityGap(-1e-5));
            Assert.Equal(CameraDrone.MinOpenEccentricityGap, CameraDrone.RequiredEccentricityGap(1e-5));
            Assert.Equal(CameraDrone.MinOpenEccentricityGap, CameraDrone.RequiredEccentricityGap(5.0));
        }
    }
}
