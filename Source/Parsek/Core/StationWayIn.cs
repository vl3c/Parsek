using System;

namespace Parsek
{
    /// <summary>
    /// The way in to a station that no coast is aimed at (<see cref="StationArriveSlide"/>): the ship keeps its own path and that is
    /// moved over to the station before the dock. It stands by itself because the game of a rival asks too, which knows of no
    /// plan of a loop. Places are about the middle of the body, all in the same axes.
    /// </summary>
    internal struct StationWayIn
    {
        // A station on an oval orbit goes at another speed than it was recorded with, so the farther from the meeting, the farther apart
        // are its old place and the new one. The ship takes up that speed in its last minutes, as with a burn, and goes until then
        // by where the station is at the meeting.
        internal const double TakesUpSpeedSeconds = 600.0;

        internal double MeetingUT;
        /// <summary>Above the planet's air: no slide takes the ship below it.</summary>
        internal double LowestRadius;

        /// <summary>Where a ship recorded at <paramref name="place"/> is at <paramref name="ut"/>, the station having been at
        /// <paramref name="then"/> and being at <paramref name="now"/>, and both at the meeting. Pure.</summary>
        internal static Vector3d Moved(Vector3d place, Vector3d then, Vector3d now, Vector3d thenAtMeeting, Vector3d nowAtMeeting,
            double ut, double fromUT, double arrivesUT, in StationWayIn way)
        {
            double share = StationHurry.Eased((ut - fromUT) / (arrivesUT - fromUT));
            double left = Math.Max(0.0, Math.Min(1.0, (way.MeetingUT - ut) / Math.Min(TakesUpSpeedSeconds, way.MeetingUT - fromUT)));
            // Evenly harder towards the meeting: the least way aside.
            double near = (1.0 - left) * (1.0 - left);
            Vector3d beside = near > 0.0 ? Over(place, then, now, share) : default(Vector3d);
            if (!(near < 1.0))
                return beside;
            // Farther from the planet than the station the same turn would take it many times as far.
            double farther = Math.Max(0.0, place.magnitude / thenAtMeeting.magnitude - 1.0);
            Vector3d steady = place + (Over(place, thenAtMeeting, nowAtMeeting, share) - place) * (1.0 / Math.Sqrt(1.0 + farther * farther));
            Vector3d over = beside * near + steady * (1.0 - near);
            double own = place.magnitude, radius = over.magnitude;
            return over * (1.0 + (KeptUp(own, radius, way.LowestRadius) / radius - 1.0) * (1.0 - near * near));
        }

        // StationSlide.SlidOver for a station that may be much lower or higher than it was: all round the body the ship is as much
        // lower, where a step straight across would have it dip once a lap. Farther out than the station it is by no more than that one is.
        private static Vector3d Over(Vector3d place, Vector3d then, Vector3d now, double share)
        {
            Vector3d axis = Vector3d.Cross(then, now);
            double degrees = Math.Atan2(axis.magnitude, Vector3d.Dot(then, now)) * (180.0 / Math.PI);
            double higher = (now.magnitude / then.magnitude - 1.0) * Math.Min(1.0, then.magnitude / place.magnitude);
            axis = axis.magnitude > 0.0 ? axis.normalized : new Vector3d(0.0, 0.0, 1.0);
            Vector3d Turned(double part) => TrajectoryMath.AxisTurn.About(axis, part * degrees).Rotate(place) * (1.0 + higher * part);
            return Turned(share) + (now + place - then - Turned(1.0)) * (share * StationSlide.NearShare(then - place, then));
        }

        // A ship that waited in a low orbit for a station that is lower now would be taken into the ground with it: it goes down by what
        // room there is, and the last of it beside the station.
        private static double KeptUp(double own, double radius, double lowest)
        {
            // The arcs between two places of the ship may sag by some of what is spared.
            const double free = 0.5, spared = 0.25;
            double room = (1.0 - spared) * (own - Math.Min(own, lowest)), down = own - radius;
            if (!(down > free * room))
                return radius;
            return room > 0.0 ? own - room * (1.0 - (1.0 - free) * Math.Exp((free - down / room) / (1.0 - free))) : own;
        }
    }
}
