using System;
using System.Collections.Generic;
using UnityEngine;

namespace Parsek
{
    // The rules of a ghost's trail; its nozzles come from GhostVisualBuilder.AddContrailNozzles.
    internal sealed partial class GhostContrails
    {
        /// <summary>The most replays with a trail growing behind them: the watched one, then the nearest.</summary>
        internal const int MaxShips = 4;

        /// <summary>The most nozzles over all of them; the first ship always keeps all of its own.</summary>
        internal const int MaxNozzles = 4;

        /// <summary>The most points in full-length trails over those nozzles. The mod rebuilds every point
        /// in every frame, about 2 ms for 1000 of them.</summary>
        internal const float MaxPoints = 2000f;

        /// <summary>A playback clock that moved this much more or less than the game's (s) made a cut.</summary>
        internal const double PlaybackSlackSeconds = 0.5;

        /// <summary>Faster than any jet flies (m/s): a ghost that covered more was put somewhere else.</summary>
        internal const double MaxSpeed = 5000.0;

        private const double PlaceSlackMeters = 50.0;

        /// <summary>
        /// Pure: whether the game's clock only ran since the last step. A time jump moves it by more
        /// than the warp rate gives in one frame, and stands for a new place of everything.
        /// </summary>
        internal static bool IsSteadyLiveStep(double liveStep, float warpRate, float frameSeconds)
            => liveStep > 0.0 && liveStep <= 1.0 + 2.0 * Math.Max(1f, warpRate) * Math.Max(0.1f, frameSeconds);

        /// <summary>
        /// Pure: whether a ghost flew on since the last step, so the mod may join the two places with a
        /// line. <paramref name="liveStep"/> is NaN after a step that was not steady.
        /// </summary>
        internal static bool FlewOn(double liveStep, double playbackStep, double movedMeters)
            => Math.Abs(playbackStep - liveStep) <= PlaybackSlackSeconds
                && movedMeters <= PlaceSlackMeters + MaxSpeed * liveStep;

        /// <summary>Pure: the mod's own rule for how thick a trail is at a height
        /// (<c>ModuleContrail.Update</c>, <c>ContrailManager.Smooth</c>); 0 outside the band.</summary>
        internal static float Strength(ContrailSettings s, float altitude)
            => Smooth(s.minAltitude - s.fadeBand, s.minAltitude, altitude)
                * (1f - Smooth(s.maxAltitude, s.maxAltitude + s.fadeBand, altitude));

        private static float Smooth(float a, float b, float x)
        {
            // A band without a soft edge: the mod's own division gives NaN exactly on it.
            if (!(b > a)) return x > a ? 1f : 0f;
            x = Math.Max(0f, Math.Min(1f, (x - a) / (b - a)));
            return x * x * (3f - 2f * x);
        }

        /// <summary>
        /// Pure: how many nozzles may leave a trail. The mod's look and settings say how many points a
        /// full-length trail has: four fit in the look "arcade" (50 s), one in "realistic" (120 s).
        /// </summary>
        internal static int PlacesFor(ContrailSettings s)
        {
            float points = s.lifetime / s.emitInterval;
            // No interval at all, or no number: the most the mod could ask for.
            if (!(points >= 0f)) return 1;
            return (int)Math.Max(1f, Math.Min(MaxNozzles, MaxPoints / points));
        }

        /// <summary>Pure: the place in the queue. The watched ship first, then the nearest, and one that
        /// has a trail keeps its place against one at about the same distance.</summary>
        internal static float RankOf(bool watched, float cameraDistance, bool hasTrail)
            => watched ? float.MinValue : GhostAeroFx.FullFireRankDistance(cameraDistance, hasTrail);

        /// <summary>
        /// Pure: the mod's test for an engine that burns air (<c>ModuleContrail.AirBreathing</c>): an
        /// intake-air propellant, or an Advanced Jet Engine module that uses oxygen, since that mod
        /// takes the intake air out of the engines it reworks.
        /// </summary>
        internal static bool BurnsAir(IEnumerable<string> propellants, string moduleTypeName, bool? useOxygen)
        {
            if (propellants != null)
                foreach (string name in propellants)
                    if (name == "IntakeAir" || name == "IntakeAtm") return true;
            return moduleTypeName != null && moduleTypeName.StartsWith("ModuleEnginesAJE", StringComparison.Ordinal)
                && (useOxygen ?? true);
        }

        /// <summary>
        /// Pure: the mod's width of a trail at its nozzle (<c>ModuleContrail.OnStart</c>,
        /// <c>AutoDiameter</c>), from the model's size across the thrust axis (NaN for a part without a
        /// mesh), a part cfg's own <c>diameter</c>, the number of nozzles, and whether it is a propeller,
        /// whose blades are part of the model.
        /// </summary>
        internal static float WidthOf(float cfgDiameter, float across, int nozzles, bool propeller)
        {
            if (cfgDiameter > 0f) return cfgDiameter;
            float width = 1.25f;
            if (!float.IsNaN(across))
                width = Math.Max(0.3f, Math.Min(6f, nozzles >= 4 ? across * 0.5f : across));
            return propeller ? Math.Min(width, 1.2f) : width;
        }
    }
}
