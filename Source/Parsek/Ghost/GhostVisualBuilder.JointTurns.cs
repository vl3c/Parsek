using System;
using System.Collections.Generic;
using System.Globalization;
using System.Runtime.CompilerServices;
using UnityEngine;

namespace Parsek
{
    // The ghost side of docked parts that turn against each other (JointTurn): for every joint that
    // turns in the recording a frame at the node, which carries the child part and everything below
    // it exactly as an Infernal Robotics joint does, and for every ring that turns, or was saved
    // turned, the ring of the port. A ghost whose recording has no such turn gets no frame.
    internal static partial class GhostVisualBuilder
    {
        internal const string TurnPivotNamePrefix = "ghost_turn_";

        /// <summary>The <c>moduleName</c> of a joint or ring info; no game module has this name.</summary>
        internal const string JointTurnModuleName = "ParsekJointTurn";

        /// <summary>Notes a part whose saved docking port may show a turned ring, and a trailer hitch.</summary>
        private static void NoteTurningPort(PendingGhostVisualBuild build, int partIndex, Part prefab)
        {
            ModuleDockingNode port = prefab.FindModuleImplementing<ModuleDockingNode>();
            if (port != null && port.canRotate) build.turningPortIndices.Add(partIndex);
            if (FindModule(prefab, HitchBend.ModuleName) != null) build.hitchIndices.Add(partIndex);
        }

        private static void AttachJointTurns(PendingGhostVisualBuild build, IPlaybackTrajectory rec)
        {
            Dictionary<ulong, float> turns = JointTurn.FirstValues(rec?.PartEvents);
            if (turns == null && build.turningPortIndices.Count == 0 && build.hitchIndices.Count == 0) return;
            AttachHitches(build, turns);
            AttachJointTurnsCore(build, turns, rec?.PartEvents, rec?.VesselName ?? build.rootName);
        }

        [MethodImpl(MethodImplOptions.NoInlining)]
        private static void AttachJointTurnsCore(
            PendingGhostVisualBuild build, Dictionary<ulong, float> turns, List<PartEvent> events, string vesselName)
        {
            int joints = 0, rings = 0;
            List<string> left = null;
            if (turns != null)
            {
                Dictionary<uint, int> indexByPid = SnapshotPartIndexByPid(build.partNodes);
                foreach (KeyValuePair<ulong, float> turn in turns)
                {
                    FlightRecorder.DecodeEngineKey(turn.Key, out uint pid, out int moduleIndex);
                    if (HitchBend.IsChannel(moduleIndex)) continue;
                    string reason = "part not in the snapshot";
                    RoboticGhostInfo info = null;
                    if (indexByPid.TryGetValue(pid, out int partIndex))
                        info = JointTurn.IsPortRing(moduleIndex)
                            ? TryBuildPortRing(build, partIndex, pid, moduleIndex, turn.Value, out reason)
                            : JointTurn.IsWeldSlide(moduleIndex)
                            ? TryBuildWeldSlide(build, partIndex, pid, moduleIndex, turn.Value, events, out reason)
                            : TryBuildTurnJoint(build, partIndex, pid, moduleIndex, turn.Value, out reason);
                    if (info == null)
                    {
                        if (left == null) left = new List<string>();
                        left.Add($"pid={pid} midx={moduleIndex} ({reason})");
                        continue;
                    }
                    build.roboticInfos.Add(info);
                    if (JointTurn.IsPortRing(moduleIndex)) rings++;
                    else joints++;
                }
            }
            int saved = PoseSavedRings(build, turns);
            if (joints + rings + saved == 0 && left == null) return;
            ParsekLog.VerboseRateLimited("GhostVisual", $"joint_turns_{build.rootName}",
                $"Joint turns built for '{vesselName}': joints={joints} rings={rings} ringsPosedFromSnapshot={saved} " +
                $"left still={left?.Count ?? 0}" + (left != null ? ": " + string.Join(", ", left.ToArray()) : ""), 60.0);
        }

        private static Dictionary<uint, int> SnapshotPartIndexByPid(ConfigNode[] parts)
        {
            var byPid = new Dictionary<uint, int>();
            for (int i = 0; i < parts.Length; i++)
            {
                uint pid = ReadSnapshotPartPid(parts[i]);
                if (pid != 0 && !byPid.ContainsKey(pid)) byPid[pid] = i;
            }
            return byPid;
        }

        /// <summary>
        /// The frame a docked part turns in: a pivot at the node, still against the part on the other
        /// side, and in it the moving frame that the child part and all parts below it follow. The
        /// recorded angle is the joint's own, so the frame is turned by its difference from the angle
        /// the snapshot has, whichever moment of the turn the snapshot was taken at.
        /// </summary>
        private static RoboticGhostInfo TryBuildTurnJoint(PendingGhostVisualBuild build, int ownerIndex,
            uint pid, int moduleIndex, float firstDegrees, out string reason)
        {
            ConfigNode owner = build.partNodes[ownerIndex];
            Part prefab = ResolveAvailablePart(TryExtractPartName(owner.GetValue("name")))?.partPrefab;
            if (prefab == null) { reason = "no part prefab"; return null; }
            if (!TryReadTurnNode(prefab, owner, moduleIndex, out Vector3 position, out Vector3 axis,
                    out string nodeName, out uint partnerFlightId))
            { reason = "the part has no such node"; return null; }
            if (!JointTurn.TryFindJointParts(build.partNodes, ownerIndex, nodeName, partnerFlightId,
                    out int child, out int partner))
            { reason = "nothing docked there in the snapshot"; return null; }
            if (build.servoAttachConfigsByPartIndex.ContainsKey(child))
            { reason = "the part already moves on another joint"; return null; }
            Transform childPart = FindGhostPartTransform(build.root, ReadSnapshotPartPid(build.partNodes[child]));
            if (childPart == null) { reason = "part not drawn"; return null; }
            if (!TryParseVector3(GetPartPositionRaw(owner), out Vector3 ownerPosition)
                || !TryParseQuaternion(GetPartRotationRaw(owner), out Quaternion ownerRotation)
                || !TryParseQuaternion(GetPartRotationRaw(build.partNodes[partner]), out Quaternion partnerRotation))
            { reason = "no part pose in the snapshot"; return null; }

            float snapshotDegrees = JointTurn.JointAngleDegrees(ownerRotation, partnerRotation, axis);
            var info = new RoboticGhostInfo
            {
                partPersistentId = pid,
                moduleIndex = moduleIndex,
                moduleName = JointTurnModuleName,
                movingPartPid = ReadSnapshotPartPid(build.partNodes[child]),
                // The angle is that of the node's part; when the other part is the one that moves, it
                // turns the other way about the same axis.
                axisLocal = child == ownerIndex ? axis : -axis,
                stowedRot = Quaternion.identity,
                visualMode = RoboticVisualMode.Rotational,
                poseAngleOffsetDegrees = snapshotDegrees,
                servoAttachConfig = ServoAttachConfig.ForWholePart(),
                hasSnapshotGeometryPose = true,
                snapshotGeometryRot = Quaternion.identity,
                turnPivot = new GameObject(TurnPivotNamePrefix + pid + "_" + moduleIndex).transform,
            };
            info.turnPivot.SetParent(childPart.parent, false);
            info.turnPivot.localPosition = ownerPosition + ownerRotation * position;
            info.turnPivot.localRotation = ownerRotation;
            info.servoTransform = new GameObject("moving").transform;
            info.servoTransform.SetParent(info.turnPivot, false);
            // Until its first event the joint stands where that event found it, also when the
            // snapshot is from another moment.
            StandAt(info, firstDegrees);
            build.servoAttachConfigsByPartIndex[child] = info.servoAttachConfig;
            ParsekLog.VerboseRateLimited("GhostVisual", $"joint_turn_{build.rootName}_{pid}_{moduleIndex}",
                string.Format(CultureInfo.InvariantCulture,
                    "Joint turn built: pid={0} midx={1} moving part pid={2} snapshot={3:F2} first={4:F2} deg",
                    pid, moduleIndex, info.movingPartPid, snapshotDegrees, firstDegrees), 60.0);
            reason = null;
            return info;
        }

        /// <summary>
        /// The frame the welded half of a ship moves up in (<see cref="JointTurn.WeldSlideIndex"/>): along
        /// the line from the port it hung on to the port that was docked to, or through the one part that
        /// was taken out, as the mods move it.
        /// </summary>
        private static RoboticGhostInfo TryBuildWeldSlide(PendingGhostVisualBuild build, int moved,
            uint pid, int moduleIndex, float firstMetres, List<PartEvent> events, out string reason)
        {
            if (!TryFindWeldWay(build.partNodes, moved, events, out Vector3 way, out reason)) return null;
            if (build.servoAttachConfigsByPartIndex.ContainsKey(moved))
            { reason = "the part already moves on another joint"; return null; }
            Transform movedPart = FindGhostPartTransform(build.root, pid);
            if (movedPart == null) { reason = "part not drawn"; return null; }
            if (!TryParseVector3(GetPartPositionRaw(build.partNodes[moved]), out Vector3 position))
            { reason = "no part pose in the snapshot"; return null; }

            var info = new RoboticGhostInfo
            {
                partPersistentId = pid,
                moduleIndex = moduleIndex,
                moduleName = JointTurnModuleName,
                axisLocal = way.normalized,
                stowedRot = Quaternion.identity,
                visualMode = RoboticVisualMode.Linear,
                servoAttachConfig = ServoAttachConfig.ForWholePart(),
                hasSnapshotGeometryPose = true,
                snapshotGeometryRot = Quaternion.identity,
                turnPivot = new GameObject(TurnPivotNamePrefix + pid + "_" + moduleIndex).transform,
            };
            info.turnPivot.SetParent(movedPart.parent, false);
            info.turnPivot.localPosition = position;
            info.servoTransform = new GameObject("moving").transform;
            info.servoTransform.SetParent(info.turnPivot, false);
            StandAt(info, firstMetres);
            build.servoAttachConfigsByPartIndex[moved] = info.servoAttachConfig;
            reason = null;
            return info;
        }

        /// <summary>Which way the moved part goes, in the ship's frame.</summary>
        private static bool TryFindWeldWay(ConfigNode[] parts, int moved, List<PartEvent> events,
            out Vector3 way, out string reason)
        {
            way = Vector3.zero;
            reason = "no part pose in the snapshot";
            if (JointTurn.TryFindWeldPorts(parts, moved, index => IsDockingPort(parts[index]),
                    out int port, out int farPort))
            {
                if (!TryParseVector3(GetPartPositionRaw(parts[port]), out Vector3 portPosition)
                    || !TryParseVector3(GetPartPositionRaw(parts[farPort]), out Vector3 farPosition)) return false;
                way = farPosition - portPosition;
                return way.sqrMagnitude >= 0.000001f;
            }
            if (!JointTurn.TryFindGluedPart(parts, moved, events, out int gone, out string movedNode, out string stayingNode))
            { reason = "nothing before it in the snapshot went with the weld"; return false; }
            Part prefab = ResolveAvailablePart(TryExtractPartName(parts[gone].GetValue("name")))?.partPrefab;
            AttachNode from = prefab == null ? null : JointTurnPoll.FindNode(prefab, movedNode);
            AttachNode to = prefab == null ? null : JointTurnPoll.FindNode(prefab, stayingNode);
            if (from == null || to == null) { reason = "the part that went has no such nodes"; return false; }
            if (!TryParseQuaternion(GetPartRotationRaw(parts[gone]), out Quaternion rotation)) return false;
            way = rotation * (to.position - from.position);
            return way.sqrMagnitude >= 0.000001f;
        }

        private static bool IsDockingPort(ConfigNode partNode)
        {
            Part prefab = ResolveAvailablePart(TryExtractPartName(partNode.GetValue("name")))?.partPrefab;
            return prefab != null && prefab.FindModuleImplementing<ModuleDockingNode>() != null;
        }

        private static void StandAt(RoboticGhostInfo info, float degrees)
        {
            info.spawnValue = info.builtValue = degrees;
            info.hasSnapshotBaseline = true;
            GhostPlaybackLogic.ApplyRoboticSpawnBaseline(info);
        }

        /// <summary>The node of a joint channel on the part's prefab, and who the snapshot says is on the other side.</summary>
        private static bool TryReadTurnNode(Part prefab, ConfigNode partNode, int moduleIndex,
            out Vector3 position, out Vector3 axis, out string nodeName, out uint partnerFlightId)
        {
            position = axis = Vector3.zero;
            nodeName = null;
            partnerFlightId = 0;
            if (JointTurn.IsPortJoint(moduleIndex))
            {
                if (!TryFindPort(prefab, partNode, moduleIndex - JointTurn.PortJointBase,
                        out ModuleDockingNode port, out ConfigNode saved)) return false;
                uint.TryParse(saved?.GetValue("dockUId"), NumberStyles.Integer, CultureInfo.InvariantCulture,
                    out partnerFlightId);
                return JointTurnPoll.TryReadPortNode(prefab, port, out position, out axis);
            }
            int ordinal = moduleIndex - JointTurn.NodeJointBase;
            for (int m = 0; m < prefab.Modules.Count; m++)
            {
                PartModule module = prefab.Modules[m];
                if (module == null || module.moduleName != JointTurnPoll.NodeRotateModuleName || ordinal-- > 0) continue;
                TryGetModuleStringField(module, JointTurnPoll.NodeRotateNodeField, out nodeName);
                AttachNode node = JointTurnPoll.FindNode(prefab, nodeName);
                if (node == null || node.orientation.sqrMagnitude < 0.0001f) return false;
                position = node.position;
                axis = node.orientation.normalized;
                uint.TryParse(FindSavedModule(partNode, module.moduleName, moduleIndex - JointTurn.NodeJointBase)
                    ?.GetValue(JointTurnPoll.NodeRotatePartnerField), NumberStyles.Integer,
                    CultureInfo.InvariantCulture, out partnerFlightId);
                return true;
            }
            return false;
        }

        /// <summary>The docking port with this number on the prefab (a mod's port class counts too),
        /// and its saved module: the one with the same place among those of its own name.</summary>
        private static bool TryFindPort(Part prefab, ConfigNode partNode, int ordinal,
            out ModuleDockingNode port, out ConfigNode saved)
        {
            port = null;
            saved = null;
            for (int m = 0; m < prefab.Modules.Count; m++)
            {
                if (!(prefab.Modules[m] is ModuleDockingNode candidate) || ordinal-- > 0) continue;
                port = candidate;
                int sameName = 0;
                for (int before = 0; before < m; before++)
                    if (prefab.Modules[before]?.moduleName == candidate.moduleName) sameName++;
                saved = FindSavedModule(partNode, candidate.moduleName, sameName);
                return true;
            }
            return false;
        }

        private static ConfigNode FindSavedModule(ConfigNode partNode, string moduleName, int ordinal)
        {
            foreach (ConfigNode module in partNode.GetNodes("MODULE"))
                if (module.GetValue("name") == moduleName && ordinal-- == 0) return module;
            return null;
        }

        private static RoboticGhostInfo TryBuildPortRing(PendingGhostVisualBuild build, int partIndex,
            uint pid, int moduleIndex, float firstDegrees, out string reason)
        {
            ConfigNode partNode = build.partNodes[partIndex];
            Part prefab = ResolveAvailablePart(TryExtractPartName(partNode.GetValue("name")))?.partPrefab;
            if (prefab == null) { reason = "no part prefab"; return null; }
            if (!TryFindPort(prefab, partNode, moduleIndex - JointTurn.PortRingBase, out ModuleDockingNode port, out _)
                || !JointTurnPoll.TryReadPortRing(prefab, port, out Transform rest, out Vector3 axis))
            { reason = "the port has no turning ring"; return null; }
            Transform part = FindGhostPartTransform(build.root, pid);
            // A ring that carries no mesh is not in the ghost: there is nothing to turn.
            Transform ring = part != null ? FindDescendant(part, port.rotationTransformName) : null;
            if (ring == null) { reason = "ring not drawn"; return null; }
            var info = new RoboticGhostInfo
            {
                partPersistentId = pid,
                moduleIndex = moduleIndex,
                moduleName = JointTurnModuleName,
                servoTransform = ring,
                axisLocal = axis,
                stowedPos = ring.localPosition,
                stowedRot = rest.localRotation,
                visualMode = RoboticVisualMode.Rotational,
            };
            StandAt(info, firstDegrees);
            reason = null;
            return info;
        }

        private static Transform FindDescendant(Transform root, string name)
        {
            for (int i = 0; i < root.childCount; i++)
            {
                Transform child = root.GetChild(i);
                Transform found = child.name == name ? child : FindDescendant(child, name);
                if (found != null) return found;
            }
            return null;
        }

        /// <summary>Turns the ring of every port that was saved docked at an angle and does not turn in
        /// the recording. Its pose never changes, so it needs no playback info.</summary>
        private static int PoseSavedRings(PendingGhostVisualBuild build, Dictionary<ulong, float> turns)
        {
            int posed = 0;
            foreach (int partIndex in build.turningPortIndices)
            {
                ConfigNode partNode = build.partNodes[partIndex];
                uint pid = ReadSnapshotPartPid(partNode);
                int ordinal = 0;
                foreach (ConfigNode module in partNode.GetNodes("MODULE"))
                {
                    if (module.GetValue("name") != nameof(ModuleDockingNode)) continue;
                    int moduleIndex = JointTurn.PortRingBase + ordinal++;
                    float degrees = JointTurn.SavedRingDegrees(module);
                    if (degrees == 0f || !JointTurn.IsPortRing(moduleIndex) || (turns != null
                            && turns.ContainsKey(FlightRecorder.EncodeEngineKey(pid, moduleIndex)))) continue;
                    if (TryBuildPortRing(build, partIndex, pid, moduleIndex, degrees, out _) != null) posed++;
                }
            }
            return posed;
        }
    }
}
