using System;
using System.Collections.Generic;
using System.Globalization;

namespace Parsek
{
    internal partial class BackgroundRecorder
    {
        private int movedOrbitCheckFrame;
        private List<uint> movedOrbitPids;

        /// <summary>Cuts the open orbit segment of every on-rails ship whose live orbit is no
        /// longer the recorded one, and goes on with the new orbit (<see cref="MovedOrbit"/>).</summary>
        private void RecaptureMovedOnRailsOrbits(double currentUT)
        {
            if (++movedOrbitCheckFrame < MovedOrbit.CheckFrames)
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
                if (!MovedOrbit.WasMoved(state.currentOrbitSegment, live, v.mainBody.gravParameter,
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
    }
}
