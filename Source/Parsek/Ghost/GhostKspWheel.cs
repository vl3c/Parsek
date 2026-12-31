using System;
using System.Collections.Generic;
using System.Globalization;
using System.Runtime.CompilerServices;
using UnityEngine;

namespace Parsek
{
    /// <summary>A wheel mesh that rolls. Vectors are in the ghost part's own frame.</summary>
    internal sealed class KspWheelRoller
    {
        public Transform t;
        public Vector3 axisLocal;
        /// <summary>In metres, at the part's own size.</summary>
        public float radius;
        public Vector3 position;
        public Vector3 forward;
        public Vector3 right;
        /// <summary>The steering of the same wheel, whose turn moves the way it rolls. Null for none.</summary>
        public KspWheelSteer steer;
    }

    /// <summary>A steering transform. Vectors are in the ghost part's own frame.</summary>
    internal sealed class KspWheelSteer
    {
        public Transform t;
        public Quaternion rest = Quaternion.identity;
        public Vector3 axisLocal;
        public float maxDegrees;
        /// <summary>The landing gear's own pose turns the wheel, not this entry.</summary>
        public bool byGear;
        public Vector3 position;
        public Vector3 forward;
        public Vector3 right;
        public float writtenDegrees;
    }

    /// <summary>A suspension transform: it slides along one line of its parent.</summary>
    internal sealed class KspWheelStrut
    {
        public Transform t;
        public Vector3 rest;
        /// <summary>What one metre of suspension adds to the local position.</summary>
        public Vector3 perMeter;
        public float travel;
        public float offset;
        public float retractedPosition;
        public float deployStart;
        public float deployEnd;
        public float writtenLength = float.NaN;
    }

    /// <summary>A transform a player's slider moves, which on a folding part follows the fold.</summary>
    internal sealed class KspWheelSlider
    {
        public Transform t;
        public Vector3 restPosition;
        public Quaternion restRotation;
        public Vector3 restScale;
        public Vector3 position;
        public Vector3 eulerAngles;
        public Vector3 scale;
        public float writtenFraction = float.NaN;
    }

    /// <summary>A track's belt. Vectors are in the ghost part's own frame.</summary>
    internal sealed class KspWheelBelt
    {
        /// <summary>Its material is this ghost's own; the entry glow may swap it, so it is asked each time.</summary>
        public Renderer renderer;
        /// <summary>In metres, at the part's own size.</summary>
        public float length;
        public int direction;
        public Vector3 position;
        public Vector3 forward;
        public float writtenOffset;
    }

    /// <summary>A clip the wheels play (Critter Crawler's walk). Vectors are in the ghost part's own frame.</summary>
    internal sealed class KspWheelDriveClip
    {
        public ModClipGhostInfo clip;
        /// <summary>What of it the part's fold does not move, which goes back to the clip's start when the
        /// part folds; the rest is the fold's then. Null for nothing.</summary>
        public ModClipGhostInfo besideFold;
        public readonly List<Vector3> positions = new List<Vector3>();
        public readonly List<Vector3> forwards = new List<Vector3>();
        /// <summary>The wheel whose way of turning is the clip's.</summary>
        public int leader;
        public float clipsPerMeter;
        public bool wraps;
        /// <summary>The library starts a clip at its end, which is a wrapped one's start.</summary>
        public float phase = 1f;
        /// <summary>What was posed last, and where; null when something else may have moved it since.</summary>
        public ModClipGhostInfo written;
        public float writtenPosition;
    }

    /// <summary>An adjustable landing gear's transforms and how they stand on the model.</summary>
    internal sealed class KspWheelGearRig
    {
        public KspWheelGearSpec spec;
        public Transform strut, targetArm, target, targetRotator, wheelContainer;
        public Transform leftDoor, rightDoor, rearDoor, rearDoorFlip;
        public Quaternion strutRest, targetArmRest, containerRest;
        public Quaternion leftDoorRest, rightDoorRest, rearDoorRest, rearDoorFlipRest;
        public Vector3 containerPosition;
        /// <summary>What the drawn-out strut adds to the container's local position.</summary>
        public Vector3 extension;
        /// <summary>The suspension's full travel, in metres.</summary>
        public float travel;
        public float writtenTime = float.NaN;
        public float writtenHang = float.NaN;
        public float writtenSteering = float.NaN;
    }

    /// <summary>One part with KSPWheel modules (<see cref="KspWheelSpec"/>).</summary>
    internal sealed class KspWheelPartGhostInfo
    {
        public uint partPersistentId;
        public Transform partRoot;
        public readonly List<KspWheelRoller> rollers = new List<KspWheelRoller>();
        public readonly List<KspWheelSteer> steers = new List<KspWheelSteer>();
        public readonly List<KspWheelStrut> struts = new List<KspWheelStrut>();
        public readonly List<KspWheelSlider> sliders = new List<KspWheelSlider>();
        public readonly List<KspWheelBelt> belts = new List<KspWheelBelt>();
        public readonly List<KspWheelDriveClip> driveClips = new List<KspWheelDriveClip>();
        public KspWheelGearRig gear;
        /// <summary>The part's transform constraints: its linkages, run again after a write.</summary>
        public List<LookAtConstraintGhostInfo> constraints;
        /// <summary>Its share of the craft's springs (<see cref="KspWheelSpec.RestingCompression"/>).</summary>
        public float springSum;
        /// <summary>The part folds, so its deploy state says whether its wheels stand.</summary>
        public bool folds;

        /// <summary>What a fold moves beside the leg's own clip; a piece the part lacks is null.</summary>
        public List<Transform> FoldingPieces()
        {
            var pieces = new List<Transform>();
            foreach (KspWheelSlider s in sliders) pieces.Add(s.t);
            foreach (KspWheelStrut s in struts) pieces.Add(s.t);
            if (gear != null)
                pieces.AddRange(new[] { gear.strut, gear.targetArm, gear.wheelContainer, gear.leftDoor,
                    gear.rightDoor, gear.rearDoor, gear.rearDoorFlip });
            return pieces;
        }

        // This frame's state.
        public bool active;
        public bool deployed;
        public bool broken;
        public float deployFraction = 1f;
    }

    /// <summary>
    /// The KSPWheel parts of one ghost and what they share: how the ghost moves over the ground and how
    /// far its suspensions are pressed in. Nothing of it is recorded; all of it follows from the recorded
    /// path, as the rolling of stock wheels does.
    /// </summary>
    internal sealed class KspWheelGhostSet
    {
        public readonly List<KspWheelPartGhostInfo> parts = new List<KspWheelPartGhostInfo>();
        public double lastUT = double.NaN;
        public Quaternion lastRotation;
        /// <summary>Radians per second about the local up.</summary>
        public float yawRate;
        /// <summary>0 hanging, up to 1 pressed in fully; NaN before the first frame.</summary>
        public float compression = float.NaN;
    }

    internal static partial class GhostPlaybackLogic
    {
        /// <summary>How fast a ghost's suspensions go between hanging and resting, in travels per second.</summary>
        internal const float KspWheelSettlePerSecond = 3f;

        /// <summary>A belt that ran less than this in a frame stands still.</summary>
        private const float MinBeltMeters = 1e-5f;

        /// <summary>
        /// Rolls, steers and presses in the KSPWheel wheels of a ghost for this frame. A ghost without one
        /// pays one null check. Runs after the deploy clips, whose fraction a folding leg reads.
        /// </summary>
        internal static void UpdateKspWheels(GhostPlaybackState state, double currentUT, List<TrackSection> trackSections)
        {
            KspWheelGhostSet set = state?.synthesizedMotionInfos?.kspWheels;
            if (set == null || set.parts.Count == 0 || double.IsNaN(currentUT)) return;

            double elapsed = currentUT - set.lastUT;
            bool jumped = !(elapsed >= 0.0) || elapsed > MaxSynthSampleSeconds;
            float dt = jumped ? 0f : (float)elapsed;
            bool onGround = ResolveWheelGroundContact(trackSections, currentUT, ref state.wheelGroundContact);
            bool rolls = false;
            Vector3 up = Vector3.zero, velocity = Vector3.zero;
            if (onGround) rolls = TryResolveWheelGroundSpeedInputs(state, out up, out velocity);
            LogWheelGroundContactDecision(state, currentUT, onGround);
            DriveKspWheels(state, set, onGround, rolls, up, velocity, dt, jumped);
            set.lastUT = currentUT;
        }

        /// <summary>The ghost's KSPWheel leg or landing gear of that part, or null.</summary>
        internal static KspWheelPartGhostInfo FindFoldingKspWheel(GhostPlaybackState state, uint partPersistentId)
            => state?.synthesizedMotionInfos?.kspWheels?.parts.Find(p => p.folds && p.partPersistentId == partPersistentId);

        /// <summary>Stands a folding part out in the air, whatever the recording says: the part ghost parity
        /// sweep's framing.</summary>
        internal static void PoseKspWheelOut(KspWheelPartGhostInfo part)
        {
            part.deployed = true;
            part.broken = false;
            part.deployFraction = 1f;
            PoseKspWheelPart(part, 0f);
            PoseKspDriveClips(part);
            if (part.gear != null) PoseKspWheelGear(part.gear, 1f, 1f, 0f);
            ApplyLookAtConstraints(part.constraints);
        }

        /// <summary>Pure over the info: whether a part's wheels stand, and how far it is folded out.</summary>
        internal static void ReadKspWheelDeploy(KspWheelPartGhostInfo part, DeployableGhostInfo fold)
        {
            bool still = fold == null || !fold.transitionActive;
            part.deployed = !part.folds || (fold != null && still && fold.currentDeployed);
            part.deployFraction = !part.folds ? 1f : fold == null ? 0f
                : still ? (fold.currentDeployed ? 1f : 0f) : fold.deployFraction;
        }

        /// <summary>Pure: the craft's suspension on its way to where it rests.</summary>
        internal static float NextKspWheelCompression(float current, float target, float dt, bool jumped)
        {
            if (float.IsNaN(current) || jumped) return target;
            float step = KspWheelSettlePerSecond * dt;
            return Math.Abs(target - current) <= step ? target : current + Math.Sign(target - current) * step;
        }

        /// <summary>Pure: radians per second about <paramref name="up"/> of the turn
        /// <paramref name="turn"/> made in <paramref name="dt"/>, by the shorter way.</summary>
        internal static float YawRateOf(Quaternion turn, Vector3 up, float dt)
        {
            if (!(dt > 0f)) return 0f;
            double half = Math.Atan2(turn.x * up.x + turn.y * up.y + turn.z * up.z, turn.w);
            if (half > Math.PI / 2) half -= Math.PI;
            else if (half < -Math.PI / 2) half += Math.PI;
            return (float)(2.0 * half / dt);
        }

        [MethodImpl(MethodImplOptions.NoInlining)]
        private static void DriveKspWheels(GhostPlaybackState state, KspWheelGhostSet set,
            bool onGround, bool rolls, Vector3 up, Vector3 velocity, float dt, bool jumped)
        {
            if (state.ghost == null) return;
            Transform ghost = state.ghost.transform;
            Quaternion rotation = ghost.rotation;
            up = up.normalized;
            if (dt > 0f || jumped)
            {
                set.yawRate = rolls && !jumped
                    ? YawRateOf(rotation * Quaternion.Inverse(set.lastRotation), up, dt) : 0f;
                set.lastRotation = rotation;
            }

            float springs = 0f;
            for (int i = 0; i < set.parts.Count; i++)
            {
                KspWheelPartGhostInfo part = set.parts[i];
                part.active = part.partRoot != null && part.partRoot.gameObject.activeInHierarchy;
                if (!part.active) continue;
                DeployableGhostInfo fold = null;
                if (part.folds) state.deployableInfos?.TryGetValue(part.partPersistentId, out fold);
                ReadKspWheelDeploy(part, fold);
                part.broken = IsGhostWheelDamaged(state, part.partPersistentId);
                if (part.deployed && !part.broken) springs += part.springSum;
            }
            set.compression = NextKspWheelCompression(
                set.compression, onGround ? KspWheelSpec.RestingCompression(springs) : 0f, dt, jumped);

            Vector3 origin = ghost.position;
            int written = 0;
            for (int i = 0; i < set.parts.Count; i++)
            {
                KspWheelPartGhostInfo part = set.parts[i];
                if (!part.active) continue;
                bool moved = PoseKspWheelPart(part, set.compression);
                if (part.rollers.Count > 0 || part.steers.Count > 0 || part.belts.Count > 0 || part.driveClips.Count > 0)
                    moved |= RollKspWheelPart(part, rolls && part.deployed && !part.broken,
                        origin, velocity, up * set.yawRate, dt);
                moved |= PoseKspDriveClips(part);
                if (part.gear != null)
                    moved |= PoseKspWheelGear(part.gear, part.deployFraction, 1f - set.compression,
                        GearSteeringOf(part));
                if (!moved) continue;
                ApplyLookAtConstraints(part.constraints);
                written++;
            }
            if (written > 0)
                ParsekLog.VerboseRateLimited("GhostVisual", "ksp-wheels-" + (state.vesselName ?? "unknown"),
                    $"KSPWheel parts driven: {written}/{set.parts.Count} vessel='{state.vesselName ?? "unknown"}' " +
                    $"ground={onGround} pressed={set.compression.ToString("F2", CultureInfo.InvariantCulture)} " +
                    $"yaw={set.yawRate.ToString("F2", CultureInfo.InvariantCulture)}rad/s", 10.0);
        }

        /// <summary>The part's sliders and suspensions; writes only what changed. True when something did.</summary>
        [MethodImpl(MethodImplOptions.NoInlining)]
        private static bool PoseKspWheelPart(KspWheelPartGhostInfo part, float compression)
        {
            bool moved = false;
            for (int i = 0; i < part.sliders.Count; i++)
            {
                KspWheelSlider s = part.sliders[i];
                if (s.writtenFraction == part.deployFraction || s.t == null) continue;
                s.writtenFraction = part.deployFraction;
                s.t.localPosition = s.restPosition + s.position * s.writtenFraction;
                s.t.localRotation = s.restRotation * Quaternion.Euler(s.eulerAngles * s.writtenFraction);
                s.t.localScale = s.restScale + s.scale * s.writtenFraction;
                moved = true;
            }
            for (int i = 0; i < part.struts.Count; i++)
            {
                KspWheelStrut s = part.struts[i];
                float length = KspWheelSpec.StrutLength(s.travel, s.offset, s.retractedPosition, s.deployStart,
                    s.deployEnd, part.deployed, part.broken, part.deployFraction, compression);
                if (s.writtenLength == length || s.t == null) continue;
                s.writtenLength = length;
                s.t.localPosition = s.rest + s.perMeter * length;
                moved = true;
            }
            return moved;
        }

        /// <summary>Steers the part's wheels the way they travel and rolls them. The ground speed at a wheel
        /// is the ghost's own plus what its turning adds there, so tracks turning on the spot run
        /// against each other.</summary>
        [MethodImpl(MethodImplOptions.NoInlining)]
        private static bool RollKspWheelPart(KspWheelPartGhostInfo part, bool rolls,
            Vector3 origin, Vector3 velocity, Vector3 turn, float dt)
        {
            if (!(dt > 0f)) return false;
            bool moved = false;
            Vector3 arm = Vector3.zero;
            if (rolls)
            {
                Quaternion toPart = Quaternion.Inverse(part.partRoot.rotation);
                arm = toPart * (part.partRoot.position - origin);
                velocity = toPart * velocity;
                turn = toPart * turn;
            }
            for (int i = 0; i < part.steers.Count; i++)
            {
                KspWheelSteer s = part.steers[i];
                float target = 0f;
                if (rolls)
                {
                    Vector3 at = velocity + Vector3.Cross(turn, arm + s.position);
                    target = KspWheelSteeringDegrees(Vector3.Dot(at, s.forward), Vector3.Dot(at, s.right), s.maxDegrees);
                }
                float next = SlewTowardDegrees(s.writtenDegrees, target, WheelSteeringSlewDegPerSec, dt);
                if (next == s.writtenDegrees || s.t == null) continue;
                s.writtenDegrees = next;
                if (s.byGear) continue;
                s.t.localRotation = s.rest * Quaternion.AngleAxis(next, s.axisLocal);
                moved = true;
            }
            for (int i = 0; rolls && i < part.rollers.Count; i++)
            {
                KspWheelRoller r = part.rollers[i];
                Vector3 at = velocity + Vector3.Cross(turn, arm + r.position);
                Vector3 forward = r.forward;
                if (r.steer != null && r.steer.writtenDegrees != 0f)
                {
                    float steer = r.steer.writtenDegrees * Mathf.Deg2Rad;
                    forward = r.forward * Mathf.Cos(steer) + r.right * Mathf.Sin(steer);
                }
                float degrees = ComputeWheelSpinDeltaDegrees(at, forward, r.radius, dt);
                if (Mathf.Abs(degrees) <= 0.0001f || r.t == null) continue;
                r.t.localRotation = r.t.localRotation * Quaternion.AngleAxis(degrees, r.axisLocal);
                moved = true;
            }
            for (int i = 0; rolls && i < part.belts.Count; i++)
            {
                KspWheelBelt b = part.belts[i];
                float meters = Vector3.Dot(velocity + Vector3.Cross(turn, arm + b.position), b.forward) * dt;
                if (Mathf.Abs(meters) < MinBeltMeters || b.renderer == null) continue;
                b.writtenOffset = KspWheelSpec.NextBeltOffset(b.writtenOffset, meters, b.length, b.direction);
                Material material = b.renderer.sharedMaterial;
                if (material == null) continue;
                var offset = new Vector2(b.writtenOffset, 0f);
                material.SetTextureOffset("_MainTex", offset);
                material.SetTextureOffset("_BumpMap", offset);
            }
            for (int i = 0; rolls && i < part.driveClips.Count; i++)
            {
                KspWheelDriveClip c = part.driveClips[i];
                float speed = 0f, lead = 0f;
                for (int w = 0; w < c.positions.Count; w++)
                {
                    float at = Vector3.Dot(velocity + Vector3.Cross(turn, arm + c.positions[w]), c.forwards[w]);
                    speed += Mathf.Abs(at);
                    if (w == c.leader) lead = at;
                }
                float meters = speed / c.positions.Count * dt * (lead < 0f ? -1f : 1f);
                c.phase = KspWheelSpec.NextDrivePhase(c.phase, meters, c.clipsPerMeter, c.wraps);
            }
            return moved;
        }

        /// <summary>
        /// Stands the part's drive clips where their wheels took them. A part that is not out, or is
        /// broken, has them at their start, and a folding one leaves what the fold moves to the fold.
        /// </summary>
        private static bool PoseKspDriveClips(KspWheelPartGhostInfo part)
        {
            bool moved = false;
            for (int i = 0; i < part.driveClips.Count; i++)
            {
                KspWheelDriveClip c = part.driveClips[i];
                if (!part.deployed || part.broken) c.phase = 1f;
                float position = !part.deployed || part.broken ? 0f : KspWheelSpec.DriveClipPosition(c.phase, c.wraps);
                ModClipGhostInfo clip = part.deployed ? c.clip : c.besideFold;
                if (c.written == clip && c.writtenPosition == position) continue;
                c.written = clip;
                c.writtenPosition = position;
                if (clip == null) continue;
                WriteModClip(clip, position);
                moved = true;
            }
            return moved;
        }

        /// <summary>
        /// Pure: the angle that points a wheel the way it travels, in degrees, positive to the right.
        /// <paramref name="forwardSpeed"/> and <paramref name="sideSpeed"/> are the ground speed at the
        /// wheel along the part's own forward and right; a wheel rolling backwards points its line, not
        /// its nose.
        /// </summary>
        internal static float KspWheelSteeringDegrees(float forwardSpeed, float sideSpeed, float maxDegrees)
        {
            if (maxDegrees <= 0f
                || forwardSpeed * forwardSpeed + sideSpeed * sideSpeed
                    < MinWheelSteeringGroundSpeed * MinWheelSteeringGroundSpeed)
                return 0f;
            double degrees = forwardSpeed == 0f ? (sideSpeed > 0f ? 90.0 : -90.0)
                : Math.Atan(sideSpeed / forwardSpeed) * (180.0 / Math.PI);
            return (float)Math.Max(-maxDegrees, Math.Min(maxDegrees, degrees));
        }

        /// <summary>The part as built, hanging free.</summary>
        internal static void PoseKspWheelPartOnce(KspWheelPartGhostInfo part)
        {
            bool moved = PoseKspWheelPart(part, 0f) | PoseKspDriveClips(part);
            // The start state's fold is posed after this and may take the clips' transforms.
            foreach (KspWheelDriveClip clip in part.driveClips) clip.written = null;
            if (part.gear != null) moved |= PoseKspWheelGear(part.gear, part.deployFraction, 1f, 0f);
            if (moved) ApplyLookAtConstraints(part.constraints);
        }

        private static float GearSteeringOf(KspWheelPartGhostInfo part)
        {
            for (int i = 0; i < part.steers.Count; i++)
                if (part.steers[i].byGear) return part.steers[i].writtenDegrees;
            return 0f;
        }

        /// <summary>
        /// Stands a landing gear as <c>KSPWheelAdjustableGear.updateAnimation</c> (KSPWheel.dll,
        /// decompiled) does, in its order: every step starts from the model's own pose, so nothing adds up
        /// over time. <paramref name="hang"/> is the share of the travel the wheel hangs down. Writes
        /// nothing while none of its three inputs changed.
        /// </summary>
        [MethodImpl(MethodImplOptions.NoInlining)]
        internal static bool PoseKspWheelGear(KspWheelGearRig rig, float time, float hang, float steering)
        {
            if (rig.writtenTime == time && rig.writtenHang == hang && rig.writtenSteering == steering) return false;
            if (rig.strut == null || rig.target == null) return false;
            rig.writtenTime = time;
            rig.writtenHang = hang;
            rig.writtenSteering = steering;
            KspWheelGearSpec spec = rig.spec;
            KspWheelGearPose pose = KspWheelSpec.GearPoseAt(spec, time);

            rig.leftDoor.localRotation = rig.leftDoorRest * Quaternion.Euler(pose.sideDoors, 0f, 0f);
            rig.rightDoor.localRotation = rig.rightDoorRest * Quaternion.Euler(pose.sideDoors, 0f, 0f);
            // One transform on some models.
            rig.rearDoor.localRotation = rig.rearDoorRest;
            rig.rearDoorFlip.localRotation = rig.rearDoorFlipRest;
            rig.rearDoor.Rotate(pose.rearDoor, 0f, 0f, Space.Self);
            if (spec.flipped && spec.allowFlip) rig.rearDoorFlip.Rotate(0f, 0f, 180f, Space.Self);

            rig.strut.localRotation = rig.strutRest * Quaternion.Euler(pose.strutAngle, 0f, 0f);
            Transform container = rig.wheelContainer, target = rig.target;
            container.localPosition = rig.containerPosition + rig.extension * pose.reach;
            container.localRotation = rig.containerRest;
            if (spec.flipped) container.Rotate(0f, 180f, 0f, Space.Self);
            container.Rotate(0f, 0f, pose.wheelAngle, Space.Self);
            container.Rotate(0f, pose.wheelFold + steering, 0f, Space.Self);

            target.position = container.position - container.up * (rig.travel * hang * pose.reach);
            target.rotation = container.rotation;
            target.RotateAround(rig.strut.position, spec.sideMode ? rig.strut.right : rig.strut.up, pose.strutFold);
            target.Rotate(-pose.bogeyFold, 0f, 0f, Space.Self);
            rig.targetRotator.rotation = target.rotation;
            rig.targetRotator.Rotate(pose.bogeyFold, 0f, 0f, Space.Self);
            LookLocked(rig.targetRotator, rig.strut.position, 2, 0f);
            rig.targetArm.localRotation = rig.targetArmRest;
            if (pose.reach > 0f) LookLocked(rig.targetArm, target.position, 0, 180f);
            return true;
        }

        [MethodImpl(MethodImplOptions.NoInlining)]
        private static void LookLocked(Transform t, Vector3 worldPosition, int axis, float offsetDegrees)
        {
            float turn = LockedLookDegrees(t.InverseTransformPoint(worldPosition), axis) + offsetDegrees;
            if (float.IsNaN(turn)) return;
            t.localRotation *= Quaternion.AngleAxis(turn,
                axis == 0 ? Vector3.right : axis == 1 ? Vector3.up : Vector3.forward);
        }

        /// <summary>Unity-free: a loop cycle starts over. The transforms follow at the next frame.</summary>
        internal static void ResetKspWheels(KspWheelGhostSet set)
        {
            if (set == null) return;
            set.lastUT = double.NaN;
            set.lastRotation = default(Quaternion);
            set.yawRate = 0f;
            set.compression = float.NaN;
            foreach (KspWheelPartGhostInfo part in set.parts)
                foreach (KspWheelDriveClip clip in part.driveClips)
                {
                    clip.phase = 1f;
                    clip.written = null;
                }
        }
    }
}
