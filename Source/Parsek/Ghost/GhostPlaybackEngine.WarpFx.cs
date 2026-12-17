using System.Globalization;

namespace Parsek
{
    /// <summary>
    /// Which ghost effects the current warp rate lets through: the steady ones (engine flames
    /// and smoke, RCS jets, the reentry fire and glow, engine sound) at every rate the ghost is
    /// drawn at, the one-off ones (staging puffs, part explosions, launch dust, the splash) up to
    /// <see cref="WarpThresholds.FxSuppress"/> (owner ruling 2026-12-02). One line per rate the
    /// player stayed at and per change of what is drawn, so a log shows what a ghost could draw at
    /// each rate used; the steps of a warp ramp, a new rate every frame, print nothing.
    /// </summary>
    internal partial class GhostPlaybackEngine
    {
        // The rate of the last printed line, and the rate of the last frame.
        private float lastWarpFxPolicyRate = float.NaN;
        private float lastWarpFxSeenRate = float.NaN;

        /// <summary>The policy line for <paramref name="warpRate"/> (pure).</summary>
        internal static string FormatWarpFxPolicy(float warpRate)
        {
            bool steady = !GhostPlaybackLogic.ShouldSuppressSteadyFx(warpRate);
            bool oneOff = !GhostPlaybackLogic.ShouldSuppressVisualFx(warpRate);
            bool meshes = !GhostPlaybackLogic.ShouldSuppressGhosts(warpRate);
            return "Ghost FX warp policy: warp=" + warpRate.ToString("0.##", CultureInfo.InvariantCulture)
                + "x steadyFx=" + (steady ? "on" : "off")
                + " oneOffFx=" + (oneOff ? "on" : "off")
                + " meshes=" + (meshes ? "all" : "watched-or-parked");
        }

        internal void NoteWarpFxPolicy(float warpRate)
        {
            bool settled = warpRate == lastWarpFxSeenRate;
            lastWarpFxSeenRate = warpRate;
            if (warpRate == lastWarpFxPolicyRate)
                return;
            if (!settled && !WarpFxPolicyDiffers(warpRate, lastWarpFxPolicyRate))
                return;
            lastWarpFxPolicyRate = warpRate;
            ParsekLog.Verbose("Engine", FormatWarpFxPolicy(warpRate));
        }

        /// <summary>The two rates draw different things; a NaN rate (nothing printed yet) differs
        /// from every rate.</summary>
        internal static bool WarpFxPolicyDiffers(float a, float b)
        {
            return float.IsNaN(a) || float.IsNaN(b)
                || GhostPlaybackLogic.ShouldSuppressSteadyFx(a) != GhostPlaybackLogic.ShouldSuppressSteadyFx(b)
                || GhostPlaybackLogic.ShouldSuppressVisualFx(a) != GhostPlaybackLogic.ShouldSuppressVisualFx(b)
                || GhostPlaybackLogic.ShouldSuppressGhosts(a) != GhostPlaybackLogic.ShouldSuppressGhosts(b);
        }
    }
}
