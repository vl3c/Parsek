using System.Collections.Generic;
using System.Reflection;
using Parsek.InGameTests;
using UnityEngine;
using Xunit;

namespace Parsek.Tests
{
    /// <summary>
    /// Firefly's own flames on ghosts (owner ruling 2026-12-24; design-part-ghost-parity.md G.7
    /// "Firefly's flames on ghosts"): the numbers its shaders and particles are fed.
    /// </summary>
    public class GhostFireflyFxTests
    {
        private const float Base = 2800f;

        // --- strength ---

        // catches: a clamped scalar lighting every ghost above Mach 2.5 in vacuum-thin air.
        [Fact]
        public void ThinAir_GivesNoFlame()
            => Assert.Equal(0f, GhostFireflyFx.TargetStrength(-0.2f, 1f, 1.0, 0f, Base), 0.01f);

        [Theory]
        [InlineData(1f, 1f, 5.0, 2800f)]          // full entry, capped at the base
        [InlineData(0.5f, 1f, 5.0, 1960f)]        // 0.5 + 0.2 of dynamic pressure
        [InlineData(0.5f, 1f, 0.01, 1680f)]       // 0.5 + 0.1
        [InlineData(1f, 0f, 5.0, 364f)]           // Mach effects only: 13 % of it, no pressure term
        public void Strength_FollowsTheScalarTheStateAndTheAir(float raw, float state, double kPa, float expected)
            => Assert.Equal(expected, GhostFireflyFx.TargetStrength(raw, state, kPa, 0f, Base), 0.06f);

        [Fact]
        public void APlanetPacksOffset_CountsOnlyInAnEntry()
        {
            Assert.Equal(364f, GhostFireflyFx.TargetStrength(1f, 0f, 0.0, 0.3f, Base), 0.06f);
            Assert.Equal(2240f, GhostFireflyFx.TargetStrength(0.5f, 1f, 0.0, 0.3f, Base), 0.06f);
        }

        [Fact]
        public void UnreadableAir_GivesNoFlame()
        {
            Assert.Equal(0f, GhostFireflyFx.TargetStrength(float.NaN, 1f, 1.0, 0f, Base));
            Assert.Equal(0f, GhostFireflyFx.TargetStrength(1f, float.NaN, 1.0, 0f, Base));
            Assert.Equal(0f, GhostFireflyFx.TargetStrength(1f, 1f, double.NaN, 0f, Base));
        }

        [Fact]
        public void Smoothing_ClimbsWithoutOvershootAndSettles()
        {
            float s = 0f, last = 0f;
            for (int f = 0; f < 300; f++)
            {
                s = GhostFireflyFx.SmoothStrength(s, 2800f, Base, 0.02f);
                Assert.InRange(s, last, 2800f);
                last = s;
            }
            Assert.InRange(s, 2790f, 2800f);
        }

        // catches: a strength shot past its target, or stuck, when one frame is a minute of game
        // time (100x warp).
        [Theory]
        [InlineData(0f, 2800f)]
        [InlineData(2800f, 0f)]
        public void Smoothing_AtWarp_LandsOnTheTarget(float from, float to)
            => Assert.Equal(to, GhostFireflyFx.SmoothStrength(from, to, Base, 2f), 0.01f);

        [Fact]
        public void Smoothing_HoldsWhileTimeStandsStill_AndRecoversFromNaN()
        {
            Assert.Equal(700f, GhostFireflyFx.SmoothStrength(700f, 2800f, Base, 0f));
            Assert.Equal(2800f, GhostFireflyFx.SmoothStrength(float.NaN, 2800f, Base, 2f), 0.01f);
        }

        [Fact]
        public void DynamicPressure_IsStocks() => Assert.Equal(0.6125, GhostFireflyFx.DynamicPressureKPa(1.225, 31.6227766), 4);

        [Theory]
        [InlineData(0f, 0f, 0f, false)]
        [InlineData(-0.2f, 0f, 0f, false)]
        [InlineData(-0.1f, 1f, 0f, true)]    // before stock's own fire starts
        [InlineData(0.1f, 0f, 0f, true)]
        [InlineData(0f, 0f, 900f, true)]     // still fading
        public void OnlyAGhostThatCanShowSomething_IsOffered(float raw, float state, float smoothed, bool offered)
            => Assert.Equal(offered, GhostFireflyFx.MayBurn(raw, state, smoothed));

        // --- size and framing ---

        [Theory]
        [InlineData(2f, 1f, 1f, 1f)]
        [InlineData(4f, 1f, 1f, 1.3f)]
        [InlineData(4f, 2f, 0.5f, 1.3f)]
        public void Length_GrowsWithTheShip(float radius, float body, float setting, float expected)
            => Assert.Equal(expected, GhostFireflyFx.LengthMultiplier(radius, body, setting), 0.001f);

        [Fact]
        public void TheAirstreamMap_HoldsTheWholeShip()
        {
            GhostFireflyFx.AirstreamBox(10f, out float size, out float far, out float standoff);
            Assert.Equal(10f, size);
            Assert.Equal(20f, far);
            Assert.Equal(11f, standoff, 0.001f);
            GhostFireflyFx.AirstreamBox(0.01f, out size, out far, out _);
            Assert.Equal(0.3f, size);
            Assert.Equal(1f, far);
        }

        // --- particles ---

        [Theory]
        [InlineData(1799f, 0f)]
        [InlineData(1800f, 0f)]
        [InlineData(2100f, 0.5f)]
        [InlineData(2800f, 1f)]
        public void Particles_StartAtThePlanetsThreshold(float strength, float share)
            => Assert.Equal(share, GhostFireflyFx.ParticleRateShare(strength, 1800f), 0.001f);

        [Fact]
        public void Smoke_StartsNoCloserThanItsOffset()
        {
            Assert.Equal(2f, GhostFireflyFx.ParticleOffset(2f, true, 1.4f), 0.001f);
            Assert.Equal(3f, GhostFireflyFx.ParticleOffset(2f, true, 3f), 0.001f);
            Assert.Equal(0.7f, GhostFireflyFx.ParticleOffset(0.5f, false, 1.4f), 0.001f);
        }

        // --- which meshes burn ---

        [Fact]
        public void AModelsScale_IsUndone()
        {
            Assert.True(GhostFireflyFx.TryModelScale("fuelTank", new Vector3(2f, 4f, 0.5f), Vector3.one, out Vector3 s));
            Assert.Equal(new Vector3(0.5f, 0.25f, 2f), s);
        }

        // catches: a stowed canopy at zero scale dividing the shader by zero.
        [Theory]
        [InlineData("parachuteSingle")]
        [InlineData("largeSolarPanel")]
        public void AModelWithNoSize_WearsNoFlame(string part)
            => Assert.False(GhostFireflyFx.TryModelScale(part, new Vector3(1f, 0f, 1f), Vector3.one, out _));

        [Fact]
        public void PartsWhoseClipsScaleThem_KeepFireflysExceptions()
        {
            Assert.True(GhostFireflyFx.TryModelScale("largeSolarPanel", new Vector3(3f, 3f, 3f), Vector3.one, out Vector3 s));
            Assert.Equal(Vector3.one, s);
            Assert.True(GhostFireflyFx.TryModelScale("GrapplingDevice", new Vector3(3f, 3f, 3f), new Vector3(2f, 2f, 2f), out s));
            Assert.Equal(new Vector3(0.5f, 0.5f, 0.5f), s);
        }

        [Fact]
        public void PartNames_ReadAsTheirConfigs()
        {
            Assert.Equal("bluedog_Apollo_CrewPod", GhostFireflyFx.CfgPartName("bluedog.Apollo.CrewPod"));
            Assert.Equal("", GhostFireflyFx.CfgPartName(null));
        }

        [Fact]
        public void SomePartsWearNoFlame()
        {
            Assert.True(GhostFireflyFx.PartWearsNoFlame("mk16", false, true));
            Assert.True(GhostFireflyFx.PartWearsNoFlame("decal", true, false));
            Assert.True(GhostFireflyFx.PartWearsNoFlame("RadialDrill", false, false));
            Assert.False(GhostFireflyFx.PartWearsNoFlame("fuelTank", false, false));
            Assert.False(GhostFireflyFx.PartWearsNoFlame(null, false, false));
        }

        [Fact]
        public void FlameShapesAndWheelFlares_AreKnownByName()
        {
            Assert.True(GhostFireflyFx.IsEnvelopeName("atmofx_envelope"));
            Assert.True(GhostFireflyFx.IsEnvelopeName("body_atmofx_envelope_01"));
            Assert.False(GhostFireflyFx.IsEnvelopeName("body"));
            Assert.False(GhostFireflyFx.IsEnvelopeName(null));
            Assert.True(GhostFireflyFx.IsWheelFlare("Flare", true));
            Assert.False(GhostFireflyFx.IsWheelFlare("flare", false));
        }

        // catches: one mesh hidden and another shown in the same frame reading as no change.
        [Fact]
        public void HidingAndShowingMeshes_ChangesTheSignature()
        {
            int Of(params bool[] meshes)
            {
                int s = 17;
                foreach (bool m in meshes) s = GhostFireflyFx.FoldVisibility(s, m);
                return s;
            }
            Assert.Equal(Of(true, false, true), Of(true, false, true));
            Assert.NotEqual(Of(true, false), Of(false, true));
            Assert.NotEqual(Of(true, true), Of(true, false));
        }

        // --- time ---

        [Theory]
        [InlineData(1000.0, 1000.02, 0.02f, false)]
        [InlineData(1000.0, 1002.0, 2f, false)]      // a frame at 100x
        [InlineData(1000.0, 1000.0, 0f, false)]      // paused
        [InlineData(1000.0, 900.0, 0.02f, true)]     // a rewind
        [InlineData(1000.0, 5000.0, 0.02f, true)]    // a warp to a date
        [InlineData(double.NaN, 1000.0, 0.02f, true)]
        public void OnlyAJump_DropsTheSmoke(double last, double now, float frame, bool jump)
            => Assert.Equal(jump, GhostFireflyFx.IsTimeJump(last, now, frame));

        [Theory]
        [InlineData(1f, 1f, 10f, 1f)]
        [InlineData(5f, 1f, 10f, 5f)]
        [InlineData(100f, 1f, 10f, 10f)]    // smoke still shows for a second
        [InlineData(100f, 1f, 0.7f, 1f)]    // sparks keep their pace
        [InlineData(4f, 4f, 10f, 1f)]       // physics warp: Unity's clock runs already
        [InlineData(1f, 0f, 10f, 1f)]       // paused
        [InlineData(float.NaN, 1f, 10f, 1f)]
        public void OnRailsWarp_TheSmokeRunsWithTheGameClock(float warp, float timeScale, float life, float speed)
            => Assert.Equal(speed, GhostFireflyFx.ParticleSpeed(warp, timeScale, life), 0.001f);

        [Fact]
        public void TheSmokeGoneLine_ReadsTheSameOnEveryPc()
            => Assert.Equal("Firefly smoke gone on ghost 'g': secondsAfterFire=1.2 warp=25x",
                GhostFireflyFx.FormatSmokeGone("g", 1.24f, 25f));

        [Fact]
        public void TheLogLine_ReadsTheSameOnEveryPc()
        {
            Assert.Equal("Ghost #7 Firefly flames: strength=2800 state=1.00 length=1.30 radius=4.5m meshes=12 " +
                "hidden=1 particleShare=0.50 particles=900 body=Kerbin",
                GhostFireflyFx.FormatDraw(7, 2800f, 1f, 1.3f, 4.5f, 12, 1, 0.5f, 900, "Kerbin"));
        }

        // --- the binding, against an assembly that is not Firefly ---

        [Fact]
        public void AFireflyWithoutItsLoader_IsRefusedByName()
            => Assert.Equal("AssetLoader.Instance",
                new FireflyBinding(Assembly.GetExecutingAssembly()).Resolve());

        [Fact]
        public void EveryColourHasItsShaderGlobal()
        {
            Assert.Equal(FireflyBinding.ColorKeys.Length, FireflyBinding.ColorGlobals.Length);
            Assert.Equal(FireflyBinding.ColorGlobals.Length, new HashSet<string>(FireflyBinding.ColorGlobals).Count);
        }

        // --- the picture comparison ---

        [Fact]
        public void ViewAwayFrom_LooksFromTheSideWithThePlanetBehindTheCamera()
        {
            Vector3 view = FireflyGhostCompare.ViewAwayFrom(Vector3.up, Vector3.forward, new Vector3(3e5f, -4e5f, 0f));
            Assert.Equal(-1.0, (double)view.x, 5);
            Assert.Equal(0.0, (double)view.y, 5);
            Assert.Equal(0.0, (double)view.z, 5);
            // Straight below a standing ship: no side is better than another.
            Assert.Equal(Vector3.forward, FireflyGhostCompare.ViewAwayFrom(Vector3.up, Vector3.forward, Vector3.down * 6e5f));
        }

        [Fact]
        public void AddedLight_ComparesTheTwoHalves()
        {
            // 4 x 1: the real ship's half rises by 100 on one pixel, the ghost's by 50 on both.
            var dark = new[] { new Color32(0, 0, 0, 255), new Color32(10, 0, 0, 255), new Color32(0, 0, 0, 255), new Color32(0, 90, 0, 255) };
            var lit = new[] { new Color32(0, 100, 0, 255), new Color32(0, 0, 0, 255), new Color32(50, 0, 0, 255), new Color32(0, 0, 140, 255) };
            FireflyGhostCompare.AddedLight(dark, lit, 4, 1, out double left, out double right);
            Assert.Equal(50.0, left);
            Assert.Equal(50.0, right);
            FireflyGhostCompare.AddedLight(null, lit, 4, 1, out left, out _);
            Assert.True(double.IsNaN(left));
        }

        [Fact]
        public void TheLaneLines_ReadTheSameOnEveryPc()
        {
            Assert.Equal("Firefly real beside ghost: subject=ship shot=entry strength=2800 state=1.00 realLight=20.50 " +
                "ghostLight=21.25 realParticles=2100 ghostParticles=2080",
                FireflyGhostCompare.Format("ship", "entry", 2800f, 1f, 20.5, 21.25, 2100, 2080));
            Assert.Equal("Firefly ghost cost: burning=4 dist=60m offMs=4.000 onMs=6.500 fireMs=2.500 p95=(5.000,8.000) " +
                "cpuMs=0.400 drawn=4 particles=9000",
                FireflyGhostCompare.FormatCost(4, 60f, 4.0, 6.5, 5.0, 8.0, 0.4, 4, 9000));
        }
    }
}
