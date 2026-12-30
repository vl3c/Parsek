using System;
using System.Globalization;

namespace Parsek
{
    public partial class FlightRecorder
    {
        private int movedOrbitCheckFrame;

        /// <summary>
        /// The flown ship's half of <see cref="MovedOrbit"/>: while it coasts on rails, cuts the
        /// open orbit segment when its live orbit is no longer the recorded one, and goes on with
        /// the new orbit. Another body is the sphere change's own path
        /// (<see cref="OnVesselSOIChanged"/>).
        /// </summary>
        private void RecaptureMovedOnRailsOrbit(Vessel v)
        {
            if (++movedOrbitCheckFrame < MovedOrbit.CheckFrames)
                return;
            movedOrbitCheckFrame = 0;
            if (v == null || v.persistentId != RecordingVesselId || !v.packed
                || v.orbitDriver == null || v.orbit == null || v.LandedOrSplashed || v.mainBody == null)
                return;
            double ut = Planetarium.GetUniversalTime();
            OrbitSegment live = CreateOrbitSegmentFromVessel(v, ut);
            if (!string.Equals(currentOrbitSegment.bodyName, live.bodyName, StringComparison.Ordinal)
                || !MovedOrbit.WasMoved(currentOrbitSegment, live, v.mainBody.gravParameter, ut, out double missMeters))
                return;
            if (TrajectoryMath.IsSpinning(currentOrbitSegment))
                StampVesselOrbitalFrameRotation(ref live, v);
            SegmentEnvironment env = environmentHysteresis != null
                ? environmentHysteresis.CurrentEnvironment
                : SegmentEnvironment.ExoBallistic;
            ApplyMovedOrbit(live, env, missMeters);
            RefreshFinalizationCache(v, "orbit_moved", force: true);
        }

        /// <summary>
        /// Vessel-free half of <see cref="RecaptureMovedOnRailsOrbit"/>: closes the open segment
        /// and its section at <paramref name="live"/>'s start and opens both again on it. The
        /// attitude is kept as the closed segment tells it, so the replay does not turn at the
        /// cut; a spinning ship's is decoded from its segment's start, so the caller stamps it
        /// anew and only the spin is kept.
        /// </summary>
        internal void ApplyMovedOrbit(OrbitSegment live, SegmentEnvironment env, double missMeters)
        {
            OrbitSegment closed = currentOrbitSegment;
            double ut = live.startUT;
            if (!(ut > closed.startUT))
                return;
            if (!TrajectoryMath.IsSpinning(closed))
                live.orbitalFrameRotation = closed.orbitalFrameRotation;
            live.angularVelocity = closed.angularVelocity;

            closed.endUT = ut;
            OrbitSegments.Add(closed);
            AddOrbitSegmentToCurrentTrackSection(closed);
            currentOrbitSegment = live;
            CloseCurrentTrackSection(ut);
            StartNewTrackSection(env, ReferenceFrame.OrbitalCheckpoint, ut, TrackSectionSource.Checkpoint);
            ParsekLog.Info("Recorder",
                "Orbit changed on rails, not by stock: segment cut, pid="
                + RecordingVesselId.ToString(CultureInfo.InvariantCulture)
                + " body=" + (live.bodyName ?? "(null)")
                + " sma=" + closed.semiMajorAxis.ToString("F1", CultureInfo.InvariantCulture)
                + "->" + live.semiMajorAxis.ToString("F1", CultureInfo.InvariantCulture)
                + " missM=" + missMeters.ToString("F0", CultureInfo.InvariantCulture)
                + " UT=" + ut.ToString("F2", CultureInfo.InvariantCulture));
        }
    }
}
