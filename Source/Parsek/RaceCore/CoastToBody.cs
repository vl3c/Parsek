using System;

namespace Parsek
{
    /// <summary>
    /// How a ship nobody was flying came to a body (design 7.8): the orbit its flight left it on, and the body's own
    /// orbit around the same one. A fly-by outside every flight is proved by it, so a standing has all of it and no
    /// PC asks its own planets.
    /// </summary>
    internal sealed class CoastToBody
    {
        internal const string MilestoneStep = "/Flyby";

        /// <summary>
        /// How far the date that the recorded orbit gives may be from the one stock saw: a minute, and a thousandth of
        /// the way there. The orbit is the one of a ship still in physics, whose last trembling grows with the way.
        /// </summary>
        private const double NearSeconds = 60, NearPartOfTheWay = 0.001;

        internal static double DateWithin(double secondsOnTheWay)
        {
            return NearSeconds + NearPartOfTheWay * Math.Max(0, secondsOnTheWay);
        }

        /// <summary>Its body is the one both go around.</summary>
        internal readonly OrbitSegment LastOrbit;
        /// <summary>Its body is the one that was reached.</summary>
        internal readonly OrbitSegment Reached;
        /// <summary>Of the one both go around.</summary>
        internal readonly double GravParameter;
        internal readonly double SphereRadius;

        internal CoastToBody(OrbitSegment ship, OrbitSegment reached, double gravParameter, double sphereRadius)
        {
            LastOrbit = ship;
            Reached = reached;
            GravParameter = gravParameter;
            SphereRadius = sphereRadius;
        }

        /// <summary>Whether a date stock gave can be the one of this row (<see cref="StandingMilestone.Coast"/>).</summary>
        internal bool IsDateOf(double sharedUT, double crossedUT)
        {
            return Math.Abs(sharedUT - crossedUT) <= DateWithin(sharedUT - LastOrbit.epoch);
        }

        internal bool LeadsTo(string milestoneId, double ut, double slackSeconds)
        {
            return milestoneId == Reached.bodyName + MilestoneStep
                && SphereEntry.IsAt(LastOrbit, Reached, GravParameter, SphereRadius, ut, slackSeconds);
        }
    }
}
