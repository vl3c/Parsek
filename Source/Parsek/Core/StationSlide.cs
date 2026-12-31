using System;

namespace Parsek
{
    /// <summary>
    /// Where a ship is that slides over to its station, or back from it, where no coast brings it there
    /// (<see cref="StationApproachCoast"/>). It stands by itself because the game of a rival asks too, which knows of no plan
    /// of a loop. How far it has slid at a date: <see cref="StationHurry.Eased"/>.
    /// </summary>
    internal static class StationSlide
    {
        // So near it a ship that slides keeps the side of the station it was recorded on, as a share of how far that is from the
        // middle of its body. It costs the ship at most a hundredth of its height above that middle.
        private const double BesideShare = 0.01;

        /// <summary>Where a ship recorded at <paramref name="place"/>, beside a station at <paramref name="then"/>, is when it has
        /// slid <paramref name="share"/> of the way to the station's place <paramref name="now"/>, from 0 (its own place) to 1 (moved
        /// as far as the station). It goes round the body and keeps its height: straight across, a long slide would lead through
        /// the ground. Pure.</summary>
        internal static Vector3d SlidOver(Vector3d place, Vector3d then, Vector3d now, double share)
        {
            Vector3d axis = Vector3d.Cross(then, now);
            double degrees = Math.Atan2(axis.magnitude, Vector3d.Dot(then, now)) * (180.0 / Math.PI);
            return SlidOver(place, then, now, share, axis.magnitude > 0.0 ? axis.normalized : new Vector3d(0.0, 0.0, 1.0), degrees);
        }

        /// <summary>The same round <paramref name="axis"/> by <paramref name="degrees"/>, the way round it keeps
        /// (<see cref="StationWayRound"/>). Pure.</summary>
        internal static Vector3d SlidOver(Vector3d place, Vector3d then, Vector3d now, double share, Vector3d axis, double degrees)
        {
            TrajectoryMath.AxisTurn whole = TrajectoryMath.AxisTurn.About(axis, degrees);
            // Turned with the station, a ship beside it would stand on another side of it: made good there, and only there.
            Vector3d beside = then - place;
            return TrajectoryMath.AxisTurn.About(axis, share * degrees).Rotate(place) + (now - whole.Rotate(then)) * share + (whole.Rotate(beside) - beside) * (share * NearShare(beside, then));
        }

        /// <summary>1 beside the station, going to 0 away from it. Pure.</summary>
        internal static double NearShare(Vector3d beside, Vector3d place)
        {
            double near = beside.sqrMagnitude / (BesideShare * BesideShare * place.sqrMagnitude);
            return 1.0 / (1.0 + near * near);
        }
    }
}
