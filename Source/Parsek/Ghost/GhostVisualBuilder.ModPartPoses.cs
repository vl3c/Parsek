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
            Dictionary<Transform, Transform> cloneMap, uint persistentId, string partName,
            ref SynthesizedMotionGhostInfos synth)
        {
            List<string> names = ModPartModulePoll.ModuleNames(prefab);
            List<ModPoseGhostInfo> poses = null;
            for (int m = 0; m < names.Count; m++)
            {
                if (!ModPartModuleTable.TryGetRow(names[m], ModPartStateFamily.Pose, out ModPartModuleRow row)) continue;
                PartModule module = prefab.Modules[m];
                int first = ModPartPoses.FirstOrdinal(names, m);
                ConfigNode saved = FindModuleNode(partNode, names[m], CountNamed(names, names[m], m));
                for (int i = 0; i < row.poses.Length; i++)
                {
                    ModPoseRow pose = row.poses[i];
                    if (!ModPartPoses.HasPose(pose, module)) continue;
                    bool left = StandsOnTheLeft(pose, module, saved, partNode);
                    ModPoseGhostInfo info = pose.IsChoice
                        ? BindModPoseChoice(pose, prefab, module, partNode, modelRoot, modelNode, cloneMap, out string missing)
                        : BindModPose(pose, module, left, modelRoot, modelNode, cloneMap, out missing);
                    if (info == null)
                    {
                        LogModPartMiss(partName, persistentId, row.moduleName, $"no transform '{missing}'");
                        continue;
                    }
                    info.partPersistentId = persistentId;
                    info.ordinal = first + i;
                    if (pose.IsChoice)
                        GhostPlaybackLogic.SetModPoseSpawn(info, info.defaultTarget = pose.ReadTarget(
                            saved?.GetValue(pose.targetField)) ?? DefaultChoice(pose, module));
                    if (poses == null) poses = new List<ModPoseGhostInfo>();
                    poses.Add(info);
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
            if (IsTrueText(saved?.GetValue(pose.leftKnownFlag))) return IsTrueText(saved.GetValue(pose.leftFlag));
            if (pose.leftGate != null && !ModPartPoses.ReadFlag(module, pose.leftGate)) return false;
            return TryParseQuaternion(GetPartRotationRaw(partNode), out Quaternion rotation)
                && TrajectoryMath.PureRotateVector(rotation, new Vector3(1f, 0f, 0f)).x < -0.01f;
        }

        private static ModPoseGhostInfo BindModPose(
            ModPoseRow pose, object module, bool left, Transform modelRoot, Transform modelNode,
            Dictionary<Transform, Transform> cloneMap, out string missing)
        {
            string name = ModPartMember.ReadText(module, pose.transformField);
            missing = name;
            Transform ghost = ResolveModPartTransform(name, modelRoot, modelNode, cloneMap, out Transform source);
            if (ghost == null) return null;
            var info = new ModPoseGhostInfo { transform = ghost, slides = pose.kind == ModPoseKind.Slide };
            info.unitsPerSecond = ResolveModPoseRate(pose, module);
            if (!info.slides)
            {
                if (!ModPartMember.TryReadVector(module, pose.axisField, out Vector3 axis)) axis = new Vector3(1f, 0f, 0f);
                info.anglesPerDegree = axis * (left ? -pose.sign : pose.sign);
                if (pose.kind == ModPoseKind.Turn) info.before = source.localRotation;
                Transform rest = pose.restField == null ? null
                    : FindNamedModelTransform(modelRoot, ModPartMember.ReadText(module, pose.restField));
                if (rest != null) info.baseAngles = rest.localRotation.eulerAngles;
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

        /// <summary>What a Show, Label or Clip pose works on; null when the model has none of it.</summary>
        private static ModPoseGhostInfo BindModPoseChoice(
            ModPoseRow pose, Part prefab, PartModule module, ConfigNode partNode, Transform modelRoot, Transform modelNode,
            Dictionary<Transform, Transform> cloneMap, out string missing)
        {
            missing = ModPartMember.ReadText(module, pose.transformField);
            var info = new ModPoseGhostInfo();
            switch (pose.kind)
            {
                case ModPoseKind.Show:
                    List<List<string>> names = ModPartPoses.GroupNames(pose, missing);
                    info.groups = new List<Transform>[names.Count];
                    int found = 0;
                    for (int g = 0; g < names.Count; g++)
                    {
                        info.groups[g] = GhostTransformsNamed(names[g], modelRoot, modelNode, cloneMap);
                        found += info.groups[g].Count;
                    }
                    return found > 0 ? info : null;
                case ModPoseKind.Label:
                    missing = ModPartModuleTable.KerbetrotterTextureShift;
                    info.labels = BindLabels(ModPartMember.ReadText(module, pose.groupField), prefab.partInfo?.partConfig,
                        modelRoot, modelNode, cloneMap);
                    return info.labels.Count > 0 ? info : null;
                default:
                    ModClipSamples samples = GetModClipSamples(modelRoot, ProceduralPartCopy.CacheName(prefab), missing);
                    info.clip = samples == null ? null
                        : BindModClip(samples, modelRoot, modelNode, cloneMap, new HashSet<Material>());
                    if (info.clip == null) return null;
                    info.unitsPerSecond = ResolveModPoseRate(pose, module) / Math.Max(samples.seconds, 0.01f);
                    info.foldedValue = ModPartMember.TryReadFloat(module, pose.foldedField, out float folded) ? folded : 0f;
                    info.startsFolded = ModPartPoses.IsDeployFolded(partNode);
                    return info;
            }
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
            List<string> names, Transform modelRoot, Transform modelNode, Dictionary<Transform, Transform> cloneMap)
        {
            var result = new List<Transform>();
            foreach (string name in names)
                foreach (Transform source in SwitchedTransforms(modelRoot, name, true))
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

        /// <summary>Pure over the module: how fast the pose moves, in degrees or shares of its way a second.</summary>
        internal static double ResolveModPoseRate(ModPoseRow pose, object module)
        {
            double rate = pose.rate;
            if (pose.rateField != null && ModPartMember.TryReadFloat(module, pose.rateField, out float factor) && factor > 0f)
                rate *= factor;
            return rate;
        }
    }
}
