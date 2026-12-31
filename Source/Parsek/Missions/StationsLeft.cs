using System;
using System.Collections.Generic;
using System.Globalization;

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
        private const string NodeName = "LEFT";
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

        /// <summary>Writes what each ship under way at <paramref name="nowUT"/> left by: the last undock of a recording.</summary>
        internal static int SaveInto(ConfigNode parent, double nowUT)
        {
            var last = new Dictionary<string, long>(StringComparer.Ordinal);
            foreach ((string id, long undock) key in orbits.Keys)
                if (key.undock <= nowUT * 10.0 && (!last.TryGetValue(key.id, out long undock) || key.undock > undock))
                    last[key.id] = key.undock;
            foreach (KeyValuePair<string, long> left in last)
            {
                ConfigNode node = parent.AddNode(NodeName);
                node.AddValue("recording", left.Key);
                node.AddValue("undock", left.Value.ToString(CultureInfo.InvariantCulture));
                (OrbitSegment? orbit, Vector3d? aside) by = orbits[(left.Key, left.Value)];
                if (by.orbit is OrbitSegment orbit)
                    TrajectoryTextSidecarCodec.SerializeOrbitSegment(node, orbit, CultureInfo.InvariantCulture);
                if (by.aside is Vector3d aside)
                    node.AddValue("aside", string.Format(CultureInfo.InvariantCulture, "{0:R},{1:R},{2:R}", aside.x, aside.y, aside.z));
            }
            return last.Count;
        }

        internal static int LoadFrom(ConfigNode parent)
        {
            int read = 0;
            foreach (ConfigNode node in parent?.GetNodes(NodeName) ?? new ConfigNode[0])
            {
                if (string.IsNullOrEmpty(node.GetValue("recording"))
                    || !long.TryParse(node.GetValue("undock"), NumberStyles.Integer, CultureInfo.InvariantCulture, out long undock))
                    continue;
                ConfigNode orbit = node.GetNode("ORBIT_SEGMENT");
                orbits[(node.GetValue("recording"), undock)] = (orbit == null ? (OrbitSegment?)null
                    : TrajectoryTextSidecarCodec.DeserializeOrbitSegment(orbit, NumberStyles.Float, CultureInfo.InvariantCulture),
                    ReadAside(node.GetValue("aside")));
                read++;
            }
            return read;
        }

        private static Vector3d? ReadAside(string text)
        {
            string[] parts = text?.Split(',');
            return parts != null && parts.Length == 3
                && double.TryParse(parts[0], NumberStyles.Float, CultureInfo.InvariantCulture, out double x)
                && double.TryParse(parts[1], NumberStyles.Float, CultureInfo.InvariantCulture, out double y)
                && double.TryParse(parts[2], NumberStyles.Float, CultureInfo.InvariantCulture, out double z)
                ? new Vector3d(x, y, z) : (Vector3d?)null;
        }

        /// <summary>Another save's ships are not under way in this one.</summary>
        internal static void Forget() => orbits.Clear();
    }
}
