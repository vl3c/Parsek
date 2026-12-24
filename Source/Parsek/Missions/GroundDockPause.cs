using System;
using System.Collections.Generic;

namespace Parsek
{
    /// <summary>
    /// The numbers of a docked stay on the ground that a loop leaves out
    /// (docs/dev/plans/plan-route-instant-docks.md), one set for a supply route
    /// (Logistics/RouteStayCuts) and a looped mission (<see cref="MissionStayCuts"/>). Pure, and it
    /// names no other type, so both may read it.
    /// </summary>
    internal static class GroundDockPause
    {
        /// <summary>How long the ghost stands docked at one stop on the ground (owner rulings O5 and
        /// 2026-12-19), however often the two ships docked there. One stop is every dock in a row of
        /// the same two ships at one place: a dock of either with another ship, or mining, in between
        /// starts a new stop. The stop's first dock takes it (cargo arrives there), a later one what
        /// a shorter dock before it left over; half after the dock, half before the undock.</summary>
        internal const double SecondsPerStop = 10.0;

        /// <summary>What a later dock keeps once the stop has had its pause. Not zero: the recording of
        /// a half ends a frame or two after the dock (0.04 s in the committed fixtures) or starts as
        /// late after the undock, and a cut may not run into it. The flight between the docks is
        /// played as recorded.</summary>
        internal const double TouchSeconds = 0.5;

        /// <summary>Two docks this close together, in metres, are at one place.</summary>
        internal const double SamePlaceMeters = 100.0;

        /// <summary>A stay this close to the pause is the pause: 10 s at a game time of years is
        /// not 10.0 to the bit.</summary>
        internal const double MinCutSeconds = 1e-3;

        /// <summary>A docked pair that got farther than this, in metres, was driven while docked and
        /// would jump over a cut. A parked pair settles up to half a metre (the committed rover
        /// fixtures).</summary>
        internal const double MaxMovementMeters = 2.0;

        /// <summary>A docked pair that turned farther than this, in degrees, would snap to its new
        /// heading over a cut. A parked pair settles by about 1.5 degrees.</summary>
        internal const double MaxTurnDegrees = 5.0;

        /// <summary>A landed stay may hold at most this many seconds recorded off the ground (a
        /// bounce, a graze at the dock or the undock).</summary>
        internal const double GrazeToleranceSeconds = 5.0;

        /// <summary>How long each stop has stood docked so far, in the order of its docks.</summary>
        internal sealed class Stops
        {
            private readonly Dictionary<int, double> stood = new Dictionary<int, double>();

            /// <summary>What the next dock of this stop keeps of its stay.</summary>
            internal double KeepSeconds(int stop)
            {
                stood.TryGetValue(stop, out double soFar);
                return Math.Max(SecondsPerStop - soFar, TouchSeconds);
            }

            /// <summary>A dock of this stop is played for so long; NaN (no undock) counts nothing.</summary>
            internal void Stood(int stop, double seconds)
            {
                stood.TryGetValue(stop, out double soFar);
                stood[stop] = seconds > 0.0 ? soFar + seconds : soFar;
            }
        }

        /// <summary>The angle between two rotations; NaN when either is not one (all zeros, not
        /// finite). Pure.</summary>
        internal static double AngleDegrees(UnityEngine.Quaternion a, UnityEngine.Quaternion b)
        {
            double dot = (double)a.x * b.x + (double)a.y * b.y + (double)a.z * b.z + (double)a.w * b.w;
            double aa = (double)a.x * a.x + (double)a.y * a.y + (double)a.z * a.z + (double)a.w * a.w;
            double bb = (double)b.x * b.x + (double)b.y * b.y + (double)b.z * b.z + (double)b.w * b.w;
            return 2.0 * Math.Acos(Math.Min(1.0, Math.Abs(dot) / Math.Sqrt(aa * bb))) * 180.0 / Math.PI;
        }
    }
}
