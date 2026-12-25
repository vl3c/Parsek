using System;
using TwoBodyOrbit = Parsek.BallisticExtrapolator.TwoBodyOrbit;

namespace Parsek.Reaim
{
    /// <summary>
    /// From which sides a planet's recorded way in can be reached. A launch turns that way in about the planet's
    /// pole until it lies along the path of its window (<see cref="OrbitArrivalTurn"/>), and a turn about the pole
    /// changes no height: a path that comes in too steeply from above or below would then leave the planet where
    /// the way in begins. That depends on nothing but how steeply it comes in, so a search can ask it of a path
    /// before one is drawn. The default knows nothing and lets every path pass. Pure.
    /// </summary>
    internal readonly struct ArrivalSide : IEquatable<ArrivalSide>
    {
        // The drawn path ends at the edge and not at the centre, which turns its last direction by a few degrees
        // (3.5 measured on the way from a small planet to Kerbin).
        private const double Room = 0.15;

        /// <summary>The direction from the planet to where the way in begins, by its parts along the ship's
        /// speed there seen from the pole, and up the pole.</summary>
        internal readonly double Along, Up;

        private ArrivalSide(double along, double up)
        {
            Along = along;
            Up = up;
        }

        internal bool IsKnown => Along != 0.0 || Up != 0.0;

        /// <summary>The recorded way in: the ship's place and speed relative to the planet at its edge, z up the
        /// pole. The default when it cannot be turned at all, or leaves the planet there itself.</summary>
        internal static ArrivalSide Of(Vector3d position, Vector3d velocity)
        {
            double level = Math.Sqrt(velocity.x * velocity.x + velocity.y * velocity.y), far = position.magnitude;
            if (!(level > 0.0) || !(far > 0.0))
                return default;
            var side = new ArrivalSide(
                (position.x * velocity.x + position.y * velocity.y) / (level * far), position.z / far);
            return side.Meets(velocity) ? side : default;
        }

        internal static ArrivalSide Of(OrbitSegment wayIn, double mu, double atUT)
        {
            if (!TwoBodyOrbit.TryCreateFromSegmentStoredFrame(wayIn, mu, out TwoBodyOrbit orbit))
                return default;
            orbit.GetStateAtUT(atUT, out Vector3d position, out Vector3d velocity);
            return Of(position, velocity);
        }

        /// <summary>True when the way in, turned to it, begins where a ship that comes in with this speed far
        /// away reaches the planet.</summary>
        internal bool Meets(Vector3d vInfinity)
        {
            if (!IsKnown)
                return true;
            double level = Math.Sqrt(vInfinity.x * vInfinity.x + vInfinity.y * vInfinity.y), speed = vInfinity.magnitude;
            return Math.Atan2(Math.Abs(vInfinity.z), level) * (180.0 / Math.PI) <= OrbitArrivalTurn.MaxVinfLatitudeDeg
                && Along * level + Up * vInfinity.z < -Room * speed;
        }

        public bool Equals(ArrivalSide o) => Along.Equals(o.Along) && Up.Equals(o.Up);

        public override bool Equals(object obj) => obj is ArrivalSide o && Equals(o);

        public override int GetHashCode() => Along.GetHashCode() ^ (Up.GetHashCode() * 31);
    }
}
