using System;
using System.Runtime.CompilerServices;
using UnityEngine;

namespace Parsek
{
    /// <summary>
    /// What hangs below a ghost without being its hull: a Waterfall effect instance (a lamp's beam
    /// is light), a decal's or a scorch mark's second drawing of a hull mesh (<see cref="GhostDecal"/>,
    /// <see cref="GhostMarks"/>), heat shield tiles and the flight
    /// camera's own rig, which a watched ghost carries. The reentry fire leaves them out. A leaf on purpose: everything that draws on a ghost's meshes may ask it.
    /// </summary>
    internal static class GhostNotHull
    {
        /// <summary>The object name Waterfall gives an effect instance: <c>Waterfall_FX_{name}_{i}</c>.</summary>
        internal const string WaterfallFxObjectPrefix = "Waterfall_FX_";

        internal static bool IsWaterfallFxObjectName(string name)
            => name != null && name.StartsWith(WaterfallFxObjectPrefix, StringComparison.Ordinal);

        /// <summary>The object that draws a decal over one hull mesh.</summary>
        internal const string DecalObjectName = "ghost_decal";

        /// <summary>The object that draws a scorch, soot or dust mark over one hull mesh.</summary>
        internal const string MarkObjectName = "ghost_mark";

        /// <summary>The object that carries heat shield tiles laid over a hull (<see cref="GhostTiledShip"/>);
        /// its soot streaks hang below it.</summary>
        internal const string TileObjectName = "AblativeDecalTiles";

        /// <summary>The gas bubble around a fast submarine (<see cref="SupercavityGhost"/>).</summary>
        internal const string BubbleObjectName = "ghost_supercavity";

        /// <summary>A Waterfall effect instance, a decal, a mark, a bubble or heat shield tiles: drawn on the ghost, no hull of it.</summary>
        internal static bool IsExtraObjectName(string name)
            => name == DecalObjectName || name == MarkObjectName || name == TileObjectName
                || name == BubbleObjectName || IsWaterfallFxObjectName(name);

        /// <summary>A decal, a mark, or tiles or their soot: extras the reduced look of a far ghost drops with the hull below.</summary>
        internal static bool IsHullCover(Transform t)
            => t.name == DecalObjectName || t.name == MarkObjectName || t.name == TileObjectName
                || (t.parent != null && t.parent.name == TileObjectName);

        /// <summary>Whether a transform is or sits under an extra (below <paramref name="stopAt"/>).</summary>
        internal static bool IsUnderExtra(Transform t, Transform stopAt)
        {
            Transform cur = t;
            while (cur != null && cur != stopAt)
            {
                if (IsExtraObjectName(cur.name)) return true;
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
