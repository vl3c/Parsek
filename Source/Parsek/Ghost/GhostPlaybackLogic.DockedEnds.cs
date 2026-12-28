using System.Collections.Generic;
using System.Globalization;
using System.Runtime.CompilerServices;
using UnityEngine;

namespace Parsek
{
    /// <summary>
    /// One arm of a ghost that changed the end it hangs by (<see cref="DockedEndSwitch"/>): the arm's
    /// objects under the part container and the shift that keeps its holding end in place.
    /// </summary>
    internal sealed class GhostDockedArm
    {
        /// <summary>The arm: what hung below the end that let go first, in the ghost's snapshot.</summary>
        internal HashSet<uint> partPids;
        /// <summary>The arm's parts and the pivots of its Infernal Robotics joints, all direct
        /// children of the part container.</summary>
        internal List<Transform> members;
        internal bool holds;
        internal DockedEndSwitch current;
        internal Transform holding;
        internal Transform on;
        /// <summary>The shift the members stand at now, against where their joints alone put them.</summary>
        internal Vector3 shiftPos = Vector3.zero;
        internal Quaternion shiftRot = Quaternion.identity;
        /// <summary>The member no joint of the arm moves (the top part, or that part's pivot when it
        /// is a servo itself) and the pose the last shift left it at. Standing elsewhere, it was posed
        /// afresh by a joint that carries the whole arm, and no shift is on the arm any more.</summary>
        internal Transform top;
        internal Vector3 topPos;
        internal Quaternion topRot = Quaternion.identity;
    }

    // An arm that hangs by its other end (DockedEndSwitch). The ghost keeps the part tree of its
    // snapshot: the joints go on moving the parts below them, and the whole arm is then moved as one
    // body so that the end that holds stands where it was recorded on the part it holds. That is the
    // pose the game has, because turning the tree round changes no joint's value.
    internal static partial class GhostPlaybackLogic
    {
        private const float DockedArmPosEpsilon = 1e-5f;
        private const float DockedArmRotEpsilon = 1e-6f;

        /// <summary>The walk starts over: every arm hangs as in the snapshot until its event.</summary>
        internal static void RestartDockedArms(GhostPlaybackState state)
        {
            if (state == null) return;
            if (state.snapshotPartTree != null)
            {
                state.partTree = state.snapshotPartTree;
                state.snapshotPartTree = null;
            }
            if (state.dockedArms == null) return;
            for (int i = 0; i < state.dockedArms.Count; i++)
                state.dockedArms[i].holds = false;
        }

        internal static GhostPartEventOutcome ApplyDockedEndSwitchEvent(GhostPlaybackState state, PartEvent evt)
        {
            if (state?.ghost == null) return GhostPartEventOutcome.NoFamilyState;
            if (!DockedEndSwitch.TryParse(evt, out DockedEndSwitch s))
            {
                ParsekLog.VerboseRateLimited("GhostVisual", $"docked-end-unreadable-{evt.partPersistentId}",
                    $"Docked end switch unreadable: pid={evt.partPersistentId} details='{evt.partName ?? "(null)"}'");
                return GhostPartEventOutcome.NoResolvedVisual;
            }
            HashSet<uint> parts = CollectSubtree(state.partTree, s.ReleasedPid);
            Dictionary<uint, List<uint>> rehung = RehangArm(state.partTree, s.ReleasedPid, s.HoldingPid, s.OnPid);
            if (rehung == null)
            {
                // A snapshot taken after the switch already hangs the arm by this end.
                ParsekLog.VerboseRateLimited("GhostVisual", $"docked-end-not-below-{s.HoldingPid}",
                    $"Docked end switch not drawn: holding pid={s.HoldingPid} is not below released " +
                    $"pid={s.ReleasedPid} in the ghost's part tree (armParts={parts.Count})");
                return GhostPartEventOutcome.NoInfoForPart;
            }
            // What comes off with a part from here on goes by the arm's new end too.
            if (state.snapshotPartTree == null) state.snapshotPartTree = state.partTree;
            state.partTree = rehung;
            return ApplyDockedEndSwitchCore(state, s, parts, evt.ut);
        }

        [MethodImpl(MethodImplOptions.NoInlining)]
        private static GhostPartEventOutcome ApplyDockedEndSwitchCore(
            GhostPlaybackState state, DockedEndSwitch s, HashSet<uint> parts, double eventUT)
        {
            GhostDockedArm arm = FindDockedArm(state.dockedArms, s.ReleasedPid, s.HoldingPid);
            bool built = arm == null;
            if (built)
            {
                arm = new GhostDockedArm
                {
                    partPids = parts,
                    members = CollectArmMembers(state, parts),
                    top = FindArmTop(state, s.ReleasedPid),
                };
                if (arm.top != null)
                {
                    arm.topPos = arm.top.localPosition;
                    arm.topRot = arm.top.localRotation;
                }
            }

            Transform holding = GhostVisualBuilder.FindGhostPartTransform(state.ghost, s.HoldingPid);
            Transform on = GhostVisualBuilder.FindGhostPartTransform(state.ghost, s.OnPid);
            if (holding == null || on == null || holding.parent != on.parent)
            {
                ParsekLog.VerboseRateLimited("GhostVisual", $"docked-end-no-visual-{s.HoldingPid}",
                    $"Docked end switch not drawn: holding pid={s.HoldingPid} drawn={holding != null} " +
                    $"on pid={s.OnPid} drawn={on != null}");
                return GhostPartEventOutcome.NoResolvedVisual;
            }
            if (built)
            {
                if (state.dockedArms == null) state.dockedArms = new List<GhostDockedArm>();
                state.dockedArms.Add(arm);
            }
            arm.current = s;
            arm.holding = holding;
            arm.on = on;
            arm.holds = true;
            ParsekLog.Verbose("GhostVisual", string.Format(CultureInfo.InvariantCulture,
                "Docked end switched: holding pid={0} on pid={1} released pid={2} armParts={3} members={4} ut={5:F2} " +
                "(vessel='{6}')", s.HoldingPid, s.OnPid, s.ReleasedPid, arm.partPids.Count, arm.members.Count,
                eventUT, state.vesselName ?? "unknown"));
            return GhostPartEventOutcome.Applied;
        }

        /// <summary>The arm both parts belong to, or null (the first switch of an arm).</summary>
        internal static GhostDockedArm FindDockedArm(List<GhostDockedArm> arms, uint releasedPid, uint holdingPid)
        {
            for (int i = 0; arms != null && i < arms.Count; i++)
                if (arms[i].partPids.Contains(releasedPid) && arms[i].partPids.Contains(holdingPid)) return arms[i];
            return null;
        }

        /// <summary>A part and everything below it in a parent -> children map. Pure.</summary>
        internal static HashSet<uint> CollectSubtree(Dictionary<uint, List<uint>> tree, uint topPid)
        {
            var found = new HashSet<uint>();
            var open = new Stack<uint>();
            open.Push(topPid);
            while (open.Count > 0)
            {
                uint pid = open.Pop();
                if (!found.Add(pid) || tree == null || !tree.TryGetValue(pid, out List<uint> children)) continue;
                for (int i = 0; i < children.Count; i++) open.Push(children[i]);
            }
            return found;
        }

        /// <summary>
        /// The parent -> children map after an arm let go by <paramref name="releasedPid"/>, its top
        /// until now, and hangs by <paramref name="holdingPid"/> on <paramref name="onPid"/>: the
        /// links between the two turned round. A new map (the given one is the snapshot's), or null
        /// when the holding part is not below the released one or the held part is. Pure.
        /// </summary>
        internal static Dictionary<uint, List<uint>> RehangArm(
            Dictionary<uint, List<uint>> tree, uint releasedPid, uint holdingPid, uint onPid)
        {
            if (tree == null || onPid == holdingPid) return null;
            var parentOf = new Dictionary<uint, uint>();
            var rehung = new Dictionary<uint, List<uint>>(tree.Count);
            foreach (KeyValuePair<uint, List<uint>> kv in tree)
            {
                rehung[kv.Key] = new List<uint>(kv.Value);
                for (int i = 0; i < kv.Value.Count; i++) parentOf[kv.Value[i]] = kv.Key;
            }
            for (uint pid = onPid; ; pid = parentOf[pid])
            {
                if (pid == releasedPid) return null;
                if (!parentOf.ContainsKey(pid)) break;
            }

            var path = new List<uint> { holdingPid };
            while (path[path.Count - 1] != releasedPid)
            {
                if (!parentOf.TryGetValue(path[path.Count - 1], out uint parent)) return null;
                path.Add(parent);
            }
            if (parentOf.TryGetValue(releasedPid, out uint oldParent)) rehung[oldParent].Remove(releasedPid);
            for (int i = 0; i + 1 < path.Count; i++)
            {
                rehung[path[i + 1]].Remove(path[i]);
                AddChild(rehung, path[i], path[i + 1]);
            }
            AddChild(rehung, onPid, holdingPid);
            return rehung;
        }

        private static void AddChild(Dictionary<uint, List<uint>> tree, uint parent, uint child)
        {
            if (!tree.TryGetValue(parent, out List<uint> children)) tree[parent] = children = new List<uint>();
            children.Add(child);
        }

        [MethodImpl(MethodImplOptions.NoInlining)]
        private static List<Transform> CollectArmMembers(GhostPlaybackState state, HashSet<uint> parts)
        {
            var members = new List<Transform>();
            foreach (uint pid in parts)
            {
                Transform part = GhostVisualBuilder.FindGhostPartTransform(state.ghost, pid);
                if (part != null) members.Add(part);
            }
            if (state.roboticInfos == null) return members;
            foreach (RoboticGhostInfo info in state.roboticInfos.Values)
                if (info?.infernalJoint?.pivot != null && parts.Contains(info.partPersistentId))
                    members.Add(info.infernalJoint.pivot);
            return members;
        }

        [MethodImpl(MethodImplOptions.NoInlining)]
        private static Transform FindArmTop(GhostPlaybackState state, uint topPid)
        {
            if (state.roboticInfos != null)
                foreach (RoboticGhostInfo info in state.roboticInfos.Values)
                    if (info?.infernalJoint?.pivot != null && info.partPersistentId == topPid)
                        return info.infernalJoint.pivot;
            return GhostVisualBuilder.FindGhostPartTransform(state.ghost, topPid);
        }

        /// <summary>
        /// Puts every arm where its holding end says, and an arm that no longer (or not yet) hangs by
        /// another end back where its joints put it. Runs after the last joint write of a frame; an
        /// arm that already stands right costs one compare. An arm carried by a joint that is not its
        /// own is posed afresh by that joint, which is why the shift is measured, never assumed.
        /// </summary>
        internal static void HoldDockedArms(GhostPlaybackState state)
        {
            if (state?.dockedArms == null) return;
            for (int i = 0; i < state.dockedArms.Count; i++)
                HoldDockedArm(state.dockedArms[i]);
        }

        [MethodImpl(MethodImplOptions.NoInlining)]
        private static void HoldDockedArm(GhostDockedArm arm)
        {
            Vector3 movePos;
            Quaternion moveRot;
            if (arm.top != null && !IsNoMove(arm.top.localPosition - arm.topPos,
                    arm.top.localRotation * UnitQuaternionInverse(arm.topRot)))
            {
                arm.shiftPos = Vector3.zero;
                arm.shiftRot = Quaternion.identity;
            }
            if (arm.holds)
            {
                if (arm.holding == null || arm.on == null) return;
                ComputeDockedArmMove(arm.on.localPosition, arm.on.localRotation, arm.current.Pos, arm.current.Rot,
                    arm.holding.localPosition, arm.holding.localRotation, out movePos, out moveRot);
            }
            else
            {
                moveRot = UnitQuaternionInverse(arm.shiftRot);
                movePos = -(moveRot * arm.shiftPos);
            }
            if (IsNoMove(movePos, moveRot)) return;

            for (int i = 0; i < arm.members.Count; i++)
            {
                Transform t = arm.members[i];
                if (t == null) continue;
                t.localPosition = moveRot * t.localPosition + movePos;
                t.localRotation = moveRot * t.localRotation;
            }
            if (arm.holds)
            {
                arm.shiftPos = moveRot * arm.shiftPos + movePos;
                arm.shiftRot = Normalized(moveRot * arm.shiftRot);
            }
            else
            {
                arm.shiftPos = Vector3.zero;
                arm.shiftRot = Quaternion.identity;
            }
            if (arm.top == null) return;
            arm.topPos = arm.top.localPosition;
            arm.topRot = arm.top.localRotation;
        }

        /// <summary>
        /// The rigid move (container frame) that takes the holding part from where it stands to its
        /// recorded pose on the part it holds. Pure.
        /// </summary>
        internal static void ComputeDockedArmMove(
            Vector3 onPos, Quaternion onRot, Vector3 relPos, Quaternion relRot,
            Vector3 holdingPos, Quaternion holdingRot, out Vector3 movePos, out Quaternion moveRot)
        {
            moveRot = Normalized(onRot * relRot * UnitQuaternionInverse(holdingRot));
            movePos = onPos + onRot * relPos - moveRot * holdingPos;
        }

        private static bool IsNoMove(Vector3 pos, Quaternion rot)
        {
            // Of a rotation by a small angle, x, y and z are half of it; w cannot show it in a float.
            return pos.sqrMagnitude < DockedArmPosEpsilon * DockedArmPosEpsilon
                && rot.x * rot.x + rot.y * rot.y + rot.z * rot.z < DockedArmRotEpsilon * DockedArmRotEpsilon;
        }

        private static Quaternion Normalized(Quaternion q)
        {
            float norm = (float)System.Math.Sqrt(q.x * q.x + q.y * q.y + q.z * q.z + q.w * q.w);
            return norm > 1e-6f ? new Quaternion(q.x / norm, q.y / norm, q.z / norm, q.w / norm) : Quaternion.identity;
        }
    }
}
