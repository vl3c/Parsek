using System;
using System.Collections.Generic;

namespace Parsek
{
    /// <summary>
    /// The orbits of the stations that looped ships are on their way from (<see cref="StationLeaveCoast"/>), as they were at the
    /// undock, or null for a ship that left on its own path: a loop that is built anew meanwhile puts the ship on the same path
    /// again, wherever the station has gone since. For one that circles from beside its station also how far beside its own
    /// orbit that wait began (<see cref="LoopCircling"/>), which hangs on how the station was turned then.
    /// </summary>
    internal static class StationsLeft
    {
        private const int Kept = 256;
        private static readonly Dictionary<(string id, long undock), (OrbitSegment? orbit, Vector3d? aside)> orbits =
            new Dictionary<(string id, long undock), (OrbitSegment? orbit, Vector3d? aside)>();

        private static (string, long) Key(string recordingId, double undockUT) => (recordingId, (long)Math.Round(undockUT * 10.0));

        internal static void Note(string recordingId, double undockUT, OrbitSegment? orbit, Vector3d? aside = null)
        {
            (string id, long undock) key = Key(recordingId, undockUT);
            if (orbits.Count >= Kept && !orbits.ContainsKey(key))
            {
                (string id, long undock) oldest = (null, long.MaxValue);
                foreach ((string id, long undock) k in orbits.Keys)
                    if (k.undock < oldest.undock)
                        oldest = k;
                orbits.Remove(oldest);
            }
            orbits[key] = (orbit, aside);
        }

        internal static bool TryGet(string recordingId, double undockUT, out OrbitSegment? orbit, out Vector3d? aside)
        {
            bool found = orbits.TryGetValue(Key(recordingId, undockUT), out (OrbitSegment? orbit, Vector3d? aside) left);
            orbit = left.orbit;
            aside = left.aside;
            return found;
        }

        internal static int CountForTesting => orbits.Count;

        /// <summary>The ship is yet to undock: a loaded save can have gone back to before it.</summary>
        internal static void Drop(string recordingId, double undockUT) => orbits.Remove(Key(recordingId, undockUT));

        /// <summary>Another save's ships are not under way in this one.</summary>
        internal static void Forget() => orbits.Clear();
    }
}
