using System;
using System.Collections.Generic;
using System.Globalization;
using System.Runtime.CompilerServices;
using UnityEngine;

namespace Parsek
{
    // Parachute canopy growth: each stage opens from its recorded event over stock's clip time.
    internal static partial class GhostPlaybackLogic
    {
        #region Canopy growth

        /// <summary>
        /// Segments a stage's clip is sampled in at build time (so <c>CanopyGrowthSegments + 1</c>
        /// poses a stage). Stock chute clips run 1 to 13 s; 24 segments keep the clip's easing.
        /// </summary>
        internal const int CanopyGrowthSegments = 24;

        /// <summary>The longest stage the ghost plays out; a longer one is cut to this.</summary>
        internal const float MaxCanopyStageSeconds = 60f;

        /// <summary>
        /// Stock's time for one stage: the clip's length over the module's speed
        /// (<c>ModuleParachute.PlayDeployAnimation</c> sets <c>Anim[clip].speed</c> to
        /// <c>semiDeploymentSpeed</c> / <c>deploymentSpeed</c> and plays from time 0). A speed that is
        /// not a positive number reads as 1. NaN when the clip has no length (the stage then snaps).
        /// </summary>
        internal static float CanopyStageSeconds(float clipLengthSeconds, float speed)
        {
            if (float.IsNaN(clipLengthSeconds) || float.IsInfinity(clipLengthSeconds) || clipLengthSeconds <= 0f)
                return float.NaN;
            if (float.IsNaN(speed) || float.IsInfinity(speed) || speed <= 0f)
                speed = 1f;
            return Math.Min(clipLengthSeconds / speed, MaxCanopyStageSeconds);
        }

        /// <summary>
        /// Where a stage's clip stands (normalized time 0..1) at <paramref name="ut"/>, for a stage
        /// that started at <paramref name="startUT"/> and runs <paramref name="durationSeconds"/>:
        /// linear in time, as stock's Animation advances it. A pure function of the UTs, so a seek,
        /// a rewind, a loop cycle and a second call in one frame all read the same value.
        /// <paramref name="complete"/> is true at or past the end, and for an unusable start or
        /// duration (the stage then shows its end).
        /// </summary>
        internal static float CanopyStageProgressAt(double ut, double startUT, float durationSeconds, out bool complete)
        {
            complete = true;
            if (double.IsNaN(ut) || double.IsInfinity(ut) || double.IsNaN(startUT) || double.IsInfinity(startUT)
                || float.IsNaN(durationSeconds) || float.IsInfinity(durationSeconds) || durationSeconds <= 0f)
                return 1f;
            double elapsed = ut - startUT;
            if (elapsed >= durationSeconds)
                return 1f;
            complete = false;
            if (elapsed <= 0.0)
                return 0f;
            return (float)(elapsed / durationSeconds);
        }

        /// <summary>
        /// The two samples around <paramref name="progress"/> on a curve of
        /// <paramref name="sampleCount"/> evenly spaced samples, and the fraction between them.
        /// Clamps progress to 0..1; a one-sample curve reads sample 0.
        /// </summary>
        internal static void ResolveCanopyCurveSegment(float progress, int sampleCount, out int i0, out int i1, out float frac)
        {
            i0 = 0; i1 = 0; frac = 0f;
            if (sampleCount <= 1)
                return;
            if (float.IsNaN(progress) || progress <= 0f)
                return;
            int last = sampleCount - 1;
            if (progress >= 1f)
            {
                i0 = last; i1 = last;
                return;
            }
            float x = progress * last;
            i0 = (int)Math.Floor(x);
            if (i0 >= last) i0 = last - 1;
            i1 = i0 + 1;
            frac = x - i0;
        }

        /// <summary>
        /// Whether a parachute stage event opens over the clip (true) or shows its end at once
        /// (false). A start seed (an event at or before the trajectory's first UT: stock was
        /// already open when the recording began) and an event with no UT show the end; so does a
        /// trajectory with no known first UT only when the event itself has none.
        /// </summary>
        internal static bool ShouldGrowCanopyFromEvent(double eventUT, double floorUT)
        {
            if (double.IsNaN(eventUT) || double.IsInfinity(eventUT))
                return false;
            if (double.IsNaN(floorUT) || double.IsInfinity(floorUT))
                return true;
            return eventUT > floorUT + 1e-6;
        }

        /// <summary>
        /// The first UT a trajectory plays (the later of its declared start and its first point),
        /// where the recorder writes its start seeds. NaN when neither is known.
        /// </summary>
        internal static double ResolveParachuteGrowthFloorUT(IPlaybackTrajectory rec)
        {
            if (rec == null)
                return double.NaN;
            double floor = rec.StartUT;
            List<TrajectoryPoint> points = rec.Points;
            if (points != null && points.Count > 0)
            {
                double first = points[0].ut;
                if (double.IsNaN(floor) || first > floor)
                    floor = first;
            }
            return floor;
        }

        /// <summary>Componentwise lerp (pure, so headless tests reach it).</summary>
        internal static Vector3 LerpCanopyVector(Vector3 a, Vector3 b, float t)
            => new Vector3(a.x + (b.x - a.x) * t, a.y + (b.y - a.y) * t, a.z + (b.z - a.z) * t);

        /// <summary>
        /// Normalized lerp along the shorter arc (pure; samples are a 24th of a clip apart, where
        /// it and a slerp agree to well under a degree).
        /// </summary>
        internal static Quaternion NlerpCanopyRotation(Quaternion a, Quaternion b, float t)
        {
            float dot = a.x * b.x + a.y * b.y + a.z * b.z + a.w * b.w;
            float s = dot < 0f ? -1f : 1f;
            float x = a.x + (s * b.x - a.x) * t;
            float y = a.y + (s * b.y - a.y) * t;
            float z = a.z + (s * b.z - a.z) * t;
            float w = a.w + (s * b.w - a.w) * t;
            float m = (float)Math.Sqrt((double)x * x + (double)y * y + (double)z * z + (double)w * w);
            if (!(m > 1e-6f))
                return b;
            return new Quaternion(x / m, y / m, z / m, w / m);
        }

        /// <summary>Overwrites a curve's root position / rotation with one pose (EVA canopies).</summary>
        internal static void PinGrowthCurvePose(CanopyGrowthCurve curve, Vector3 pos, Quaternion rot)
        {
            if (curve == null)
                return;
            if (curve.pos != null)
                for (int k = 0; k < curve.pos.Length; k++) curve.pos[k] = pos;
            if (curve.rot != null)
                for (int k = 0; k < curve.rot.Length; k++) curve.rot[k] = rot;
        }

        /// <summary>
        /// The time a chute's ghost needs after its last stage event to show that stage's end:
        /// the longer of its two grown stages, never under <paramref name="floorSeconds"/>.
        /// </summary>
        internal static double ParachuteSettleSeconds(ParachuteGhostInfo info, double floorSeconds)
        {
            double settle = double.IsNaN(floorSeconds) || floorSeconds < 0.0 ? 0.0 : floorSeconds;
            if (info == null) return settle;
            if (info.isRealChute)
            {
                // A RealChute deploy from packed plays both clips back to back.
                double both = 0.0;
                if (IsUsableGrowthCurve(info.semiGrowth)) both += info.semiGrowth.durationSeconds;
                if (IsUsableGrowthCurve(info.deployedGrowth)) both += info.deployedGrowth.durationSeconds;
                return Math.Max(settle, both);
            }
            if (IsUsableGrowthCurve(info.semiGrowth)) settle = Math.Max(settle, info.semiGrowth.durationSeconds);
            if (IsUsableGrowthCurve(info.deployedGrowth)) settle = Math.Max(settle, info.deployedGrowth.durationSeconds);
            return settle;
        }

        private static CanopyGrowthCurve GrowthCurveFor(ParachuteGhostInfo info, CanopyPoseStage stage)
        {
            if (info == null) return null;
            if (stage == CanopyPoseStage.SemiDeployed) return info.semiGrowth;
            if (stage == CanopyPoseStage.Deployed) return info.deployedGrowth;
            return null;
        }

        internal static bool IsUsableGrowthCurve(CanopyGrowthCurve curve)
            => curve != null && curve.scale != null && curve.scale.Length >= 2
               && !float.IsNaN(curve.durationSeconds) && curve.durationSeconds > 0f;

        /// <summary>
        /// Starts a stage's growth at its recorded event UT when the ghost carries that stage's
        /// clip and the event is not a start seed. False: the caller shows the stage's end pose.
        /// </summary>
        internal static bool TryBeginCanopyGrowth(
            GhostPlaybackState state, ParachuteGhostInfo info, CanopyPoseStage stage, double eventUT)
        {
            if (info == null) return false;
            CanopyGrowthCurve curve = GrowthCurveFor(info, stage);
            double floor = state != null ? state.parachuteGrowthFloorUT : double.NaN;
            if (!IsUsableGrowthCurve(curve) || !ShouldGrowCanopyFromEvent(eventUT, floor))
            {
                StopCanopyGrowth(info);
                return false;
            }
            info.growthStage = stage;
            info.growthStartUT = eventUT;
            info.growthProgress = 0f;
            info.chainedDeployedStartUT = double.NaN;
            // Rate-limited per part and stage: a prime or scrub re-walks the events and re-arms
            // the same stage at the same UT.
            ParsekLog.VerboseRateLimited("GhostVisual",
                "canopy-growth-armed-" + info.partPersistentId.ToString(CultureInfo.InvariantCulture) + "-" + stage,
                $"Canopy growth armed: pid={info.partPersistentId.ToString(CultureInfo.InvariantCulture)} stage={stage} " +
                $"eventUT={eventUT.ToString("0.###", CultureInfo.InvariantCulture)} " +
                $"duration={curve.durationSeconds.ToString("0.###", CultureInfo.InvariantCulture)}s " +
                $"bones={(info.canopyBones != null ? info.canopyBones.Count : 0).ToString(CultureInfo.InvariantCulture)} " +
                $"vessel='{state?.vesselName ?? "unknown"}'", 5.0);
            return true;
        }

        /// <summary>Stops a canopy's growth (cut, repack, destroyed, loop reset, a snapped stage).</summary>
        internal static void StopCanopyGrowth(ParachuteGhostInfo info)
        {
            if (info == null) return;
            info.growthStage = CanopyPoseStage.Stowed;
            info.growthStartUT = double.NaN;
            info.growthProgress = 1f;
            info.chainedDeployedStartUT = double.NaN;
        }

        /// <summary>
        /// Poses a growing canopy at <paramref name="ut"/>; at the stage's end writes the exact end
        /// pose the snap writes and stops. True while still growing.
        /// </summary>
        internal static bool AdvanceCanopyGrowth(ParachuteGhostInfo info, double ut)
        {
            if (info == null || info.growthStage == CanopyPoseStage.Stowed)
                return false;
            CanopyPoseStage stage = info.growthStage;
            // A RealChute deploy chained after the pre-deployment clip: once its UT comes, the
            // full clip takes over from that UT (or, with no full clip, its end shows).
            if (ShouldStartChainedDeployedStage(stage, info.chainedDeployedStartUT, ut))
            {
                double chainedStart = info.chainedDeployedStartUT;
                info.chainedDeployedStartUT = double.NaN;
                if (!IsUsableGrowthCurve(info.deployedGrowth))
                {
                    if (info.canopyTransform != null)
                        WriteCanopyStageEndPose(info, CanopyPoseStage.Deployed);
                    StopCanopyGrowth(info);
                    return false;
                }
                info.growthStage = CanopyPoseStage.Deployed;
                info.growthStartUT = chainedStart;
                stage = CanopyPoseStage.Deployed;
            }
            CanopyGrowthCurve curve = GrowthCurveFor(info, stage);
            float progress = IsUsableGrowthCurve(curve)
                ? CanopyStageProgressAt(ut, info.growthStartUT, curve.durationSeconds, out _)
                : 1f;
            if (progress >= 1f && stage == CanopyPoseStage.SemiDeployed
                && !double.IsNaN(info.chainedDeployedStartUT))
            {
                // The pre-deployment clip has ended but the chained full clip has not begun
                // (a gap the caller's UT has not crossed yet): hold the clip's end.
                if (info.canopyTransform != null)
                    WriteCanopyStageEndPose(info, CanopyPoseStage.SemiDeployed);
                info.growthProgress = 1f;
                return true;
            }
            if (progress >= 1f)
            {
                if (info.canopyTransform != null)
                    WriteCanopyStageEndPose(info, stage);
                StopCanopyGrowth(info);
                return false;
            }
            info.growthProgress = progress;
            if (info.canopyTransform != null)
                WriteCanopyGrowthPose(info, curve, stage, progress);
            return true;
        }

        /// <summary>
        /// Whether a semi stage with a chained RealChute deploy hands over to the full clip at
        /// <paramref name="ut"/> (pure).
        /// </summary>
        internal static bool ShouldStartChainedDeployedStage(CanopyPoseStage growthStage,
            double chainedDeployedStartUT, double ut)
        {
            return growthStage == CanopyPoseStage.SemiDeployed
                && !double.IsNaN(chainedDeployedStartUT) && !double.IsInfinity(chainedDeployedStartUT)
                && !double.IsNaN(ut) && ut >= chainedDeployedStartUT;
        }

        /// <summary>How a RealChute canopy opens on a recorded ParachuteDeployed event.</summary>
        internal enum RealChuteDeployPlan
        {
            /// <summary>The full clip from the event (or its end for a seed or baseline).</summary>
            DeployedNow,
            /// <summary>From packed: the pre-deployment clip from the event, the full clip after it (RealChute's LowDeploy).</summary>
            SemiThenDeployed,
            /// <summary>During the pre-deployment clip: the full clip once that clip ends (RealChute's Deploy while the pre clip plays).</summary>
            ChainAfterSemi
        }

        /// <summary>
        /// RealChute's deploy order (<c>Parachute.LowDeploy</c> / <c>Deploy</c> /
        /// <c>UpdateParachute</c>): the full clip never starts while the pre-deployment clip
        /// plays, and a canopy opened straight from packed plays the pre clip first. Pure.
        /// <paramref name="deployedStartUT"/> is the UT the full clip starts (the event UT for
        /// <see cref="RealChuteDeployPlan.DeployedNow"/>).
        /// </summary>
        internal static RealChuteDeployPlan ResolveRealChuteDeployPlan(
            CanopyPoseStage shownStage, bool growFromEvent, bool semiUsable,
            CanopyPoseStage growthStage, double growthStartUT, float semiSeconds,
            double eventUT, out double deployedStartUT)
        {
            deployedStartUT = eventUT;
            if (!growFromEvent || !semiUsable || float.IsNaN(semiSeconds) || !(semiSeconds > 0f))
                return RealChuteDeployPlan.DeployedNow;
            if (shownStage == CanopyPoseStage.Stowed)
            {
                deployedStartUT = eventUT + semiSeconds;
                return RealChuteDeployPlan.SemiThenDeployed;
            }
            if (shownStage == CanopyPoseStage.SemiDeployed && growthStage == CanopyPoseStage.SemiDeployed
                && !double.IsNaN(growthStartUT) && growthStartUT + semiSeconds > eventUT)
            {
                deployedStartUT = growthStartUT + semiSeconds;
                return RealChuteDeployPlan.ChainAfterSemi;
            }
            return RealChuteDeployPlan.DeployedNow;
        }

        /// <summary>
        /// Whether a stage's end pose writes the canopy root's rotation. Not for a RealChute
        /// canopy whose aim is already running: RealChute turns the canopy with
        /// <c>LookRotation(drag, parachute.up)</c> every physics frame and its clips leave the
        /// rotation alone, so the canopy's roll about the riser carries from one aim to the
        /// next, through the end of a clip and from the pre-deployment stage into the full one.
        /// Writing the rest rotation there would make the next aim take its roll from the rest
        /// pose again (todo REALCHUTE-LIBRARY-ROOT-SCALE-AND-ROLL). A stock canopy's aim takes
        /// its up from the part, never from the canopy, so stock keeps the write.
        /// </summary>
        internal static bool StageEndPoseWritesRotation(bool isRealChute, CanopyPoseStage aimStage)
            => !isRealChute || aimStage == CanopyPoseStage.Stowed;

        /// <summary>
        /// The end pose of a stage, as the event appliers have always written it (root and
        /// bones). The aim, when armed, owns the root's rotation afterwards; a RealChute canopy
        /// already aimed keeps the rotation its aim left (<see cref="StageEndPoseWritesRotation"/>).
        /// </summary>
        [MethodImpl(MethodImplOptions.NoInlining)]
        internal static void WriteCanopyStageEndPose(ParachuteGhostInfo info, CanopyPoseStage stage)
        {
            Transform canopy = info.canopyTransform;
            bool writeRotation = StageEndPoseWritesRotation(info.isRealChute, info.canopyAimStage);
            if (stage == CanopyPoseStage.SemiDeployed)
            {
                canopy.localScale = info.semiDeployedCanopyScale;
                canopy.localPosition = info.semiDeployedCanopyPos;
                if (writeRotation) canopy.localRotation = info.semiDeployedCanopyRot;
            }
            else
            {
                canopy.localScale = info.deployedCanopyScale;
                canopy.localPosition = info.deployedCanopyPos;
                if (writeRotation) canopy.localRotation = info.deployedCanopyRot;
            }
            if (!writeRotation && ParsekLog.IsVerboseEnabled)
                ParsekLog.VerboseRateLimited("GhostVisual",
                    "realchute-endpose-roll-" + info.partPersistentId.ToString(CultureInfo.InvariantCulture) + "-" +
                    info.canopyIndex.ToString(CultureInfo.InvariantCulture),
                    $"RealChute canopy end pose: pid={info.partPersistentId.ToString(CultureInfo.InvariantCulture)} " +
                    $"canopy={info.canopyIndex.ToString(CultureInfo.InvariantCulture)} stage={stage} " +
                    $"aimStage={info.canopyAimStage}: rotation kept from the aim (the roll carries on)", 5.0);
            ApplyCanopyBonePoses(info, stage);
        }

        /// <summary>
        /// One frame of a growing stage: the root's scale and position from the curve (its
        /// rotation only when no aim owns it), and each rigged bone from its own curve.
        /// </summary>
        [MethodImpl(MethodImplOptions.NoInlining)]
        private static void WriteCanopyGrowthPose(
            ParachuteGhostInfo info, CanopyGrowthCurve curve, CanopyPoseStage stage, float progress)
        {
            Transform canopy = info.canopyTransform;
            ResolveCanopyCurveSegment(progress, curve.scale.Length, out int i0, out int i1, out float f);
            canopy.localScale = LerpCanopyVector(curve.scale[i0], curve.scale[i1], f);
            if (curve.pos != null && curve.pos.Length == curve.scale.Length)
                canopy.localPosition = LerpCanopyVector(curve.pos[i0], curve.pos[i1], f);
            if (!info.aimCanopy && curve.rot != null && curve.rot.Length == curve.scale.Length)
                canopy.localRotation = NlerpCanopyRotation(curve.rot[i0], curve.rot[i1], f);

            List<CanopyBonePose> bones = info.canopyBones;
            if (bones == null)
                return;
            for (int b = 0; b < bones.Count; b++)
            {
                CanopyBonePose bone = bones[b];
                if (bone?.bone == null)
                    continue;
                CanopyBoneCurve bc = stage == CanopyPoseStage.SemiDeployed ? bone.semiCurve : bone.deployedCurve;
                if (bc?.pos == null || bc.rot == null || bc.scale == null || bc.pos.Length < 2)
                    continue;
                ResolveCanopyCurveSegment(progress, bc.pos.Length, out int b0, out int b1, out float bf);
                bone.bone.localPosition = LerpCanopyVector(bc.pos[b0], bc.pos[b1], bf);
                bone.bone.localRotation = NlerpCanopyRotation(bc.rot[b0], bc.rot[b1], bf);
                bone.bone.localScale = LerpCanopyVector(bc.scale[b0], bc.scale[b1], bf);
            }
        }

        #endregion
    }
}
