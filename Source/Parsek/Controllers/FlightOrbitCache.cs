using System.Collections.Generic;

namespace Parsek
{
    /// <summary>
    /// The playback orbits kept between frames. A leg is a row and one of its orbit segments
    /// (<c>index * 10000 + segIdx</c>), and one leg has several orbits: a launch aimed again flies its own, and
    /// launches of one row that are under way together stand on the leg in the same frame. An orbit is found by its
    /// leg and its elements, never by the leg alone, so no launch is given another's (todo
    /// LOOP-OLDER-LAUNCH-ON-NEWER-ORBIT). The newest used stands first; past <see cref="KeptPerLeg"/> the one not
    /// used for longest goes. A drawn ghost holds its orbit itself (<c>GhostPosEntry.orbit</c>).
    /// </summary>
    internal sealed class FlightOrbitCache
    {
        internal const int KeptPerLeg = 8;

        private readonly Dictionary<long, List<KeyValuePair<OrbitCacheElements, Orbit>>> legs =
            new Dictionary<long, List<KeyValuePair<OrbitCacheElements, Orbit>>>();

        internal bool TryGet(long leg, OrbitSegment segment, out Orbit orbit)
        {
            orbit = null;
            if (!legs.TryGetValue(leg, out List<KeyValuePair<OrbitCacheElements, Orbit>> kept))
                return false;
            for (int i = 0; i < kept.Count; i++)
            {
                if (!kept[i].Key.Matches(segment))
                    continue;
                KeyValuePair<OrbitCacheElements, Orbit> found = kept[i];
                for (; i > 0; i--)
                    kept[i] = kept[i - 1];
                kept[0] = found;
                orbit = found.Value;
                return true;
            }
            return false;
        }

        /// <summary>Keeps an orbit <see cref="TryGet"/> did not find. Returns how many the leg has now.</summary>
        internal int Add(long leg, OrbitSegment segment, Orbit orbit)
        {
            if (!legs.TryGetValue(leg, out List<KeyValuePair<OrbitCacheElements, Orbit>> kept))
                legs[leg] = kept = new List<KeyValuePair<OrbitCacheElements, Orbit>>(1);
            if (kept.Count == KeptPerLeg)
                kept.RemoveAt(KeptPerLeg - 1);
            kept.Insert(0, new KeyValuePair<OrbitCacheElements, Orbit>(OrbitCacheElements.From(segment), orbit));
            return kept.Count;
        }

        internal bool Remove(long leg) => legs.Remove(leg);

        internal void Clear() => legs.Clear();
    }
}
