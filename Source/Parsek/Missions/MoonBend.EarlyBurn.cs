using System.Collections.Generic;
using TwoBodyOrbit = Parsek.BallisticExtrapolator.TwoBodyOrbit;

namespace Parsek
{
    internal sealed partial class MoonBend
    {
        /// <summary>
        /// What a ship flew between the moon's edge and a big burn soon after it, on its way home. A launch flies it with the moon,
        /// as recorded, makes the burn at its recorded instant, and only the coast after that is aimed: the few minutes before it
        /// could not turn the ship. The burn takes up what the aim asks there, so it stays one burn of about its size.
        /// (<see cref="Reaim.TourLeadOut"/> is the same past a planet.) Immutable.
        /// </summary>
        internal sealed class EarlyBurn
        {
            // The recorded changes of speed, in order; the last one is the big burn.
            private readonly double[] atUT;
            private readonly Vector3d[] burns;

            internal EarlyBurn(List<double> atUT, List<Vector3d> burns)
            {
                this.atUT = atUT.ToArray();
                this.burns = burns.ToArray();
            }

            internal double UT => atUT[atUT.Length - 1];
            internal Vector3d Recorded => burns[burns.Length - 1];

            /// <summary>From the edge to right before the burn, with <paramref name="flown"/> the orbits on the way and until when
            /// each is flown.</summary>
            internal bool TryFly(
                Vector3d edgePosition, Vector3d edgeVelocity, double edgeUT, double gravParameter, out Vector3d position,
                out Vector3d velocity, List<KeyValuePair<double, TwoBodyOrbit>> flown = null)
            {
                position = edgePosition;
                velocity = edgeVelocity;
                double at = edgeUT;
                for (int k = 0; k < atUT.Length; k++)
                {
                    if (!TwoBodyOrbit.TryCreate(position, velocity, gravParameter, at, out TwoBodyOrbit orbit))
                        return false;
                    at = atUT[k];
                    orbit.GetStateAtUT(at, out position, out velocity);
                    flown?.Add(new KeyValuePair<double, TwoBodyOrbit>(at, orbit));
                    if (k < atUT.Length - 1)
                        velocity += burns[k];
                }
                return true;
            }

            internal IEnumerable<double> Numbers()
            {
                for (int k = 0; k < atUT.Length; k++)
                {
                    yield return atUT[k];
                    yield return burns[k].x;
                    yield return burns[k].y;
                    yield return burns[k].z;
                }
            }
        }

        /// <summary>The burn the ship makes soon after the moon's edge and keeps; null for every other coast.</summary>
        public EarlyBurn Burn;

        /// <summary>Where the coast that is aimed begins: the ship's clock changes after it.</summary>
        internal double AimedFromUT => Burn?.UT ?? StartUT;

        // The orbits between the moon's edge and that burn.
        private bool TryAddUntilTheBurn(in Aim aim, string planetName, List<OrbitSegment> into)
        {
            var flown = new List<KeyValuePair<double, TwoBodyOrbit>>();
            if (!Burn.TryFly(aim.EdgePosition, aim.EdgeVelocity, CrossingUT, gravParameter, out _, out _, flown))
                return false;
            double from = CrossingUT;
            foreach (KeyValuePair<double, TwoBodyOrbit> part in flown)
            {
                if (!(part.Key > from))
                    continue;
                if (!TryWriteSegment(part.Value, planetName, from, part.Key, out OrbitSegment segment))
                    return false;
                into.Add(segment);
                from = part.Key;
            }
            return true;
        }
    }
}
