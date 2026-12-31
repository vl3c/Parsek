using System;

namespace Parsek
{
    /// <summary>A turn round a body with a change of height, a part of which a ship is away from its own path by: from
    /// <see cref="From"/>, where the station it left was recorded, to <see cref="To"/>, where it is. For a ship that circles before it is
    /// back on its own path (<c>StationLeaveCoast.TryWaitAside</c>).</summary>
    internal struct StationAside
    {
        internal readonly Vector3d From, To;
        private readonly Vector3d axis;
        private readonly double degrees, stretch;

        internal StationAside(Vector3d from, Vector3d to)
        {
            From = from;
            To = to;
            Vector3d a = Vector3d.Cross(from, to);
            degrees = Math.Atan2(a.magnitude, Vector3d.Dot(from, to)) * (180.0 / Math.PI);
            axis = a.magnitude > 0.0 ? a.normalized : new Vector3d(0.0, 0.0, 1.0);
            stretch = to.magnitude / from.magnitude - 1.0;
        }

        internal Vector3d Moved(Vector3d place, double share)
            => TrajectoryMath.AxisTurn.About(axis, degrees * share).Rotate(place) * (1.0 + stretch * share);

        /// <summary>The whole of it, and beside the station, which was recorded at <paramref name="then"/>, moved along with it and not
        /// turned, by <paramref name="along"/>: 1 at the undock, 0 where it circles.</summary>
        internal Vector3d MovedFromStation(Vector3d place, Vector3d then, double along)
        {
            Vector3d beside = then - place;
            return Moved(place, 1.0) + (Moved(beside, 1.0) - beside) * (along * StationSlide.NearShare(beside, place));
        }
    }
}
