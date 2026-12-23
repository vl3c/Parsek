using System;
using System.Collections.Generic;
using System.Globalization;

namespace Parsek
{
    // A stand-in's hold for his own recorded flight (design 9.3 / 9.6): the crew row names the owner of the seat, so the owner's resolved end is filed under the stand-in who flew it too; and who takes a held stand-in's place.
    internal partial class KerbalsModule : IResourceModule
    {
        /// <summary>The end of one flight of a seat, resolved under the owner's name, for a
        /// stand-in who flew it.</summary>
        private struct SeatHold
        {
            public string StandIn;
            public string Owner;
            public RecordingMeta Meta;
            public string RecordingId;
            public KerbalEndState EndState;
            public double EndUT;
            public double OpenEndedStartUT;
        }

        private readonly List<SeatHold> seatHolds = new List<SeatHold>();

        /// <summary>
        /// Notes the flight for every stand-in of <paramref name="ownerName"/> its recording
        /// names: in a seat record, or as himself (an EVA recording has no seat to record). Only
        /// members of the owner's chain count, so a crewmate is never held twice and an unlisted
        /// name opens no slot.
        /// </summary>
        private void NoteSeatHolds(string ownerName, RecordingMeta meta, string recordingId,
            KerbalEndState endState, double endUT, double openEndedStartUT)
        {
            KerbalSlot slot;
            if (!slots.TryGetValue(ownerName, out slot) || slot.Chain == null) return;
            List<string> seated;
            seatedStandInsByRecording.TryGetValue(recordingId, out seated);
            HashSet<string> named;
            rawRecordingCrew.TryGetValue(recordingId, out named);
            for (int i = 0; i < slot.Chain.Count; i++)
            {
                string standIn = slot.Chain[i];
                if (string.IsNullOrEmpty(standIn)
                    || string.Equals(standIn, ownerName, StringComparison.Ordinal)) continue;
                if ((seated == null || !seated.Contains(standIn))
                    && (named == null || !named.Contains(standIn))) continue;
                seatHolds.Add(new SeatHold
                {
                    StandIn = standIn, Owner = ownerName, Meta = meta, RecordingId = recordingId,
                    EndState = endState, EndUT = endUT, OpenEndedStartUT = openEndedStartUT
                });
            }
        }

        /// <summary>
        /// Files the noted flights under the stand-ins who flew them. Runs after
        /// <see cref="ResolveChainExits"/>, never before it: an exit waits for a hold of the
        /// stand-in's own, and the ship of an open-ended one may never appear. One who left the
        /// chain is held for nothing. Returns the holds filed.
        /// </summary>
        private int ApplySeatHolds()
        {
            int applied = 0;
            for (int i = 0; i < seatHolds.Count; i++)
            {
                SeatHold h = seatHolds[i];
                if (HasLeftChain(h.StandIn))
                {
                    ParsekLog.Verbose(Tag,
                        $"Stand-in hold skipped: '{h.StandIn}' left the chain of '{h.Owner}' " +
                        $"(recording '{h.RecordingId}' endUT={FormatClockUT(h.EndUT)})");
                    continue;
                }
                ParsekLog.Verbose(Tag,
                    $"Stand-in hold: '{h.StandIn}' flew recording '{h.RecordingId}' in the seat of '{h.Owner}' " +
                    $"and is held to its end like him (endUT={FormatClockUT(h.EndUT)} {h.EndState})");
                MergeHold(h.StandIn, h.Meta, h.RecordingId, h.EndState, false, h.EndUT, double.NaN,
                    h.OpenEndedStartUT, false);
                applied++;
            }
            return applied;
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
        /// stand-in added, for the live-ship passes that ask who is reserved and who takes his
        /// seat. A copy: the map itself keeps owners only.</summary>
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
