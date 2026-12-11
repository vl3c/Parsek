using System;
using System.Collections.Generic;
using System.Globalization;

namespace Parsek
{
    /// <summary>
    /// A ground-science station as the pre-rewind capture and the restored-world carry know it:
    /// the recorded controller part persistentId and the recorded guid of the controller's
    /// vessel. A persistentId is baked into the craft, so a second station of the same craft,
    /// or a Re-Fly that deploys the station again, carries the same controller pid; the vessel
    /// guid is fresh per vessel and tells them apart. <see cref="Guid.Empty"/> is an unknown
    /// guid: it matches by pid alone, and only when exactly one stored station has that pid
    /// (the launch-identity rule: a pid match counts unless the guids conclusively differ).
    /// </summary>
    internal struct ClusterStationKey : IEquatable<ClusterStationKey>
    {
        public readonly uint ControllerPid;
        public readonly Guid VesselGuid;

        public ClusterStationKey(uint controllerPid, Guid vesselGuid)
        {
            ControllerPid = controllerPid;
            VesselGuid = vesselGuid;
        }

        public bool Equals(ClusterStationKey other)
            => ControllerPid == other.ControllerPid && VesselGuid == other.VesselGuid;

        public override bool Equals(object obj) => obj is ClusterStationKey other && Equals(other);

        public override int GetHashCode() => unchecked((int)ControllerPid * 397) ^ VesselGuid.GetHashCode();

        /// <summary>Pure: same controller pid and guids that do not conclusively differ.</summary>
        internal bool SameStation(ClusterStationKey other)
            => ControllerPid == other.ControllerPid
                && (VesselGuid == Guid.Empty || other.VesselGuid == Guid.Empty || VesselGuid == other.VesselGuid);

        /// <summary>A guid text (any <see cref="Guid"/> format), or <see cref="Guid.Empty"/>.</summary>
        internal static Guid ParseGuid(string text)
            => Guid.TryParse((text ?? "").Trim(), out Guid g) ? g : Guid.Empty;

        /// <summary>
        /// Pure: the stored station <paramref name="wanted"/> names: the exact key, else the one
        /// stored station that is <see cref="SameStation"/> with it. Two or more such stations
        /// (an unknown guid over a shared pid) find none.
        /// </summary>
        internal static bool TryFind<T>(IDictionary<ClusterStationKey, T> map, ClusterStationKey wanted, out T value)
            => TryFind(map, wanted, out _, out value);

        /// <summary>As <see cref="TryFind{T}(IDictionary{ClusterStationKey, T}, ClusterStationKey, out T)"/>,
        /// also naming the stored key found.</summary>
        internal static bool TryFind<T>(IDictionary<ClusterStationKey, T> map, ClusterStationKey wanted,
            out ClusterStationKey foundKey, out T value)
        {
            foundKey = default(ClusterStationKey);
            value = default(T);
            if (map == null || wanted.ControllerPid == 0)
                return false;
            if (map.TryGetValue(wanted, out value))
            {
                foundKey = wanted;
                return true;
            }
            int found = 0;
            KeyValuePair<ClusterStationKey, T> match = default(KeyValuePair<ClusterStationKey, T>);
            foreach (KeyValuePair<ClusterStationKey, T> kv in map)
            {
                if (!kv.Key.SameStation(wanted))
                    continue;
                if (++found > 1)
                    break;
                match = kv;
            }
            if (found != 1)
            {
                value = default(T);
                return false;
            }
            foundKey = match.Key;
            value = match.Value;
            return true;
        }

        /// <summary>Pure: a stable order (pid, then guid text) for saves and logs.</summary>
        internal static int Compare(ClusterStationKey a, ClusterStationKey b)
        {
            int byPid = a.ControllerPid.CompareTo(b.ControllerPid);
            return byPid != 0 ? byPid
                : string.CompareOrdinal(a.VesselGuid.ToString("N", CultureInfo.InvariantCulture),
                    b.VesselGuid.ToString("N", CultureInfo.InvariantCulture));
        }

        public override string ToString()
            => ControllerPid.ToString(CultureInfo.InvariantCulture) + "/"
                + (VesselGuid == Guid.Empty ? "?" : VesselGuid.ToString("N", CultureInfo.InvariantCulture));
    }
}
