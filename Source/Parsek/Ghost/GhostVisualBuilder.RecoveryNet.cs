using System;
using System.Collections.Generic;
using System.Globalization;
using UnityEngine;

namespace Parsek
{
    /// <summary>One recovery ship's net on a ghost, with the booster that hangs in it.</summary>
    internal sealed class RecoveryNetGhost
    {
        internal sealed class Carriage
        {
            internal Transform t;
            internal Vector3 rest;
            internal int cable;
        }

        internal sealed class Hook
        {
            /// <summary>Folds the hook to a clip position, 1 = out.</summary>
            internal Action<double> fold;
            internal Transform hinge;
            /// <summary>Where the cable lies, in the hinge's own axes.</summary>
            internal Vector3 mouth;
            internal int cable;
            internal float foldedAt;
            /// <summary>How far the mouth climbs along the ship's up as the hook folds.</summary>
            internal float mouthRise;
        }

        internal sealed class CaughtPart
        {
            internal Transform t;
            internal Vector3 rest;
        }

        internal RecoveryNetPlan plan;
        internal Transform ship;
        internal LineRenderer[] cables;
        internal List<Carriage> carriages = new List<Carriage>();
        internal List<Hook> hooks = new List<Hook>();
        internal List<CaughtPart> caught = new List<CaughtPart>();
        private readonly Vector3[] points = new Vector3[GhostRecoveryNet.CablePoints];

        /// <summary>Poses the net at a share of the sinking, 0 to 1, in the module's own order: hooks,
        /// booster, then the cables that run through the hooks.</summary>
        internal void Pose(double position)
        {
            float seconds = (float)position * ModPartModuleTable.RecoveryNetSeconds;
            for (int i = 0; i < hooks.Count; i++)
                hooks[i].fold(Mathf.Lerp(1f, hooks[i].foldedAt, GhostRecoveryNet.FoldAt(seconds)));
            // Parts and ship are children of one root, so the ship's up is its turn in that root.
            Vector3 down = ship.localRotation * Vector3.down * GhostRecoveryNet.SinkAt(seconds, plan.Sink);
            for (int i = 0; i < caught.Count; i++)
                caught[i].t.localPosition = caught[i].rest + down;

            float ends = plan.Plane - (plan.Holds ? plan.GuideDrop * GhostRecoveryNet.GuideAt(seconds) : 0f);
            for (int c = 0; c < GhostRecoveryNet.CableCount; c++)
            {
                Hook hook = hooks.Find(h => h.cable == c);
                Vector3? mouth = hook != null
                    ? ship.InverseTransformPoint(hook.hinge.TransformPoint(hook.mouth)) : (Vector3?)null;
                float offset = !mouth.HasValue ? plan.Rails[c]
                    : GhostRecoveryNet.RunsAlongX(c) ? mouth.Value.z - GhostRecoveryNet.CenterZ : mouth.Value.x;
                float height = ends + (plan.Holds ? GhostRecoveryNet.LayerAt(c, seconds) : 0f);
                GhostRecoveryNet.FillCable(points, c, offset, height, mouth);
                cables[c].SetPositions(points);
                PoseCarriages(c, offset, height - plan.Plane);
            }
        }

        private void PoseCarriages(int cable, float offset, float drop)
        {
            float along = offset - (cable % 2 == 0 ? -1 : 1) * GhostRecoveryNet.CarriageGap;
            Vector3 move = ship.TransformVector(
                GhostRecoveryNet.RunsAlongX(cable) ? new Vector3(0f, drop, along) : new Vector3(along, drop, 0f));
            for (int i = 0; i < carriages.Count; i++)
                if (carriages[i].cable == cable)
                    carriages[i].t.localPosition = carriages[i].rest + carriages[i].t.parent.InverseTransformVector(move);
        }
    }

    internal static partial class GhostVisualBuilder
    {
        /// <summary>The fold of a net hook on this ghost, kept until the whole ship is there
        /// (<see cref="BuildRecoveryNets"/>). Null for any other part.</summary>
        private static ModClipGhostInfo BindNetHook(
            Part prefab, Transform modelRoot, Transform modelNode, Dictionary<Transform, Transform> cloneMap)
        {
            if (!ModPartModulePoll.ModuleNames(prefab).Contains(VesselSnapshotOps.NetHookModuleName)) return null;
            ModClipSamples samples = GetModClipSamples(
                modelRoot, ProceduralPartCopy.CacheName(prefab), GhostRecoveryNet.HookClipName);
            ModClipGhostInfo clip = samples == null ? null
                : BindModClip(samples, modelRoot, modelNode, cloneMap, new HashSet<Material>());
            if (clip != null) clip.kind = ModClipKind.Held;
            return clip;
        }

        /// <summary>
        /// Gives every KIU Pack recovery ship of the ghost its four cables, and hangs the booster the
        /// snapshot shows in them (<see cref="GhostRecoveryNet"/>). Runs when all parts are built: the
        /// booster's parts are its own.
        /// </summary>
        private static void BuildRecoveryNets(PendingGhostVisualBuild build)
        {
            Dictionary<int, List<int>> children = null;
            for (int i = 0; i < build.partNodes.Length; i++)
            {
                if (GhostConfigurableTank.FindModule(build.partNodes[i], ModPartModuleTable.RecoveryNetModuleName) == null)
                    continue;
                string partName = TryExtractPartName(build.partNodes[i].GetValue("name") ?? build.partNodes[i].GetValue("part"));
                Transform ship = GhostPartOf(build, i);
                RecoveryNetPlan plan = ship == null ? null : GhostRecoveryNet.Resolve(
                    build.partNodes, i, ResolveAvailablePart(partName)?.partConfig,
                    children = children ?? GhostRecoveryNet.ChildrenOf(build.partNodes));
                if (plan == null) continue;
                RecoveryNetGhost net = BuildRecoveryNet(build, plan, ship, partName);
                net.Pose(0.0);
                if (!plan.Holds) continue;
                uint.TryParse(build.partNodes[i].GetValue("persistentId"), NumberStyles.Integer,
                    CultureInfo.InvariantCulture, out uint pid);
                if (build.synthesizedMotionInfos.modClips == null)
                    build.synthesizedMotionInfos.modClips = new List<ModClipGhostInfo>();
                build.synthesizedMotionInfos.modClips.Add(new ModClipGhostInfo
                {
                    partPersistentId = pid, slot = 0, kind = ModClipKind.Held, runsToEnd = true,
                    seconds = ModPartModuleTable.RecoveryNetSeconds, returnSeconds = ModPartModuleTable.RecoveryNetSeconds,
                    limit = ModPartModuleTable.RecoveryNetSeconds, write = net.Pose, writtenPosition = double.NaN,
                });
            }
        }

        private static Transform GhostPartOf(PendingGhostVisualBuild build, int index)
            => build.visualsRoot.Find($"ghost_part_{build.partNodes[index].GetValue("persistentId")}");

        private static RecoveryNetGhost BuildRecoveryNet(
            PendingGhostVisualBuild build, RecoveryNetPlan plan, Transform ship, string partName)
        {
            var net = new RecoveryNetGhost
            {
                plan = plan, ship = ship, cables = new LineRenderer[GhostRecoveryNet.CableCount],
            };
            Material material = null;
            for (int c = 0; c < net.cables.Length; c++)
            {
                var holder = new GameObject("ParsekNetCable_" + c.ToString(CultureInfo.InvariantCulture));
                holder.transform.SetParent(ship, false);
                LineRenderer cable = holder.AddComponent<LineRenderer>();
                if (material == null)
                {
                    material = GhostAssetOwner.NewMaterial(
                        Shader.Find("Unlit/Color") ?? Shader.Find("KSP/Specular"), cable);
                    material.color = new Color(0.22f, 0.22f, 0.24f);
                }
                cable.useWorldSpace = false;
                cable.positionCount = GhostRecoveryNet.CablePoints;
                cable.startWidth = cable.endWidth = GhostRecoveryNet.CableWidth;
                cable.numCornerVertices = 2;
                cable.numCapVertices = 3;
                cable.generateLightingData = true;
                cable.sharedMaterial = material;
                net.cables[c] = cable;
            }
            foreach (MeshFilter mesh in ship.GetComponentsInChildren<MeshFilter>(true))
            {
                if (!mesh.name.StartsWith(GhostRecoveryNet.CarriagePrefix, StringComparison.Ordinal)
                    || mesh.sharedMesh == null) continue;
                Vector3 center = ship.InverseTransformPoint(mesh.transform.TransformPoint(mesh.sharedMesh.bounds.center));
                net.carriages.Add(new RecoveryNetGhost.Carriage
                {
                    t = mesh.transform, rest = mesh.transform.localPosition,
                    cable = GhostRecoveryNet.CableOfCarriage(center, plan.Plane),
                });
            }

            foreach (KeyValuePair<int, int> hook in plan.Hooks)
            {
                RecoveryNetGhost.Hook bound = BindCaughtHook(build, ship, hook.Key, hook.Value, plan.FoldDegrees);
                if (bound == null)
                {
                    LogModPartMiss(partName, 0, ModPartModuleTable.RecoveryNetModuleName,
                        "a caught hook has no fold clip, hinge or tip on its ghost; the booster stays where it was caught");
                    plan.CaughtParts.Clear();
                    net.hooks.Clear();
                    break;
                }
                net.hooks.Add(bound);
                plan.Sink = GhostRecoveryNet.SinkFor(plan.Sink, plan.CableDrop, bound.mouthRise);
            }
            foreach (int index in plan.CaughtParts)
            {
                Transform part = GhostPartOf(build, index);
                if (part != null)
                    net.caught.Add(new RecoveryNetGhost.CaughtPart { t = part, rest = part.localPosition });
            }
            ParsekLog.VerboseRateLimited("GhostVisual", $"recovery-net-{partName}-{plan.Holds}",
                string.Format(CultureInfo.InvariantCulture,
                    "    Recovery net '{0}': plane={1:F1} rails={2:F2},{3:F2},{4:F2},{5:F2} carriages={6} hooks={7} caughtParts={8} sink={9:F2}",
                    partName, plan.Plane, plan.Rails[0], plan.Rails[1], plan.Rails[2], plan.Rails[3],
                    net.carriages.Count, net.hooks.Count, net.caught.Count, plan.Holds ? plan.Sink : 0f), 60.0);
            return net;
        }

        /// <summary>One caught hook, measured out as it was when it caught; null when the ghost lacks a piece of it.</summary>
        private static RecoveryNetGhost.Hook BindCaughtHook(
            PendingGhostVisualBuild build, Transform ship, int index, int cable, float foldDegrees)
        {
            Transform part = GhostPartOf(build, index);
            uint.TryParse(build.partNodes[index].GetValue("persistentId"), NumberStyles.Integer,
                CultureInfo.InvariantCulture, out uint pid);
            Transform tip = part != null ? FindTransformRecursive(part, GhostRecoveryNet.HookTipName) : null;
            if (tip == null || !build.netHookClips.TryGetValue(pid, out ModClipGhostInfo clip)) return null;
            ModClipTransform hinge = clip.transforms.Find(m => m.t.name == GhostRecoveryNet.HookHingeName);
            if (hinge == null) return null;
            var angles = new float[hinge.samples.Length];
            for (int s = 0; s < angles.Length; s++)
                angles[s] = Quaternion.Angle(hinge.samples[s].rot, hinge.samples[angles.Length - 1].rot);
            float? foldedAt = GhostRecoveryNet.FoldPosition(angles, foldDegrees);
            if (!foldedAt.HasValue) return null;
            GhostPlaybackLogic.WriteModClip(clip, 1.0);
            Vector3 mouth = part.TransformPoint(
                part.InverseTransformPoint(tip.position) + GhostRecoveryNet.MouthOffset);
            Vector3 onHinge = hinge.t.InverseTransformPoint(mouth);
            GhostPlaybackLogic.WriteModClip(clip, foldedAt.Value);
            float rise = Vector3.Dot(hinge.t.TransformPoint(onHinge) - mouth, ship.up);
            GhostPlaybackLogic.WriteModClip(clip, 1.0);
            return new RecoveryNetGhost.Hook
            {
                fold = at => GhostPlaybackLogic.WriteModClip(clip, at), hinge = hinge.t, mouth = onHinge, cable = cable,
                foldedAt = foldedAt.Value, mouthRise = rise,
            };
        }

        /// <summary>Gives a KIU Pack mast its saved height (<see cref="GhostExtensibleMast"/>).</summary>
        private static bool BuildExtensibleMast(
            ExtensibleMastPlan plan, Transform modelRoot, Transform modelNode, Dictionary<Transform, Transform> cloneMap,
            uint persistentId, string partName)
        {
            if (plan == null) return false;
            for (int i = 0; i < plan.Hidden.Length; i++)
                TankPiece(plan.Hidden[i], modelRoot, cloneMap)?.gameObject.SetActive(false);
            Transform upper = ResolveModPartTransform(plan.UpperTransform, modelRoot, modelNode, cloneMap, out Transform source);
            if (upper == null)
            {
                LogModPartMiss(partName, persistentId, plan.ModuleName, $"no '{plan.UpperTransform}' on the ghost model");
                return false;
            }
            Transform origin = plan.OriginTransform != null ? FindTransformRecursive(modelRoot, plan.OriginTransform) : null;
            upper.localPosition = (plan.UpperFromZero ? Vector3.zero : (origin != null ? origin : source).localPosition)
                + Vector3.up * plan.UpperRise;
            int copies = 0;
            for (int i = 0; i < plan.Copies.Count; i++)
            {
                Transform template = TankPiece(plan.Copies[i].Key, modelRoot, cloneMap);
                if (template == null) continue;
                Transform copy = UnityEngine.Object.Instantiate(template.gameObject, template.parent).transform;
                copy.name = "MastExtension_" + i.ToString(CultureInfo.InvariantCulture);
                copy.localPosition = template.localPosition + Vector3.up * plan.Copies[i].Value;
                copy.localRotation = template.localRotation;
                copy.localScale = Vector3.one;
                copy.gameObject.SetActive(true);
                copies++;
            }
            for (int i = 0; i < plan.Templates.Length; i++)
                TankPiece(plan.Templates[i], modelRoot, cloneMap)?.gameObject.SetActive(false);
            Transform stays = plan.StretchedTransform == null ? null
                : ResolveModPartTransform(plan.StretchedTransform, modelRoot, modelNode, cloneMap, out _);
            if (stays != null) stays.localScale = new Vector3(1f, plan.Stretch, 1f);
            if (copies < plan.Copies.Count)
                LogModPartMiss(partName, persistentId, plan.ModuleName,
                    $"{plan.Copies.Count - copies} of {plan.Copies.Count} sections have no template on the ghost model");
            ParsekLog.VerboseRateLimited("GhostVisual", $"extensible-mast-{partName}-{plan.Segments}",
                string.Format(CultureInfo.InvariantCulture,
                    "    Extensible mast '{0}' pid={1}: segments={2} rise={3:F2} sections={4}",
                    partName, persistentId, plan.Segments, plan.UpperRise, copies), 60.0);
            return true;
        }
    }
}
