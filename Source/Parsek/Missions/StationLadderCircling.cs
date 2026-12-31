using System.Globalization;

namespace Parsek
{
    /// <summary>
    /// The circling orbit one ladder launch flies on its way to the destination (rung 3,
    /// docs/dev/plans/plan-route-catch-up-hop.md), or after its docked wait there on the way back or on:
    /// the recorded clock waits at <see cref="AtUT"/> while the ship flies <see cref="Laps"/> laps of <see cref="Orbit"/>. Never changed once made.
    /// </summary>
    internal sealed class LadderCircling
    {
        /// <summary>The most laps a run circles.</summary>
        internal const long MaxLaps = 400;

        /// <summary>P: the recorded UT the clock waits at.</summary>
        public readonly double AtUT;
        public readonly long Laps;
        public readonly double LapSeconds;
        /// <summary>Both burns together (m/s), for the log.</summary>
        public readonly double DeltaV;
        /// <summary>In the recording's stored element frame, from P for all the laps. Unset (no
        /// body) on one read from a save: the build finds it again from the recording.</summary>
        public readonly OrbitSegment Orbit;
        /// <summary><see cref="LoopInsert.BeginsAside"/>.</summary>
        internal Vector3d BeginsAside { get; set; }

        internal LadderCircling(double atUT, long laps, double lapSeconds, double deltaV, in OrbitSegment orbit = default)
        {
            AtUT = atUT;
            Laps = laps;
            LapSeconds = lapSeconds;
            DeltaV = deltaV;
            Orbit = orbit;
        }

        public double Seconds => Laps * LapSeconds;

        /// <summary>The wait it puts on the launch's clock.</summary>
        internal LoopInsert ToInsert() => new LoopInsert
        {
            AtUT = AtUT, Seconds = Seconds, LapSeconds = LapSeconds, Holds = true, Circling = Orbit.bodyName != null, Orbit = Orbit,
            BeginsAside = BeginsAside,
        };

        /// <summary>True for numbers a launch can have.</summary>
        internal static bool IsValid(double atUT, long laps, double lapSeconds)
            => !double.IsNaN(atUT) && !double.IsInfinity(atUT) && laps >= 1 && laps <= MaxLaps
                && lapSeconds > 0.0 && !double.IsInfinity(lapSeconds);

        /// <summary>True when two launches circle alike (null = not at all). Pure.</summary>
        internal static bool Same(LadderCircling a, LadderCircling b)
            => a == null || b == null ? a == b : a.AtUT == b.AtUT && a.Laps == b.Laps && a.LapSeconds == b.LapSeconds;

        internal static string Format(LadderCircling c) => c?.ToString() ?? "none";

        public override string ToString()
        {
            var ic = CultureInfo.InvariantCulture;
            return "at=" + AtUT.ToString("F2", ic) + " " + Laps.ToString(ic) + "x" + LapSeconds.ToString("F2", ic)
                + "s dv=" + DeltaV.ToString("F2", ic)
                + (Orbit.bodyName == null ? "" : " a=" + Orbit.semiMajorAxis.ToString("F0", ic) + " e=" + Orbit.eccentricity.ToString("F5", ic));
        }
    }

    internal static partial class StationLadder
    {
        private const bool CirclingByDefault = true;

        /// <summary>Test seam: overrides <see cref="CirclingEnabled"/>.</summary>
        internal static bool? CirclingEnabledForTesting;

        /// <summary>
        /// Whether a route between two stations may circle on the way until the destination is in
        /// place (rung 3; owner ruling 2026-12-23). Off, the ladder is rungs 1, 2 and 4 alone.
        /// </summary>
        internal static bool CirclingEnabled => CirclingEnabledForTesting ?? CirclingByDefault;
    }
}
