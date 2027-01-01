using System.Collections.Generic;
using UnityEngine;
using Xunit;

namespace Parsek.Tests
{
    /// <summary>Firespitter's throttle clips (todo KSPWHEEL-PACKS): the petals' speed, and the heat clip
    /// they silence.</summary>
    [Collection("Sequential")]
    public class GhostFirespitterThrottleTests
    {
        // The module lerps once per drawn frame; the ghost approaches at the same pace at 60 a second.
        [Theory]
        [InlineData(0.01f)]
        [InlineData(0.02f)]
        [InlineData(0.5f)]
        public void ThePetals_MoveAtTheModulesPace(float share)
        {
            float rate = GhostPlaybackLogic.ComputeNozzleGlowRate(GhostFirespitterThrottle.StockResponseSpeed(share));
            double level = 0.0;
            for (int frame = 0; frame < 60; frame++) level += (1.0 - level) * share;
            Assert.Equal(level, GhostPlaybackLogic.ComputeNozzleGlowLevel(0f, 1f, rate, 1.0), 3);
        }

        [Theory]
        [InlineData(0f, 0f)]
        [InlineData(-1f, 0f)]
        [InlineData(float.NaN, 0f)]
        [InlineData(1f, float.PositiveInfinity)]
        [InlineData(4f, float.PositiveInfinity)]
        public void AShareThatNeverMoves_OrReachesAtOnce(float share, float rate)
            => Assert.Equal(rate, GhostPlaybackLogic.ComputeNozzleGlowRate(GhostFirespitterThrottle.StockResponseSpeed(share)));

        [Theory]
        [InlineData(true, 1, 1, 1, true)]
        [InlineData(false, 1, 1, 1, false)] // the heat clip is on another Animation
        [InlineData(true, 2, 1, 1, false)]  // and one more holds it
        [InlineData(true, 1, 1, 2, false)]  // another layer plays on
        [InlineData(false, 0, 1, 1, false)]
        public void TheThrottleClip_StopsAHeatClipOfItsOwnLayer(
            bool same, int heatAnimations, int heatLayer, int throttleLayer, bool stops)
            => Assert.Equal(stops, GhostFirespitterThrottle.StopsHeatClip(same, heatAnimations, heatLayer, throttleLayer));

        [Fact]
        public void AStoppedHeatClip_StaysColdAtEveryLevel()
        {
            var info = new HeatGhostInfo
            {
                transforms = new List<HeatTransformState>
                {
                    new HeatTransformState { coldPos = Vector3.up, mediumPos = Vector3.left, hotPos = Vector3.right,
                        coldScale = Vector3.one, hotScale = Vector3.zero },
                },
                materialStates = new List<HeatMaterialState>
                {
                    new HeatMaterialState { coldEmission = Color.black, mediumEmission = Color.red, hotEmission = Color.white,
                        coldColor = Color.gray, hotColor = Color.white },
                },
            };
            GhostVisualBuilder.HoldHeatCold(info);
            Assert.Equal(Vector3.up, info.transforms[0].mediumPos);
            Assert.Equal(Vector3.up, info.transforms[0].hotPos);
            Assert.Equal(Vector3.one, info.transforms[0].hotScale);
            Assert.Equal(Color.black, info.materialStates[0].mediumEmission);
            Assert.Equal(Color.black, info.materialStates[0].hotEmission);
            Assert.Equal(Color.gray, info.materialStates[0].hotColor);
            GhostVisualBuilder.HoldHeatCold(new HeatGhostInfo());
        }

        [Fact]
        public void TheModule_IsKnownByItsExactName()
        {
            Assert.True(GhostFirespitterThrottle.IsModule("FSanimateThrottle"));
            Assert.False(GhostFirespitterThrottle.IsModule("FSanimateGeneric"));
            Assert.False(GhostFirespitterThrottle.IsModule(null));
        }
    }
}
