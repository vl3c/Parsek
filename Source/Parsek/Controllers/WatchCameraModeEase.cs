using System;
using System.Globalization;
using System.Runtime.CompilerServices;

namespace Parsek
{
    /// <summary>
    /// One eased watch camera mode change (design-far-watch.md 7.7, owner 2026-12-14 21:24Z: "a
    /// smooth camera transition when going from one mode (horizon) to another (free) and vice
    /// versa ... like stock does"). The new mode's frame is applied at once and the camera's
    /// angles in it run from the view on screen at the change to the view the mode keeps, eased
    /// in and out over stock's frame blend time.
    /// </summary>
    internal struct WatchCameraEaseState
    {
        public bool Active;
        public float StartReal;
        public float Seconds;
        public float FromPitch, FromHdg, ToPitch, ToHdg;   // radians, in the new mode's frame
        public float LastPitch, LastHdg;                   // what the ease wrote last
        public WatchCameraMode FromMode, ToMode;
        public string Context;
        public bool PitchRangeWidened;                     // FlightCamera.minPitch is lowered for this ease
        public float StockMinPitch;
    }

    /// <summary>
    /// Pure helpers of the eased mode change. Stock eases a change of its AUTO mode with
    /// <c>FoRlerp += unscaledDeltaTime * orientationSharpness</c> and
    /// <c>frameOfReference = Lerp(lastFoR, tgtFoR, Hermite(0, 1, FoRlerp))</c>, angles untouched.
    /// The watch camera writes the new mode's angles in the new frame at the change (a remembered
    /// view, a default elevation), so a frame blend alone would jump first; the ease moves the
    /// angles instead, with stock's Hermite over stock's time.
    /// </summary>
    internal static class WatchCameraModeEase
    {
        /// <summary>The ease context of a V press.</summary>
        internal const string ToggleContext = "toggle";

        /// <summary>Seconds when stock's orientation sharpness is unreadable.</summary>
        internal const float DefaultSeconds = 1f;

        /// <summary>Bounds on the ease's time, whatever stock's sharpness reads.</summary>
        internal const float MinSeconds = 0.25f;
        internal const float MaxSeconds = 2f;

        /// <summary>
        /// While an automatic change's ease (<see cref="ToggleContext"/> is V's) is under stock's
        /// lowest pitch, the lowest pitch follows it: stock's
        /// UpdateCameraTransform shows no view under <c>FlightCamera.minPitch</c>, so the camera
        /// would jump to the limit at once. <see cref="ReleasePitchRange"/> puts stock's value back.
        /// </summary>
        [MethodImpl(MethodImplOptions.NoInlining)]
        internal static void HoldPitchRange(ref WatchCameraEaseState ease, FlightCamera cam)
        {
            if (!ease.PitchRangeWidened)
            {
                if (!(ease.LastPitch < cam.minPitch) || ease.Context == ToggleContext)
                    return;
                ease.PitchRangeWidened = true;
                ease.StockMinPitch = cam.minPitch;
            }
            cam.minPitch = Math.Min(ease.StockMinPitch, ease.LastPitch);
        }

        [MethodImpl(MethodImplOptions.NoInlining)]
        internal static void ReleasePitchRange(ref WatchCameraEaseState ease)
        {
            if (!ease.PitchRangeWidened)
                return;
            ease.PitchRangeWidened = false;
            FlightCamera cam = FlightCamera.fetch;
            if (cam != null)
                cam.minPitch = ease.StockMinPitch;
        }

        /// <summary>Under this many degrees in both angles there is nothing to ease.</summary>
        internal const float NegligibleDeg = 0.2f;

        /// <summary>
        /// The ease's time: stock's frame blend takes <c>1 / orientationSharpness</c> real seconds,
        /// held to [<see cref="MinSeconds"/>, <see cref="MaxSeconds"/>] so a modded or odd value
        /// neither snaps nor drags.
        /// </summary>
        internal static float EaseSeconds(float orientationSharpness)
        {
            if (float.IsNaN(orientationSharpness) || float.IsInfinity(orientationSharpness) || !(orientationSharpness > 0f))
                return DefaultSeconds;
            float s = 1f / orientationSharpness;
            if (s < MinSeconds) return MinSeconds;
            if (s > MaxSeconds) return MaxSeconds;
            return s;
        }

        /// <summary>Stock's <c>Mathfx.Hermite(0, 1, t)</c> at <c>t = elapsed / seconds</c>, clamped to [0, 1].</summary>
        internal static float Weight(float elapsed, float seconds)
        {
            if (!(seconds > 0f) || float.IsNaN(elapsed))
                return 1f;
            float t = elapsed / seconds;
            if (t < 0f) t = 0f;
            if (t > 1f) t = 1f;
            return t * t * (3f - 2f * t);
        }

        /// <summary>The signed shortest turn from <paramref name="from"/> to <paramref name="to"/>, radians in (-pi, pi].</summary>
        internal static float ShortestTurnRad(float from, float to)
        {
            double d = (to - from) % (2.0 * Math.PI);
            if (d > Math.PI) d -= 2.0 * Math.PI;
            if (d <= -Math.PI) d += 2.0 * Math.PI;
            return (float)d;
        }

        /// <summary>The angle a weight <paramref name="w"/> of the way from one to the other, the short way round.</summary>
        internal static float LerpAngleRad(float from, float to, float w)
        {
            return from + ShortestTurnRad(from, to) * w;
        }

        /// <summary>True when the two views differ by less than <see cref="NegligibleDeg"/> in pitch and heading.</summary>
        internal static bool IsNegligible(float fromPitch, float fromHdg, float toPitch, float toHdg)
        {
            double dp = Math.Abs(toPitch - fromPitch) * 180.0 / Math.PI;
            double dh = Math.Abs(ShortestTurnRad(fromHdg, toHdg)) * 180.0 / Math.PI;
            return !(dp >= NegligibleDeg) && !(dh >= NegligibleDeg);
        }

        internal static WatchCameraEaseState Start(float nowReal, float seconds, WatchCameraMode fromMode,
            WatchCameraMode toMode, float fromPitch, float fromHdg, float toPitch, float toHdg, string context)
        {
            return new WatchCameraEaseState
            {
                Active = true,
                StartReal = nowReal,
                Seconds = seconds,
                FromPitch = fromPitch,
                FromHdg = fromHdg,
                ToPitch = toPitch,
                ToHdg = toHdg,
                LastPitch = fromPitch,
                LastHdg = fromHdg,
                FromMode = fromMode,
                ToMode = toMode,
                Context = context,
            };
        }

        /// <summary>
        /// The angles at <paramref name="nowReal"/>; true when the ease is done (it ends exactly
        /// on the target angles and turns itself off).
        /// </summary>
        internal static bool Tick(ref WatchCameraEaseState ease, float nowReal, out float pitch, out float hdg)
        {
            float w = Weight(nowReal - ease.StartReal, ease.Seconds);
            bool done = w >= 1f;
            if (done)
            {
                pitch = ease.ToPitch;
                hdg = ease.ToHdg;
                ease.Active = false;
            }
            else
            {
                pitch = ease.FromPitch + (ease.ToPitch - ease.FromPitch) * w;
                hdg = LerpAngleRad(ease.FromHdg, ease.ToHdg, w);
            }
            ease.LastPitch = pitch;
            ease.LastHdg = hdg;
            return done;
        }

        /// <summary>
        /// True when something else (the player, a retarget) turned the camera since the ease's
        /// last write: the still check's own drift test on the change. A raised pitch alone is
        /// stock's terrain lift and does not stop the ease.
        /// </summary>
        internal static bool MovedByOther(WatchCameraEaseState ease, float camPitch, float camHdg)
        {
            float dPitchDeg = (camPitch - ease.LastPitch) * (float)(180.0 / Math.PI);
            float dHdgDeg = ShortestTurnRad(ease.LastHdg, camHdg) * (float)(180.0 / Math.PI);
            return FarWatchCameraCarry.IsStillDrift(dPitchDeg, dHdgDeg);
        }

        /// <summary>The one line of an ease that goes on over a new camera target (the next segment).</summary>
        internal static string FormatContinuedLine(WatchCameraEaseState ease, float nowReal, bool farWatch)
        {
            return string.Format(CultureInfo.InvariantCulture,
                "Watch camera mode ease continued on the next segment: from={0} to={1} elapsed={2:F2} context={3} farWatch={4}",
                ease.FromMode, ease.ToMode, nowReal - ease.StartReal, ease.Context ?? "?", farWatch);
        }

        internal static string FormatStartLine(WatchCameraEaseState ease, float stockSharpness, bool farWatch)
        {
            return string.Format(CultureInfo.InvariantCulture,
                "Watch camera mode ease started: from={0} to={1} seconds={2:F2} stockSharpness={3} context={4} farWatch={5} fromPitch={6:F1} fromHdg={7:F1} toPitch={8:F1} toHdg={9:F1}",
                ease.FromMode, ease.ToMode, ease.Seconds,
                float.IsNaN(stockSharpness) ? "n/a" : stockSharpness.ToString("F3", CultureInfo.InvariantCulture),
                ease.Context ?? "?", farWatch,
                ease.FromPitch * (180.0 / Math.PI), ease.FromHdg * (180.0 / Math.PI),
                ease.ToPitch * (180.0 / Math.PI), ease.ToHdg * (180.0 / Math.PI));
        }

        internal static string FormatDoneLine(WatchCameraEaseState ease, float nowReal, bool farWatch)
        {
            return string.Format(CultureInfo.InvariantCulture,
                "Watch camera mode ease done: from={0} to={1} seconds={2:F2} elapsed={3:F2} context={4} farWatch={5}",
                ease.FromMode, ease.ToMode, ease.Seconds, nowReal - ease.StartReal, ease.Context ?? "?", farWatch);
        }

        internal static string FormatStoppedLine(WatchCameraEaseState ease, float nowReal, string reason, bool farWatch)
        {
            return string.Format(CultureInfo.InvariantCulture,
                "Watch camera mode ease stopped: reason={0} from={1} to={2} elapsed={3:F2} context={4} farWatch={5}",
                reason ?? "?", ease.FromMode, ease.ToMode, nowReal - ease.StartReal, ease.Context ?? "?", farWatch);
        }
    }
}
