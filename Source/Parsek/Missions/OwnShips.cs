using System;
using System.Collections.Generic;

namespace Parsek
{
    /// <summary>
    /// The ships and kerbals that came with a flight, told by where each recording of its tree came from
    /// (<see cref="MissionTripReader.ReadOwnShips"/>): they fly along at every launch, so meeting one of them asks for
    /// nothing. A vessel of another flight is none of them, though its own recordings lie in the tree too: a station the
    /// ship docked with, or a ship that came to fetch the crew. Nor is one that cannot be told apart from such a vessel.
    /// But a ship the crew went over to and brought down itself counts as its own: the flight moved it away from where they
    /// met, so no launch can find it there (rules file, the table of clocks).
    /// </summary>
    internal sealed class OwnShips
    {
        // True for a recording of a ship of the flight, false for one of a vessel of another flight.
        private readonly Dictionary<string, bool> byRecording = new Dictionary<string, bool>(StringComparer.Ordinal);
        private readonly List<KeyValuePair<uint, string>> ships = new List<KeyValuePair<uint, string>>();
        private readonly List<KeyValuePair<uint, string>> others = new List<KeyValuePair<uint, string>>();

        private readonly List<KeyValuePair<uint, string>> unknown = new List<KeyValuePair<uint, string>>();

        /// <summary>The vessel may be a station the flight began docked to: none of its recordings makes it a ship of the flight,
        /// not even that of the docked pair, which bears the same pid. Told before any <see cref="Add"/>.</summary>
        internal void AddUnknown(Recording rec)
        {
            if (rec.VesselPersistentId != 0)
                unknown.Add(new KeyValuePair<uint, string>(rec.VesselPersistentId, rec.RecordedVesselGuid));
        }

        internal bool IsUnknown(uint pid, string guid) => Names(unknown, pid, guid);

        internal void Add(Recording rec, bool own)
        {
            byRecording[rec.RecordingId] = own;
            if (rec.VesselPersistentId != 0)
                (own ? ships : others).Add(new KeyValuePair<uint, string>(rec.VesselPersistentId, rec.RecordedVesselGuid));
        }

        /// <summary>Whether the vessel is a ship of the flight: by its recording <paramref name="recordingId"/> where that tells,
        /// else by who it is. A pid alone is never enough where the launches differ: every launch of a craft bears the same. Pure.</summary>
        internal bool Has(string recordingId, uint pid, string guid)
        {
            if (!string.IsNullOrEmpty(recordingId) && byRecording.TryGetValue(recordingId, out bool own))
                return own;
            return Names(ships, pid, guid);
        }

        /// <summary>Whether the vessel is known to be of another flight. False for one that cannot be told: not the reverse of
        /// <see cref="Has"/>. Pure.</summary>
        internal bool HasNot(string recordingId, uint pid, string guid)
        {
            if (!string.IsNullOrEmpty(recordingId) && byRecording.TryGetValue(recordingId, out bool own))
                return !own;
            return !Names(ships, pid, guid) && Names(others, pid, guid);
        }

        /// <summary>The pids of the ships of the flight, without one that a vessel of another flight, or one that may be, bears too. Pure.</summary>
        internal HashSet<uint> Pids()
        {
            var pids = new HashSet<uint>();
            foreach (KeyValuePair<uint, string> ship in ships)
                if (!others.Exists(o => o.Key == ship.Key) && !unknown.Exists(o => o.Key == ship.Key))
                    pids.Add(ship.Key);
            return pids;
        }

        private static bool Names(List<KeyValuePair<uint, string>> vessels, uint pid, string guid)
            => pid != 0 && vessels.Exists(s => MissionPeriodicity.IsSameAnchorIdentity(s.Key, s.Value, pid, guid));
    }
}
