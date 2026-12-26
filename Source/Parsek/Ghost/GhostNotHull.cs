using System;
using System.Runtime.CompilerServices;
using UnityEngine;

namespace Parsek
{
    /// <summary>
    /// What hangs below a ghost without being its hull: a Waterfall effect instance (a lamp's beam
    /// is light) and the flight camera's own rig, which a watched ghost carries. The reentry fire
    /// leaves both out. A leaf on purpose: everything that draws on a ghost's meshes may ask it.
    /// </summary>
    internal static class GhostNotHull
    {
        /// <summary>The object name Waterfall gives an effect instance: <c>Waterfall_FX_{name}_{i}</c>.</summary>
        internal const string WaterfallFxObjectPrefix = "Waterfall_FX_";

        internal static bool IsWaterfallFxObjectName(string name)
            => name != null && name.StartsWith(WaterfallFxObjectPrefix, StringComparison.Ordinal);

        /// <summary>Whether a transform sits under a Waterfall effect instance (below
        /// <paramref name="stopAt"/>).</summary>
        internal static bool IsUnderWaterfallFx(Transform t, Transform stopAt)
        {
            Transform cur = t;
            while (cur != null && cur != stopAt)
            {
                if (IsWaterfallFxObjectName(cur.name)) return true;
                cur = cur.parent;
            }
            return false;
        }

        /// <summary>True for an object on the flight camera's own rig (its pivot and below).</summary>
        [MethodImpl(MethodImplOptions.NoInlining)]
        internal static bool IsUnderFlightCamera(Transform t)
        {
            FlightCamera cam = FlightCamera.fetch;
            if (t == null || cam == null) return false;
            Transform pivot = cam.GetPivot();
            return t.IsChildOf(pivot != null ? pivot : cam.transform);
        }
    }
}
