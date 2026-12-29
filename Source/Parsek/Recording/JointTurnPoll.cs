using System;
using System.Collections.Generic;
using System.Globalization;
using System.Runtime.CompilerServices;
using UnityEngine;

namespace Parsek
{
    /// <summary>What one recorder knows of the turning docked parts of one vessel.</summary>
    internal sealed class JointTurnState
    {
        internal Vessel vessel;
        internal int partCount;
        internal List<JointTurnSource> sources;
        internal readonly Dictionary<ulong, JointTurnTrack> tracks = new Dictionary<ulong, JointTurnTrack>();
        /// <summary>The joint now turning a part, so two modules on one joint record it once.</summary>
        internal readonly Dictionary<uint, ulong> turningChildren = new Dictionary<uint, ulong>();
    }

    /// <summary>One docking port, one <c>ModuleNodeRotate</c> of the Dock Rotate mod, or one trailer hitch.</summary>
    internal sealed class JointTurnSource
    {
        internal Part part;
        /// <summary>The number among its kind on the part, below <see cref="JointTurn.ChannelsPerKind"/>.</summary>
        internal int ordinal;
        /// <summary>The node's axis in the part's frame, read from the part's prefab as the ghost builder does.</summary>
        internal Vector3 axis;
        internal ModuleDockingNode port;
        /// <summary>The Dock Rotate module of the part, or null.</summary>
        internal PartModule dockRotate;
        internal AttachNode node;
        /// <summary>The hitch module (<see cref="HitchBend"/>) and the attach nodes of its two ends.</summary>
        internal PartModule hitch;
        internal AttachNode[] hitchNodes;
        internal Transform ring;
        internal Quaternion ringRest;
        internal Vector3 ringAxis;

        /// <summary>How long after its last movement a ring still counts as turning: a poll between two
        /// physics steps sees no movement in the middle of a turn.</summary>
        internal const double RingPauseSeconds = 0.25;
        private Quaternion ringSeen;
        private double ringMovedUT = double.NaN;

        /// <summary>
        /// The ring turns: its port says so and the ring moves. The port's word alone can stay on for
        /// good (<see cref="JointTurnPoll.PortTurnsItsJoint"/>), and stock also leaves it on after an
        /// undock in the middle of a turn. Nothing but the port moves a ring, so it never flexes.
        /// </summary>
        internal bool RingTurns(bool portSaysSo, Quaternion now, double ut)
        {
            if (!portSaysSo) { ringMovedUT = double.NaN; return false; }
            if (double.IsNaN(ringMovedUT) || !now.Equals(ringSeen)) ringMovedUT = ut;
            ringSeen = now;
            return ut - ringMovedUT < RingPauseSeconds;
        }
    }

    /// <summary>
    /// Reads docked parts that turn against each other (<see cref="JointTurn"/>), for the active and
    /// the background recorder alike. The angle is measured on the parts themselves; the modules are
    /// asked only whether they turn.
    /// </summary>
    internal static class JointTurnPoll
    {
        internal const string DockRotateModuleName = "ModuleDockRotate";
        internal const string NodeRotateModuleName = "ModuleNodeRotate";
        internal const string NodeRotateNodeField = "rotatingNodeName";
        /// <summary>Public, and written by the mod every frame: true from the start of a turn to its end.</summary>
        internal const string MovingField = "angleIsMoving";
        internal const string NodeRotatePartnerField = "otherPartFlightID";

        /// <summary>Appends the servo events of this physics frame. Costs one flag read for each
        /// docking port while nothing turns, and nothing on a vessel without ports.</summary>
        internal static void Poll(Vessel v, JointTurnState state, HashSet<ulong> activeKeys,
            Dictionary<ulong, float> lastValues, double ut, PartPollSink sink)
        {
            if (v == null || v.parts == null) return;
            if (!ReferenceEquals(state.vessel, v) || state.partCount != v.parts.Count)
            {
                if (ReferenceEquals(state.vessel, v) && state.tracks.Count > 0)
                    EndTurnsOfPartsGone(state, PartPids(v), activeKeys, lastValues, ut, sink);
                state.vessel = v;
                state.partCount = v.parts.Count;
                state.sources = FindSources(v, sink);
            }
            for (int i = 0; state.sources != null && i < state.sources.Count; i++)
            {
                JointTurnSource source = state.sources[i];
                if (source.part == null || !ReferenceEquals(source.part.vessel, v)) continue;
                if (source.hitch != null)
                {
                    PollHitch(state, source, activeKeys, lastValues, ut, sink);
                    continue;
                }
                PollJoint(state, source, activeKeys, lastValues, ut, sink);
                if (source.ring != null)
                    PollRing(state, source, activeKeys, lastValues, ut, sink);
            }
        }

        /// <summary>
        /// Ends every running turn of a part that is no longer among <paramref name="partPids"/>, at the
        /// angle it had: what leaves takes its joint along. The active recorder calls it before it
        /// forgets the servos of departed parts, which happens inside the undock itself.
        /// </summary>
        internal static void EndTurnsOfPartsGone(JointTurnState state, HashSet<uint> partPids,
            HashSet<ulong> activeKeys, Dictionary<ulong, float> lastValues, double ut, PartPollSink sink)
        {
            foreach (KeyValuePair<ulong, JointTurnTrack> turn in state.tracks)
            {
                PartModuleKey.Decode(turn.Key, out uint pid, out int _);
                if (partPids.Contains(pid)) continue;
                PartEvent? evt = turn.Value.End(turn.Key, ut, activeKeys, lastValues);
                if (evt.HasValue) Record(evt.Value, null, sink);
            }
        }

        private static HashSet<uint> PartPids(Vessel v)
        {
            var pids = new HashSet<uint>();
            for (int i = 0; i < v.parts.Count; i++)
                if (v.parts[i] != null) pids.Add(v.parts[i].persistentId);
            return pids;
        }

        private static ulong JointKey(JointTurnSource source) => PartModuleKey.Encode(source.part.persistentId,
            (source.port != null ? JointTurn.PortJointBase : JointTurn.NodeJointBase) + source.ordinal);

        private static ulong RingKey(JointTurnSource source)
            => PartModuleKey.Encode(source.part.persistentId, JointTurn.PortRingBase + source.ordinal);

        private static void PollJoint(JointTurnState state, JointTurnSource source,
            HashSet<ulong> activeKeys, Dictionary<ulong, float> lastValues, double ut, PartPollSink sink)
        {
            Part other = source.port != null ? DockedParent(source) : NodePartner(source);
            bool signal = other != null && (source.port != null
                // The mod says so on both ports of a pair (they share one JointMotion).
                ? PortTurnsItsJoint(source.port) || PortTurnsItsJoint(source.port.otherNode)
                    || IsMoving(source.dockRotate)
                : IsMoving(source.dockRotate));
            ulong key = JointKey(source);
            if (!signal && !activeKeys.Contains(key)) { Forget(state, key); return; }

            uint child = other == null ? 0u
                : (ReferenceEquals(source.part.parent, other) ? source.part : other).persistentId;
            if (child != 0u)
            {
                if (state.turningChildren.TryGetValue(child, out ulong turning) && turning != key
                    && activeKeys.Contains(turning)) return;
                state.turningChildren[child] = key;
            }
            float degrees = other == null ? 0f
                : JointTurn.JointAngleDegrees(RotationOf(source.part), RotationOf(other), source.axis);
            Step(state, key, source.part, other, signal, other != null, degrees, activeKeys, lastValues, ut, sink);
        }

        private static void PollRing(JointTurnState state, JointTurnSource source,
            HashSet<ulong> activeKeys, Dictionary<ulong, float> lastValues, double ut, PartPollSink sink)
        {
            ulong key = RingKey(source);
            bool signal = source.RingTurns(source.port.IsRotating, source.ring.localRotation, ut);
            if (!signal && !activeKeys.Contains(key)) { Forget(state, key); return; }
            float degrees = JointTurn.TwistDegrees(
                JointTurn.Conjugate(source.ringRest) * source.ring.localRotation, source.ringAxis);
            Step(state, key, source.part, null, signal, true, degrees, activeKeys, lastValues, ut, sink);
        }

        /// <summary>
        /// The bend of a hitch, read where the mod keeps it: its module works it out every physics step
        /// against the parent's end, and saves the same number, so the snapshot and the events agree.
        /// </summary>
        private static void PollHitch(JointTurnState state, JointTurnSource source,
            HashSet<ulong> activeKeys, Dictionary<ulong, float> lastValues, double ut, PartPollSink sink)
        {
            Part parent = source.part.parent;
            int end = parent == null ? -1
                : ReferenceEquals(source.hitchNodes[0]?.attachedPart, parent) ? 0
                : ReferenceEquals(source.hitchNodes[1]?.attachedPart, parent) ? 1 : -1;
            Vector3 bend = Vector3.zero;
            bool readable = end >= 0 && Field(source.hitch, HitchBend.BendFields[end]) is Quaternion q
                && IsTurn(q, out bend);
            for (int c = 0; c < HitchBend.Channels; c++)
                Step(state, PartModuleKey.Encode(source.part.persistentId, HitchBend.FirstChannel + c),
                    source.part, parent, false, readable, bend[c], activeKeys, lastValues, ut, sink);
        }

        private static bool IsTurn(Quaternion q, out Vector3 bend)
        {
            bend = HitchBend.ToVector(q);
            return q.x * q.x + q.y * q.y + q.z * q.z + q.w * q.w > 0.5f;
        }

        /// <summary>
        /// A docked port turns the joint: it says so and has not reached its angle yet. Stock clears
        /// <c>IsRotating</c> once it has (<c>UpdateAlignmentRotation</c>), but KSPCommunityFixes
        /// (<c>DockingPortRotationDriftAndFixes</c>) drives both ports from the child's side and leaves
        /// it on at the parent's port for good. Both keep <c>driveTargetAngle</c> right on both ports.
        /// </summary>
        internal static bool PortTurnsItsJoint(ModuleDockingNode port)
            => port != null && TurnsItsJoint(port.IsRotating, port.driveTargetAngle, port.JointTargetAngle);

        internal static bool TurnsItsJoint(bool portSaysSo, float driven, float target)
            => portSaysSo && !driven.Equals(target);

        /// <summary>A joint at rest keeps no track, so its next turn starts from where it then stands.</summary>
        private static void Forget(JointTurnState state, ulong key)
        {
            if (state.tracks.Count > 0) state.tracks.Remove(key);
        }

        private static void Step(JointTurnState state, ulong key, Part part, Part other, bool signal, bool readable,
            float degrees, HashSet<ulong> activeKeys, Dictionary<ulong, float> lastValues, double ut, PartPollSink sink)
        {
            if (!state.tracks.TryGetValue(key, out JointTurnTrack track))
                state.tracks[key] = track = new JointTurnTrack(HitchBend.IsChannel((int)(key & 0xFF)));
            PartEvent? evt = track.Step(key, part.partInfo?.name ?? "unknown", signal, readable, degrees, ut,
                activeKeys, lastValues);
            if (evt.HasValue) Record(evt.Value, other, sink);
        }

        private static void Record(PartEvent evt, Part other, PartPollSink sink)
        {
            sink.Events.Add(evt);
            bool hitch = HitchBend.IsChannel(evt.moduleIndex);
            string line = string.Format(CultureInfo.InvariantCulture,
                "Part event: {0} '{1}' pid={2} midx={3} val={4:F3} ({5}{6}){7}",
                evt.eventType, evt.partName, evt.partPersistentId, evt.moduleIndex,
                evt.value, JointTurn.IsPortRing(evt.moduleIndex) ? "port ring" : hitch ? "hitch bend" : "joint turn",
                other != null ? " against '" + other.partInfo?.name + "' pid=" + other.persistentId : "",
                sink.EventSuffix());
            // A hitch swings all the time its rover drives, so it writes a line every five seconds.
            if (hitch) ParsekLog.VerboseRateLimited(sink.Tag, "hitch-bend-" + evt.partPersistentId, line, 5.0);
            else ParsekLog.Verbose(sink.Tag, line);
        }

        /// <summary>The parent part when this port is the child side of a docked pair, else null: the
        /// pair is recorded once, on the part that hangs on the other.</summary>
        private static Part DockedParent(JointTurnSource source)
        {
            ModuleDockingNode partner = source.port.otherNode;
            Part parent = source.part.parent;
            return partner != null && parent != null && ReferenceEquals(partner.part, parent) ? parent : null;
        }

        private static Part NodePartner(JointTurnSource source)
        {
            Part partner = source.node.attachedPart;
            // The mod finds the partner by its saved flight id where stock lost the node's link.
            if (partner == null && Field(source.dockRotate, NodeRotatePartnerField) is uint id && id != 0u)
            {
                if (source.part.parent != null && source.part.parent.flightID == id) return source.part.parent;
                for (int i = 0; i < source.part.children.Count; i++)
                    if (source.part.children[i].flightID == id) return source.part.children[i];
            }
            if (partner == null) return null;
            return ReferenceEquals(source.part.parent, partner) || ReferenceEquals(partner.parent, source.part)
                ? partner : null;
        }

        private static bool IsMoving(PartModule module) => Field(module, MovingField) is bool moving && moving;

        private static object Field(PartModule module, string name)
            => module != null ? module.Fields[name]?.GetValue(module) : null;

        [MethodImpl(MethodImplOptions.NoInlining)]
        private static Quaternion RotationOf(Part part) => part.transform.rotation;

        // ------------------------------------------------------------------ what a vessel has

        private static List<JointTurnSource> FindSources(Vessel v, PartPollSink sink)
        {
            List<JointTurnSource> found = null;
            int rings = 0, hitches = 0;
            for (int i = 0; i < v.parts.Count; i++)
            {
                Part part = v.parts[i];
                Part prefab = part != null ? part.partInfo?.partPrefab : null;
                if (prefab == null) continue;
                PartModule dockRotate = null;
                int ports = 0, nodes = 0;
                bool hitched = false;
                for (int m = 0; m < part.Modules.Count; m++)
                    if (part.Modules[m] != null && part.Modules[m].moduleName == DockRotateModuleName)
                        dockRotate = part.Modules[m];
                for (int m = 0; m < part.Modules.Count; m++)
                {
                    PartModule module = part.Modules[m];
                    JointTurnSource source = null;
                    if (module is ModuleDockingNode port)
                    {
                        int ordinal = ports++;
                        // Either port of a pair can turn it, so a port that cannot turn itself is
                        // kept too; its joint is read only when the other one says that it turns.
                        if (ordinal < JointTurn.ChannelsPerKind
                            && TryReadPortNode(prefab, port, out _, out Vector3 axis))
                        {
                            source = new JointTurnSource
                            {
                                ordinal = ordinal,
                                axis = axis,
                                port = port,
                                // The mod turns a part's first port only (ModuleDockRotate.setupLocalAxis).
                                dockRotate = ordinal == 0 ? dockRotate : null,
                            };
                            if (TryReadPortRing(prefab, port, out Transform rest, out source.ringAxis))
                            {
                                source.ring = part.FindModelTransform(port.rotationTransformName);
                                source.ringRest = rest.localRotation;
                                if (source.ring != null) rings++;
                            }
                        }
                    }
                    else if (module != null && module.moduleName == NodeRotateModuleName)
                    {
                        int ordinal = nodes++;
                        AttachNode node = FindNode(part, Field(module, NodeRotateNodeField) as string);
                        // The mod leaves its node modules off on a part that has the port module.
                        if (dockRotate == null && ordinal < JointTurn.ChannelsPerKind && node != null
                            && node.orientation.sqrMagnitude > 0.0001f)
                            source = new JointTurnSource
                            {
                                ordinal = ordinal,
                                axis = node.orientation.normalized,
                                node = node,
                                dockRotate = module,
                            };
                    }
                    else if (module != null && module.moduleName == HitchBend.ModuleName && !hitched
                        && HitchBend.TryReadPair(Field(module, HitchBend.NodesField) as string,
                            out string firstNode, out string secondNode))
                    {
                        hitched = true;
                        hitches++;
                        source = new JointTurnSource
                        {
                            hitch = module,
                            hitchNodes = new[] { FindNode(part, firstNode), FindNode(part, secondNode) },
                        };
                    }
                    if (source == null) continue;
                    source.part = part;
                    if (found == null) found = new List<JointTurnSource>();
                    found.Add(source);
                }
            }
            if (found != null)
                ParsekLog.VerboseRateLimited(sink.Tag, "joint-turn-sources-" + v.persistentId,
                    $"Joint turns: watching {found.Count - hitches} docking port(s) and turning node(s) " +
                    $"and {hitches} trailer hitch(es), {rings} with a turning ring, on vessel pid={v.persistentId}{sink.EventSuffix()}", 60.0);
            return found;
        }

        /// <summary>Where a docking port's node stands in its part, from the part's prefab.</summary>
        [MethodImpl(MethodImplOptions.NoInlining)]
        internal static bool TryReadPortNode(Part prefab, ModuleDockingNode port, out Vector3 position, out Vector3 axis)
        {
            position = axis = Vector3.zero;
            Transform node = string.IsNullOrEmpty(port.nodeTransformName)
                ? null : prefab.FindModelTransform(port.nodeTransformName);
            if (node == null) return false;
            position = prefab.transform.InverseTransformPoint(node.position);
            axis = prefab.transform.InverseTransformDirection(node.forward).normalized;
            return true;
        }

        /// <summary>The turning ring of a docking port with stock rotation: its transform on the
        /// prefab, at rest, and the axis it turns about (<c>ModuleDockingNode.GetRotationAxis</c>).</summary>
        [MethodImpl(MethodImplOptions.NoInlining)]
        internal static bool TryReadPortRing(Part prefab, ModuleDockingNode port, out Transform rest, out Vector3 axis)
        {
            axis = RingAxis(port.rotationAxis);
            rest = port.canRotate && !string.IsNullOrEmpty(port.rotationTransformName)
                ? prefab.FindModelTransform(port.rotationTransformName) : null;
            return rest != null;
        }

        internal static Vector3 RingAxis(string rotationAxis)
        {
            switch (rotationAxis)
            {
                case "X": return Vector3.right;
                case "X-": return Vector3.left;
                case "Y": return Vector3.up;
                case "Y-": return Vector3.down;
                case "Z-": return Vector3.back;
                default: return Vector3.forward;
            }
        }

        /// <summary>The attach node a <c>ModuleNodeRotate</c> turns, found as the mod finds it.</summary>
        internal static AttachNode FindNode(Part part, string nodeName)
        {
            if (string.IsNullOrEmpty(nodeName)) return null;
            return part.FindAttachNode(nodeName)
                ?? (nodeName == JointTurn.SurfaceNodeName ? part.srfAttachNode : null);
        }
    }
}
