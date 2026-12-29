using System.Collections.Generic;
using System.Globalization;
using System.Runtime.CompilerServices;
using UnityEngine;

namespace Parsek
{
    /// <summary>
    /// The ghost side of one trailer hitch (<see cref="HitchBend"/>): the bend that its three recorded
    /// channels share, and the meshes that stay with the parent or stand between the two ends.
    /// </summary>
    internal sealed class HitchGhostInfo
    {
        public Transform part;
        /// <summary>0 or 1: the end that hangs on the parent.</summary>
        public int parentEnd;
        /// <summary>The meshes of the two ends; null where the mod names none.</summary>
        public readonly Transform[] ends = new Transform[2];
        public Transform[] rings = new Transform[0];
        public float[] ringShares = new float[0];
        /// <summary>The bend now shown, in degrees.</summary>
        public Vector3 bend;
        /// <summary>The bend saved for the end away from the parent, which never changes in flight.</summary>
        public Quaternion otherEnd = Quaternion.identity;

        /// <summary>As the mod's two modules do each frame: the ends against the part, then the rings.</summary>
        [MethodImpl(MethodImplOptions.NoInlining)]
        internal void PoseMeshes()
        {
            if (part == null) return;
            Quaternion own = part.rotation, turned = HitchBend.ToRotation(bend);
            for (int e = 0; e < ends.Length; e++)
                if (ends[e] != null) ends[e].rotation = own * HitchBend.EndRotation(turned, otherEnd, e, parentEnd);
            Quaternion first = HitchBend.EndRotation(turned, otherEnd, 0, parentEnd);
            Quaternion second = HitchBend.EndRotation(turned, otherEnd, 1, parentEnd);
            for (int r = 0; r < rings.Length; r++)
                if (rings[r] != null) rings[r].rotation = own * HitchBend.Between(first, second, ringShares[r]);
        }
    }

    internal static partial class GhostVisualBuilder
    {
        /// <summary>Gives every trailer hitch the bend it was saved with, and every one that swings in the
        /// recording the joint that carries its part and all parts below it.</summary>
        [MethodImpl(MethodImplOptions.NoInlining)]
        private static void AttachHitches(PendingGhostVisualBuild build, Dictionary<ulong, float> turns)
        {
            for (int i = 0; i < build.hitchIndices.Count; i++)
            {
                int index = build.hitchIndices[i];
                ConfigNode node = build.partNodes[index];
                uint pid = ReadSnapshotPartPid(node);
                Part prefab = ResolveAvailablePart(TryExtractPartName(node.GetValue("name")))?.partPrefab;
                Transform part = FindGhostPartTransform(build.root, pid);
                PartModule module = prefab != null ? FindModule(prefab, HitchBend.ModuleName) : null;
                if (module == null || part == null)
                {
                    LogHitch(build, pid, module == null ? "no part prefab" : "part not drawn");
                    continue;
                }
                TryGetModuleStringField(module, HitchBend.NodesField, out string nodes);
                int parentEnd = JointTurn.HitchParentEnd(node, index, nodes);
                // The mod leaves a hitch without a parent stiff, and straightens it.
                if (parentEnd < 0)
                {
                    LogHitch(build, pid, "neither end hangs on the parent");
                    continue;
                }

                var hitch = new HitchGhostInfo { part = part, parentEnd = parentEnd };
                FindHitchMeshes(prefab, module, hitch);
                ConfigNode savedModule = FindSavedModule(node, HitchBend.ModuleName, 0);
                Vector3 savedBend = BendOf(savedModule, parentEnd);
                hitch.otherEnd = HitchBend.ToRotation(BendOf(savedModule, 1 - parentEnd));
                hitch.bend = savedBend;
                bool swings = false;
                for (int c = 0; turns != null && c < HitchBend.Channels; c++)
                    if (turns.TryGetValue(FlightRecorder.EncodeEngineKey(pid, HitchBend.FirstChannel + c), out float first))
                    {
                        hitch.bend[c] = first;
                        swings = true;
                    }
                string joint = !swings ? "does not swing" : TryBuildHitchJoint(build, index, pid, hitch, savedBend);
                hitch.PoseMeshes();
                ParsekLog.VerboseRateLimited("GhostVisual", $"hitch_{build.rootName}_{pid}",
                    string.Format(CultureInfo.InvariantCulture,
                        "Hitch built: pid={0} parentEnd={1} saved=({2:F1},{3:F1},{4:F1}) first=({5:F1},{6:F1},{7:F1}) deg " +
                        "rings={8} {9} saved text '{10}'", pid, parentEnd, savedBend.x, savedBend.y, savedBend.z,
                        hitch.bend.x, hitch.bend.y, hitch.bend.z, hitch.rings.Length, joint,
                        savedModule?.GetValue(HitchBend.BendFields[parentEnd]) ?? "none"), 60.0);
            }
        }

        private static Vector3 BendOf(ConfigNode module, int end)
            => TryParseQuaternion(module?.GetValue(HitchBend.BendFields[end]), out Quaternion saved)
                ? HitchBend.ToVector(saved) : Vector3.zero;

        private static void LogHitch(PendingGhostVisualBuild build, uint pid, string why)
            => ParsekLog.VerboseRateLimited("GhostVisual", $"hitch_{build.rootName}_{pid}",
                $"Hitch left still: pid={pid} ({why})", 60.0);

        /// <summary>
        /// The joint at the origin of the hitch part: a pivot that stands as the part does unbent, still
        /// against the parent, and in it the moving frame that the part and all parts below it follow.
        /// </summary>
        private static string TryBuildHitchJoint(
            PendingGhostVisualBuild build, int index, uint pid, HitchGhostInfo hitch, Vector3 savedBend)
        {
            if (build.servoAttachConfigsByPartIndex.ContainsKey(index)) return "the part already moves on another joint";
            if (!TryParseVector3(GetPartPositionRaw(build.partNodes[index]), out Vector3 position)
                || !TryParseQuaternion(GetPartRotationRaw(build.partNodes[index]), out Quaternion rotation))
                return "no part pose in the snapshot";
            Quaternion saved = HitchBend.ToRotation(savedBend);
            Transform pivot = new GameObject(TurnPivotNamePrefix + pid + "_" + HitchBend.FirstChannel).transform;
            pivot.SetParent(hitch.part.parent, false);
            pivot.localPosition = position;
            pivot.localRotation = rotation * JointTurn.Conjugate(saved);
            Transform moving = new GameObject("moving").transform;
            moving.SetParent(pivot, false);
            Vector3 first = hitch.bend;
            RoboticGhostInfo lead = null;
            for (int c = 0; c < HitchBend.Channels; c++)
            {
                var info = new RoboticGhostInfo
                {
                    partPersistentId = pid,
                    moduleIndex = HitchBend.FirstChannel + c,
                    moduleName = JointTurnModuleName,
                    servoTransform = moving,
                    stowedRot = Quaternion.identity,
                    visualMode = RoboticVisualMode.Rotational,
                    hitch = hitch,
                };
                if (c == 0)
                {
                    lead = info;
                    info.turnPivot = pivot;
                    info.servoAttachConfig = ServoAttachConfig.ForWholePart();
                    info.hasSnapshotGeometryPose = true;
                    info.snapshotGeometryRot = saved;
                }
                info.hitchLead = lead;
                StandAt(info, first[c]);
                build.roboticInfos.Add(info);
            }
            build.servoAttachConfigsByPartIndex[index] = lead.servoAttachConfig;
            return "swings";
        }

        private static void FindHitchMeshes(Part prefab, PartModule module, HitchGhostInfo hitch)
        {
            TryGetModuleStringField(module, HitchBend.EndsField, out string endNames);
            if (HitchBend.TryReadPair(endNames, out string first, out string second))
            {
                // "NULL" is the mod's word for no mesh.
                if (first != "NULL") hitch.ends[0] = FindDescendant(hitch.part, first);
                if (second != "NULL") hitch.ends[1] = FindDescendant(hitch.part, second);
            }
            PartModule between = FindModule(prefab, HitchBend.RingModuleName);
            if (between == null) return;
            TryGetModuleStringField(between, "targets", out string targets);
            TryGetModuleStringField(between, "targetValues", out string values);
            string[] names = (targets ?? "").Split(','), shares = (values ?? "").Split(',');
            if (names.Length != shares.Length) return;
            var rings = new List<Transform>();
            var ringShares = new List<float>();
            for (int r = 0; r < names.Length; r++)
            {
                Transform ring = FindDescendant(hitch.part, names[r].Replace(" ", ""));
                if (ring == null || !float.TryParse(shares[r], NumberStyles.Float, CultureInfo.InvariantCulture, out float share))
                    continue;
                rings.Add(ring);
                ringShares.Add(share);
            }
            hitch.rings = rings.ToArray();
            hitch.ringShares = ringShares.ToArray();
        }

        private static PartModule FindModule(Part prefab, string moduleName)
        {
            for (int m = 0; m < prefab.Modules.Count; m++)
                if (prefab.Modules[m] != null && prefab.Modules[m].moduleName == moduleName) return prefab.Modules[m];
            return null;
        }
    }
}
