using System.Collections.Generic;
using System.Globalization;
using UnityEngine;

namespace Parsek
{
    // Infernal Robotics servos (the mod's rules: InfernalRoboticsServo). The servo PART moves
    // against its parent, so the ghost gets a joint frame under the part container: a pivot at the
    // part's snapshot pose and, in it, the moving frame playback turns or slides. The servo part and
    // every part below it follow that frame exactly as parts follow a Breaking Ground servo's.
    internal static partial class GhostVisualBuilder
    {
        internal const string InfernalPivotNamePrefix = "ghost_joint_";

        /// <summary>
        /// The joint of one servo module, without its frame: only a ghost vessel has a parent part to
        /// move against (<see cref="AttachInfernalJoint"/>); a part drawn on its own keeps the
        /// prefab pose. Null when the part config or the model does not have what the mod needs.
        /// </summary>
        private static RoboticGhostInfo TryBuildInfernalJointInfo(
            Part prefab, ConfigNode partNode, PartModule module, int moduleIndex,
            uint persistentId, string partName,
            Transform modelRoot, Transform modelNode, Dictionary<Transform, Transform> cloneMap)
        {
            object axisRaw = TryGetModuleFieldValue(module, InfernalRoboticsServo.AxisField);
            object rotationalRaw = TryGetModuleFieldValue(module, InfernalRoboticsServo.IsRotationalField);
            Transform fixedMesh = ResolveInfernalMesh(prefab, module, InfernalRoboticsServo.FixedMeshField,
                modelRoot, modelNode, cloneMap);
            Transform movingMesh = ResolveInfernalMesh(prefab, module, InfernalRoboticsServo.MovingMeshField,
                modelRoot, modelNode, cloneMap);
            if (!(axisRaw is Vector3 axis) || axis.sqrMagnitude < 0.0001f || !(rotationalRaw is bool isRotational)
                || fixedMesh == null || movingMesh == null)
            {
                ParsekLog.VerboseRateLimited("GhostVisual", $"infernal-joint-unreadable-{partName}",
                    $"Infernal Robotics joint of '{partName}' pid={persistentId} not built: axis={axisRaw ?? "none"} " +
                    $"rotational={rotationalRaw ?? "none"} fixedMesh={(fixedMesh != null ? fixedMesh.name : "none")} " +
                    $"movingMesh={(movingMesh != null ? movingMesh.name : "none")}", 60.0);
                return null;
            }

            bool saved = InfernalRoboticsServo.TryReadSaved(
                FindRoboticModuleNode(partNode, moduleIndex, module.moduleName), out InfernalRoboticsServoState state);
            if (!saved) state = default(InfernalRoboticsServoState);
            state.isRotational = isRotational;

            var joint = new InfernalJointGhostInfo
            {
                snapshot = state,
                axis = axis.normalized,
                parentHalf = CaptureInfernalMeshHalf(state.swap ? movingMesh : fixedMesh, modelNode.parent),
                ownHalf = CaptureInfernalMeshHalf(state.swap ? fixedMesh : movingMesh, modelNode.parent),
            };
            Vector3 travel = joint.axis * state.PartDirection;
            return new RoboticGhostInfo
            {
                partPersistentId = persistentId,
                moduleIndex = moduleIndex,
                moduleName = module.moduleName,
                infernalJoint = joint,
                axisLocal = travel,
                // The moving frame stands on the pivot at the snapshot's own joint value.
                stowedPos = isRotational ? Vector3.zero : -(travel * state.JointValue),
                stowedRot = Quaternion.identity,
                visualMode = isRotational ? RoboticVisualMode.Rotational : RoboticVisualMode.Linear,
                poseAngleOffsetDegrees = isRotational ? state.JointValue : 0f,
                currentValue = state.JointValue,
                builtValue = state.JointValue,
                spawnValue = state.JointValue,
            };
        }

        private static Transform ResolveInfernalMesh(Part prefab, PartModule module, string fieldName,
            Transform modelRoot, Transform modelNode, Dictionary<Transform, Transform> cloneMap)
        {
            if (!TryGetModuleStringField(module, fieldName, out string meshName)) return null;
            return ResolveGhostTransformForPrefabTransform(
                prefab.FindModelTransform(meshName), modelRoot, modelNode, cloneMap);
        }

        private static InfernalMeshHalf CaptureInfernalMeshHalf(Transform mesh, Transform part)
        {
            float scale = 1f;
            for (Transform t = mesh.parent; t != null && t != part; t = t.parent)
                scale *= (t.localScale.x + t.localScale.y + t.localScale.z) / 3f;
            return new InfernalMeshHalf
            {
                mesh = mesh,
                restPos = mesh.localPosition,
                restRot = mesh.localRotation,
                parentScale = scale > 1e-6f ? scale : 1f,
            };
        }

        /// <summary>
        /// Gives a built servo part its joint frame, at the part's own pose in the ghost, and draws
        /// its two mesh halves where the snapshot's joint value puts them. A servo that is the
        /// vessel's root part has nothing to move against: the mod builds no joint for it
        /// (<c>WaitAndInitialize</c>) and it keeps the prefab pose.
        /// </summary>
        private static void AttachInfernalJoint(
            PendingGhostVisualBuild build, int partIndex, ConfigNode partNode, RoboticGhostInfo info)
        {
            Transform part = FindGhostPartTransform(build.root, info.partPersistentId);
            bool isRoot = !int.TryParse(partNode.GetValue("parent"), NumberStyles.Integer,
                CultureInfo.InvariantCulture, out int parentIndex) || parentIndex == partIndex;
            if (part == null || isRoot)
            {
                ParsekLog.Verbose("GhostVisual",
                    $"Infernal Robotics joint of part pid={info.partPersistentId} left still: " +
                    (isRoot ? "root part" : "part not drawn"));
                return;
            }

            InfernalJointGhostInfo joint = info.infernalJoint;
            joint.pivot = new GameObject(InfernalPivotNamePrefix + info.partPersistentId).transform;
            joint.pivot.SetParent(part.parent, false);
            joint.pivot.localPosition = part.localPosition;
            joint.pivot.localRotation = part.localRotation;
            info.servoTransform = new GameObject("moving").transform;
            info.servoTransform.SetParent(joint.pivot, false);
            info.servoAttachConfig = ServoAttachConfig.ForWholePart();
            info.hasSnapshotGeometryPose = true;
            info.snapshotGeometryPos = Vector3.zero;
            info.snapshotGeometryRot = Quaternion.identity;

            GhostPlaybackLogic.PoseInfernalMeshHalf(joint, joint.ownHalf, joint.snapshot.OwnHalfCorrection);
            GhostPlaybackLogic.PoseInfernalMeshHalf(joint, joint.parentHalf,
                joint.snapshot.ParentHalfCorrection(joint.snapshot.JointValue));
            ParsekLog.Verbose("GhostVisual", string.Format(CultureInfo.InvariantCulture,
                "Infernal Robotics joint built: pid={0} midx={1} rotational={2} swap={3} value={4:F3} parentMesh={5} scale={6:F3}",
                info.partPersistentId, info.moduleIndex, joint.snapshot.isRotational, joint.snapshot.swap,
                joint.snapshot.JointValue, joint.parentHalf.mesh.name, joint.parentHalf.parentScale));
        }

        /// <summary>The MODULE node at a robotic ordinal of a snapshot PART node, or null when the
        /// module there has another name (the mod set changed since the save).</summary>
        internal static ConfigNode FindRoboticModuleNode(ConfigNode partNode, int roboticOrdinal, string moduleName)
        {
            ConfigNode[] modules = partNode?.GetNodes("MODULE");
            if (modules == null || roboticOrdinal < 0) return null;
            int ordinal = 0;
            for (int i = 0; i < modules.Length; i++)
            {
                string name = modules[i]?.GetValue("name");
                if (!FlightRecorder.IsRoboticModuleName(name)) continue;
                if (ordinal++ == roboticOrdinal)
                    return string.Equals(name, moduleName, System.StringComparison.Ordinal) ? modules[i] : null;
            }
            return null;
        }
    }
}
