using System;

namespace Parsek
{
    /// <summary>
    /// The ending word of a flight that is on its way out of its last body's sphere of
    /// influence. Its stored ending is <see cref="TerminalState.SubOrbital"/>, like a hop's
    /// (<see cref="EscapeTrajectoryTerminal"/>); every screen that names an ending reads the path
    /// ahead of it here: the terminal orbit, which is the last conic the finalizer followed past
    /// every sphere change. Words on screen only: what spawns is
    /// <see cref="EscapeTrajectoryTerminal.IsEscapeTerminal"/>'s to say.
    /// </summary>
    internal static class EscapingEnding
    {
        /// <summary>The game's own bodies, a planet pack's included, handed in at startup
        /// (ParsekHarmony.Awake) so the readers of the word stay clear of the live game. Null
        /// (unit tests): the stock table.</summary>
        private static Func<string, RecordingOptimizer.BodyFacts> liveBodies;

        internal static void ReadBodiesFrom(Func<string, RecordingOptimizer.BodyFacts> bodies) => liveBodies = bodies;

        /// <summary>Does this recording end on its way out of its last body?</summary>
        internal static bool Is(Recording rec)
        {
            if (rec == null || rec.TerminalStateValue != TerminalState.SubOrbital
                || string.IsNullOrEmpty(rec.TerminalOrbitBody))
                return false;
            return Is(rec, (liveBodies ?? RecordingOptimizer.StockBodyFacts)(rec.TerminalOrbitBody));
        }

        internal static bool Is(Recording rec, RecordingOptimizer.BodyFacts body)
            => rec != null && Is(rec.TerminalStateValue, rec.TerminalOrbitAsSegment(), rec.EndUT, body);

        /// <summary>
        /// Pure: the ending is SubOrbital, the terminal orbit leaves its body (it is open, or
        /// closed with an apoapsis past the sphere of influence) and nothing stops the ship on
        /// the way: the orbit's low point is clear of the ground and the air, or the ship is
        /// past it at <paramref name="endUT"/>.
        /// </summary>
        internal static bool Is(
            TerminalState? terminalState, OrbitSegment terminalOrbit, double endUT, RecordingOptimizer.BodyFacts body)
        {
            if (terminalState != TerminalState.SubOrbital
                || !EscapeTrajectoryTerminal.IsPropagatableTerminalOrbit(terminalOrbit))
                return false;
            double sma = terminalOrbit.semiMajorAxis, ecc = terminalOrbit.eccentricity;
            bool open = ecc > 1.0;
            // A body this install does not know: an open conic still leaves it.
            if (!body.Known) return open;
            if (!open && !(body.SoiRadius > 0.0 && sma * (1.0 + ecc) > body.SoiRadius))
                return false;
            if (sma * (1.0 - ecc) > body.Radius + Math.Max(0.0, body.AtmosphereDepth))
                return true;
            if (!(body.GravParameter > 0.0)) return false;
            double meanAnomaly = terminalOrbit.meanAnomalyAtEpoch;
            if (!double.IsNaN(endUT) && !double.IsInfinity(endUT))
                meanAnomaly += Math.Sqrt(body.GravParameter / Math.Abs(sma * sma * sma)) * (endUT - terminalOrbit.epoch);
            // Closed: the first half of a revolution climbs, the second half falls.
            return open ? meanAnomaly > 0.0 : Math.Sin(meanAnomaly) > 0.0;
        }
    }
}
