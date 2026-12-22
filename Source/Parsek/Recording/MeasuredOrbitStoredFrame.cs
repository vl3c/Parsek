using System;

namespace Parsek
{
    // The measured orbit's full element set, for one reader: the map's stay ellipse
    // (design-map-lines-by-section.md 3.5, todo MAP-STAY-ELLIPSE-FROM-MEASURED-ORBIT). Kept out of
    // MeasuredOrbit so that class's constants stay the ones split rule version 4 froze
    // (SplitRuleV4.MeasuredCopy, pinned constant for constant).
    //
    // Pure: no Unity scene state, no KSP live state, no logging.
    internal static class MeasuredOrbitStoredFrame
    {
        // Refusal reasons (stable strings: the caller logs them, tests pin them).
        internal const string RefuseNoState = "no-state";
        internal const string RefuseInitialRotationUnknown = "initial-rotation-unknown";
        internal const string RefuseRoundTrip = "round-trip";

        /// <summary>The lowered orbit's position at the state's UT must land on the state turned
        /// by the initial rotation within this fraction of the radius.</summary>
        internal const double RoundTripRelTolerance = 1e-6;

        /// <summary>
        /// The full orbit of a measurement as a stored-frame <see cref="OrbitSegment"/>
        /// (design-map-lines-by-section.md 3.5, todo MAP-STAY-ELLIPSE-FROM-MEASURED-ORBIT): the
        /// classical elements of the Lambert state (node from the angular momentum, argument of
        /// periapsis from the eccentricity vector, mean anomaly at <see cref="MeasuredOrbit.Elements.StateUT"/>,
        /// which is the epoch), with the body's initial rotation added back to the node, since the
        /// measurement frame drops it (<see cref="MeasuredOrbit.ToInertial"/>). The result is in the frame of
        /// <c>TwoBodyOrbit.TryCreateFromSegmentStoredFrame</c>, where a point's longitude is its
        /// body-fixed longitude plus <c>initialRotation + 360 ut / rotationPeriod</c>, so a stored
        /// conic read through this path lands on its own elements. KSP-native units: degrees for
        /// inclination, node and argument of periapsis, radians for the mean anomaly. Spans the
        /// pair (<see cref="MeasuredOrbit.Elements.StartUT"/> to <see cref="MeasuredOrbit.Elements.EndUT"/>). Checked by a round
        /// trip: the segment's stored-frame position at the epoch must be the state turned by the
        /// initial rotation (<see cref="RoundTripRelTolerance"/>), which refuses an element set too
        /// ill-conditioned to give its own state back (a state within about 1e-8 of escape
        /// speed).
        /// Pure.
        /// </summary>
        internal static bool TryToStoredFrameSegment(
            MeasuredOrbit.Elements m, string bodyName, double gravParameter, double initialRotationDeg,
            out OrbitSegment segment, out string refusal)
        {
            segment = default(OrbitSegment);
            refusal = null;
            if (!m.HasState || !IsFinite(m.StateUT))
            {
                refusal = RefuseNoState;
                return false;
            }
            if (!IsFinite(initialRotationDeg))
            {
                refusal = RefuseInitialRotationUnknown;
                return false;
            }
            if (!IsFinite(gravParameter) || gravParameter <= 0.0)
            {
                refusal = MeasuredOrbit.RefuseBodyUnknown;
                return false;
            }
            if (!BallisticExtrapolator.TwoBodyOrbit.TryCreate(
                    m.StatePosition, m.StateVelocity, gravParameter, m.StateUT,
                    out BallisticExtrapolator.TwoBodyOrbit orbit))
            {
                refusal = MeasuredOrbit.RefuseNotFinite;
                return false;
            }
            const double RadToDeg = 180.0 / Math.PI;
            segment = new OrbitSegment
            {
                bodyName = bodyName,
                startUT = m.StartUT,
                endUT = m.EndUT,
                semiMajorAxis = orbit.SemiMajorAxis,
                eccentricity = orbit.Eccentricity,
                inclination = orbit.Inclination * RadToDeg,
                longitudeOfAscendingNode = WrapDegrees360(orbit.LongitudeOfAscendingNode * RadToDeg + initialRotationDeg),
                argumentOfPeriapsis = orbit.ArgumentOfPeriapsis * RadToDeg,
                meanAnomalyAtEpoch = orbit.MeanAnomalyAtEpoch,
                epoch = m.StateUT,
            };
            if (!BallisticExtrapolator.TwoBodyOrbit.TryCreateFromSegmentStoredFrame(
                    segment, gravParameter, out BallisticExtrapolator.TwoBodyOrbit stored))
            {
                segment = default(OrbitSegment);
                refusal = MeasuredOrbit.RefuseNotFinite;
                return false;
            }
            Vector3d expected = RotateAboutPolarAxis(m.StatePosition, initialRotationDeg);
            Vector3d got = stored.GetPositionAtUT(m.StateUT);
            double miss = (got - expected).magnitude;
            if (!(miss <= RoundTripRelTolerance * expected.magnitude))
            {
                segment = default(OrbitSegment);
                refusal = RefuseRoundTrip;
                return false;
            }
            return true;
        }

        /// <summary>A vector turned about the z (polar) axis by <paramref name="degrees"/>,
        /// counter-clockwise seen from +z (the sense longitude grows in). Pure.</summary>
        internal static Vector3d RotateAboutPolarAxis(Vector3d v, double degrees)
        {
            double a = degrees * (Math.PI / 180.0);
            double c = Math.Cos(a), s = Math.Sin(a);
            return new Vector3d(c * v.x - s * v.y, s * v.x + c * v.y, v.z);
        }

        private static double WrapDegrees360(double deg)
        {
            double w = deg % 360.0;
            return w < 0.0 ? w + 360.0 : w;
        }

        private static bool IsFinite(double v) => !double.IsNaN(v) && !double.IsInfinity(v);
    }
}
