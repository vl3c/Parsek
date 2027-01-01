using System.Collections.Generic;
using UnityEngine;

namespace Parsek
{
    // The plume of an open drain valve (stock FTE-1, ModuleResourceDrain).
    internal static partial class GhostVisualBuilder
    {
        // Key indices no RCS module has: the low byte of the key, counted down from its top.
        private const int DrainGasFxIndex = 251;
        private const int DrainParticleFxIndex = 252;

        /// <summary>The <see cref="RcsGhostInfo.moduleIndex"/> of a valve's plume.</summary>
        internal static int DrainValveFxIndex(int plume)
            => plume == DrainValveEvents.ParticlePlume ? DrainParticleFxIndex : DrainGasFxIndex;

        /// <summary>
        /// Adds the two plumes of a drain valve to the part's thruster effects, one entry each, so that time
        /// warp, hiding, loops, a part that breaks off and the fade treat them as they do a thruster's. Stock
        /// makes them children of the part from its <c>fx_*</c> keys, in the FX groups
        /// <see cref="DrainValveEvents.GasGroup"/> and <see cref="DrainValveEvents.ParticleGroup"/>, and sizes
        /// them by <c>FXGroup.SetPower</c>.
        /// </summary>
        private static void AddDrainValveFx(Part prefab, uint persistentId, string partName,
            Transform ghostModelNode, GhostPartScaleResult partSize, ref List<RcsGhostInfo> rcsInfos)
        {
            if (prefab.FindModuleImplementing<ModuleResourceDrain>() == null) return;
            int built = 0;
            for (int plume = DrainValveEvents.GasPlume; plume <= DrainValveEvents.ParticlePlume; plume++)
            {
                FXGroup group = prefab.findFxGroup(plume == DrainValveEvents.GasPlume
                    ? DrainValveEvents.GasGroup : DrainValveEvents.ParticleGroup);
                if (group == null || group.fxEmittersNewSystem == null) continue;
                var info = new RcsGhostInfo
                {
                    partPersistentId = persistentId, moduleIndex = DrainValveFxIndex(plume), plainPower = true,
                };
                foreach (ParticleSystem source in group.fxEmittersNewSystem)
                    if (source != null) AddDrainPlume(info, prefab, source, ghostModelNode, partSize);
                if (info.particleSystems.Count == 0) continue;
                CaptureFxMagnitudeBaselines(info.kspEmitters, info.particleSystems, info.particleBaselines,
                    partName, info.moduleIndex);
                MarkStockRuledRcsFx(info, partName);
                if (rcsInfos == null) rcsInfos = new List<RcsGhostInfo>();
                rcsInfos.Add(info);
                built++;
            }
            ParsekLog.VerboseRateLimited("GhostVisual", "drain-valve-fx-" + partName,
                $"Drain valve '{partName}': plumes built={built} of 2", 60.0);
        }

        private static void AddDrainPlume(RcsGhostInfo info, Part prefab, ParticleSystem source,
            Transform ghostModelNode, GhostPartScaleResult partSize)
        {
            GameObject fx = Object.Instantiate(source.gameObject);
            fx.SetActive(true);
            fx.transform.SetParent(ghostModelNode.parent, false);
            fx.transform.localPosition = prefab.transform.InverseTransformPoint(source.transform.position);
            fx.transform.localRotation = Quaternion.Inverse(prefab.transform.rotation) * source.transform.rotation;
            fx.transform.localScale = source.transform.localScale;
            ApplyPlumeScale(fx, GhostPartScalePlume.LegacyGroup, partSize);
            StripKspFxControllers(fx, info.kspEmitters);
            int first = info.particleSystems.Count;
            if (ConfigureGhostEngineParticleSystems(fx, info.particleSystems) == 0)
            {
                Object.Destroy(fx);
                return;
            }
            info.fxRules.Add(EngineFxBuilder.NewLegacyFxRule(
                GhostEngineFxRuleKind.LegacyPower, info.particleSystems[first]));
        }
    }
}
