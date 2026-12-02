using System.Globalization;

namespace Parsek
{
    /// <summary>
    /// Which ghost effects the current warp rate lets through: the steady ones (engine flames
    /// and smoke, RCS jets, the reentry fire and glow, engine sound) at every rate the ghost is
    /// drawn at, the one-off ones (staging puffs, part explosions, launch dust, the splash) up to
    /// <see cref="WarpThresholds.FxSuppress"/> (owner ruling 2026-12-02). One line per change of
    /// rate, so a log shows what a ghost could draw at each rate the player used.
    /// </summary>
    internal partial class GhostPlaybackEngine
    {
        private float lastWarpFxPolicyRate = float.NaN;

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

        private void NoteWarpFxPolicy(float warpRate)
        {
            if (warpRate == lastWarpFxPolicyRate)
                return;
            lastWarpFxPolicyRate = warpRate;
            ParsekLog.Verbose("Engine", FormatWarpFxPolicy(warpRate));
        }
    }
}
