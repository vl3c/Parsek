using System;
using System.Globalization;

namespace Parsek
{
    /// <summary>
    /// Where the watched ghost is against its body's camera boundary (design-far-watch.md 7.7):
    /// above it, below it in an orbit, or below it on a suborbital path (falling, launching or
    /// landed). Unknown until the first reading of a watch or after a body change.
    /// </summary>
    internal enum WatchAltitudeZone
    {
        Unknown = 0,
        Above = 1,
        LowOrbit = 2,
        Descent = 3,
    }

    /// <summary>
    /// The watch camera's automatic mode switch (owner rulings 2026-12-14, design-far-watch.md
    /// 7.7). The boundary is the top of the atmosphere, or on an airless body the height the
    /// recording optimizer calls the approach (<c>FlightRecorder.ComputeApproachAltitude</c>).
    /// Rising above it switches HorizonLocked to Free (fixed to the stars); coming below it on a
    /// suborbital path switches Free to HorizonLocked. Only the change of zone switches, near
    /// and far watch alike and whatever the player chose with V before, so between two changes
    /// the camera keeps the mode it has. Pure: the live reads are in WatchModeController.
    /// </summary>
    internal static class WatchCameraAltitudeSwitch
    {
        /// <summary>The optimizer's altitude boundary hysteresis: at least this many metres...</summary>
        internal const double HysteresisMinMeters = 1000.0;

        /// <summary>...or this fraction of the boundary, whichever is larger.</summary>
        internal const double HysteresisFraction = 0.02;

        /// <summary>
        /// Metres the periapsis must clear the suborbital ceiling by before a suborbital path
        /// reads as an orbit again, so a periapsis read near the ceiling does not flicker.
        /// </summary>
        internal const double SuborbitalMarginMeters = 1000.0;

        /// <summary>
        /// The camera boundary above the body's sea level: the atmosphere's top, else the airless
        /// approach altitude.
        /// </summary>
        internal static double BoundaryMeters(bool hasAtmosphere, double atmosphereDepth, double airlessApproachAltitude)
        {
            return hasAtmosphere ? atmosphereDepth : airlessApproachAltitude;
        }

        /// <summary>How far below the boundary a ghost above it must come to count as below.</summary>
        internal static double HysteresisMeters(double boundaryMeters)
        {
            return Math.Max(HysteresisMinMeters, HysteresisFraction * boundaryMeters);
        }

        /// <summary>
        /// The periapsis height under which a path is suborbital, as stock reads a vessel's
        /// situation: the atmosphere's top, else the body's highest terrain.
        /// </summary>
        internal static double SuborbitalCeilingMeters(bool hasAtmosphere, double atmosphereDepth, double maxTerrainHeight)
        {
            return hasAtmosphere ? atmosphereDepth : Math.Max(0.0, maxTerrainHeight);
        }

        /// <summary>
        /// The two-body periapsis height above the body's radius of a state relative to the body
        /// (position and inertial velocity in one frame, metres and m/s). A radial path has a
        /// periapsis at the centre. False on a non-finite or degenerate input.
        /// </summary>
        internal static bool TryPeriapsisAltitude(
            double rx, double ry, double rz, double vx, double vy, double vz,
            double gravParameter, double bodyRadius, out double periapsisAltitude)
        {
            periapsisAltitude = double.NaN;
            double r = Math.Sqrt(rx * rx + ry * ry + rz * rz);
            double v2 = vx * vx + vy * vy + vz * vz;
            if (!(r > 0.0) || !(gravParameter > 0.0) || double.IsInfinity(r) || double.IsNaN(v2) || double.IsInfinity(v2))
                return false;
            double hx = ry * vz - rz * vy, hy = rz * vx - rx * vz, hz = rx * vy - ry * vx;
            double h2 = hx * hx + hy * hy + hz * hz;
            // e = |v x h / mu - r / |r||, and rp = h^2 / (mu (1 + e)) for every conic.
            double ex = (vy * hz - vz * hy) / gravParameter - rx / r;
            double ey = (vz * hx - vx * hz) / gravParameter - ry / r;
            double ez = (vx * hy - vy * hx) / gravParameter - rz / r;
            double e = Math.Sqrt(ex * ex + ey * ey + ez * ez);
            double rp = h2 / (gravParameter * (1.0 + e));
            if (double.IsNaN(rp) || double.IsInfinity(rp))
                return false;
            periapsisAltitude = rp - bodyRadius;
            return true;
        }

        /// <summary>
        /// Whether the path is suborbital: a periapsis under the ceiling; one that was suborbital
        /// stays so until the periapsis clears the ceiling by <see cref="SuborbitalMarginMeters"/>.
        /// An unread periapsis keeps the last answer (none before: not suborbital).
        /// </summary>
        internal static bool StepSuborbital(bool? previous, bool periapsisRead, double periapsisAltitude, double ceilingMeters)
        {
            if (!periapsisRead || double.IsNaN(periapsisAltitude))
                return previous ?? false;
            if (previous == true)
                return periapsisAltitude < ceilingMeters + SuborbitalMarginMeters;
            return periapsisAltitude < ceilingMeters;
        }

        /// <summary>
        /// The zone this frame: a ghost above the boundary counts as below once it is
        /// <see cref="HysteresisMeters"/> under it, one below counts as above at the boundary.
        /// </summary>
        internal static WatchAltitudeZone StepZone(WatchAltitudeZone previous, double altitude, double boundaryMeters, bool suborbital)
        {
            if (double.IsNaN(altitude) || double.IsNaN(boundaryMeters))
                return previous;
            bool below = previous == WatchAltitudeZone.Above
                ? altitude < boundaryMeters - HysteresisMeters(boundaryMeters)
                : altitude < boundaryMeters;
            if (!below)
                return WatchAltitudeZone.Above;
            return suborbital ? WatchAltitudeZone.Descent : WatchAltitudeZone.LowOrbit;
        }

        /// <summary>
        /// The switch a zone change asks for: into Above, HorizonLocked to Free; into Descent,
        /// Free to HorizonLocked. None for the first reading, an unchanged zone, a low orbit or a
        /// camera already in the mode.
        /// </summary>
        internal static bool TryModeForZoneChange(WatchAltitudeZone from, WatchAltitudeZone to,
            WatchCameraMode current, out WatchCameraMode next)
        {
            next = current;
            // A first reading (after a new ghost, a jump or a body change) also brings the mode
            // in line with the zone: a ship that left the Mun into Kerbin's space in Horizon
            // read Unknown>Above there and stayed in Horizon (V's Steam rewatch 2026-12-14).
            if (from == to)
                return false;
            if (to == WatchAltitudeZone.Above && current == WatchCameraMode.HorizonLocked)
            {
                next = WatchCameraMode.Free;
                return true;
            }
            if (to == WatchAltitudeZone.Descent && current == WatchCameraMode.Free)
            {
                next = WatchCameraMode.HorizonLocked;
                return true;
            }
            return false;
        }

        /// <summary>The mode a fresh watch starts in: HorizonLocked on a suborbital path under the boundary, else Free.</summary>
        internal static WatchCameraMode EntryMode(WatchAltitudeZone zone)
        {
            return zone == WatchAltitudeZone.Descent ? WatchCameraMode.HorizonLocked : WatchCameraMode.Free;
        }

        internal static string FormatSwitchLine(WatchCameraMode from, WatchCameraMode to,
            WatchAltitudeZone fromZone, WatchAltitudeZone toZone, double altitude, double boundaryMeters,
            double periapsisAltitude, string bodyName, bool farWatch)
        {
            return string.Format(CultureInfo.InvariantCulture,
                "Watch camera switched at the altitude boundary: from={0} to={1} zone={2}>{3} altM={4:F0} boundaryM={5:F0} peAltM={6} body={7} farWatch={8}",
                from, to, fromZone, toZone, altitude, boundaryMeters,
                double.IsNaN(periapsisAltitude) ? "n/a" : periapsisAltitude.ToString("F0", CultureInfo.InvariantCulture),
                bodyName ?? "?", farWatch);
        }

        internal static string FormatZoneLine(WatchAltitudeZone from, WatchAltitudeZone to, WatchCameraMode mode,
            double altitude, double boundaryMeters, double periapsisAltitude, string bodyName)
        {
            return string.Format(CultureInfo.InvariantCulture,
                "Watch camera altitude zone: {0}>{1} mode={2} altM={3:F0} boundaryM={4:F0} peAltM={5} body={6}",
                from, to, mode, altitude, boundaryMeters,
                double.IsNaN(periapsisAltitude) ? "n/a" : periapsisAltitude.ToString("F0", CultureInfo.InvariantCulture),
                bodyName ?? "?");
        }
    }
}
