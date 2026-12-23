using System;
using System.Runtime.CompilerServices;

namespace Parsek
{
    /// <summary>This file: what Kerbin is like, for <see cref="KerbinFingerprint"/>.</summary>
    internal sealed partial class RaceSitesWorld
    {
        [MethodImpl(MethodImplOptions.NoInlining)]
        public KerbinReading ReadKerbin()
        {
            CelestialBody world = FlightGlobals.GetHomeBody();
            PQS sphere = world != null ? world.pqsController : null;
            var reading = new KerbinReading { PlanetMod = FindPlanetMod(), HasTerrain = sphere != null };
            if (sphere == null)
                return reading;

            reading.RadiusMeters = world.Radius;
            reading.RotationSeconds = world.rotationPeriod;
            // As stock makes gravParameter of them in CBUpdate (decompiled KSP 1.12.5). Its own value is still
            // the one of a Hack Gravity just put back, until the planets move on.
            reading.GravParameter = world.Radius * world.Radius * (world.GeeASL * PhysicsGlobals.GravitationalAcceleration);
            PQSCity center = FindCity(sphere);
            if (center != null)
            {
                reading.HasSpaceCenter = true;
                reading.SpaceCenterX = center.repositionRadial.x;
                reading.SpaceCenterY = center.repositionRadial.y;
                reading.SpaceCenterZ = center.repositionRadial.z;
                reading.SpaceCenterRise = center.repositionRadiusOffset;
                reading.SpaceCenterAngle = center.reorientFinalAngle;
            }

            PrepareHeightQueries(sphere);
            reading.Heights = Array.ConvertAll(KerbinFingerprint.Points,
                p => sphere.GetSurfaceHeight(world.GetRelSurfaceNVector(p.Latitude, p.Longitude)) - sphere.radius);
            return reading;
        }

        /// <summary>
        /// At the main menu Kerbin's terrain may never have been started, and then a height query runs
        /// without the parts and the map coordinates the height map needs. Stock's own calls for asking
        /// a sphere that does not run (its map maker's) set both up. A start, which every scene with
        /// terrain makes, sets them up again its own way.
        /// </summary>
        private static void PrepareHeightQueries(PQS sphere)
        {
            if (sphere.isStarted)
                return;
            sphere.SetupExternalRender();
            sphere.CloseExternalRender();
            sphere.isFakeBuild = false;
        }

        private static string FindPlanetMod()
        {
            foreach (AssemblyLoader.LoadedAssembly loaded in AssemblyLoader.loadedAssemblies)
                if (loaded != null && KerbinFingerprint.IsPlanetMod(loaded.name))
                    return loaded.name;
            return null;
        }
    }
}
