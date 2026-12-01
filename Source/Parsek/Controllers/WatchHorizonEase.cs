using System;
using System.Globalization;
using UnityEngine;

namespace Parsek
{
    /// <summary>What one <see cref="WatchHorizonEase.Step"/> did.</summary>
    internal enum WatchHorizonEaseEvent
    {
        /// <summary>The shown forward follows the target (no ease running, small change).</summary>
        None,
        /// <summary>The shown forward was set to the target at once (a new ghost, a mode change, the first frame).</summary>
        Snapped,
        /// <summary>The target turned past the threshold: an ease started from the shown forward.</summary>
        Started,
        /// <summary>An ease is running.</summary>
        Easing,
        /// <summary>The running ease reached its target this step.</summary>
        Finished,
    }

    /// <summary>The horizon proxy's shown forward and its running ease, one per watch.</summary>
    internal struct WatchHorizonEaseState
    {
        internal bool HasShown;
        internal Vector3 Shown;
        internal bool Easing;
        internal Vector3 From;
        internal Vector3 To;
        internal float ElapsedSeconds;
        internal float AngleDeg;
        // Real seconds left during which a large turn snaps instead of easing: set when turns
        // arrive faster than an ease can make progress (a ghost at high warp).
        internal float SnapCooldownSeconds;
    }

    /// <summary>
    /// Eased horizon basis turns (owner approval 2026-12-01 17:14Z, design-far-watch.md 7.7):
    /// when the watch's horizon forward turns by more than <see cref="MinAngleDeg"/> in one step (a
    /// basis source switch, liftoff taking the first usable velocity), the horizon proxy turns
    /// to it over <see cref="DurationSeconds"/> of real time instead of snapping. A re-target to
    /// another ghost, a camera mode change, a loop restart or a time jump back, and any turn
    /// under time warp stay immediate (<see cref="ShouldSnap"/>; the caller passes
    /// <c>immediate</c>). A large turn that arrives before the running ease made
    /// <see cref="MeaningfulProgress"/> snaps and starts a cooldown of
    /// <see cref="DurationSeconds"/> during which large turns keep snapping, so a target that
    /// turns every frame is followed (as before the ease) and never frozen. The shown forward
    /// is always re-projected onto the current horizon. Pure Unity-struct math, no engine calls.
    /// </summary>
    internal static class WatchHorizonEase
    {
        /// <summary>A turn of the target forward larger than this, in one step, is eased.</summary>
        internal const float MinAngleDeg = 10f;

        /// <summary>The real-time length of one ease.</summary>
        internal const float DurationSeconds = 1f;

        /// <summary>The progress a running ease must have made before a new large turn may restart it.</summary>
        internal const float MeaningfulProgress = 0.25f;

        /// <summary>
        /// Whether this step's basis turn is shown at once: another ghost state
        /// (<paramref name="ownerChanged"/>), a camera mode change, any time warp above 1x (at
        /// 10000x a low orbit turns the heading tens of degrees per frame), or a loop restart /
        /// time jump back on the same ghost state (its loop cycle changed, or its playback index
        /// went back).
        /// </summary>
        internal static bool ShouldSnap(bool ownerChanged, bool modeChanged, float warpRate,
            bool loopCycleChanged, bool playbackIndexWentBack)
        {
            return ownerChanged || modeChanged || warpRate > 1.0001f || float.IsNaN(warpRate)
                || loopCycleChanged || playbackIndexWentBack;
        }

        /// <summary>
        /// Advances the shown forward by <paramref name="realDeltaSeconds"/> toward
        /// <paramref name="target"/> (a unit vector on the horizon of <paramref name="up"/>).
        /// </summary>
        internal static Vector3 Step(ref WatchHorizonEaseState s, Vector3 target, Vector3 up,
            float realDeltaSeconds, bool immediate, out WatchHorizonEaseEvent ev)
        {
            float dt = realDeltaSeconds > 0f && !float.IsInfinity(realDeltaSeconds) ? realDeltaSeconds : 0f;
            if (s.SnapCooldownSeconds > 0f)
                s.SnapCooldownSeconds = Math.Max(0f, s.SnapCooldownSeconds - dt);

            if (immediate || !s.HasShown || !IsUsable(s.Shown, up))
                return Snap(ref s, target, out ev);

            Vector3 reference = s.Easing ? s.To : s.Shown;
            float turn = HorizonAngleDeg(reference, target, up);
            if (turn > MinAngleDeg)
            {
                bool rapid = s.SnapCooldownSeconds > 0f
                    || (s.Easing && Progress(s.ElapsedSeconds, DurationSeconds) < MeaningfulProgress);
                if (rapid)
                {
                    // Turns faster than an ease can follow: show them as they come, as before.
                    s.SnapCooldownSeconds = DurationSeconds;
                    return Snap(ref s, target, out ev);
                }
                Vector3 shownNow = Reproject(s.Shown, up, target);
                s.From = shownNow;
                s.To = target;
                s.ElapsedSeconds = 0f;
                s.Easing = true;
                s.AngleDeg = HorizonAngleDeg(shownNow, target, up);
                s.Shown = shownNow;
                ev = WatchHorizonEaseEvent.Started;
                return shownNow;
            }

            if (!s.Easing)
            {
                s.Shown = target;
                ev = WatchHorizonEaseEvent.None;
                return target;
            }

            // Small drift of the target during an ease is followed by the ease's end point.
            s.To = target;
            s.ElapsedSeconds += dt;
            float t = Progress(s.ElapsedSeconds, DurationSeconds);
            if (t >= 1f)
            {
                s.Easing = false;
                s.Shown = target;
                ev = WatchHorizonEaseEvent.Finished;
                return target;
            }
            s.Shown = Reproject(RotateOnHorizon(s.From, s.To, up, SmoothStep(t)), up, target);
            ev = WatchHorizonEaseEvent.Easing;
            return s.Shown;
        }

        private static Vector3 Snap(ref WatchHorizonEaseState s, Vector3 target, out WatchHorizonEaseEvent ev)
        {
            s.HasShown = true;
            s.Shown = target;
            s.Easing = false;
            s.ElapsedSeconds = 0f;
            ev = WatchHorizonEaseEvent.Snapped;
            return target;
        }

        /// <summary><paramref name="v"/> on the horizon of <paramref name="up"/>, normalized; <paramref name="fallback"/> when it has none.</summary>
        internal static Vector3 Reproject(Vector3 v, Vector3 up, Vector3 fallback)
        {
            Vector3 n = up.sqrMagnitude > 1e-12f ? up.normalized : Vector3.up;
            Vector3 p = Vector3.ProjectOnPlane(v, n);
            if (p.sqrMagnitude < 1e-8f)
                return fallback;
            p.Normalize();
            return p;
        }

        /// <summary>Elapsed over duration, clamped to [0, 1]; a non-positive duration is done at once.</summary>
        internal static float Progress(float elapsedSeconds, float durationSeconds)
        {
            if (!(durationSeconds > 0f))
                return 1f;
            float t = elapsedSeconds / durationSeconds;
            if (float.IsNaN(t) || t < 0f)
                return 0f;
            return t > 1f ? 1f : t;
        }

        /// <summary>Hermite smoothstep: zero slope at both ends, so the turn starts and stops gently.</summary>
        internal static float SmoothStep(float t)
        {
            if (t <= 0f) return 0f;
            if (t >= 1f) return 1f;
            return t * t * (3f - 2f * t);
        }

        /// <summary>The unsigned angle in degrees between two directions on the horizon of <paramref name="up"/>.</summary>
        internal static float HorizonAngleDeg(Vector3 a, Vector3 b, Vector3 up)
        {
            Vector3 pa = Vector3.ProjectOnPlane(a, up);
            Vector3 pb = Vector3.ProjectOnPlane(b, up);
            if (pa.sqrMagnitude < 1e-8f || pb.sqrMagnitude < 1e-8f)
                return 0f;
            pa.Normalize();
            pb.Normalize();
            double c = Math.Max(-1.0, Math.Min(1.0, Vector3.Dot(pa, pb)));
            return (float)(Math.Acos(c) * 180.0 / Math.PI);
        }

        /// <summary>
        /// <paramref name="from"/> turned about <paramref name="up"/> by the fraction
        /// <paramref name="fraction"/> of its signed horizon angle to <paramref name="to"/>.
        /// </summary>
        internal static Vector3 RotateOnHorizon(Vector3 from, Vector3 to, Vector3 up, float fraction)
        {
            Vector3 n = up.sqrMagnitude > 1e-12f ? up.normalized : Vector3.up;
            Vector3 f = Vector3.ProjectOnPlane(from, n);
            Vector3 g = Vector3.ProjectOnPlane(to, n);
            if (f.sqrMagnitude < 1e-8f || g.sqrMagnitude < 1e-8f)
                return to;
            f.Normalize();
            g.Normalize();
            double angle = Math.Atan2(Vector3.Dot(Vector3.Cross(f, g), n), Vector3.Dot(f, g));
            double phi = angle * fraction;
            Vector3 side = Vector3.Cross(n, f);
            Vector3 r = f * (float)Math.Cos(phi) + side * (float)Math.Sin(phi);
            r.Normalize();
            return r;
        }

        private static bool IsUsable(Vector3 v, Vector3 up)
        {
            return Vector3.ProjectOnPlane(v, up).sqrMagnitude > 1e-8f;
        }

        /// <summary>
        /// The one Info line per ease: <c>Watch horizon ease: rec=#N id=... from=&lt;src&gt;
        /// to=&lt;src&gt; angleDeg=&lt;a&gt; durationS=&lt;d&gt; viewHdgDeg=&lt;h&gt;</c>, the view heading
        /// being the camera's measured heading relative to the ghost's north (or <c>?</c>).
        /// </summary>
        internal static string FormatStartLine(int recIndex, string recId, string fromSource, string toSource,
            float angleDeg, string viewHdg)
        {
            CultureInfo ic = CultureInfo.InvariantCulture;
            return string.Format(ic,
                "Watch horizon ease: rec=#{0} id={1} from={2} to={3} angleDeg={4} durationS={5} viewHdgDeg={6}",
                recIndex.ToString(ic), recId ?? "null", fromSource ?? "?", toSource ?? "?",
                angleDeg.ToString("F1", ic), DurationSeconds.ToString("F1", ic), viewHdg ?? "?");
        }

        /// <summary>
        /// The ease's end line: <c>Watch horizon ease done: rec=#N id=... elapsedS=&lt;s&gt;
        /// viewHdgDeg=&lt;h&gt;</c>, the camera's measured heading again, so the two lines show
        /// whether the view itself turned with the basis.
        /// </summary>
        internal static string FormatEndLine(int recIndex, string recId, float elapsedSeconds, string viewHdg)
        {
            CultureInfo ic = CultureInfo.InvariantCulture;
            return string.Format(ic, "Watch horizon ease done: rec=#{0} id={1} elapsedS={2} viewHdgDeg={3}",
                recIndex.ToString(ic), recId ?? "null", elapsedSeconds.ToString("F2", ic), viewHdg ?? "?");
        }
    }
}
