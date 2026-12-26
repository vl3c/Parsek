using System;
using UnityEngine;

namespace Parsek
{
    public partial class ParsekFlight
    {
        /// <summary>
        /// Pure decision: should the controlled-child loop in
        /// <see cref="ProcessBreakupEvent"/> skip creating a recording for a
        /// breakup child whose live <see cref="Vessel"/> is already gone?
        /// Such a child cannot be sampled or controlled after the coalescer
        /// window; even with a pre-captured snapshot it becomes a destroyed
        /// 1-point "Unknown" 0s row. The parent recording's BREAKUP branch
        /// point already records the split.
        /// </summary>
        internal static bool ShouldSkipDeadOnArrivalControlledChild(
            bool childVesselIsAlive,
            bool hasPreCapturedSnapshot)
        {
            // Kept in the signature for call-site/test forensics: the 2026-04-26
            // repro proved that snapshot presence does not make a destroyed live
            // vessel a useful controlled continuation.
            _ = hasPreCapturedSnapshot;
            return !childVesselIsAlive;
        }

        internal static string BuildDeadOnArrivalControlledChildSkipLog(
            uint pid,
            bool hasPreCapturedSnapshot)
        {
            return $"ProcessBreakupEvent: skipping dead-on-arrival controlled child " +
                $"pid={pid} (vessel destroyed before window expired, preCapturedSnapshot={hasPreCapturedSnapshot}) — " +
                "would produce an 'Unknown' 0s row with no playback value";
        }

        // The captured seed is the child at the split; the live root is read when the coalescer
        // window closes, 0.5 s later. The distance between them is mostly that half second of
        // flight (1118 m at 2.2 km/s), so only what is left after carrying the seed on by its own
        // velocity says whether the seed belongs to this child. 50 m leaves room for thrust, air
        // and gravity over the window.
        internal const double ControlledChildLiveSeedResidualToleranceMeters = 50.0;
        internal const double MaxBreakupSeedPropagationDeltaSeconds = DebrisRelativePlaybackPolicy.SplitSampleMaxGapSeconds;
        // Production anchor lookup has a wider 1.0s search window, but authoring
        // child seed flags must stay at physics-clock equality so later coalescer
        // samples are not marked as structural-event snapshots.
        internal const double StructuralEventChildSeedUTToleranceSeconds = 1e-6;

        internal static bool ShouldFlagStructuralEventChildSeed(
            TrajectoryPoint point,
            double eventUT,
            double toleranceSeconds = StructuralEventChildSeedUTToleranceSeconds)
        {
            if (!IsFinite(point.ut) || !IsFinite(eventUT))
                return false;

            double tolerance = Math.Max(0.0, toleranceSeconds);
            return Math.Abs(point.ut - eventUT) <= tolerance;
        }

        internal static TrajectoryPoint ApplyStructuralEventFlagToChildSeed(
            TrajectoryPoint point,
            double eventUT,
            double toleranceSeconds = StructuralEventChildSeedUTToleranceSeconds)
        {
            return ShouldFlagStructuralEventChildSeed(point, eventUT, toleranceSeconds)
                ? FlightRecorder.ApplyStructuralEventFlag(point)
                : point;
        }

        internal static TrajectoryPoint? ApplyStructuralEventFlagToChildSeed(
            TrajectoryPoint? point,
            double eventUT,
            double toleranceSeconds = StructuralEventChildSeedUTToleranceSeconds)
        {
            if (!point.HasValue)
                return null;

            return ApplyStructuralEventFlagToChildSeed(point.Value, eventUT, toleranceSeconds);
        }

        internal static bool ShouldPreferLiveBreakupChildSeed(
            bool childHasController,
            bool liveVesselAvailable,
            bool capturedSeedAvailable,
            double seedLiveRootDistanceMeters,
            double propagatedSeedLiveRootResidualMeters,
            double toleranceMeters = ControlledChildLiveSeedResidualToleranceMeters)
        {
            // Debris seeds remain excluded in this PR: the controlled child is the
            // user-visible Re-Fly stage, while debris needs a separate threshold policy.
            if (!childHasController || !liveVesselAvailable || !capturedSeedAvailable)
                return false;

            double threshold = Math.Max(0.0, toleranceMeters);
            // A live sample starts the recording half a second after the split, with nothing
            // before it: it replaces the seed only when the seed is proven wrong.
            if (IsFinite(propagatedSeedLiveRootResidualMeters))
                return propagatedSeedLiveRootResidualMeters > threshold;
            return IsFinite(seedLiveRootDistanceMeters) && seedLiveRootDistanceMeters > threshold;
        }

        internal static double ComputeBreakupSeedPropagatedResidualMeters(
            Vector3d seedWorld,
            Vector3 seedVelocity,
            double seedUT,
            Vector3d liveRootWorld,
            double liveUT,
            double maxPropagationDeltaSeconds = MaxBreakupSeedPropagationDeltaSeconds)
        {
            double dt = liveUT - seedUT;
            if (!IsFinite(dt) || dt < 0 || dt > maxPropagationDeltaSeconds)
                return double.NaN;

            Vector3d velocity = new Vector3d(seedVelocity.x, seedVelocity.y, seedVelocity.z);
            Vector3d propagatedSeedWorld = seedWorld + velocity * dt;
            return (propagatedSeedWorld - liveRootWorld).magnitude;
        }

        /// <summary>
        /// The residual of a seed whose world position was read from its body-fixed latitude and
        /// longitude at <paramref name="liveUT"/>. A sample's velocity is relative to the turning
        /// ground while the scene turns with the body, and inertial otherwise; an inertial one
        /// must first lose the ground's own velocity there (<paramref name="groundVelocity"/>,
        /// stock <c>getRFrmVel</c>), which round the Sun is hundreds of km/s. The sample does not
        /// say which it is, so the smaller residual of the two counts.
        /// </summary>
        internal static double ComputeBodyFixedBreakupSeedResidualMeters(
            Vector3d seedWorld,
            Vector3 seedVelocity,
            Vector3d groundVelocity,
            double seedUT,
            Vector3d liveRootWorld,
            double liveUT)
        {
            double asGroundRelative = ComputeBreakupSeedPropagatedResidualMeters(
                seedWorld, seedVelocity, seedUT, liveRootWorld, liveUT);
            if (!IsFinite(asGroundRelative) || !IsFinite(groundVelocity.sqrMagnitude))
                return asGroundRelative;
            double asInertial = ComputeBreakupSeedPropagatedResidualMeters(
                seedWorld - groundVelocity * (liveUT - seedUT), seedVelocity, seedUT, liveRootWorld, liveUT);
            return Math.Min(asGroundRelative, asInertial);
        }
    }
}
