using System;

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
        /// <summary>How long the ghost stays docked at each dock on the ground (owner ruling O5):
        /// half of it after the dock, half before the undock.</summary>
        internal const double SecondsPerDock = 10.0;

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
