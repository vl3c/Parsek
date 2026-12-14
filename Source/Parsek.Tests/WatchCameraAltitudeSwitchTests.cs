using System;
using Xunit;

namespace Parsek.Tests
{
    /// <summary>
    /// The watch camera's automatic mode switch at the altitude boundary (owner rulings
    /// 2026-12-14, design-far-watch.md 7.7): Free above the atmosphere or the airless approach
    /// height, HorizonLocked below it on a suborbital path, switched only when the zone changes.
    /// </summary>
    public class WatchCameraAltitudeSwitchTests
    {
        private const double KerbinMu = 3.5316e12;
        private const double KerbinRadius = 600000.0;
        private const double MunMu = 6.5138398e10;
        private const double MunRadius = 200000.0;

        [Fact]
        public void Boundary_IsTheAtmosphereTop_OrTheAirlessApproachHeight()
        {
            Assert.Equal(70000.0, WatchCameraAltitudeSwitch.BoundaryMeters(true, 70000.0, 25000.0));
            Assert.Equal(25000.0, WatchCameraAltitudeSwitch.BoundaryMeters(false, 0.0, 25000.0));
            // The optimizer's hysteresis: max(1 km, 2%).
            Assert.Equal(1400.0, WatchCameraAltitudeSwitch.HysteresisMeters(70000.0), 6);
            Assert.Equal(1000.0, WatchCameraAltitudeSwitch.HysteresisMeters(25000.0), 6);
        }

        // catches: the camera flipping back and forth when the ghost hovers at the boundary.
        [Fact]
        public void Zone_CrossesUpAtTheBoundary_AndDownOnlyBelowTheHysteresis()
        {
            var z = WatchCameraAltitudeSwitch.StepZone(WatchAltitudeZone.Unknown, 1000.0, 70000.0, true);
            Assert.Equal(WatchAltitudeZone.Descent, z);
            z = WatchCameraAltitudeSwitch.StepZone(z, 69999.0, 70000.0, true);
            Assert.Equal(WatchAltitudeZone.Descent, z);
            z = WatchCameraAltitudeSwitch.StepZone(z, 70000.0, 70000.0, true);
            Assert.Equal(WatchAltitudeZone.Above, z);
            z = WatchCameraAltitudeSwitch.StepZone(z, 69000.0, 70000.0, true);
            Assert.Equal(WatchAltitudeZone.Above, z);
            z = WatchCameraAltitudeSwitch.StepZone(z, 68599.0, 70000.0, true);
            Assert.Equal(WatchAltitudeZone.Descent, z);
            Assert.Equal(WatchAltitudeZone.LowOrbit, WatchCameraAltitudeSwitch.StepZone(z, 15000.0, 25000.0, false));
            Assert.Equal(WatchAltitudeZone.LowOrbit, WatchCameraAltitudeSwitch.StepZone(WatchAltitudeZone.LowOrbit, double.NaN, 25000.0, true));
        }

        // The rulings, zone change by zone change: a first reading brings the mode in line (a new
        // ghost, a jump, a body change; V's Steam rewatch 2026-12-14 left the Mun in Horizon); into Above
        // Horizon becomes Free; into Descent Free becomes Horizon; a low orbit switches nothing.
        [Theory]
        [InlineData((int)WatchAltitudeZone.Unknown, (int)WatchAltitudeZone.Above, (int)WatchCameraMode.HorizonLocked, true, (int)WatchCameraMode.Free)]
        [InlineData((int)WatchAltitudeZone.Unknown, (int)WatchAltitudeZone.LowOrbit, (int)WatchCameraMode.HorizonLocked, false, (int)WatchCameraMode.HorizonLocked)]
        [InlineData((int)WatchAltitudeZone.Unknown, (int)WatchAltitudeZone.Above, (int)WatchCameraMode.Free, false, (int)WatchCameraMode.Free)]
        [InlineData((int)WatchAltitudeZone.Unknown, (int)WatchAltitudeZone.Descent, (int)WatchCameraMode.Free, true, (int)WatchCameraMode.HorizonLocked)]
        [InlineData((int)WatchAltitudeZone.Descent, (int)WatchAltitudeZone.Above, (int)WatchCameraMode.HorizonLocked, true, (int)WatchCameraMode.Free)]
        [InlineData((int)WatchAltitudeZone.LowOrbit, (int)WatchAltitudeZone.Above, (int)WatchCameraMode.HorizonLocked, true, (int)WatchCameraMode.Free)]
        [InlineData((int)WatchAltitudeZone.Descent, (int)WatchAltitudeZone.Above, (int)WatchCameraMode.Free, false, (int)WatchCameraMode.Free)]
        [InlineData((int)WatchAltitudeZone.Above, (int)WatchAltitudeZone.Descent, (int)WatchCameraMode.Free, true, (int)WatchCameraMode.HorizonLocked)]
        [InlineData((int)WatchAltitudeZone.LowOrbit, (int)WatchAltitudeZone.Descent, (int)WatchCameraMode.Free, true, (int)WatchCameraMode.HorizonLocked)]
        [InlineData((int)WatchAltitudeZone.Above, (int)WatchAltitudeZone.Descent, (int)WatchCameraMode.HorizonLocked, false, (int)WatchCameraMode.HorizonLocked)]
        [InlineData((int)WatchAltitudeZone.Above, (int)WatchAltitudeZone.LowOrbit, (int)WatchCameraMode.Free, false, (int)WatchCameraMode.Free)]
        [InlineData((int)WatchAltitudeZone.Descent, (int)WatchAltitudeZone.LowOrbit, (int)WatchCameraMode.HorizonLocked, false, (int)WatchCameraMode.HorizonLocked)]
        [InlineData((int)WatchAltitudeZone.Above, (int)WatchAltitudeZone.Above, (int)WatchCameraMode.HorizonLocked, false, (int)WatchCameraMode.HorizonLocked)]
        public void ZoneChange_SwitchesOnlyWhereTheRulingsSay(int from, int to, int current, bool switches, int want)
        {
            Assert.Equal(switches, WatchCameraAltitudeSwitch.TryModeForZoneChange((WatchAltitudeZone)from,
                (WatchAltitudeZone)to, (WatchCameraMode)current, out WatchCameraMode next));
            Assert.Equal((WatchCameraMode)want, next);
        }

        [Fact]
        public void EntryMode_IsHorizonOnlyOnASuborbitalPathBelowTheBoundary()
        {
            Assert.Equal(WatchCameraMode.HorizonLocked, WatchCameraAltitudeSwitch.EntryMode(WatchAltitudeZone.Descent));
            Assert.Equal(WatchCameraMode.Free, WatchCameraAltitudeSwitch.EntryMode(WatchAltitudeZone.LowOrbit));
            Assert.Equal(WatchCameraMode.Free, WatchCameraAltitudeSwitch.EntryMode(WatchAltitudeZone.Above));
            Assert.Equal(WatchCameraMode.Free, WatchCameraAltitudeSwitch.EntryMode(WatchAltitudeZone.Unknown));
        }

        // A circular 80 km Kerbin orbit, a 25 km periapsis deorbit, a straight-up path, a Mun
        // escape: the periapsis from a state vector.
        [Fact]
        public void Periapsis_FromAStateVector()
        {
            double r = KerbinRadius + 80000.0;
            double vc = Math.Sqrt(KerbinMu / r);
            Assert.True(WatchCameraAltitudeSwitch.TryPeriapsisAltitude(r, 0, 0, 0, vc, 0, KerbinMu, KerbinRadius, out double pe));
            Assert.Equal(80000.0, pe, 0);

            // Apoapsis 80 km, periapsis 25 km: at apoapsis the speed is sqrt(mu (2/ra - 1/a)).
            double ra = KerbinRadius + 80000.0, rp = KerbinRadius + 25000.0, a = (ra + rp) / 2.0;
            double va = Math.Sqrt(KerbinMu * (2.0 / ra - 1.0 / a));
            Assert.True(WatchCameraAltitudeSwitch.TryPeriapsisAltitude(0, 0, ra, va, 0, 0, KerbinMu, KerbinRadius, out pe));
            Assert.Equal(25000.0, pe, 0);

            Assert.True(WatchCameraAltitudeSwitch.TryPeriapsisAltitude(0, r, 0, 0, 500, 0, KerbinMu, KerbinRadius, out pe));
            Assert.Equal(-KerbinRadius, pe, 0);

            double rm = MunRadius + 30000.0;
            Assert.True(WatchCameraAltitudeSwitch.TryPeriapsisAltitude(rm, 0, 0, 0, 1.6 * Math.Sqrt(MunMu / rm), 0, MunMu, MunRadius, out pe));
            Assert.Equal(30000.0, pe, 0);

            Assert.False(WatchCameraAltitudeSwitch.TryPeriapsisAltitude(0, 0, 0, 1, 0, 0, KerbinMu, KerbinRadius, out _));
            Assert.False(WatchCameraAltitudeSwitch.TryPeriapsisAltitude(r, 0, 0, double.NaN, 0, 0, KerbinMu, KerbinRadius, out _));
        }

        // catches: a low Mun orbit read as a descent (it is under the approach height) and
        // flicking the camera when the periapsis is read near the highest terrain.
        [Fact]
        public void Suborbital_IsAPeriapsisUnderTheCeiling_WithAMarginToLeave()
        {
            double ceiling = WatchCameraAltitudeSwitch.SuborbitalCeilingMeters(false, 0.0, 7061.0);
            Assert.Equal(7061.0, ceiling);
            Assert.Equal(70000.0, WatchCameraAltitudeSwitch.SuborbitalCeilingMeters(true, 70000.0, 6767.0));
            Assert.False(WatchCameraAltitudeSwitch.StepSuborbital(null, true, 12000.0, ceiling));
            Assert.True(WatchCameraAltitudeSwitch.StepSuborbital(false, true, 5000.0, ceiling));
            Assert.True(WatchCameraAltitudeSwitch.StepSuborbital(true, true, 7500.0, ceiling));
            Assert.False(WatchCameraAltitudeSwitch.StepSuborbital(true, true, 8200.0, ceiling));
            Assert.True(WatchCameraAltitudeSwitch.StepSuborbital(true, false, double.NaN, ceiling));
            Assert.False(WatchCameraAltitudeSwitch.StepSuborbital(null, false, double.NaN, ceiling));
        }

        [Fact]
        public void SwitchLine_CarriesTheZoneAndTheBoundary()
        {
            string line = WatchCameraAltitudeSwitch.FormatSwitchLine(WatchCameraMode.HorizonLocked, WatchCameraMode.Free,
                WatchAltitudeZone.Descent, WatchAltitudeZone.Above, 70012.4, 70000.0, double.NaN, "Kerbin", true);
            Assert.Equal("Watch camera switched at the altitude boundary: from=HorizonLocked to=Free zone=Descent>Above altM=70012 boundaryM=70000 peAltM=n/a body=Kerbin farWatch=True", line);
            string zone = WatchCameraAltitudeSwitch.FormatZoneLine(WatchAltitudeZone.Above, WatchAltitudeZone.LowOrbit,
                WatchCameraMode.Free, 24000.0, 25000.0, 15000.4, "Mun");
            Assert.Equal("Watch camera altitude zone: Above>LowOrbit mode=Free altM=24000 boundaryM=25000 peAltM=15000 body=Mun", zone);
        }
    }
}
