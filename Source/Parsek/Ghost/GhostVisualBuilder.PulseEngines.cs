using System.Collections.Generic;
using System.Globalization;
using UnityEngine;

namespace Parsek
{
    internal static partial class GhostVisualBuilder
    {
        /// <summary>
        /// Builds the pulse engines of one ghost part (<see cref="PulseEnginePlan"/>) onto what the other
        /// builders made: its Waterfall controllers, its animated colours and the transforms of its clip.
        /// Flight scene only: the module does nothing in any other.
        /// </summary>
        private static void BuildPulseEngines(
            Part prefab, Transform modelRoot, Transform modelNode, Dictionary<Transform, Transform> cloneMap,
            Dictionary<string, GhostAnimatedColor> animatedColors, HeatGhostInfo heatInfo, LightGhostInfo lightInfo,
            List<ColorChangerGhostInfo> colorChangerInfos, List<WaterfallPlumeSet> plumeSets,
            List<GhostPulseEngine> pulseEngines, uint persistentId, string partName)
        {
            if (pulseEngines == null || !HighLogic.LoadedSceneIsFlight) return;
            List<PulseEnginePlan> plans = PulseEnginePlan.ParseAll(prefab.partInfo?.partConfig);
            for (int p = 0; p < plans.Count; p++)
            {
                PulseEnginePlan plan = plans[p];
                int moduleIndex = FindEngineModuleIndex(prefab, plan.engineId);
                var pulse = new GhostPulseEngine
                {
                    partPersistentId = persistentId, engineModuleIndex = moduleIndex, plan = plan,
                    emissive = FindAnimatedColor(animatedColors, plan.emissiveAnimatorId),
                    light = BuildPulseLight(prefab, plan, moduleIndex, modelRoot, modelNode, cloneMap),
                };
                int plumes = 0, colors = 0;
                for (int e = 0; e < plan.effects.Count; e++)
                {
                    var effect = new GhostPulseEffect { plan = plan.effects[e] };
                    BindPulsedControllers(plan, effect, plumeSets, persistentId);
                    for (int a = 0; effect.plan.animatorIds != null && a < effect.plan.animatorIds.Length; a++)
                    {
                        GhostAnimatedColor color = FindAnimatedColor(animatedColors, effect.plan.animatorIds[a]);
                        if (color != null) effect.colors.Add(color);
                    }
                    plumes += effect.controllers.Count;
                    colors += effect.colors.Count;
                    if (effect.controllers.Count + effect.colors.Count > 0) pulse.effects.Add(effect);
                }
                ModClipSamples samples = GetModClipSamples(
                    modelRoot, ProceduralPartCopy.CacheName(prefab), plan.animationName);
                if (samples != null)
                {
                    pulse.clip = BindModClip(samples, modelRoot, modelNode, cloneMap, new HashSet<Material>(
                        CollectPartOwnedMaterialProperties(heatInfo, lightInfo, colorChangerInfos).Keys));
                    if (pulse.clip != null)
                    {
                        pulse.clip.partPersistentId = persistentId;
                        // The module holds its clip at the start while the engine is out.
                        pulse.clip.kind = ModClipKind.Held;
                        pulse.clip.seconds = samples.seconds > 0f ? samples.seconds : 1.0;
                        // A shock clip starts and ends in the pose of the open part, which a folded sail is not in.
                        if (plan.charges == null) GhostPlaybackLogic.WriteModClip(pulse.clip, 0.0);
                    }
                }
                for (int o = pulseEngines.Count - 1; o >= 0 && pulseEngines[o].partPersistentId == persistentId; o--)
                {
                    if (pulseEngines[o].plan.animationName == plan.animationName) pulse.clip = pulseEngines[o].clip;
                    pulse.others.Add(pulseEngines[o]);
                    pulseEngines[o].others.Add(pulse);
                }
                pulseEngines.Add(pulse);
                ParsekLog.VerboseRateLimited("GhostVisual", $"pulse-engine-{partName}-{plan.engineId}",
                    string.Format(CultureInfo.InvariantCulture,
                        "    Pulse engine '{0}' pid={1}: engine='{2}' index={3} plumeControllers={4} colours={5} " +
                        "light={6} emissive={7} clip={8:F2}s steps={9}",
                        partName, persistentId, plan.engineId, moduleIndex, plumes, colors, pulse.light != null,
                        pulse.emissive != null, pulse.clip != null ? pulse.clip.seconds : 0.0, plan.lastSequence + 1), 60.0);
            }
        }

        private static GhostAnimatedColor FindAnimatedColor(Dictionary<string, GhostAnimatedColor> colors, string id)
            => colors != null && !string.IsNullOrEmpty(id) && colors.TryGetValue(id, out GhostAnimatedColor color)
                && color.colors.Count > 0 ? color : null;

        private static void BindPulsedControllers(
            PulseEnginePlan plan, GhostPulseEffect effect, List<WaterfallPlumeSet> plumeSets, uint persistentId)
        {
            if (string.IsNullOrEmpty(effect.plan.controllerName) || plumeSets == null) return;
            for (int s = 0; s < plumeSets.Count; s++)
            {
                if (plumeSets[s].partPersistentId != persistentId
                    || (effect.plan.waterfallModuleId.Length > 0
                        && effect.plan.waterfallModuleId != plumeSets[s].plan.moduleId)) continue;
                for (int c = 0; c < plumeSets[s].controllers.Length; c++)
                {
                    WaterfallPlumeController controller = plumeSets[s].controllers[c];
                    if (controller.plan.input == WaterfallPlumeInput.Pushed
                        && controller.plan.name == effect.plan.controllerName
                        && controller.plan.engineId == plan.engineId)
                        effect.controllers.Add(controller);
                }
            }
        }

        /// <summary>
        /// The flash of a pulse, dark, on the ghost's copy of the module's transform. A moving one sits
        /// behind the first nozzle at the module's own distance; the ground the live one stops at is not
        /// looked for.
        /// </summary>
        private static Light BuildPulseLight(Part prefab, PulseEnginePlan plan, int engineModuleIndex,
            Transform modelRoot, Transform modelNode, Dictionary<Transform, Transform> cloneMap)
        {
            Transform ghost = ResolveModPartTransform(
                plan.lightTransformName, modelRoot, modelNode, cloneMap, out Transform source);
            if (ghost == null) return null;
            List<ModuleEngines> engines = prefab.FindModulesImplementing<ModuleEngines>();
            if (plan.lightDistance > 0f && engineModuleIndex >= 0 && engineModuleIndex < engines.Count)
            {
                Transform nozzle = prefab.FindModelTransform(engines[engineModuleIndex].thrustVectorTransformName);
                if (nozzle != null) ghost.localPosition = nozzle.localPosition - Vector3.up * plan.lightDistance;
            }
            Light authored = source.GetComponent<Light>();
            if (authored == null) return null;
            Light light = ghost.GetComponent<Light>();
            if (light == null) light = ghost.gameObject.AddComponent<Light>();
            light.type = authored.type;
            light.color = authored.color;
            light.range = authored.range;
            light.spotAngle = authored.spotAngle;
            light.cullingMask = authored.cullingMask;
            light.renderMode = authored.renderMode;
            light.shadows = LightShadows.None;
            light.intensity = 0f;
            light.enabled = false;
            return light;
        }
    }
}
