using System.Runtime.CompilerServices;

namespace Parsek.Patches
{
    /// <summary>
    /// The watched ship's values in the camera drone's fields for the length of one call of stock's
    /// gauges (<see cref="FarWatchGaugePatch"/>) or of a mod (<see cref="KerbalEngineerWatchShipPatch"/>),
    /// so that their own readouts, units and maximums work on them. The drone follows the ship but is
    /// held above the ground (design-far-watch.md 6.3) and never lands. The caller gives them back in a
    /// finalizer, so nothing else ever reads the lent ones.
    /// </summary>
    internal struct LentVesselFields
    {
        internal Vessel Drone;
        private double altitude, terrainAltitude, radarAltitude;
        private double verticalSpeed, horizontalSrfSpeed, srfSpeed, obtSpeed;
        private Vector3d srfVelocity, obtVelocity;
        private bool landed, splashed;
        private Vessel.Situations situation;
        private string vesselName;

        /// <summary>What the camera drone, the active vessel of a far watch, follows; false for any other active vessel.</summary>
        [MethodImpl(MethodImplOptions.NoInlining)]
        internal static bool TryRead(out WatchedShipReadings ship)
        {
            ship = default(WatchedShipReadings);
            ParsekFlight flight = ParsekFlight.Instance;
            return flight != null && flight.FarWatch != null && flight.FarWatch.TryReadWatchedShip(out ship);
        }

        /// <summary>The watched ship's throttle, 0 to 1, or null while it is not on screen.</summary>
        [MethodImpl(MethodImplOptions.NoInlining)]
        internal static float? Throttle()
        {
            ParsekFlight flight = ParsekFlight.Instance;
            return flight != null && flight.WatchMode != null ? flight.WatchMode.WatchedShipThrottle() : null;
        }

        internal static LentVesselFields Lend(Vessel drone, in WatchedShipReadings ship)
        {
            var own = new LentVesselFields
            {
                Drone = drone,
                altitude = drone.altitude,
                terrainAltitude = drone.terrainAltitude,
                radarAltitude = drone.radarAltitude,
                verticalSpeed = drone.verticalSpeed,
                horizontalSrfSpeed = drone.horizontalSrfSpeed,
                srfSpeed = drone.srfSpeed,
                obtSpeed = drone.obt_speed,
                srfVelocity = drone.srf_velocity,
                obtVelocity = drone.obt_velocity,
                landed = drone.Landed,
                splashed = drone.Splashed,
                situation = drone.situation,
                vesselName = drone.vesselName,
            };
            drone.altitude = ship.Altitude;
            drone.terrainAltitude = ship.Altitude - ship.HeightAboveSurface;
            drone.radarAltitude = ship.HeightAboveSurface;
            drone.verticalSpeed = ship.VerticalSpeed;
            drone.horizontalSrfSpeed = ship.HorizontalSpeed;
            drone.srfSpeed = ship.SurfaceVelocity.magnitude;
            drone.obt_speed = ship.OrbitalVelocity.magnitude;
            drone.srf_velocity = ship.SurfaceVelocity;
            drone.obt_velocity = ship.OrbitalVelocity;
            drone.vesselName = ship.ShipName ?? KerbalEngineerWatch.NoNumber;
            if (ship.OnSurface)
            {
                drone.Landed = !ship.OverWater;
                drone.Splashed = ship.OverWater;
                drone.situation = ship.OverWater ? Vessel.Situations.SPLASHED : Vessel.Situations.LANDED;
            }
            return own;
        }

        internal void GiveBack()
        {
            if (ReferenceEquals(Drone, null)) return;
            Drone.altitude = altitude;
            Drone.terrainAltitude = terrainAltitude;
            Drone.radarAltitude = radarAltitude;
            Drone.verticalSpeed = verticalSpeed;
            Drone.horizontalSrfSpeed = horizontalSrfSpeed;
            Drone.srfSpeed = srfSpeed;
            Drone.obt_speed = obtSpeed;
            Drone.srf_velocity = srfVelocity;
            Drone.obt_velocity = obtVelocity;
            Drone.Landed = landed;
            Drone.Splashed = splashed;
            Drone.situation = situation;
            Drone.vesselName = vesselName;
        }
    }
}
