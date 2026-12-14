using System;
using System.Globalization;

namespace Parsek
{
    /// <summary>
    /// The class of the watched ghost's path under stock's automatic camera rule
    /// (design-far-watch.md 7.7): Surface (stock's FREE frame, our HorizonLocked) or Orbital
    /// (stock's ORBITAL frame, our Free). Unknown until the first reading of a watch or after a
    /// body change.
    /// </summary>
    internal enum WatchOrbitClass
    {
        Unknown = 0,
        Surface = 1,
        Orbital = 2,
    }

    /// <summary>
    /// The watch camera's automatic mode switch (owner ruling 2026-12-14 21:24Z, design-far-watch.md
    /// 7.7): stock's own rule, <c>FlightCamera.GetAutoModeForVessel</c>, read on the watched ghost.
    /// A landed path is Surface; a closed orbit is Orbital when its periapsis is above sea level in
    /// air thinner than 0.01 atm (always on an airless body), else Surface; an open path
    /// (eccentricity 1 or more) is Orbital above half the body's radius, else Surface. A change of
    /// class switches the camera (Surface to HorizonLocked, Orbital to Free), near and far watch
    /// alike and whatever the player chose with V before; between two changes the camera keeps the
    /// mode it has. Pure: the live reads are in WatchModeController.
    /// </summary>
    internal static class WatchCameraOrbitSwitch
    {
        /// <summary>Stock's pressure limit: a periapsis in air thinner than this is in space.</summary>
        internal const double StockPressureLimitAtm = 0.01;

        /// <summary>Stock's open-path limit: above this fraction of the body's radius is in space.</summary>
        internal const double OpenPathAltitudeFraction = 0.5;

        /// <summary>Stock's <c>PhysicsGlobals.KpaToAtmospheres</c>.</summary>
        internal const double KpaToAtmospheres = 0.009869232667160128;

        /// <summary>
        /// Metres a reading must clear stock's limit by before the class changes. The class is
        /// read every frame from the ghost's interpolated position and velocity, so the periapsis
        /// carries tens of metres of interpolation noise (a 0.1 m/s velocity error moves a low
        /// orbit's periapsis about 60 m); stock reads a vessel's own exact orbit and needs no
        /// margin. A change is confirmed with the periapsis and the altitude moved this far
        /// against it, so a path that sits on the limit does not flicker between the two modes,
        /// and a real crossing (a burn, an aerobrake, a climb) still switches within a moment of
        /// stock's own switch.
        /// </summary>
        internal const double MarginMeters = 1000.0;

        /// <summary>
        /// Stock's rule on one reading. <paramref name="pressureAtmAt"/> gives the static pressure
        /// in atmospheres at an altitude above sea level (0 on an airless body or above the air).
        /// Unknown on an unreadable input.
        /// </summary>
        internal static WatchOrbitClass Classify(bool landed, double eccentricity, double periapsisAltitude,
            double altitude, double bodyRadius, Func<double, double> pressureAtmAt)
        {
            if (landed)
                return WatchOrbitClass.Surface;
            if (double.IsNaN(eccentricity) || double.IsInfinity(eccentricity))
                return WatchOrbitClass.Unknown;
            if (eccentricity < 1.0)
            {
                if (double.IsNaN(periapsisAltitude))
                    return WatchOrbitClass.Unknown;
                if (!(periapsisAltitude > 0.0))
                    return WatchOrbitClass.Surface;
                double pressure = pressureAtmAt != null ? pressureAtmAt(periapsisAltitude) : 0.0;
                if (double.IsNaN(pressure))
                    return WatchOrbitClass.Unknown;
                return pressure < StockPressureLimitAtm ? WatchOrbitClass.Orbital : WatchOrbitClass.Surface;
            }
            if (double.IsNaN(altitude) || double.IsNaN(bodyRadius))
                return WatchOrbitClass.Unknown;
            return altitude > OpenPathAltitudeFraction * bodyRadius ? WatchOrbitClass.Orbital : WatchOrbitClass.Surface;
        }

        /// <summary>
        /// The class this frame from the last one: an unreadable reading keeps it; a change is
        /// taken only when the reading still says so with the periapsis and the altitude moved
        /// <see cref="MarginMeters"/> back toward the last class (<see cref="MarginMeters"/>).
        /// </summary>
        internal static WatchOrbitClass StepClass(WatchOrbitClass previous, bool landed, double eccentricity,
            double periapsisAltitude, double altitude, double bodyRadius, Func<double, double> pressureAtmAt)
        {
            WatchOrbitClass raw = Classify(landed, eccentricity, periapsisAltitude, altitude, bodyRadius, pressureAtmAt);
            if (raw == WatchOrbitClass.Unknown)
                return previous;
            if (previous == WatchOrbitClass.Unknown || raw == previous || landed)
                return raw;
            double shift = previous == WatchOrbitClass.Surface ? -MarginMeters : MarginMeters;
            WatchOrbitClass confirm = Classify(false, eccentricity, periapsisAltitude + shift, altitude + shift,
                bodyRadius, pressureAtmAt);
            return confirm == raw ? raw : previous;
        }

        /// <summary>
        /// The two-body periapsis height above the body's radius and the eccentricity of a state
        /// relative to the body (position and inertial velocity in one frame, metres and m/s). A
        /// radial path has a periapsis at the centre. False on a non-finite or degenerate input.
        /// </summary>
        internal static bool TryOrbitShape(
            double rx, double ry, double rz, double vx, double vy, double vz,
            double gravParameter, double bodyRadius, out double periapsisAltitude, out double eccentricity)
        {
            periapsisAltitude = double.NaN;
            eccentricity = double.NaN;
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
            if (double.IsNaN(rp) || double.IsInfinity(rp) || double.IsNaN(e) || double.IsInfinity(e))
                return false;
            periapsisAltitude = rp - bodyRadius;
            eccentricity = e;
            return true;
        }

        /// <summary>
        /// The switch a class change asks for: into Orbital, HorizonLocked to Free; into Surface,
        /// Free to HorizonLocked. None for an unchanged class, an Unknown reading or a camera
        /// already in the mode. A first reading (from Unknown, after a new ghost, a jump or a body
        /// change) also brings the mode in line with the class.
        /// </summary>
        internal static bool TryModeForClassChange(WatchOrbitClass from, WatchOrbitClass to,
            WatchCameraMode current, out WatchCameraMode next)
        {
            next = current;
            if (from == to || to == WatchOrbitClass.Unknown)
                return false;
            if (to == WatchOrbitClass.Orbital && current == WatchCameraMode.HorizonLocked)
            {
                next = WatchCameraMode.Free;
                return true;
            }
            if (to == WatchOrbitClass.Surface && current == WatchCameraMode.Free)
            {
                next = WatchCameraMode.HorizonLocked;
                return true;
            }
            return false;
        }

        /// <summary>The mode a fresh watch starts in: HorizonLocked on a Surface path, else Free.</summary>
        internal static WatchCameraMode EntryMode(WatchOrbitClass cls)
        {
            return cls == WatchOrbitClass.Surface ? WatchCameraMode.HorizonLocked : WatchCameraMode.Free;
        }

        private static string Num(double value, string format)
        {
            return double.IsNaN(value) || double.IsInfinity(value) ? "n/a" : value.ToString(format, CultureInfo.InvariantCulture);
        }

        internal static string FormatSwitchLine(WatchCameraMode from, WatchCameraMode to,
            WatchOrbitClass fromClass, WatchOrbitClass toClass, double eccentricity, double periapsisAltitude,
            double periapsisPressureAtm, double altitude, string bodyName, bool farWatch)
        {
            return string.Format(CultureInfo.InvariantCulture,
                "Watch camera switched by orbit: from={0} to={1} class={2}>{3} ecc={4} peAltM={5} pePressAtm={6} altM={7} body={8} farWatch={9}",
                from, to, fromClass, toClass, Num(eccentricity, "F3"), Num(periapsisAltitude, "F0"),
                Num(periapsisPressureAtm, "F5"), Num(altitude, "F0"), bodyName ?? "?", farWatch);
        }

        internal static string FormatClassLine(WatchOrbitClass from, WatchOrbitClass to, WatchCameraMode mode,
            double eccentricity, double periapsisAltitude, double periapsisPressureAtm, double altitude, string bodyName)
        {
            return string.Format(CultureInfo.InvariantCulture,
                "Watch camera orbit class: {0}>{1} mode={2} ecc={3} peAltM={4} pePressAtm={5} altM={6} body={7}",
                from, to, mode, Num(eccentricity, "F3"), Num(periapsisAltitude, "F0"),
                Num(periapsisPressureAtm, "F5"), Num(altitude, "F0"), bodyName ?? "?");
        }
    }
}
