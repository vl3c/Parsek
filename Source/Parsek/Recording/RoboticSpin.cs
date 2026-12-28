using System;
using System.Collections.Generic;

namespace Parsek
{
    /// <summary>
    /// A servo that turns without end (an Infernal Robotics servo in rotor mode, up to about 500
    /// RPM). Four recorded angles a second say nothing about it: it goes round several times between
    /// two of them. It is recorded as a speed instead: <c>RoboticMotionStarted</c> with the angle and
    /// a <c>RoboticSpinRate</c> when it starts, another rate when the speed changes, and
    /// <c>RoboticMotionStopped</c> with the angle it came to rest at. While it turns slowly enough
    /// for its angle to be seen, an angle and the rate again whenever a replay would be
    /// <see cref="MaxDriftDegrees"/> off. One per servo; pure over the caller's containers.
    /// </summary>
    internal sealed class RoboticSpin
    {
        internal const string MovingSource = "spin-rate";

        /// <summary>A resting servo turns once it has left its rest by this much.</summary>
        internal const float StartDegrees = 1f;
        /// <summary>Below this it rests (0.3 degrees a second).</summary>
        internal const float RestRpm = 0.05f;
        internal const float RateDeadbandRpm = 0.2f;
        internal const float RateDeadbandFraction = 0.02f;
        internal const float MaxDriftDegrees = 10f;
        /// <summary>From here on (a turn a second) the angle cannot be followed by eye.</summary>
        internal const float VisibleAngleRpm = 60f;
        /// <summary>A longer time between two polls says nothing about the turns in it.</summary>
        internal const double MaxPollGapSeconds = 1.0;

        private double lastUT = double.NaN;
        private float lastAngle;
        private float restAngle;
        private double windowUT;
        private double turned;
        private float measuredRpm;
        private float recordedRpm;
        private double drift;

        internal List<PartEvent> Poll(
            ulong key, uint pid, int moduleIndex, string partName, float angle, double ut,
            HashSet<ulong> movingSet, Dictionary<ulong, float> lastPositionMap,
            Dictionary<ulong, double> lastSampleMap, double intervalSeconds)
        {
            var events = new List<PartEvent>();
            bool moving = movingSet.Contains(key);
            double dt = ut - lastUT;
            bool known = lastPositionMap.ContainsKey(key);
            if (!known || !(dt >= 0.0) || dt > MaxPollGapSeconds)
            {
                lastUT = windowUT = ut;
                lastAngle = angle;
                turned = 0.0;
                // What it turned in the gap is unknown: a slow one says its angle again.
                drift = moving ? double.PositiveInfinity : 0.0;
                measuredRpm = 0f;
                if (!moving)
                {
                    restAngle = angle;
                    recordedRpm = 0f;
                }
                lastPositionMap[key] = angle;
                return events;
            }
            if (dt == 0.0) return events;

            double step = Unwrap(angle - lastAngle, measuredRpm * 6.0 * dt);
            turned += step;
            drift += step - recordedRpm * 6.0 * dt;
            lastUT = ut;
            lastAngle = angle;
            lastPositionMap[key] = angle;

            double elapsed = ut - windowUT;
            if (elapsed < intervalSeconds) return events;
            float rpm = (float)(turned / elapsed / 6.0);
            measuredRpm = rpm;
            windowUT = ut;
            turned = 0.0;

            if (!moving)
            {
                drift = 0.0;
                if (Math.Abs(rpm) < RestRpm
                    || (Math.Abs(rpm) * 6.0 * elapsed < StartDegrees
                        && Math.Abs(Unwrap(angle - restAngle, 0.0)) < StartDegrees)) return events;
                movingSet.Add(key);
                Emit(PartEventType.RoboticMotionStarted, angle);
                EmitRate(rpm);
            }
            else if (Math.Abs(rpm) < RestRpm)
            {
                movingSet.Remove(key);
                lastSampleMap.Remove(key);
                restAngle = angle;
                recordedRpm = 0f;
                Emit(PartEventType.RoboticMotionStopped, angle);
            }
            else if (Math.Abs(rpm) < VisibleAngleRpm && Math.Abs(drift) > MaxDriftDegrees)
            {
                Emit(PartEventType.RoboticPositionSample, angle);
                EmitRate(rpm);
            }
            else if (Math.Abs(rpm - recordedRpm)
                >= Math.Max(RateDeadbandRpm, Math.Abs(recordedRpm) * RateDeadbandFraction))
            {
                EmitRate(rpm, keepDrift: true);
            }
            return events;

            void EmitRate(float rate, bool keepDrift = false)
            {
                recordedRpm = rate;
                if (!keepDrift) drift = 0.0;
                lastSampleMap[key] = ut;
                Emit(PartEventType.RoboticSpinRate, rate);
            }

            void Emit(PartEventType type, float value)
            {
                events.Add(new PartEvent
                {
                    ut = ut,
                    partPersistentId = pid,
                    eventType = type,
                    partName = partName,
                    value = value,
                    moduleIndex = moduleIndex,
                });
            }
        }

        /// <summary>
        /// The turn between two polls: the angle difference, give or take whole turns, nearest to
        /// what the servo turned at its last measured speed. At physics warp a fast rotor makes more
        /// than half a turn in one step.
        /// </summary>
        internal static double Unwrap(double difference, double expected)
            => difference + 360.0 * Math.Round((expected - difference) / 360.0);
    }
}
