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
    /// <para>On a planet that turns too slowly to wait for (<see cref="LandingTurnHold.Terms.EveryWindowTurns"/>) a
    /// landing's way in is turned to its ground instead, whatever path it came on (<see cref="OverItsGround"/>). Then the
    /// time of arrival alone says where it begins, and a path has to come in on that side.</para>
    /// </summary>
    internal readonly struct ArrivalSide : IEquatable<ArrivalSide>
    {
        // The drawn path ends at the edge and not at the centre, which turns its last direction by a few degrees
        // (3.5 measured on the way from a small planet to Kerbin).
        private const double Room = 0.15;

        /// <summary>The direction from the planet to where the way in begins, by its parts along the ship's
        /// speed there seen from the pole, and up the pole.</summary>
        internal readonly double Along, Up;

        // A way in that turns with the ground: where it began, one long, and when, and how long the ground takes to go round.
        private readonly Vector3d place;
        private readonly double atUT, daySeconds;

        private ArrivalSide(double along, double up, Vector3d place = default, double atUT = 0.0, double daySeconds = 0.0)
        {
            Along = along;
            Up = up;
            this.place = place;
            this.atUT = atUT;
            this.daySeconds = daySeconds;
        }

        private bool TurnsWithTheGround => daySeconds != 0.0;

        /// <summary>The numbers that tell one side from another.</summary>
        internal double[] TellsApart => new[] { Along, Up, place.x, place.y, atUT, daySeconds };

        internal bool IsKnown => Along != 0.0 || Up != 0.0 || TurnsWithTheGround;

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

        /// <summary>The way in of a landing that is turned to its ground: the recorded one, in the frame orbits are stored in
        /// (z up the pole), <paramref name="daySeconds"/> negative on a planet that turns backwards. The default when it leaves
        /// the planet there itself.</summary>
        internal static ArrivalSide OverItsGround(Vector3d position, Vector3d velocity, double atUT, double daySeconds)
        {
            Vector3d from = position.normalized;
            bool comesIn = Vector3d.Dot(from, velocity) < -Room * velocity.magnitude;
            return comesIn && daySeconds != 0.0 && !double.IsNaN(daySeconds) && !double.IsInfinity(daySeconds)
                ? new ArrivalSide(0.0, from.z, from, atUT, daySeconds) : default;
        }

        internal static ArrivalSide OverItsGround(OrbitSegment wayIn, double mu, double atUT, double daySeconds)
        {
            if (!TwoBodyOrbit.TryCreateFromSegmentStoredFrame(wayIn, mu, out TwoBodyOrbit orbit))
                return default;
            orbit.GetStateAtUT(atUT, out Vector3d position, out Vector3d velocity);
            return OverItsGround(position, velocity, atUT, daySeconds);
        }

        /// <summary>True when the way in, turned to it, begins where a ship that comes in at <paramref name="arrivalUT"/> with
        /// this speed far away reaches the planet.</summary>
        internal bool Meets(Vector3d vInfinity, double arrivalUT = double.NaN)
        {
            if (!IsKnown)
                return true;
            if (TurnsWithTheGround)
            {
                double turned = 2.0 * Math.PI * ((arrivalUT - atUT) / daySeconds % 1.0), c = Math.Cos(turned), s = Math.Sin(turned);
                var begins = new Vector3d(place.x * c - place.y * s, place.x * s + place.y * c, place.z);
                return IsLevelEnough(vInfinity) && Vector3d.Dot(begins, vInfinity) < -Room * vInfinity.magnitude;
            }
            double level = Math.Sqrt(vInfinity.x * vInfinity.x + vInfinity.y * vInfinity.y), speed = vInfinity.magnitude;
            return IsLevelEnough(vInfinity)
                && Along * level + Up * vInfinity.z < -Room * speed;
        }

        private static bool IsLevelEnough(Vector3d vInfinity)
            => Math.Atan2(Math.Abs(vInfinity.z), Math.Sqrt(vInfinity.x * vInfinity.x + vInfinity.y * vInfinity.y)) * (180.0 / Math.PI)
                <= OrbitArrivalTurn.MaxVinfLatitudeDeg;

        public bool Equals(ArrivalSide o) => Along.Equals(o.Along) && Up.Equals(o.Up)
            && place.x.Equals(o.place.x) && place.y.Equals(o.place.y) && atUT.Equals(o.atUT) && daySeconds.Equals(o.daySeconds);

        public override bool Equals(object obj) => obj is ArrivalSide o && Equals(o);

        public override int GetHashCode() => Along.GetHashCode() ^ (Up.GetHashCode() * 31);
    }
}
