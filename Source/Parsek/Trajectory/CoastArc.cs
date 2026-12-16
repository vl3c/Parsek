using System;
using System.Collections.Generic;
using UnityEngine;

namespace Parsek
{
    /// <summary>What the coast arc needs to know about a body, in today's world axes.</summary>
    internal readonly struct CoastArcBody
    {
        internal readonly Vector3d Center;
        internal readonly double GravParameter;
        // Stock CelestialBody.angularVelocity: Vector3d.Cross(AngularVelocity, r) is the velocity
        // of a body-fixed point at r (getRFrmVel).
        internal readonly Vector3d AngularVelocity;

        internal CoastArcBody(Vector3d center, double gravParameter, Vector3d angularVelocity)
        {
            Center = center;
            GravParameter = gravParameter;
            AngularVelocity = angularVelocity;
        }
    }

    internal delegate bool CoastArcBodyLookup(string bodyName, out CoastArcBody body);

    /// <summary>What joins two recorded samples. One answer per pair, the same for every reader.</summary>
    internal enum PairCurve : byte
    {
        Line = 0,
        /// <summary>Bent by the body's gravity: a coast.</summary>
        Coast = 1,
        /// <summary>Bent by the recorded velocity change: a burn (<see cref="ThrustCurve"/>).</summary>
        Thrust = 2,
    }

    /// <summary>
    /// The samples of one recorded section that may be drawn on a curve: an ExoBallistic section's
    /// own body-fixed samples on their coast arc, an ExoPropulsive section's on their thrust curve.
    /// The default value allows nothing, so a caller that does not name a section keeps the
    /// straight line between samples.
    /// </summary>
    internal readonly struct CoastArcScope
    {
        // The section's own body-fixed samples. The pair and its neighbours are read here, never
        // from the list a caller interpolates: a flat point list can hold another section's
        // anchor-local metres at this section's first or last UT.
        internal readonly List<TrajectoryPoint> Samples;
        // The curve a pair of this section is drawn on when it passes the gate.
        internal readonly PairCurve Curve;

        private CoastArcScope(List<TrajectoryPoint> samples, PairCurve curve)
        {
            Samples = samples;
            Curve = curve;
        }

        internal bool HasCurve => Samples != null;

        internal static CoastArcScope ForSection(TrackSection section)
        {
            PairCurve curve = section.environment == SegmentEnvironment.ExoBallistic ? PairCurve.Coast
                : section.environment == SegmentEnvironment.ExoPropulsive ? PairCurve.Thrust
                : PairCurve.Line;
            if (curve == PairCurve.Line)
                return default(CoastArcScope);
            // A RELATIVE section's frames are anchor-local metres; only its body-fixed shadow
            // is a path around the body.
            List<TrajectoryPoint> own =
                section.referenceFrame == ReferenceFrame.Absolute ? section.frames
                : section.referenceFrame == ReferenceFrame.Relative ? section.bodyFixedFrames
                : null;
            return own == null || own.Count < 3
                ? default(CoastArcScope)
                : new CoastArcScope(own, curve);
        }

        /// <summary>
        /// The scope for a reader of the flat point list: only an ABSOLUTE section's samples sit
        /// in that list as body-fixed points.
        /// </summary>
        internal static CoastArcScope ForFlatPoints(List<TrackSection> sections, double ut)
        {
            int index = sections == null ? -1 : TrajectoryMath.FindTrackSectionForUT(sections, ut);
            return index < 0 || sections[index].referenceFrame != ReferenceFrame.Absolute
                ? default(CoastArcScope)
                : ForSection(sections[index]);
        }

        internal bool Contains(TrajectoryPoint point)
        {
            return HasCurve && point.ut >= Samples[0].ut - 1e-6
                && point.ut <= Samples[Samples.Count - 1].ut + 1e-6;
        }
    }

    /// <summary>
    /// A coasting ghost follows its orbit's curve between recorded positions
    /// (docs/parsek-flight-recorder-design.md 15.11, todo GHOST-COAST-CHORD-BOB).
    ///
    /// A straight line between two samples cuts below the orbit by g * dt^2 / 8: 1.3 m over
    /// 3 s at 30 km above the Mun. The curve is the existing world-space cubic Hermite
    /// (<see cref="TrajectoryMath.TryInterpolateWorldHermite"/>) with end velocities taken from
    /// the two positions and the body's gravity, NOT from the recorded velocities: those are
    /// stored in the world axes of the moment they were recorded, and in the rotating or the
    /// inertial frame depending on altitude, so at playback they point somewhere else.
    /// Both ends of the pair stay exactly on their samples, so a pair drawn on the arc next to a
    /// pair drawn straight leaves no step.
    ///
    /// A pair under thrust takes the same path with one difference: the acceleration that bends it
    /// comes from its recorded velocity change instead of gravity (<see cref="ThrustCurve"/>).
    /// </summary>
    internal static class CoastArc
    {
        /// <summary>A pair that dips less than this keeps the straight line.</summary>
        internal const double MinSagMeters = 0.02;
        /// <summary>
        /// A pair is a coast only when the path measured at its samples accelerates within this
        /// fraction of gravity. Over 404 recordings of a career and the committed fixtures it keeps
        /// 90 to 94 percent of the coast pairs and none where the arc is further off than the line.
        /// </summary>
        internal const double MaxAccelerationDeviationFraction = 0.10;
        // A shorter neighbouring gap turns millimetres of sample noise into a large acceleration.
        internal const double MinNeighbourGapSeconds = 0.05;

        /// <summary>
        /// Acceleration of a free-falling body as seen from the rotating body: gravity, Coriolis
        /// and centrifugal, at a world position and velocity over the surface. Pure.
        /// </summary>
        internal static Vector3d Acceleration(in CoastArcBody body, Vector3d worldPos, Vector3d surfaceVelocity)
        {
            Vector3d r = worldPos - body.Center;
            double distance = r.magnitude;
            Vector3d w = body.AngularVelocity;
            return r * (-body.GravParameter / (distance * distance * distance))
                - Vector3d.Cross(w, surfaceVelocity) * 2.0
                - Vector3d.Cross(w, Vector3d.Cross(w, r));
        }

        /// <summary>
        /// The curve the pair (<paramref name="before"/>, <paramref name="after"/>) is drawn on:
        /// the section's (<see cref="CoastArcScope.Curve"/>), or the straight line. A curve needs
        /// two neighbouring samples of <paramref name="scope"/>, one body, a dip of at least
        /// <see cref="MinSagMeters"/>, and the measured acceleration at each end that has a usable
        /// neighbour close to the one the curve is bent by (at least one end must have one):
        /// within <see cref="MaxAccelerationDeviationFraction"/> for gravity, within
        /// <see cref="ThrustCurve.MaxNeighbourDeviationFraction"/> for a recorded velocity change,
        /// which must also agree with the pair itself. <paramref name="a"/> / <paramref name="b"/>
        /// are the two samples' positions from <paramref name="worldPosition"/>. The answer depends
        /// on the samples alone, so it is the same for every UT inside the pair and for every
        /// reader. Pure.
        /// </summary>
        internal static PairCurve ChoosePairCurve(
            CoastArcScope scope,
            int indexHint,
            TrajectoryPoint before,
            TrajectoryPoint after,
            Vector3d a,
            Vector3d b,
            in CoastArcBody body,
            Func<TrajectoryPoint, Vector3d> worldPosition,
            out string reason)
        {
            if (!scope.Contains(before) || !scope.Contains(after))
            {
                reason = "not-a-curve-section";
                return PairCurve.Line;
            }
            double dt = after.ut - before.ut;
            if (!(dt > 1e-6) || !string.Equals(before.bodyName, after.bodyName, StringComparison.Ordinal))
            {
                reason = "pair-invalid";
                return PairCurve.Line;
            }
            if (!TryPairAcceleration(scope.Curve, a, b, before.velocity, after.velocity, dt, body,
                    out Vector3d expected, out reason))
                return PairCurve.Line;
            double expectedMagnitude = expected.magnitude;
            if (!(expectedMagnitude * dt * dt * 0.125 >= MinSagMeters))
            {
                // Also the exit for a NaN anywhere above.
                reason = "dip-below-threshold";
                return PairCurve.Line;
            }
            List<TrajectoryPoint> samples = scope.Samples;
            int index = FindPairIndex(samples, indexHint, before, after);
            if (index < 0)
            {
                reason = "pair-not-in-section";
                return PairCurve.Line;
            }

            double limit = expectedMagnitude * (scope.Curve == PairCurve.Thrust
                ? ThrustCurve.MaxNeighbourDeviationFraction
                : MaxAccelerationDeviationFraction);
            string refused = scope.Curve == PairCurve.Thrust
                ? "neighbours-accelerate-otherwise"
                : "acceleration-is-not-gravity";
            bool hasEvidence = false;
            if (index > 0 && TryMeasureAcceleration(samples[index - 1], before, after, worldPosition,
                    a, b, true, out Vector3d measured))
            {
                if (!((measured - expected).magnitude <= limit))
                {
                    reason = refused;
                    return PairCurve.Line;
                }
                hasEvidence = true;
            }
            if (index + 2 < samples.Count && TryMeasureAcceleration(samples[index + 2], before, after,
                    worldPosition, a, b, false, out measured))
            {
                if (!((measured - expected).magnitude <= limit))
                {
                    reason = refused;
                    return PairCurve.Line;
                }
                hasEvidence = true;
            }
            reason = !hasEvidence ? "no-neighbour-sample"
                : scope.Curve == PairCurve.Thrust ? "thrust" : "coast";
            return hasEvidence ? scope.Curve : PairCurve.Line;
        }

        /// <summary>
        /// The acceleration, over the surface, that bends a pair on <paramref name="curve"/>:
        /// gravity for a coast, the recorded velocity change over the pair for a burn. Pure.
        /// </summary>
        private static bool TryPairAcceleration(PairCurve curve, Vector3d posBefore, Vector3d posAfter,
            Vector3 velocityBefore, Vector3 velocityAfter, double dt, in CoastArcBody body,
            out Vector3d acceleration, out string reason)
        {
            reason = null;
            if (curve == PairCurve.Coast)
            {
                acceleration = Acceleration(body, (posBefore + posAfter) * 0.5, (posAfter - posBefore) / dt);
                return true;
            }
            acceleration = Vector3d.zero;
            if (curve != PairCurve.Thrust
                || !ThrustCurve.TryVelocityChange(posBefore, posAfter, velocityBefore, velocityAfter, dt, body,
                    out Vector3d change, out reason))
                return false;
            acceleration = change / dt;
            return true;
        }

        /// <summary>
        /// The point of <paramref name="curve"/> through two world positions at fraction
        /// <paramref name="t"/>. The recorded velocities are read for a burn only. False keeps the
        /// caller's straight line. Pure.
        /// </summary>
        internal static bool TryEvaluate(PairCurve curve, Vector3d posBefore, Vector3d posAfter,
            Vector3 velocityBefore, Vector3 velocityAfter, double dt, float t, in CoastArcBody body,
            out Vector3d position)
        {
            position = Vector3d.zero;
            if (curve == PairCurve.Line || !(dt > 1e-6)
                || !TryPairAcceleration(curve, posBefore, posAfter, velocityBefore, velocityAfter, dt, body,
                    out Vector3d acceleration, out _))
                return false;
            Vector3d chordVelocity = (posAfter - posBefore) / dt;
            Vector3d halfKick = acceleration * (0.5 * dt);
            // The bow of the Hermite built from these two velocities is 4 t (1 - t) of the dip,
            // so a deviation over the dip can only be a broken input.
            double dip = halfKick.magnitude * dt * 0.25;
            return TrajectoryMath.TryInterpolateWorldHermite(
                posBefore,
                (Vector3)(chordVelocity - halfKick),
                posAfter,
                (Vector3)(chordVelocity + halfKick),
                dt, t, dip * 1.01 + 0.001,
                out position, out _, out _);
        }

        private static bool TryMeasureAcceleration(TrajectoryPoint neighbour, TrajectoryPoint before,
            TrajectoryPoint after, Func<TrajectoryPoint, Vector3d> worldPosition,
            Vector3d a, Vector3d b, bool neighbourIsEarlier, out Vector3d measured)
        {
            measured = Vector3d.zero;
            double pairGap = after.ut - before.ut;
            double neighbourGap = neighbourIsEarlier ? before.ut - neighbour.ut : neighbour.ut - after.ut;
            if (!(neighbourGap > MinNeighbourGapSeconds)
                || !(pairGap > MinNeighbourGapSeconds)
                || !string.Equals(neighbour.bodyName, before.bodyName, StringComparison.Ordinal))
                return false;
            Vector3d n = worldPosition(neighbour);
            Vector3d pairVelocity = (b - a) / pairGap;
            Vector3d velocityStep = neighbourIsEarlier
                ? pairVelocity - (a - n) / neighbourGap
                : (n - b) / neighbourGap - pairVelocity;
            measured = velocityStep * (2.0 / (pairGap + neighbourGap));
            return true;
        }

        // The index of before in samples when after is the next one there, else -1.
        private static int FindPairIndex(List<TrajectoryPoint> samples, int hint, TrajectoryPoint before,
            TrajectoryPoint after)
        {
            if (IsPairAt(samples, hint, before, after))
                return hint;
            // The last sample at or before before.ut that has a successor.
            int low = 0;
            int high = samples.Count - 2;
            int found = -1;
            while (low <= high)
            {
                int mid = (low + high) / 2;
                if (samples[mid].ut <= before.ut)
                {
                    found = mid;
                    low = mid + 1;
                }
                else
                {
                    high = mid - 1;
                }
            }
            return IsPairAt(samples, found, before, after) ? found : -1;
        }

        private static bool IsPairAt(List<TrajectoryPoint> samples, int index, TrajectoryPoint before,
            TrajectoryPoint after)
        {
            return index >= 0 && index < samples.Count - 1
                && IsSameSample(samples[index], before) && IsSameSample(samples[index + 1], after);
        }

        // Coordinates too, not only the time: an anchor-local offset can share a sample's UT.
        private static bool IsSameSample(TrajectoryPoint sample, TrajectoryPoint point)
        {
            return sample.ut == point.ut && sample.latitude == point.latitude
                && sample.longitude == point.longitude && sample.altitude == point.altitude;
        }
    }
}
