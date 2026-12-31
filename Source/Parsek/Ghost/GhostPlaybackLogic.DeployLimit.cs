using System;
using System.Collections.Generic;
using System.Globalization;
using UnityEngine;

namespace Parsek
{
    /// <summary>
    /// What a ghost needs to follow a Deploy Limit slider moved in flight
    /// (<see cref="PartEventType.DeployLimitSet"/>): the whole clip, to cut the open end at another stop, and
    /// the end the ghost was built with, to go back to when the replay starts over. Null on a clip without
    /// the slider.
    /// </summary>
    internal sealed class DeployLimitClip
    {
        /// <summary>The clip time of the shut end: a cargo bay's <c>closedPosition</c>, else 0.</summary>
        public float closedTime;
        /// <summary>Resolves the clip from end to end on the ghost, for one built with its open end at a
        /// stop; null when the ghost was built with the whole clip. Asked once, at the first move.</summary>
        public Func<List<DeployableTransformState>> resolveWhole;
        public List<DeployableTransformState> wholeClip;

        /// <summary>The open end is a recorded move's; the fields below hold the built one.</summary>
        public bool moved;
        public List<DeployableTransformState> builtTransforms;
        public List<DeployableColorState> builtColors;
        public List<DeployClipLamp> builtLamps;
        public double builtExtendMotionSeconds, builtRetractMotionSeconds;
    }

    // A Deploy Limit slider moved in flight. Stock puts the clip at the new stop in one physics frame, from
    // any state (ModuleAnimateGeneric.FixedUpdate, KSP 1.12.5, decompiled: normalizedTime = animTime = stop,
    // speed 0), and later opens it as far as that stop. So the event poses the clip and moves its open end.
    // The ghost's poses run from shut (0) to its open end (1), so another stop is another open end.
    internal static partial class GhostPlaybackLogic
    {
        /// <summary>
        /// Puts the clip of a <see cref="PartEventType.DeployLimitSet"/> at the recorded stop, with no motion,
        /// and makes the stop its open end. One at the shut end shuts the clip and keeps the open end.
        /// </summary>
        internal static GhostPartEventOutcome ApplyDeployLimitEvent(GhostPlaybackState state, PartEvent evt)
        {
            if (state?.deployableInfos == null) return GhostPartEventOutcome.NoFamilyState;
            if (!state.deployableInfos.TryGetValue(evt.partPersistentId, out DeployableGhostInfo info))
                return GhostPartEventOutcome.NoInfoForPart;
            info = SelectDeployableClip(info, evt.moduleIndex);
            if (info == null) return GhostPartEventOutcome.NoInfoForPart;
            if (info.limit == null || !HasDeployablePose(info)) return GhostPartEventOutcome.NoResolvedVisual;

            float travel = DeployLimitTravel(evt.value, info.limit.closedTime);
            bool open = travel >= FlightRecorder.CargoBayMinStopDistanceFromClosed;
            if (open && !SetDeployLimitTravel(info, travel)) return GhostPartEventOutcome.NoResolvedVisual;

            info.transitionActive = false;
            info.transitionDurationSeconds = double.NaN;
            info.transitionEventUT = double.NaN;
            info.currentDeployed = open;
            state.activeDeployableTransitions?.Remove(info);
            if (info.clips != null)
            {
                // Stock plays the clip to hold it at the stop, which stops the others of its layer.
                ReleaseSameLayerClips(state, info, evt.ut, evt.ut);
                info.poseReleasedUT = double.NaN;
            }
            bool applied = ApplyDeployableFraction(info, open ? 1f : 0f);
            ParsekLog.Verbose("GhostVisual", string.Format(CultureInfo.InvariantCulture,
                "Deploy limit moved: pid={0} midx={1} ut={2:F2} stop={3:F3} travel={4:F3} open={5} motion={6:F2}s",
                evt.partPersistentId, evt.moduleIndex, evt.ut, evt.value, travel, open, info.extendMotionSeconds));
            return applied ? GhostPartEventOutcome.Applied : GhostPartEventOutcome.NoResolvedVisual;
        }

        /// <summary>Pure: the share of the clip between its shut end and a stop.</summary>
        internal static float DeployLimitTravel(float stop, float closedTime)
        {
            float travel = Math.Abs(stop - closedTime);
            return float.IsNaN(travel) ? 0f : Math.Min(travel, 1f);
        }

        /// <summary>Makes <paramref name="travel"/> of the whole clip the info's open end. False when the whole
        /// clip did not resolve on the ghost.</summary>
        internal static bool SetDeployLimitTravel(DeployableGhostInfo info, float travel)
        {
            DeployLimitClip limit = info.limit;
            if (limit.wholeClip == null)
                limit.wholeClip = limit.resolveWhole != null ? limit.resolveWhole() : info.transforms;
            if (limit.wholeClip == null) return false;
            if (!limit.moved)
            {
                limit.moved = true;
                limit.builtTransforms = info.transforms;
                limit.builtColors = info.colors;
                limit.builtLamps = info.lamps;
                limit.builtExtendMotionSeconds = info.extendMotionSeconds;
                limit.builtRetractMotionSeconds = info.retractMotionSeconds;
            }
            info.transforms = CutClipAt(limit.wholeClip, travel);
            info.colors = CutColorsAt(limit.builtColors, travel);
            info.lamps = CutLampsAt(limit.builtLamps, travel);
            if (IsEndMarkedDeployable(info)) StampEndMarkedMotion(info, 1f, 1f, travel);
            if (info.clips != null) BindSharedDeployTransforms(info.clips);
            return true;
        }

        /// <summary>
        /// Every clip a recorded slider moved gets the open end it was built with, and stands where it did
        /// along it: the replay starts over (a loop, a walk from the first event) or the ghost is handed to
        /// another recording.
        /// </summary>
        internal static void RestoreBuiltDeployLimits(GhostPlaybackState state)
        {
            if (state?.deployableInfos == null) return;
            foreach (DeployableGhostInfo info in state.deployableInfos.Values)
            {
                if (info?.clips == null)
                {
                    RestoreBuiltDeployLimit(info);
                    continue;
                }
                for (int i = 0; i < info.clips.Count; i++) RestoreBuiltDeployLimit(info.clips[i]);
            }
        }

        private static void RestoreBuiltDeployLimit(DeployableGhostInfo info)
        {
            DeployLimitClip limit = info?.limit;
            if (limit == null || !limit.moved) return;
            float fraction = info.deployFraction;
            bool atStartPose = info.atStartPose;
            // The whole clip can move transforms the built one leaves alone.
            ApplyDeployableFraction(info, 0f);
            info.transforms = limit.builtTransforms;
            info.colors = limit.builtColors;
            info.lamps = limit.builtLamps;
            info.extendMotionSeconds = limit.builtExtendMotionSeconds;
            info.retractMotionSeconds = limit.builtRetractMotionSeconds;
            limit.moved = false;
            if (info.clips != null) BindSharedDeployTransforms(info.clips);
            ApplyDeployableFraction(info, fraction);
            info.atStartPose = atStartPose;
        }

        /// <summary>
        /// Pure: a clip whose open end stands at <paramref name="travel"/> of the whole one. The shape up to
        /// there is kept, its keys over the shorter way; a new list, never the whole clip's own.
        /// </summary>
        internal static List<DeployableTransformState> CutClipAt(List<DeployableTransformState> whole, float travel)
        {
            var cut = new List<DeployableTransformState>(whole.Count);
            float[] fromKeys = null, toKeys = null;
            for (int i = 0; i < whole.Count; i++)
            {
                DeployableTransformState ts = whole[i];
                if (travel < 1f - 1e-4f)
                {
                    EvaluateDeployablePose(ts, travel, out ts.deployedPos, out ts.deployedRot, out ts.deployedScale);
                    if (HasDeployCurve(ts))
                    {
                        // The transforms of one clip share one key array, before and after.
                        if (!ReferenceEquals(ts.curveFractions, fromKeys))
                        {
                            fromKeys = ts.curveFractions;
                            toKeys = CutKeysAt(fromKeys, travel);
                        }
                        ts.curveFractions = toKeys;
                        ts.curvePos = CutValuesAt(ts.curvePos, toKeys.Length, ts.deployedPos);
                        ts.curveRot = CutValuesAt(ts.curveRot, toKeys.Length, ts.deployedRot);
                        ts.curveScale = CutValuesAt(ts.curveScale, toKeys.Length, ts.deployedScale);
                    }
                }
                cut.Add(ts);
            }
            return cut;
        }

        // The keys before the cut, then the cut itself.
        private static float[] CutKeysAt(float[] keys, float travel)
        {
            int kept = 1;
            while (kept < keys.Length && keys[kept] < travel - 1e-5f) kept++;
            var cut = new float[kept + 1];
            for (int k = 0; k < kept; k++) cut[k] = keys[k] / travel;
            cut[kept] = 1f;
            return cut;
        }

        private static T[] CutValuesAt<T>(T[] values, int count, T last)
        {
            var cut = new T[count];
            Array.Copy(values, cut, count - 1);
            cut[count - 1] = last;
            return cut;
        }

        private static List<DeployableColorState> CutColorsAt(List<DeployableColorState> built, float travel)
        {
            if (built == null) return null;
            var cut = new List<DeployableColorState>(built);
            for (int i = 0; i < cut.Count; i++)
            {
                DeployableColorState c = cut[i];
                c.deployed = LerpColor(c.stowed, c.clipEnd, travel);
                cut[i] = c;
            }
            return cut;
        }

        // The builder gives a clip lamps only when it runs to its end, so the built end is the clip's.
        private static List<DeployClipLamp> CutLampsAt(List<DeployClipLamp> built, float travel)
        {
            if (built == null) return null;
            var cut = new List<DeployClipLamp>(built);
            for (int i = 0; i < cut.Count; i++)
            {
                DeployClipLamp lamp = cut[i];
                lamp.deployedIntensity = DeployClipLampLevel(lamp.stowedIntensity, lamp.deployedIntensity, travel);
                lamp.deployedRange = DeployClipLampLevel(lamp.stowedRange, lamp.deployedRange, travel);
                cut[i] = lamp;
            }
            return cut;
        }

        private static Color LerpColor(Color a, Color b, float t)
            => new Color(a.r + (b.r - a.r) * t, a.g + (b.g - a.g) * t, a.b + (b.b - a.b) * t, a.a + (b.a - a.a) * t);
    }
}
