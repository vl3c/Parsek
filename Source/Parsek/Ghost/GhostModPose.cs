using System;
using System.Collections.Generic;
using System.Globalization;
using System.Runtime.CompilerServices;
using UnityEngine;

namespace Parsek
{
    /// <summary>
    /// One transform of a ghost that a mod module moves by code (<see cref="ModPoseRow"/>). Its angle, or
    /// its share of the way, is a closed form of the playback UT: from where it stood at the last event to
    /// the recorded target at the module's own rate. It is written at the rest too, because
    /// <c>FSwing</c> stands its flap at the aileron's rest, not at the flap's own.
    /// </summary>
    internal sealed class ModPoseGhostInfo
    {
        public uint partPersistentId;
        /// <summary>The pose's place among all poses of the part (<see cref="ModPartPoses.FirstOrdinal"/>).</summary>
        public int ordinal;
        public Transform transform;
        /// <summary>Clip: the module's clip on this ghost, and the target that means its end. The angles
        /// and the two ends are not used.</summary>
        public ModClipGhostInfo clip;
        public double clipFull = 1.0;
        /// <summary>Clip: <see cref="unitsPerSecond"/> for each unit of the recorded speed, whose own ordinal
        /// is <see cref="speedOrdinal"/>; -1 for a pose of one speed.</summary>
        public double unitsPerSpeed;
        public int speedOrdinal = -1;
        /// <summary>The part's other pieces that aim at what the pose moves, set again after each write.</summary>
        public List<LookAtConstraintGhostInfo> lookAtConstraints;
        /// <summary>Slide: the two ends are used and the angles are not.</summary>
        public bool slides;
        /// <summary>The rotation the angle is added to: the rest of a Turn, else none.</summary>
        public Quaternion before = Quaternion.identity;
        /// <summary>The rotation applied before the angle: the rest of a TurnInParent, else none.</summary>
        public Quaternion after = Quaternion.identity;
        /// <summary>The angles the module stops at.</summary>
        public double minValue = double.MinValue, maxValue = double.MaxValue;
        /// <summary>The most degrees of steering added while the target is not 0; 0 for none.</summary>
        public float steerRange;
        public bool ignorePitch, ignoreYaw, ignoreRoll;
        public float steer;
        public Vector3 baseAngles;
        /// <summary>The Euler angles of a target of one degree, the side of the ship included.</summary>
        public Vector3 anglesPerDegree;
        public Vector3 fromPosition, toPosition;
        public Quaternion fromRotation, toRotation;
        public bool slideTurns;
        public double unitsPerSecond = 1.0;

        /// <summary>The start snapshot's target, which a restarted event walk goes back to.</summary>
        public float spawnTarget;
        /// <summary>The start snapshot's speed, of a pose whose speed is recorded.</summary>
        public double spawnUnitsPerSecond = 1.0;

        public double target;
        public double segmentStartUT;
        public double segmentStartValue;
        /// <summary>The value last written; NaN before the first write.</summary>
        public double writtenValue = double.NaN;
    }

    internal static partial class GhostPlaybackLogic
    {
        /// <summary>Pure: a pose's angle or share of the way at <paramref name="ut"/>.</summary>
        internal static double ModPoseValueAt(ModPoseGhostInfo p, double ut)
        {
            double elapsed = ut - p.segmentStartUT;
            if (double.IsNaN(elapsed) || double.IsInfinity(elapsed) || elapsed < 0.0) elapsed = 0.0;
            double travel = p.target - p.segmentStartValue;
            double moved = elapsed * p.unitsPerSecond;
            return moved >= Math.Abs(travel) ? p.target : p.segmentStartValue + Math.Sign(travel) * moved;
        }

        /// <summary>Pure: sends a pose to a target, from where it stands or at once.</summary>
        internal static void SendModPose(ModPoseGhostInfo p, double target, double ut, bool snap)
        {
            p.segmentStartValue = snap ? target : ModPoseValueAt(p, ut);
            p.segmentStartUT = ut;
            p.target = target;
        }

        /// <summary>Pure: a clip's speed changes at <paramref name="ut"/>, from where it stands.</summary>
        internal static void SetModPoseSpeed(ModPoseGhostInfo p, float speed, double ut)
        {
            SendModPose(p, p.target, ut, snap: false);
            p.unitsPerSecond = p.unitsPerSpeed * speed;
        }

        /// <summary>Pure: what the module shows at <paramref name="ut"/>: the pose's own value with the
        /// steering, between the angles it stops at.</summary>
        internal static double ModPoseShownAt(ModPoseGhostInfo p, double ut) => ModPoseShown(p, ModPoseValueAt(p, ut));

        private static double ModPoseShown(ModPoseGhostInfo p, double value)
            => Math.Min(Math.Max(value + p.steer, p.minValue), p.maxValue);

        /// <summary>
        /// Steering, which is not recorded: like a stock control surface's
        /// (<see cref="DriveSynthesizedControlSurfaces"/>) it follows the ghost's own turning, in air and
        /// while the part is out. Shown with the next write.
        /// </summary>
        private static void SteerModPoses(
            SynthesizedMotionGhostInfos synth, Vector3 rate, bool inAtmosphere, double deltaSeconds)
        {
            for (int i = 0; synth.modPoses != null && i < synth.modPoses.Count; i++)
            {
                ModPoseGhostInfo p = synth.modPoses[i];
                if (p.steerRange <= 0f) continue;
                float bodyRate = (p.ignorePitch ? 0f : rate.x) + (p.ignoreYaw ? 0f : rate.y) + (p.ignoreRoll ? 0f : rate.z);
                float target = inAtmosphere && p.target != 0.0
                    ? ComputeSynthDeflectionDegrees(bodyRate, ControlSurfaceGainDegPerDegPerSec, p.steerRange) : 0f;
                p.steer = SlewTowardDegrees(p.steer, target, SynthDeflectionSlewDegPerSec, deltaSeconds);
            }
        }

        private static List<ModPoseGhostInfo> ModPosesOf(GhostPlaybackState state)
            => state?.synthesizedMotionInfos?.modPoses;

        /// <summary>Pure: back to the start snapshot's targets, moving nothing.</summary>
        private static void ResetModPoses(GhostPlaybackState state)
        {
            List<ModPoseGhostInfo> poses = ModPosesOf(state);
            for (int i = 0; poses != null && i < poses.Count; i++)
            {
                SendModPose(poses[i], poses[i].spawnTarget, 0.0, snap: true);
                if (poses[i].speedOrdinal >= 0) poses[i].unitsPerSecond = poses[i].spawnUnitsPerSecond;
            }
        }

        /// <summary>The start snapshot's saved targets. The real part runs there from its rest after a load,
        /// the ghost stands there.</summary>
        internal static int ApplyModPoseBaseline(GhostPlaybackState state, uint pid, SnapshotPartBaseline baseline)
        {
            List<ModPoseGhostInfo> poses = ModPosesOf(state);
            int applied = 0;
            for (int i = 0; poses != null && i < poses.Count; i++)
            {
                ModPoseGhostInfo p = poses[i];
                if (p.partPersistentId != pid) continue;
                p.spawnTarget = 0f;
                for (int n = 0; baseline.modPoseTargets != null && n < baseline.modPoseTargets.Count; n++)
                {
                    if (baseline.modPoseTargets[n].Key == p.ordinal) p.spawnTarget = baseline.modPoseTargets[n].Value;
                    if (baseline.modPoseTargets[n].Key == p.speedOrdinal)
                        p.unitsPerSecond = p.spawnUnitsPerSecond = p.unitsPerSpeed * baseline.modPoseTargets[n].Value;
                }
                SendModPose(p, p.spawnTarget, 0.0, snap: true);
                WriteModPose(p, ModPoseShown(p, p.spawnTarget));
                applied++;
            }
            return applied;
        }

        /// <summary>A recorded <see cref="PartEventType.ModulePoseSet"/>. An event at the trajectory's start is
        /// a state and snaps.</summary>
        internal static GhostPartEventOutcome ApplyModPoseEvent(
            GhostPlaybackState state, PartEvent evt, double trajectoryStartUT)
        {
            List<ModPoseGhostInfo> poses = ModPosesOf(state);
            if (poses == null) return GhostPartEventOutcome.NoFamilyState;
            ModPoseGhostInfo p = poses.Find(x => x.partPersistentId == evt.partPersistentId
                && (x.ordinal == evt.moduleIndex || x.speedOrdinal == evt.moduleIndex));
            if (p == null) return GhostPartEventOutcome.NoInfoForPart;
            if (p.ordinal != evt.moduleIndex)
            {
                if (p.unitsPerSecond == p.unitsPerSpeed * evt.value) return GhostPartEventOutcome.AlreadyInState;
                SetModPoseSpeed(p, evt.value, evt.ut);
                return GhostPartEventOutcome.Applied;
            }
            if (p.target == evt.value) return GhostPartEventOutcome.AlreadyInState;
            SendModPose(p, evt.value, evt.ut, IsAtTrajectoryStart(evt, trajectoryStartUT));
            return GhostPartEventOutcome.Applied;
        }

        /// <summary>Writes every pose that moved since its last write.</summary>
        private static void DriveModPoses(GhostPlaybackState state, SynthesizedMotionGhostInfos synth, double currentUT)
        {
            int moved = 0;
            for (int i = 0; synth.modPoses != null && i < synth.modPoses.Count; i++)
            {
                double value = ModPoseShownAt(synth.modPoses[i], currentUT);
                if (value == synth.modPoses[i].writtenValue) continue;
                WriteModPose(synth.modPoses[i], value);
                moved++;
            }
            if (moved > 0)
                ParsekLog.VerboseRateLimited("GhostVisual", "mod-pose-drive-" + (state.vesselName ?? "unknown"),
                    $"Mod part poses driven: {moved} (vessel='{state.vesselName ?? "unknown"}')", 10.0);
        }

        /// <summary>The Unity half of a restart: every pose that moved goes back to the start snapshot's.</summary>
        private static int RestoreModPoses(SynthesizedMotionGhostInfos synth)
        {
            int restored = 0;
            for (int i = 0; synth.modPoses != null && i < synth.modPoses.Count; i++)
            {
                synth.modPoses[i].steer = 0f;
                double value = ModPoseShown(synth.modPoses[i], synth.modPoses[i].spawnTarget);
                if (synth.modPoses[i].writtenValue == value) continue;
                WriteModPose(synth.modPoses[i], value);
                restored++;
            }
            return restored;
        }

        /// <summary>Pure: Unity's <c>Quaternion.Euler</c>: Z first, then X, then Y.</summary>
        internal static Quaternion EulerRotation(Vector3 degrees)
            => TrajectoryMath.PureMultiply(
                TrajectoryMath.PureAngleAxis(degrees.y, new Vector3(0f, 1f, 0f)),
                TrajectoryMath.PureMultiply(
                    TrajectoryMath.PureAngleAxis(degrees.x, new Vector3(1f, 0f, 0f)),
                    TrajectoryMath.PureAngleAxis(degrees.z, new Vector3(0f, 0f, 1f))));

        /// <summary>Pure: the local rotation of a pose that turns, at an angle.</summary>
        internal static Quaternion ModPoseRotation(ModPoseGhostInfo p, double value)
            => TrajectoryMath.PureMultiply(
                TrajectoryMath.PureMultiply(p.before, EulerRotation(p.baseAngles + p.anglesPerDegree * (float)value)),
                p.after);

        /// <summary>Pure: the local position of a pose that slides, at a share of the way.</summary>
        internal static Vector3 ModPosePosition(ModPoseGhostInfo p, double value)
            => p.fromPosition + (p.toPosition - p.fromPosition) * (float)Math.Min(Math.Max(value, 0.0), 1.0);

        [MethodImpl(MethodImplOptions.NoInlining)]
        private static void WriteModPose(ModPoseGhostInfo p, double value)
        {
            p.writtenValue = value;
            PoseModPart(p, value);
            ApplyLookAtConstraints(p.lookAtConstraints);
        }

        /// <summary>Unity half: the transforms of a pose at a value, without what follows them.</summary>
        [MethodImpl(MethodImplOptions.NoInlining)]
        internal static void PoseModPart(ModPoseGhostInfo p, double value)
        {
            if (p.clip != null)
            {
                WriteModClip(p.clip, value / p.clipFull);
                return;
            }
            if (p.transform == null) return;
            if (!p.slides)
            {
                p.transform.localRotation = ModPoseRotation(p, value);
                return;
            }
            p.transform.localPosition = ModPosePosition(p, value);
            if (p.slideTurns)
                p.transform.localRotation = TrajectoryMath.PureSlerp(
                    p.fromRotation, p.toRotation, (float)Math.Min(Math.Max(value, 0.0), 1.0));
        }
    }
}
