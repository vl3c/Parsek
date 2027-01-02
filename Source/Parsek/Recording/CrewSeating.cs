using System;
using System.Collections.Generic;

namespace Parsek
{
    /// <summary>One kerbal in one seat of a recorded ship. Never changed once made.</summary>
    internal sealed class CabinSeat
    {
        internal uint PartPid;
        /// <summary>Stock's seat number in the part's interior; -1 when stock had not seated the kerbal.</summary>
        internal int Seat = -1;
        /// <summary>The own name of the kerbal who sits here. In a layout that does not say so
        /// (<see cref="CrewSeating.NamesStandIns"/>) it can be the kerbal a stand-in sits here for.</summary>
        internal string Kerbal;
        /// <summary>For a stand-in the kerbal whose place it holds, whose name the ship snapshots write; else null.</summary>
        internal string StandsInFor;

        /// <summary>The name the ship snapshots write for this seat.</summary>
        internal string SnapshotName => StandsInFor ?? Kerbal;
    }

    /// <summary>
    /// Who sits where on a recorded ship from <see cref="UT"/> until the next entry: the whole crew,
    /// not the change (owner ruling 2026-12-24: a small list of its own for the cabin view, which
    /// affects nothing else). Never changed once it is in a list. Saved as a LAYOUT child of the
    /// optional CREW_SEATS node of the recording metadata (<see cref="CrewSeatingCodec"/>).
    /// </summary>
    internal sealed class CrewSeating
    {
        internal double UT;
        /// <summary>Sorted by part, then seat; empty when nobody is aboard.</summary>
        internal List<CabinSeat> Seats = new List<CabinSeat>();
        /// <summary>Every seat has its kerbal's own name. False for a layout written before stand-ins were
        /// named, whose seats <see cref="CrewOwnNames"/> reads.</summary>
        internal bool NamesStandIns;
        /// <summary>A LAYOUT node this build cannot read, written back unchanged; nobody reads it.</summary>
        internal ConfigNode Raw;

        internal bool IsRaw => Raw != null;

        internal CrewSeating From(double ut) => new CrewSeating { UT = ut, Seats = Seats, NamesStandIns = NamesStandIns };
    }

    /// <summary>What <see cref="CrewSeatingList.Record"/> did.</summary>
    internal enum CrewSeatingChange
    {
        None,
        /// <summary>The last entry got the seat numbers stock had not given out yet.</summary>
        Completed,
        Added,
        /// <summary>The list is full; the layout is not recorded.</summary>
        Full
    }

    /// <summary>
    /// Pure operations on <see cref="Recording.CrewSeatings"/>, in UT order; a null list means none.
    /// </summary>
    internal static class CrewSeatingList
    {
        internal const int MaxLayoutsPerRecording = 1000;
        /// <summary>A seat number from here on is a damaged value and reads as "no seat known".</summary>
        internal const int MaxSeatsPerPart = 200;

        /// <summary>Sorts what was read off a ship by part, then seat; unseated crew keep their order.</summary>
        internal static List<CabinSeat> Sorted(List<CabinSeat> seats)
        {
            var sorted = new List<CabinSeat>(seats);
            for (int i = 1; i < sorted.Count; i++)
            {
                CabinSeat moving = sorted[i];
                int to = i;
                while (to > 0 && ComesBefore(moving, sorted[to - 1]))
                {
                    sorted[to] = sorted[to - 1];
                    to--;
                }
                sorted[to] = moving;
            }
            return sorted;
        }

        private static bool ComesBefore(CabinSeat a, CabinSeat b)
        {
            return a.PartPid != b.PartPid ? a.PartPid < b.PartPid : a.Seat < b.Seat;
        }

        /// <summary>
        /// Notes who sits where at <paramref name="ut"/>: a new entry when a kerbal came, left or
        /// changed seat since the last one. A ship that never had a crew gets no entry.
        /// </summary>
        internal static CrewSeatingChange Record(ref List<CrewSeating> list, double ut, List<CabinSeat> seats,
            int cap = MaxLayoutsPerRecording)
        {
            int last = LastReadable(list, double.PositiveInfinity);
            if (last < 0 && seats.Count == 0) return CrewSeatingChange.None;
            if (last >= 0)
            {
                if (SameSeats(list[last].Seats, seats, out bool completes))
                {
                    if (!completes) return CrewSeatingChange.None;
                    list[last] = new CrewSeating { UT = list[last].UT, Seats = Sorted(seats), NamesStandIns = true };
                    return CrewSeatingChange.Completed;
                }
                // Every way back in time cuts the list first (TrimPastUT); a clock that reads
                // earlier than the last entry must still not break the order.
                if (ut < list[last].UT) ut = list[last].UT;
            }
            if (list != null && list.Count >= cap) return CrewSeatingChange.Full;
            if (list == null) list = new List<CrewSeating>();
            list.Add(new CrewSeating { UT = ut, Seats = Sorted(seats), NamesStandIns = true });
            return CrewSeatingChange.Added;
        }

        /// <summary>
        /// The same kerbals in the same parts, and in the same seats where both sides know the seat.
        /// Paired one to one: in an older layout a kerbal and the stand-in who came for them carry one name.
        /// <paramref name="completes"/>: <paramref name="now"/> knows a seat <paramref name="was"/> did not,
        /// and misses none that it did.
        /// </summary>
        internal static bool SameSeats(List<CabinSeat> was, List<CabinSeat> now, out bool completes)
        {
            completes = false;
            if (was.Count != now.Count) return false;
            var unpaired = new List<CabinSeat>(was);
            var moved = new List<CabinSeat>();
            foreach (CabinSeat seat in now)
                if (!TakePair(unpaired, seat, equalSeat: true)) moved.Add(seat);
            bool learned = false, forgot = false;
            foreach (CabinSeat seat in moved)
            {
                if (!TakePair(unpaired, seat, equalSeat: false)) return false;
                if (seat.Seat >= 0) learned = true;
                else forgot = true;
            }
            completes = learned && !forgot;
            return true;
        }

        // Takes the same kerbal in the same part out of the list: in the equal seat, or, when that is
        // not asked for, where only one side knows the seat.
        private static bool TakePair(List<CabinSeat> from, CabinSeat seat, bool equalSeat)
        {
            for (int i = 0; i < from.Count; i++)
            {
                CabinSeat other = from[i];
                if (other.PartPid != seat.PartPid || !string.Equals(other.Kerbal, seat.Kerbal, StringComparison.Ordinal))
                    continue;
                if (equalSeat ? other.Seat != seat.Seat : other.Seat >= 0 && seat.Seat >= 0) continue;
                from.RemoveAt(i);
                return true;
            }
            return false;
        }

        /// <summary>The place of the entry in force at <paramref name="ut"/>; -1 before the first one.</summary>
        internal static int IndexAt(List<CrewSeating> list, double ut) => LastReadable(list, ut);

        private static int LastReadable(List<CrewSeating> list, double ut)
        {
            for (int i = (list?.Count ?? 0) - 1; i >= 0; i--)
                if (list[i] != null && !list[i].IsRaw && list[i].UT <= ut)
                    return i;
            return -1;
        }

        /// <summary>The first entry a reader may use; -1 when there is none.</summary>
        internal static int FirstReadable(List<CrewSeating> list)
        {
            for (int i = 0; i < (list?.Count ?? 0); i++)
                if (list[i] != null && !list[i].IsRaw)
                    return i;
            return -1;
        }

        /// <summary>A copy of the list; its entries never change, so they are shared. Null for none.</summary>
        internal static List<CrewSeating> Copy(List<CrewSeating> source)
        {
            return source != null && source.Count > 0 ? new List<CrewSeating>(source) : null;
        }

        /// <summary>
        /// Split carry: the entries from <paramref name="splitUT"/> on go to the returned list. The
        /// later half opens with the layout in force at the cut, since it has no other word of it.
        /// </summary>
        internal static List<CrewSeating> SplitAtUT(ref List<CrewSeating> first, double splitUT)
        {
            List<CrewSeating> kept = null, moved = null;
            for (int i = 0; i < (first?.Count ?? 0); i++)
            {
                if (first[i] == null) continue;
                if (first[i].UT >= splitUT) (moved ?? (moved = new List<CrewSeating>())).Add(first[i]);
                else (kept ?? (kept = new List<CrewSeating>())).Add(first[i]);
            }
            int inForce = LastReadable(kept, splitUT);
            bool opens = moved != null && LastReadable(moved, splitUT) >= 0;
            if (inForce >= 0 && !opens)
                (moved ?? (moved = new List<CrewSeating>())).Insert(0, kept[inForce].From(splitUT));
            first = kept;
            return moved;
        }

        /// <summary>Merge carry: both lists in UT order, without the entry a split had repeated.</summary>
        internal static List<CrewSeating> Concat(List<CrewSeating> target, List<CrewSeating> absorbed)
        {
            var merged = new List<CrewSeating>();
            for (int i = 0; i < (target?.Count ?? 0); i++)
                if (target[i] != null) merged.Add(target[i]);
            for (int i = 0; i < (absorbed?.Count ?? 0); i++)
            {
                CrewSeating entry = absorbed[i];
                if (entry == null) continue;
                int at = merged.Count;
                while (at > 0 && merged[at - 1].UT > entry.UT) at--;
                int before = at - 1;
                while (before >= 0 && merged[before].IsRaw) before--;
                if (!entry.IsRaw && before >= 0
                    && SameSeats(merged[before].Seats, entry.Seats, out bool completes) && !completes)
                    continue;
                merged.Insert(at, entry);
            }
            return merged.Count > 0 ? merged : null;
        }

        /// <summary>Drops every entry later than <paramref name="cutoffUT"/>.</summary>
        internal static bool TrimPastUT(List<CrewSeating> list, double cutoffUT)
        {
            return list != null && !double.IsNaN(cutoffUT) && list.RemoveAll(s => s == null || s.UT > cutoffUT) > 0;
        }
    }
}
