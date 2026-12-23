using System;
using System.Collections.Generic;
using System.Reflection;
using System.Runtime.Serialization;
using UnityEngine;
using Xunit;

namespace Parsek.Tests
{
    /// <summary>
    /// A new loop cycle starts with the colours of a fresh ghost, and the reentry glow shares every
    /// material the playback writes (todo LOOP-RESET-KEEPS-OLD-COLOURS).
    /// </summary>
    [Collection("Sequential")]
    public class LoopCycleColourResetTests : IDisposable
    {
        public LoopCycleColourResetTests() { ParsekLog.ResetTestOverrides(); ParsekLog.SuppressLogging = true; }
        public void Dispose() { ParsekLog.ResetTestOverrides(); ParsekLog.SuppressLogging = true; }

        internal static T Alive<T>() where T : UnityEngine.Object
        {
            var o = (T)FormatterServices.GetUninitializedObject(typeof(T));
            typeof(UnityEngine.Object).GetField("m_CachedPtr", BindingFlags.Instance | BindingFlags.NonPublic)
                .SetValue(o, new IntPtr(1));
            return o;
        }

        [UnityEntryFact]
        public void NewCycle_PutsTheCabinLightOut() => AssertWritten(cabin: true);

        [UnityEntryFact]
        public void NewCycle_ClearsTheHeatShieldChar() => AssertWritten(cabin: false);

        private static void AssertWritten(bool cabin)
        {
            var info = new ColorChangerGhostInfo
            {
                partPersistentId = 100000u, shaderProperty = "_EmissiveColor",
                isCabinLight = cabin, isAblationChar = !cabin, peakCharIntensity = cabin ? 0f : 1f,
                materials = new List<ColorChangerMaterialState>
                    { new ColorChangerMaterialState { material = Alive<Material>() } },
            };
            var state = new GhostPlaybackState
            {
                ghost = Alive<GameObject>(), vesselName = "V",
                colorChangerInfos = new Dictionary<uint, List<ColorChangerGhostInfo>>
                    { [100000u] = new List<ColorChangerGhostInfo> { info } },
            };
            GhostPlaybackLogic.ResetForLoopCycle(state, 1);
            // Headless, a Material write is a refused Unity call: the refusal is the proof of the write.
            Exception ex = Record.Exception(() => GhostPlaybackLogic.ReapplySpawnTimeModuleBaselinesForLoopCycle(
                state, new MockTrajectory().WithTimeRange(100, 200).WithLoop(500)));
            Assert.True(ex != null && ex.ToString().Contains("Material"),
                "the loop reset never wrote the material: it keeps last cycle's colour; ex=" + (ex?.Message ?? "none"));
            Assert.Equal(0f, info.peakCharIntensity);
        }

        [UnityEntryFact]
        public void DeployableColourMaterial_IsSharedWithTheReentryGlow()
        {
            var material = Alive<Material>();
            var state = new GhostPlaybackState
            {
                deployableInfos = new Dictionary<uint, DeployableGhostInfo>
                {
                    [1u] = new DeployableGhostInfo
                    {
                        partPersistentId = 1u,
                        colors = new List<DeployableColorState>
                            { new DeployableColorState { material = material, property = "_EmissiveColor" } },
                    },
                    [2u] = new DeployableGhostInfo { partPersistentId = 2u },
                },
            };
            Dictionary<Material, string> owned = GhostPlaybackLogic.CollectGhostOwnedMaterials(state);
            Assert.Single(owned);
            Assert.Equal("_EmissiveColor", owned[material]);
        }
    }
}
