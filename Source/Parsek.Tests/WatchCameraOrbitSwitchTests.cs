using System;
using System.Globalization;
using System.Threading;
using Xunit;

namespace Parsek.Tests
{
    /// <summary>
    /// The watch camera's automatic mode switch by stock's rule (owner ruling 2026-12-14 21:24Z,
    /// design-far-watch.md 7.7; stock's FlightCamera.GetAutoModeForVessel): Free when the ghost's
    /// orbit clears the air (or, on an open path, above half the body's radius), HorizonLocked
    /// when it drops into the air or the ground or the ghost is landed; switched only when the
    /// class changes, with a margin against interpolation noise.
    /// </summary>
    public class WatchCameraOrbitSwitchTests
    {
        private const double KerbinMu = 3.5316e12;
        private const double KerbinRadius = 600000.0;
        private const double MunMu = 6.5138398e10;
        private const double MunRadius = 200000.0;

        // A Kerbin-like air: 1 atm at sea level, a 5.6 km scale height, nothing above 70 km. Its
        // 0.01 atm height is 5600 ln(100) = 25,789 m.
        private static double KerbinAir(double alt) => alt >= 70000.0 ? 0.0 : Math.Exp(-alt / 5600.0);
        private static double Airless(double alt) => 0.0;

        [Theory]
        // Kerbin: LKO 80 km clears the air; a 30 km periapsis is in thin air (< 0.01 atm); a 20 km
        // periapsis is in thick air; a suborbital path and a periapsis exactly at sea level are not orbits.
        [InlineData(false, 0.001, 80000.0, 80000.0, KerbinRadius, true, (int)WatchOrbitClass.Orbital)]
        [InlineData(false, 0.040, 30000.0, 80000.0, KerbinRadius, true, (int)WatchOrbitClass.Orbital)]
        [InlineData(false, 0.045, 20000.0, 80000.0, KerbinRadius, true, (int)WatchOrbitClass.Surface)]
        [InlineData(false, 0.950, -300000.0, 40000.0, KerbinRadius, true, (int)WatchOrbitClass.Surface)]
        [InlineData(false, 0.500, 0.0, 40000.0, KerbinRadius, true, (int)WatchOrbitClass.Surface)]
        // Open paths: above half the radius Orbital, under it Surface, whatever the periapsis.
        [InlineData(false, 1.200, 80000.0, 200000.0, KerbinRadius, true, (int)WatchOrbitClass.Surface)]
        [InlineData(false, 1.200, 80000.0, 400000.0, KerbinRadius, true, (int)WatchOrbitClass.Orbital)]
        [InlineData(false, 1.000, 30000.0, 90000.0, MunRadius, false, (int)WatchOrbitClass.Surface)]
        // The Mun (airless): any periapsis above sea level is an orbit, under it is not.
        [InlineData(false, 0.100, 10000.0, 30000.0, MunRadius, false, (int)WatchOrbitClass.Orbital)]
        [InlineData(false, 0.900, -50000.0, 20000.0, MunRadius, false, (int)WatchOrbitClass.Surface)]
        // Landed is Surface whatever the numbers say; an unreadable shape is Unknown.
        [InlineData(true, 0.001, 80000.0, 80000.0, KerbinRadius, true, (int)WatchOrbitClass.Surface)]
        [InlineData(false, double.NaN, 80000.0, 80000.0, KerbinRadius, true, (int)WatchOrbitClass.Unknown)]
        [InlineData(false, 0.100, double.NaN, 80000.0, KerbinRadius, true, (int)WatchOrbitClass.Unknown)]
        [InlineData(false, 1.500, 80000.0, double.NaN, KerbinRadius, true, (int)WatchOrbitClass.Unknown)]
        public void Classify_IsStocksRule(bool landed, double ecc, double peA, double alt, double radius, bool air, int want)
        {
            Func<double, double> p = air ? (Func<double, double>)KerbinAir : Airless;
            Assert.Equal((WatchOrbitClass)want, WatchCameraOrbitSwitch.Classify(landed, ecc, peA, alt, radius, p));
        }

        // catches: a periapsis read on stock's limit flicking the camera every frame.
        [Fact]
        public void StepClass_NeedsTheMarginToChange_BothWays()
        {
            // Airless: Surface -> Orbital needs a periapsis 1 km above sea level, back needs 1 km under it.
            Assert.Equal(WatchOrbitClass.Surface, WatchCameraOrbitSwitch.StepClass(WatchOrbitClass.Surface, false, 0.1, 500.0, 20000.0, MunRadius, Airless));
            Assert.Equal(WatchOrbitClass.Orbital, WatchCameraOrbitSwitch.StepClass(WatchOrbitClass.Surface, false, 0.1, 1500.0, 20000.0, MunRadius, Airless));
            Assert.Equal(WatchOrbitClass.Orbital, WatchCameraOrbitSwitch.StepClass(WatchOrbitClass.Orbital, false, 0.1, -500.0, 20000.0, MunRadius, Airless));
            Assert.Equal(WatchOrbitClass.Surface, WatchCameraOrbitSwitch.StepClass(WatchOrbitClass.Orbital, false, 0.1, -1500.0, 20000.0, MunRadius, Airless));

            // Kerbin's air: the limit sits at 25,789 m.
            Assert.Equal(WatchOrbitClass.Surface, WatchCameraOrbitSwitch.StepClass(WatchOrbitClass.Surface, false, 0.03, 26000.0, 80000.0, KerbinRadius, KerbinAir));
            Assert.Equal(WatchOrbitClass.Orbital, WatchCameraOrbitSwitch.StepClass(WatchOrbitClass.Surface, false, 0.03, 27000.0, 80000.0, KerbinRadius, KerbinAir));
            Assert.Equal(WatchOrbitClass.Orbital, WatchCameraOrbitSwitch.StepClass(WatchOrbitClass.Orbital, false, 0.03, 25500.0, 80000.0, KerbinRadius, KerbinAir));
            Assert.Equal(WatchOrbitClass.Surface, WatchCameraOrbitSwitch.StepClass(WatchOrbitClass.Orbital, false, 0.03, 24500.0, 80000.0, KerbinRadius, KerbinAir));

            // An open path on the Mun: half the radius is 100 km.
            Assert.Equal(WatchOrbitClass.Surface, WatchCameraOrbitSwitch.StepClass(WatchOrbitClass.Surface, false, 1.3, 30000.0, 100500.0, MunRadius, Airless));
            Assert.Equal(WatchOrbitClass.Orbital, WatchCameraOrbitSwitch.StepClass(WatchOrbitClass.Surface, false, 1.3, 30000.0, 101500.0, MunRadius, Airless));
            Assert.Equal(WatchOrbitClass.Orbital, WatchCameraOrbitSwitch.StepClass(WatchOrbitClass.Orbital, false, 1.3, 30000.0, 99500.0, MunRadius, Airless));
            Assert.Equal(WatchOrbitClass.Surface, WatchCameraOrbitSwitch.StepClass(WatchOrbitClass.Orbital, false, 1.3, 30000.0, 98500.0, MunRadius, Airless));
        }

        [Fact]
        public void StepClass_FirstReadingTakesTheRule_UnreadKeeps_LandedIsAtOnce()
        {
            Assert.Equal(WatchOrbitClass.Orbital, WatchCameraOrbitSwitch.StepClass(WatchOrbitClass.Unknown, false, 0.1, 500.0, 20000.0, MunRadius, Airless));
            Assert.Equal(WatchOrbitClass.Orbital, WatchCameraOrbitSwitch.StepClass(WatchOrbitClass.Orbital, false, double.NaN, double.NaN, 20000.0, MunRadius, Airless));
            Assert.Equal(WatchOrbitClass.Unknown, WatchCameraOrbitSwitch.StepClass(WatchOrbitClass.Unknown, false, double.NaN, double.NaN, 20000.0, MunRadius, Airless));
            Assert.Equal(WatchOrbitClass.Surface, WatchCameraOrbitSwitch.StepClass(WatchOrbitClass.Orbital, true, 0.1, 500.0, 20000.0, MunRadius, Airless));
        }

        // A circular 80 km Kerbin orbit, a 25 km periapsis deorbit, a straight-up path, a Mun
        // escape: the periapsis and the eccentricity from a state vector.
        [Fact]
        public void OrbitShape_FromAStateVector()
        {
            double r = KerbinRadius + 80000.0;
            double vc = Math.Sqrt(KerbinMu / r);
            Assert.True(WatchCameraOrbitSwitch.TryOrbitShape(r, 0, 0, 0, vc, 0, KerbinMu, KerbinRadius, out double pe, out double e));
            Assert.Equal(80000.0, pe, 0);
            Assert.Equal(0.0, e, 6);

            double ra = KerbinRadius + 80000.0, rp = KerbinRadius + 25000.0, a = (ra + rp) / 2.0;
            double va = Math.Sqrt(KerbinMu * (2.0 / ra - 1.0 / a));
            Assert.True(WatchCameraOrbitSwitch.TryOrbitShape(0, 0, ra, va, 0, 0, KerbinMu, KerbinRadius, out pe, out e));
            Assert.Equal(25000.0, pe, 0);
            Assert.Equal((ra - rp) / (ra + rp), e, 6);

            Assert.True(WatchCameraOrbitSwitch.TryOrbitShape(0, r, 0, 0, 500, 0, KerbinMu, KerbinRadius, out pe, out e));
            Assert.Equal(-KerbinRadius, pe, 0);
            Assert.Equal(1.0, e, 6);

            double rm = MunRadius + 30000.0;
            Assert.True(WatchCameraOrbitSwitch.TryOrbitShape(rm, 0, 0, 0, 1.6 * Math.Sqrt(MunMu / rm), 0, MunMu, MunRadius, out pe, out e));
            Assert.Equal(30000.0, pe, 0);
            Assert.Equal(1.56, e, 6);

            Assert.False(WatchCameraOrbitSwitch.TryOrbitShape(0, 0, 0, 1, 0, 0, KerbinMu, KerbinRadius, out _, out _));
            Assert.False(WatchCameraOrbitSwitch.TryOrbitShape(r, 0, 0, double.NaN, 0, 0, KerbinMu, KerbinRadius, out _, out _));
        }

        [Theory]
        // A first reading brings the mode in line with the class.
        [InlineData((int)WatchOrbitClass.Unknown, (int)WatchOrbitClass.Orbital, (int)WatchCameraMode.HorizonLocked, true, (int)WatchCameraMode.Free)]
        [InlineData((int)WatchOrbitClass.Unknown, (int)WatchOrbitClass.Surface, (int)WatchCameraMode.Free, true, (int)WatchCameraMode.HorizonLocked)]
        [InlineData((int)WatchOrbitClass.Unknown, (int)WatchOrbitClass.Orbital, (int)WatchCameraMode.Free, false, (int)WatchCameraMode.Free)]
        // A change switches; the mode already right, an unchanged class or an Unknown reading do not.
        [InlineData((int)WatchOrbitClass.Surface, (int)WatchOrbitClass.Orbital, (int)WatchCameraMode.HorizonLocked, true, (int)WatchCameraMode.Free)]
        [InlineData((int)WatchOrbitClass.Orbital, (int)WatchOrbitClass.Surface, (int)WatchCameraMode.Free, true, (int)WatchCameraMode.HorizonLocked)]
        [InlineData((int)WatchOrbitClass.Orbital, (int)WatchOrbitClass.Surface, (int)WatchCameraMode.HorizonLocked, false, (int)WatchCameraMode.HorizonLocked)]
        [InlineData((int)WatchOrbitClass.Surface, (int)WatchOrbitClass.Orbital, (int)WatchCameraMode.Free, false, (int)WatchCameraMode.Free)]
        [InlineData((int)WatchOrbitClass.Orbital, (int)WatchOrbitClass.Orbital, (int)WatchCameraMode.HorizonLocked, false, (int)WatchCameraMode.HorizonLocked)]
        [InlineData((int)WatchOrbitClass.Orbital, (int)WatchOrbitClass.Unknown, (int)WatchCameraMode.HorizonLocked, false, (int)WatchCameraMode.HorizonLocked)]
        public void ModeForClassChange(int from, int to, int current, bool switches, int expected)
        {
            Assert.Equal(switches, WatchCameraOrbitSwitch.TryModeForClassChange((WatchOrbitClass)from,
                (WatchOrbitClass)to, (WatchCameraMode)current, out WatchCameraMode next));
            Assert.Equal((WatchCameraMode)expected, next);
        }

        [Fact]
        public void EntryMode_HorizonOnASurfacePath_ElseFree()
        {
            Assert.Equal(WatchCameraMode.HorizonLocked, WatchCameraOrbitSwitch.EntryMode(WatchOrbitClass.Surface));
            Assert.Equal(WatchCameraMode.Free, WatchCameraOrbitSwitch.EntryMode(WatchOrbitClass.Orbital));
            Assert.Equal(WatchCameraMode.Free, WatchCameraOrbitSwitch.EntryMode(WatchOrbitClass.Unknown));
        }

        [Fact]
        public void SwitchAndClassLines_AreInvariant()
        {
            CultureInfo before = Thread.CurrentThread.CurrentCulture;
            try
            {
                Thread.CurrentThread.CurrentCulture = new CultureInfo("de-DE");
                string line = WatchCameraOrbitSwitch.FormatSwitchLine(WatchCameraMode.HorizonLocked, WatchCameraMode.Free,
                    WatchOrbitClass.Surface, WatchOrbitClass.Orbital, 0.04512, 30012.4, 0.0047312, 70012.4, "Kerbin", true);
                Assert.Equal("Watch camera switched by orbit: from=HorizonLocked to=Free class=Surface>Orbital ecc=0.045 peAltM=30012 pePressAtm=0.00473 altM=70012 body=Kerbin farWatch=True", line);
                string cls = WatchCameraOrbitSwitch.FormatClassLine(WatchOrbitClass.Unknown, WatchOrbitClass.Surface,
                    WatchCameraMode.Free, double.NaN, double.NaN, double.NaN, 24000.0, "Mun");
                Assert.Equal("Watch camera orbit class: Unknown>Surface mode=Free ecc=n/a peAltM=n/a pePressAtm=n/a altM=24000 body=Mun", cls);
            }
            finally
            {
                Thread.CurrentThread.CurrentCulture = before;
            }
        }
    }
}
