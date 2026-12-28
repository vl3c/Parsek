using System;
using UnityEngine;

namespace Parsek
{
    /// <summary>
    /// How far a loop turns a body-fixed sample from where it was recorded over the ground: seconds of the
    /// body's spin (a longitude shift, <see cref="TrajectoryMath.FrameTransform.ShiftLongitudeDegrees"/>) and,
    /// on the launch side of a window that starts at a tilted moon, the window's turn about that moon's orbit
    /// first (<see cref="LaunchSideTurn"/>). <see cref="LoopTurnBack"/> hands these out and a number of
    /// seconds does not come back out by itself, so a reader cannot take the shift and drop the tilt.
    /// </summary>
    internal readonly struct BodyFixedTurn : IEquatable<BodyFixedTurn>
    {
        private readonly ITiltedTurn tilt;
        private readonly double tiltUT;
        private readonly string bodyName;

        /// <summary>The longitude shift, made after the tilt.</summary>
        internal double Seconds { get; }

        /// <param name="tilt">A turn that <see cref="ITiltedTurn.Tilts"/>, else null.</param>
        /// <param name="tiltUT">The recorded instant the body's ground stands at where the sample is read.</param>
        internal BodyFixedTurn(double seconds, ITiltedTurn tilt = null, double tiltUT = 0.0, string bodyName = null)
        {
            Seconds = seconds;
            this.tilt = tilt != null && tilt.Tilts ? tilt : null;
            this.tiltUT = this.tilt != null ? tiltUT : 0.0;
            this.bodyName = this.tilt != null ? bodyName : null;
        }

        public static implicit operator BodyFixedTurn(double seconds) => new BodyFixedTurn(seconds);

        internal bool Tilts => tilt != null;

        /// <summary>True when a sample stays where it was recorded.</summary>
        internal bool IsNone => Seconds == 0.0 && tilt == null;

        /// <summary>The same turn for a sample drawn as its body stood at <paramref name="ut"/>.</summary>
        internal BodyFixedTurn At(double ut) => tilt == null ? this : new BodyFixedTurn(Seconds, tilt, ut, bodyName);

        /// <summary>The same tilt with another longitude shift.</summary>
        internal BodyFixedTurn WithSeconds(double seconds) => new BodyFixedTurn(seconds, tilt, tiltUT, bodyName);

        /// <summary>This turn for a place over the ground as it stands at <paramref name="drawnUT"/>, back to where it was in
        /// space at the sample's own <paramref name="sampleUT"/>: the ground has turned since, and the tilt is about an axis in
        /// space, read with the ground as it stood under the sample. Pure.</summary>
        internal BodyFixedTurn SinceTheSample(double sampleUT, double drawnUT)
            => At(sampleUT).WithSeconds(Seconds + (drawnUT - sampleUT));

        /// <summary>The tilt alone, in the body's own frame; false without one. Pure.</summary>
        internal bool TryGetTilt(out TrajectoryMath.AxisTurn turn)
        {
            turn = default(TrajectoryMath.AxisTurn);
            return tilt != null && tilt.TiltOf(bodyName, tiltUT, out turn);
        }

        /// <summary>The tilt of a recorded place; unchanged without one. Pure.</summary>
        internal void TiltPlace(ref double latDeg, ref double lonDeg)
        {
            if (TryGetTilt(out TrajectoryMath.AxisTurn turn))
                turn.TurnPlace(ref latDeg, ref lonDeg);
        }

        /// <summary>The place a recorded one is drawn at. Pure.</summary>
        internal void TurnPlace(ref double latDeg, ref double lonDeg, CelestialBody body)
        {
            TiltPlace(ref latDeg, ref lonDeg);
            lonDeg = TrajectoryMath.FrameTransform.ShiftLongitudeDegrees(lonDeg, Seconds, body);
        }

        /// <summary>The recorded place that <see cref="TurnPlace"/> draws at this one. Pure.</summary>
        internal void TurnPlaceBack(ref double latDeg, ref double lonDeg, CelestialBody body)
        {
            lonDeg = TrajectoryMath.FrameTransform.ShiftLongitudeDegrees(lonDeg, -Seconds, body);
            if (TryGetTilt(out TrajectoryMath.AxisTurn turn))
                turn.Inverse().TurnPlace(ref latDeg, ref lonDeg);
        }

        /// <summary>The world place of a recorded one, turned.</summary>
        internal Vector3d WorldPosition(CelestialBody body, double latDeg, double lonDeg, double altitude)
        {
            TurnPlace(ref latDeg, ref lonDeg, body);
            return body.GetWorldSurfacePosition(latDeg, lonDeg, altitude);
        }

        /// <summary>The surface-relative attitude a recorded one is drawn with. Pure.</summary>
        internal Quaternion TurnAttitude(Quaternion srfRel, CelestialBody body)
        {
            if (TryGetTilt(out TrajectoryMath.AxisTurn turn))
                srfRel = TrajectoryMath.PureMultiply(turn.BodyLocalRotation(), srfRel);
            return TrajectoryMath.FrameTransform.ShiftSurfaceRelativeRotation(srfRel, Seconds, body);
        }

        public bool Equals(BodyFixedTurn other)
            => Seconds == other.Seconds && ReferenceEquals(tilt, other.tilt) && tiltUT == other.tiltUT
                && string.Equals(bodyName, other.bodyName, StringComparison.Ordinal);

        public override bool Equals(object obj) => obj is BodyFixedTurn other && Equals(other);
        public override int GetHashCode() => Seconds.GetHashCode();
        public static bool operator ==(BodyFixedTurn a, BodyFixedTurn b) => a.Equals(b);
        public static bool operator !=(BodyFixedTurn a, BodyFixedTurn b) => !a.Equals(b);
    }
}
