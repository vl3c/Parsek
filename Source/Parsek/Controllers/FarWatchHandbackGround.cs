using System;
using System.Globalization;

namespace Parsek
{
    /// <summary>What the hand-back's ground placement did with the saved ship before the release (7.2 step 6).</summary>
    internal enum FarWatchGroundPlacement
    {
        /// <summary>The packed ship was moved along the local up axis back to its rest height over the ground.</summary>
        Placed,
        /// <summary>The ship already stood at its rest height (within the tolerance): nothing written.</summary>
        WithinTolerance,
        /// <summary>No ship, or the ship is not landed (or is splashed): stock does not ground-position it either.</summary>
        NotLanded,
        /// <summary>The ship is not packed (it never went on rails): its position is physics', not ours to write.</summary>
        NotPacked,
        /// <summary>No rest height was read at the hand-over out.</summary>
        NoRestHeight,
        /// <summary>The ray under the ship hit nothing at the release.</summary>
        NoGroundHit,
        /// <summary>The gap is larger than the bound: left to stock's own ground check.</summary>
        TooFar,
    }

    internal struct FarWatchGroundPlacementDecision
    {
        internal FarWatchGroundPlacement Kind;
        /// <summary>The altitude change to apply (rest height minus the height now; negative lowers).</summary>
        internal double DeltaMeters;
    }

    /// <summary>
    /// The pure half of the hand-back's ground placement of the saved ship (todo
    /// FAR-WATCH-HANDBACK-UNPACK-BOUNCE, design-far-watch.md 7.2 step 6). A landed ship the far
    /// watch kept unloaded comes back 0.06 to 0.12 m above where it rested. Stock's one ground
    /// snap, <c>Vessel.CheckGroundCollision</c> inside the first <c>GoOffRails</c> (decompiled
    /// 1.12.5), leaves any error under 0.1 m in place and is skipped outright for a LANDED vessel
    /// whose stored PQS levels equal the body's, so the ship free-falls the gap. Before the
    /// release the packed ship is put back at the height over the ground it rested at when the
    /// watch began (stock's own ray, <c>Vessel.GetHeightFromTerrain</c>), and a PRELAUNCH ship is
    /// kept PRELAUNCH over the reload with stock's own spawn flag (<c>Vessel.vesselSpawning</c>,
    /// which <c>updateSituation</c> reads before it turns PRELAUNCH into LANDED and which
    /// <c>GoOffRails</c> clears at the unpack).
    /// </summary>
    internal static class FarWatchHandbackGround
    {
        /// <summary>A gap this small is not written (millimetres of float noise in the ray).</summary>
        internal const double PlacementToleranceMeters = 0.005;
        /// <summary>A larger gap is not the reload offset; stock's own ground check owns it.</summary>
        internal const double PlacementMaxMeters = 0.5;

        private static readonly CultureInfo ic = CultureInfo.InvariantCulture;

        /// <summary>
        /// Whether the hand-back arms the PRELAUNCH guard: a PRELAUNCH ship that is landed, not
        /// splashed, and unloaded or packed (an unpacked ship never meets the packed-frame
        /// speed that flips it, and stock's unpack would not clear the flag), not already armed.
        /// </summary>
        internal static bool ShouldArmPrelaunchGuard(bool prelaunch, bool landed, bool splashed,
            bool loaded, bool packed, bool alreadyArmed)
        {
            if (alreadyArmed || !prelaunch || !landed || splashed)
                return false;
            return !loaded || packed;
        }

        /// <summary>
        /// Whether the guard's end puts the flag back: unless the hand-back released a still
        /// packed ship to stock (whose <c>GoOffRails</c> clears the flag at the unpack), a flag
        /// that still differs from its prior value is restored, so no other load sees it.
        /// </summary>
        internal static bool ShouldRestoreSpawnFlag(bool releasedToStock, bool alive, bool packed,
            bool flagNow, bool prior)
        {
            if (!alive || flagNow == prior)
                return false;
            return !(releasedToStock && packed);
        }

        /// <summary>
        /// The placement at the release: restore the ship's rest height over the ground when
        /// the gap is real (over the tolerance) and plausible (within the bound), in either
        /// direction. Heights are stock's ray lengths from the vessel transform (NaN or negative =
        /// no hit).
        /// </summary>
        internal static FarWatchGroundPlacementDecision DecidePlacement(bool alive, bool landed, bool splashed,
            bool packed, double restHeight, double heightNow)
        {
            var d = new FarWatchGroundPlacementDecision { Kind = FarWatchGroundPlacement.NotLanded, DeltaMeters = 0.0 };
            if (!alive || !landed || splashed)
                return d;
            if (!packed)
            {
                d.Kind = FarWatchGroundPlacement.NotPacked;
                return d;
            }
            if (!IsHeight(restHeight))
            {
                d.Kind = FarWatchGroundPlacement.NoRestHeight;
                return d;
            }
            if (!IsHeight(heightNow))
            {
                d.Kind = FarWatchGroundPlacement.NoGroundHit;
                return d;
            }
            double delta = restHeight - heightNow;
            double gap = Math.Abs(delta);
            if (gap <= PlacementToleranceMeters)
            {
                d.Kind = FarWatchGroundPlacement.WithinTolerance;
                return d;
            }
            if (gap > PlacementMaxMeters)
            {
                d.Kind = FarWatchGroundPlacement.TooFar;
                return d;
            }
            d.Kind = FarWatchGroundPlacement.Placed;
            d.DeltaMeters = delta;
            return d;
        }

        private static bool IsHeight(double h)
        {
            return !double.IsNaN(h) && !double.IsInfinity(h) && h >= 0.0;
        }

        /// <summary>
        /// The decision line (Info, once per hand-back of the ship):
        /// <c>hand-back ground placement decision=&lt;kind&gt; shipPid=&lt;pid&gt; sit=&lt;s&gt;
        /// restHeightM=&lt;x&gt; heightBeforeM=&lt;x&gt; heightAfterM=&lt;x&gt; deltaM=&lt;x&gt; altBeforeM=&lt;x&gt;
        /// altAfterM=&lt;x&gt; prelaunchGuard=&lt;armed|off&gt; vesselSpawning=&lt;b&gt;</c>.
        /// </summary>
        internal static string FormatPlacementLine(FarWatchGroundPlacement kind, uint shipPid, string situation,
            double restHeight, double heightBefore, double heightAfter, double delta, double altBefore, double altAfter,
            bool guardArmed, bool vesselSpawning)
        {
            return string.Format(ic,
                "hand-back ground placement decision={0} shipPid={1} sit={2} restHeightM={3} heightBeforeM={4} heightAfterM={5} deltaM={6} altBeforeM={7} altAfterM={8} prelaunchGuard={9} vesselSpawning={10}",
                kind, shipPid, situation ?? "none", F3(restHeight), F3(heightBefore), F3(heightAfter), F3(delta),
                F3(altBefore), F3(altAfter), guardArmed ? "armed" : "off", vesselSpawning);
        }

        private static string F3(double v)
        {
            return double.IsNaN(v) || double.IsInfinity(v) ? "nan" : v.ToString("F3", ic);
        }
    }
}
