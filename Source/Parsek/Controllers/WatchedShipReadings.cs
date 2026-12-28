using System.Collections.Generic;

namespace Parsek
{
    /// <summary>
    /// What the ship followed by a far watch does, in the terms of stock's <c>Vessel</c> fields:
    /// the values before the camera drone's terrain floor
    /// (<see cref="FarWatchController.TryReadWatchedShip"/>).
    /// </summary>
    internal struct WatchedShipReadings
    {
        /// <summary>A ship lower and slower than this is down, whatever its recorded section says.</summary>
        internal const double LandedHeightMeters = 5.0;
        internal const double LandedSpeed = 1.0;

        /// <summary>A ship driving over an airless body is on the ground below this height or climb.</summary>
        internal const double AirlessGroundHeightMeters = 5.0;
        internal const double AirlessGroundVerticalSpeed = 1.0;

        /// <summary>Where the readings come from.</summary>
        internal enum Source
        {
            /// <summary>The follow tick just run read the ghost.</summary>
            Follow,
            /// <summary>The drone holds its spot: the ship stands still at its own last place.</summary>
            LastPlace,
            /// <summary>The drone coasts on the ship's orbit: its own values are the ship's.</summary>
            Drone,
        }

        /// <summary>Pure. <paramref name="placeKnown"/>: a place of the ship watched now, not of the one before it.</summary>
        internal static Source ChooseSource(bool sampled, bool held, bool placeKnown)
            => !placeKnown ? Source.Drone : sampled ? Source.Follow : held ? Source.LastPlace : Source.Drone;

        internal Source From;
        internal string RecordingId;
        internal string ShipName;
        internal double Altitude;
        internal double HeightAboveSurface;
        internal double VerticalSpeed;
        internal double HorizontalSpeed;
        internal bool OnSurface;
        internal bool OverWater;

        /// <summary>World axes, as stock's <c>srf_velocity</c> and <c>obt_velocity</c>.</summary>
        internal Vector3d SurfaceVelocity;
        internal Vector3d OrbitalVelocity;

        /// <summary>
        /// Pure: the speeds over the ground between two places of one body, <paramref name="dt"/>
        /// game seconds apart. Exactly zero for a ship that stands still, at any warp rate. The
        /// follow velocity (<see cref="FarWatchConicMath.TryFitFollowVelocity"/>) is not: it is
        /// that of a free fall through both points, g dt / 2 downward for a parked ship.
        /// </summary>
        internal static void GroundSpeeds(double latBefore, double lonBefore, double altBefore,
            double latNow, double lonNow, double altNow, double bodyRadius, double dt,
            out double vertical, out double horizontal)
        {
            vertical = horizontal = 0.0;
            if (!(dt > 0.0)) return;
            const double degToRad = System.Math.PI / 180.0;
            double halfLat = System.Math.Sin((latNow - latBefore) * degToRad * 0.5);
            double halfLon = System.Math.Sin((lonNow - lonBefore) * degToRad * 0.5);
            double a = halfLat * halfLat + halfLon * halfLon
                * System.Math.Cos(latBefore * degToRad) * System.Math.Cos(latNow * degToRad);
            double angle = 2.0 * System.Math.Asin(System.Math.Sqrt(System.Math.Min(1.0, a)));
            vertical = (altNow - altBefore) / dt;
            horizontal = angle * (bodyRadius + altNow) / dt;
        }

        /// <summary>
        /// Pure: whether the ship is on the ground, judged by its speeds over the ground, and the
        /// speeds to show: those over the ground for a ship that is down, the follow velocity's for
        /// one in flight, where it is exact at any warp rate and the ground speeds lag half a tick.
        /// </summary>
        internal void SetMotion(SegmentEnvironment? environment, bool hasAtmosphere,
            double groundVertical, double groundHorizontal, double followVertical, double followHorizontal)
        {
            double groundSpeedSq = groundVertical * groundVertical + groundHorizontal * groundHorizontal;
            bool still = HeightAboveSurface < LandedHeightMeters
                && groundSpeedSq < LandedSpeed * LandedSpeed;
            OnSurface = still || IsOnSurface(environment, hasAtmosphere, HeightAboveSurface, groundVertical);
            VerticalSpeed = OnSurface ? groundVertical : followVertical;
            HorizontalSpeed = OnSurface ? groundHorizontal : followHorizontal;
        }

        /// <summary>
        /// Pure: the velocity that goes with the speeds of <see cref="SetMotion"/>, in the direction
        /// of the follow velocity. <paramref name="groundRotation"/> is the ground's own velocity there.
        /// </summary>
        internal void SetVelocity(Vector3d followSurfaceVelocity, Vector3d up, Vector3d groundRotation)
        {
            Vector3d sideways = followSurfaceVelocity - up * Vector3d.Dot(followSurfaceVelocity, up);
            double length = sideways.magnitude;
            SurfaceVelocity = up * VerticalSpeed;
            if (length > 0.0) SurfaceVelocity += sideways * (HorizontalSpeed / length);
            OrbitalVelocity = SurfaceVelocity + groundRotation;
        }

        /// <summary>The drone's own values, as stock keeps them for a vessel on rails.</summary>
        internal void ReadFrom(Vessel drone)
        {
            Altitude = drone.altitude;
            HeightAboveSurface = drone.radarAltitude;
            VerticalSpeed = drone.verticalSpeed;
            HorizontalSpeed = drone.horizontalSrfSpeed;
            SurfaceVelocity = drone.srf_velocity;
            OrbitalVelocity = drone.obt_velocity;
        }

        internal static SegmentEnvironment? EnvironmentAt(List<TrackSection> sections, double playbackUT)
        {
            int index = TrajectoryMath.FindTrackSectionForUT(sections, playbackUT);
            return index >= 0 ? sections[index].environment : (SegmentEnvironment?)null;
        }

        /// <summary>
        /// Pure: the recorded section says the ship stands or drives on the ground or floats. Over an
        /// airless body the recorder also calls a ship that flies below 100 m a surface one
        /// (<see cref="EnvironmentDetector.Classify"/>), so a moving ship must also be low or not climb.
        /// </summary>
        internal static bool IsOnSurface(SegmentEnvironment? environment, bool hasAtmosphere,
            double heightMeters, double verticalSpeed)
        {
            if (environment == SegmentEnvironment.SurfaceStationary) return true;
            if (environment != SegmentEnvironment.SurfaceMobile) return false;
            return hasAtmosphere || heightMeters < AirlessGroundHeightMeters
                || System.Math.Abs(verticalSpeed) < AirlessGroundVerticalSpeed;
        }
    }
}
