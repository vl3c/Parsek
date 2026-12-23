using System.Globalization;
using System.Runtime.CompilerServices;

namespace Parsek
{
    /// <summary>
    /// The player's map zoom when Parsek itself moves the map focus (todo WATCH-MAP-ZOOMS-OUT-AT-SOI).
    /// Stock <c>PlanetariumCamera.SetTarget(MapObject)</c> (decompiled 1.12.5) raises the camera
    /// distance to half the target vessel's semi-major axis. Stock itself calls it only when the
    /// player picks a focus or switches vessels, never at a sphere of influence change, but a watch
    /// calls it at every hand-over from one recording's map vessel to the next: a ship that leaves
    /// for the Sun pushed the camera out to half a solar orbit. A focus move the player did not ask
    /// for goes through here and leaves the distance alone.
    /// </summary>
    internal static class MapCameraZoom
    {
        internal const string Tag = "GhostMap";

        /// <summary>
        /// Whether the distance the camera had is written back after a focus move. Never onto a
        /// body: stock's floor there (twice the radius) keeps the camera out of the planet.
        /// </summary>
        internal static bool ShouldPutBack(
            bool mapOpen, bool targetIsBody, float distanceBefore, float distanceAfter)
        {
            return mapOpen
                && !targetIsBody
                && !float.IsNaN(distanceBefore)
                && !float.IsInfinity(distanceBefore)
                && distanceBefore > 0f
                && distanceBefore != distanceAfter;
        }

        /// <summary>Moves the map focus and keeps the zoom.</summary>
        [MethodImpl(MethodImplOptions.NoInlining)]
        internal static void SetTargetKeepingZoom(PlanetariumCamera camera, MapObject target, string reason)
        {
            float before = camera.Distance;
            camera.SetTarget(target);
            PutBack(camera, before, reason);
        }

        /// <summary>The map camera's distance now, or NaN with no map camera (<see cref="PutBack(float,string)"/> then does nothing).</summary>
        [MethodImpl(MethodImplOptions.NoInlining)]
        internal static float ReadDistance()
        {
            PlanetariumCamera camera = PlanetariumCamera.fetch;
            return camera != null ? camera.Distance : float.NaN;
        }

        /// <summary>Writes a distance read before a stock focus move (a vessel switch) back.</summary>
        [MethodImpl(MethodImplOptions.NoInlining)]
        internal static void PutBack(float before, string reason)
        {
            PlanetariumCamera camera = PlanetariumCamera.fetch;
            if (camera != null)
                PutBack(camera, before, reason);
        }

        [MethodImpl(MethodImplOptions.NoInlining)]
        private static void PutBack(PlanetariumCamera camera, float before, string reason)
        {
            float after = camera.Distance;
            MapObject target = camera.target;
            // MapIsEnabled is also true in the Tracking Station (MapView.ConstantMode).
            if (!ShouldPutBack(MapView.MapIsEnabled, target != null && target.celestialBody != null, before, after))
                return;
            camera.SetDistance(before);
            ParsekLog.Info(Tag, FormatKeptLine(before, after, camera.Distance, reason));
        }

        internal static string FormatKeptLine(float before, float stock, float now, string reason)
        {
            return string.Format(CultureInfo.InvariantCulture,
                "Map zoom kept: distance={0:F1} (the focus move had set {1:F1}, was {2:F1}) reason={3}",
                now, stock, before, reason ?? "(none)");
        }
    }
}
