using System;
using System.Diagnostics;
using System.Globalization;
using System.Runtime.CompilerServices;

namespace Parsek
{
    /// <summary>
    /// Puts the terrain sphere of a body the watch has left back to "never visited", so a return
    /// to that body in the same flight starts it at the SOI entry and not 9 km above the ground
    /// (todo REWATCH-RETURN-TERRAIN-REBUILD: a 2.1 s frame at the Kerbin parachutes, 1.2 s at the
    /// Duna landing).
    /// <para>Stock (decompiled KSP 1.12.5): <c>PQSMod_CelestialBodyTransform.OnPreUpdate</c> resets
    /// the sphere of a body that is no longer the main body (<c>DeactivateSphere</c> +
    /// <c>ResetAndWait</c>) only while the sphere is ACTIVE. A ship that climbs away first has it
    /// deactivated by altitude, so the sphere stays started and alive, and a return never runs
    /// <c>PQS.UpdateQuadsInit</c> again. Parallax loads a body's scatters from that call and unloads
    /// the previous body's, so on the return its scatter code throws out of <c>PQS.UpdateQuads</c>
    /// when the first detailed quad is built near the ground; the throw leaves <c>isThinking</c> set
    /// and stock's <c>PQS.Update</c> then rebuilds the whole sphere there ("PQS Kerbin: Restarted").
    /// Without Parallax nothing throws and the kept sphere is the cheaper choice, so this runs
    /// only with Parallax loaded.</para>
    /// <para>The reset is stock's own call for the same situation and leaves the sphere as every
    /// unvisited body's is after a scene load: a coroutine starts it when its body becomes the
    /// main body. It runs once the main body has CHANGED: before that the waiting coroutine
    /// would start the left body's sphere again at once.</para>
    /// </summary>
    internal sealed class FarWatchTerrainReset
    {
        private const string Tag = "FarWatch";
        private static readonly CultureInfo ic = CultureInfo.InvariantCulture;

        private CelestialBody lastBody;
        private bool parallaxRead;
        private bool parallaxLoaded;

        /// <summary>Pure: whether an assembly name is Parallax's (Continued loads as "Parallax", from ParallaxContinued.dll).</summary>
        internal static bool IsParallaxAssembly(string name)
        {
            return name != null && name.StartsWith("Parallax", StringComparison.OrdinalIgnoreCase);
        }

        /// <summary>
        /// Pure: a left body's sphere is reset when it is kept alive but not active. An active one
        /// is stock's to reset, one not started or not alive already waits for its body.
        /// </summary>
        internal static bool ShouldReset(bool parallaxLoaded, bool isStarted, bool isAlive, bool isActive, bool isDisabled)
        {
            return parallaxLoaded && isStarted && isAlive && !isActive && !isDisabled;
        }

        internal static string FormatReset(string leftBody, string nowBody, double ms)
        {
            return string.Format(ic, "terrain of the left body reset body={0} now={1} ms={2:F1}: a return starts it at the SOI entry",
                leftBody ?? "(none)", nowBody ?? "(none)", ms);
        }

        /// <summary>Forgets the last body (no watch runs).</summary>
        internal void Clear()
        {
            lastBody = null;
        }

        /// <summary>Once per frame while the watch runs.</summary>
        [MethodImpl(MethodImplOptions.NoInlining)]
        internal void Tick()
        {
            CelestialBody now = FlightGlobals.currentMainBody;
            if (now == null || ReferenceEquals(now, lastBody))
                return;
            CelestialBody left = lastBody;
            lastBody = now;
            if (left == null || left.pqsController == null)
                return;
            PQS sphere = left.pqsController;
            if (!ShouldReset(ReadParallaxLoaded(), sphere.isStarted, sphere.isAlive, sphere.isActive, sphere.isDisabled)
                || !sphere.isActiveAndEnabled)
            {
                ParsekLog.Verbose(Tag, string.Format(ic,
                    "terrain of the left body kept body={0} now={1} parallax={2} started={3} alive={4} active={5} disabled={6}",
                    left.bodyName, now.bodyName, parallaxLoaded, sphere.isStarted, sphere.isAlive, sphere.isActive,
                    sphere.isDisabled));
                return;
            }
            Stopwatch clock = Stopwatch.StartNew();
            try
            {
                sphere.ResetAndWait();
            }
            catch (Exception ex)
            {
                ParsekLog.Warn(Tag, "terrain reset threw body=" + left.bodyName + " " + ex.GetType().Name + ": " + ex.Message);
                return;
            }
            ParsekLog.Info(Tag, FormatReset(left.bodyName, now.bodyName, clock.Elapsed.TotalMilliseconds));
        }

        private bool ReadParallaxLoaded()
        {
            if (parallaxRead)
                return parallaxLoaded;
            parallaxRead = true;
            if (AssemblyLoader.loadedAssemblies != null)
                for (int i = 0; i < AssemblyLoader.loadedAssemblies.Count; i++)
                    if (AssemblyLoader.loadedAssemblies[i] != null
                        && IsParallaxAssembly(AssemblyLoader.loadedAssemblies[i].name))
                        parallaxLoaded = true;
            return parallaxLoaded;
        }
    }
}
