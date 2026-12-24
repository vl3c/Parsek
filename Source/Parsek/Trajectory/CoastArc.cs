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

    /// <summary>
    /// What bends the path between two samples. The default is a coast: gravity, read at the pair.
    /// Under thrust it is half the velocity change the two samples recorded, held in axes that turn
    /// with the body (<see cref="CoastArc.TryReadBurnKick"/>), so a loop that turns the pair about
    /// the pole turns it along.
    /// </summary>
    internal readonly struct CoastArcKick
    {
        internal readonly bool FromVelocities;
        internal readonly Vector3d HalfVelocityChange;

        internal CoastArcKick(Vector3d halfVelocityChange)
        {
            FromVelocities = true;
            HalfVelocityChange = halfVelocityChange;
        }
    }

    /// <summary>
    /// The samples of one recorded section that may be drawn on their curve: an ExoBallistic or
    /// ExoPropulsive section's own body-fixed samples. The default value allows nothing, so a caller
    /// that does not name a section keeps the straight line between samples.
    /// </summary>
    internal readonly struct CoastArcScope
    {
        // The section's own body-fixed samples. The pair and its neighbours are read here, never
        // from the list a caller interpolates: a flat point list can hold another section's
        // anchor-local metres at this section's first or last UT.
        internal readonly List<TrajectoryPoint> Samples;
        /// <summary>The section burns: its pairs bend by their recorded velocities, not by gravity.</summary>
        internal readonly bool Burns;

        private CoastArcScope(List<TrajectoryPoint> samples, bool burns)
        {
            Samples = samples;
            Burns = burns;
        }

        internal bool HasCurve => Samples != null;

        internal static CoastArcScope ForSection(TrackSection section)
        {
            bool burns = section.environment == SegmentEnvironment.ExoPropulsive;
            if (!burns && section.environment != SegmentEnvironment.ExoBallistic)
                return default(CoastArcScope);
            // A RELATIVE section's frames are anchor-local metres; only its body-fixed shadow
            // is a path around the body.
            List<TrajectoryPoint> own =
                section.referenceFrame == ReferenceFrame.Absolute ? section.frames
                : section.referenceFrame == ReferenceFrame.Relative ? section.bodyFixedFrames
                : null;
            return own == null || own.Count < (burns ? 2 : 3)
                ? default(CoastArcScope)
                : new CoastArcScope(own, burns);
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
    /// Under thrust gravity does not say how the path bends, and only the change between the two
    /// recorded velocities does; they are turned into today's axes first, by the pair's own
    /// positions (<see cref="TryReadBurnKick"/>).
    /// Both ends of the pair stay exactly on their samples, so a pair drawn on the arc next to a
    /// pair drawn straight leaves no step.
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
        /// A burning pair is drawn on its curve only when its two recorded velocities, turned into
        /// today's axes, average to the motion between its two positions within this fraction of the
        /// velocity change. An engine that starts or stops inside the pair does not.
        /// </summary>
        internal const double MaxBurnVelocityMismatchFraction = 0.09;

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
        /// Whether the pair (<paramref name="before"/>, <paramref name="after"/>) is drawn on its
        /// arc, and by which <paramref name="kick"/>: in a section that burns, the one its velocities
        /// give (<see cref="TryReadBurnKick"/>). In a coast, two neighbouring samples of <paramref name="scope"/>, one body, a dip of at least
        /// <see cref="MinSagMeters"/>, and the measured acceleration at each end that has a usable
        /// neighbour within <see cref="MaxAccelerationDeviationFraction"/> of gravity (at least one
        /// end must have one). <paramref name="a"/> / <paramref name="b"/> are the two samples'
        /// positions from <paramref name="worldPosition"/>. The answer depends on the samples
        /// alone, so it is the same for every UT inside the pair and for every reader. Pure.
        /// </summary>
        internal static bool IsCurvedPair(
            CoastArcScope scope,
            int indexHint,
            TrajectoryPoint before,
            TrajectoryPoint after,
            Vector3d a,
            Vector3d b,
            in CoastArcBody body,
            Func<TrajectoryPoint, Vector3d> worldPosition,
            out CoastArcKick kick,
            out string reason)
        {
            kick = default(CoastArcKick);
            if (!scope.Contains(before) || !scope.Contains(after))
            {
                reason = "not-a-coast-section";
                return false;
            }
            double dt = after.ut - before.ut;
            if (!(dt > 1e-6) || !string.Equals(before.bodyName, after.bodyName, StringComparison.Ordinal))
            {
                reason = "pair-invalid";
                return false;
            }
            if (scope.Burns)
            {
                if (FindPairIndex(scope.Samples, indexHint, before, after) < 0)
                {
                    reason = "pair-not-in-section";
                    return false;
                }
                return TryReadBurnKick(before.velocity, after.velocity, a, b, dt, body, out kick, out reason);
            }
            Vector3d expected = Acceleration(body, (a + b) * 0.5, (b - a) / dt);
            double expectedMagnitude = expected.magnitude;
            if (!(expectedMagnitude * dt * dt * 0.125 >= MinSagMeters))
            {
                // Also the exit for a NaN anywhere above.
                reason = "dip-below-threshold";
                return false;
            }
            List<TrajectoryPoint> samples = scope.Samples;
            int index = FindPairIndex(samples, indexHint, before, after);
            if (index < 0)
            {
                reason = "pair-not-in-section";
                return false;
            }

            double limit = expectedMagnitude * MaxAccelerationDeviationFraction;
            bool hasEvidence = false;
            if (index > 0 && TryMeasureAcceleration(samples[index - 1], before, after, worldPosition,
                    a, b, true, out Vector3d measured))
            {
                if (!((measured - expected).magnitude <= limit))
                {
                    reason = "acceleration-is-not-gravity";
                    return false;
                }
                hasEvidence = true;
            }
            if (index + 2 < samples.Count && TryMeasureAcceleration(samples[index + 2], before, after,
                    worldPosition, a, b, false, out measured))
            {
                if (!((measured - expected).magnitude <= limit))
                {
                    reason = "acceleration-is-not-gravity";
                    return false;
                }
                hasEvidence = true;
            }
            reason = hasEvidence ? "coast" : "no-neighbour-sample";
            return hasEvidence;
        }

        /// <summary>
        /// Half the velocity change of a burning pair, over the surface and in the pair's own axes
        /// (<see cref="TryGetPairAxes"/>). The recorder stores a velocity over the surface at low
        /// altitude and an inertial one above, in world axes that have since turned about the pole
        /// by an angle nobody stored; both readings are tried, the angle is the one that lays their
        /// average along the motion between the two positions, and the reading that then misses that
        /// motion least counts, when it does within <see cref="MaxBurnVelocityMismatchFraction"/>.
        /// Pure.
        /// </summary>
        internal static bool TryReadBurnKick(Vector3 velocityBefore, Vector3 velocityAfter,
            Vector3d a, Vector3d b, double dt, in CoastArcBody body, out CoastArcKick kick, out string reason)
        {
            kick = default(CoastArcKick);
            Vector3d middle = (a + b) * 0.5 - body.Center;
            if (!TryGetPairAxes(middle, body, out Vector3d outward, out Vector3d pole, out Vector3d east))
            {
                reason = "no-pair-axes";
                return false;
            }
            Vector3d before = new Vector3d(velocityBefore.x, velocityBefore.y, velocityBefore.z);
            Vector3d after = new Vector3d(velocityAfter.x, velocityAfter.y, velocityAfter.z);
            Vector3d chord = (b - a) / dt;
            Vector3d w = body.AngularVelocity;
            Vector3d change = Vector3d.zero;
            double mismatch = double.PositiveInfinity;
            double turnedSpeed = 0.0;
            for (int inertial = 0; inertial < 2; inertial++)
            {
                // Seen from the body, inertial axes turn back by the spin; the average stands midway.
                double halfSpin = inertial == 0 ? 0.0 : w.magnitude * dt * 0.5;
                Vector3d v0 = TurnAboutPole(before, pole, halfSpin);
                Vector3d v1 = TurnAboutPole(after, pole, -halfSpin);
                Vector3d mean = (v0 + v1) * 0.5;
                Vector3d target = inertial == 0 ? chord : chord + Vector3d.Cross(w, middle);
                double turn = Math.Atan2(Vector3d.Dot(target, east), Vector3d.Dot(target, outward))
                    - Math.Atan2(Vector3d.Dot(mean, east), Vector3d.Dot(mean, outward));
                double miss = (TurnAboutPole(mean, pole, turn) - target).magnitude;
                if (!(miss < mismatch))
                    continue;
                mismatch = miss;
                turnedSpeed = (mean - pole * Vector3d.Dot(mean, pole)).magnitude;
                change = TurnAboutPole(v1 - v0, pole, turn);
                if (inertial == 1)
                    change -= Vector3d.Cross(w, b - a);
            }
            double changed = change.magnitude;
            if (!(changed * dt * 0.125 >= MinSagMeters))
            {
                // Also the exit for a missing velocity and for a NaN anywhere above.
                reason = "dip-below-threshold";
                return false;
            }
            // The angle is read off the speed across the pole, which has to carry it.
            if (!(turnedSpeed >= changed))
            {
                reason = "too-slow-to-read-the-turn";
                return false;
            }
            if (!(mismatch <= changed * MaxBurnVelocityMismatchFraction))
            {
                reason = "velocities-do-not-fit-the-positions";
                return false;
            }
            change *= 0.5;
            kick = new CoastArcKick(new Vector3d(
                Vector3d.Dot(change, outward), Vector3d.Dot(change, pole), Vector3d.Dot(change, east)));
            reason = "burn";
            return true;
        }

        // Axes that turn with a pair when the pair is turned about the pole: away from the pole,
        // along it, and the third.
        private static bool TryGetPairAxes(Vector3d fromCenter, in CoastArcBody body,
            out Vector3d outward, out Vector3d pole, out Vector3d east)
        {
            outward = east = Vector3d.zero;
            double spin = body.AngularVelocity.magnitude;
            pole = body.AngularVelocity / spin;
            if (!(spin > 0.0))
                return false;
            outward = fromCenter - pole * Vector3d.Dot(fromCenter, pole);
            double distance = outward.magnitude;
            if (!(distance > fromCenter.magnitude * 1e-3))
                return false;
            outward /= distance;
            east = Vector3d.Cross(pole, outward);
            return true;
        }

        private static Vector3d TurnAboutPole(Vector3d v, Vector3d pole, double angle)
        {
            double cos = Math.Cos(angle);
            return v * cos + Vector3d.Cross(pole, v) * Math.Sin(angle)
                + pole * (Vector3d.Dot(pole, v) * (1.0 - cos));
        }

        /// <summary>
        /// The point of the arc through two world positions at fraction <paramref name="t"/>, bent by
        /// the <paramref name="kick"/> of <see cref="IsCurvedPair"/>. False keeps the caller's straight
        /// line. Pure.
        /// </summary>
        internal static bool TryEvaluate(Vector3d posBefore, Vector3d posAfter, double dt, float t,
            in CoastArcBody body, in CoastArcKick kick, out Vector3d position)
        {
            position = Vector3d.zero;
            if (!(dt > 1e-6))
                return false;
            Vector3d chordVelocity = (posAfter - posBefore) / dt;
            Vector3d halfKick;
            if (!kick.FromVelocities)
                halfKick = Acceleration(body, (posBefore + posAfter) * 0.5, chordVelocity) * (0.5 * dt);
            else if (TryGetPairAxes((posBefore + posAfter) * 0.5 - body.Center, body,
                out Vector3d outward, out Vector3d pole, out Vector3d east))
                halfKick = outward * kick.HalfVelocityChange.x + pole * kick.HalfVelocityChange.y
                    + east * kick.HalfVelocityChange.z;
            else
                return false;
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
