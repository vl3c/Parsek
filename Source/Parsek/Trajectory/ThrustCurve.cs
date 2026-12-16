using System;
using UnityEngine;

namespace Parsek
{
    /// <summary>
    /// The velocity change of a pair of samples recorded under thrust, in today's world axes
    /// (docs/parsek-flight-recorder-design.md 15.11, todo GHOST-BURN-CHORD-DIP).
    ///
    /// A recorded velocity is stored in the world axes of the moment of recording, over the surface
    /// or inertial, and neither is stored with it. Those axes differ from today's by a turn about
    /// the spin axis only, so the pair itself gives both back: the mean of its two velocities has to
    /// point along the pair's own positions. What cannot be turned away, their difference in length
    /// and in height, is the check: velocities of another frame, missing ones, and a thrust that
    /// changed inside the pair all leave one.
    /// </summary>
    internal static class ThrustCurve
    {
        /// <summary>
        /// The mean velocity must match the pair's positions within this fraction of the velocity
        /// change. With the neighbour check below: 23573 of 27633 held-out samples of three sets of
        /// recordings taken, none of a sound sample further off than the straight line by over 2 cm.
        /// </summary>
        internal const double MaxMeanMismatchFraction = 0.09;
        /// <summary>
        /// The acceleration measured from the neighbouring samples must match the recorded one
        /// within this fraction. Wide, because a burn's own start and end sit there.
        /// </summary>
        internal const double MaxNeighbourDeviationFraction = 0.50;
        // Below this the direction over the ground, which gives the turn, is noise.
        private const double MinTurnSpeed = 1.0;

        /// <summary>
        /// The change of surface velocity between two samples. False, with a reason, when the
        /// recorded velocities cannot be trusted for this pair. Pure, allocates nothing.
        /// </summary>
        internal static bool TryVelocityChange(Vector3d posBefore, Vector3d posAfter,
            Vector3 velocityBefore, Vector3 velocityAfter, double dt, in CoastArcBody body,
            out Vector3d change, out string reason)
        {
            change = Vector3d.zero;
            Vector3d before = new Vector3d(velocityBefore.x, velocityBefore.y, velocityBefore.z);
            Vector3d after = new Vector3d(velocityAfter.x, velocityAfter.y, velocityAfter.z);
            double spin = body.AngularVelocity.magnitude;
            if (!(spin > 0.0) || !(before.sqrMagnitude > 0.0) || !(after.sqrMagnitude > 0.0))
            {
                reason = "velocity-missing";
                return false;
            }
            Vector3d axis = body.AngularVelocity / spin;
            Vector3d mean = (before + after) * 0.5;
            Vector3d overSurface = (posAfter - posBefore) / dt;
            Vector3d inertial = overSurface
                + Vector3d.Cross(body.AngularVelocity, (posBefore + posAfter) * 0.5 - body.Center);
            bool isSurface = TryTurn(axis, mean, overSurface, out double surfaceCos, out double surfaceSin,
                out double surfaceMismatch);
            bool isInertial = TryTurn(axis, mean, inertial, out double cos, out double sin, out double mismatch);
            if (!isSurface && !isInertial)
            {
                reason = "velocity-has-no-heading";
                return false;
            }
            if (isSurface && !(isInertial && mismatch < surfaceMismatch))
            {
                mismatch = surfaceMismatch;
                change = Turn(axis, after - before, surfaceCos, surfaceSin);
            }
            else
            {
                // The body turns under an inertial velocity: half the pair's turn at each end, and
                // the ground's own speed there taken off.
                double half = 0.5 * spin * dt;
                double halfCos = Math.Cos(half);
                double halfSin = Math.Sin(half);
                change = Turn(axis, Turn(axis, after, cos, sin), halfCos, -halfSin)
                    - Turn(axis, Turn(axis, before, cos, sin), halfCos, halfSin)
                    - Vector3d.Cross(body.AngularVelocity, posAfter - posBefore);
            }
            // Written so that a NaN fails.
            if (!(mismatch <= change.magnitude * MaxMeanMismatchFraction))
            {
                reason = "velocity-does-not-fit-the-pair";
                return false;
            }
            reason = null;
            return true;
        }

        // The turn about the axis that brings from over to, and what is left between them after it.
        private static bool TryTurn(Vector3d axis, Vector3d from, Vector3d to, out double cos, out double sin,
            out double mismatch)
        {
            cos = 1.0;
            sin = 0.0;
            mismatch = double.NaN;
            Vector3d flatFrom = from - axis * Vector3d.Dot(axis, from);
            Vector3d flatTo = to - axis * Vector3d.Dot(axis, to);
            double lengthFrom = flatFrom.magnitude;
            double lengthTo = flatTo.magnitude;
            if (!(lengthFrom >= MinTurnSpeed) || !(lengthTo >= MinTurnSpeed))
                return false;
            double scale = 1.0 / (lengthFrom * lengthTo);
            cos = Vector3d.Dot(flatFrom, flatTo) * scale;
            sin = Vector3d.Dot(axis, Vector3d.Cross(flatFrom, flatTo)) * scale;
            mismatch = (Turn(axis, from, cos, sin) - to).magnitude;
            return true;
        }

        private static Vector3d Turn(Vector3d axis, Vector3d v, double cos, double sin)
        {
            return v * cos + Vector3d.Cross(axis, v) * sin + axis * (Vector3d.Dot(axis, v) * (1.0 - cos));
        }
    }
}
