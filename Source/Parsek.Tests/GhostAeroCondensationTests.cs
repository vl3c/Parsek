using System;
using System.Collections.Generic;
using UnityEngine;
using Xunit;

namespace Parsek.Tests
{
    /// <summary>
    /// Stock's white condensation on a ghost (part parity P9, design-part-ghost-parity.md G.7
    /// "Condensation as built"): the regime stock's <c>AerodynamicsFX</c> draws for a speed, air
    /// density and Mach (none, condensation, mixed, flames), its strength, and the per-ghost
    /// regime line. Reference values are stock's decompiled arithmetic with Physics.cfg's
    /// constants, and the Kerbal X ascent of the WL-1 watch lane (run 2026-11-28_1354), whose
    /// logged inputs reproduce its logged scalar.
    /// </summary>
    [Collection("Sequential")]
    public class GhostAeroCondensationTests : IDisposable
    {
        private const float Tolerance = 1e-4f;
        private readonly List<string> logLines = new List<string>();
        private double clock = 1000.0;

        public GhostAeroCondensationTests()
        {
            ParsekLog.ResetTestOverrides();
            ParsekLog.TestSinkForTesting = line => logLines.Add(line);
            ParsekLog.VerboseOverrideForTesting = true;
            ParsekLog.ClockOverrideForTesting = () => clock;
        }

        public void Dispose()
        {
            ParsekLog.ResetTestOverrides();
        }

        private static float Intensity(float speed, float density, float mach, out float state)
            => GhostVisualBuilder.ComputeReentryIntensity(speed, density, mach,
                AeroFxConstants.StockDefaults, out state);

        private static GhostAeroRegime Regime(float speed, float density, float mach, out float fx)
        {
            fx = Intensity(speed, density, mach, out float state);
            return GhostAeroFx.ClassifyRegime(fx, state);
        }

        // --- The regime and strength against stock's numbers ---

        [Theory]
        // Kerbin sea level (rho 1.225): stock's scalar crosses 0 at about 198.5 m/s.
        [InlineData(190f, 1.225f, 0.56f, 0f, (int)GhostAeroRegime.None)]
        [InlineData(250f, 1.225f, 0.73f, 0.248179f, (int)GhostAeroRegime.Condensation)]
        [InlineData(300f, 1.225f, 0.88f, 0.648371f, (int)GhostAeroRegime.Condensation)]
        [InlineData(350f, 1.225f, 1.03f, 1f, (int)GhostAeroRegime.Condensation)]
        // rho 0.3, above aeroFXMachFXFadeStart (0.25): no density fade, starts at about 395 m/s.
        [InlineData(420f, 0.3f, 1.3f, 0.048332f, (int)GhostAeroRegime.Condensation)]
        [InlineData(500f, 0.3f, 1.6f, 0.257146f, (int)GhostAeroRegime.Condensation)]
        // Between the two Mach FX fades (0.0875 .. 0.25) the white look is scaled down.
        [InlineData(700f, 0.15f, 2f, 0.165195f, (int)GhostAeroRegime.Condensation)]
        // Eve sea level (rho 6.24): condensation from about 80 m/s.
        [InlineData(100f, 6.24f, 0.3f, 0.240889f, (int)GhostAeroRegime.Condensation)]
        public void DenseAir_BelowMach25_IsStocksCondensation(float speed, float density, float mach,
            float expectedFx, int expected)
        {
            GhostAeroRegime regime = Regime(speed, density, mach, out float fx);
            Assert.Equal((GhostAeroRegime)expected, regime);
            Assert.InRange(fx, expectedFx - Tolerance, expectedFx + Tolerance);
        }

        [Fact]
        public void ThinAir_BelowMach25_ShowsNoCondensation()
        {
            // rho 0.05 is under aeroFXMachFXFadeEnd (0.0875): the heat flux is above stock's
            // threshold at 700 m/s, but the condensation share is faded to 0.
            GhostAeroRegime regime = Regime(700f, 0.05f, 2f, out float fx);
            Assert.Equal(GhostAeroRegime.None, regime);
            Assert.Equal(0f, fx);
        }

        [Fact]
        public void ThinAir_AboveMach25_IsMixedThenFlames()
        {
            Assert.Equal(GhostAeroRegime.Mixed, Regime(900f, 0.05f, 3f, out float mixedFx));
            Assert.InRange(mixedFx, 0.167112f - Tolerance, 0.167112f + Tolerance);
            Assert.Equal(GhostAeroRegime.Flames, Regime(1800f, 0.01f, 6f, out float flamesFx));
            Assert.Equal(1f, flamesFx);
        }

        [Theory]
        // WL-1's Kerbal X ascent: the log's rho, stock-read speed and Mach, and its rawFx.
        [InlineData(0.69313f, 309.5f, 0.929f, 0.131293f, 0f, (int)GhostAeroRegime.Condensation)]
        [InlineData(0.49919f, 414.5f, 1.310f, 0.322987f, 0f, (int)GhostAeroRegime.Condensation)]
        [InlineData(0.25947f, 602.9f, 2.019f, 0.519338f, 0f, (int)GhostAeroRegime.Condensation)]
        [InlineData(0.15742f, 748.8f, 2.527f, 0.282728f, 0.0216f, (int)GhostAeroRegime.Mixed)]
        [InlineData(0.09784f, 918.9f, 3.114f, 0.466058f, 0.4912f, (int)GhostAeroRegime.Mixed)]
        [InlineData(0.04623f, 1183.9f, 3.976f, 1f, 1f, (int)GhostAeroRegime.Flames)]
        public void KerbalXAscent_CondensationThenBlendThenFlames(float density, float speed, float mach,
            float expectedFx, float expectedState, int expected)
        {
            float fx = Intensity(speed, density, mach, out float state);
            Assert.InRange(fx, expectedFx - Tolerance, expectedFx + Tolerance);
            Assert.InRange(state, expectedState - Tolerance, expectedState + Tolerance);
            Assert.Equal((GhostAeroRegime)expected, GhostAeroFx.ClassifyRegime(fx, state));
        }

        [Fact]
        public void DensityFade_ClampsItsLerpAsStockDoes()
        {
            // Just under aeroFXDensityFadeStart (0.0015) stock's UtilMath.Lerp clamps
            // t = rho * ceil(1 / 0.0015) = 1.00017 to 1, so the density stands as it is.
            float fx = Intensity(1600f, 0.0014995f, 5f, out float state);
            Assert.Equal(1f, state);
            Assert.InRange(fx, 0.522094f - 1e-5f, 0.522094f + 1e-5f);
        }

        // --- ClassifyRegime and the shares ---

        [Theory]
        [InlineData(0f, 0f, (int)GhostAeroRegime.None)]
        [InlineData(-0.2f, 1f, (int)GhostAeroRegime.None)]
        [InlineData(float.NaN, 0f, (int)GhostAeroRegime.None)]
        [InlineData(0.01f, 0f, (int)GhostAeroRegime.Condensation)]
        [InlineData(0.5f, float.NaN, (int)GhostAeroRegime.Condensation)]
        [InlineData(0.5f, 0.0001f, (int)GhostAeroRegime.Mixed)]
        [InlineData(0.5f, 0.9999f, (int)GhostAeroRegime.Mixed)]
        [InlineData(0.5f, 1f, (int)GhostAeroRegime.Flames)]
        public void ClassifyRegime_ReadsTheScalarThenTheBlend(float fx, float state, int expected)
        {
            Assert.Equal((GhostAeroRegime)expected, GhostAeroFx.ClassifyRegime(fx, state));
        }

        [Theory]
        [InlineData(1f, 0f, 1f)]
        [InlineData(1f, 1f, 0f)]
        [InlineData(0.5f, 0.4f, 0.3f)]
        [InlineData(-0.3f, 0f, 0f)]
        [InlineData(2f, -1f, 1f)]
        public void CondensationShare_IsScalarTimesOneMinusBlend(float fx, float state, float expected)
        {
            Assert.InRange(GhostAeroFx.CondensationShare(fx, state), expected - 1e-6f, expected + 1e-6f);
            // The two shares split the scalar between the two looks.
            float sum = GhostAeroFx.CondensationShare(fx, state) + GhostAeroFx.ThermalShare(fx, state);
            Assert.InRange(sum, Mathf.Clamp01(fx) - 1e-6f, Mathf.Clamp01(fx) + 1e-6f);
        }

        [Fact]
        public void Blend_AtStateZero_IsThePrefabsCondensationSetAlone()
        {
            var cond = new AeroFxLook
            {
                ColorMin = new Color(0.2f, 0.2f, 0.2f, 0.5f), ColorMax = Color.white,
                Length = new AeroFxRange(1f, 3f), Intensity = new AeroFxRange(0.1f, 0.3f),
                LightPower = new AeroFxRange(0f, 2f),
            };
            var heat = new AeroFxLook
            {
                ColorMin = Color.red, ColorMax = Color.red,
                Length = new AeroFxRange(50f, 60f), Intensity = new AeroFxRange(5f, 6f),
                LightPower = new AeroFxRange(9f, 9f),
            };
            float fx = Intensity(300f, 1.225f, 0.88f, out float state);
            AeroFxDrawValues v = GhostAeroFx.Blend(cond, heat, fx, state);
            Assert.InRange(v.Length, Mathf.Lerp(1f, 3f, fx) - 1e-4f, Mathf.Lerp(1f, 3f, fx) + 1e-4f);
            Assert.InRange(v.Intensity, Mathf.Lerp(0.1f, 0.3f, fx) - 1e-4f, Mathf.Lerp(0.1f, 0.3f, fx) + 1e-4f);
            Assert.InRange(v.LightPower, Mathf.Lerp(0f, 2f, fx) - 1e-4f, Mathf.Lerp(0f, 2f, fx) + 1e-4f);
            Assert.InRange(v.Color.g, Mathf.Lerp(0.2f, 1f, fx) - 1e-4f, Mathf.Lerp(0.2f, 1f, fx) + 1e-4f);
            Assert.Equal(1f, v.Color.a);
        }

        [Fact]
        public void Condensation_IsASheathDrawUnderStocksGates()
        {
            float fx = Intensity(300f, 1.225f, 0.88f, out _);
            Assert.Equal(GhostAeroSheathDecision.Draw,
                GhostAeroFx.DecideSheath(fx, false, false, 3, true, true, 4, false));
            // AERO_FX_QUALITY 0 (every harness install) draws no condensation, as stock.
            Assert.Equal(GhostAeroSheathDecision.DetailOff,
                GhostAeroFx.DecideSheath(fx, false, false, 0, true, true, 4, false));
            Assert.Equal(GhostAeroLightDecision.Offer, GhostAeroFx.DecideLight(fx, false, true, true, 4));
        }

        // --- The regime line ---

        private ReentryFxInfo Drive(ReentryFxInfo info, int recIdx, float speed, float density, float mach)
        {
            float fx = Intensity(speed, density, mach, out float state);
            info.aeroState = state;
            GhostAeroFx.NoteRegime(info, recIdx, fx);
            return info;
        }

        private int RegimeLines() => logLines.FindAll(l => l.Contains("[ReentryFx]") && l.Contains("aero regime:")).Count;

        [Fact]
        public void NoteRegime_LogsEachChangeOnce()
        {
            var info = new ReentryFxInfo();
            Drive(info, 7, 300f, 1.225f, 0.88f);
            Assert.Contains(logLines, l => l.Contains("[ReentryFx]")
                && l.Contains("Ghost #7 aero regime: Condensation (was None, changes=1)")
                && l.Contains("fx=0.648") && l.Contains("white=0.648") && l.Contains("heat=0.000"));
            // The same regime on later drives writes nothing more.
            clock += 5;
            Drive(info, 7, 320f, 1.225f, 0.94f);
            Assert.Equal(1, RegimeLines());
            clock += 5;
            Drive(info, 7, 1800f, 0.01f, 6f);
            Assert.Contains(logLines, l => l.Contains("Ghost #7 aero regime: Flames (was Condensation, changes=1)"));
            clock += 5;
            Drive(info, 7, 100f, 0.01f, 0.3f);
            Assert.Contains(logLines, l => l.Contains("Ghost #7 aero regime: None (was Flames, changes=1)"));
            Assert.Equal(3, RegimeLines());
        }

        [Fact]
        public void NoteRegime_RateLimitedPerGhost_CatchesUpWithTheCurrentRegime()
        {
            var info = new ReentryFxInfo();
            Drive(info, 3, 300f, 1.225f, 0.88f);      // Condensation, logged
            clock += 0.2;
            Drive(info, 3, 900f, 0.05f, 3f);          // Mixed, inside the interval: held
            clock += 0.2;
            Drive(info, 3, 1800f, 0.01f, 6f);         // Flames, still held
            Assert.Equal(1, RegimeLines());
            clock += 1.0;
            Drive(info, 3, 1800f, 0.01f, 6f);         // the interval passed: the current regime
            Assert.Equal(2, RegimeLines());
            Assert.Contains(logLines, l => l.Contains("Ghost #3 aero regime: Flames (was Condensation, changes=2)"));
        }

        [Fact]
        public void NoteRegime_TwoGhosts_HaveTheirOwnLines()
        {
            var a = new ReentryFxInfo();
            var b = new ReentryFxInfo();
            Drive(a, 1, 300f, 1.225f, 0.88f);
            Drive(b, 2, 300f, 1.225f, 0.88f);
            Assert.Contains(logLines, l => l.Contains("Ghost #1 aero regime: Condensation"));
            Assert.Contains(logLines, l => l.Contains("Ghost #2 aero regime: Condensation"));
        }

        [Fact]
        public void NoteRegime_FlapBackInsideTheInterval_WritesNothing()
        {
            var info = new ReentryFxInfo();
            Drive(info, 4, 300f, 1.225f, 0.88f);      // Condensation, logged
            clock += 0.1;
            Drive(info, 4, 190f, 1.225f, 0.56f);      // None, held
            clock += 0.1;
            Drive(info, 4, 300f, 1.225f, 0.88f);      // back to the logged regime
            clock += 2.0;
            Drive(info, 4, 300f, 1.225f, 0.88f);
            Assert.Equal(1, RegimeLines());
            // The flap is counted on the next line.
            Drive(info, 4, 1800f, 0.01f, 6f);
            Assert.Contains(logLines, l => l.Contains("Ghost #4 aero regime: Flames (was Condensation, changes=3)"));
        }

        [Fact]
        public void NoteRegime_VerboseOff_WritesNothing()
        {
            ParsekLog.VerboseOverrideForTesting = false;
            var info = new ReentryFxInfo();
            Assert.False(GhostAeroFx.NoteRegime(Drive(info, 5, 300f, 1.225f, 0.88f), 5, 0.6f));
            Assert.Equal(0, RegimeLines());
        }

        [Fact]
        public void FormatRegimeChange_IsCultureInvariant()
        {
            var saved = System.Threading.Thread.CurrentThread.CurrentCulture;
            try
            {
                System.Threading.Thread.CurrentThread.CurrentCulture =
                    System.Globalization.CultureInfo.GetCultureInfo("de-DE");
                string line = GhostAeroFx.FormatRegimeChange(9, GhostAeroRegime.Mixed,
                    GhostAeroRegime.Condensation, 1, 0.5f, 0.25f,
                    new AeroFxInputs { Speed = 800f, Density = 0.1, Mach = 2.8f });
                Assert.Contains("fx=0.500 state=0.25 white=0.375 heat=0.125", line);
                Assert.Contains("rho=0.10000", line);
                Assert.Contains("mach=2.800", line);
            }
            finally
            {
                System.Threading.Thread.CurrentThread.CurrentCulture = saved;
            }
        }

        [Fact]
        public void FormatLook_NamesEveryValue()
        {
            var look = new AeroFxLook
            {
                ColorMin = new Color(1f, 1f, 1f, 0.5f), ColorMax = Color.white,
                Length = new AeroFxRange(2f, 15f), EdgeFade = new AeroFxRange(0.1f, 0.2f),
                Falloff1 = new AeroFxRange(1f, 2f), Falloff2 = new AeroFxRange(3f, 4f),
                Falloff3 = new AeroFxRange(5f, 6f), Intensity = new AeroFxRange(0.05f, 0.11f),
                Wobble = new AeroFxRange(0f, 1f), LightPower = new AeroFxRange(0f, 0.5f),
            };
            string s = GhostAeroFx.FormatLook("condensation", look);
            Assert.Equal("condensation color=(1.00,1.00,1.00,0.50)->(1.00,1.00,1.00,1.00) length=2..15 "
                + "edgeFade=0.1..0.2 falloff=1..2/3..4/5..6 intensity=0.05..0.11 wobble=0..1 lightPower=0..0.5", s);
        }
    }
}
