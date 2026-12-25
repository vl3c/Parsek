using System.Collections.Generic;
using UnityEngine;

namespace Parsek
{
    internal static partial class GhostVisualBuilder
    {
        internal const string ReStockConstraintsModuleName = "ModuleRestockConstraints";
        internal const string AdvancedLookAtModuleName = "ModuleAdvancedLookAtConstraint";

        /// <summary>One transform constraint as a part config declares it.</summary>
        internal struct TransformConstraintSpec
        {
            public GhostTransformConstraintKind kind;
            public string moverName;
            public string targetName;
            public bool isLocal;
            /// <summary>True when every transform named <see cref="moverName"/> moves (stock FindModelTransforms), false for the first only.</summary>
            public bool allMovers;
            /// <summary>Which of several transforms of the name is meant; 0 = the first.</summary>
            public int moverIndex;
            public int targetIndex;
            /// <summary>LookLocked: the axis the mover turns about (0 = X, 1 = Y, 2 = Z) and its offset.</summary>
            public int lockedAxis;
            public float lockedOffsetDegrees;
        }

        /// <summary>
        /// Every transform constraint of a part config, in module and node order (the order the
        /// live part's modules run them in LateUpdate). Stock FXModuleLookAtConstraint (KSP 1.12.5,
        /// decompiled <c>OnLoad</c>) reads only each CONSTRAINLOOKFX's targetName / rotatorsName; a
        /// pair missing either is dropped (stock's SetupObjects finds no target or mover). ReStock
        /// ModuleRestockConstraints (Restock.dll, decompiled <c>OnLoad</c>): every child node by
        /// name, CONSTRAINLOOKFX / LOOKATCONSTRAINT a look-at (rotatorsName, targetName),
        /// COPYROTATIONCONSTRAINT (rotatorsName, targetName, isLocal), COPYPOSITIONCONSTRAINT
        /// (moversName, targetName, isLocal); a node missing a name is dropped (ReStock's
        /// look-at throws and is never added, a copy with a missing transform never moves).
        /// Stock FXModuleConstrainPosition (decompiled <c>Track</c>): each CONSTRAINFX puts every
        /// transform named moversName at the world position (matchPosition) and in the world rotation
        /// (matchRotation) of targetName; both default to true.
        /// ModuleAdvancedLookAtConstraint (Bluedog's engine actuators): a look-at per CONSTRAINLOOKFX; its
        /// axisConstrained form, which no part uses, is not modelled and is dropped.
        /// Stock FXModuleConstrainPosition copies a target's rotation and position to every mover
        /// (<c>CONSTRAINFX</c>; both unless its two flags say otherwise). It is read on KSPWheel parts only,
        /// whose road wheels follow one rolling wheel through it: on a stock part the ghost poses what it
        /// would copy by other means. KSPWheelConstraints: <see cref="AddKspWheelConstraints"/>.
        /// </summary>
        internal static List<TransformConstraintSpec> ParseTransformConstraints(ConfigNode partConfig)
        {
            var specs = new List<TransformConstraintSpec>();
            ConfigNode[] modules = partConfig?.GetNodes("MODULE");
            if (modules == null) return specs;
            for (int m = 0; m < modules.Length; m++)
            {
                string moduleName = modules[m]?.GetValue("name");
                if (moduleName == "FXModuleLookAtConstraint")
                {
                    ConfigNode[] constraints = modules[m].GetNodes("CONSTRAINLOOKFX");
                    if (constraints == null) continue;
                    for (int c = 0; c < constraints.Length; c++)
                    {
                        AddConstraintSpec(specs, GhostTransformConstraintKind.LookAtPartUp,
                            constraints[c]?.GetValue("rotatorsName"),
                            constraints[c]?.GetValue("targetName"), false, true);
                    }
                    continue;
                }
                if (moduleName == nameof(FXModuleConstrainPosition))
                {
                    bool position = ParseBoolOr(modules[m].GetValue("matchPosition"), true);
                    bool rotation = ParseBoolOr(modules[m].GetValue("matchRotation"), true);
                    foreach (ConfigNode constraint in modules[m].GetNodes("CONSTRAINFX"))
                    {
                        string mover = constraint.GetValue("moversName"), target = constraint.GetValue("targetName");
                        if (position)
                            AddConstraintSpec(specs, GhostTransformConstraintKind.CopyPosition, mover, target, false, true);
                        if (rotation)
                            AddConstraintSpec(specs, GhostTransformConstraintKind.CopyRotation, mover, target, false, true);
                    }
                    continue;
                }
                if (moduleName == AdvancedLookAtModuleName)
                {
                    foreach (ConfigNode constraint in modules[m].GetNodes("CONSTRAINLOOKFX"))
                        if (!IsTrueText(constraint.GetValue("axisConstrained")))
                            AddConstraintSpec(specs, GhostTransformConstraintKind.LookAtTargetUp,
                                constraint.GetValue("rotatorsName"), constraint.GetValue("targetName"), false, false);
                    continue;
                }
                if (moduleName == KspWheelSpec.ConstraintsModuleName)
                {
                    AddKspWheelConstraints(specs, modules[m]);
                    continue;
                }
                if (moduleName == "FXModuleConstrainPosition" && KspWheelSpec.HasBase(partConfig))
                {
                    foreach (ConfigNode copy in modules[m].GetNodes("CONSTRAINFX"))
                    {
                        if (IsTrueText(modules[m].GetValue("matchRotation") ?? "True"))
                            AddConstraintSpec(specs, GhostTransformConstraintKind.CopyRotation,
                                copy.GetValue("moversName"), copy.GetValue("targetName"), false, true);
                        if (IsTrueText(modules[m].GetValue("matchPosition") ?? "True"))
                            AddConstraintSpec(specs, GhostTransformConstraintKind.CopyPosition,
                                copy.GetValue("moversName"), copy.GetValue("targetName"), false, true);
                    }
                    continue;
                }
                if (moduleName != ReStockConstraintsModuleName) continue;
                ConfigNode[] nodes = modules[m].GetNodes();
                if (nodes == null) continue;
                for (int c = 0; c < nodes.Length; c++)
                {
                    ConfigNode node = nodes[c];
                    if (node == null) continue;
                    switch (node.name)
                    {
                        case "CONSTRAINLOOKFX":
                        case "LOOKATCONSTRAINT":
                            AddConstraintSpec(specs, GhostTransformConstraintKind.LookAtSelfUp,
                                node.GetValue("rotatorsName"), node.GetValue("targetName"), false, false);
                            break;
                        case "COPYROTATIONCONSTRAINT":
                            AddConstraintSpec(specs, GhostTransformConstraintKind.CopyRotation,
                                node.GetValue("rotatorsName"), node.GetValue("targetName"),
                                ParseConstraintIsLocal(node), false);
                            break;
                        case "COPYPOSITIONCONSTRAINT":
                            AddConstraintSpec(specs, GhostTransformConstraintKind.CopyPosition,
                                node.GetValue("moversName"), node.GetValue("targetName"),
                                ParseConstraintIsLocal(node), false);
                            break;
                    }
                }
            }
            return specs;
        }

        private static void AddConstraintSpec(List<TransformConstraintSpec> specs,
            GhostTransformConstraintKind kind, string mover, string target, bool isLocal, bool allMovers)
        {
            mover = mover?.Trim();
            target = target?.Trim();
            if (string.IsNullOrEmpty(mover) || string.IsNullOrEmpty(target)) return;
            specs.Add(new TransformConstraintSpec
            {
                kind = kind,
                moverName = mover,
                targetName = target,
                isLocal = isLocal,
                allMovers = allMovers,
            });
        }

        /// <summary>
        /// KSPWheelConstraints (KSPWheel.dll, decompiled <c>ConstraintData</c>): mover and target are
        /// "name[,index]", the type is POSITION when it is missing or misspelled, and LOOKLOCK turns the
        /// mover about the one axis its secAxis names.
        /// </summary>
        private static void AddKspWheelConstraints(List<TransformConstraintSpec> specs, ConfigNode module)
        {
            foreach (ConfigNode node in module.GetNodes("CONSTRAINT"))
            {
                string mover = SplitIndexedName(node.GetValue("mover"), out int moverIndex);
                string target = SplitIndexedName(node.GetValue("target"), out int targetIndex);
                GhostTransformConstraintKind kind;
                switch ((node.GetValue("type") ?? string.Empty).Trim().ToUpperInvariant())
                {
                    case "ROTATION": kind = GhostTransformConstraintKind.CopyRotation; break;
                    case "LOOKFREE": kind = GhostTransformConstraintKind.LookAtSelfUp; break;
                    case "LOOKLOCK": kind = GhostTransformConstraintKind.LookLocked; break;
                    default: kind = GhostTransformConstraintKind.CopyPosition; break;
                }
                int before = specs.Count;
                AddConstraintSpec(specs, kind, mover, target, false, false);
                if (specs.Count == before) continue;
                TransformConstraintSpec spec = specs[before];
                spec.moverIndex = moverIndex;
                spec.targetIndex = targetIndex;
                if (kind == GhostTransformConstraintKind.LookLocked)
                    spec.lockedOffsetDegrees = LockedLookOffset(KspWheelSpec.Vector(node, "mainAxis", Vector3.forward),
                        KspWheelSpec.Vector(node, "secAxis", Vector3.right), out spec.lockedAxis);
                specs[before] = spec;
            }
        }

        private static string SplitIndexedName(string raw, out int index)
        {
            index = 0;
            string[] parts = raw?.Split(',');
            if (parts == null) return null;
            if (parts.Length > 1)
                int.TryParse(parts[1].Trim(), System.Globalization.NumberStyles.Integer,
                    System.Globalization.CultureInfo.InvariantCulture, out index);
            return parts[0];
        }

        /// <summary>Pure: the axis a LOOKLOCK mover turns about and the offset the library adds to its
        /// angle (the <c>rOff</c> table of <c>ConstraintData</c>'s constructor); axis -1 for none.</summary>
        internal static float LockedLookOffset(Vector3 mainAxis, Vector3 secAxis, out int axis)
        {
            if (secAxis.x != 0f)
            {
                axis = 0;
                return mainAxis.y > 0f ? 90f : mainAxis.y < 0f ? -90f : mainAxis.z < 0f ? 180f : 0f;
            }
            if (secAxis.y != 0f)
            {
                axis = 1;
                return mainAxis.z < 0f ? 180f : mainAxis.x > 0f ? -90f : mainAxis.x < 0f ? 90f : 0f;
            }
            axis = secAxis.z != 0f ? 2 : -1;
            return axis < 0 ? 0f : mainAxis.x > 0f ? 90f : mainAxis.x < 0f ? -90f : mainAxis.y < 0f ? 180f : 0f;
        }

        private static bool ParseConstraintIsLocal(ConfigNode node)
        {
            string raw = node?.GetValue("isLocal");
            return raw != null && bool.TryParse(raw.Trim(), out bool value) && value;
        }

        /// <summary>
        /// Binds the part's transform constraints (<see cref="ParseTransformConstraints"/>) to
        /// their ghost clones (a target that is not under a renderer gets its chain mirrored),
        /// applies them once, and hands the list to the part's gimbal, deployable and robotic
        /// infos so they re-apply it after their own pose writes. Stock's FindModelTransform /
        /// FindModelTransforms: the first transform with the target name; every transform with
        /// the mover name for a stock look-at, the first for a ReStock constraint.
        /// </summary>
        private static List<LookAtConstraintGhostInfo> BuildLookAtConstraints(
            ConfigNode partConfig, Transform modelRoot, Transform ghostModelNode, Transform ghostPartRoot,
            Dictionary<Transform, Transform> cloneMap, SynthesizedMotionGhostInfos synthesizedMotionInfos,
            DeployableGhostInfo deployableInfo, List<RoboticGhostInfo> roboticInfos,
            uint persistentId, string partName)
        {
            List<TransformConstraintSpec> specs = ParseTransformConstraints(partConfig);
            if (specs.Count == 0 || modelRoot == null || ghostModelNode == null) return null;

            Transform[] all = modelRoot.GetComponentsInChildren<Transform>(true);
            var result = new List<LookAtConstraintGhostInfo>();
            int movers = 0, unresolved = 0, reStock = 0;
            for (int i = 0; i < specs.Count; i++)
            {
                TransformConstraintSpec spec = specs[i];
                Transform prefabTarget = FindIndexedTransform(modelRoot, spec.targetName, spec.targetIndex);
                if (prefabTarget == null)
                {
                    unresolved++;
                    continue;
                }
                var info = new LookAtConstraintGhostInfo
                {
                    kind = spec.kind,
                    isLocal = spec.isLocal,
                    target = MapToGhost(prefabTarget, modelRoot, ghostModelNode, cloneMap),
                    upReference = ghostPartRoot,
                    lockedAxis = spec.lockedAxis,
                    lockedOffsetDegrees = spec.lockedOffsetDegrees,
                };
                if (spec.allMovers)
                {
                    for (int t = 0; t < all.Length; t++)
                    {
                        if (all[t].name != spec.moverName) continue;
                        Transform mover = MapToGhost(all[t], modelRoot, ghostModelNode, cloneMap);
                        if (mover != null) info.movers.Add(mover);
                    }
                }
                else
                {
                    Transform prefabMover = FindIndexedTransform(modelRoot, spec.moverName, spec.moverIndex);
                    Transform mover = prefabMover != null
                        ? MapToGhost(prefabMover, modelRoot, ghostModelNode, cloneMap) : null;
                    if (mover != null) info.movers.Add(mover);
                }
                if (info.target == null || info.movers.Count == 0)
                {
                    unresolved++;
                    continue;
                }
                movers += info.movers.Count;
                if (!spec.allMovers) reStock++;
                result.Add(info);
            }

            GhostPlaybackLogic.FlagAimsAtLaterMovers(result.Count,
                (target, mover) => HangsUnderAMover(result[target].target, result[mover].movers),
                index => result[index].aimsAtLaterMover = true);
            if (result.Count > 0)
            {
                GhostPlaybackLogic.ApplyLookAtConstraints(result);
                if (synthesizedMotionInfos?.gimbals != null)
                {
                    for (int g = 0; g < synthesizedMotionInfos.gimbals.Count; g++)
                    {
                        GimbalGhostInfo gimbal = synthesizedMotionInfos.gimbals[g];
                        if (gimbal == null || gimbal.partPersistentId != persistentId) continue;
                        gimbal.lookAtConstraints = result;
                        gimbal.lookAtDeflection = gimbal.currentDeflection;
                    }
                }
                if (deployableInfo != null)
                {
                    deployableInfo.lookAtConstraints = result;
                    for (int c = 0; deployableInfo.clips != null && c < deployableInfo.clips.Count; c++)
                        deployableInfo.clips[c].lookAtConstraints = result;
                }
                if (roboticInfos != null)
                {
                    for (int r = 0; r < roboticInfos.Count; r++)
                    {
                        if (roboticInfos[r] != null && roboticInfos[r].partPersistentId == persistentId)
                            roboticInfos[r].transformConstraints = result;
                    }
                }
            }

            ParsekLog.VerboseRateLimited("GhostVisual", $"lookat-{partName}",
                $"LookAt constraints '{partName}' pid={persistentId}: pairs={specs.Count} " +
                $"bound={result.Count} reStock={reStock} movers={movers} unresolved={unresolved} " +
                $"gimbal={(synthesizedMotionInfos?.gimbals != null && synthesizedMotionInfos.gimbals.Count > 0)} " +
                $"deployable={deployableInfo != null} robotic={(roboticInfos != null && roboticInfos.Count > 0)}", 60.0);
            return result.Count > 0 ? result : null;
        }

        private static Transform FindIndexedTransform(Transform modelRoot, string name, int index)
        {
            if (index == 0) return FindTransformRecursive(modelRoot, name);
            List<Transform> found = FindTransformsRecursive(modelRoot, name);
            return index > 0 && index < found.Count ? found[index] : null;
        }

        private static bool HangsUnderAMover(Transform target, List<Transform> movers)
        {
            for (int m = 0; m < movers.Count; m++)
                if (target != movers[m] && target.IsChildOf(movers[m])) return true;
            return false;
        }

        private static Transform MapToGhost(Transform prefabTransform, Transform modelRoot,
            Transform ghostModelNode, Dictionary<Transform, Transform> cloneMap)
        {
            if (prefabTransform == modelRoot) return ghostModelNode;
            if (cloneMap.TryGetValue(prefabTransform, out Transform ghost)) return ghost;
            return MirrorTransformChain(prefabTransform, modelRoot, ghostModelNode, cloneMap);
        }
    }
}
