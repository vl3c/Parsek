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
    /// A class change waiting out <see cref="WatchCameraOrbitSwitch.HoldSeconds"/>: the class the
    /// readings ask for and the real time its first reading came. <c>Pending</c> Unknown: none.
    /// </summary>
    internal struct WatchOrbitClassHold
    {
        public WatchOrbitClass Pending;
        public float SinceReal;
    }

    /// <summary>What one reading did to the confirmed class (<see cref="WatchCameraOrbitSwitch.StepHold"/>).</summary>
    internal enum WatchOrbitHoldOutcome
    {
        /// <summary>The reading is the confirmed class (or unreadable) and no change waits.</summary>
        Unchanged = 0,
        /// <summary>A change waits for its hold to run out.</summary>
        Holding = 1,
        /// <summary>A reading of the confirmed class came while a change waited: the change is dropped.</summary>
        Cancelled = 2,
        /// <summary>The new class held for the hold time: the class changes.</summary>
        Confirmed = 3,
        /// <summary>A first reading or a landed reading: the class changes at once.</summary>
        Immediate = 4,
    }

    /// <summary>
    /// The watch camera's automatic mode switch (owner ruling 2026-12-14 21:24Z, design-far-watch.md
    /// 7.7): stock's own rule, <c>FlightCamera.GetAutoModeForVessel</c>, read on the watched ghost.
    /// A landed path is Surface; a closed orbit is Orbital when its periapsis is above sea level in
    /// air thinner than 0.01 atm (always on an airless body), else Surface; an open path
    /// (eccentricity 1 or more) is Orbital above half the body's radius, else Surface. A change of
    /// class switches the camera (Surface to HorizonLocked, Orbital to Free) once it has held
    /// <see cref="HoldSeconds"/> (a first or landed reading at once), near and far watch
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
        /// The class of a ghost whose velocity is not read yet (the frame a watch enters it), from
        /// its height alone. A closed orbit's periapsis is never above the ghost, so under sea
        /// level or in air of stock's limit pressure or more the class is Surface whatever the
        /// velocity turns out to be. Anywhere else the height decides nothing: Unknown.
        /// </summary>
        internal static WatchOrbitClass ClassifyByHeight(double altitude, Func<double, double> pressureAtmAt)
        {
            if (double.IsNaN(altitude) || double.IsInfinity(altitude))
                return WatchOrbitClass.Unknown;
            if (altitude < 0.0)
                return WatchOrbitClass.Surface;
            double pressure = pressureAtmAt != null ? pressureAtmAt(altitude) : 0.0;
            return pressure >= StockPressureLimitAtm ? WatchOrbitClass.Surface : WatchOrbitClass.Unknown;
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
        /// Real seconds a new class must hold, read after read, before an ordinary change switches
        /// the camera. The reading is the ghost's interpolated state, and across a recorded seam
        /// (a gap glide, a reseed, the join of two sections) its velocity can be wrong for a few
        /// frames by far more than <see cref="MarginMeters"/> covers: MRW-14's flight of
        /// 2026-12-14 read the docked ship in Mun orbit as <c>ecc=0.136 peAltM=-21266</c> and
        /// 0.1 s later <c>ecc=0.927 peAltM=31132</c> at an orbit-raise gap, so the camera went
        /// to Horizon and back to Free. The same hold covers a path near eccentricity 1, where
        /// stock's rule changes from the periapsis test to the half-radius test with no
        /// hysteresis on the eccentricity. Real time, not game time, so warp does not stretch it;
        /// 0.5 s is far longer than any seam's bad frames and short next to a real change.
        /// </summary>
        internal const float HoldSeconds = 0.5f;

        /// <summary>
        /// The hold under time warp above <see cref="LongHoldAboveWarp"/>. There a whole capture
        /// fits in a couple of real seconds: V's Steam rewatch 2026-12-15 went Free, Horizon,
        /// Free, Horizon in 4 s around the Mun (Horizon lasted 2.05 s, and 1.65 s at Minmus), each
        /// switch undone before its 2 s ease had ended. A class that does not outlast the ease is
        /// not shown; the one the ghost settles in is.
        /// </summary>
        internal const float WarpHoldSeconds = 2.5f;

        /// <summary>The warp rate above which <see cref="WarpHoldSeconds"/> applies.</summary>
        internal const float LongHoldAboveWarp = 10f;

        /// <summary>The hold an ordinary change needs at this frame's warp rate.</summary>
        internal static float HoldSecondsAt(float warpRate)
        {
            return warpRate > LongHoldAboveWarp ? WarpHoldSeconds : HoldSeconds;
        }

        /// <summary>
        /// The confirmed class's step with the hold (<see cref="HoldSeconds"/>):
        /// <paramref name="confirmed"/> is the class the camera follows, <paramref name="stepped"/>
        /// this frame's <see cref="StepClass"/> from it. A first reading (confirmed Unknown) and a
        /// landed reading change the class at once; any other change starts a hold and confirms
        /// on a reading of the new class once it has held <paramref name="holdSeconds"/>
        /// (<see cref="HoldSecondsAt"/>) of real time;
        /// a reading of the confirmed class in between cancels it; an unreadable reading keeps
        /// the hold as it is. Returns the outcome; the caller takes <paramref name="stepped"/> as
        /// the new class on Confirmed and Immediate only. <paramref name="heldSeconds"/> is the
        /// time the change held (Holding, Cancelled, Confirmed), else 0.
        /// </summary>
        internal static WatchOrbitHoldOutcome StepHold(ref WatchOrbitClassHold hold, WatchOrbitClass confirmed,
            WatchOrbitClass stepped, bool landed, bool readable, float nowReal, float holdSeconds, out float heldSeconds)
        {
            heldSeconds = 0f;
            if (!readable || stepped == WatchOrbitClass.Unknown)
            {
                if (hold.Pending == WatchOrbitClass.Unknown)
                    return WatchOrbitHoldOutcome.Unchanged;
                heldSeconds = nowReal - hold.SinceReal;
                return WatchOrbitHoldOutcome.Holding;
            }
            if (stepped == confirmed)
            {
                if (hold.Pending == WatchOrbitClass.Unknown)
                    return WatchOrbitHoldOutcome.Unchanged;
                heldSeconds = nowReal - hold.SinceReal;
                hold = default(WatchOrbitClassHold);
                return WatchOrbitHoldOutcome.Cancelled;
            }
            if (confirmed == WatchOrbitClass.Unknown || landed)
            {
                hold = default(WatchOrbitClassHold);
                return WatchOrbitHoldOutcome.Immediate;
            }
            if (hold.Pending != stepped)
            {
                hold.Pending = stepped;
                hold.SinceReal = nowReal;
            }
            heldSeconds = nowReal - hold.SinceReal;
            // A NaN clock never confirms: the hold waits for a readable time.
            if (heldSeconds >= holdSeconds)
            {
                hold = default(WatchOrbitClassHold);
                return WatchOrbitHoldOutcome.Confirmed;
            }
            return WatchOrbitHoldOutcome.Holding;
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

        /// <summary>
        /// Watch frames after a fresh entry in which the ghost's first reading may still place the
        /// entry framing again (MRW-14's flight of 2026-12-15 read it 0.13 s after the entry).
        /// </summary>
        internal const int EntryFramingFrames = 30;

        /// <summary>
        /// Why the entry framing may no longer be placed again while the ghost's class is unread,
        /// or null while it may. A reading can be missing for a minute and more: a ghost on
        /// recorded points more than <see cref="GhostSurfaceVelocity.MaxBracketSeconds"/> apart
        /// has no velocity. Under the rewatch's entry curtain nothing is on screen yet, so the
        /// framing stays open.
        /// </summary>
        internal static string EntryFramingCloseReason(int framesUnread, bool playerInput, bool curtainDrawn)
        {
            if (curtainDrawn)
                return null;
            if (playerInput)
                return "player-input";
            return framesUnread > EntryFramingFrames ? "late" : null;
        }

        /// <summary>
        /// A mode change at the first reading after the watch moved to another ship is a cut, with
        /// nothing eased (owner 2026-12-23), while the picture is that fresh. A reading that comes
        /// later changes a view the player already looks at, so it eases.
        /// </summary>
        internal static bool IsGhostSwitchCut(bool firstReadingAfterSwitch, int framesSinceSwitch)
        {
            return firstReadingAfterSwitch && framesSinceSwitch <= EntryFramingFrames;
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
            double eccentricity, double periapsisAltitude, double periapsisPressureAtm, double altitude, string bodyName,
            double heldSeconds)
        {
            return string.Format(CultureInfo.InvariantCulture,
                "Watch camera orbit class: {0}>{1} mode={2} ecc={3} peAltM={4} pePressAtm={5} altM={6} body={7} heldS={8}",
                from, to, mode, Num(eccentricity, "F3"), Num(periapsisAltitude, "F0"),
                Num(periapsisPressureAtm, "F5"), Num(altitude, "F0"), bodyName ?? "?", Num(heldSeconds, "F2"));
        }

        internal static string FormatHoldCancelledLine(WatchOrbitClass confirmed, WatchOrbitClass dropped,
            WatchCameraMode mode, double heldSeconds, double holdSeconds, double eccentricity, double periapsisAltitude,
            double altitude, string bodyName)
        {
            return string.Format(CultureInfo.InvariantCulture,
                "Watch camera orbit class change cancelled: {0}>{1} dropped after heldS={2} (hold {3}s), reading {0} again mode={4} ecc={5} peAltM={6} altM={7} body={8}",
                confirmed, dropped, Num(heldSeconds, "F2"), Num(holdSeconds, "F2"),
                mode, Num(eccentricity, "F3"), Num(periapsisAltitude, "F0"), Num(altitude, "F0"), bodyName ?? "?");
        }
    }
}
