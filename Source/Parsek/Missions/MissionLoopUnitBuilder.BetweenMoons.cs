using System;
using System.Collections.Generic;

namespace Parsek
{
    // A flight from a moon of a planet to another one of its moons that docks with a station there (rules file section 7). All
    // before the last moon is timed as on any flight to several (MoonTurn.Tour.cs), and the coast to that one takes as long as
    // the station there asks for (MoonTour.Last.cs).
    internal static partial class MissionLoopUnitBuilder
    {
        // Two ships this close together come to the moon as one: the path is turned another way from there on.
        private const double ArriveTogetherSeconds = 1.0;

        /// <summary>
        /// The launches of such a flight, or null with <paramref name="refusal"/> and its <paramref name="reason"/> in words:
        /// it is then timed by its moons alone (<see cref="ReadMoonTurn"/>).
        /// </summary>
        private static MoonMeeting ReadMeetingBetweenMoons(
            in LaunchPlanRequest request, in MoonTrip trip, List<MoonTrip.Piece> pieces, List<Recording> riders, List<StationEnd> stations,
            IReadOnlyList<MoonTour.StationStop> stops, out PhaseConstraint station, out string refusal, out string reason)
        {
            station = default;
            refusal = LaunchRefusals.NoLowOrbit;
            reason = "the flight does not end at a moon it comes to once";
            string last = trip.Moons[trip.Moons.Length - 1];
            if (!EndsAt(trip, last))
                return null;
            MoonTurn moon = TurnToMoon(trip, pieces, request.Bodies, out refusal, out reason, stops, endsAt: last, limits: request.Limits);
            if (moon == null)
                return null;
            refusal = LaunchRefusals.FliesOnBeside;
            MoonWay way = MoonWay.ToTheLastMoon(moon);
            if (!TryReadCompanions(trip, null, way, null, request, riders, out LowOrbitCompanions companions, out reason))
                return null;
            refusal = LaunchRefusals.StationOutOfReach;
            MoonMeeting meeting = MoonMeeting.TryBuild(moon, null, trip, null, way, out reason, companions);
            if (meeting == null)
                return null;
            refusal = null;
            station = stations.Find(e => e.IsDestination).Timing;
            return meeting;
        }

        // Whether its ships come to that moon together, once, after all else they do between the moons, and stay there.
        private static bool EndsAt(in MoonTrip trip, string moon)
        {
            MoonTrip.Crossing[] crossings = trip.ShipCrossings;
            int first = Array.FindIndex(crossings, c => c.To == moon);
            if (first < 1 || crossings[crossings.Length - 1].UT > crossings[first].UT + ArriveTogetherSeconds)
                return false;
            for (int i = 0; i < crossings.Length; i++)
                if (i < first ? crossings[i].MoonOf(trip.PlanetName) == moon : crossings[i].To != moon)
                    return false;
            return true;
        }
    }
}
