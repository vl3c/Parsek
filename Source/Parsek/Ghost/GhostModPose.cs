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
        /// <summary>LimitClip: the module's clip on this ghost, and the target that means its end. The angles
        /// and the two ends are not used.</summary>
        public ModClipGhostInfo limitClip;
        public double clipFull = 1.0;
        /// <summary>LimitClip: <see cref="unitsPerSecond"/> for each unit of the recorded speed, whose own ordinal
        /// is <see cref="speedOrdinal"/>; -1 for a pose of one speed.</summary>
        public double unitsPerSpeed;
        public int speedOrdinal = -1;
        /// <summary>The part's other pieces that aim at what the pose moves, set again after each write.</summary>
        public List<LookAtConstraintGhostInfo> lookAtConstraints;
        /// <summary>Slide: the two ends are used and the angles are not.</summary>
        public bool slides;
        /// <summary>ShowFrom: each object with the value from which on it is in sight; null for the others.</summary>
        public List<KeyValuePair<GameObject, float>> shownFrom;
        /// <summary>The rotation the angle is added to: the rest of a Turn, else none.</summary>
        public Quaternion before = Quaternion.identity;
        /// <summary>The rotation applied before the angle: the rest of a TurnInParent, else none.</summary>
        public Quaternion after = Quaternion.identity;
        /// <summary>Dish: the model's rest, which the value 0 stands for; null for every other kind.</summary>
        public Quaternion? restRotation;
        /// <summary>Dish: the rest is off the circle it turns on, so it leaves the rest, and comes back, at once.</summary>
        public bool jumpsAtRest;
        /// <summary>Dish: the pose is at a new target after this many seconds, or as soon as the real one came
        /// there from the event before; NaN for a pose with a rate of its own.</summary>
        public double followSeconds = double.NaN;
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
        /// <summary>A shift: the slide's two places are one metre apart and the value is metres.</summary>
        public bool inMetres;
        /// <summary>An angle from 0 to 360 whose events say which way round (<see cref="ModPoseRow.round"/>).</summary>
        public bool round;
        public double unitsPerSecond = 1.0;
        /// <summary>A KerBalloons balloon, posed by <see cref="GhostPlaybackLogic.UpdateKerBalloons"/>; null
        /// for every other pose.</summary>
        public KerBalloonGhost balloon;
        /// <summary>A supercavitator's bubble, drawn by <see cref="GhostPlaybackLogic.UpdateSupercavities"/>; null
        /// for every other pose.</summary>
        public SupercavityGhost bubble;
        /// <summary>LabArm: the clips of <see cref="MepLabArm.Clips"/> on this ghost and their lengths. The
        /// target is then a point of <see cref="MepLabArm.SecondsAt"/>; null for every other kind.</summary>
        public ModClipGhostInfo[] armClips;
        public double[] armSeconds;
        /// <summary>The rate on the way to the rest; NaN when it is the same.</summary>
        public double backUnitsPerSecond = double.NaN;

        /// <summary>Clip pair: this pose's own clip on the ghost's transforms and the pose it is blended with;
        /// null for every other kind. The part's deploy clip owns the transforms until the part stands out.</summary>
        public List<ModClipTransform> clip;
        public ModPoseGhostInfo partner;
        /// <summary>Clip pair: the clip position of the rest and of one unit from it.</summary>
        public double clipRest, clipPerUnit;

        /// <summary>Show: the object groups by the target that shows them; a null group shows nothing.</summary>
        public List<Transform>[] groups;
        /// <summary>Label: what the target moves.</summary>
        public List<ModPoseLabel> labels;
        /// <summary>Emit: the emitters that run while the target is not 0.</summary>
        public List<KspEmitterRef> emitters;
        /// <summary>Effect: the particles of the group, at the target as their power.</summary>
        public RcsGhostInfo effect;
        /// <summary>Clip: the clip the target poses.</summary>
        public ModClipGhostInfo heldClip;
        /// <summary>Clip: where it stands until the part first deploys, and whether the start snapshot is
        /// from before that.</summary>
        public float foldedValue;
        public bool startsFolded;
        /// <summary>The target of a snapshot that names none.</summary>
        public float defaultTarget;

        /// <summary>The start snapshot's target, which a restarted event walk goes back to.</summary>
        public float spawnTarget;
        /// <summary>The start snapshot's speed, of a pose whose speed is recorded.</summary>
        public double spawnUnitsPerSecond = 1.0;
        /// <summary>Clip: the target the first deploy sends it to, at the start and now.</summary>
        public float spawnHeld;
        public float held;
        public bool folded;
        /// <summary>Clip: folded again since it last stood at its target.</summary>
        public bool refolded;

        public double target;
        public double segmentStartUT;
        public double segmentStartValue;
        /// <summary>Clip pair and dish: the rate that brings this event's stretch home in the time the real part took
        /// since the event before; NaN for the pose's own rate.</summary>
        public double segmentRate = double.NaN;
        /// <summary>The value last written; NaN before the first write.</summary>
        public double writtenValue = double.NaN;
    }

    /// <summary>One surface whose texture moves with the part's chosen contents.</summary>
    internal sealed class ModPoseLabel
    {
        public Renderer renderer;
        public string property;
        /// <summary>The texture's offset by the code of the choice; zero for one it does not list.</summary>
        public Dictionary<float, Vector2> offsets = new Dictionary<float, Vector2>();

        internal Vector2 OffsetOf(double code)
            => offsets.TryGetValue((float)code, out Vector2 offset) ? offset : new Vector2(0f, 0f);
    }

    internal static partial class GhostPlaybackLogic
    {
        /// <summary>Pure: a pose's angle or share of the way at <paramref name="ut"/>. A shown group, a label
        /// and smoke change at once.</summary>
        internal static double ModPoseValueAt(ModPoseGhostInfo p, double ut)
        {
            if (p.groups != null || p.labels != null || p.emitters != null || p.effect != null) return p.target;
            double elapsed = ut - p.segmentStartUT;
            if (double.IsNaN(elapsed) || double.IsInfinity(elapsed) || elapsed < 0.0) elapsed = 0.0;
            double travel = p.target - p.segmentStartValue;
            bool back = Math.Abs(p.target) < Math.Abs(p.segmentStartValue) && !double.IsNaN(p.backUnitsPerSecond);
            double rate = back ? p.backUnitsPerSecond : p.unitsPerSecond;
            double moved = elapsed * (p.segmentRate > rate ? p.segmentRate : rate);
            return moved >= Math.Abs(travel) ? p.target : p.segmentStartValue + Math.Sign(travel) * moved;
        }

        /// <summary>Pure: sends a pose to a target, from where it stands or at once.</summary>
        internal static void SendModPose(ModPoseGhostInfo p, double target, double ut, bool snap)
        {
            if (p.balloon != null)
            {
                SendKerBalloon(p, target, ut, snap);
                return;
            }
            if (p.round)
            {
                bool up = target >= 0.0;
                target = ModPartPoses.Round(target);
                double at = ModPoseValueAt(p, ut);
                p.segmentStartValue = snap ? target
                    : TryRoundOnTheWay(p, at, target, out double start) ? start : RoundStart(at, target, up);
            }
            else
            {
                p.segmentStartValue = snap ? target : ModPoseValueAt(p, ut);
                // Hiding a bubble, or showing it, is no change of its size.
                if (p.bubble != null && target * p.segmentStartValue < 0.0) p.segmentStartValue = -p.segmentStartValue;
            }
            p.segmentStartUT = ut;
            p.segmentRate = double.NaN;
            p.target = target;
        }

        /// <summary>Pure: the target a recorded value stands for on this ghost.</summary>
        internal static double ModPoseTargetOf(ModPoseGhostInfo p, float recorded)
            => p.balloon != null ? KerBalloonModule.StateOf(recorded)
                : p.armClips != null ? (float)MepLabArm.SecondsAt(recorded, p.armSeconds)
                : p.round ? ModPartPoses.Round(recorded) : recorded;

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

        /// <summary>Pure: the angle to start from, below or above the target by the way there. A ghost still
        /// behind an earlier step may be just past the target: it goes back, not all the way round.</summary>
        internal static double RoundStart(double from, double to, bool up)
        {
            double way = ModPartPoses.Round(up ? to - from : from - to);
            if (way > 330.0) way -= 360.0;
            return up ? to - way : to + way;
        }

        /// <summary>Pure: a pose still turning is sent to a place on the way it is on, as when the player stops
        /// the joint: it goes straight there, ahead or back. The recorded way round is the real part's, which
        /// may turn faster than the ghost and so stop on its other side.</summary>
        private static bool TryRoundOnTheWay(ModPoseGhostInfo p, double at, double to, out double start)
        {
            double low = Math.Min(p.segmentStartValue, p.target);
            double place = low + ModPartPoses.Round(to - low);
            start = at + (to - place);
            return at != p.target && place <= Math.Max(p.segmentStartValue, p.target);
        }

        private static List<ModPoseGhostInfo> ModPosesOf(GhostPlaybackState state)
            => state?.synthesizedMotionInfos?.modPoses;

        /// <summary>Pure: back to the start snapshot's targets, moving nothing.</summary>
        private static void ResetModPoses(GhostPlaybackState state)
        {
            List<ModPoseGhostInfo> poses = ModPosesOf(state);
            for (int i = 0; poses != null && i < poses.Count; i++)
            {
                poses[i].folded = poses[i].startsFolded;
                poses[i].refolded = false;
                poses[i].held = poses[i].spawnHeld;
                SendModPose(poses[i], poses[i].spawnTarget, 0.0, snap: true);
                if (poses[i].speedOrdinal >= 0) poses[i].unitsPerSecond = poses[i].spawnUnitsPerSecond;
            }
        }

        /// <summary>Pure: what a pose stands at before the first event.</summary>
        internal static void SetModPoseSpawn(ModPoseGhostInfo p, float target)
        {
            // The mod writes -1 for a height nobody has set.
            if (p.heldClip != null && target < 0f) target = p.foldedValue;
            p.spawnHeld = p.held = target;
            p.folded = p.startsFolded;
            p.refolded = false;
            p.spawnTarget = p.startsFolded ? p.foldedValue : target;
            SendModPose(p, p.spawnTarget, 0.0, snap: true);
        }

        /// <summary>
        /// The part has deployed or folded. At the first deploy a clip that waited for it runs to its target
        /// once the deploy clip is out. At a later one it runs back to its folded place while the deploy
        /// clip's second half plays, and stays there until a new target is set: the module goes to a target
        /// only when it changes (<c>ModuleKerbetrotterDockingAdjustment.Update</c>, decompiled).
        /// </summary>
        internal static void FollowDeployWithPoses(GhostPlaybackState state, PartEvent evt, bool extended, bool snap)
        {
            List<ModPoseGhostInfo> poses = ModPosesOf(state);
            for (int i = 0; poses != null && i < poses.Count; i++)
            {
                ModPoseGhostInfo p = poses[i];
                if (p.heldClip == null || p.partPersistentId != evt.partPersistentId) continue;
                if (!extended) p.refolded = !p.folded;
                if (!extended || (!p.folded && !p.refolded)) continue;
                double wait = !snap && state.deployableInfos != null
                    && state.deployableInfos.TryGetValue(evt.partPersistentId, out DeployableGhostInfo deploy)
                    && deploy != null ? deploy.clipLengthSeconds : 0.0;
                SendModPose(p, p.folded ? p.held : p.foldedValue, evt.ut + (p.folded ? wait : wait * 0.5), snap);
                p.folded = p.refolded = false;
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
                float saved = p.defaultTarget;
                for (int n = 0; baseline.modPoseTargets != null && n < baseline.modPoseTargets.Count; n++)
                {
                    if (baseline.modPoseTargets[n].Key == p.ordinal) saved = baseline.modPoseTargets[n].Value;
                    if (baseline.modPoseTargets[n].Key == p.speedOrdinal)
                        p.unitsPerSecond = p.spawnUnitsPerSecond = p.unitsPerSpeed * baseline.modPoseTargets[n].Value;
                }
                SetModPoseSpawn(p, p.armClips != null ? (float)ModPoseTargetOf(p, saved) : saved);
                if (p.balloon != null) DriveKerBalloon(state, p, KerBalloonFillAt(p, 0.0));
                else if (p.bubble != null) DriveSupercavity(state, p, p.spawnTarget, 0.0);
                else if (MayWriteModPose(state, p)) WriteModPose(p, ModPoseShown(p, p.spawnTarget));
                applied++;
            }
            return applied;
        }

        /// <summary>
        /// Whether the pose may write its transforms now. A clip pair shares transforms with the part's deploy
        /// clip, so it writes only while the part stands out. Once it stops standing out, the pose goes to its
        /// rest, which is where the deploy clip ends: the transforms the deploy clip leaves alone (the bones of
        /// a tube's hose) are put there once, the others are the deploy clip's.
        /// </summary>
        internal static bool MayWriteModPose(GhostPlaybackState state, ModPoseGhostInfo p)
        {
            if (p.clip == null) return true;
            if (state.deployableInfos != null
                && state.deployableInfos.TryGetValue(p.partPersistentId, out DeployableGhostInfo tube)
                && tube != null)
            {
                if (tube.currentDeployed && !tube.transitionActive) return true;
                if (p.writtenValue != 0.0)
                {
                    p.writtenValue = 0.0;
                    WriteClipPair(p, tube.transforms);
                }
                return false;
            }
            p.writtenValue = 0.0;
            return false;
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
            p.held = evt.value;
            p.refolded = false;
            if (p.folded) return GhostPartEventOutcome.Applied;
            if (p.target == ModPoseTargetOf(p, evt.value)) return GhostPartEventOutcome.AlreadyInState;
            double since = evt.ut - p.segmentStartUT;
            bool jumps = p.jumpsAtRest && (p.target == 0.0 || ModPoseTargetOf(p, evt.value) == 0.0);
            SendModPose(p, p.armClips != null ? ModPoseTargetOf(p, evt.value) : evt.value, evt.ut,
                jumps || IsAtTrajectoryStart(evt, trajectoryStartUT));
            // The module moves its clips by drawn frames, and faster back on Retract than after an undock.
            if ((p.clip != null || p.restRotation.HasValue) && since > 0.0)
                p.segmentRate = Math.Abs(p.target - p.segmentStartValue) / (since > p.followSeconds ? p.followSeconds : since);
            return GhostPartEventOutcome.Applied;
        }

        /// <summary>Writes every pose that moved since its last write.</summary>
        private static void DriveModPoses(GhostPlaybackState state, SynthesizedMotionGhostInfos synth, double currentUT)
        {
            int moved = 0;
            for (int i = 0; synth.modPoses != null && i < synth.modPoses.Count; i++)
            {
                if (synth.modPoses[i].balloon != null)
                {
                    if (DriveKerBalloon(state, synth.modPoses[i], KerBalloonFillAt(synth.modPoses[i], currentUT))) moved++;
                    continue;
                }
                if (synth.modPoses[i].bubble != null)
                {
                    if (DriveSupercavity(state, synth.modPoses[i], ModPoseValueAt(synth.modPoses[i], currentUT), currentUT)) moved++;
                    continue;
                }
                double value = ModPoseShownAt(synth.modPoses[i], currentUT);
                // The deploy clip writes the whole of a transform a held clip shares with it.
                if (!MayWriteModPose(state, synth.modPoses[i])
                    || value == synth.modPoses[i].writtenValue && synth.modPoses[i].heldClip == null) continue;
                WriteModPose(synth.modPoses[i], value);
                moved++;
            }
            if (moved > 0)
                ParsekLog.VerboseRateLimited("GhostVisual", "mod-pose-drive-" + (state.vesselName ?? "unknown"),
                    $"Mod part poses driven: {moved} (vessel='{state.vesselName ?? "unknown"}')", 10.0);
        }

        /// <summary>The Unity half of a restart: every pose that moved goes back to the start snapshot's.</summary>
        private static int RestoreModPoses(GhostPlaybackState state, SynthesizedMotionGhostInfos synth)
        {
            int restored = 0;
            for (int i = 0; synth.modPoses != null && i < synth.modPoses.Count; i++)
            {
                synth.modPoses[i].steer = 0f;
                double value = ModPoseShown(synth.modPoses[i], synth.modPoses[i].spawnTarget);
                if (!MayWriteModPose(state, synth.modPoses[i]) || synth.modPoses[i].writtenValue == value) continue;
                if (synth.modPoses[i].balloon != null)
                {
                    SendKerBalloon(synth.modPoses[i], synth.modPoses[i].spawnTarget, 0.0, snap: true);
                    if (DriveKerBalloon(state, synth.modPoses[i], KerBalloonFillAt(synth.modPoses[i], 0.0))) restored++;
                    continue;
                }
                if (synth.modPoses[i].bubble != null) DriveSupercavity(state, synth.modPoses[i], value, 0.0);
                else WriteModPose(synth.modPoses[i], value);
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
            => p.restRotation.HasValue && value == 0.0 ? p.restRotation.Value : TrajectoryMath.PureMultiply(
                TrajectoryMath.PureMultiply(p.before, EulerRotation(p.baseAngles + p.anglesPerDegree * (float)value)),
                p.after);

        /// <summary>Pure: the local position of a pose that slides, at a share of the way or in metres.</summary>
        internal static Vector3 ModPosePosition(ModPoseGhostInfo p, double value)
            => p.fromPosition + (p.toPosition - p.fromPosition)
                * (float)(p.inMetres ? value : Math.Min(Math.Max(value, 0.0), 1.0));

        /// <summary>Pure: whether an object that comes into sight at one value is in sight at another.</summary>
        internal static bool ModPoseShows(float from, double value) => value >= from - 1e-4;

        /// <summary>Pure: where a clip pair holds its own clip, 0 to 1. The module keeps a hundredth off both ends.</summary>
        internal static double ModPoseClipPosition(ModPoseGhostInfo p, double value)
            => Math.Min(Math.Max(p.clipRest + p.clipPerUnit * value, 0.01), 0.99);

        /// <summary>Pure: one transform of a clip at a position.</summary>
        internal static ConverterLoopPose ModClipPoseAt(ConverterLoopPose[] samples, double position)
        {
            ResolveModClipSample(position, samples.Length, out int a, out int b, out float share);
            return BlendPoses(samples[a], samples[b], share);
        }

        private static ConverterLoopPose BlendPoses(ConverterLoopPose a, ConverterLoopPose b, float share)
            => new ConverterLoopPose
            {
                pos = a.pos + (b.pos - a.pos) * share,
                rot = TrajectoryMath.PureSlerp(a.rot, b.rot, share),
                scale = a.scale + (b.scale - a.scale) * share,
            };

        /// <summary>Pure: transform <paramref name="index"/> of a clip pair, half of each clip. The two lists
        /// name the same transforms in the same order (<see cref="GhostVisualBuilder.JoinClipPair"/>).</summary>
        internal static ConverterLoopPose ModClipPairPose(ModPoseGhostInfo p, int index)
            => BlendPoses(
                ModClipPoseAt(p.clip[index].samples, ModPoseClipPosition(p, p.writtenValue)),
                ModClipPoseAt(p.partner.clip[index].samples, ModPoseClipPosition(p.partner, p.partner.writtenValue)), 0.5f);

        /// <summary>Pure: the transforms of a clip pair the part's deploy clip does not move.</summary>
        internal static List<int> ClipPairOwnTransforms(ModPoseGhostInfo p, List<DeployableTransformState> deploy)
        {
            var own = new List<int>();
            for (int i = 0; i < p.clip.Count; i++)
            {
                Transform t = p.clip[i].t;
                if (deploy == null || !deploy.Exists(d => ReferenceEquals(d.t, t))) own.Add(i);
            }
            return own;
        }

        /// <summary>Writes a clip pair where its two values say, leaving out what <paramref name="deploy"/>
        /// moves (null: nothing).</summary>
        [MethodImpl(MethodImplOptions.NoInlining)]
        private static void WriteClipPair(ModPoseGhostInfo p, List<DeployableTransformState> deploy)
        {
            List<int> own = deploy == null ? null : ClipPairOwnTransforms(p, deploy);
            for (int n = 0; n < (own?.Count ?? p.clip.Count); n++)
            {
                int i = own?[n] ?? n;
                if (p.clip[i].t == null) continue;
                ConverterLoopPose pose = ModClipPairPose(p, i);
                p.clip[i].t.localPosition = pose.pos;
                p.clip[i].t.localRotation = pose.rot;
                p.clip[i].t.localScale = pose.scale;
            }
        }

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
            if (p.shownFrom != null)
            {
                foreach (KeyValuePair<GameObject, float> o in p.shownFrom)
                    if (o.Key != null) o.Key.SetActive(ModPoseShows(o.Value, value));
                return;
            }
            if (p.limitClip != null)
            {
                WriteModClip(p.limitClip, value / p.clipFull);
                return;
            }
            if (p.armClips != null)
            {
                int clip = MepLabArm.ClipAt(value, p.armSeconds, out double position);
                // The jam on the way back does not move the sample rack, so the way out puts that in its place first.
                if (clip != 1) WriteModClip(p.armClips[1], clip == 0 ? 0.0 : 1.0);
                WriteModClip(p.armClips[clip], position);
                return;
            }
            if (p.groups != null || p.labels != null || p.emitters != null || p.effect != null || p.heldClip != null)
            {
                WriteModPoseChoice(p, value);
                return;
            }
            if (p.clip != null) WriteClipPair(p, null);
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

        [MethodImpl(MethodImplOptions.NoInlining)]
        private static void WriteModPoseChoice(ModPoseGhostInfo p, double value)
        {
            if (p.groups != null)
            {
                // An object may be in several groups: the shown one goes last.
                for (int g = 0; g < p.groups.Length; g++)
                    if (g != value) SetTransformsActive(p.groups[g], false);
                if (value >= 0.0 && value < p.groups.Length) SetTransformsActive(p.groups[(int)value], true);
            }
            for (int i = 0; p.labels != null && i < p.labels.Count; i++)
            {
                Material material = p.labels[i].renderer != null ? p.labels[i].renderer.sharedMaterial : null;
                if (material != null) material.SetTextureOffset(p.labels[i].property, p.labels[i].OffsetOf(value));
            }
            SetKspEmittersEnabled(p.emitters, value != 0.0);
            if (p.effect != null) WriteEffectGroup(p.effect, (float)value);
            // Positions only: the deploy clip scales a transform this one moves.
            for (int i = 0; p.heldClip != null && i < p.heldClip.transforms.Count; i++)
            {
                ModClipTransform moved = p.heldClip.transforms[i];
                if (moved.t == null) continue;
                ResolveModClipSample(value, moved.samples.Length, out int from, out int to, out float share);
                moved.t.localPosition = Vector3.Lerp(moved.samples[from].pos, moved.samples[to].pos, share);
            }
        }
    }
}
