using System;
using System.Collections.Generic;
using System.Linq;

namespace Parsek
{
    /// <summary>A time that two ships were near each other in the air, by whole seconds.</summary>
    internal struct FlightMeeting
    {
        internal string RecordingId;
        internal string OtherId;
        internal double FromUT;
        internal double UntilUT;
    }

    /// <summary>A time in which two flights, the lower id first, may have met: only their samples tell.</summary>
    internal struct FlightPairWindow
    {
        internal ShipFlight Flight, Other;
        internal double FromUT, UntilUT;
    }

    /// <summary>
    /// Which flights of two launches came near each other low in the air, as far as their coarse tracks tell
    /// (<see cref="FlightFacts.LowTracks"/>). Of a thousand flights few do, so few are looked at closely.
    /// </summary>
    internal static class FlightPairs
    {
        /// <summary>Ships nearer to each other than that fly together.</summary>
        internal const double NearMetres = 200;

        private struct LowWay
        {
            internal ShipFacts Craft;
            internal ShipFlight Flight;
            internal FlightTrack Track;
        }

        /// <summary>A track a step: null until the last one, which has the windows.</summary>
        internal static IEnumerator<List<FlightPairWindow>> Steps(IReadOnlyList<ShipFacts> ships)
        {
            List<LowWay> ways = ships.Where(s => s.IsShip && s.LaunchId != null)
                .SelectMany(s => s.Flights.SelectMany(f => f.Facts.LowTracks.Where(t => f.Counts(t.FromUT)).Select(t => new LowWay { Craft = s, Flight = f, Track = t })))
                .OrderBy(w => w.Track.FromUT).ThenBy(w => w.Flight.Facts.RecordingId, StringComparer.Ordinal).ToList();
            var windows = new List<FlightPairWindow>();
            for (int i = 0; i < ways.Count; i++)
            {
                int asked = 0;
                for (int j = i + 1; j < ways.Count && ways[j].Track.FromUT < ways[i].Track.UntilUT; j++)
                {
                    if (ways[i].Track.World != ways[j].Track.World || ways[i].Craft.LaunchId == ways[j].Craft.LaunchId)
                        continue;
                    asked++;
                    FlightSpan? near = WhenNear(ways[i].Track, ways[j].Track);
                    if (near == null)
                        continue;
                    bool isFirst = string.CompareOrdinal(ways[i].Flight.Facts.RecordingId, ways[j].Flight.Facts.RecordingId) < 0;
                    windows.Add(new FlightPairWindow
                    {
                        Flight = ways[isFirst ? i : j].Flight, Other = ways[isFirst ? j : i].Flight, FromUT = near.Value.FromUT, UntilUT = near.Value.UntilUT,
                    });
                }
                if (asked > 0)
                    yield return null;
            }
            yield return windows;
        }

        /// <summary>From the first to the last time that the two may have been near each other; null for never.</summary>
        private static FlightSpan? WhenNear(FlightTrack a, FlightTrack b)
        {
            double ut = Math.Max(a.FromUT, b.FromUT), until = Math.Min(a.UntilUT, b.UntilUT);
            double near = NearMetres / a.WorldRadius * 180 / Math.PI;
            FlightSpan? found = null;
            int i = 0, j = 0;
            while (ut <= until)
            {
                while (i + 1 < a.Places.Count && a.Places[i + 1].UT <= ut)
                    i++;
                while (j + 1 < b.Places.Count && b.Places[j + 1].UT <= ut)
                    j++;
                double end = Math.Min(until, Math.Min(EndOf(a, i), EndOf(b, j)));
                double reach = near + Reach(a, i) + Reach(b, j);
                if (Math.Abs(a.Places[i].Latitude - b.Places[j].Latitude) <= reach && FlightPlace.DegreesBetween(a.Places[i], b.Places[j]) <= reach)
                    found = new FlightSpan { World = a.World, FromUT = found?.FromUT ?? ut, UntilUT = end };
                if (!(end > ut))
                    break;
                ut = end;
            }
            return found;
        }

        private static double EndOf(FlightTrack track, int place) => place + 1 < track.Places.Count ? track.Places[place + 1].UT : double.PositiveInfinity;

        /// <summary>How far from a place the ship was until the next one, in degrees.</summary>
        private static double Reach(FlightTrack track, int place)
        {
            return place + 1 < track.Places.Count ? Math.Max(WayAround.StepDegrees, FlightPlace.DegreesBetween(track.Places[place], track.Places[place + 1])) : WayAround.StepDegrees;
        }
    }
}
