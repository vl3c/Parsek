using UnityEngine;

namespace Parsek
{
    /// <summary>
    /// One ghost part as the water splash reads it (design-part-ghost-parity.md G.10.1 rule 7):
    /// its ghost transform, the drag cube box stock's <c>PartBuoyancy</c> measures its depth with
    /// (part space), stock's <c>maxDimension</c>, and whether it is wet (stock's <c>splashed</c>
    /// flag: set at the dry to wet edge, cleared only when the part is clear of the water).
    /// </summary>
    internal sealed class GhostSplashPart
    {
        internal uint pid;
        internal string partName;
        internal Transform transform;
        /// <summary>The box centre in part space (the cube's <c>Center</c>, or zero).</summary>
        internal Vector3 boxCenter;
        /// <summary>The box size in part space (the cube's <c>Size</c>, or 1 m each way).</summary>
        internal Vector3 boxSize;
        /// <summary>Stock's <c>maxDimension</c>: <see cref="GhostPlaybackLogic.StockSplashMaxDimension"/>.</summary>
        internal float maxDimension;
        /// <summary>True when the size came from a prefab drag cube, false for stock's 1 m default.</summary>
        internal bool fromDragCube;
        /// <summary>An EVA kerbal: stock measures its depth at its centre, not its box.</summary>
        internal bool kerbal;
        internal bool wet;
    }

    /// <summary>
    /// The per-ghost splash cache (G.10.1 rule 7), an instance field of
    /// <see cref="GhostPlaybackState"/> cleared with the ghost's visuals, never static: the parts,
    /// the ghost's half size, and the playback UT and root altitude of the last evaluation (the
    /// continuity rule, G.10.1 rule 3).
    /// </summary>
    internal sealed class GhostSplashInfo
    {
        internal GhostSplashPart[] parts = new GhostSplashPart[0];
        /// <summary>The largest distance from the ghost root to a part box corner, metres.</summary>
        internal double extent;
        internal double lastUT = double.NaN;
        internal double lastRootAltitude = double.NaN;
        /// <summary>Set while the ghost is above the band: every part is dry without touching the list.</summary>
        internal bool allDry;
        internal int dragCubeParts;
        internal int defaultParts;
        internal int kerbalParts;
    }
}
