using System;
using System.Collections.Generic;
using System.Runtime.CompilerServices;
using UnityEngine;

namespace Parsek
{
    // A part whose recorder writes deploy events for several modules (two standalone
    // ModuleAnimateGeneric doors, a tube that arms and then extends). Each module has its own
    // DeployableGhostInfo, joined by their clips list, and an event moves the info of its own module.
    // state.deployableInfos keeps the first one, so a part with one module costs a null check.
    //
    // Which clip poses a transform that several of them carry, per channel (position, rotation,
    // scale), out of the clips that change that channel:
    //   1. a clip that holds its pose beats one that has released it; of two that hold it the
    //      higher animation layer wins, then the one that started moving last, and of two that
    //      stand still the one that is out;
    //   2. when none holds, the one that released last left its pose on the transform.
    // A clip holds from a load on, and while it moves. It releases when its motion ends, and when
    // another clip of its layer starts.
    // From stock (ModuleAnimateGeneric, decompiled KSP 1.12.5): OnStart enables every clip's
    // state at weight 1 on the module's layer at its saved time; the toggle calls
    // Animation.Play(name), which stops the other clips of that layer; at the end the module
    // never enables the state again. Assumed from Unity's documentation of the legacy Animation:
    // a weight-1 state covers the lower layers, and a clip that reached its end stops writing and
    // leaves the last pose. Two resting clips of ONE layer would blend in Unity after a load; here the
    // one that is out stands for the blend, and the later module when both are out or both in. A
    // recording begun after the press, with no load between, finds the pressed clip alone on the
    // transform (MKS's wide leg turns one way by one button and the other way by a second).
    // A control surface or airbrake beside such clips has no clip and never releases: stock writes its
    // transform every physics step, and a clip that is still enabled writes over it afterwards. So a
    // surface poses a transform only while no clip that moves it holds.
    // The one-shot modules (StagedAnimation, the animated decouplers; sources read) only set their
    // clip's layer and time at OnStart, so nothing holds that clip until it is played: a launch
    // tower's staged copy of an arm leaves the arm where the arm's own button put it.
    internal static partial class GhostPlaybackLogic
    {
        private const float ClipMovesPositionSqr = 1e-8f;
        private const float ClipMovesRotationDeg = 0.01f;
        private const float ClipMovesScaleSqr = 1e-8f;

        /// <summary>The release UT of a clip that never posed anything, and of a one-shot clip played before
        /// the recording: earlier than any recorded one, the played one after the other.</summary>
        private const double NeverPosedUT = double.NegativeInfinity, PlayedBeforeUT = double.MinValue;

        /// <summary>
        /// Pure: the clip an event of <paramref name="moduleIndex"/> moves. On a part with one
        /// deploy module that is its clip whatever the index says; on a part with several, the
        /// clip of that module, or null when it was not built.
        /// </summary>
        internal static DeployableGhostInfo SelectDeployableClip(DeployableGhostInfo primary, int moduleIndex)
        {
            if (primary?.clips == null) return primary;
            List<DeployableGhostInfo> clips = primary.clips;
            for (int i = 0; i < clips.Count; i++)
                if (moduleIndex == CargoBayClip ? clips[i].cargoBay : clips[i].moduleIndex == moduleIndex) return clips[i];
            return null;
        }

        /// <summary>Stands for a cargo bay's clip where a module index is asked for: a bay's events
        /// carry no module. The last index an event key holds, which no part's module reaches.</summary>
        internal const int CargoBayClip = DeployLimitEvents.BayClipIndex;

        /// <summary>Pure: the clip index an event names on a part with several clips.</summary>
        internal static int DeployClipIndexOf(PartEvent evt)
            => evt.eventType == PartEventType.CargoBayOpened || evt.eventType == PartEventType.CargoBayClosed
                ? CargoBayClip : evt.moduleIndex;

        internal static bool HasSeveralDeployClips(GhostPlaybackState state, uint pid)
            => state?.deployableInfos != null && state.deployableInfos.TryGetValue(pid, out DeployableGhostInfo info)
                && info?.clips != null;

        /// <summary>The clip of a part's module on the ghost, or null.</summary>
        internal static DeployableGhostInfo FindDeployableClip(GhostPlaybackState state, uint pid, int moduleIndex)
            => state?.deployableInfos != null && state.deployableInfos.TryGetValue(pid, out DeployableGhostInfo info)
                ? SelectDeployableClip(info, moduleIndex)
                : null;

        /// <summary>Unity-free: a part's deploy clip and its engine clip as two clips of one part, each
        /// moved by the events of its own module.</summary>
        internal static void JoinClips(
            DeployableGhostInfo deploy, int deployModuleIndex, DeployableGhostInfo engine, int engineModuleIndex)
        {
            var clips = new List<DeployableGhostInfo> { deploy, engine };
            deploy.moduleIndex = deployModuleIndex;
            engine.moduleIndex = engineModuleIndex;
            deploy.clips = engine.clips = clips;
            BindSharedDeployTransforms(clips);
        }

        /// <summary>Pure: the part's clip that follows its engines, or null.</summary>
        internal static DeployableGhostInfo EngineClipOf(DeployableGhostInfo primary)
        {
            if (primary?.clips == null) return primary != null && primary.engineClip != EngineClipLink.None ? primary : null;
            return primary.clips.Find(c => c.engineClip != EngineClipLink.None);
        }

        /// <summary>
        /// Pure: the module a part's one saved deploy state belongs to. An engine clip has no saved state,
        /// so beside one that is the other clip. 0, which any clip answers to, on a part with one clip.
        /// </summary>
        internal static int SavedDeployClipIndex(GhostPlaybackState state, uint pid)
        {
            if (state?.deployableInfos == null || !state.deployableInfos.TryGetValue(pid, out DeployableGhostInfo primary)
                || primary?.clips == null || EngineClipOf(primary) == null) return 0;
            return primary.clips.Find(c => c.engineClip == EngineClipLink.None)?.moduleIndex ?? 0;
        }

        /// <summary>
        /// Puts every other clip of the part into the immediate state the primary was put in (the
        /// spawn and loop-cycle stow). Nothing on a part with one deploy module.
        /// </summary>
        internal static void StowSiblingDeployClips(GhostPlaybackState state, DeployableGhostInfo primary)
        {
            if (primary?.clips == null) return;
            List<DeployableGhostInfo> clips = primary.clips;
            for (int i = 0; i < clips.Count; i++)
            {
                if (ReferenceEquals(clips[i], primary)) continue;
                ApplyDeployableState(state,
                    new PartEvent { partPersistentId = primary.partPersistentId, moduleIndex = clips[i].moduleIndex },
                    deployed: false);
            }
        }

        /// <summary>
        /// Pure: what a clip changes on a transform between its two ends or anywhere along its shape.
        /// </summary>
        internal static DeployPoseChannels ResolveMovedChannels(DeployableTransformState ts)
        {
            DeployPoseChannels moves = MovedBetween(
                ts.stowedPos, ts.stowedRot, ts.stowedScale, ts.deployedPos, ts.deployedRot, ts.deployedScale);
            if (!HasDeployCurve(ts)) return moves;
            for (int k = 0; k < ts.curveFractions.Length; k++)
                moves |= MovedBetween(ts.stowedPos, ts.stowedRot, ts.stowedScale,
                    ts.curvePos[k], ts.curveRot[k], ts.curveScale[k]);
            return moves;
        }

        private static DeployPoseChannels MovedBetween(
            Vector3 posA, Quaternion rotA, Vector3 scaleA, Vector3 posB, Quaternion rotB, Vector3 scaleB)
        {
            DeployPoseChannels moves = DeployPoseChannels.None;
            if ((posA - posB).sqrMagnitude > ClipMovesPositionSqr) moves |= DeployPoseChannels.Position;
            if (QuaternionAngleDeg(rotA, rotB) > ClipMovesRotationDeg) moves |= DeployPoseChannels.Rotation;
            if ((scaleA - scaleB).sqrMagnitude > ClipMovesScaleSqr) moves |= DeployPoseChannels.Scale;
            return moves;
        }

        /// <summary>
        /// Finds the transforms more than one clip of a part carries. Unity-free: transforms are
        /// compared by reference.
        /// </summary>
        internal static void BindSharedDeployTransforms(List<DeployableGhostInfo> clips)
        {
            List<DeploySharedTransform> found = null;
            var first = new Dictionary<object, DeploySharedClip>(ByReference.Instance);
            var shared = new Dictionary<object, DeploySharedTransform>(ByReference.Instance);
            for (int c = 0; c < clips.Count; c++)
            {
                List<DeployableTransformState> transforms = clips[c].transforms;
                clips[c].sharedTransforms = null;
                for (int i = 0; transforms != null && i < transforms.Count; i++)
                {
                    object key = transforms[i].t;
                    if (key == null) continue;
                    var entry = new DeploySharedClip
                    {
                        clip = c, transform = i, moves = ResolveMovedChannels(transforms[i]),
                    };
                    if (!first.TryGetValue(key, out DeploySharedClip other))
                    {
                        first[key] = entry;
                        continue;
                    }
                    if (!shared.TryGetValue(key, out DeploySharedTransform s))
                    {
                        s = new DeploySharedTransform { t = transforms[i].t };
                        s.clips.Add(other);
                        MarkShared(clips, other);
                        shared[key] = s;
                        if (found == null) found = new List<DeploySharedTransform>();
                        found.Add(s);
                    }
                    s.clips.Add(entry);
                    MarkShared(clips, entry);
                }
            }
            for (int c = 0; c < clips.Count; c++) clips[c].sharedPoses = found;
        }

        private static void MarkShared(List<DeployableGhostInfo> clips, DeploySharedClip entry)
        {
            DeployableGhostInfo info = clips[entry.clip];
            if (info.sharedTransforms == null) info.sharedTransforms = new bool[info.transforms.Count];
            info.sharedTransforms[entry.transform] = true;
        }

        /// <summary>UnityEngine.Object compares through the engine; the key here is the managed reference.</summary>
        private sealed class ByReference : IEqualityComparer<object>
        {
            internal static readonly ByReference Instance = new ByReference();
            bool IEqualityComparer<object>.Equals(object a, object b) => ReferenceEquals(a, b);
            int IEqualityComparer<object>.GetHashCode(object o) => RuntimeHelpers.GetHashCode(o);
        }

        /// <summary>
        /// Pure: which clip poses one channel of a shared transform (the rule at the top of this
        /// file), as an index into <paramref name="entries"/>. The first when no clip moves it.
        /// </summary>
        internal static int PickSharedChannelClip(
            List<DeployableGhostInfo> clips, List<DeploySharedClip> entries, DeployPoseChannels channel)
        {
            int best = -1;
            for (int i = 0; i < entries.Count; i++)
            {
                if ((entries[i].moves & channel) == 0) continue;
                if (best < 0 || CoversSharedPose(clips[entries[i].clip], clips[entries[best].clip])) best = i;
            }
            return best < 0 ? 0 : best;
        }

        /// <summary>Pure: whether a later module's clip covers an earlier one's pose; it wins a tie.</summary>
        internal static bool CoversSharedPose(DeployableGhostInfo later, DeployableGhostInfo earlier)
        {
            bool laterHolds = HoldsPose(later), earlierHolds = HoldsPose(earlier);
            if (laterHolds != earlierHolds) return laterHolds;
            if (IsSurface(later) != IsSurface(earlier)) return IsSurface(earlier);
            if (!laterHolds && later.poseReleasedUT != earlier.poseReleasedUT)
                return later.poseReleasedUT > earlier.poseReleasedUT;
            if (later.clipLayer != earlier.clipLayer) return later.clipLayer > earlier.clipLayer;
            if (!laterHolds) return true;
            if (!later.transitionActive && !earlier.transitionActive && later.currentDeployed != earlier.currentDeployed)
                return later.currentDeployed;
            return MovingSinceUT(later) >= MovingSinceUT(earlier);
        }

        private static bool IsSurface(DeployableGhostInfo info)
            => info.surfaceComposition != SurfaceDeflectionComposition.None;

        private static bool HoldsPose(DeployableGhostInfo info)
            => info.transitionActive || double.IsNaN(info.poseReleasedUT);

        private static double MovingSinceUT(DeployableGhostInfo info)
            => info.transitionActive ? info.transitionStartUT : double.NegativeInfinity;

        /// <summary>
        /// Called when a clip's motion has ended, before its transition is cleared: stock's
        /// Animation stops writing the clip. A start seed is the state the craft was in, not a
        /// motion, so it releases nothing. Nothing on a part whose clips move separate transforms.
        /// </summary>
        internal static void EndDeployClipMotion(GhostPlaybackState state, DeployableGhostInfo info)
        {
            if (info.sharedPoses == null || IsSurface(info)) return;
            double endUT = info.transitionEventUT;
            if (double.IsNaN(endUT))
                endUT = info.transitionStartUT + ClampDeployableClipSeconds(MotionClipSeconds(info))
                    * Math.Abs(info.transitionTargetFraction - info.transitionStartFraction);
            double recordedUT = double.IsNaN(info.transitionEventUT) ? info.transitionStartUT : info.transitionEventUT;
            if (IsStartSeedUT(state, recordedUT)) return;
            info.poseReleasedUT = endUT;
        }

        /// <summary>
        /// Called when a clip's motion starts: stock's Animation.Play stops the other clips of its
        /// layer. One that is itself moving is left to release at its own end.
        /// </summary>
        internal static void ReleaseSameLayerClips(
            GhostPlaybackState state, DeployableGhostInfo moving, double startUT, double eventUT)
        {
            if (moving.sharedPoses == null || IsSurface(moving) || IsStartSeedUT(state, eventUT)) return;
            List<DeployableGhostInfo> clips = moving.clips;
            for (int i = 0; i < clips.Count; i++)
            {
                DeployableGhostInfo other = clips[i];
                if (ReferenceEquals(other, moving) || IsSurface(other) || other.clipLayer != moving.clipLayer
                    || other.transitionActive || !double.IsNaN(other.poseReleasedUT)) continue;
                other.poseReleasedUT = startUT;
            }
        }

        /// <summary>
        /// Called when a walk that started over consumes the event of a motion whose end pose the
        /// clip still has: nothing is armed, so the releases of that motion are taken here.
        /// </summary>
        internal static void ReplayEndedDeployClipMotion(GhostPlaybackState state, DeployableGhostInfo info, double eventUT)
        {
            if (info.sharedPoses == null || IsSurface(info) || IsStartSeedUT(state, eventUT)) return;
            // A second event of a one-shot clip that has run already: nothing plays.
            if (info.notHeldOnLoad && info.poseReleasedUT > PlayedBeforeUT) return;
            ReleaseSameLayerClips(state, info, eventUT, eventUT);
            info.poseReleasedUT = eventUT;
        }

        // The trajectory's start, set by ApplyPartEvents before its walk.
        private static bool IsStartSeedUT(GhostPlaybackState state, double ut)
            => state != null && ut <= state.parachuteGrowthFloorUT;

        /// <summary>
        /// A walk from the first event starts over from a loaded craft: every clip holds its pose
        /// until the replayed events release it again.
        /// </summary>
        internal static void RestoreDeployClipHolds(GhostPlaybackState state)
        {
            if (state?.deployableInfos == null) return;
            foreach (KeyValuePair<uint, DeployableGhostInfo> kvp in state.deployableInfos)
            {
                RestDeployClipHolds(kvp.Value?.clips);
            }
        }

        /// <summary>
        /// The holds of a loaded craft whose clips stand where their currentDeployed says. Every clip
        /// holds its pose but the one-shot ones; of those, one that has been played left its pose on the
        /// transforms and stopped the other clips of its layer.
        /// </summary>
        internal static void RestDeployClipHolds(List<DeployableGhostInfo> clips)
        {
            for (int i = 0; clips != null && i < clips.Count; i++)
                clips[i].poseReleasedUT = !clips[i].notHeldOnLoad ? double.NaN
                    : clips[i].currentDeployed ? PlayedBeforeUT : NeverPosedUT;
            for (int i = 0; clips != null && i < clips.Count; i++)
            {
                if (!clips[i].notHeldOnLoad || !clips[i].currentDeployed) continue;
                for (int o = 0; o < clips.Count; o++)
                    if (clips[o].clipLayer == clips[i].clipLayer && double.IsNaN(clips[o].poseReleasedUT))
                        clips[o].poseReleasedUT = NeverPosedUT;
            }
        }

        /// <summary>Writes every shared transform of the part from the clips' current fractions.</summary>
        [MethodImpl(MethodImplOptions.NoInlining)]
        private static void WriteSharedDeployTransforms(DeployableGhostInfo info)
        {
            List<DeployableGhostInfo> clips = info.clips;
            List<DeploySharedTransform> shared = info.sharedPoses;
            for (int i = 0; shared != null && i < shared.Count; i++)
            {
                DeploySharedTransform s = shared[i];
                if (s.t == null) continue;
                int p = PickSharedChannelClip(clips, s.clips, DeployPoseChannels.Position);
                int r = PickSharedChannelClip(clips, s.clips, DeployPoseChannels.Rotation);
                int c = PickSharedChannelClip(clips, s.clips, DeployPoseChannels.Scale);
                PoseOfSharedClip(clips, s.clips[p], out Vector3 pos, out Quaternion rot, out Vector3 scale);
                if (r != p) PoseOfSharedClip(clips, s.clips[r], out _, out rot, out _);
                if (c != p) PoseOfSharedClip(clips, s.clips[c], out _, out _, out scale);
                s.t.localPosition = pos;
                s.t.localRotation = rot;
                s.t.localScale = scale;
            }
        }

        /// <summary>Pure: the pose one clip gives a shared transform at the clip's current fraction.</summary>
        internal static void PoseOfSharedClip(
            List<DeployableGhostInfo> clips, DeploySharedClip entry, out Vector3 pos, out Quaternion rot, out Vector3 scale)
        {
            DeployableGhostInfo info = clips[entry.clip];
            DeployableTransformState ts = info.transforms[entry.transform];
            if (info.deployFraction <= 1e-4f)
            {
                pos = ts.stowedPos; rot = ts.stowedRot; scale = ts.stowedScale;
            }
            else if (info.deployFraction >= 1f - 1e-4f)
            {
                pos = ts.deployedPos; rot = ts.deployedRot; scale = ts.deployedScale;
            }
            else
            {
                EvaluateDeployablePose(ts, info.deployFraction, out pos, out rot, out scale);
            }
        }
    }
}
