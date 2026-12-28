using System;
using System.Collections.Generic;

namespace Parsek
{
    /// <summary>The clips of <c>KerbalEVA.Animations</c> a ghost kerbal plays, by the field that names them.</summary>
    internal enum KerbalClip
    {
        None = 0,
        idle, idle_a, idle_b, idle_c, idle_d, idle_f, idle_g, idle_i,
        suspendedIdle, walkFwd, walkBack, strafeLeft, strafeRight, turnLeft, turnRight, run, walkLowGee,
        JumpStillStart, JumpFwdStart, JumpStillEnd, JumpFwdEnd,
        standUpFaceUp, standUpFaceDown, swimUpFaceUp, swimUpFaceDown, swimIdle, swimFwd,
        ladderGrabGrounded, ladderGrabSuspended, ladderIdle, ladderClimb, ladderDescend,
        ladderLeanFwd, ladderLeanBack, ladderLeanLeft, ladderLeanRight, ladderPushOff,
        clamber, flagPlant, seatIdle, controlpanel_a, controlpanel_b, controlpanel_c, rockSample,
        weldGunDraw, weldGunPutAway, weldGunLift, weld, weldSuspended,
        playingGolf, smashBanana, spinWingnut,
        chuteIdle, chuteLeanForward, chuteLeanBackward, chuteLeanLeft, chuteLeanRight,
        packExtend, packStow,
        Count,
    }

    /// <summary>Where a clip goes in the ghost's animation: above the resting pose, over one part of the
    /// body, or added on top.</summary>
    internal enum KerbalClipLayer
    {
        Motion = 1,
        Overlay = 2,
        Lean = 3,
    }

    /// <summary>One clip of one frame's pose.</summary>
    internal struct KerbalClipSample
    {
        public KerbalClip clip;
        /// <summary>The variant with the arms on the jetpack's controls.</summary>
        public bool jetpack;
        public KerbalClipLayer layer;
        public float seconds;
        public float weight;
    }

    /// <summary>
    /// Which clips make up a kerbal's pose at a UT, how far into each and how strongly: pure, over his
    /// <see cref="KerbalMotionTimeline"/> and the clip lengths of his suit. Fades, starts and speeds are
    /// stock's (<c>KerbalEVA</c>'s OnEnter methods and the prefab's <c>KerbalAnimationState</c> values,
    /// KSP 1.12.5, decompiled).
    /// </summary>
    internal static class KerbalPoseResolver
    {
        /// <summary>Stock's <c>walkLowGee</c> speed while walking and running.</summary>
        private const float LowGeeWalkSpeed = 2.7f;
        /// <summary>Stock's <c>minWalkingGee</c>: the skip has fully replaced the walk.</summary>
        private const double MinWalkingGee = 0.17;
        private const float RunOnFadeSeconds = 0.2f;
        private const float OverlayFadeSeconds = 0.2f;
        private const float JetpackFadeSeconds = 0.3f;
        /// <summary>How far into a lean clip stock goes at full input (<c>KerbalAnimationState.end</c>).</summary>
        private const float LadderLeanEnd = 0.2f;
        private const float LadderPushOffEnd = 0.1f;
        private const float ChuteLeanEnd = 0.16f;
        /// <summary>How many motions one pose fades across; stock interrupts fades just as freely.</summary>
        private const int MaxFadeDepth = 4;

        /// <summary>The clip added over the motion's own for a lean, with how far into it full input goes.</summary>
        private static KerbalClip LeanOf(EvaMotion motion, out float end, out KerbalClipLayer layer)
        {
            end = LadderLeanEnd;
            layer = KerbalClipLayer.Lean;
            switch (motion)
            {
                case EvaMotion.LadderLeanUp: return KerbalClip.ladderLeanFwd;
                case EvaMotion.LadderLeanDown: return KerbalClip.ladderLeanBack;
                case EvaMotion.LadderLeanLeft: return KerbalClip.ladderLeanLeft;
                case EvaMotion.LadderLeanRight: return KerbalClip.ladderLeanRight;
                case EvaMotion.LadderPushOff: end = LadderPushOffEnd; return KerbalClip.ladderPushOff;
            }
            end = ChuteLeanEnd;
            layer = KerbalClipLayer.Overlay;
            switch (motion)
            {
                case EvaMotion.ChuteLeanForward: return KerbalClip.chuteLeanForward;
                case EvaMotion.ChuteLeanBack: return KerbalClip.chuteLeanBackward;
                case EvaMotion.ChuteLeanLeft: return KerbalClip.chuteLeanLeft;
                case EvaMotion.ChuteLeanRight: return KerbalClip.chuteLeanRight;
                default: return KerbalClip.None;
            }
        }

        /// <summary>
        /// Fills <paramref name="into"/> with the clips of the pose at <paramref name="ut"/>. A clip appears
        /// once per jetpack variant, however many fading motions share it, with its weights added up; the
        /// weights of the Motion layer sum to 1. <paramref name="lengths"/> holds each clip's length in
        /// seconds by <see cref="KerbalClip"/>, 0 for a clip the suit does not have.
        /// </summary>
        internal static void Resolve(
            KerbalMotionTimeline timeline, double ut, bool jetpackOutWithoutEdges, float[] lengths,
            List<KerbalClipSample> into)
        {
            into.Clear();
            int index = timeline != null ? timeline.IndexAt(ut) : -1;
            if (index < 0) return;

            bool jetpackOut = timeline.JetpackOutAt(ut, jetpackOutWithoutEdges, out double jetpackSince);
            float jetpackBlend = double.IsNaN(jetpackSince) ? 1f : Clamp01((ut - jetpackSince) / JetpackFadeSeconds);
            if (!jetpackOut) jetpackBlend = 1f - jetpackBlend;

            AddMotion(timeline, index, ut, 1f, jetpackBlend, lengths, into, 0);
            AddLeans(timeline, index, ut, lengths, into);
            AddWeldGun(timeline, index, ut, jetpackBlend, lengths, into);
            if (!double.IsNaN(jetpackSince))
                AddOverlay(jetpackOut ? KerbalClip.packExtend : KerbalClip.packStow, false,
                    ut - jetpackSince, 1f, lengths, into);
        }

        private static void AddMotion(
            KerbalMotionTimeline timeline, int index, double ut, float weight, float jetpackBlend,
            float[] lengths, List<KerbalClipSample> into, int depth)
        {
            KerbalMotionSpan span = timeline.Spans[index];
            KerbalMotionClips.Play play = PlayAt(timeline, index);
            double age = ut - span.startUT;
            float own = weight;
            if (index > 0 && depth < MaxFadeDepth)
            {
                KerbalMotionClips.Play before = PlayAt(timeline, index - 1);
                double leftAtStart = before.runsOn && !play.runsOn && !play.stopsAll
                    ? RunLeft(timeline.Spans[index - 1], before, span.startUT, lengths) : 0.0;
                float rest = leftAtStart > 0.0
                    // The jump or landing before it plays on to its end over this motion.
                    ? Clamp01((leftAtStart - age) / Math.Min(RunOnFadeSeconds, leftAtStart))
                    : play.fade > 0f ? 1f - Clamp01(age / play.fade) : 0f;
                own = weight * (1f - rest);
                if (rest > 0f)
                    AddMotion(timeline, index - 1, ut, weight * rest, jetpackBlend, lengths, into, depth + 1);
            }
            if (own <= 0f) return;

            double inMotion = Math.Max(0.0, ut - span.phaseUT);
            float skip = play.clip == KerbalClip.walkFwd || play.clip == KerbalClip.run
                ? Clamp01((1.0 - timeline.Gee) / (1.0 - MinWalkingGee)) : 0f;
            if (skip > 0f)
            {
                // Stock blends the low gravity step over the walk at this weight in the same layer,
                // where the weights are shared out by their sum.
                float share = skip / (1f + skip);
                AddClip(KerbalClip.walkLowGee, jetpackBlend, inMotion * LowGeeWalkSpeed, true, own * share, lengths, into);
                own *= 1f - share;
            }
            AddClip(play.clip, jetpackBlend, play.startSeconds + inMotion * play.speed, play.loops, own, lengths, into);
        }

        /// <summary>How a span plays; drawing the welding gun and putting it away keep the pose the kerbal
        /// was in, standing or floating.</summary>
        private static KerbalMotionClips.Play PlayAt(KerbalMotionTimeline timeline, int index)
        {
            EvaMotion motion = timeline.Spans[index].motion;
            if (motion != EvaMotion.WeldGunDraw && motion != EvaMotion.WeldGunPutAway) return KerbalMotionClips.Of(motion);
            for (int i = index - 1; i >= 0; i--)
            {
                motion = timeline.Spans[i].motion;
                if (motion == EvaMotion.WeldGunDraw || motion == EvaMotion.WeldGunPutAway) continue;
                return KerbalMotionClips.Of(motion == EvaMotion.Float || motion == EvaMotion.WeldSuspended
                    ? EvaMotion.Float : EvaMotion.Idle);
            }
            return KerbalMotionClips.Of(EvaMotion.Idle);
        }

        private static double RunLeft(KerbalMotionSpan span, KerbalMotionClips.Play play, double ut, float[] lengths)
        {
            float length = lengths[(int)play.clip];
            if (length <= 0f || play.speed <= 0f) return 0.0;
            return (length - play.startSeconds) / play.speed - (ut - span.phaseUT);
        }

        private static void AddLeans(
            KerbalMotionTimeline timeline, int index, double ut, float[] lengths, List<KerbalClipSample> into)
        {
            const float fade = 0.3f;
            KerbalMotionSpan span = timeline.Spans[index];
            float now = Clamp01((ut - span.startUT) / fade);
            AddLean(span.motion, now, lengths, into);
            if (index > 0 && now < 1f)
                AddLean(timeline.Spans[index - 1].motion, 1f - now, lengths, into);
        }

        private static void AddLean(EvaMotion motion, float weight, float[] lengths, List<KerbalClipSample> into)
        {
            KerbalClip clip = LeanOf(motion, out float end, out KerbalClipLayer layer);
            if (clip == KerbalClip.None || weight <= 0f || lengths[(int)clip] <= 0f) return;
            into.Add(new KerbalClipSample
            {
                clip = clip,
                layer = layer,
                seconds = lengths[(int)clip] * end * weight,
                weight = weight,
            });
        }

        // Stock draws the gun over the upper body, then holds the arm lifted while the kerbal stands
        // without his jetpack, until he puts the gun away. A weld is a clip of the whole body.
        private static void AddWeldGun(
            KerbalMotionTimeline timeline, int index, double ut, float jetpackBlend, float[] lengths,
            List<KerbalClipSample> into)
        {
            bool gunOut = timeline.WeldGunOutAt(index, out int at);
            if (at >= 0)
                AddOverlay(gunOut ? KerbalClip.weldGunDraw : KerbalClip.weldGunPutAway, jetpackBlend > 0.5f,
                    ut - timeline.Spans[at].phaseUT, 1f, lengths, into);
            EvaMotion motion = timeline.Spans[index].motion;
            if (!gunOut || motion == EvaMotion.Weld || motion == EvaMotion.WeldSuspended
                || PlayAt(timeline, index).clip == KerbalClip.suspendedIdle) return;
            float length = lengths[(int)KerbalClip.weldGunLift];
            float weight = (1f - jetpackBlend) * (at >= 0 ? Clamp01((ut - timeline.Spans[at].startUT) / 0.1) : 1f);
            if (length > 0f && weight > 0f)
                into.Add(new KerbalClipSample
                {
                    clip = KerbalClip.weldGunLift,
                    layer = KerbalClipLayer.Overlay,
                    seconds = at >= 0 ? (float)Math.Min(length, ut - timeline.Spans[at].phaseUT) : length,
                    weight = weight,
                });
        }

        /// <summary>A clip that plays once over part of the body and fades out at its end.</summary>
        private static void AddOverlay(
            KerbalClip clip, bool jetpack, double seconds, float weight, float[] lengths, List<KerbalClipSample> into)
        {
            float length = lengths[(int)clip];
            if (seconds < 0.0 || seconds >= length) return;
            weight *= Math.Min(Clamp01(seconds / 0.1), Clamp01((length - seconds) / OverlayFadeSeconds));
            if (weight <= 0f) return;
            into.Add(new KerbalClipSample
            {
                clip = clip,
                jetpack = jetpack,
                layer = KerbalClipLayer.Overlay,
                seconds = (float)seconds,
                weight = weight,
            });
        }

        private static void AddClip(
            KerbalClip clip, float jetpackBlend, double seconds, bool loops, float weight,
            float[] lengths, List<KerbalClipSample> into)
        {
            // A suit without the clip stands still in the resting pose.
            if (lengths[(int)clip] <= 0f) { clip = KerbalClip.idle; loops = true; }
            float length = lengths[(int)clip];
            if (length <= 0f) return;
            float at = (float)(loops ? seconds - Math.Floor(seconds / length) * length : Math.Max(0.0, Math.Min(seconds, length)));
            Merge(clip, false, at, weight * (1f - jetpackBlend), into);
            Merge(clip, true, at, weight * jetpackBlend, into);
        }

        // The pose is filled from the oldest motion to the newest, so the newest one's time wins.
        private static void Merge(KerbalClip clip, bool jetpack, float seconds, float weight, List<KerbalClipSample> into)
        {
            if (weight <= 0f) return;
            for (int i = 0; i < into.Count; i++)
            {
                KerbalClipSample have = into[i];
                if (have.clip != clip || have.jetpack != jetpack || have.layer != KerbalClipLayer.Motion) continue;
                have.seconds = seconds;
                have.weight += weight;
                into[i] = have;
                return;
            }
            into.Add(new KerbalClipSample
            {
                clip = clip,
                jetpack = jetpack,
                layer = KerbalClipLayer.Motion,
                seconds = seconds,
                weight = weight,
            });
        }

        private static float Clamp01(double x) => x <= 0.0 ? 0f : x >= 1.0 ? 1f : (float)x;
    }
}
