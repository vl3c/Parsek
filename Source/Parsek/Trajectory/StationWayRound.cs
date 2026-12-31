using System;
using TwoBodyOrbit = Parsek.BallisticExtrapolator.TwoBodyOrbit;

namespace Parsek
{
    /// <summary>How far round a body a pushed station is from its recorded place, followed from the undock on: the shorter way
    /// round changes sides where the two stand half a lap apart, and the ship would be on the other side of the body at once.</summary>
    internal sealed class StationWayRound
    {
        private readonly TwoBodyOrbit then, now;
        private readonly double fromUT, startDegrees;
        private readonly Vector3d thenFrom, nowFrom;

        internal readonly Vector3d Axis;

        internal StationWayRound(in TwoBodyOrbit then, in TwoBodyOrbit now, double fromUT)
            : this(then, now, fromUT, fromUT, v => v)
        {
        }

        /// <param name="nowFromUT">The date at which <paramref name="now"/> is read for <paramref name="fromUT"/>.</param>
        /// <param name="asNow">Turns what <paramref name="then"/> says into the frame of <paramref name="now"/>.</param>
        internal StationWayRound(in TwoBodyOrbit then, in TwoBodyOrbit now, double fromUT, double nowFromUT, Func<Vector3d, Vector3d> asNow)
        {
            this.then = then;
            this.now = now;
            this.fromUT = fromUT;
            then.GetStateAtUT(fromUT, out thenFrom, out Vector3d speed);
            thenFrom = asNow(thenFrom);
            speed = asNow(speed);
            nowFrom = now.GetPositionAtUT(nowFromUT);
            Axis = Vector3d.Cross(thenFrom, speed).normalized;
            startDegrees = Round(thenFrom, nowFrom);
        }

        // About Axis, from -180 to 180.
        private double Round(Vector3d from, Vector3d to)
            => Math.Atan2(Vector3d.Dot(Axis, Vector3d.Cross(from, to)), Vector3d.Dot(from, to) - Vector3d.Dot(Axis, from) * Vector3d.Dot(Axis, to))
                * (180.0 / Math.PI);

        // How far a station has gone round since the undock. A lap brings it back to the very place, whatever its orbit.
        private double Flown(in TwoBodyOrbit orbit, Vector3d from, Vector3d at, double ut)
        {
            double laps = (ut - fromUT) / orbit.Period, whole = Math.Floor(laps), degrees = Round(from, at);
            if (degrees < 0.0)
                degrees += 360.0;
            double part = laps - whole;
            if (part < AtTheLap && degrees > 180.0)
                degrees -= 360.0;
            else if (part > 1.0 - AtTheLap && degrees < 180.0)
                degrees += 360.0;
            return degrees + 360.0 * whole;
        }

        // Rounding puts a place at the end of a lap on either side of it.
        private const double AtTheLap = 1e-6;

        /// <summary>By how many degrees about <see cref="Axis"/>, from the one place to the other then, with every whole lap gained or lost since.</summary>
        internal double DegreesAt(double ut, Vector3d thenPlace, Vector3d nowPlace)
            => startDegrees + Flown(now, nowFrom, nowPlace, ut) - Flown(then, thenFrom, thenPlace, ut);
    }
}
