using System.Collections.Generic;
using TwoBodyOrbit = Parsek.BallisticExtrapolator.TwoBodyOrbit;

namespace Parsek
{
    internal sealed partial class MoonBend
    {
        /// <summary>Where a ship that another one lets go is against it, as recorded: at the instant its own orbit begins.</summary>
        internal readonly struct Parting
        {
            public readonly double UT;
            public readonly Vector3d Position, Velocity;

            internal Parting(double ut, Vector3d position, Vector3d velocity)
            {
                UT = ut;
                Position = position;
                Velocity = velocity;
            }
        }

        /// <summary>The coast of the ship this one is let go by (<see cref="MoonBends.Rider"/>): it begins there, wherever that one
        /// is then. Null for every ship that begins its coast by itself.</summary>
        public MoonBend Carrier;
        public Parting Parted;

        /// <summary>Whether the recorded path is flown at <see cref="JointUT"/>: not where a coast ends with the record, nor where
        /// one begins on another ship's coast.</summary>
        public bool MeetsTheRecordedPath => !GoesFree && !(Carrier != null && Arrives);

        // `edge` and `wanted`: where it has to pass the moon's edge, and how. What the two pushed each other with changes by the
        // little the aim asks: the ship beside it is on its way to the same edge.
        private bool TryAimFrom(in Aim? carrier, Vector3d edge, Vector3d wanted, ref Aim aim)
        {
            if (!carrier.HasValue || !Carrier.TryStateOn(carrier.Value, Parted.UT, out Vector3d from, out Vector3d moves))
                return false;
            from += Parted.Position;
            moves += Parted.Velocity;
            aim.Position = from;
            aim.Velocity = moves;
            if (GoesFree)
                return !GoesTooLow(from, moves, 0.0);
            if (!UvLambert.Solve(gravParameter, from, Arrives ? edge : jointPosition, EndUT - StartUT, true, Vector3d.Cross(from, moves),
                    out Vector3d leaving, out Vector3d arriving))
                return false;
            aim.Velocity = leaving;
            aim.BurnMetersPerSecond = (leaving - moves).magnitude + (Arrives ? 0.0 : (arriving - jointVelocity).magnitude);
            aim.EdgeStep = Arrives ? (arriving - wanted).magnitude / edgeVelocity.magnitude : 0.0;
            return IsFinite(aim.BurnMetersPerSecond) && IsFinite(aim.EdgeStep);
        }

        /// <summary>Where the ship is on the coast <paramref name="aim"/>, flown as long as recorded. Pure.</summary>
        internal bool TryStateOn(in Aim aim, double ut, out Vector3d position, out Vector3d velocity)
        {
            position = velocity = default;
            if (Burn != null && ut < Burn.UT)
            {
                var flown = new List<KeyValuePair<double, TwoBodyOrbit>>();
                if (!Burn.TryFly(aim.EdgePosition, aim.EdgeVelocity, CrossingUT, gravParameter, out _, out _, flown))
                    return false;
                flown.Find(part => ut <= part.Key).Value.GetStateAtUT(ut, out position, out velocity);
                return true;
            }
            if (!TwoBodyOrbit.TryCreate(aim.Position, aim.Velocity, gravParameter, AimedFromUT, out TwoBodyOrbit orbit))
                return false;
            orbit.GetStateAtUT(ut, out position, out velocity);
            return true;
        }
    }
}
