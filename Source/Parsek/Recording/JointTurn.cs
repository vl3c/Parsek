using System;
using System.Collections.Generic;
using System.Globalization;
using UnityEngine;

namespace Parsek
{
    // ==========================================================================================
    // Docked parts that turn against each other: a stock docking port with rotation (canRotate) and
    // the Dock Rotate mod. Both turn one PART, with everything attached beyond it, against the part
    // it is docked to, about the axis of a node. The trailer hitches of HitchBend use the same channels.
    //
    // Recorded with the servo events (RoboticMotionStarted / RoboticPositionSample /
    // RoboticMotionStopped) under module numbers a servo never has. This block is the one place that
    // gives them out; docs/dev/dock-undock-recording-structure.md, "Docked parts that turn", has
    // the same table. A build without this code finds no servo under such a number and skips the
    // event, so its ghost keeps the shape of the snapshot.
    // ==========================================================================================
    internal static class JointTurn
    {
        internal const int ChannelsPerKind = 16;

        /// <summary>160-175: the k-th docking port of the CHILD part of a docked pair; value = the
        /// angle of the joint (<see cref="JointAngleDegrees"/>).</summary>
        internal const int PortJointBase = 160;

        /// <summary>176-191: the k-th <c>ModuleNodeRotate</c> (Dock Rotate) of the part that has the
        /// module; value = the angle of the joint at that module's node.</summary>
        internal const int NodeJointBase = 176;

        /// <summary>192-207: the ring of the k-th docking port of a part; value = the ring's angle
        /// against its own part, 0 at the part's rest pose.</summary>
        internal const int PortRingBase = 192;

        // 208-210: the bend of a trailer hitch against its parent (HitchBend.FirstChannel).

        /// <summary>211: the part behind the second port of a weld by Konstruction, or behind what the glue
        /// of Kaboom! takes out (<see cref="JointWeld"/>), which the mod moves up, with every part beyond
        /// it, into the place of what it removes; value = metres from where it stood at first.</summary>
        internal const int WeldSlideIndex = HitchBend.FirstChannel + HitchBend.Channels;

        internal static bool IsWeldSlide(int moduleIndex) => moduleIndex == WeldSlideIndex;

        internal static bool IsPortJoint(int moduleIndex) => InKind(moduleIndex, PortJointBase);
        internal static bool IsPortRing(int moduleIndex) => InKind(moduleIndex, PortRingBase);

        internal static bool IsTurnChannel(int moduleIndex)
            => moduleIndex >= PortJointBase && moduleIndex <= WeldSlideIndex;

        private static bool InKind(int moduleIndex, int kindBase)
            => moduleIndex >= kindBase && moduleIndex < kindBase + ChannelsPerKind;

        /// <summary>The part and module keys of every joint and ring that turns in a recording, each
        /// with its first recorded value (the angle it had until then); null when there is none.</summary>
        internal static Dictionary<ulong, float> FirstValues(List<PartEvent> events)
        {
            Dictionary<ulong, float> first = null;
            for (int i = 0; events != null && i < events.Count; i++)
            {
                PartEvent evt = events[i];
                if (!IsTurnChannel(evt.moduleIndex) || !GhostEventIsServoMotion(evt.eventType)) continue;
                ulong key = PartModuleKey.Encode(evt.partPersistentId, evt.moduleIndex);
                if (first == null) first = new Dictionary<ulong, float>();
                if (!first.ContainsKey(key)) first[key] = evt.value;
            }
            return first;
        }

        /// <summary>True when every joint and ring that turns in <paramref name="next"/> also turns in
        /// <paramref name="previous"/>, so a ghost built for the previous piece can play the next.</summary>
        internal static bool CoveredBy(List<PartEvent> previous, List<PartEvent> next)
        {
            Dictionary<ulong, float> needed = FirstValues(next);
            if (needed == null) return true;
            Dictionary<ulong, float> built = FirstValues(previous);
            if (built == null) return false;
            foreach (ulong key in needed.Keys)
                if (!built.ContainsKey(key) && !HasHitch(built, key)) return false;
            return true;
        }

        /// <summary>A ghost whose hitch bends on one axis can bend it on all three.</summary>
        private static bool HasHitch(Dictionary<ulong, float> built, ulong key)
        {
            PartModuleKey.Decode(key, out uint pid, out int moduleIndex);
            for (int c = 0; c < HitchBend.Channels && HitchBend.IsChannel(moduleIndex); c++)
                if (built.ContainsKey(PartModuleKey.Encode(pid, HitchBend.FirstChannel + c))) return true;
            return false;
        }

        private static bool GhostEventIsServoMotion(PartEventType type)
            => type == PartEventType.RoboticMotionStarted
                || type == PartEventType.RoboticPositionSample
                || type == PartEventType.RoboticMotionStopped;

        // ------------------------------------------------------------------ the angle

        /// <summary>
        /// The angle of a joint: how far the part that has the node is turned about the node's axis
        /// against the part on the other side. It is read from the two rotations alone, so the live
        /// ship and any snapshot of it give the same number for the same shape, whatever angle a mod
        /// or the stock slider shows. It grows by the angle the node's part is turned about its own axis.
        /// </summary>
        /// <param name="axis">The node's axis in the frame of the part that has the node, unit length.</param>
        internal static float JointAngleDegrees(Quaternion ownerRotation, Quaternion otherRotation, Vector3 axis)
            => TwistDegrees(Conjugate(otherRotation) * ownerRotation, axis);

        /// <summary>
        /// The part of <paramref name="q"/> that turns about <paramref name="a"/>, in (-180, 180].
        /// Two ports of one kind face each other, which turns the axis right over, and there the
        /// plain split of a rotation has no answer: a fixed half turn about a fixed line across the
        /// axis is taken off first. The limit lies away from the angles nodes really have (0, 45, 90
        /// and 180 degrees), and turning about the axis never moves a joint across it.
        /// </summary>
        internal static float TwistDegrees(Quaternion q, Vector3 a)
        {
            if (Vector3.Dot(q * a, a) < -0.6f)
            {
                Vector3 across = Vector3.Cross(a, Mathf.Abs(a.x) < 0.6f ? Vector3.right : Vector3.up).normalized;
                q = new Quaternion(-across.x, -across.y, -across.z, 0f) * q;
            }
            double along = q.x * a.x + q.y * a.y + q.z * a.z;
            return WrapDegrees((float)(2.0 * Math.Atan2(along, q.w) * (180.0 / Math.PI)));
        }

        internal static Quaternion Conjugate(Quaternion q) => new Quaternion(-q.x, -q.y, -q.z, q.w);

        internal static float WrapDegrees(float degrees)
        {
            degrees %= 360f;
            if (degrees > 180f) degrees -= 360f;
            else if (degrees <= -180f) degrees += 360f;
            return degrees;
        }

        // ------------------------------------------------------------------ the snapshot

        /// <summary>
        /// The ring's angle that a saved docking port shows once loaded: stock turns the ring of each
        /// port back by the port's own angle, so that two docked rings go on facing each other
        /// (decompiled <c>ModuleDockingNode.OnStartFinished</c>, KSP 1.12.5). A port that is not
        /// docked loads with its ring at rest.
        /// </summary>
        internal static float SavedRingDegrees(ConfigNode portModule)
        {
            string state = portModule?.GetValue("state");
            if (string.IsNullOrEmpty(state)
                || !(state.StartsWith("Docked (doc", StringComparison.Ordinal)
                    || state.StartsWith("PreAttached", StringComparison.Ordinal)))
                return 0f;
            if (!float.TryParse(portModule.GetValue("targetAngle"), NumberStyles.Float,
                    CultureInfo.InvariantCulture, out float angle)
                || float.IsNaN(angle) || float.IsInfinity(angle)) return 0f;
            bool.TryParse(portModule.GetValue("inverted"), out bool inverted);
            return inverted ? angle : -angle;
        }

        /// <summary>
        /// The two parts of a joint in a snapshot, as PART indices: <paramref name="child"/> is the
        /// one that moves, with everything below it, <paramref name="partner"/> the one on the other
        /// side of the node. The child is either the node's part or the partner. False when the
        /// partner is neither the parent of the node's part nor one of its children.
        /// </summary>
        /// <param name="nodeName">The attach node of a <c>ModuleNodeRotate</c>; null for a docking port.</param>
        /// <param name="partnerFlightId">The flight id the module saved for the part on the other side, or 0.</param>
        internal static bool TryFindJointParts(ConfigNode[] parts, int owner, string nodeName,
            uint partnerFlightId, out int child, out int partner)
        {
            child = partner = -1;
            if (parts == null || owner < 0 || owner >= parts.Length || parts[owner] == null) return false;
            int parent = ParentIndex(parts, owner);
            if (nodeName != null) partner = AttachedPartIndex(parts[owner], nodeName);
            if (partner < 0 && partnerFlightId != 0) partner = IndexOfFlightId(parts, partnerFlightId);
            // A docking port is recorded on the child side, so its partner is the parent.
            if (partner < 0 && nodeName == null) partner = parent;
            if (partner < 0 || partner >= parts.Length || partner == owner || parts[partner] == null) return false;
            if (partner == parent) child = owner;
            else if (ParentIndex(parts, partner) == owner) child = partner;
            return child >= 0;
        }

        /// <summary>
        /// The two ports of a weld in a snapshot from before it, as PART indices: the moved part hangs
        /// on <paramref name="port"/>, which is docked to <paramref name="farPort"/>. False when either
        /// is no docking port: the snapshot is from after the weld and shows the part where it went.
        /// </summary>
        internal static bool TryFindWeldPorts(ConfigNode[] parts, int moved, Func<int, bool> isPort,
            out int port, out int farPort)
        {
            port = farPort = -1;
            if (parts == null || moved < 0 || moved >= parts.Length || parts[moved] == null) return false;
            port = ParentIndex(parts, moved);
            if (!IsPart(parts, port) || !isPort(port)) return false;
            farPort = ParentIndex(parts, port);
            return IsPart(parts, farPort) && isPort(farPort);
        }

        /// <summary>
        /// The one part a weld took out between two others, in a snapshot from before it, as a PART index
        /// with the nodes that held the moved part and the part that stays. False in a snapshot from after
        /// the weld: there the moved part hangs on one that did not die with the weld.
        /// </summary>
        internal static bool TryFindGluedPart(ConfigNode[] parts, int moved, List<PartEvent> events,
            out int gone, out string movedNode, out string stayingNode)
        {
            gone = -1;
            movedNode = stayingNode = null;
            if (!IsPart(parts, moved)) return false;
            gone = ParentIndex(parts, moved);
            if (!IsPart(parts, gone) || !DiedWithItsWeld(events, PartPid(parts[gone]), PartPid(parts[moved]))) return false;
            movedNode = NodeHolding(parts[gone], moved);
            stayingNode = NodeHolding(parts[gone], ParentIndex(parts, gone));
            return movedNode != null && stayingNode != null;
        }

        /// <summary>True when the part died at the moment the moved one first moved. A later piece of a cut
        /// flight restates both at its start.</summary>
        private static bool DiedWithItsWeld(List<PartEvent> events, uint gonePid, uint movedPid)
        {
            int slide = events?.FindIndex(e => e.partPersistentId == movedPid && IsWeldSlide(e.moduleIndex)) ?? -1;
            return slide >= 0 && events.Exists(e => e.partPersistentId == gonePid
                && (e.eventType == PartEventType.Destroyed || e.eventType == PartEventType.ParachuteDestroyed)
                && Math.Abs(e.ut - events[slide].ut) < 0.001);
        }

        private static uint PartPid(ConfigNode part)
            => uint.TryParse(part.GetValue("persistentId"), NumberStyles.Integer, CultureInfo.InvariantCulture,
                out uint pid) ? pid : 0;

        private static string NodeHolding(ConfigNode part, int index)
        {
            foreach (string line in part.GetValues("attN"))
            {
                string name = line.Split(',')[0].Trim();
                if (index >= 0 && TryReadAttach(line, name, out int attached) && attached == index) return name;
            }
            return null;
        }

        private static bool IsPart(ConfigNode[] parts, int index)
            => index >= 0 && index < parts.Length && parts[index] != null;

        /// <summary>
        /// The end that hangs on the parent in a snapshot, 0 or 1: only there the hitch bends. -1 when
        /// neither does (a hitch that is the root, or whose parent holds it elsewhere, never bends).
        /// </summary>
        internal static int HitchParentEnd(ConfigNode part, int partIndex, string nodeNames)
        {
            if (part == null || !HitchBend.TryReadPair(nodeNames, out string first, out string second)
                || !int.TryParse(part.GetValue("parent"), NumberStyles.Integer, CultureInfo.InvariantCulture,
                    out int parent) || parent == partIndex) return -1;
            return AttachedPartIndex(part, first) == parent ? 0
                : AttachedPartIndex(part, second) == parent ? 1 : -1;
        }

        private static int ParentIndex(ConfigNode[] parts, int index)
            => int.TryParse(parts[index].GetValue("parent"), NumberStyles.Integer, CultureInfo.InvariantCulture,
                   out int parent) && parent != index ? parent : -1;

        private static int IndexOfFlightId(ConfigNode[] parts, uint flightId)
        {
            string id = flightId.ToString(CultureInfo.InvariantCulture);
            for (int i = 0; i < parts.Length; i++)
                if (parts[i] != null && parts[i].GetValue("uid") == id) return i;
            return -1;
        }

        private static int AttachedPartIndex(ConfigNode part, string nodeName)
        {
            foreach (string line in part.GetValues("attN"))
                if (TryReadAttach(line, nodeName, out int index)) return index;
            return nodeName == SurfaceNodeName && TryReadAttach(part.GetValue("srfN"), nodeName, out int surface)
                ? surface : -1;
        }

        /// <summary>The name Dock Rotate and the snapshot give a part's surface attachment.</summary>
        internal const string SurfaceNodeName = "srfAttach";

        private static bool TryReadAttach(string line, string nodeName, out int index)
        {
            index = -1;
            string[] fields = line?.Split(',');
            return fields != null && fields.Length > 1
                && string.Equals(fields[0].Trim(), nodeName, StringComparison.Ordinal)
                && int.TryParse(fields[1].Trim(), NumberStyles.Integer, CultureInfo.InvariantCulture, out index)
                && index >= 0;
        }
    }

    /// <summary>
    /// Turns the angle of one joint or ring, read every physics frame, into servo events. The module
    /// that turns it says when it does; without that nothing is ever recorded, so a docked station
    /// that flexes writes nothing, and neither does a port that settles after docking or a turn of
    /// less than <see cref="StartDegrees"/>. While it turns, an angle is written only where a
    /// straight line between the written ones would be more than <see cref="ToleranceDegrees"/> off.
    /// A trailer hitch swings freely and no module says when, so there the angle alone decides, with
    /// coarser steps: it moves for as long as the rover drives.
    /// </summary>
    internal sealed class JointTurnTrack
    {
        /// <summary>A joint counts as turned once it is this far from where it stood.</summary>
        internal const float StartDegrees = 0.5f;
        internal const float ToleranceDegrees = 0.5f;
        internal const double MinSampleSeconds = 0.1;
        /// <summary>Below <c>GhostPlaybackLogic.MaxRoboticInterpolationGapSeconds</c>: a longer gap is not blended.</summary>
        internal const double MaxSampleSeconds = 1.75;
        /// <summary>The replay turns the short way between two angles, so they stay less than a half turn apart.</summary>
        internal const float MaxSampleDegrees = 150f;
        /// <summary>How long a joint may swing after its module has stopped before it counts as still.</summary>
        internal const double MaxSettleSeconds = 2.0;
        /// <summary>How long it must stand still, once its module says it stopped, for the turn to end.</summary>
        private const double StillSeconds = 0.25;
        private const float SettledDegrees = 0.25f;
        internal const float SwingToleranceDegrees = 1f;
        internal const double SwingMinSampleSeconds = 0.2;
        internal const double SwingStillSeconds = 1.0;
        private const double PollGapSeconds = 1.0;

        private readonly bool swings;
        private string name;
        private bool turning;
        private bool hasRest;
        private float rest;
        private float value;
        private double pollUT;
        private double writtenUT;
        private float writtenValue;
        private double slopeMin;
        private double slopeMax;
        private bool bent;
        private double evidenceUT;
        private float evidenceValue;
        private double signalUT;

        /// <param name="swings">The angle of a free joint (<see cref="HitchBend"/>), not one a module drives.</param>
        internal JointTurnTrack(bool swings = false)
        {
            this.swings = swings;
        }

        /// <summary>One reading. Returns the event to record, or null.</summary>
        /// <param name="signal">The module says that it turns.</param>
        /// <param name="readable">False when the joint is gone (undocked); a running turn ends there.</param>
        internal PartEvent? Step(ulong key, string partName, bool signal, bool readable, float measuredDegrees,
            double ut, HashSet<ulong> activeKeys, Dictionary<ulong, float> lastValues)
        {
            // Both recorders close and forget their active servos at a rails or recording boundary.
            if (turning && !activeKeys.Contains(key)) turning = hasRest = false;
            readable = readable && !float.IsNaN(measuredDegrees) && !float.IsInfinity(measuredDegrees);

            if (!turning)
            {
                if (!(signal || swings) || !readable) { hasRest = false; return null; }
                if (!hasRest)
                {
                    hasRest = true;
                    rest = value = measuredDegrees;
                }
                value += JointTurn.WrapDegrees(measuredDegrees - value);
                if (Mathf.Abs(value - rest) < StartDegrees) return null;
                turning = true;
                activeKeys.Add(key);
                pollUT = evidenceUT = signalUT = ut;
                evidenceValue = value;
                return Write(key, partName, PartEventType.RoboticMotionStarted, rest, ut, lastValues);
            }

            if (!readable) return Stop(key, partName, ut, activeKeys, lastValues);
            value += JointTurn.WrapDegrees(measuredDegrees - value);
            lastValues[key] = value;
            bool afterGap = ut - pollUT > PollGapSeconds;
            pollUT = ut;
            if (signal) signalUT = ut;
            if (signal || afterGap || Mathf.Abs(value - evidenceValue) >= SettledDegrees)
            {
                evidenceUT = ut;
                evidenceValue = value;
            }
            if (!signal && (ut - evidenceUT >= (swings ? SwingStillSeconds : StillSeconds)
                    || (!swings && ut - signalUT >= MaxSettleSeconds)))
                return Stop(key, partName, ut, activeKeys, lastValues);

            double elapsed = ut - writtenUT;
            if (!(elapsed > 0.0)) return null;
            double change = value - writtenValue;
            double slope = change / elapsed;
            if (slope < slopeMin || slope > slopeMax) bent = true;
            float tolerance = swings ? SwingToleranceDegrees : ToleranceDegrees;
            slopeMin = Math.Max(slopeMin, (change - tolerance) / elapsed);
            slopeMax = Math.Min(slopeMax, (change + tolerance) / elapsed);
            bool due = afterGap || (elapsed >= (swings ? SwingMinSampleSeconds : MinSampleSeconds)
                && (bent || Math.Abs(change) >= MaxSampleDegrees
                    || (elapsed >= MaxSampleSeconds && Math.Abs(change) >= ToleranceDegrees)));
            return due
                ? Write(key, partName, PartEventType.RoboticPositionSample, value, ut, lastValues)
                : (PartEvent?)null;
        }

        /// <summary>The joint is gone: ends a running turn at its last angle. Null when none runs.</summary>
        internal PartEvent? End(ulong key, double ut, HashSet<ulong> activeKeys, Dictionary<ulong, float> lastValues)
            => turning && activeKeys.Contains(key) ? Stop(key, name, ut, activeKeys, lastValues) : (PartEvent?)null;

        private PartEvent Stop(ulong key, string partName, double ut,
            HashSet<ulong> activeKeys, Dictionary<ulong, float> lastValues)
        {
            turning = false;
            // A swinging joint that creeps on from here is measured from here.
            hasRest = swings;
            rest = value;
            activeKeys.Remove(key);
            return Write(key, partName, PartEventType.RoboticMotionStopped, value, ut, lastValues);
        }

        private PartEvent Write(ulong key, string partName, PartEventType type, float degrees, double ut,
            Dictionary<ulong, float> lastValues)
        {
            writtenUT = ut;
            writtenValue = degrees;
            slopeMin = double.NegativeInfinity;
            slopeMax = double.PositiveInfinity;
            bent = false;
            lastValues[key] = value;
            name = partName;
            PartModuleKey.Decode(key, out uint pid, out int moduleIndex);
            return new PartEvent
            {
                ut = ut,
                partPersistentId = pid,
                eventType = type,
                partName = partName,
                value = degrees,
                moduleIndex = moduleIndex,
            };
        }
    }
}
