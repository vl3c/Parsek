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
                Transform prefabTarget = FindTransformRecursive(modelRoot, spec.targetName);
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
                    Transform prefabMover = FindTransformRecursive(modelRoot, spec.moverName);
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
