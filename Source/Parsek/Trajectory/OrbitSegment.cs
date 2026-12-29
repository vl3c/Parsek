using UnityEngine;

namespace Parsek
{
    /// <summary>
    /// A segment of on-rails (Keplerian) orbit captured during recording.
    /// Replaces thousands of sampled TrajectoryPoints with ~8 orbital parameters.
    /// </summary>
    public struct OrbitSegment
    {
        public double startUT, endUT;

        /// <summary>
        /// UNIT CONTRACT (all producers and consumers): the angular elements use
        /// KSP's native Orbit units - <c>inclination</c>, <c>longitudeOfAscendingNode</c>
        /// and <c>argumentOfPeriapsis</c> are DEGREES, <c>meanAnomalyAtEpoch</c> is
        /// RADIANS, <c>epoch</c> is UT seconds. This matches
        /// <c>new Orbit(inc, e, sma, lan, argPe, mEp, epoch, body)</c>, so a segment's
        /// fields feed that constructor verbatim. Consumers with radians-internal math
        /// (BallisticExtrapolator.TwoBodyOrbit, GhostExtender.PropagateOrbital) convert
        /// at their own boundary.
        /// </summary>
        public double inclination, eccentricity, semiMajorAxis;
        public double longitudeOfAscendingNode, argumentOfPeriapsis;
        public double meanAnomalyAtEpoch, epoch;
        public string bodyName;
        public bool isPredicted;

        /// <summary>
        /// On an arc aimed for one launch of a loop: the live clock less the recorded one, in seconds. A cut or a wait
        /// of the loop clock in the arc leaves two halves of one orbit with another value each, so readers that join
        /// equal orbits must keep them apart. 0 on every recorded orbit; never saved.
        /// </summary>
        internal double aimedClockSeconds;

        /// <summary>
        /// A coast to or from a moon's edge, or after laps left out, aimed for a launch of a loop: its shape is not the recorded one, so no
        /// recorded sample stands in for it on the map. False on every recorded orbit; never saved.
        /// </summary>
        internal bool isAimedCoast;

        /// <summary>
        /// Vessel rotation relative to the orbital velocity frame; identity = prograde.
        /// Default (0,0,0,0) = no data (old recordings).
        /// </summary>
        public Quaternion orbitalFrameRotation;

        /// <summary>
        /// Angular velocity at the on-rails boundary (rad/s), in the VESSEL transform's local
        /// axes (the frame the spin-forward decode reads: boundaryWorldRot * angularVelocity).
        /// Recorded as Inverse(v.transform.rotation) * (v.ReferenceTransform.rotation *
        /// v.angularVelocity), because KSP's Vessel.angularVelocity is local to the control
        /// reference transform (TrajectoryMath.ComputeSpinAngularVelocityVesselLocal).
        /// Default (0,0,0) = not spinning / no PersistentRotation at recording time.
        /// </summary>
        public Vector3 angularVelocity;

        public override string ToString()
        {
            var s = $"UT={startUT:F1}-{endUT:F1} body={bodyName ?? "?"} inc={inclination:F2} " +
                    $"ecc={eccentricity:F4} sma={semiMajorAxis:F1}";

            // Append orbital-frame rotation when any component is non-zero (not the default sentinel)
            if (orbitalFrameRotation.x != 0f || orbitalFrameRotation.y != 0f
                || orbitalFrameRotation.z != 0f || orbitalFrameRotation.w != 0f)
            {
                s += $" ofrRot={orbitalFrameRotation}";
            }

            // Append angular velocity when non-zero
            if (angularVelocity.sqrMagnitude > 0f)
            {
                s += $" angVel={angularVelocity}";
            }

            if (isPredicted)
            {
                s += " predicted=true";
            }

            return s;
        }
    }
}
