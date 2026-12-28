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
        /// <summary>A ship driving over an airless body is on the ground below this height or climb.</summary>
        internal const double AirlessGroundHeightMeters = 5.0;
        internal const double AirlessGroundVerticalSpeed = 1.0;

        internal string RecordingId;
        internal string ShipName;
        internal double Altitude;
        internal double HeightAboveSurface;
        internal double VerticalSpeed;
        internal double HorizontalSpeed;
        internal bool OnSurface;
        internal bool OverWater;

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
