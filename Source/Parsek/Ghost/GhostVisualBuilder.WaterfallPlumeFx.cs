using System;
using System.Collections.Generic;
using System.Globalization;
using System.Text;
using UnityEngine;

namespace Parsek
{
    // The Waterfall engine and thruster plumes on a ghost (todo GHOST-WATERFALL-PLUMES). Waterfall
    // builds them only in a FLIGHT part's Start, so the prefab a ghost is cloned from carries none:
    // the ghost builds its own from the part's ModuleWaterfallFX config, as WaterfallEffect.
    // InitializeEffect and WaterfallModel.Initialize do, and GhostWaterfallPlumes drives them.
    // Outside the flight scene Waterfall draws nothing, and a ghost keeps the particle flame there.
    internal static partial class GhostVisualBuilder
    {
        // The plume plans of each part by part name and shown B9 subtypes, parsed once (prefab
        // config never changes after the game loads). Cleared with ClearAnimateHeatCache.
        private static readonly Dictionary<string, List<WaterfallPlumeModulePlan>> waterfallPlumePlanCache =
            new Dictionary<string, List<WaterfallPlumeModulePlan>>(StringComparer.Ordinal);
        // Under the same keys: the modules that draw nothing in the game (a template not installed).
        private static readonly Dictionary<string, List<WaterfallPlumeModulePlan>> waterfallEmptyPlanCache =
            new Dictionary<string, List<WaterfallPlumeModulePlan>>(StringComparer.Ordinal);

        private static List<WaterfallPlumeModulePlan> GetWaterfallPlumePlans(
            Part prefab, string partName, List<B9ModuleSelection> b9Selections)
            => GetWaterfallPlumePlans(prefab, partName, b9Selections, out _);

        private static List<WaterfallPlumeModulePlan> GetWaterfallPlumePlans(
            Part prefab, string partName, List<B9ModuleSelection> b9Selections,
            out List<WaterfallPlumeModulePlan> empty)
        {
            string part = prefab.partInfo?.name ?? partName ?? "";
            string key = part;
            for (int i = 0; b9Selections != null && i < b9Selections.Count; i++)
                if (b9Selections[i].ModuleRules.Count > 0) key += "|" + b9Selections[i].Index.ToString(CultureInfo.InvariantCulture)
                    + ":" + b9Selections[i].Subtype;
            if (waterfallPlumePlanCache.TryGetValue(key, out List<WaterfallPlumeModulePlan> plans)
                && waterfallEmptyPlanCache.TryGetValue(key, out empty)) return plans;

            plans = new List<WaterfallPlumeModulePlan>();
            empty = new List<WaterfallPlumeModulePlan>();
            var log = new StringBuilder();
            bool first = true;
            ConfigNode partConfig = prefab.partInfo?.partConfig;
            List<PulseEnginePlan> pulses = PulseEnginePlan.ParseAll(partConfig);
            bool modes = EngineModeClusterPlan.IsOn(partConfig);
            WaterfallCustomInputs custom = WaterfallCustomInputs.Read(partConfig);
            if (partConfig != null)
                foreach (ConfigNode module in partConfig.GetNodes("MODULE"))
                {
                    if (module.GetValue("name") != WaterfallLightFxPlan.ModuleName) continue;
                    ConfigNode switched = GhostB9Subtypes.FindModuleData(b9Selections, module, out bool active);
                    WaterfallPlumeModulePlan plan = active
                        ? WaterfallPlumePlan.ParseModule(module, switched, FindWaterfallTemplate,
                            PulseEnginePlan.PushedControllers(
                                pulses, module.GetValue("moduleID") ?? "", first), custom, first,
                            modes ? EngineModeClusterPlan.Throttles(partConfig, module.GetValue("moduleID")) : null)
                        : new WaterfallPlumeModulePlan { moduleId = module.GetValue("moduleID") ?? "" };
                    first = false;
                    if (!active) plan.skipped.Add("switched off by the part's B9 subtype");
                    log.Append(' ').Append(WaterfallPlumePlan.Describe(plan));
                    if (switched != null) log.Append(" (B9 data)");
                    if (!plan.isLamp && plan.effects.Count > 0) plans.Add(plan);
                    else if (WaterfallPlumePlan.DrawsNothingInGame(plan)) empty.Add(plan);
                }
            waterfallPlumePlanCache[key] = plans;
            waterfallEmptyPlanCache[key] = empty;
            ParsekLog.Info("GhostWaterfallPlume",
                $"Waterfall plume plan '{key}': drawn modules={plans.Count} emptyInGame={empty.Count}{log}");
            return plans;
        }

        /// <summary><see cref="WaterfallPlumePlan.IgnitionPlumeSeconds"/> of a part as its config
        /// stands; 0 without Waterfall plumes.</summary>
        internal static float WaterfallIgnitionPlumeSeconds(Part prefab)
            => prefab != null && WaterfallCompat.PartHasWaterfallModule(prefab)
                ? WaterfallPlumePlan.IgnitionPlumeSeconds(GetWaterfallPlumePlans(prefab, null, null)) : 0f;

        /// <summary><see cref="WaterfallPlumePlan.GrowthSeconds"/> of a part as its config stands; 0
        /// without Waterfall plumes.</summary>
        internal static double WaterfallPlumeGrowthSeconds(Part prefab, double throttle)
            => prefab != null && WaterfallCompat.PartHasWaterfallModule(prefab)
                ? WaterfallPlumePlan.GrowthSeconds(GetWaterfallPlumePlans(prefab, null, null), throttle) : 0.0;

        /// <summary>
        /// The engine and RCS module indices whose Waterfall config names only templates that are
        /// not installed, so the game shows no flame there and the ghost adds no stand-in. In every
        /// scene, unlike the plumes themselves. Null where there is none.
        /// </summary>
        private static void FindFlamelessWaterfallModules(Part prefab, string partName,
            List<B9ModuleSelection> b9Selections, out HashSet<int> engineModules, out HashSet<int> rcsModules)
        {
            engineModules = null;
            rcsModules = null;
            if (!WaterfallCompat.PartHasWaterfallModule(prefab)) return;
            List<WaterfallPlumeModulePlan> drawing = GetWaterfallPlumePlans(
                prefab, partName, b9Selections, out List<WaterfallPlumeModulePlan> empty);
            if (empty.Count == 0) return;
            var engines = new HashSet<int>();
            var rcs = new HashSet<int>();
            WaterfallPlumePlan.CollectFlamelessModules(empty, drawing,
                id => FindEngineModuleIndex(prefab, id),
                name => { FindWaterfallRcsModule(prefab, name, out int index); return index; },
                engines, rcs);
            if (engines.Count > 0) engineModules = engines;
            if (rcs.Count > 0) rcsModules = rcs;
            ParsekLog.VerboseRateLimited("GhostWaterfallPlume", "flameless-" + partName,
                $"Waterfall templates not installed '{partName}': no stand-in flame for " +
                $"engines=[{string.Join(",", engines)}] rcs=[{string.Join(",", rcs)}]", 30.0);
        }

        /// <summary>
        /// Builds the Waterfall plumes of one ghost part, dark. Fills <paramref name="sets"/> and
        /// the engine and RCS module indices whose plume was built, which need no particle
        /// stand-in. Nothing on a part without ModuleWaterfallFX or outside the flight scene.
        /// </summary>
        private static void TryBuildWaterfallPlumes(
            Part prefab, Transform modelRoot, Transform modelNodeTransform,
            Dictionary<Transform, Transform> cloneMap, Dictionary<string, bool> selectedVariantGameObjects,
            List<B9ModuleSelection> b9Selections, HashSet<string> hiddenNames,
            uint persistentId, string partName, GhostPartScaleResult partSize,
            List<WaterfallPlumeSet> sets, out HashSet<int> engineModules, out HashSet<int> rcsModules)
        {
            engineModules = null;
            rcsModules = null;
            if (sets == null || !HighLogic.LoadedSceneIsFlight || !WaterfallCompat.PartHasWaterfallModule(prefab)) return;
            List<WaterfallPlumeModulePlan> plans = GetWaterfallPlumePlans(prefab, partName, b9Selections);
            if (plans.Count == 0) return;

            long start = System.Diagnostics.Stopwatch.GetTimestamp();
            Transform[] prefabTransforms = modelRoot.GetComponentsInChildren<Transform>(true);
            int instances = 0, drives = 0, materials = 0, noModel = 0, noShader = 0, noParent = 0, noTarget = 0;
            for (int p = 0; p < plans.Count; p++)
            {
                WaterfallPlumeModulePlan plan = plans[p];
                WaterfallPlumeSet set = NewWaterfallPlumeSet(prefab, plan, modelRoot, selectedVariantGameObjects,
                    hiddenNames, persistentId, partName, p);
                var materialSeen = new HashSet<Material>();
                for (int e = 0; e < plan.effects.Count; e++)
                {
                    WaterfallEffectPlan look = plan.effects[e].look;
                    GameObject modelPrefab = FindWaterfallModel(look.modelPath);
                    if (modelPrefab == null) { noModel++; continue; }
                    bool shaders = true;
                    for (int m = 0; m < look.materials.Count && shaders; m++)
                        shaders = string.IsNullOrEmpty(look.materials[m].shaderName)
                            || ResolveWaterfallShader(look.materials[m]) != null;
                    // Without its shader the plume would be a solid cone.
                    if (!shaders) { noShader++; continue; }

                    string parentName = WaterfallLightFxPlan.ResolveLiveParentName(look, FindWaterfallTemplate);
                    int index = 0, missing = 0;
                    for (int t = 0; t < prefabTransforms.Length; t++)
                    {
                        Transform src = prefabTransforms[t];
                        if (src == null || src.name != parentName) continue;
                        if (!IsWaterfallParentShown(src, modelRoot, selectedVariantGameObjects, hiddenNames)) continue;
                        Transform ghostParent = MirrorTransformChain(src, modelRoot, modelNodeTransform, cloneMap);
                        if (ghostParent == null) continue;
                        GameObject root = InstantiateWaterfallEffect(look, index, ghostParent, modelNodeTransform,
                            modelPrefab, persistentId, false, set.materials, materialSeen, partSize, ref missing,
                            out Transform modelTransform);
                        WaterfallPlumeInstance instance = BindWaterfallPlumeInstance(plan.effects[e], root, modelTransform, index);
                        set.instances.Add(instance);
                        set.missingTargets += CountMissingTargets(plan.effects[e], modelTransform);
                        drives += instance.intensity.Length + instance.others.Length;
                        index++;
                    }
                    if (index == 0) noParent++;
                    else MarkPlumeModules(set, plan.effects[e], ref engineModules, ref rcsModules);
                }
                if (set.instances.Count == 0) continue;
                CollectWaterfallSortOrder(set);
                for (int i = 0; i < set.instances.Count; i++) WaterfallPlumeEval.Hide(set.instances[i]);
                instances += set.instances.Count;
                materials += set.materials.Count;
                noTarget += set.missingTargets;
                sets.Add(set);
            }

            if (instances > 0) RequireCameraDepthTexture();
            double ms = (System.Diagnostics.Stopwatch.GetTimestamp() - start) * 1000.0 / System.Diagnostics.Stopwatch.Frequency;
            ParsekLog.VerboseRateLimited("GhostWaterfallPlume", "built-" + partName,
                $"Waterfall plumes built '{partName}' pid={persistentId}: modules={plans.Count} instances={instances} " +
                $"drives={drives} materials={materials} engines={(engineModules != null ? engineModules.Count : 0)} " +
                $"rcs={(rcsModules != null ? rcsModules.Count : 0)} missingModels={noModel} missingShaders={noShader} " +
                $"noActiveParent={noParent} missingTargets={noTarget} ms={ms.ToString("F2", CultureInfo.InvariantCulture)}", 10.0);
        }

        // The live part's parent transforms: those the part variant and the B9 subtype leave shown
        // (Waterfall attaches only to parents active in the hierarchy).
        private static bool IsWaterfallParentShown(Transform src, Transform modelRoot,
            Dictionary<string, bool> selectedVariantGameObjects, HashSet<string> hiddenNames)
        {
            Transform cur = src;
            while (cur != null && cur != modelRoot)
            {
                if (hiddenNames != null && hiddenNames.Contains(cur.name)) return false;
                if (selectedVariantGameObjects != null
                    && selectedVariantGameObjects.TryGetValue(cur.name, out bool shown))
                {
                    if (!shown) return false;
                }
                else if (!cur.gameObject.activeSelf)
                {
                    return false;
                }
                cur = cur.parent;
            }
            return true;
        }

        private static WaterfallPlumeSet NewWaterfallPlumeSet(Part prefab, WaterfallPlumeModulePlan plan,
            Transform modelRoot, Dictionary<string, bool> selectedVariantGameObjects, HashSet<string> hiddenNames,
            uint persistentId, string partName, int ordinal)
        {
            var set = new WaterfallPlumeSet
            {
                partPersistentId = persistentId,
                partName = partName,
                plan = plan,
                controllers = new WaterfallPlumeController[plan.controllers.Count],
                random = unchecked(persistentId * 2654435761u + (uint)ordinal * 40503u) | 1u,
            };
            for (int c = 0; c < set.controllers.Length; c++)
            {
                var controller = new WaterfallPlumeController { plan = plan.controllers[c] };
                set.controllers[c] = controller;
                WaterfallControllerPlan p = controller.plan;
                if (p.input == WaterfallPlumeInput.RunTime || p.input == WaterfallPlumeInput.EngineMode)
                {
                    controller.engineModuleIndices = p.engineIds != null
                        ? Array.ConvertAll(p.engineIds, id => FindEngineModuleIndex(prefab, id)) : AllEngineModules(prefab);
                }
                else if (WaterfallPlumePlan.IsEngineInput(p.input))
                {
                    controller.engineModuleIndex = FindEngineModuleIndex(prefab, p.engineId);
                }
                else if (p.input == WaterfallPlumeInput.Rcs)
                {
                    controller.values = new float[0];
                    ModuleRCS rcs = FindWaterfallRcsModule(prefab, p.thrusterTransformName, out controller.rcsModuleIndex);
                    Transform[] nozzles = rcs != null ? prefab.FindModelTransforms(rcs.thrusterTransformName) : null;
                    if (nozzles == null) continue;
                    var active = new List<int>();
                    for (int n = 0; n < nozzles.Length; n++)
                        if (IsWaterfallParentShown(nozzles[n], modelRoot, selectedVariantGameObjects, hiddenNames))
                            active.Add(n);
                    controller.nozzles = active.ToArray();
                    controller.values = new float[active.Count];
                }
                else if (p.input == WaterfallPlumeInput.Random && p.perlin)
                {
                    controller.seed = p.randomSeed ? WaterfallPlumeEval.NextRandom(ref set.random) * 2000f - 1000f : p.seed;
                    double angle = WaterfallPlumeEval.NextRandom(ref set.random) * Math.PI * 2.0;
                    controller.speedX = (float)Math.Cos(angle) * p.speed;
                    controller.speedY = (float)Math.Sin(angle) * p.speed;
                }
            }
            return set;
        }

        private static int[] AllEngineModules(Part prefab)
        {
            int count = 0;
            for (int m = 0; m < prefab.Modules.Count; m++)
                if (prefab.Modules[m] is ModuleEngines) count++;
            var all = new int[count];
            for (int i = 0; i < count; i++) all[i] = i;
            return all;
        }

        // Waterfall's own lookups: the module of that id, else the part's first; the index is the
        // recorder's (every ModuleEngines, every ModuleRCS, in part order).
        private static int FindEngineModuleIndex(Part prefab, string engineId)
        {
            int index = 0, first = -1;
            for (int m = 0; m < prefab.Modules.Count; m++)
            {
                if (!(prefab.Modules[m] is ModuleEngines engine)) continue;
                if (first < 0) first = index;
                if (engine.engineID == engineId) return index;
                index++;
            }
            return first;
        }

        private static ModuleRCS FindWaterfallRcsModule(Part prefab, string thrusterTransformName, out int moduleIndex)
        {
            ModuleRCS first = null;
            int index = 0;
            moduleIndex = -1;
            for (int m = 0; m < prefab.Modules.Count; m++)
            {
                if (!(prefab.Modules[m] is ModuleRCS rcs)) continue;
                if (rcs is ModuleRCSFX)
                {
                    if (rcs.thrusterTransformName == thrusterTransformName)
                    {
                        moduleIndex = index;
                        return rcs;
                    }
                    if (first == null)
                    {
                        first = rcs;
                        moduleIndex = index;
                    }
                }
                index++;
            }
            return first;
        }

        private static void MarkPlumeModules(WaterfallPlumeSet set, WaterfallPlumeEffectPlan effect,
            ref HashSet<int> engineModules, ref HashSet<int> rcsModules)
        {
            // Heat shimmer or a glow alone is no plume.
            if (effect.nearOnly) return;
            for (int c = 0; c < set.controllers.Length; c++)
            {
                if ((effect.mask & (1UL << c)) == 0UL) continue;
                int source = c;
                while (set.controllers[source].plan.input == WaterfallPlumeInput.Remap
                    && set.controllers[source].plan.sourceIndex >= 0)
                    source = set.controllers[source].plan.sourceIndex;
                if (set.controllers[source].engineModuleIndex >= 0)
                {
                    if (engineModules == null) engineModules = new HashSet<int>();
                    engineModules.Add(set.controllers[source].engineModuleIndex);
                }
                if (set.controllers[source].plan.input == WaterfallPlumeInput.RunTime)
                {
                    // Its flame is the engines' own, though no throttle moves it.
                    if (engineModules == null) engineModules = new HashSet<int>();
                    engineModules.UnionWith(set.controllers[source].engineModuleIndices);
                }
                if (set.controllers[source].rcsModuleIndex >= 0)
                {
                    if (rcsModules == null) rcsModules = new HashSet<int>();
                    rcsModules.Add(set.controllers[source].rcsModuleIndex);
                }
            }
        }

        private static int CountMissingTargets(WaterfallPlumeEffectPlan effect, Transform modelTransform)
        {
            int missing = 0;
            for (int m = 0; m < effect.look.materials.Count; m++)
                if (effect.look.materials[m].baseTransformName.Length == 0
                    && FindWaterfallDeepChild(modelTransform, effect.look.materials[m].transformName) == null) missing++;
            for (int d = 0; d < effect.intensityDrives.Count; d++)
                if (FindWaterfallDeepChild(modelTransform, effect.intensityDrives[d].transformName) == null) missing++;
            for (int d = 0; d < effect.otherDrives.Count; d++)
                if (FindWaterfallDeepChild(modelTransform, effect.otherDrives[d].transformName) == null) missing++;
            return missing;
        }

        private static WaterfallPlumeInstance BindWaterfallPlumeInstance(
            WaterfallPlumeEffectPlan effect, GameObject root, Transform modelTransform, int index)
        {
            var instance = new WaterfallPlumeInstance
            {
                plan = effect, index = index, root = root, lightScale = effect.look.templateScale.x,
                groupHidden = new bool[effect.groups], groupStale = new bool[effect.groups],
            };
            var switchedRenderers = new HashSet<Renderer>();
            var switchedLights = new HashSet<Light>();
            for (int l = 0; l < effect.lights.Count; l++) ApplyWaterfallModelLight(effect.lights[l], modelTransform);
            instance.intensity = BindWaterfallDrives(effect.intensityDrives, modelTransform);
            instance.others = BindWaterfallDrives(effect.otherDrives, modelTransform);
            for (int d = 0; d < instance.intensity.Length; d++)
            {
                if (instance.intensity[d].renderer != null) switchedRenderers.Add(instance.intensity[d].renderer);
                if (instance.intensity[d].light != null) switchedLights.Add(instance.intensity[d].light);
            }
            foreach (Renderer r in modelTransform.GetComponentsInChildren<Renderer>(true))
            {
                if (!r.enabled || switchedRenderers.Contains(r)) continue;
                // A config pack turns off a mesh of the model it has no use for with a brightness of
                // 0. Waterfall draws it black every frame; the ghost leaves it out.
                if (IsBuiltDark(r.sharedMaterial)) r.enabled = false;
                else instance.plainRenderers.Add(r);
            }
            foreach (Light l in modelTransform.GetComponentsInChildren<Light>(true))
                if (l.enabled && !switchedLights.Contains(l)) instance.plainLights.Add(l);
            instance.plain = instance.plainRenderers.Count > 0 || instance.plainLights.Count > 0;
            return instance;
        }

        private static bool IsBuiltDark(Material material)
        {
            if (material == null) return false;
            foreach (string name in WaterfallLightFxPlan.HideFloatNames)
                if (material.HasProperty(name)
                    && material.GetFloat(name) < WaterfallLightFxPlan.MinimumEffectIntensity)
                    return true;
            return false;
        }

        // The integrators' constructors: the transform, renderer, material property or light each
        // one writes and the value it starts from. One whose target is missing does nothing.
        private static WaterfallPlumeDrive[] BindWaterfallDrives(List<WaterfallPlumeDrivePlan> plans, Transform modelTransform)
        {
            var drives = new List<WaterfallPlumeDrive>(plans.Count);
            for (int d = 0; d < plans.Count; d++)
            {
                WaterfallPlumeDrivePlan plan = plans[d];
                Transform target = FindWaterfallDeepChild(modelTransform, plan.transformName);
                if (target == null) continue;
                var drive = new WaterfallPlumeDrive { plan = plan, transform = target };
                switch (plan.target)
                {
                    case WaterfallDriveTarget.Position: drive.initial = target.localPosition; break;
                    case WaterfallDriveTarget.Rotation: drive.initial = target.localEulerAngles; break;
                    case WaterfallDriveTarget.Scale: drive.initial = target.localScale; break;
                    case WaterfallDriveTarget.Float:
                    case WaterfallDriveTarget.Color:
                        drive.renderer = target.GetComponent<Renderer>();
                        drive.material = drive.renderer != null ? GhostAssetOwner.InstanceMaterial(drive.renderer) : null;
                        drive.propertyId = Shader.PropertyToID(plan.propertyName);
                        if (drive.material == null || !drive.material.HasProperty(drive.propertyId)) continue;
                        if (plan.target == WaterfallDriveTarget.Float)
                            drive.initial = new Vector4(drive.material.GetFloat(drive.propertyId), 0f, 0f, 0f);
                        else
                            drive.initial = drive.material.GetColor(drive.propertyId);
                        break;
                    default:
                        drive.light = target.GetComponent<Light>();
                        if (drive.light == null) continue;
                        if (plan.target == WaterfallDriveTarget.LightColor) drive.initial = drive.light.color;
                        else if (plan.propertyName == "Intensity") drive.initial.x = drive.light.intensity;
                        else if (plan.propertyName == "Range") drive.initial.x = drive.light.range;
                        else if (plan.propertyName == "SpotAngle") drive.initial.x = drive.light.spotAngle;
                        break;
                }
                drives.Add(drive);
            }
            return drives.ToArray();
        }

        // WaterfallLight.Initialize.
        private static void ApplyWaterfallModelLight(WaterfallModelLightPlan plan, Transform modelTransform)
        {
            var lights = new List<Light>();
            if (plan.baseTransformName.Length > 0)
            {
                lights.AddRange(modelTransform.GetComponentsInChildren<Light>());
            }
            else
            {
                Transform target = FindWaterfallDeepChild(modelTransform, plan.transformName);
                Light one = target != null ? target.GetComponent<Light>() : null;
                if (one != null)
                {
                    one.enabled = true;
                    lights.Add(one);
                }
            }
            for (int i = 0; i < lights.Count; i++)
            {
                lights[i].range = plan.range;
                lights[i].type = plan.type;
                lights[i].intensity = plan.intensity;
                lights[i].spotAngle = plan.angle;
                lights[i].color = plan.color;
            }
        }

        // ModuleWaterfallFX.GatherRenderers: a distorting material (heat shimmer) draws after the
        // plumes; the others are ordered by depth once the plume has one that blends by alpha.
        private static void CollectWaterfallSortOrder(WaterfallPlumeSet set)
        {
            bool alpha = false, additive = false;
            for (int i = 0; i < set.instances.Count; i++)
                foreach (Renderer r in set.instances[i].root.GetComponentsInChildren<Renderer>(true))
                {
                    Material mat = GhostAssetOwner.InstanceMaterial(r);
                    if (mat == null) continue;
                    if (mat.HasProperty("_Strength"))
                    {
                        mat.renderQueue = 3002;
                        continue;
                    }
                    bool blends = mat.HasProperty("_Intensity");
                    alpha |= blends;
                    additive |= !blends;
                    set.sorted.Add(new WaterfallSortedPlume { renderer = r, material = mat, alpha = blends });
                }
            set.mixedBlend = alpha && additive;
            if (!alpha) set.sorted.Clear();
        }

        // ModuleWaterfallFX.Initialize: the plume shaders fade where they meet the ground, from the
        // camera's depth texture. A flight with no live Waterfall engine has nobody else to ask for it.
        private static void RequireCameraDepthTexture()
        {
            Camera cam = FlightCamera.fetch != null ? FlightCamera.fetch.mainCamera : null;
            if (cam != null) cam.depthTextureMode |= DepthTextureMode.Depth;
        }
    }
}
