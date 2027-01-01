using System;
using System.Collections.Generic;
using System.Globalization;
using UnityEngine;

namespace Parsek
{
    /// <summary>The ghost's side of <see cref="ModPoseRow"/>: which transform moves, between what, how fast.
    /// Nothing on a part without such a module.</summary>
    internal static partial class GhostVisualBuilder
    {
        private static void BuildModPartPoses(
            Part prefab, ConfigNode partNode, Transform modelRoot, Transform modelNode,
            Dictionary<Transform, Transform> cloneMap, uint persistentId, string partName, GhostPartScaleResult partSize,
            ref SynthesizedMotionGhostInfos synth)
        {
            List<string> names = ModPartModulePoll.ModuleNames(prefab);
            List<ModPoseGhostInfo> poses = null;
            for (int m = 0; m < names.Count; m++)
            {
                if (!ModPartModuleTable.TryGetRow(names[m], ModPartStateFamily.Pose, out ModPartModuleRow row)) continue;
                PartModule module = prefab.Modules[m];
                int first = ModPartPoses.FirstOrdinal(names, m);
                if (Array.Exists(row.poses, p => p.kind == ModPoseKind.ClipPair))
                {
                    AddClipPairs(row, first, modelRoot, modelNode, cloneMap, persistentId, partName,
                        ProceduralPartCopy.CacheName(prefab), ref poses);
                    continue;
                }
                ConfigNode saved = FindModuleNode(partNode, names[m], CountNamed(names, names[m], m));
                for (int i = 0; i < row.poses.Length; i++)
                {
                    ModPoseRow pose = row.poses[i];
                    if (pose.kind == ModPoseKind.ClipSpeed || !ModPartPoses.HasPose(pose, module)) continue;
                    bool left = StandsOnTheLeft(pose, module, saved, partNode);
                    string missing;
                    ModPoseGhostInfo info = pose.kind == ModPoseKind.Balloon
                        ? BindKerBalloon(module, saved, modelRoot, modelNode, cloneMap, out missing)
                        : pose.kind == ModPoseKind.Bubble
                        ? BindSupercavity(pose, module, saved, partNode, prefab, persistentId, partName,
                            modelRoot, modelNode, cloneMap, partSize, out missing)
                        : pose.kind == ModPoseKind.Effect
                        ? BindModPoseEffect(pose, module, prefab, persistentId, partName,
                            modelRoot, modelNode, cloneMap, partSize, out missing)
                        : pose.kind == ModPoseKind.LimitClip
                        ? BindModPoseClip(pose, module, prefab, modelRoot, modelNode, cloneMap, out missing)
                        : pose.kind == ModPoseKind.LabArm
                        ? BindLabArm(prefab, modelRoot, modelNode, cloneMap, out missing)
                        : pose.IsChoice
                        ? BindModPoseChoice(pose, prefab, module, partNode, modelRoot, modelNode, cloneMap, out missing)
                        : BindModPose(pose, module, saved, left, prefab, modelRoot, modelNode, cloneMap, out missing);
                    if (info == null)
                    {
                        LogModPartMiss(partName, persistentId, row.moduleName,
                            $"no {(pose.kind == ModPoseKind.LimitClip || pose.kind == ModPoseKind.LabArm ? "clip" : "transform")} '{missing}'");
                        continue;
                    }
                    if (info.limitClip != null && i + 1 < row.poses.Length && row.poses[i + 1].kind == ModPoseKind.ClipSpeed)
                        info.speedOrdinal = first + i + 1;
                    if (pose.steerField != null)
                    {
                        info.steerRange = Math.Max(ModPartPoses.ParseTarget(saved?.GetValue(pose.steerField))
                            ?? ModPartPoses.ParseTarget(ModPartMember.ReadText(module, pose.steerField)) ?? 0f, 0f);
                        info.ignorePitch = IsTrueText(saved?.GetValue("ignorePitch"));
                        info.ignoreYaw = IsTrueText(saved?.GetValue("ignoreYaw"));
                        info.ignoreRoll = IsTrueText(saved?.GetValue("ignoreRoll"));
                    }
                    info.partPersistentId = persistentId;
                    info.ordinal = first + i;
                    if (pose.IsChoice)
                        GhostPlaybackLogic.SetModPoseSpawn(info, info.defaultTarget = 
                            (saved != null ? ModPartPoses.ReadSaved(pose, saved) : null)
                            ?? (pose.onlyWhileFlag != null && !ModPartPoses.ReadFlag(module, pose.onlyWhileFlag)
                                ? 0f : DefaultChoice(pose, module)));
                    if (poses == null) poses = new List<ModPoseGhostInfo>();
                    poses.Add(info);
                    ControlSurfaceGhostInfo steering = BuildModSteering(pose, module, saved, info);
                    if (steering != null)
                    {
                        if (synth == null) synth = new SynthesizedMotionGhostInfos();
                        if (synth.controlSurfaces == null) synth.controlSurfaces = new List<ControlSurfaceGhostInfo>();
                        steering.moduleIndex = m;
                        synth.controlSurfaces.Add(steering);
                    }
                    ParsekLog.VerboseRateLimited("GhostVisual", $"mod-pose-{partName}-{info.ordinal}-{left}",
                        string.Format(CultureInfo.InvariantCulture,
                            "    Mod pose '{0}' pid={1}: module={2} pose={3} {4} moves '{5}' at {6:F2}/s left={7}",
                            partName, persistentId, row.moduleName, info.ordinal, pose.kind,
                            pose.IsChoice ? ModPartMember.ReadText(module, pose.transformField) : info.transform.name,
                            info.unitsPerSecond, left), 60.0);
                }
            }
            if (poses == null) return;
            if (synth == null) synth = new SynthesizedMotionGhostInfos();
            synth.modPoses = poses;
        }

        /// <summary>The poses of a module that holds its clips in pairs. A pair the model lacks a clip of is left
        /// out whole, with one line.</summary>
        private static void AddClipPairs(
            ModPartModuleRow row, int first, Transform modelRoot, Transform modelNode,
            Dictionary<Transform, Transform> cloneMap, uint persistentId, string partName, string partKey,
            ref List<ModPoseGhostInfo> poses)
        {
            var infos = new ModPoseGhostInfo[row.poses.Length];
            for (int i = 0; i < infos.Length; i++)
            {
                ModPoseRow pose = row.poses[i];
                ModClipSamples samples = GetModClipSamples(modelRoot, partKey, pose.clipName);
                ModClipGhostInfo clip = samples == null ? null
                    : BindModClip(samples, modelRoot, modelNode, cloneMap, new HashSet<Material>());
                if (clip == null)
                {
                    LogModPartMiss(partName, persistentId, row.moduleName, $"clip '{pose.clipName}' moves nothing");
                    continue;
                }
                infos[i] = new ModPoseGhostInfo
                {
                    partPersistentId = persistentId, ordinal = first + i, clip = clip.transforms, writtenValue = 0.0,
                    unitsPerSecond = pose.rate, backUnitsPerSecond = pose.backRate > 0f ? pose.backRate : double.NaN,
                    clipRest = pose.restValue / pose.clipFrames, clipPerUnit = 1.0 / pose.clipFrames,
                };
            }
            for (int i = 0; i < infos.Length; i++)
            {
                ModPoseGhostInfo info = infos[i], partner = infos[row.poses[i].partner];
                if (info == null || partner == null) continue;
                info.partner = partner;
                if (i < row.poses[i].partner) JoinClipPair(info, partner);
                if (poses == null) poses = new List<ModPoseGhostInfo>();
                poses.Add(info);
                ParsekLog.VerboseRateLimited("GhostVisual", $"mod-pose-{partName}-{info.ordinal}",
                    string.Format(CultureInfo.InvariantCulture,
                        "    Mod pose '{0}' pid={1}: module={2} pose={3} {4} clip='{5}' moves {6} transform(s) at {7:F0}/s",
                        partName, persistentId, row.moduleName, info.ordinal, row.poses[i].kind, row.poses[i].clipName,
                        info.clip.Count, info.unitsPerSecond), 60.0);
            }
        }

        /// <summary>
        /// Pure: gives the two clips of a pair the same transforms in the same order. One that only one of them
        /// moves stands, in the other, where the first has it at the rest of both.
        /// </summary>
        internal static void JoinClipPair(ModPoseGhostInfo a, ModPoseGhostInfo b)
        {
            var from = new List<ModClipTransform>(b.clip);
            var joined = new List<ModClipTransform>();
            foreach (ModClipTransform m in a.clip)
            {
                int at = from.FindIndex(x => ReferenceEquals(x.t, m.t));
                joined.Add(at >= 0 ? from[at] : Standing(m, a));
                if (at >= 0) from.RemoveAt(at);
            }
            foreach (ModClipTransform m in from)
            {
                a.clip.Add(Standing(m, b));
                joined.Add(m);
            }
            b.clip = joined;
        }

        private static ModClipTransform Standing(ModClipTransform m, ModPoseGhostInfo mover) => new ModClipTransform
        {
            t = m.t, rest = m.rest, samples = new[]
            {
                GhostPlaybackLogic.ModClipPoseAt(m.samples, GhostPlaybackLogic.ModPoseClipPosition(mover, 0.0)),
            },
        };

        private static int CountNamed(List<string> names, string name, int before)
        {
            int count = 0;
            for (int i = 0; i < before; i++)
                if (names[i] == name) count++;
            return count;
        }

        /// <summary>
        /// Pure over the snapshot: whether the pose is of a part on the ship's left. The module works it out
        /// on its first frame in flight and saves it; a part saved before that is placed as it would place it,
        /// by where its own right points on the ship.
        /// </summary>
        internal static bool StandsOnTheLeft(ModPoseRow pose, object module, ConfigNode saved, ConfigNode partNode)
        {
            if (pose.leftFlag == null) return false;
            if (pose.leftKnownFlag == null)
                return IsTrueText(saved?.GetValue(pose.leftFlag) ?? ModPartMember.ReadText(module, pose.leftFlag));
            if (IsTrueText(saved?.GetValue(pose.leftKnownFlag))) return IsTrueText(saved.GetValue(pose.leftFlag));
            if (pose.leftGate != null && !ModPartPoses.ReadFlag(module, pose.leftGate)) return false;
            return TryParseQuaternion(GetPartRotationRaw(partNode), out Quaternion rotation)
                && TrajectoryMath.PureRotateVector(rotation, new Vector3(1f, 0f, 0f)).x < -0.01f;
        }

        /// <summary>The particles of the EFFECTS group the module's config names; null when it has none.</summary>
        private static ModPoseGhostInfo BindModPoseEffect(
            ModPoseRow pose, PartModule module, Part prefab, uint persistentId, string partName, Transform modelRoot,
            Transform modelNode, Dictionary<Transform, Transform> cloneMap, GhostPartScaleResult partSize, out string missing)
        {
            missing = ModPartMember.ReadText(module, pose.transformField);
            RcsGhostInfo effect = BuildEffectGroup(
                prefab, missing, persistentId, partName, modelRoot, modelNode, cloneMap, partSize);
            return effect == null ? null : new ModPoseGhostInfo { effect = effect };
        }

        /// <summary>A pose that is a place in one of the model's clips; null when the model lacks the clip
        /// or it moves nothing.</summary>
        private static ModPoseGhostInfo BindModPoseClip(
            ModPoseRow pose, object module, Part prefab, Transform modelRoot, Transform modelNode,
            Dictionary<Transform, Transform> cloneMap, out string missing)
        {
            string name = missing = ModPartMember.ReadText(module, pose.transformField);
            ModClipSamples samples = GetModClipSamples(modelRoot, ProceduralPartCopy.CacheName(prefab), name);
            ModClipGhostInfo clip = samples == null ? null
                : BindModClip(samples, modelRoot, modelNode, cloneMap, new HashSet<Material>());
            if (clip == null || clip.transforms.Count == 0) return null;
            // Held: the clip's own start is a pose too, and not the model's rest.
            clip.kind = ModClipKind.Held;
            var info = new ModPoseGhostInfo { limitClip = clip, transform = clip.transforms[0].t };
            ResolveModPoseClipScale(
                pose, module, samples.seconds, out info.clipFull, out info.unitsPerSpeed, out info.unitsPerSecond);
            info.spawnUnitsPerSecond = info.unitsPerSecond;
            info.maxValue = info.clipFull;
            info.minValue = 0.0;
            return info;
        }

        /// <summary>A lab's robot arm; null when the model lacks one of its clips or a clip moves nothing.</summary>
        private static ModPoseGhostInfo BindLabArm(
            Part prefab, Transform modelRoot, Transform modelNode, Dictionary<Transform, Transform> cloneMap, out string missing)
        {
            missing = null;
            int count = MepLabArm.Clips.Length;
            var info = new ModPoseGhostInfo { armClips = new ModClipGhostInfo[count], armSeconds = new double[count] };
            for (int c = 0; c < count; c++)
            {
                missing = MepLabArm.Clips[c];
                ModClipSamples samples = GetModClipSamples(modelRoot, ProceduralPartCopy.CacheName(prefab), missing);
                ModClipGhostInfo clip = samples == null ? null
                    : BindModClip(samples, modelRoot, modelNode, cloneMap, new HashSet<Material>());
                if (clip == null || clip.transforms.Count == 0) return null;
                clip.kind = ModClipKind.Held;
                info.armClips[c] = clip;
                info.armSeconds[c] = samples.seconds;
            }
            info.transform = info.armClips[1].transforms[0].t;
            return info;
        }

        /// <summary>Pure over the module: the target that means a clip's end, and the target units a second
        /// for each unit of the module's speed and at its full speed.</summary>
        internal static void ResolveModPoseClipScale(
            ModPoseRow pose, object module, float clipSeconds,
            out double full, out double unitsPerSpeed, out double atFullSpeed)
        {
            full = 100.0;
            double fullSpeed = 100.0;
            if (ModPartPoses.ReadFlag(module, pose.unitsFlag))
            {
                if (ModPartMember.TryReadFloat(module, pose.fullField, out float limit) && limit > 0f) full = limit;
                if (ModPartMember.TryReadFloat(module, pose.fullSpeedField, out float speed) && speed > 0f) fullSpeed = speed;
            }
            atFullSpeed = clipSeconds > 0f ? ResolveModPoseRate(pose, module) * full / clipSeconds : 0.0;
            unitsPerSpeed = atFullSpeed / fullSpeed;
        }

        private static ModPoseGhostInfo BindModPose(
            ModPoseRow pose, object module, ConfigNode saved, bool left, Part prefab, Transform modelRoot,
            Transform modelNode, Dictionary<Transform, Transform> cloneMap, out string missing)
        {
            if (pose.kind == ModPoseKind.ShowFrom)
                return BindShownObjects(pose, prefab, modelRoot, modelNode, cloneMap, out missing);
            string name = ModPartMember.ReadText(module, pose.transformField);
            missing = name;
            Transform ghost = ResolveModPartTransform(name, modelRoot, modelNode, cloneMap, out Transform source);
            if (ghost == null) return null;
            var info = new ModPoseGhostInfo
            {
                transform = ghost, round = pose.round, inMetres = pose.kind == ModPoseKind.Shift,
                slides = pose.kind == ModPoseKind.Slide || pose.kind == ModPoseKind.Shift,
            };
            info.unitsPerSecond = ResolveModPoseRate(pose, module, saved);
            if (info.inMetres)
            {
                if (!ModPartMember.TryReadVector(module, pose.axisField, out Vector3 along)) along = new Vector3(0f, 1f, 0f);
                Vector3 metre = source.TransformDirection(along * pose.sign);
                info.fromPosition = source.localPosition;
                info.toPosition = info.fromPosition
                    + (source.parent != null ? source.parent.InverseTransformVector(metre) : metre);
                return info;
            }
            if (!info.slides)
            {
                if (!ModPartMember.TryReadVector(module, pose.axisField, out Vector3 axis))
                    axis = pose.aboutY ? new Vector3(0f, 1f, 0f) : new Vector3(1f, 0f, 0f);
                bool round = left || pose.roundWhenXPointsBack && Vector3.Dot(source.right, prefab.transform.right) <= 0f;
                info.anglesPerDegree = axis * ((round ? -pose.sign : pose.sign) * ModPoseShare(pose, module));
                if (pose.kind == ModPoseKind.Turn) info.before = source.localRotation;
                if (pose.kind == ModPoseKind.TurnInParent) info.after = source.localRotation;
                if (ModPartMember.TryReadRange(module, pose.rangeField, out Vector2 range))
                {
                    info.minValue = range.x;
                    info.maxValue = range.y;
                }
                Transform rest = pose.restField == null ? null
                    : FindNamedModelTransform(modelRoot, ModPartMember.ReadText(module, pose.restField));
                if (pose.kind == ModPoseKind.Dish)
                {
                    info.anglesPerDegree = new Vector3(0f, 1f, 0f);
                    info.restRotation = source.localRotation;
                    info.followSeconds = TrackingDish.FollowSeconds;
                    info.before = TrackingDish.Base(source.localRotation, rest != null ? rest.localRotation : (Quaternion?)null,
                        TrackingDish.IsLimited(pose.limitField, module));
                    info.jumpsAtRest = !TrackingDish.IsRest(info.before, source.localRotation);
                }
                else if (rest != null) info.baseAngles = rest.localRotation.eulerAngles;
                return info;
            }

            string fromField = pose.fromField, toField = pose.toField;
            if (left && pose.leftTransformField != null)
            {
                Transform other = ResolveModPartTransform(
                    ModPartMember.ReadText(module, pose.leftTransformField), modelRoot, modelNode, cloneMap, out _);
                if (other != null)
                {
                    info.transform = other;
                    fromField = pose.leftFromField;
                    toField = pose.leftToField;
                }
            }
            missing = ModPartMember.ReadText(module, fromField);
            Transform from = FindNamedModelTransform(modelRoot, missing);
            if (from == null) return null;
            missing = ModPartMember.ReadText(module, toField);
            Transform to = FindNamedModelTransform(modelRoot, missing);
            if (to == null) return null;
            info.fromPosition = from.localPosition;
            info.toPosition = to.localPosition;
            info.fromRotation = from.localRotation;
            info.toRotation = to.localRotation;
            info.slideTurns = ModPartPoses.ReadFlag(module, pose.turnsFlag);
            return info;
        }

        /// <summary>The objects a ShowFrom brings into sight, those the ghost has; null when it has none.</summary>
        private static ModPoseGhostInfo BindShownObjects(
            ModPoseRow pose, Part prefab, Transform modelRoot, Transform modelNode,
            Dictionary<Transform, Transform> cloneMap, out string missing)
        {
            missing = null;
            var info = new ModPoseGhostInfo { unitsPerSecond = pose.rate, shownFrom = new List<KeyValuePair<GameObject, float>>() };
            for (int m = 0; m < prefab.Modules.Count; m++)
            {
                PartModule module = prefab.Modules[m];
                if (module == null || module.moduleName != pose.showModule) continue;
                string name = ModPartMember.ReadText(module, pose.showObject);
                Transform t = ResolveModPartTransform(name, modelRoot, modelNode, cloneMap, out _);
                if (t == null || !ModPartMember.TryReadFloat(module, pose.showFrom, out float from))
                {
                    missing = (missing == null ? "" : missing + ",") + name;
                    continue;
                }
                if (info.transform == null) info.transform = t;
                info.shownFrom.Add(new KeyValuePair<GameObject, float>(t.gameObject, from));
            }
            return info.shownFrom.Count > 0 ? info : null;
        }

        /// <summary>What a Show, Label, Clip or Emit pose works on; null when the model has none of it.</summary>
        private static ModPoseGhostInfo BindModPoseChoice(
            ModPoseRow pose, Part prefab, PartModule module, ConfigNode partNode, Transform modelRoot, Transform modelNode,
            Dictionary<Transform, Transform> cloneMap, out string missing)
        {
            missing = ModPartMember.ReadText(module, pose.transformField);
            var info = new ModPoseGhostInfo();
            switch (pose.kind)
            {
                case ModPoseKind.Show:
                    List<List<string>> names = ModPartPoses.ModuleGroups(pose, module);
                    if (pose.firstMatch && !pose.oneGroup)
                        names.RemoveAll(group => !group.Exists(name => FindNamedModelTransform(modelRoot, name) != null));
                    info.groups = new List<Transform>[names.Count];
                    int found = 0;
                    for (int g = 0; g < names.Count; g++)
                    {
                        info.groups[g] = GhostTransformsNamed(names[g], modelRoot, modelNode, cloneMap, !pose.firstMatch);
                        found += info.groups[g].Count;
                    }
                    return found > 0 ? info : null;
                case ModPoseKind.Label:
                    missing = ModPartModuleTable.KerbetrotterTextureShift;
                    info.labels = BindLabels(ModPartMember.ReadText(module, pose.groupField), prefab.partInfo?.partConfig,
                        modelRoot, modelNode, cloneMap);
                    return info.labels.Count > 0 ? info : null;
                case ModPoseKind.Emit:
                    missing = "particle emitter";
                    info.emitters = CloneModelEmitters(modelRoot, modelNode, cloneMap);
                    return info.emitters.Count > 0 ? info : null;
                default:
                    ModClipSamples samples = GetModClipSamples(modelRoot, ProceduralPartCopy.CacheName(prefab), missing);
                    info.heldClip = samples == null ? null
                        : BindModClip(samples, modelRoot, modelNode, cloneMap, new HashSet<Material>());
                    if (info.heldClip == null) return null;
                    info.unitsPerSecond = ResolveModPoseRate(pose, module) / Math.Max(samples.seconds, 0.01f);
                    info.foldedValue = ModPartMember.TryReadFloat(module, pose.foldedField, out float folded) ? folded : 0f;
                    info.startsFolded = ModPartPoses.IsDeployFolded(partNode);
                    return info;
            }
        }

        /// <summary>The ghost's copies of a part model's particle emitters, off.</summary>
        private static List<KspEmitterRef> CloneModelEmitters(
            Transform modelRoot, Transform modelNode, Dictionary<Transform, Transform> cloneMap)
        {
            var emitters = new List<KspEmitterRef>();
            foreach (KSPParticleEmitter source in modelRoot.GetComponentsInChildren<KSPParticleEmitter>(true))
            {
                GameObject copy = UnityEngine.Object.Instantiate(source.gameObject,
                    source.transform == modelRoot ? modelNode
                        : MirrorTransformChain(source.transform, modelRoot, modelNode, cloneMap), false);
                copy.transform.localPosition = Vector3.zero;
                copy.transform.localRotation = Quaternion.identity;
                copy.transform.localScale = Vector3.one;
                StripKspFxControllers(copy, emitters);
                foreach (ParticleSystem system in copy.GetComponentsInChildren<ParticleSystem>(true))
                {
                    ParticleSystem.MainModule main = system.main;
                    main.playOnAwake = false;
                    main.prewarm = false;
                    // The emitter makes the particles; the system's own emission would add blank ones.
                    ParticleSystem.EmissionModule emission = system.emission;
                    emission.enabled = false;
                    system.Stop(true, ParticleSystemStopBehavior.StopEmittingAndClear);
                }
                copy.SetActive(true);
            }
            foreach (KspEmitterRef emitter in emitters) emitter.emitter.enabled = true;
            return emitters;
        }

        /// <summary>The target of a part whose snapshot names none: the config's, or its first contents.</summary>
        private static float DefaultChoice(ModPoseRow pose, PartModule module)
            => pose.ReadTarget(ModPartMember.ReadText(module, pose.targetField))
                ?? (pose.kind == ModPoseKind.Label
                    ? pose.ReadTarget(FirstNodeId(ModPartMember.ReadText(module, pose.transformField))) : null) ?? 0f;

        private static string FirstNodeId(string nodeName)
        {
            ConfigNode[] nodes = string.IsNullOrEmpty(nodeName) ? null : GameDatabase.Instance.GetConfigNodes(nodeName);
            return nodes != null && nodes.Length > 0 ? nodes[0].GetValue("ID") : null;
        }

        private static List<Transform> GhostTransformsNamed(
            List<string> names, Transform modelRoot, Transform modelNode, Dictionary<Transform, Transform> cloneMap,
            bool everyMatch = true)
        {
            var result = new List<Transform>();
            foreach (string name in names)
                foreach (Transform source in SwitchedTransforms(modelRoot, name, everyMatch))
                {
                    Transform ghost = ResolveGhostTransformForPrefabTransform(source, modelRoot, modelNode, cloneMap);
                    if (ghost != null) result.Add(ghost);
                }
            return result;
        }

        /// <summary>The surfaces whose texture follows the contents switch of the same group, each with a first
        /// material of its own.</summary>
        private static List<ModPoseLabel> BindLabels(
            string group, ConfigNode partConfig, Transform modelRoot, Transform modelNode,
            Dictionary<Transform, Transform> cloneMap)
        {
            var labels = new List<ModPoseLabel>();
            foreach (ModPoseLabelRule rule in ModPartPoses.LabelRules(partConfig, group))
                foreach (Transform ghost in GhostTransformsNamed(rule.names, modelRoot, modelNode, cloneMap))
                {
                    Renderer renderer = ghost.GetComponent<Renderer>();
                    Material[] slots = renderer != null ? renderer.sharedMaterials : null;
                    if (slots == null || slots.Length == 0 || slots[0] == null || !slots[0].HasProperty(rule.property)) continue;
                    slots[0] = GhostAssetOwner.CopyMaterial(slots[0], renderer);
                    renderer.sharedMaterials = slots;
                    labels.Add(new ModPoseLabel { renderer = renderer, property = rule.property, offsets = rule.offsets });
                }
            return labels;
        }

        private static Transform FindNamedModelTransform(Transform modelRoot, string name)
            => string.IsNullOrEmpty(name) ? null : FindTransformRecursive(modelRoot, name);

        /// <summary>Pure over the module: the share of its target a transform turns by.</summary>
        internal static float ModPoseShare(ModPoseRow pose, object module)
            => pose.shareField != null && ModPartMember.TryReadFloat(module, pose.shareField, out float share) ? share : 1f;

        /// <summary>A number the player sets per part: from the saved part, else the module's own.</summary>
        private static bool TryReadSaved(ConfigNode saved, object module, string field, out float value)
        {
            float? read = field == null ? null : ModPartPoses.ParseTarget(saved?.GetValue(field));
            value = read ?? 0f;
            return read.HasValue || field != null && ModPartMember.TryReadFloat(module, field, out value);
        }

        /// <summary>Pure over the module and its saved node: the steering of a mod's control surface, driven
        /// like a stock one's; null when the row has none or the part steers with nothing.</summary>
        internal static ControlSurfaceGhostInfo BuildModSteering(
            ModPoseRow pose, object module, ConfigNode saved, ModPoseGhostInfo flap)
        {
            if (!TryReadSaved(saved, module, pose.steerRangeField, out float range)) return null;
            range = Math.Abs(range * ModPoseShare(pose, module));
            bool Ignores(string field) => !TryReadSaved(saved, module, field, out float share) || Math.Abs(share) < 0.01f;
            var steering = new ControlSurfaceGhostInfo
            {
                partPersistentId = flap.partPersistentId, rangeDegrees = range, flap = flap,
                ignorePitch = Ignores(pose.steerPitchField), ignoreYaw = Ignores(pose.steerYawField),
                ignoreRoll = Ignores(pose.steerRollField),
            };
            if (range < 0.01f || steering.ignorePitch && steering.ignoreYaw && steering.ignoreRoll) return null;
            steering.surfaceTransforms.Add(flap.transform);
            steering.neutralRotations.Add(flap.before);
            return steering;
        }

        /// <summary>Pure over the module and its saved node (null: the module alone): how fast the pose
        /// moves, in degrees or shares of its way a second.</summary>
        internal static double ResolveModPoseRate(ModPoseRow pose, object module, ConfigNode saved = null)
        {
            double rate = pose.rate;
            if (pose.reachField != null)
            {
                bool other = TryReadSaved(saved, module, pose.otherReachFlag, out float on) ? on != 0f
                    : ModPartPoses.ReadFlag(module, pose.otherReachFlag);
                return TryReadSaved(saved, module, pose.reachField, out float reach) && reach != 0f
                    && ModPartMember.TryReadFloat(module, other ? pose.otherReachSecondsField : pose.reachSecondsField,
                        out float seconds) && seconds > 0f ? Math.Abs(reach) / seconds : rate;
            }
            if (TryReadSaved(saved, module, pose.rateField, out float factor) && factor > 0f)
                rate *= factor;
            return rate;
        }
    }
}
