using System;
using System.Collections.Generic;
using System.Globalization;

namespace Parsek
{
    // A flight is recorded beside whatever vessel is near, so its recordings may name one that is no station of it: a probe
    // parked by the station it docks with.
    internal static partial class MissionLoopUnitBuilder
    {
        /// <summary>
        /// Times a flight that docks with one station alone by that station, where <paramref name="extraction"/> was refused
        /// (<see cref="Support.UnsupportedRendezvous"/>) for the other vessels it was recorded beside. Those are left out only
        /// when nothing else ties them to the flight: no dock, no kerbal who boarded and no recording of theirs in its tree
        /// (<see cref="MissionTrip.OtherVessels"/>), and when every one of them is known. So a second station the flight docks
        /// with always stays, as does a start station. <paramref name="again"/> is the same extraction with that station for
        /// its focus. False, with the extraction untouched, when it does not apply or the station does not time the flight.
        /// </summary>
        internal static bool TryTimeByItsOneStation(
            ref ConstraintExtraction extraction, MissionTrip read, OwnShips ownShips,
            Func<StationLockFocus, ConstraintExtraction> again, string missionName)
        {
            if (extraction.Support != Support.UnsupportedRendezvous || read == null || read.Problem != null
                || read.StartStation != null || read.Stops.Count == 0)
                return false;
            MissionTripStation station = read.Stops[0].Station;
            if (read.Stops.Exists(stop => stop.OnGround || !ReferenceEquals(stop.Station, station)) || !read.DestinationFocus.IsSet)
                return false;
            ConstraintExtraction alone = again(read.DestinationFocus);
            List<KeyValuePair<uint, string>> passed = alone.RendezvousFocusIgnoredVessels ?? new List<KeyValuePair<uint, string>>();
            bool IsTied(KeyValuePair<uint, string> v)
                => ownShips?.Has(null, v.Key, v.Value) != true && read.OtherVessels.Exists(o => o.Is(v.Key, v.Value));
            string keeps = alone.Support != Support.Supported || !alone.RendezvousFocusApplied ? "station does not time it"
                : alone.RendezvousFocusUnresolvedAnchors > 0 ? "a vessel it was recorded beside is not known"
                : passed.Count == 0 ? "no other vessel"
                : passed.Exists(IsTied) ? "docks with, boards or has a recording of another vessel"
                : null;
            if (!SuppressLogging && missionName != null)
                ParsekLog.Info("Mission",
                    $"MissionLoopUnit: mission='{missionName}' recorded beside {passed.Count.ToString(CultureInfo.InvariantCulture)} other vessel(s) " +
                    $"[{string.Join(",", passed.ConvertAll(v => v.Key.ToString(CultureInfo.InvariantCulture)))}], docks with one station " +
                    $"{read.DestinationFocus.Describe()}: {(keeps == null ? "timed by that station" : "not timed, " + keeps)}");
            if (keeps != null)
                return false;
            // A focus stands for a route's destination to everything that reads the extraction later.
            alone.RendezvousFocusApplied = false;
            extraction = alone;
            return true;
        }
    }
}
