using System;
using System.Collections.Generic;
using System.Globalization;

namespace Parsek
{
    internal partial class BackgroundRecorder
    {
        /// <summary>
        /// A coasting background ship keeps the orbit it had when its segment opened, and stock
        /// changes an on-rails orbit only at a sphere change (`OrbitDriver.UpdateOrbit` in mode
        /// UPDATE moves the ship along unchanged elements). A mod can still give it another one
        /// (todo UNFOCUSED-SHIP-MOVED-KEEPS-ITS-OLD-ORBIT), with no event to hear, so the live
        /// orbit is compared with the open segment's once per this many frames.
        /// </summary>
        internal const int MovedOrbitCheckFrames = 30;

        /// <summary>How far the two orbits may put the ship apart, now or a quarter turn on,
        /// before the segment is cut: a mod that lowers an orbit little by little then writes one
        /// segment per step of this size, not one per look.</summary>
        internal const double MovedOrbitToleranceMeters = 100.0;

        private int movedOrbitCheckFrame;
        private List<uint> movedOrbitPids;

        /// <summary>Cuts the open orbit segment of every on-rails ship whose live orbit is no
        /// longer the recorded one, and goes on with the new orbit.</summary>
        private void RecaptureMovedOnRailsOrbits(double currentUT)
        {
            if (++movedOrbitCheckFrame < MovedOrbitCheckFrames)
                return;
            movedOrbitCheckFrame = 0;

            movedOrbitPids?.Clear();
            foreach (KeyValuePair<uint, BackgroundOnRailsState> kvp in onRailsStates)
            {
                BackgroundOnRailsState state = kvp.Value;
                if (!state.hasOpenOrbitSegment || IsBackgroundRecordingDestroyed(state.recordingId))
                    continue;
                Vessel v = vesselFinderOverride != null
                    ? vesselFinderOverride(kvp.Key)
                    : FlightRecorder.FindVesselByPid(kvp.Key);
                if (v == null || v.orbitDriver == null || v.orbit == null || v.LandedOrSplashed
                    || v.mainBody == null)
                    continue;
                OrbitSegment live = CreateOrbitSegmentFromVessel(v, currentUT, "Unknown");
                if (!OrbitWasMoved(state.currentOrbitSegment, live, v.mainBody.gravParameter,
                        currentUT, out double missMeters))
                    continue;
                (movedOrbitPids ?? (movedOrbitPids = new List<uint>())).Add(kvp.Key);
                ParsekLog.Info("BgRecorder",
                    "Orbit changed on rails, not by stock: pid="
                    + kvp.Key.ToString(CultureInfo.InvariantCulture)
                    + " rec=" + state.recordingId
                    + " body=" + state.currentOrbitSegment.bodyName + "->" + live.bodyName
                    + " sma=" + state.currentOrbitSegment.semiMajorAxis.ToString("F1", CultureInfo.InvariantCulture)
                    + "->" + live.semiMajorAxis.ToString("F1", CultureInfo.InvariantCulture)
                    + " missM=" + missMeters.ToString("F0", CultureInfo.InvariantCulture)
                    + " UT=" + currentUT.ToString("F2", CultureInfo.InvariantCulture));
            }

            for (int i = 0; movedOrbitPids != null && i < movedOrbitPids.Count; i++)
            {
                RecaptureOnRailsOrbit(movedOrbitPids[i], currentUT, vesselFinderOverride, "Moved ship");
                RefreshOnRailsFinalizationCache(
                    onRailsStates[movedOrbitPids[i]], currentUT, "background_orbit_moved", force: true);
            }
        }

        /// <summary>
        /// Pure: true when <paramref name="live"/> is another orbit than <paramref name="recorded"/>.
        /// An untouched on-rails orbit has the same elements to the last bit. Otherwise the two
        /// places are compared, not the elements (a mod that rewrites a near-circular orbit turns
        /// its periapsis at will), now and a quarter turn on, which sees a changed speed too.
        /// </summary>
        internal static bool OrbitWasMoved(
            OrbitSegment recorded, OrbitSegment live, double gravParameter, double ut, out double missMeters)
        {
            missMeters = 0.0;
            if (!string.Equals(recorded.bodyName, live.bodyName, StringComparison.Ordinal))
            {
                missMeters = double.PositiveInfinity;
                return true;
            }
            if (recorded.semiMajorAxis == live.semiMajorAxis
                && recorded.eccentricity == live.eccentricity
                && recorded.inclination == live.inclination
                && recorded.longitudeOfAscendingNode == live.longitudeOfAscendingNode
                && recorded.argumentOfPeriapsis == live.argumentOfPeriapsis
                && recorded.meanAnomalyAtEpoch == live.meanAnomalyAtEpoch
                && recorded.epoch == live.epoch)
                return false;
            if (!BallisticExtrapolator.TwoBodyOrbit.TryCreateFromSegmentStoredFrame(
                    recorded, gravParameter, out BallisticExtrapolator.TwoBodyOrbit before)
                || !BallisticExtrapolator.TwoBodyOrbit.TryCreateFromSegmentStoredFrame(
                    live, gravParameter, out BallisticExtrapolator.TwoBodyOrbit after))
                return false;
            double quarterTurn = 0.5 * Math.PI
                * Math.Sqrt(Math.Pow(Math.Abs(live.semiMajorAxis), 3.0) / gravParameter);
            missMeters = Math.Max(
                (before.GetPositionAtUT(ut) - after.GetPositionAtUT(ut)).magnitude,
                (before.GetPositionAtUT(ut + quarterTurn) - after.GetPositionAtUT(ut + quarterTurn)).magnitude);
            return missMeters > MovedOrbitToleranceMeters && !double.IsInfinity(missMeters);
        }
    }
}
