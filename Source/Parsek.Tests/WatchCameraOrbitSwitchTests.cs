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

        // catches: a watch entered before the ghost's velocity is read (a rewatch on the pad)
        // starting in Free and easing to Horizon in front of the player.
        [Theory]
        [InlineData(97.0, true, (int)WatchOrbitClass.Surface)]
        [InlineData(20000.0, true, (int)WatchOrbitClass.Surface)]
        [InlineData(30000.0, true, (int)WatchOrbitClass.Unknown)]
        [InlineData(80000.0, true, (int)WatchOrbitClass.Unknown)]
        [InlineData(-5.0, false, (int)WatchOrbitClass.Surface)]
        [InlineData(3000.0, false, (int)WatchOrbitClass.Unknown)]
        [InlineData(double.NaN, true, (int)WatchOrbitClass.Unknown)]
        public void ClassifyByHeight_OnlyWhatTheHeightProves(double alt, bool air, int want)
        {
            Func<double, double> p = air ? (Func<double, double>)KerbinAir : Airless;
            Assert.Equal((WatchOrbitClass)want, WatchCameraOrbitSwitch.ClassifyByHeight(alt, p));
        }

        // catches: a periapsis read on stock's limit flicking the camera every frame.
        // catches: V's Steam rewatch of 2026-12-15, where a capture under warp went Free, Horizon,
        // Free, Horizon in 4 s around the Mun: the flyby's Horizon lasted 2.05 s (1.65 s at
        // Minmus). Under warp the short class is dropped; at low warp 0.5 s still confirms.
        [Theory]
        [InlineData(1f, 0.5f)]
        [InlineData(4f, 0.5f)]
        [InlineData(10f, 0.5f)]
        [InlineData(50f, 2.5f)]
        [InlineData(1000f, 2.5f)]
        [InlineData(float.NaN, 0.5f)]
        public void HoldSecondsAt_IsLongerThanTheEaseUnderWarp(float warp, float expected)
        {
            Assert.Equal(expected, WatchCameraOrbitSwitch.HoldSecondsAt(warp));
            Assert.True(WatchCameraOrbitSwitch.WarpHoldSeconds > WatchCameraModeEase.MaxSeconds);
        }

        [Fact]
        public void StepHold_UnderWarp_DropsAClassShorterThanTheEase_AndKeepsTheOneThatStays()
        {
            var hold = default(WatchOrbitClassHold);
            float need = WatchCameraOrbitSwitch.HoldSecondsAt(100f), held;
            Assert.Equal(WatchOrbitHoldOutcome.Holding, WatchCameraOrbitSwitch.StepHold(ref hold,
                WatchOrbitClass.Orbital, WatchOrbitClass.Surface, false, true, 20.386f, need, out held));
            Assert.Equal(WatchOrbitHoldOutcome.Holding, WatchCameraOrbitSwitch.StepHold(ref hold,
                WatchOrbitClass.Orbital, WatchOrbitClass.Surface, false, true, 22.30f, need, out held));
            Assert.Equal(WatchOrbitHoldOutcome.Cancelled, WatchCameraOrbitSwitch.StepHold(ref hold,
                WatchOrbitClass.Orbital, WatchOrbitClass.Orbital, false, true, 22.44f, need, out held));
            // The descent: the warp drops to 1x while the change waits, so the short hold decides.
            Assert.Equal(WatchOrbitHoldOutcome.Holding, WatchCameraOrbitSwitch.StepHold(ref hold,
                WatchOrbitClass.Orbital, WatchOrbitClass.Surface, false, true, 24.48f, need, out held));
            Assert.Equal(WatchOrbitHoldOutcome.Confirmed, WatchCameraOrbitSwitch.StepHold(ref hold,
                WatchOrbitClass.Orbital, WatchOrbitClass.Surface, false, true, 25.10f,
                WatchCameraOrbitSwitch.HoldSecondsAt(1f), out held));
        }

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

        // The hold against a seam's bad reading (MRW-14 2026-12-14: Orbital>Surface and back
        // 0.1 s apart at a recorded gap in Mun orbit): truth table.
        [Fact]
        public void StepHold_AChangeHeldLongEnoughSwitches()
        {
            var hold = default(WatchOrbitClassHold);
            Assert.Equal(WatchOrbitHoldOutcome.Holding, WatchCameraOrbitSwitch.StepHold(ref hold,
                WatchOrbitClass.Orbital, WatchOrbitClass.Surface, false, true, 10f, WatchCameraOrbitSwitch.HoldSeconds, out float held));
            Assert.Equal(0f, held);
            Assert.Equal(WatchOrbitClass.Surface, hold.Pending);
            Assert.Equal(WatchOrbitHoldOutcome.Holding, WatchCameraOrbitSwitch.StepHold(ref hold,
                WatchOrbitClass.Orbital, WatchOrbitClass.Surface, false, true, 10.3f, WatchCameraOrbitSwitch.HoldSeconds, out held));
            // An unreadable reading keeps the hold where it is.
            Assert.Equal(WatchOrbitHoldOutcome.Holding, WatchCameraOrbitSwitch.StepHold(ref hold,
                WatchOrbitClass.Orbital, WatchOrbitClass.Orbital, false, false, 10.4f, WatchCameraOrbitSwitch.HoldSeconds, out held));
            Assert.Equal(WatchOrbitClass.Surface, hold.Pending);
            Assert.Equal(WatchOrbitHoldOutcome.Confirmed, WatchCameraOrbitSwitch.StepHold(ref hold,
                WatchOrbitClass.Orbital, WatchOrbitClass.Surface, false, true, 10.5f, WatchCameraOrbitSwitch.HoldSeconds, out held));
            Assert.Equal(0.5, held, 4);
            Assert.Equal(WatchOrbitClass.Unknown, hold.Pending);
        }

        [Fact]
        public void StepHold_AFlipBackWithinTheHoldCancels()
        {
            var hold = default(WatchOrbitClassHold);
            Assert.Equal(WatchOrbitHoldOutcome.Holding, WatchCameraOrbitSwitch.StepHold(ref hold,
                WatchOrbitClass.Orbital, WatchOrbitClass.Surface, false, true, 3f, WatchCameraOrbitSwitch.HoldSeconds, out _));
            Assert.Equal(WatchOrbitHoldOutcome.Cancelled, WatchCameraOrbitSwitch.StepHold(ref hold,
                WatchOrbitClass.Orbital, WatchOrbitClass.Orbital, false, true, 3.1f, WatchCameraOrbitSwitch.HoldSeconds, out float held));
            Assert.Equal(0.1, held, 4);
            Assert.Equal(WatchOrbitClass.Unknown, hold.Pending);
            // The next change starts a fresh hold: the cancelled one's time does not count.
            Assert.Equal(WatchOrbitHoldOutcome.Holding, WatchCameraOrbitSwitch.StepHold(ref hold,
                WatchOrbitClass.Orbital, WatchOrbitClass.Surface, false, true, 3.4f, WatchCameraOrbitSwitch.HoldSeconds, out _));
            Assert.Equal(WatchOrbitHoldOutcome.Holding, WatchCameraOrbitSwitch.StepHold(ref hold,
                WatchOrbitClass.Orbital, WatchOrbitClass.Surface, false, true, 3.6f, WatchCameraOrbitSwitch.HoldSeconds, out _));
            // No change waiting and the confirmed class read: nothing happens.
            hold = default(WatchOrbitClassHold);
            Assert.Equal(WatchOrbitHoldOutcome.Unchanged, WatchCameraOrbitSwitch.StepHold(ref hold,
                WatchOrbitClass.Orbital, WatchOrbitClass.Orbital, false, true, 4f, WatchCameraOrbitSwitch.HoldSeconds, out _));
            Assert.Equal(WatchOrbitHoldOutcome.Unchanged, WatchCameraOrbitSwitch.StepHold(ref hold,
                WatchOrbitClass.Orbital, WatchOrbitClass.Orbital, false, false, 4f, WatchCameraOrbitSwitch.HoldSeconds, out _));
        }

        [Fact]
        public void StepHold_FirstReadingAndLandedSwitchAtOnce()
        {
            var hold = default(WatchOrbitClassHold);
            Assert.Equal(WatchOrbitHoldOutcome.Immediate, WatchCameraOrbitSwitch.StepHold(ref hold,
                WatchOrbitClass.Unknown, WatchOrbitClass.Orbital, false, true, 1f, WatchCameraOrbitSwitch.HoldSeconds, out float held));
            Assert.Equal(0f, held);
            Assert.Equal(WatchOrbitHoldOutcome.Immediate, WatchCameraOrbitSwitch.StepHold(ref hold,
                WatchOrbitClass.Orbital, WatchOrbitClass.Surface, true, true, 1f, WatchCameraOrbitSwitch.HoldSeconds, out _));
            // A landed reading also ends a waiting change at once.
            Assert.Equal(WatchOrbitHoldOutcome.Holding, WatchCameraOrbitSwitch.StepHold(ref hold,
                WatchOrbitClass.Orbital, WatchOrbitClass.Surface, false, true, 2f, WatchCameraOrbitSwitch.HoldSeconds, out _));
            Assert.Equal(WatchOrbitHoldOutcome.Immediate, WatchCameraOrbitSwitch.StepHold(ref hold,
                WatchOrbitClass.Orbital, WatchOrbitClass.Surface, true, true, 2.1f, WatchCameraOrbitSwitch.HoldSeconds, out _));
            Assert.Equal(WatchOrbitClass.Unknown, hold.Pending);
        }

        // catches: the camera flicking Free > Horizon > Free across a seam's bad frames, and a
        // path near eccentricity 1 flipping between stock's two tests (no hysteresis on e).
        [Fact]
        public void StepHold_SeamFlickerAndEccentricityNearOne_NeverSwitch_ARealChangeDoes()
        {
            WatchOrbitClass confirmed = WatchOrbitClass.Orbital;
            var hold = default(WatchOrbitClassHold);
            int changes = 0;
            // 60 frames a second for 3 s. Frames 30-35: a seam reads the Mun orbit as falling
            // (MRW-14's ecc=0.136 peAltM=-21266). Frames 60-90: a near-parabolic path at 80 km
            // over the Mun flips e across 1 every few frames (closed: periapsis 30 km, Orbital;
            // open: 80 km under half the radius, Surface). From frame 120 on a real descent.
            for (int frame = 0; frame < 180; frame++)
            {
                float now = frame / 60f;
                bool seam = frame >= 30 && frame <= 35;
                bool nearOne = frame >= 60 && frame <= 90;
                double ecc = seam ? 0.136 : nearOne ? (frame % 4 < 2 ? 0.999 : 1.001) : frame >= 120 ? 0.9 : 0.05;
                double pe = seam ? -21266.0 : nearOne ? 30000.0 : frame >= 120 ? -40000.0 : 30000.0;
                double alt = nearOne ? 80000.0 : 33000.0;
                WatchOrbitClass stepped = WatchCameraOrbitSwitch.StepClass(confirmed, false, ecc, pe, alt, MunRadius, Airless);
                WatchOrbitHoldOutcome o = WatchCameraOrbitSwitch.StepHold(ref hold, confirmed, stepped, false, true, now, WatchCameraOrbitSwitch.HoldSeconds, out _);
                if (o == WatchOrbitHoldOutcome.Confirmed || o == WatchOrbitHoldOutcome.Immediate)
                {
                    Assert.True(frame >= 150, "switched at frame " + frame);
                    confirmed = stepped;
                    changes++;
                }
            }
            Assert.Equal(1, changes);
            Assert.Equal(WatchOrbitClass.Surface, confirmed);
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
                    WatchCameraMode.Free, double.NaN, double.NaN, double.NaN, 24000.0, "Mun", 0.0);
                Assert.Equal("Watch camera orbit class: Unknown>Surface mode=Free ecc=n/a peAltM=n/a pePressAtm=n/a altM=24000 body=Mun heldS=0.00", cls);
                string held = WatchCameraOrbitSwitch.FormatClassLine(WatchOrbitClass.Orbital, WatchOrbitClass.Surface,
                    WatchCameraMode.Free, 0.136, -21266.0, double.NaN, 33705.0, "Mun", 0.5123);
                Assert.Equal("Watch camera orbit class: Orbital>Surface mode=Free ecc=0.136 peAltM=-21266 pePressAtm=n/a altM=33705 body=Mun heldS=0.51", held);
                string cancelled = WatchCameraOrbitSwitch.FormatHoldCancelledLine(WatchOrbitClass.Orbital, WatchOrbitClass.Surface,
                    WatchCameraMode.Free, 0.0961, 0.5, 0.927, 31132.0, 31146.0, "Mun");
                Assert.Equal("Watch camera orbit class change cancelled: Orbital>Surface dropped after heldS=0.10 (hold 0.50s), reading Orbital again mode=Free ecc=0.927 peAltM=31132 altM=31146 body=Mun", cancelled);
            }
            finally
            {
                Thread.CurrentThread.CurrentCulture = before;
            }
        }
    }
}
