using System;
using System.Collections.Generic;
using System.Runtime.CompilerServices;

namespace Parsek
{
    /// <summary>
    /// The live half of <see cref="LiveStationIdentity"/> (todo LOOPED-DOCK-LIVE-STATION): the
    /// real vessels of <c>FlightGlobals.Vessels</c>, never a ghost map ProtoVessel or the camera
    /// drone (<see cref="GhostMapPresence.IsGhostOrDroneVessel"/>), as the identity's live set.
    /// The one lookup the looped station dock's live lock (<c>FlightGlobalsBodyInfo</c>) and its
    /// live approach draw (the flight positioner) share.
    /// </summary>
    internal static class LiveStationVessels
    {
        private struct FlightGlobalsVesselSet : ILiveVesselSet
        {
            internal List<Vessel> Vessels;

            public int Count => Vessels.Count;

            public bool TryGet(int index, out uint pid, out Guid? launchGuid)
            {
                pid = 0u;
                launchGuid = null;
                Vessel v = Vessels[index];
                if (v == null)
                    return false;
                pid = v.persistentId;
                if (GhostMapPresence.IsGhostOrDroneVessel(pid))
                    return false;
                launchGuid = v.id;
                return true;
            }
        }

        /// <summary>
        /// The live vessel that IS <paramref name="station"/> (guid, then link, then pid; see
        /// <see cref="LiveStationIdentity"/>), or null. <paramref name="match"/> names the rule;
        /// <paramref name="pidHeldByOtherLaunch"/> is true when the recorded pid is on another
        /// launch of the craft and nothing matched. One scan of the vessel list, no allocation
        /// after the first sight of a live guid.
        /// </summary>
        // NoInlining: FlightGlobals.Vessels runs FlightGlobals' failing initializer at the JIT of
        // the calling method on mono.
        [MethodImpl(MethodImplOptions.NoInlining)]
        internal static Vessel Find(
            LiveStationIdentity station, out LiveStationMatch match, out bool pidHeldByOtherLaunch)
        {
            match = LiveStationMatch.None;
            pidHeldByOtherLaunch = false;
            if (station == null)
                return null;
            List<Vessel> vessels = FlightRecorder.TryGetFlightGlobalsVessels();
            if (vessels == null)
                return null;
            var set = new FlightGlobalsVesselSet { Vessels = vessels };
            match = station.Resolve(ref set, out int index, out pidHeldByOtherLaunch);
            if (match == LiveStationMatch.None || index < 0 || index >= vessels.Count)
                return null;
            return vessels[index];
        }
    }
}
