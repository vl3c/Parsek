using System.Collections.Generic;
using System.Globalization;
using UnityEngine;
using UnityEngine.Rendering;

namespace Parsek
{
    /// <summary>One animation clip the live part holds at a fixed rest time.</summary>
    internal struct AnimationRestCandidate
    {
        public string moduleName;
        public string animationName;
        public float restNormalizedTime;
    }

    internal static partial class GhostVisualBuilder
    {
        private struct AnimatedColorSample
        {
            public int rendererIndex;
            public int slot;
            public string property;
            public Color cold;
            public Color medium;
            public Color hot;
            public Color rest;
        }

        private sealed class AnimationRestSample
        {
            public bool found;
            public bool movesTransforms;
            public List<AnimatedColorSample> colors = new List<AnimatedColorSample>();
            public List<AnimatedLightSample> lights = new List<AnimatedLightSample>();
            public List<KeyValuePair<int, bool>> activeStates = new List<KeyValuePair<int, bool>>();
        }

        // partKey|anim|rest -> the clip's material / active-state values at rest. Prefab-derived,
        // cleared with the other animation caches in ClearAnimateHeatCache.
        private static readonly Dictionary<string, AnimationRestSample> animationRestSampleCache =
            new Dictionary<string, AnimationRestSample>();

        internal const string AnimationRestModuleAnimateThrottle = "FXModuleAnimateThrottle";
        internal const string AnimationRestModuleAnimateGeneric = "ModuleAnimateGeneric";
        internal const string AnimationRestModuleAnimationGroup = "ModuleAnimationGroup";
        internal const string AnimationRestModuleDeployable = "ModuleDeployablePart";

        /// <summary>The stock deployables, which hold their clip at 1 while EXTENDED and at 0 while
        /// RETRACTED (ModuleDeployablePart, decompiled). Sterling Systems' fixed antennas use one
        /// whose clip only lights the dish.</summary>
        private static bool IsDeployableName(string name)
            => name == AnimationRestModuleDeployable || name == "ModuleDeployableAntenna"
                || name == "ModuleDeployableSolarPanel" || name == "ModuleDeployableRadiator";

        /// <summary>
        /// The clips a live part holds at a known rest time (KSP 1.12.5, decompiled):
        /// FXModuleAnimateThrottle samples its clip at the engine's level, 0 with the engine
        /// off; ModuleAnimateGeneric's OnStart sets <c>normalizedTime = animTime</c> (persisted,
        /// default 0, matched to the snapshot module by declaration order and clamped to
        /// [0, 1]); ModuleAnimationGroup holds its deploy clip at 1 while <c>isDeployed</c>, else 0.
        /// A clip named twice is listed once (first module wins).
        /// </summary>
        internal static List<AnimationRestCandidate> CollectAnimationRestCandidates(
            ConfigNode prefabPartConfig, ConfigNode snapshotPartNode)
        {
            var result = new List<AnimationRestCandidate>();
            if (prefabPartConfig == null) return result;
            ConfigNode[] modules = prefabPartConfig.GetNodes("MODULE");
            if (modules == null) return result;

            var snapshotGeneric = new List<ConfigNode>();
            ConfigNode snapshotGroup = null, snapshotDeployable = null;
            ConfigNode[] snapshotModules = snapshotPartNode?.GetNodes("MODULE");
            if (snapshotModules != null)
            {
                for (int i = 0; i < snapshotModules.Length; i++)
                    if (PartStateSeeder.IsAnimateGenericName(snapshotModules[i]?.GetValue("name")))
                        snapshotGeneric.Add(snapshotModules[i]);
                    else if (snapshotGroup == null && snapshotModules[i]?.GetValue("name") == AnimationRestModuleAnimationGroup)
                        snapshotGroup = snapshotModules[i];
                    else if (snapshotDeployable == null && IsDeployableName(snapshotModules[i]?.GetValue("name")))
                        snapshotDeployable = snapshotModules[i];
            }

            var seen = new HashSet<string>();
            int genericIndex = 0;
            bool group = false, deployable = false;
            for (int m = 0; m < modules.Length; m++)
            {
                if (modules[m] == null) continue;
                string name = modules[m].GetValue("name");
                if (PartStateSeeder.IsAnimateGenericName(name)) name = AnimationRestModuleAnimateGeneric;
                float rest;
                if (name == AnimationRestModuleAnimateThrottle)
                {
                    rest = 0f;
                }
                else if (name == AnimationRestModuleAnimateGeneric)
                {
                    ConfigNode snapshot = genericIndex < snapshotGeneric.Count ? snapshotGeneric[genericIndex] : null;
                    genericIndex++;
                    rest = ResolveAnimateGenericRestTime(snapshot?.GetValue("animTime"));
                }
                else if (name == AnimationRestModuleAnimationGroup)
                {
                    // The ghost has one animation group state, the first module's.
                    if (group) continue;
                    group = true;
                    rest = bool.TryParse(snapshotGroup?.GetValue("isDeployed")?.Trim(), out bool on) && on ? 1f : 0f;
                }
                else if (IsDeployableName(name))
                {
                    if (deployable) continue;
                    deployable = true;
                    name = AnimationRestModuleDeployable;
                    rest = snapshotDeployable?.GetValue("deployState")?.Trim() == "EXTENDED" ? 1f : 0f;
                }
                else
                {
                    continue;
                }

                string anim = modules[m].GetValue(
                    name == AnimationRestModuleAnimationGroup ? "deployAnimationName" : "animationName");
                if (string.IsNullOrEmpty(anim) || !seen.Add(anim)) continue;
                result.Add(new AnimationRestCandidate
                {
                    moduleName = name,
                    animationName = anim,
                    restNormalizedTime = rest,
                });
            }
            return result;
        }

        /// <summary>The persisted animTime clamped to [0, 1]; missing or unparsable is 0.</summary>
        internal static float ResolveAnimateGenericRestTime(string animTime)
        {
            if (string.IsNullOrEmpty(animTime)
                || !float.TryParse(animTime, NumberStyles.Float, CultureInfo.InvariantCulture, out float t)
                || float.IsNaN(t))
                return 0f;
            return t < 0f ? 0f : (t > 1f ? 1f : t);
        }

        /// <summary>
        /// A colour the clip animates: it differs between the clip's two ends. A property the
        /// clip holds constant, or does not touch, reads the same at both ends and is skipped.
        /// </summary>
        internal static bool IsAnimatedColor(Color atStart, Color atEnd)
        {
            const float eps = 1e-4f;
            return System.Math.Abs(atStart.r - atEnd.r) > eps || System.Math.Abs(atStart.g - atEnd.g) > eps
                || System.Math.Abs(atStart.b - atEnd.b) > eps || System.Math.Abs(atStart.a - atEnd.a) > eps;
        }

        /// <summary>
        /// Writes the rest state of the part's material / active-state animation clips onto the
        /// ghost, once, at build time. A clip that moves NO transform between its two ends
        /// (ionEngine 'colorAnimation', ReStock SurfaceScanner 'screenon') is applied whole. A clip
        /// that moves transforms belongs to the deployable / heat pose sampling, which stays the
        /// only pose authority, so nothing here ever writes a transform; its colours are written
        /// only where the ghost's deploy info plays that very clip (<see cref="FindPoseClipInfo"/>:
        /// a folding lamp whose clip also darkens the lens), and they join it. The values are read on a
        /// temporary prefab clone and written as plain material colours (a clone per drawn
        /// material, reused when another ghost info already owns it), never as a property block,
        /// so later material writes by the heat, light and colour-changer drivers still show.
        /// A (material, property) a colour changer or light lens / flare drives is left to it.
        /// For the FXModuleAnimateThrottle clip that is also the part's heat animation, each
        /// animated colour joins the heat info (cold / medium / hot = the clip at 0 / 0.5 / 1),
        /// so its cold baseline is the clip's; a running engine's glow is
        /// <see cref="BuildNozzleGlows"/>'s.
        /// </summary>
        internal static void ApplyAnimationRestStates(
            Part prefab, ConfigNode partNode, Transform modelRoot, Transform ghostModelNode,
            Dictionary<Transform, Transform> cloneMap, string heatAnimName,
            ref HeatGhostInfo heatInfo, LightGhostInfo lightInfo,
            List<ColorChangerGhostInfo> colorChangerInfos, uint persistentId, string partName,
            string deployAnimateGenericAnimName, ref DeployableGhostInfo deployableInfo)
        {
            if (prefab == null || modelRoot == null || ghostModelNode == null || cloneMap == null)
                return;
            List<AnimationRestCandidate> candidates =
                CollectAnimationRestCandidates(prefab.partInfo?.partConfig, partNode);
            if (candidates.Count == 0) return;

            string partKey = ProceduralPartCopy.CacheName(prefab);
            Renderer[] modelRenderers = null;
            Transform[] modelTransforms = null;
            var owned = CollectPartOwnedMaterialProperties(heatInfo, lightInfo, colorChangerInfos);
            var ownedMaterials = new HashSet<Material>(owned.Keys);

            int applied = 0, skippedMovesTransforms = 0, skippedNoClip = 0;
            int colorsWritten = 0, colorsLeftToOwner = 0, activeWritten = 0, heatStates = 0;
            int deployColors = 0, deployLamps = 0, poseClips = 0;
            bool besideBay = deployableInfo?.clips != null && deployableInfo.clips.Exists(d => d.cargoBay);
            List<DeployClipModule> several = (string.IsNullOrEmpty(deployAnimateGenericAnimName) && !besideBay)
                || (deployableInfo != null && deployableInfo.clips == null)
                ? null : CollectSeveralDeployModules(prefab);
            for (int c = 0; c < candidates.Count; c++)
            {
                AnimationRestCandidate candidate = candidates[c];
                AnimationRestSample sample = GetAnimationRestSample(
                    prefab, modelRoot, partKey, candidate.animationName, candidate.restNormalizedTime);
                if (sample == null || !sample.found)
                {
                    skippedNoClip++;
                    continue;
                }
                DeployableGhostInfo poseClip = null;
                AnimationRestSample atStop = null;
                if (sample.movesTransforms)
                {
                    poseClip = sample.colors.Count + sample.lights.Count == 0 ? null
                        : FindPoseClipInfo(deployableInfo, candidate.moduleName, candidate.animationName);
                    if (poseClip == null)
                    {
                        skippedMovesTransforms++;
                        continue;
                    }
                    poseClips++;
                    // The same colours in the same order: only the rest time differs.
                    if (poseClip.poseClipStop.HasValue)
                        atStop = GetAnimationRestSample(prefab, modelRoot, partKey, candidate.animationName,
                            poseClip.poseClipStop.Value);
                }
                applied++;

                if (modelRenderers == null)
                {
                    modelRenderers = modelRoot.GetComponentsInChildren<Renderer>(true);
                    modelTransforms = modelRoot.GetComponentsInChildren<Transform>(true);
                }

                if (sample.lights.Count > 0 && atStop == null
                    && candidate.moduleName == AnimationRestModuleAnimateGeneric)
                    deployLamps += AttachDeployClipLamps(prefab, sample.lights, candidate.animationName,
                        poseClip, several, deployAnimateGenericAnimName, modelRoot, ghostModelNode, cloneMap,
                        persistentId, partName, ref deployableInfo);

                bool feedsHeat = candidate.moduleName == AnimationRestModuleAnimateThrottle
                    && candidate.animationName == heatAnimName;
                bool feedsDeploy = IsAnimateGenericDeployColorClip(
                    candidate.moduleName, candidate.animationName, deployAnimateGenericAnimName);
                // With several deploy modules each colour clip follows its own module.
                DeployableGhostInfo colorClip = poseClip;
                if (poseClip != null)
                    feedsDeploy = true;
                else if (several != null)
                    feedsDeploy = candidate.moduleName == AnimationRestModuleAnimateGeneric && sample.colors.Count > 0
                        && (colorClip = ResolveColorClipInfo(prefab, several, candidate.animationName,
                            persistentId, partName, ref deployableInfo)) != null;
                // An animation group's clip that moves nothing (a reactor's lamps): its event starts it.
                bool groupColors = candidate.moduleName == AnimationRestModuleAnimationGroup && deployableInfo == null;
                // A deployable's clip that moves nothing: its info, if any, only holds the break subtree.
                bool deployableColors = candidate.moduleName == AnimationRestModuleDeployable
                    && sample.colors.Count > 0
                    && (deployableInfo == null
                        || (deployableInfo.clips == null && deployableInfo.transforms.Count == 0));
                feedsDeploy |= groupColors || deployableColors;
                for (int i = 0; i < sample.colors.Count; i++)
                {
                    AnimatedColorSample s = sample.colors[i];
                    if (s.rendererIndex >= modelRenderers.Length) continue;
                    Renderer ghostRenderer = ResolveGhostRenderer(modelRenderers[s.rendererIndex], modelRoot,
                        ghostModelNode, cloneMap);
                    if (ghostRenderer == null) continue;
                    Material[] slots = ghostRenderer.sharedMaterials;
                    if (slots == null || s.slot >= slots.Length || slots[s.slot] == null) continue;
                    Material material = slots[s.slot];
                    if (!material.HasProperty(s.property)) continue;
                    if (owned.TryGetValue(material, out HashSet<string> props) && props.Contains(s.property))
                    {
                        colorsLeftToOwner++;
                        continue;
                    }
                    if (!ownedMaterials.Contains(material))
                    {
                        material = GhostAssetOwner.CopyMaterial(material, ghostRenderer);
                        ownedMaterials.Add(material);
                        slots[s.slot] = material;
                        ghostRenderer.materials = slots;
                    }
                    material.SetColor(s.property, s.rest);
                    colorsWritten++;

                    if (feedsDeploy)
                    {
                        if (deployableInfo == null)
                        {
                            deployableInfo = groupColors
                                ? new DeployableGhostInfo
                                {
                                    partPersistentId = persistentId,
                                    transforms = new List<DeployableTransformState>(),
                                    clipLengthSeconds = ResolveDeployableClipSeconds(
                                        ClipLengthKey(partKey, candidate.animationName)),
                                }
                                : CreateColorOnlyDeployableInfo(
                                    persistentId, partName, ResolveDeployableClipSeconds(partKey),
                                    deployableColors ? "DeployableColor" : "AnimateGenericColor");
                        }
                        else if (deployableColors && deployableInfo.colors == null)
                            StampEndMarkedDeployMotion(
                                deployableInfo, partName, persistentId, "DeployableColor", 1f, 1f, 1f);
                        DeployableGhostInfo owner = colorClip ?? deployableInfo;
                        if (owner.colors == null)
                            owner.colors = new List<DeployableColorState>();
                        // Stock ModuleAnimateGeneric: stowed is animTime 0, deployed animTime 1.
                        owner.colors.Add(new DeployableColorState
                        {
                            material = material,
                            property = s.property,
                            stowed = s.cold,
                            deployed = atStop != null && i < atStop.colors.Count ? atStop.colors[i].rest : s.hot,
                            clipEnd = s.hot,
                        });
                        deployColors++;
                    }

                    if (feedsHeat)
                    {
                        if (heatInfo == null)
                            heatInfo = new HeatGhostInfo { partPersistentId = persistentId };
                        if (heatInfo.materialStates == null)
                            heatInfo.materialStates = new List<HeatMaterialState>();
                        heatInfo.materialStates.Add(new HeatMaterialState
                        {
                            material = material,
                            colorProperty = s.property,
                            coldColor = s.cold,
                            mediumColor = s.medium,
                            hotColor = s.hot,
                        });
                        heatStates++;
                    }
                }

                for (int i = 0; poseClip == null && i < sample.activeStates.Count; i++)
                {
                    int index = sample.activeStates[i].Key;
                    if (index >= modelTransforms.Length) continue;
                    Transform ghost = modelTransforms[index] == modelRoot
                        ? ghostModelNode
                        : (cloneMap.TryGetValue(modelTransforms[index], out Transform t) ? t : null);
                    if (ghost == null) continue;
                    ghost.gameObject.SetActive(sample.activeStates[i].Value);
                    activeWritten++;
                }
            }

            ParsekLog.VerboseRateLimited("GhostVisual", $"anim-rest-{partName}",
                $"Animation rest state '{partName}' pid={persistentId}: candidates={candidates.Count} " +
                $"applied={applied} skippedMovesTransforms={skippedMovesTransforms} " +
                $"skippedNoClip={skippedNoClip} colorsWritten={colorsWritten} " +
                $"colorsLeftToOwner={colorsLeftToOwner} activeWritten={activeWritten} " +
                $"heatStates={heatStates} deployColors={deployColors} deployLamps={deployLamps} poseClips={poseClips}", 60.0);
        }

        /// <summary>
        /// Pure: the deploy info that poses the ghost by this very clip, so the colours the clip
        /// animates can move with the pose; null when none does (the clip belongs to a heat, bay or
        /// surface family), and for a clip stock stops at start, whose part shows the model's own
        /// colours until the clip first plays (<see cref="DeployableGhostInfo.startPoses"/>).
        /// </summary>
        internal static DeployableGhostInfo FindPoseClipInfo(
            DeployableGhostInfo info, string moduleName, string animationName)
        {
            if (info == null || string.IsNullOrEmpty(animationName)
                || (moduleName != AnimationRestModuleAnimateGeneric && moduleName != AnimationRestModuleAnimationGroup))
                return null;
            int count = info.clips?.Count ?? 1;
            for (int i = 0; i < count; i++)
            {
                DeployableGhostInfo clip = info.clips != null ? info.clips[i] : info;
                if (string.Equals(clip.poseClip, animationName, System.StringComparison.Ordinal))
                    return clip.startPoses == null ? clip : null;
            }
            return null;
        }

        /// <summary>
        /// The deployable info of a part whose standalone ModuleAnimateGeneric or stock deployable
        /// clip only animates colours. Both families' recorder events mark the END of stock's motion
        /// (PollAnimateGeneric, PollDeployables, speed 1), so the info is end-marked like the pose families and the
        /// colour plays over [event - clip, event] instead of starting at the event.
        /// </summary>
        internal static DeployableGhostInfo CreateColorOnlyDeployableInfo(
            uint persistentId, string partName, float clipSeconds, string family = "AnimateGenericColor")
        {
            var info = new DeployableGhostInfo
            {
                partPersistentId = persistentId,
                transforms = new List<DeployableTransformState>(),
                clipLengthSeconds = clipSeconds,
            };
            StampEndMarkedDeployMotion(info, partName, persistentId, family, 1f, 1f, 1f);
            return info;
        }

        /// <summary>
        /// Pure: whether a colour-only rest clip is the part's standalone ModuleAnimateGeneric
        /// deploy clip, so its colours follow the deploy events instead of staying at rest
        /// (ReStock's SurfaceScanner 'screenon': the recorder records DeployableExtended when the
        /// screen is switched on, and the clip moves no transform).
        /// </summary>
        internal static bool IsAnimateGenericDeployColorClip(
            string moduleName, string animationName, string deployAnimateGenericAnimName)
        {
            return !string.IsNullOrEmpty(deployAnimateGenericAnimName)
                && moduleName == AnimationRestModuleAnimateGeneric
                && animationName == deployAnimateGenericAnimName;
        }

        private static Renderer ResolveGhostRenderer(Renderer modelRenderer, Transform modelRoot,
            Transform ghostModelNode, Dictionary<Transform, Transform> cloneMap)
        {
            if (modelRenderer == null) return null;
            Transform ghost = modelRenderer.transform == modelRoot
                ? ghostModelNode
                : (cloneMap.TryGetValue(modelRenderer.transform, out Transform t) ? t : null);
            return ghost != null ? ghost.GetComponent<Renderer>() : null;
        }

        private static Dictionary<Material, HashSet<string>> CollectPartOwnedMaterialProperties(
            HeatGhostInfo heatInfo, LightGhostInfo lightInfo, List<ColorChangerGhostInfo> colorChangerInfos)
        {
            var owned = new Dictionary<Material, HashSet<string>>();
            void Add(Material m, string property)
            {
                if (m == null) return;
                if (!owned.TryGetValue(m, out HashSet<string> set))
                {
                    set = new HashSet<string>();
                    owned[m] = set;
                }
                if (property != null) set.Add(property);
            }

            if (heatInfo?.materialStates != null)
                for (int i = 0; i < heatInfo.materialStates.Count; i++)
                    Add(heatInfo.materialStates[i].material, null);
            if (lightInfo?.lensMaterials != null)
                for (int i = 0; i < lightInfo.lensMaterials.Count; i++)
                    Add(lightInfo.lensMaterials[i], "_EmissiveColor");
            if (lightInfo?.flareMaterials != null)
                for (int i = 0; i < lightInfo.flareMaterials.Count; i++)
                    Add(lightInfo.flareMaterials[i], "_TintColor");
            if (colorChangerInfos != null)
            {
                for (int c = 0; c < colorChangerInfos.Count; c++)
                {
                    ColorChangerGhostInfo info = colorChangerInfos[c];
                    if (info?.materials == null) continue;
                    for (int i = 0; i < info.materials.Count; i++)
                        Add(info.materials[i].material, info.shaderProperty);
                }
            }
            return owned;
        }

        /// <summary>
        /// Whether a clip on the part's model moves any transform between its two ends: true or
        /// false when the clip is found, null when the part has no model or no such clip.
        /// Shares the rest-state sample (and its cache) the ghost builder reads.
        /// </summary>
        internal static bool? ClipMovesTransforms(Part prefab, string animName)
        {
            if (prefab == null || string.IsNullOrEmpty(animName)) return null;
            Transform modelRoot = FindModelRoot(prefab);
            if (modelRoot == null) return null;
            string partKey = ProceduralPartCopy.CacheName(prefab);
            AnimationRestSample sample = GetAnimationRestSample(prefab, modelRoot, partKey, animName, 0f);
            if (sample == null || !sample.found) return null;
            return sample.movesTransforms;
        }

        private static AnimationRestSample GetAnimationRestSample(
            Part prefab, Transform modelRoot, string partKey, string animName, float restTime)
        {
            string key = partKey + "|" + animName + "|"
                + restTime.ToString("R", CultureInfo.InvariantCulture);
            if (animationRestSampleCache.TryGetValue(key, out AnimationRestSample cached))
                return cached;
            AnimationRestSample sample = SampleAnimationRestState(modelRoot, animName, restTime, partKey);
            animationRestSampleCache[key] = sample;
            return sample;
        }

        private static AnimationRestSample SampleAnimationRestState(
            Transform modelRoot, string animName, float restTime, string partKey)
        {
            var sample = new AnimationRestSample();
            GameObject tempClone = Object.Instantiate(modelRoot.gameObject);
            try
            {
                var animations = new List<Animation>();
                var states = new List<AnimationState>();
                Animation[] all = tempClone.GetComponentsInChildren<Animation>(true);
                for (int i = 0; i < all.Length; i++)
                {
                    AnimationState state = all[i] != null ? all[i][animName] : null;
                    if (state == null) continue;
                    animations.Add(all[i]);
                    states.Add(state);
                }
                if (states.Count == 0)
                {
                    ParsekLog.Verbose("GhostVisual",
                        $"  AnimationRest '{partKey}': clip '{animName}' not found on the model");
                    return sample;
                }
                sample.found = true;

                Transform[] transforms = tempClone.GetComponentsInChildren<Transform>(true);
                Renderer[] renderers = tempClone.GetComponentsInChildren<Renderer>(true);
                Light[] lights = tempClone.GetComponentsInChildren<Light>(true);
                var defaultActive = new bool[transforms.Length];
                for (int i = 0; i < transforms.Length; i++)
                    defaultActive[i] = transforms[i].gameObject.activeSelf;

                for (int i = 0; i < states.Count; i++)
                {
                    StopOtherClips(animations[i]);
                    states[i].enabled = true;
                    states[i].speed = 0f;
                    states[i].weight = 1f;
                }

                SampleAt(animations, states, 0f);
                var pose0 = CaptureLocalPoses(transforms);
                var colors0 = ReadRendererColors(renderers);
                var lights0 = ReadLightLevels(lights);
                SampleAt(animations, states, 1f);
                var pose1 = CaptureLocalPoses(transforms);
                var colors1 = ReadRendererColors(renderers);
                AddAnimatedLights(lights0, ReadLightLevels(lights), sample.lights);
                for (int i = 0; i < transforms.Length; i++)
                {
                    if ((pose0[i].pos - pose1[i].pos).sqrMagnitude > 0.0001f
                        || Quaternion.Angle(pose0[i].rot, pose1[i].rot) > 0.01f
                        || (pose0[i].scale - pose1[i].scale).sqrMagnitude > 0.0001f)
                    {
                        sample.movesTransforms = true;
                        break;
                    }
                }
                SampleAt(animations, states, 0.5f);
                var colorsMid = ReadRendererColors(renderers);
                SampleAt(animations, states, restTime);
                var colorsRest = ReadRendererColors(renderers);

                foreach (KeyValuePair<string, (Color block, Color material, int r, int slot, string prop)> kv in colors0)
                {
                    if (!colors1.TryGetValue(kv.Key, out var end)) continue;
                    if (!colorsMid.TryGetValue(kv.Key, out var mid)) continue;
                    if (!colorsRest.TryGetValue(kv.Key, out var rest)) continue;
                    bool fromBlock = IsAnimatedColor(kv.Value.block, end.block);
                    bool fromMaterial = IsAnimatedColor(kv.Value.material, end.material);
                    if (!fromBlock && !fromMaterial) continue;
                    sample.colors.Add(new AnimatedColorSample
                    {
                        rendererIndex = kv.Value.r,
                        slot = kv.Value.slot,
                        property = kv.Value.prop,
                        cold = fromBlock ? kv.Value.block : kv.Value.material,
                        medium = fromBlock ? mid.block : mid.material,
                        hot = fromBlock ? end.block : end.material,
                        rest = fromBlock ? rest.block : rest.material,
                    });
                }

                for (int i = 0; i < transforms.Length; i++)
                {
                    bool active = transforms[i].gameObject.activeSelf;
                    if (active != defaultActive[i])
                        sample.activeStates.Add(new KeyValuePair<int, bool>(i, active));
                }

                ParsekLog.Verbose("GhostVisual",
                    $"  AnimationRest '{partKey}': clip '{animName}' at t={restTime.ToString("0.###", CultureInfo.InvariantCulture)} " +
                    $"animates {sample.colors.Count} colour(s), {sample.lights.Count} light(s), {sample.activeStates.Count} active state(s)" +
                    (sample.movesTransforms ? "; moves transforms, left to the pose sampling" : ""));
            }
            finally
            {
                Object.DestroyImmediate(tempClone);
            }
            return sample;
        }

        /// <summary>
        /// A model whose Animation plays its default clip on start blends that clip into every
        /// sample of the copy (Airplane Plus's galaxy cockpit: its door clip holds the windows
        /// dark, so its light clip read half as bright). Call before enabling the clip to sample.
        /// </summary>
        private static void StopOtherClips(Animation animation)
        {
            if (animation != null) animation.Stop();
        }

        private static void SampleAt(List<Animation> animations, List<AnimationState> states, float t)
        {
            for (int i = 0; i < states.Count; i++)
            {
                states[i].normalizedTime = t;
                animations[i].Sample();
            }
        }

        private static (Vector3 pos, Quaternion rot, Vector3 scale)[] CaptureLocalPoses(Transform[] transforms)
        {
            var poses = new (Vector3, Quaternion, Vector3)[transforms.Length];
            for (int i = 0; i < transforms.Length; i++)
                poses[i] = (transforms[i].localPosition, transforms[i].localRotation, transforms[i].localScale);
            return poses;
        }

        /// <summary>
        /// Every Color shader property of every material slot, read both from the renderer's
        /// property block (where legacy animation writes material curves) and from the material
        /// itself (in case the clip instanced it), keyed renderer|slot|property.
        /// </summary>
        private static Dictionary<string, (Color block, Color material, int r, int slot, string prop)>
            ReadRendererColors(Renderer[] renderers)
        {
            var result = new Dictionary<string, (Color, Color, int, int, string)>();
            var block = new MaterialPropertyBlock();
            for (int r = 0; r < renderers.Length; r++)
            {
                Renderer renderer = renderers[r];
                if (renderer == null || renderer is ParticleSystemRenderer || renderer is TrailRenderer)
                    continue;
                block.Clear();
                renderer.GetPropertyBlock(block);
                Material[] materials = renderer.sharedMaterials;
                if (materials == null) continue;
                for (int s = 0; s < materials.Length; s++)
                {
                    Material material = materials[s];
                    if (material == null || material.shader == null) continue;
                    Shader shader = material.shader;
                    int count = shader.GetPropertyCount();
                    for (int p = 0; p < count; p++)
                    {
                        if (shader.GetPropertyType(p) != ShaderPropertyType.Color) continue;
                        string prop = shader.GetPropertyName(p);
                        result[r.ToString(CultureInfo.InvariantCulture) + "|" + s.ToString(CultureInfo.InvariantCulture) + "|" + prop] =
                            (block.isEmpty ? Color.clear : block.GetColor(prop), material.GetColor(prop), r, s, prop);
                    }
                }
            }
            return result;
        }
    }
}
