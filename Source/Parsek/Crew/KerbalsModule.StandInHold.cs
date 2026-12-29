using System;
using System.Collections.Generic;
using System.Globalization;

namespace Parsek
{
    // A stand-in's hold for his own recorded flight (design 9.3 / 9.6), which the ordinary walk files under his own name; and who takes a held stand-in's place.
    internal partial class KerbalsModule : IResourceModule
    {
        /// <summary>
        /// Whether a hold is a stand-in's: he stands in for somebody (<see cref="FindChainOwner"/>),
        /// or a committed flight's seat record says he did and no saved chain lists him any more (a
        /// quicksave from before he was made). Nobody stands in for a stand-in in a slot of his own.
        /// </summary>
        private bool IsHeldAsStandIn(string kerbalName)
        {
            return FindChainOwner(kerbalName) != null
                || (!HasLeftChain(kerbalName) && seatedFlightEndUT.ContainsKey(kerbalName));
        }

        /// <summary>
        /// Holds every stand-in of <paramref name="ownerName"/> whom the recording of an older build
        /// names as himself, with no seat record, to the owner's own end: the row stays the
        /// owner's, and the stand-in is known to have been aboard. A recorded seat never gets here
        /// under the owner's name. One aboard a ship the player terminated is lost with it.
        /// </summary>
        private void HoldStandInsNamedAboard(string ownerName, RecordingMeta meta, string recordingId,
            KerbalEndState endState, double endUT, double openEndedStartUT, GameAction terminated)
        {
            KerbalSlot slot;
            HashSet<string> named;
            if (!slots.TryGetValue(ownerName, out slot) || slot.Chain == null
                || !rawRecordingCrew.TryGetValue(recordingId, out named)) return;
            for (int i = 0; i < slot.Chain.Count; i++)
            {
                string standIn = slot.Chain[i];
                if (string.IsNullOrEmpty(standIn) || !named.Contains(standIn)
                    || string.Equals(standIn, ownerName, StringComparison.Ordinal)
                    || IsFlightOfAGoneStandIn(standIn, meta, recordingId, endState)) continue;
                bool permanent = false;
                double standInEndUT = endUT, respawnUT = double.NaN;
                ResolveTerminationLoss(terminated, standIn, recordingId, ref permanent, ref standInEndUT, ref respawnUT);
                MergeHold(standIn, meta, recordingId, endState, permanent, standInEndUT, respawnUT,
                    openEndedStartUT, false);
            }
        }

        /// <summary>
        /// Who takes the place of a held stand-in: the active occupant of the seat he covers. Null
        /// when he is not held, stands in for nobody, or nobody covers the seat right now. He is
        /// never a key of the replacement map, which is read backwards to name the owner of a seat.
        /// </summary>
        internal string ResolveHeldStandInReplacement(string kerbalName)
        {
            if (string.IsNullOrEmpty(kerbalName) || !IsReservedNow(kerbalName)) return null;
            string owner = FindChainOwner(kerbalName);
            if (owner == null) return null;
            string occupant = GetActiveOccupant(owner);
            return string.IsNullOrEmpty(occupant)
                || string.Equals(occupant, owner, StringComparison.Ordinal)
                || string.Equals(occupant, kerbalName, StringComparison.Ordinal)
                ? null : occupant;
        }

        /// <summary><paramref name="replacements"/> (owner to active stand-in) with every held
        /// stand-in added, and with a null for a kerbal on a saved flight whom nobody covers, for
        /// the live-ship passes that ask who is reserved and who takes his seat. A copy: the map
        /// itself keeps owners only.</summary>
        internal Dictionary<string, string> WithHeldStandIns(IReadOnlyDictionary<string, string> replacements)
        {
            var all = new Dictionary<string, string>(StringComparer.Ordinal);
            if (replacements != null)
                foreach (var kvp in replacements)
                    all[kvp.Key] = kvp.Value;
            foreach (var slot in slots.Values)
                for (int i = 0; i < slot.Chain.Count; i++)
                {
                    string name = slot.Chain[i];
                    if (string.IsNullOrEmpty(name) || all.ContainsKey(name)) continue;
                    string standIn = ResolveHeldStandInReplacement(name);
                    if (standIn != null) all[name] = standIn;
                }
            foreach (string name in flightSpans.Keys)
                if (!all.ContainsKey(name) && IsOnSavedFlight(name)) all[name] = null;
            return all;
        }

        /// <summary>The stand-in of <paramref name="ownerName"/> among <paramref name="names"/>,
        /// or null: while one of them is in the seat, the seat is taken, also when he was dismissed
        /// and leaves the roster once he is home.</summary>
        internal string FindStandInAmong(string ownerName, ICollection<string> names)
        {
            KerbalSlot slot;
            if (names == null || string.IsNullOrEmpty(ownerName) || !slots.TryGetValue(ownerName, out slot))
                return null;
            for (int i = 0; i < slot.Chain.Count; i++)
                if (!string.IsNullOrEmpty(slot.Chain[i]) && names.Contains(slot.Chain[i]))
                    return slot.Chain[i];
            return null;
        }
    }
}
