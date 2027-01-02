using System;
using System.Globalization;
using System.Runtime.CompilerServices;
using KSP.UI.Screens;

namespace Parsek
{
    /// <summary>
    /// Gives a ship that comes back while the player stands at the Space Center its stock marker.
    /// Stock builds the markers once, 15 frames after the scene opens
    /// (<c>KSCVesselMarkers.Awake</c>), and again when a vessel is destroyed or recovered or a
    /// building screen closes, never when one is added, because stock adds none there. A ship put
    /// back at its flight's end had no marker, so no Fly and no Recover, until the player left and
    /// came back.
    ///
    /// <para>The refresh is stock's own <c>RefreshMarkers</c>. It waits for the first build (which
    /// clears nothing, so an earlier refresh would double every marker) and for a building screen
    /// to close: stock takes the markers away while one is open, and the Astronaut Complex adds
    /// them on its way out without clearing.</para>
    /// </summary>
    internal sealed class KscMarkerRefresh
    {
        /// <summary>Stock's first build comes 15 frames after the markers' host wakes.</summary>
        internal const int FirstBuildFrames = 20;

        private bool stale;
        private int framesSinceHost;
        private bool launchScreen, rnd, astronauts, missionControl, administration;

        /// <summary>A stock building screen stands over the Space Center.</summary>
        internal bool BuildingScreenOpen => launchScreen || rnd || astronauts || missionControl || administration;

        /// <summary>Whether stock's markers are built again this frame.</summary>
        internal static bool ShouldRefresh(bool stale, int framesSinceHost, bool screenOpen)
        {
            return stale && !screenOpen && framesSinceHost > FirstBuildFrames;
        }

        [MethodImpl(MethodImplOptions.NoInlining)]
        internal void Subscribe()
        {
            GameEvents.onVesselCreate.Add(OnVesselCreate);
            GameEvents.onGUILaunchScreenSpawn.Add(OnLaunchScreenOpen);
            GameEvents.onGUILaunchScreenDespawn.Add(OnLaunchScreenClose);
            GameEvents.onGUIRnDComplexSpawn.Add(OnRnDOpen);
            GameEvents.onGUIRnDComplexDespawn.Add(OnRnDClose);
            GameEvents.onGUIAstronautComplexSpawn.Add(OnAstronautsOpen);
            GameEvents.onGUIAstronautComplexDespawn.Add(OnAstronautsClose);
            GameEvents.onGUIMissionControlSpawn.Add(OnMissionControlOpen);
            GameEvents.onGUIMissionControlDespawn.Add(OnMissionControlClose);
            GameEvents.onGUIAdministrationFacilitySpawn.Add(OnAdministrationOpen);
            GameEvents.onGUIAdministrationFacilityDespawn.Add(OnAdministrationClose);
        }

        [MethodImpl(MethodImplOptions.NoInlining)]
        internal void Unsubscribe()
        {
            GameEvents.onVesselCreate.Remove(OnVesselCreate);
            GameEvents.onGUILaunchScreenSpawn.Remove(OnLaunchScreenOpen);
            GameEvents.onGUILaunchScreenDespawn.Remove(OnLaunchScreenClose);
            GameEvents.onGUIRnDComplexSpawn.Remove(OnRnDOpen);
            GameEvents.onGUIRnDComplexDespawn.Remove(OnRnDClose);
            GameEvents.onGUIAstronautComplexSpawn.Remove(OnAstronautsOpen);
            GameEvents.onGUIAstronautComplexDespawn.Remove(OnAstronautsClose);
            GameEvents.onGUIMissionControlSpawn.Remove(OnMissionControlOpen);
            GameEvents.onGUIMissionControlDespawn.Remove(OnMissionControlClose);
            GameEvents.onGUIAdministrationFacilitySpawn.Remove(OnAdministrationOpen);
            GameEvents.onGUIAdministrationFacilityDespawn.Remove(OnAdministrationClose);
        }

        private void OnVesselCreate(Vessel v) => stale = true;
        private void OnLaunchScreenOpen(GameEvents.VesselSpawnInfo info) => launchScreen = true;
        private void OnLaunchScreenClose() => launchScreen = false;
        private void OnRnDOpen() => rnd = true;
        private void OnRnDClose() => rnd = false;
        private void OnAstronautsOpen() => astronauts = true;
        private void OnAstronautsClose() => astronauts = false;
        private void OnMissionControlOpen() => missionControl = true;
        private void OnMissionControlClose() => missionControl = false;
        internal void OnAdministrationOpen() => administration = true;
        internal void OnAdministrationClose() => administration = false;

        /// <summary>Once per Space Center frame. Any number of ships added since the last refresh
        /// cost one.</summary>
        internal void Tick()
        {
            if (framesSinceHost <= FirstBuildFrames)
            {
                if (HostUp())
                    framesSinceHost++;
                return;
            }
            if (!ShouldRefresh(stale, framesSinceHost, BuildingScreenOpen))
                return;
            stale = false;
            try
            {
                bool done = RefreshCore();
                ParsekLog.Verbose("KSC", string.Format(CultureInfo.InvariantCulture,
                    "Vessel markers built again after a vessel was added: done={0}", done));
            }
            catch (Exception ex)
            {
                ParsekLog.Warn("KSC", string.Format(CultureInfo.InvariantCulture,
                    "Vessel markers not built again: {0}: {1}", ex.GetType().Name, ex.Message));
            }
        }

        [MethodImpl(MethodImplOptions.NoInlining)]
        private static bool HostUp() => KSCVesselMarkers.fetch != null;

        [MethodImpl(MethodImplOptions.NoInlining)]
        private static bool RefreshCore()
        {
            if (KSCVesselMarkers.fetch == null)
                return false;
            KSCVesselMarkers.fetch.RefreshMarkers();
            return true;
        }
    }
}
