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
                    ModPoseGhostInfo info = BindModPose(
                        pose, module, left, prefab, modelRoot, modelNode, cloneMap, out string missing);
                    if (info == null)
                    {
                        LogModPartMiss(partName, persistentId, row.moduleName, $"no transform '{missing}'");
                        continue;
                    }
                    info.partPersistentId = persistentId;
                    info.ordinal = first + i;
                    if (poses == null) poses = new List<ModPoseGhostInfo>();
                    poses.Add(info);
                    ParsekLog.VerboseRateLimited("GhostVisual", $"mod-pose-{partName}-{info.ordinal}-{left}",
                        string.Format(CultureInfo.InvariantCulture,
                            "    Mod pose '{0}' pid={1}: module={2} pose={3} {4} moves '{5}' at {6:F2}/s left={7}",
                            partName, persistentId, row.moduleName, info.ordinal, pose.kind,
                            info.transform.name, info.unitsPerSecond, left), 60.0);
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
            ModPoseRow pose, object module, bool left, Part prefab, Transform modelRoot, Transform modelNode,
            Dictionary<Transform, Transform> cloneMap, out string missing)
        {
            if (pose.kind == ModPoseKind.Show)
                return BindShownObjects(pose, prefab, modelRoot, modelNode, cloneMap, out missing);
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

        /// <summary>The objects a Show brings into sight, those the ghost has; null when it has none.</summary>
        private static ModPoseGhostInfo BindShownObjects(
            ModPoseRow pose, Part prefab, Transform modelRoot, Transform modelNode,
            Dictionary<Transform, Transform> cloneMap, out string missing)
        {
            missing = null;
            var info = new ModPoseGhostInfo { unitsPerSecond = pose.rate, shown = new List<KeyValuePair<GameObject, float>>() };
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
                info.shown.Add(new KeyValuePair<GameObject, float>(t.gameObject, from));
            }
            return info.shown.Count > 0 ? info : null;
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
