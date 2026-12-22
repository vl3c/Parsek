using System.Collections.Generic;
using System.Globalization;

namespace Parsek
{
    /// <summary>
    /// The station reading kept over a scene change (todo ROUTE-STATION-GONE-IN-SCENE-CHANGE).
    /// While a scene closes and the next one opens, KSP has no vessel at all, but the loop
    /// drivers still tick; a station read then would be "no live vessel is the station", and a
    /// loop built on that holds its runs (<see cref="StationOrbitClass.Gone"/>). A reading is held
    /// only when the scene has NO real vessel and the game's own vessel list still carries the
    /// station; a recovered or terminated station has left that list (stock saves the game right
    /// after, which rebuilds it), and a scene with any vessel in it is read as it is. Pure over its inputs; one instance per reader.
    /// </summary>
    internal sealed class StationReadHold
    {
        private readonly Dictionary<LiveStationIdentity, StationLiveOrbit> last =
            new Dictionary<LiveStationIdentity, StationLiveOrbit>();

        /// <summary>Remembers a found reading; drops the remembered one when the station is
        /// really gone.</summary>
        internal void Note(LiveStationIdentity station, in StationLiveOrbit reading)
        {
            if (station == null)
                return;
            if (reading.Found)
                last[station] = reading;
            else
                last.Remove(station);
        }

        /// <summary>
        /// The held reading of <paramref name="station"/>, on rails as every vessel is between
        /// scenes. False when a reading was never taken or when the game's own vessel list does
        /// not carry the station (<paramref name="gameHasStation"/>). The caller asks only while
        /// the scene has no vessel (<c>LiveStationVessels.SceneHasVessels</c>).
        /// </summary>
        internal bool TryHold(LiveStationIdentity station, bool gameHasStation, out StationLiveOrbit reading)
        {
            reading = default(StationLiveOrbit);
            if (station == null || !gameHasStation || !last.TryGetValue(station, out StationLiveOrbit held))
                return false;
            held.Packed = true;
            reading = held;
            ParsekLog.VerboseRateLimited("MissionPeriodicity",
                "station-read-held." + station.Pid.ToString(CultureInfo.InvariantCulture),
                "Station reading held: the scene has no vessels yet, the game still has the station pid="
                + station.Pid.ToString(CultureInfo.InvariantCulture)
                + " name='" + (held.VesselName ?? "?") + "'");
            return true;
        }
    }
}
