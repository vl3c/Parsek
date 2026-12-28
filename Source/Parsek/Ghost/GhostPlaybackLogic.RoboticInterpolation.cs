using System;
using System.Collections.Generic;
using System.Globalization;
using UnityEngine;

namespace Parsek
{
    // Smooth servo playback and telescoping piston sleeves.
    //
    // The recorder samples a moving hinge, rotation servo or piston at most every 0.25 s
    // (FlightRecorder.roboticSampleIntervalSeconds): RoboticMotionStarted, RoboticPositionSample
    // and a RoboticMotionStopped carrying the settled value. Posing the ghost only when an event is
    // consumed moves it in 4 Hz steps. Instead, a consumed Started / Sample event opens a segment
    // to the next recorded event of the same module, and the pose inside it is the linear blend of
    // the two recorded values at the playback UT: a pure function of the recorded UTs, so a spawn,
    // a scrub, a loop cycle and a warp jump show the same pose. A Stopped event holds (the servo
    // rests until the next Started), and so does a gap no moving servo produces.
    internal static partial class GhostPlaybackLogic
    {
        /// <summary>
        /// The longest gap between two events of one moving servo that is blended. A moving servo
        /// emits a sample at least about once a second (a whole deadband at the slowest speed the
        /// recorder still calls moving) and a Stopped one stop hold after its last motion; a longer
        /// gap is a recording discontinuity, and the ghost holds across it instead of creeping.
        /// </summary>
        internal const double MaxRoboticInterpolationGapSeconds = 2.0;

        internal static bool IsRoboticEventType(PartEventType type)
        {
            return type == PartEventType.RoboticMotionStarted
                || type == PartEventType.RoboticPositionSample
                || type == PartEventType.RoboticSpinRate
                || type == PartEventType.RoboticMotionStopped;
        }

        internal static bool IsInterpolatedRoboticMode(RoboticVisualMode mode)
        {
            return mode == RoboticVisualMode.Linear || mode == RoboticVisualMode.Rotational;
        }

        /// <summary>
        /// The recorder's stop hold: a Stopped event is emitted one sample interval after the
        /// servo's last motion evidence (<c>FlightRecorder.CheckRoboticTransition</c>, both
        /// recorders poll at <see cref="FlightRecorder.roboticSampleIntervalSeconds"/>), so the
        /// motion a Stopped closes had ended that long before the event.
        /// </summary>
        internal const double RoboticStopHoldSeconds = FlightRecorder.roboticSampleIntervalSeconds;

        /// <summary>
        /// Pure: whether a consumed robotic event and the next event of the same module bound a
        /// blended segment, and the UT and value it ends at. False when the consumed event is a
        /// Stopped (the servo rests), the next one is a Started (a new motion after a rest), the
        /// gap is not positive or exceeds <see cref="MaxRoboticInterpolationGapSeconds"/>, or a
        /// value is not finite. A segment closed by a Stopped ends one
        /// <see cref="RoboticStopHoldSeconds"/> before it (when that is still after the start), so
        /// the ghost arrives when the servo did rather than at the late stop report. A Rotational
        /// segment takes the short way round when the two recorded angles are more than 180
        /// degrees apart (a displayed angle that wrapped).
        /// </summary>
        internal static bool TryPlanRoboticSegment(
            PartEventType fromType, double fromUT, float fromValue,
            PartEventType toType, double toUT, float toValue,
            bool rotational, out double endUT, out float endValue)
        {
            endUT = toUT;
            endValue = fromValue;
            if (fromType == PartEventType.RoboticMotionStopped) return false;
            if (fromType != PartEventType.RoboticMotionStarted
                && fromType != PartEventType.RoboticPositionSample) return false;
            if (toType != PartEventType.RoboticPositionSample
                && toType != PartEventType.RoboticMotionStopped) return false;
            if (double.IsNaN(fromUT) || double.IsInfinity(fromUT)
                || double.IsNaN(toUT) || double.IsInfinity(toUT)) return false;
            double gap = toUT - fromUT;
            if (!(gap > 0.0) || gap > MaxRoboticInterpolationGapSeconds) return false;
            if (float.IsNaN(fromValue) || float.IsInfinity(fromValue)
                || float.IsNaN(toValue) || float.IsInfinity(toValue)) return false;

            float target = toValue;
            if (rotational)
            {
                float delta = target - fromValue;
                while (delta > 180f) { target -= 360f; delta -= 360f; }
                while (delta < -180f) { target += 360f; delta += 360f; }
            }
            endValue = target;
            if (toType == PartEventType.RoboticMotionStopped && toUT - RoboticStopHoldSeconds > fromUT)
                endUT = toUT - RoboticStopHoldSeconds;
            return true;
        }

        /// <summary>
        /// Pure: the blended value of a segment at <paramref name="ut"/>, clamped to its ends
        /// (the start value before it, the end value after it).
        /// </summary>
        internal static float EvaluateRoboticSegment(
            double startUT, float startValue, double endUT, float endValue, double ut)
        {
            double span = endUT - startUT;
            if (!(span > 0.0) || double.IsNaN(ut) || ut <= startUT) return startValue;
            if (ut >= endUT) return endValue;
            double f = (ut - startUT) / span;
            return (float)(startValue + (endValue - startValue) * f);
        }

        /// <summary>
        /// Pure: for every robotic event of <paramref name="events"/>, the index of the next
        /// robotic event of the same part and module; -1 for the last one and for every other
        /// event type. One backward pass.
        /// </summary>
        internal static int[] BuildRoboticNextEventIndex(List<PartEvent> events)
        {
            if (events == null) return null;
            var next = new int[events.Count];
            var lastSeen = new Dictionary<ulong, int>();
            for (int i = events.Count - 1; i >= 0; i--)
            {
                PartEvent evt = events[i];
                if (!IsRoboticEventType(evt.eventType))
                {
                    next[i] = -1;
                    continue;
                }
                ulong key = FlightRecorder.EncodeEngineKey(evt.partPersistentId, evt.moduleIndex);
                next[i] = lastSeen.TryGetValue(key, out int j) ? j : -1;
                lastSeen[key] = i;
            }
            return next;
        }

        private static void EnsureRoboticNextEventIndex(GhostPlaybackState state, List<PartEvent> events)
        {
            if (ReferenceEquals(state.roboticNextEventIndexSource, events)
                && state.roboticNextEventIndexCount == (events != null ? events.Count : -1)
                && state.roboticNextEventIndex != null)
                return;
            state.roboticNextEventIndex = BuildRoboticNextEventIndex(events);
            state.roboticNextEventIndexSource = events;
            state.roboticNextEventIndexCount = events != null ? events.Count : -1;
        }

        /// <summary>
        /// Called by the part-event walk right after it consumed the robotic event at
        /// <paramref name="eventIndex"/> (which cleared the module's segment): opens the segment
        /// to the module's next event when <see cref="TryPlanRoboticSegment"/> allows one.
        /// Returns true when a segment was armed.
        /// </summary>
        internal static bool ArmRoboticInterpolation(
            GhostPlaybackState state, List<PartEvent> events, int eventIndex)
        {
            if (state?.roboticInfos == null || events == null
                || eventIndex < 0 || eventIndex >= events.Count) return false;
            PartEvent evt = events[eventIndex];
            if (evt.eventType != PartEventType.RoboticMotionStarted
                && evt.eventType != PartEventType.RoboticPositionSample) return false;
            ulong key = FlightRecorder.EncodeEngineKey(evt.partPersistentId, evt.moduleIndex);
            if (!state.roboticInfos.TryGetValue(key, out RoboticGhostInfo info) || info == null) return false;
            if (!IsInterpolatedRoboticMode(info.visualMode)) return false;
            if (FlightRecorder.IsWheelSuspensionModuleName(info.moduleName)) return false;

            EnsureRoboticNextEventIndex(state, events);
            int[] next = state.roboticNextEventIndex;
            if (next == null || eventIndex >= next.Length) return false;
            int j = next[eventIndex];
            if (j < 0 || j >= events.Count) return false;
            PartEvent to = events[j];
            // The index is keyed on the list reference and count only: a list reordered in
            // place would point at another servo's event, so confirm the target is this one.
            if (to.partPersistentId != evt.partPersistentId || to.moduleIndex != evt.moduleIndex)
                return false;
            if (!TryPlanRoboticSegment(evt.eventType, evt.ut, evt.value, to.eventType, to.ut, to.value,
                    info.visualMode == RoboticVisualMode.Rotational, out double endUT, out float endValue))
                return false;

            info.hasSegment = true;
            info.segStartUT = evt.ut;
            info.segStartValue = evt.value;
            info.segEndUT = endUT;
            info.segEndValue = endValue;
            state.roboticSegmentsArmed = true;
            return true;
        }

        /// <summary>Drops every servo's segment and spin (a walk that starts over from the first event).</summary>
        internal static void ClearRoboticSegments(GhostPlaybackState state)
        {
            if (state == null || !state.roboticSegmentsArmed) return;
            state.roboticSegmentsArmed = false;
            if (state.roboticInfos == null) return;
            foreach (var kv in state.roboticInfos)
            {
                if (kv.Value == null) continue;
                kv.Value.hasSegment = false;
                kv.Value.spinRpm = 0f;
                kv.Value.spinFromUT = 0.0;
                kv.Value.spinFromAngle = 0.0;
            }
        }

        /// <summary>
        /// Poses a servo inside its segment at <paramref name="ut"/>. Writes the transform only
        /// when the blended value changed, so the second call of a frame costs a compare.
        /// </summary>
        internal static bool TryApplyRoboticSegmentPose(
            RoboticGhostInfo info, double ut, GhostPlaybackState state = null)
        {
            if (info == null || !info.hasSegment || !IsInterpolatedRoboticMode(info.visualMode)) return false;
            float value = EvaluateRoboticSegment(
                info.segStartUT, info.segStartValue, info.segEndUT, info.segEndValue, ut);
            if (value == info.currentValue) return false;
            info.currentValue = value;
            LiftDockedArms(state);
            ApplyRoboticPose(info, value);
            if (!info.interpolationLogged)
            {
                info.interpolationLogged = true;
                ParsekLog.Verbose("GhostVisual", FormatRoboticInterpolationLine(info, ut, value));
            }
            return true;
        }

        /// <summary>The first-interpolated-pose line of a servo (invariant culture).</summary>
        internal static string FormatRoboticInterpolationLine(RoboticGhostInfo info, double ut, float value)
        {
            return string.Format(CultureInfo.InvariantCulture,
                "Servo pose interpolated in playback: pid={0} midx={1} module={2} ut={3:F3} " +
                "segment=[{4:F3},{5:F3}] value={6:F3} from={7:F3} to={8:F3} slaves={9} (first since build)",
                info.partPersistentId, info.moduleIndex, info.moduleName ?? "unknown", ut,
                info.segStartUT, info.segEndUT, value, info.segStartValue, info.segEndValue,
                info.pistonSlaves?.Length ?? 0);
        }

        /// <summary>
        /// Pure: where stock's <c>ModuleRoboticServoPiston.LateUpdate</c> puts sleeve
        /// <paramref name="index"/> of <paramref name="count"/>: evenly between the moving and the
        /// base transform's local positions, sleeve 0 nearest the moving end
        /// (<c>moving * (1 - f) + base * f</c>, <c>f = (index + 1) / (count + 1)</c>; decompiled
        /// KSP 1.12.5).
        /// </summary>
        internal static Vector3 ComputePistonSlaveLocalPosition(
            Vector3 movingLocalPos, Vector3 baseLocalPos, int index, int count)
        {
            if (count <= 0) return movingLocalPos;
            float f = (index + 1) / (float)(count + 1);
            return movingLocalPos * (1f - f) + baseLocalPos * f;
        }

        private static void ApplyPistonSlaves(RoboticGhostInfo info)
        {
            Transform[] slaves = info.pistonSlaves;
            if (slaves == null || slaves.Length == 0 || info.servoTransform == null) return;
            Vector3 moving = info.servoTransform.localPosition;
            for (int i = 0; i < slaves.Length; i++)
            {
                if (slaves[i] == null) continue;
                slaves[i].localPosition = ComputePistonSlaveLocalPosition(
                    moving, info.pistonBaseLocalPos, i, slaves.Length);
            }
        }
    }
}
