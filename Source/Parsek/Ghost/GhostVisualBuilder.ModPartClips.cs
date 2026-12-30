using System;
using System.Collections.Generic;
using System.Globalization;
using UnityEngine;

namespace Parsek
{
    /// <summary>
    /// What a <see cref="ModPartModuleTable"/> row moves besides its deploy clip: the module's
    /// other clips (<see cref="ModClipRow"/>), the colours of its deploy clip, the objects a stowed
    /// dish hides and the lamps of a light row. Nothing on a part without such a module.
    /// </summary>
    internal static partial class GhostVisualBuilder
    {
        /// <summary>One moving transform or colour of a sampled clip, by model index.</summary>
        private sealed class ModClipTrack
        {
            public int index;
            public int slot;
            public string property;
            public ConverterLoopPose[] poses;
            public Color[] colors;
        }

        /// <summary>A clip sampled evenly from its start to its end, shared by every ghost of the part.</summary>
        private sealed class ModClipSamples
        {
            public float seconds;
            /// <summary>The clip starts over at its end (a turning ring) instead of standing there.</summary>
            public bool loops;
            public List<ModClipTrack> transforms = new List<ModClipTrack>();
            public List<ModClipTrack> colors = new List<ModClipTrack>();
            /// <summary>The model's lights the clip brightens or dims, by index, with the strength at its end.</summary>
            public Dictionary<int, float> lights = new Dictionary<int, float>();
        }

        // partKey|clip -> its samples; null for a clip the model lacks. Prefab-derived, dropped with
        // the other sample caches (ClearAnimateHeatCache).
        private static readonly Dictionary<string, ModClipSamples> modClipSampleCache =
            new Dictionary<string, ModClipSamples>();

        /// <summary>Pure: how many samples a clip gets, both ends included: ten a second, 12 to 120.</summary>
        internal static int ResolveModClipSampleCount(float seconds)
            => float.IsNaN(seconds) || float.IsInfinity(seconds)
                ? 12 : Math.Min(Math.Max((int)Math.Ceiling(seconds * 10f) + 1, 12), 120);

        /// <summary>How long a clip runs at the module's speed: <paramref name="speed"/> times the
        /// config field, which counts 1 when absent or not above 0.</summary>
        internal static float ResolveModPartClipSeconds(float clipSeconds, string speedField, float speed, object module)
        {
            if (speedField != null && ModPartMember.TryReadFloat(module, speedField, out float factor) && factor > 0f)
                speed *= factor;
            return speed > 0f ? clipSeconds / speed : clipSeconds;
        }

        private static void BuildModPartClips(
            Part prefab, ConfigNode partNode, Transform modelRoot, Transform modelNode,
            Dictionary<Transform, Transform> cloneMap, uint persistentId, string partName,
            DeployableGhostInfo deployable, HeatGhostInfo heatInfo, LightGhostInfo lightInfo,
            List<ColorChangerGhostInfo> colorChangerInfos, ref SynthesizedMotionGhostInfos synth)
        {
            if (!TryFindModPartModule(prefab, ModPartStateFamily.Deploy, out PartModule module, out ModPartModuleRow row)
                && !TryFindModPartModule(prefab, ModPartStateFamily.Level, out module, out row))
                return;
            BindModPartStowedObjects(partNode, modelRoot, modelNode, cloneMap, persistentId, partName, deployable, row);
            int holder = ModPartModulePoll.ClipHolder(
                ModPartModulePoll.ModuleNames(prefab), FlightRecorder.StockPosesDeploy(prefab));
            if (holder >= 0 && row.clips == null)
            {
                module = prefab.Modules[holder];
                if (!ModPartModuleTable.TryGetRow(module.moduleName, ModPartStateFamily.Deploy, out row))
                    ModPartModuleTable.TryGetRow(module.moduleName, ModPartStateFamily.Level, out row);
            }
            if (!row.startMarked && row.clips == null) return;

            var materials = new HashSet<Material>(
                CollectPartOwnedMaterialProperties(heatInfo, lightInfo, colorChangerInfos).Keys);
            AddDeployColorMaterials(deployable, materials);
            string partKey = ProceduralPartCopy.CacheName(prefab);
            if (deployable?.clips != null)
                AppendClipColorsPerModule(prefab, modelRoot, modelNode, cloneMap, materials, deployable, partKey);
            else if (deployable != null && row.startMarked)
            {
                AppendModPartDeployColors(
                    GetModClipSamples(modelRoot, partKey, ResolveModPartClipName(row, module)),
                    modelRoot, modelNode, cloneMap, materials, deployable, deployable.firstClipSpan);
                if (deployable.secondClip != null)
                    AppendModPartDeployColors(
                        GetModClipSamples(modelRoot, partKey, deployable.secondClip),
                        modelRoot, modelNode, cloneMap, materials, deployable, deployable.secondClipSpan);
            }

            var clips = new List<ModClipGhostInfo>();
            for (int c = 0; row.clips != null && c < row.clips.Length; c++)
            {
                ModClipRow clip = row.clips[c];
                if (clip.builtApart || !ModPartModulePoll.TryResolveClip(row, clip, module, out string clipName)) continue;
                ModClipSamples samples = GetModClipSamples(modelRoot, partKey, clipName);
                ModClipGhostInfo info = samples == null ? null : BindModClip(
                    samples, modelRoot, modelNode, cloneMap, materials);
                if (info == null)
                {
                    LogModPartMiss(partName, persistentId, row.moduleName, $"clip '{clipName}' moves nothing");
                    continue;
                }
                info.partPersistentId = persistentId;
                info.slot = c;
                info.kind = clip.kind;
                info.onlyWhileDeployed = clip.onlyWhileDeployed;
                info.followsFill = clip.fillLevel;
                info.limit = ModPartModulePoll.ResolveClipLimit(module, clip);
                info.seconds = ResolveModPartClipSeconds(samples.seconds, clip.speedField, clip.speed, module);
                if (clip.secondsField != null && ModPartMember.TryReadFloat(module, clip.secondsField, out float run))
                    info.seconds = Math.Max(run, 0.05f);
                info.runsToEnd = clip.runsToEnd;
                info.takesOver = clip.takesOver;
                info.returnSeconds = GhostPlaybackLogic.ModClipReturnSeconds(clip, samples.seconds, info.seconds);
                info.deployDelay = clip.startsWithDeploy || deployable == null ? 0.0 : deployable.clipLengthSeconds;
                info.writtenPosition = clip.kind == ModClipKind.Held ? double.NaN : 0.0;
                clips.Add(info);
                ParsekLog.VerboseRateLimited("GhostVisual", $"mod-clip-{partName}-{c}",
                    string.Format(CultureInfo.InvariantCulture,
                        "    Mod clip '{0}' pid={1}: module={2} slot={3} {4} clip='{5}' seconds={6:F2} back={7:F2} " +
                        "delay={8:F2} transforms={9} colors={10}",
                        partName, persistentId, row.moduleName, c, clip.kind, clipName, info.seconds,
                        info.returnSeconds, info.deployDelay, info.transforms.Count, info.colors.Count), 60.0);
            }
            AddLoopingDeployClip(
                prefab, module, row, modelRoot, modelNode, cloneMap, materials, deployable, persistentId, partName, clips);
            if (clips.Count == 0) return;
            if (synth == null) synth = new SynthesizedMotionGhostInfos();
            synth.modClips = clips;
        }

        /// <summary>
        /// A start-marked deploy clip that loops (SXT Continued's rotating ring, an FSanimateGeneric):
        /// both its ends are one pose, so the deploy moves nothing and the clip runs while deployed.
        /// The module's ramp up is not shown, and where the module turns the clip back slowly while
        /// not deployed the ghost finishes the turn and stands.
        /// </summary>
        private static void AddLoopingDeployClip(
            Part prefab, PartModule module, ModPartModuleRow row, Transform modelRoot, Transform modelNode,
            Dictionary<Transform, Transform> cloneMap, HashSet<Material> materials, DeployableGhostInfo deployable,
            uint persistentId, string partName, List<ModClipGhostInfo> clips)
        {
            if (!row.startMarked || !row.ownClip || deployable == null || deployable.clips != null
                || !EveryMoveReturns(deployable.transforms)) return;
            string clipName = ResolveModPartClipName(row, module);
            ModClipSamples samples = GetModClipSamples(modelRoot, ProceduralPartCopy.CacheName(prefab), clipName);
            if (samples == null || !samples.loops) return;
            ModClipGhostInfo info = BindModClip(samples, modelRoot, modelNode, cloneMap, materials);
            if (info == null) return;
            // The deploy would play one turn and stop on it; the loop owns the transforms now.
            deployable.transforms?.Clear();
            info.partPersistentId = persistentId;
            info.slot = NoModClipSlot;
            info.kind = ModClipKind.DeployLoop;
            info.seconds = info.returnSeconds = ResolveModPartClipSeconds(samples.seconds, row.speedField, 1f, module);
            clips.Add(info);
            ParsekLog.VerboseRateLimited("GhostVisual", $"mod-clip-loop-{partName}",
                string.Format(CultureInfo.InvariantCulture,
                    "    Mod clip '{0}' pid={1}: module={2} looping deploy clip='{3}' seconds={4:F2} transforms={5}",
                    partName, persistentId, row.moduleName, clipName, info.seconds, info.transforms.Count), 60.0);
        }

        /// <summary>Pure: whether a deploy leaves every transform where it was (true with none).</summary>
        internal static bool EveryMoveReturns(List<DeployableTransformState> transforms)
        {
            for (int i = 0; transforms != null && i < transforms.Count; i++)
            {
                DeployableTransformState m = transforms[i];
                if ((m.deployedPos - m.stowedPos).sqrMagnitude > PoseDeltaPositionSqrThreshold
                    || GhostPlaybackLogic.QuaternionAngleDeg(m.deployedRot, m.stowedRot) > LoopEndsRotationDeg
                    || (m.deployedScale - m.stowedScale).sqrMagnitude > PoseDeltaScaleSqrThreshold) return false;
            }
            return true;
        }

        /// <summary>How far apart the two ends of a loop's turn may be authored.</summary>
        private const float LoopEndsRotationDeg = 0.5f;

        /// <summary>A clip no recorded slot plays: it follows the deploy events.</summary>
        private const int NoModClipSlot = -1;

        /// <summary>
        /// Pure over the snapshot: whether a part with <see cref="ModPartModuleRow.hiddenObjects"/>
        /// starts without them: not deployed, and no shroud of it jettisoned. The module decides so
        /// once, when the vessel loads.
        /// </summary>
        internal static bool StartsWithStowedObjectsHidden(ConfigNode partNode, ModPartModuleRow row)
        {
            if (partNode == null || row.hiddenObjects == null) return false;
            ConfigNode[] modules = partNode.GetNodes("MODULE");
            for (int m = 0; m < modules.Length; m++)
            {
                string name = modules[m].GetValue("name");
                string field = name == row.moduleName ? row.stateField : name == "ModuleJettison" ? "isJettisoned" : null;
                if (field != null && string.Equals(modules[m].GetValue(field), "True", StringComparison.OrdinalIgnoreCase))
                    return false;
            }
            return true;
        }

        private static void BindModPartStowedObjects(
            ConfigNode partNode, Transform modelRoot, Transform modelNode, Dictionary<Transform, Transform> cloneMap,
            uint persistentId, string partName, DeployableGhostInfo deployable, ModPartModuleRow row)
        {
            if (deployable == null || row.hiddenObjects == null) return;
            var objects = new List<Transform>();
            for (int i = 0; i < row.hiddenObjects.Length; i++)
            {
                Transform t = ResolveModPartTransform(row.hiddenObjects[i], modelRoot, modelNode, cloneMap, out _);
                if (t != null) objects.Add(t);
            }
            if (objects.Count == 0)
            {
                LogModPartMiss(partName, persistentId, row.moduleName, "none of the objects it hides are on the model");
                return;
            }
            bool hidden = StartsWithStowedObjectsHidden(partNode, row);
            deployable.stowedObjects = objects;
            deployable.stowedObjectsHidden = deployable.spawnStowedObjectsHidden = hidden;
            if (hidden) SetModPartTransformsActive(objects, false);
            ParsekLog.VerboseRateLimited("GhostVisual", $"mod-stowed-{partName}",
                $"    Mod stowed objects '{partName}' pid={persistentId}: {objects.Count} hidden={hidden}", 60.0);
        }

        /// <summary>
        /// On a part with several deploy modules, the colours of each start-marked one's clip join
        /// that clip's own info: a base module's light clip moves nothing and is all colour.
        /// </summary>
        private static void AppendClipColorsPerModule(
            Part prefab, Transform modelRoot, Transform modelNode, Dictionary<Transform, Transform> cloneMap,
            HashSet<Material> ownedMaterials, DeployableGhostInfo deployable, string partKey)
        {
            List<DeployClipModule> modules = CollectSeveralDeployModules(prefab);
            for (int i = 0; modules != null && i < modules.Count; i++)
            {
                if (modules[i].row == null || !modules[i].row.startMarked || modules[i].oneWay) continue;
                DeployableGhostInfo clip = GhostPlaybackLogic.SelectDeployableClip(deployable, modules[i].moduleIndex);
                if (clip == null) continue;
                AppendModPartDeployColors(
                    GetModClipSamples(modelRoot, partKey, modules[i].animationName),
                    modelRoot, modelNode, cloneMap, ownedMaterials, clip, default(DeployClipSpan));
            }
        }

        /// <summary>The colours a start-marked deploy clip animates, written with its pose.</summary>
        private static void AppendModPartDeployColors(
            ModClipSamples samples, Transform modelRoot, Transform modelNode,
            Dictionary<Transform, Transform> cloneMap, HashSet<Material> ownedMaterials, DeployableGhostInfo deployable,
            DeployClipSpan span)
        {
            Renderer[] renderers = null;
            for (int i = 0; samples != null && i < samples.colors.Count; i++)
            {
                ModClipTrack track = samples.colors[i];
                Color stowed = track.colors[0], deployed = track.colors[track.colors.Length - 1];
                if (!IsAnimatedColor(stowed, deployed)) continue;
                Material material = OwnModClipMaterial(track, modelRoot, modelNode, cloneMap, ownedMaterials, ref renderers);
                if (material == null) continue;
                if (deployable.colors == null) deployable.colors = new List<DeployableColorState>();
                deployable.colors.Add(new DeployableColorState
                {
                    material = material, property = track.property, stowed = stowed, deployed = deployed, span = span,
                });
            }
        }

        /// <summary>The clip's samples on this ghost's own transforms and materials; null when none resolve.</summary>
        private static ModClipGhostInfo BindModClip(
            ModClipSamples samples, Transform modelRoot, Transform modelNode,
            Dictionary<Transform, Transform> cloneMap, HashSet<Material> ownedMaterials)
        {
            var info = new ModClipGhostInfo();
            Transform[] model = modelRoot.GetComponentsInChildren<Transform>(true);
            for (int i = 0; i < samples.transforms.Count; i++)
            {
                ModClipTrack track = samples.transforms[i];
                if (track.index >= model.Length) continue;
                Transform ghost = ResolveGhostTransformForPrefabTransform(model[track.index], modelRoot, modelNode, cloneMap);
                if (ghost == null) continue;
                info.transforms.Add(new ModClipTransform
                {
                    t = ghost, samples = track.poses, rest = new ConverterLoopPose
                    {
                        pos = ghost.localPosition, rot = ghost.localRotation, scale = ghost.localScale,
                    },
                });
            }
            Renderer[] renderers = null;
            for (int i = 0; i < samples.colors.Count; i++)
            {
                ModClipTrack track = samples.colors[i];
                Material material = OwnModClipMaterial(track, modelRoot, modelNode, cloneMap, ownedMaterials, ref renderers);
                if (material == null) continue;
                info.colors.Add(new ModClipColor
                {
                    material = material, property = track.property, samples = track.colors,
                    rest = material.GetColor(track.property),
                });
            }
            return info.transforms.Count > 0 || info.colors.Count > 0 ? info : null;
        }

        /// <summary>The ghost's material a colour track writes, made its own on the first ask.</summary>
        private static Material OwnModClipMaterial(
            ModClipTrack track, Transform modelRoot, Transform modelNode, Dictionary<Transform, Transform> cloneMap,
            HashSet<Material> ownedMaterials, ref Renderer[] modelRenderers)
        {
            if (modelRenderers == null) modelRenderers = modelRoot.GetComponentsInChildren<Renderer>(true);
            if (track.index >= modelRenderers.Length) return null;
            Renderer ghost = ResolveGhostRenderer(modelRenderers[track.index], modelRoot, modelNode, cloneMap);
            Material[] slots = ghost != null ? ghost.sharedMaterials : null;
            if (slots == null || track.slot >= slots.Length || slots[track.slot] == null
                || !slots[track.slot].HasProperty(track.property)) return null;
            if (!ownedMaterials.Contains(slots[track.slot]))
            {
                slots[track.slot] = GhostAssetOwner.CopyMaterial(slots[track.slot], ghost);
                ownedMaterials.Add(slots[track.slot]);
                ghost.sharedMaterials = slots;
            }
            return slots[track.slot];
        }

        private static ModClipSamples GetModClipSamples(Transform modelRoot, string partKey, string clipName)
        {
            if (string.IsNullOrEmpty(clipName)) return null;
            string key = partKey + "|" + clipName;
            if (modClipSampleCache.TryGetValue(key, out ModClipSamples cached)) return cached;
            ModClipSamples samples = SampleModClip(modelRoot, partKey, clipName);
            modClipSampleCache[key] = samples;
            return samples;
        }

        /// <summary>
        /// Samples a clip on a temporary copy of the model and keeps the transforms and colours that
        /// move anywhere in it: a hammer blow and a scan both end where they start.
        /// </summary>
        private static ModClipSamples SampleModClip(Transform modelRoot, string partKey, string clipName)
        {
            GameObject copy = UnityEngine.Object.Instantiate(modelRoot.gameObject);
            try
            {
                var animations = new List<Animation>();
                var states = new List<AnimationState>();
                bool loops = false;
                foreach (Animation animation in copy.GetComponentsInChildren<Animation>(true))
                {
                    AnimationState state = animation[clipName];
                    if (state == null) continue;
                    StopOtherClips(animation);
                    state.enabled = true;
                    state.speed = 0f;
                    state.weight = 1f;
                    loops |= state.wrapMode == WrapMode.Loop
                        || (state.wrapMode == WrapMode.Default && animation.wrapMode == WrapMode.Loop);
                    // A looping clip reads its end as its start.
                    state.wrapMode = WrapMode.ClampForever;
                    animations.Add(animation);
                    states.Add(state);
                }
                if (states.Count == 0)
                {
                    ParsekLog.Verbose("GhostVisual", $"  ModClip '{partKey}': clip '{clipName}' not found on the model");
                    return null;
                }

                var result = new ModClipSamples { seconds = Math.Max(states[0].length, 0.1f), loops = loops };
                int count = ResolveModClipSampleCount(result.seconds);
                Transform[] transforms = copy.GetComponentsInChildren<Transform>(true);
                Renderer[] renderers = copy.GetComponentsInChildren<Renderer>(true);
                Light[] lights = copy.GetComponentsInChildren<Light>(true);
                float[] dim = null;
                var poses = new (Vector3 pos, Quaternion rot, Vector3 scale)[count][];
                var colors = new Dictionary<string, (Color block, Color material, int r, int slot, string prop)>[count];
                for (int s = 0; s < count; s++)
                {
                    SampleAt(animations, states, s / (float)(count - 1));
                    poses[s] = CaptureLocalPoses(transforms);
                    colors[s] = ReadRendererColors(renderers);
                    if (s == 0) dim = Array.ConvertAll(lights, light => light.intensity);
                }

                for (int l = 0; l < lights.Length; l++)
                    if (Math.Abs(lights[l].intensity - dim[l]) > 1e-3f) result.lights[l] = lights[l].intensity;

                for (int t = 0; t < transforms.Length; t++)
                {
                    bool moves = false;
                    for (int s = 1; s < count && !moves; s++)
                        moves = (poses[s][t].pos - poses[0][t].pos).sqrMagnitude > 1e-8f
                            || Quaternion.Angle(poses[s][t].rot, poses[0][t].rot) > 0.05f
                            || (poses[s][t].scale - poses[0][t].scale).sqrMagnitude > 1e-8f;
                    if (!moves) continue;
                    var track = new ModClipTrack { index = t, poses = new ConverterLoopPose[count] };
                    for (int s = 0; s < count; s++)
                        track.poses[s] = new ConverterLoopPose
                        {
                            pos = poses[s][t].pos, rot = poses[s][t].rot, scale = poses[s][t].scale,
                        };
                    result.transforms.Add(track);
                }

                foreach (var kv in colors[0])
                {
                    bool inBlock = false, inMaterial = false, everywhere = true;
                    for (int s = 1; s < count && everywhere; s++)
                    {
                        everywhere = colors[s].TryGetValue(kv.Key, out var at);
                        inBlock |= everywhere && IsAnimatedColor(kv.Value.block, at.block);
                        inMaterial |= everywhere && IsAnimatedColor(kv.Value.material, at.material);
                    }
                    if (!everywhere || (!inBlock && !inMaterial)) continue;
                    var track = new ModClipTrack
                    {
                        index = kv.Value.r, slot = kv.Value.slot, property = kv.Value.prop, colors = new Color[count],
                    };
                    for (int s = 0; s < count; s++)
                        track.colors[s] = inBlock ? colors[s][kv.Key].block : colors[s][kv.Key].material;
                    result.colors.Add(track);
                }
                ParsekLog.Verbose("GhostVisual", string.Format(CultureInfo.InvariantCulture,
                    "  ModClip '{0}': clip '{1}' {2:F2}s, {3} samples, moves {4} transform(s), {5} colour(s), {6} light(s)",
                    partKey, clipName, result.seconds, count, result.transforms.Count, result.colors.Count,
                    result.lights.Count));
                return result;
            }
            finally
            {
                UnityEngine.Object.DestroyImmediate(copy);
            }
        }

        /// <summary>
        /// A light row's own lamps (<see cref="ModLampRow"/>): the glowing objects switch as a colour
        /// changer's do, and the lights fade like a stock lamp's.
        /// </summary>
        private static void AppendModPartLamps(
            Part prefab, Transform modelRoot, Transform modelNode, Dictionary<Transform, Transform> cloneMap,
            uint persistentId, string partName, ref List<ColorChangerGhostInfo> infos, ref LightGhostInfo lightInfo)
        {
            if (!TryFindModPartModule(prefab, ModPartStateFamily.Light, out _, out ModPartModuleRow row)
                || row.lamps == null) return;
            var materials = new List<ColorChangerMaterialState>();
            var lights = new List<Light>();
            for (int l = 0; l < row.lamps.Length; l++)
            {
                ModLampRow lamp = row.lamps[l];
                Transform glow = ResolveModPartTransform(lamp.glowTransform, modelRoot, modelNode, cloneMap, out _);
                Renderer renderer = glow != null ? glow.GetComponent<Renderer>() : null;
                Material[] slots = renderer != null ? renderer.sharedMaterials : null;
                if (slots != null && slots.Length > 0 && slots[0] != null && slots[0].HasProperty(row.shaderProperty))
                {
                    slots[0] = GhostAssetOwner.CopyMaterial(slots[0], renderer);
                    slots[0].SetColor(row.shaderProperty, Color.black);
                    renderer.sharedMaterials = slots;
                    materials.Add(new ColorChangerMaterialState
                    {
                        material = slots[0], offColor = Color.black, onColor = new Color(lamp.glowR, lamp.glowG, lamp.glowB),
                    });
                }
                Transform ghost = ResolveModPartTransform(
                    lamp.lightTransform, modelRoot, modelNode, cloneMap, out Transform source);
                Light authored = source != null ? source.GetComponent<Light>() : null;
                if (authored == null || ghost == null) continue;
                Light light = ghost.gameObject.AddComponent<Light>();
                light.type = authored.type;
                light.color = authored.color;
                light.intensity = ModuleLightSettledIntensity;
                light.range = authored.range;
                light.spotAngle = authored.spotAngle;
                light.cullingMask = authored.cullingMask;
                light.shadows = LightShadows.None;
                light.enabled = false;
                lights.Add(light);
            }
            if (materials.Count < row.lamps.Length || lights.Count < row.lamps.Length)
                LogModPartMiss(partName, persistentId, row.moduleName,
                    $"of {row.lamps.Length} lamps, glows={materials.Count} lights={lights.Count}");
            if (materials.Count > 0)
            {
                if (infos == null) infos = new List<ColorChangerGhostInfo>();
                infos.Add(new ColorChangerGhostInfo
                {
                    partPersistentId = persistentId, shaderProperty = row.shaderProperty,
                    isCabinLight = true, materials = materials,
                });
            }
            if (lights.Count == 0 || lightInfo != null) return;
            lightInfo = new LightGhostInfo
            {
                partPersistentId = persistentId, lights = lights,
                stockDriven = lights.ConvertAll(_ => true),
                onIntensities = lights.ConvertAll(_ => ModuleLightSettledIntensity),
                // The module's own fade is 30 frames.
                brightenSpeed = 2f, dimSpeed = 2f, animationDim = true,
            };
            ParsekLog.VerboseRateLimited("GhostVisual", $"mod-lamps-{partName}",
                $"    Mod lamps '{partName}' pid={persistentId}: glows={materials.Count} lights={lights.Count}", 60.0);
        }
    }
}
